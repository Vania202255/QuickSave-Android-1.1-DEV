using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace QuickSave.Core;

internal enum DungeonEntityMembershipChange
{
    Matched,
    AddedFromSnapshot,
    RemovedFromSnapshot
}

internal sealed class DungeonEntityMembershipEntry
{
    public DungeonEntityMembershipEntry(
        DungeonEntityMembershipChange change,
        string identity,
        DungeonEntityDto? saved,
        DungeonEntityRuntimeRecord? generated)
    {
        Change = change;
        Identity = identity ?? throw new ArgumentNullException(nameof(identity));
        Saved = saved;
        Generated = generated;
    }

    public DungeonEntityMembershipChange Change { get; }
    public string Identity { get; }
    public DungeonEntityDto? Saved { get; }
    public DungeonEntityRuntimeRecord? Generated { get; }
}

/// <summary>
/// Read-only collection membership diff. It describes candidates only and never authorizes
/// construction, deletion, or mutation of game objects.
/// </summary>
internal sealed class DungeonEntityCollectionDeltaPlan
{
    public DungeonEntityCollectionDeltaPlan(IReadOnlyList<DungeonEntityMembershipEntry> entries)
    {
        if (entries == null) throw new ArgumentNullException(nameof(entries));
        if (entries.Any(entry => entry == null))
            throw new ArgumentException("Collection delta plan cannot contain null entries.", nameof(entries));
        Entries = Array.AsReadOnly(entries.ToArray());
    }

    public IReadOnlyList<DungeonEntityMembershipEntry> Entries { get; }
    public IEnumerable<DungeonEntityMembershipEntry> Matched =>
        Entries.Where(entry => entry.Change == DungeonEntityMembershipChange.Matched);
    public IEnumerable<DungeonEntityMembershipEntry> Additions =>
        Entries.Where(entry => entry.Change == DungeonEntityMembershipChange.AddedFromSnapshot);
    public IEnumerable<DungeonEntityMembershipEntry> Removals =>
        Entries.Where(entry => entry.Change == DungeonEntityMembershipChange.RemovedFromSnapshot);
}

internal static class DungeonEntityCollectionDeltaPlanner
{
    public static DungeonEntityCollectionDeltaPlan CreatePlan(
        IReadOnlyList<DungeonEntityDto> saved,
        IReadOnlyList<DungeonEntityRuntimeRecord> generated)
    {
        if (saved == null) throw new ArgumentNullException(nameof(saved));
        if (generated == null) throw new ArgumentNullException(nameof(generated));

        Dictionary<string, DungeonEntityDto> savedByKey = IndexSaved(saved);
        Dictionary<string, DungeonEntityRuntimeRecord> generatedByKey = IndexGenerated(generated);
        var entries = new List<DungeonEntityMembershipEntry>();

        foreach (string identity in savedByKey.Keys
            .Union(generatedByKey.Keys, StringComparer.Ordinal)
            .OrderBy(value => value, StringComparer.Ordinal))
        {
            bool hasSaved = savedByKey.TryGetValue(identity, out DungeonEntityDto? savedEntity);
            bool hasGenerated = generatedByKey.TryGetValue(identity, out DungeonEntityRuntimeRecord? runtime);
            if (hasSaved && hasGenerated)
            {
                if (!string.Equals(savedEntity!.TypeId, runtime!.State.TypeId, StringComparison.Ordinal))
                    throw new InvalidOperationException("Dungeon entity runtime type changed at " + identity);
                if (!string.Equals(savedEntity.PayloadFormat, runtime.State.PayloadFormat, StringComparison.Ordinal))
                    throw new InvalidOperationException("Dungeon entity payload format changed at " + identity);
                if (savedEntity.PositionX != runtime.State.PositionX
                    || savedEntity.PositionY != runtime.State.PositionY
                    || savedEntity.TileX != runtime.State.TileX
                    || savedEntity.TileY != runtime.State.TileY)
                    throw new InvalidOperationException("Dungeon entity position changed at " + identity);
                if (DungeonEntityStableIdentity.IsListIndex(savedEntity.Key)
                    && !string.Equals(savedEntity.Collection, "characters", StringComparison.Ordinal)
                    && !string.Equals(savedEntity.Payload, runtime.State.Payload, StringComparison.Ordinal))
                    throw new NotSupportedException("List-backed dungeon entity payload changed without a stable identity: " + identity);

                entries.Add(new DungeonEntityMembershipEntry(
                    DungeonEntityMembershipChange.Matched, identity, savedEntity, runtime));
            }
            else if (hasSaved)
            {
                entries.Add(new DungeonEntityMembershipEntry(
                    DungeonEntityMembershipChange.AddedFromSnapshot, identity, savedEntity, null));
            }
            else
            {
                entries.Add(new DungeonEntityMembershipEntry(
                    DungeonEntityMembershipChange.RemovedFromSnapshot, identity, null, runtime));
            }
        }

        return new DungeonEntityCollectionDeltaPlan(entries);
    }

    private static Dictionary<string, DungeonEntityDto> IndexSaved(IReadOnlyList<DungeonEntityDto> entities)
    {
        var result = new Dictionary<string, DungeonEntityDto>(StringComparer.Ordinal);
        foreach (DungeonEntityDto entity in entities)
        {
            if (entity == null || string.IsNullOrWhiteSpace(entity.Collection)
                || string.IsNullOrWhiteSpace(entity.Key) || string.IsNullOrWhiteSpace(entity.TypeId)
                || entity.Payload == null || string.IsNullOrWhiteSpace(entity.PayloadFormat))
                throw new InvalidOperationException("Saved dungeon entity has an incomplete identity or payload.");
            string identity = MakeIdentity(entity.Collection, entity.Key);
            if (!result.TryAdd(identity, entity))
                throw new InvalidOperationException("Duplicate saved dungeon entity identity: " + identity);
        }
        return result;
    }

    private static Dictionary<string, DungeonEntityRuntimeRecord> IndexGenerated(
        IReadOnlyList<DungeonEntityRuntimeRecord> entities)
    {
        var result = new Dictionary<string, DungeonEntityRuntimeRecord>(StringComparer.Ordinal);
        foreach (DungeonEntityRuntimeRecord record in entities)
        {
            if (record == null || record.State == null || string.IsNullOrWhiteSpace(record.State.Collection)
                || string.IsNullOrWhiteSpace(record.State.Key) || string.IsNullOrWhiteSpace(record.State.TypeId)
                || record.State.Payload == null || string.IsNullOrWhiteSpace(record.State.PayloadFormat))
                throw new InvalidOperationException("Factory-generated dungeon entity has an incomplete identity or payload.");
            string identity = MakeIdentity(record.State.Collection, record.State.Key);
            if (!result.TryAdd(identity, record))
                throw new InvalidOperationException("Duplicate factory-generated dungeon entity identity: " + identity);
        }
        return result;
    }

    private static string MakeIdentity(string collection, string key)
    {
        return collection.Length.ToString(CultureInfo.InvariantCulture) + ":" + collection
            + "|" + key.Length.ToString(CultureInfo.InvariantCulture) + ":" + key;
    }
}
