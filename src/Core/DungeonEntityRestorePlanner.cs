using System;
using System.Collections.Generic;
using System.Linq;

namespace QuickSave.Core;

internal sealed class DungeonEntityRuntimeRecord
{
    public DungeonEntityRuntimeRecord(DungeonEntityDto state, object target)
    {
        State = state ?? throw new ArgumentNullException(nameof(state));
        Target = target ?? throw new ArgumentNullException(nameof(target));
    }

    public DungeonEntityDto State { get; }
    public object Target { get; }
}

internal sealed class DungeonEntityRestoreOperation
{
    public DungeonEntityRestoreOperation(
        IDungeonEntityRestoreAdapter adapter, object target, DungeonEntityDto saved)
    {
        Adapter = adapter ?? throw new ArgumentNullException(nameof(adapter));
        Target = target ?? throw new ArgumentNullException(nameof(target));
        Saved = saved ?? throw new ArgumentNullException(nameof(saved));
    }

    public IDungeonEntityRestoreAdapter Adapter { get; }
    public object Target { get; }
    public DungeonEntityDto Saved { get; }
}

/// <summary>
/// Builds a read-only restore plan. Matched entity identity, type and position must agree with
/// factory output. By default collection membership must also match; explicit opt-in defers
/// unmatched entries to a collection-specific transaction adapter. Registered entity adapters
/// alone may authorize payload deltas.
/// </summary>
internal static class DungeonEntityRestorePlanner
{
    public static IReadOnlyList<DungeonEntityRestoreOperation> CreatePlan(
        IReadOnlyList<DungeonEntityDto> saved,
        IReadOnlyList<DungeonEntityRuntimeRecord> generated,
        DungeonEntityAdapterRegistry registry,
        bool allowMembershipChanges = false)
    {
        if (saved == null) throw new ArgumentNullException(nameof(saved));
        if (generated == null) throw new ArgumentNullException(nameof(generated));
        if (registry == null) throw new ArgumentNullException(nameof(registry));

        Dictionary<string, DungeonEntityDto> savedByKey = IndexSaved(saved);
        Dictionary<string, DungeonEntityRuntimeRecord> generatedByKey = IndexGenerated(generated);
        var operations = new List<DungeonEntityRestoreOperation>();

        foreach (string key in savedByKey.Keys
            .Union(generatedByKey.Keys, StringComparer.Ordinal)
            .OrderBy(value => value, StringComparer.Ordinal))
        {
            bool hasSaved = savedByKey.TryGetValue(key, out DungeonEntityDto? savedEntity);
            bool hasGenerated = generatedByKey.TryGetValue(key, out DungeonEntityRuntimeRecord? generatedRecord);
            if (hasSaved && savedEntity!.Collection == "characters"
                && DungeonEntityStableIdentity.IsUnverifiedCharacterComposite(savedEntity.Key))
                throw new NotSupportedException("Character composite identity is not proven deterministic for this floor: " + key);
            if (hasGenerated && generatedRecord!.State.Collection == "characters"
                && DungeonEntityStableIdentity.IsUnverifiedCharacterComposite(generatedRecord.State.Key))
                throw new NotSupportedException("Factory character composite identity is not proven deterministic for this floor: " + key);
            if (!hasSaved || !hasGenerated)
            {
                if (allowMembershipChanges)
                    continue;
                throw new InvalidOperationException((hasSaved ? "Saved entity is missing from factory output: "
                    : "Factory generated an unexpected entity: ") + key);
            }

            DungeonEntityDto current = generatedRecord!.State;
            DungeonEntityDto expected = savedEntity!;
            if (!string.Equals(expected.TypeId, current.TypeId, StringComparison.Ordinal))
                throw new InvalidOperationException("Dungeon entity runtime type changed at " + key);
            if (!string.Equals(expected.PayloadFormat, current.PayloadFormat, StringComparison.Ordinal))
                throw new InvalidOperationException("Dungeon entity payload format changed at " + key);

            IDungeonEntityRestoreAdapter adapter = registry.GetRequired(expected);
            bool positionChanged = expected.PositionX != current.PositionX || expected.PositionY != current.PositionY
                || expected.TileX != current.TileX || expected.TileY != current.TileY;
            bool payloadChanged = !string.Equals(expected.Payload, current.Payload, StringComparison.Ordinal);
            bool savedHasNetworkState = !string.IsNullOrEmpty(expected.NetworkStateFormat);
            bool currentHasNetworkState = !string.IsNullOrEmpty(current.NetworkStateFormat);
            if (savedHasNetworkState != currentHasNetworkState)
                throw new NotSupportedException("NetFields capture availability changed between snapshot and factory output at " + key);
            bool networkStateChanged = savedHasNetworkState
                && (!string.Equals(expected.NetworkStateFormat, current.NetworkStateFormat, StringComparison.Ordinal)
                    || !string.Equals(expected.NetworkStateSchema, current.NetworkStateSchema, StringComparison.Ordinal)
                    || !string.Equals(expected.NetworkStateSha256, current.NetworkStateSha256, StringComparison.Ordinal));
            if (positionChanged && !adapter.AllowsPositionDelta)
                throw new InvalidOperationException("Dungeon entity position changed at " + key);
            if (expected.Collection == "characters" && DungeonEntityStableIdentity.IsListIndex(expected.Key)
                && (payloadChanged || positionChanged || networkStateChanged))
                throw new NotSupportedException("Character payload/position changes cannot be matched by collection index: " + key);
            if (DungeonEntityStableIdentity.IsListIndex(expected.Key)
                && (payloadChanged || positionChanged || networkStateChanged)
                && !adapter.AllowsListIndexPayloadDelta)
                throw new NotSupportedException("List-backed dungeon entity payload changed without a stable identity: " + key);

            adapter.Preflight(generatedRecord.Target, expected);
            if (payloadChanged || positionChanged || networkStateChanged)
                operations.Add(new DungeonEntityRestoreOperation(adapter, generatedRecord.Target, expected));
        }

        return operations;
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
            string key = MakeKey(entity.Collection, entity.Key);
            if (!result.TryAdd(key, entity))
                throw new InvalidOperationException("Duplicate saved dungeon entity identity: " + key);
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
            string key = MakeKey(record.State.Collection, record.State.Key);
            if (!result.TryAdd(key, record))
                throw new InvalidOperationException("Duplicate factory-generated dungeon entity identity: " + key);
        }
        return result;
    }

    private static string MakeKey(string collection, string key)
    {
        return collection.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + ":" + collection + "|" + key.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + ":" + key;
    }
}
