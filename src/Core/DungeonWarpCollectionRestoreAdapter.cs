using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using StardewValley;

namespace QuickSave.Core;

/// <summary>
/// Collection-specific transactional restore for vanilla Warp membership and ordering.
/// Existing Warp references are reused; only exact vanilla Warp objects are created.
/// </summary>
internal static class DungeonWarpCollectionRestoreAdapter
{
    internal sealed class PreparedRestore
    {
        internal PreparedRestore(GameLocation location, Warp[] original, Warp[] desired, DungeonEntityDto[] expected)
        {
            Location = location;
            Original = original;
            Desired = desired;
            Expected = expected;
            HasChanges = original.Length != desired.Length
                || original.Where((warp, index) => !ReferenceEquals(warp, desired[index])).Any();
        }

        internal GameLocation Location { get; }
        internal Warp[] Original { get; }
        internal Warp[] Desired { get; }
        internal DungeonEntityDto[] Expected { get; }
        internal bool HasChanges { get; }
        internal bool Started { get; set; }
    }

    private static string RuntimeTypeId => typeof(Warp).AssemblyQualifiedName
        ?? throw new InvalidOperationException("Warp has no assembly-qualified type identity.");

    public static PreparedRestore Prepare(
        GameLocation location,
        DungeonEntityCollectionDeltaPlan membership,
        IReadOnlyList<DungeonEntityDto> savedWarps,
        int mapWidth,
        int mapHeight)
    {
        if (location == null) throw new ArgumentNullException(nameof(location));
        if (membership == null) throw new ArgumentNullException(nameof(membership));
        if (savedWarps == null) throw new ArgumentNullException(nameof(savedWarps));
        if (mapWidth <= 0 || mapHeight <= 0)
            throw new InvalidDataException("Warp collection restore received invalid map dimensions.");

        foreach (DungeonEntityMembershipEntry entry in membership.Entries)
        {
            if (entry.Change == DungeonEntityMembershipChange.Matched)
                continue;
            string collection = entry.Saved?.Collection ?? entry.Generated?.State.Collection ?? string.Empty;
            if (!string.Equals(collection, "warps", StringComparison.Ordinal))
                throw new NotSupportedException("Warp collection adapter received a non-Warp membership change: " + entry.Identity);
        }

        var savedEntriesByKey = new Dictionary<string, DungeonEntityMembershipEntry>(StringComparer.Ordinal);
        foreach (DungeonEntityMembershipEntry entry in membership.Entries.Where(entry => entry.Saved != null
            && string.Equals(entry.Saved.Collection, "warps", StringComparison.Ordinal)))
        {
            if (!savedEntriesByKey.TryAdd(entry.Saved!.Key, entry))
                throw new InvalidOperationException("Duplicate saved Warp identity: " + entry.Saved.Key);
        }

        DungeonEntityRuntimeRecord[] generatedEntries = membership.Entries
            .Where(entry => entry.Generated != null
                && string.Equals(entry.Generated.State.Collection, "warps", StringComparison.Ordinal))
            .Select(entry => entry.Generated!)
            .ToArray();
        Warp[] original = location.warps.ToArray();
        var expectedReferences = new HashSet<Warp>(ReferenceEqualityComparer.Instance);
        foreach (DungeonEntityRuntimeRecord record in generatedEntries)
        {
            ValidateGenerated(record);
            if (record.Target is not Warp warp || !expectedReferences.Add(warp))
                throw new InvalidOperationException("Factory Warp inventory contains a duplicate or non-Warp target.");
        }
        if (original.Length != expectedReferences.Count || original.Any(warp => !expectedReferences.Contains(warp)))
            throw new InvalidOperationException("Live Warp list differs from the captured factory Warp inventory.");

        var desired = new List<Warp>(savedWarps.Count);
        foreach (DungeonEntityDto saved in savedWarps)
        {
            if (saved == null || !string.Equals(saved.Collection, "warps", StringComparison.Ordinal))
                throw new InvalidDataException("Saved Warp collection contains an invalid entity.");
            if (!savedEntriesByKey.TryGetValue(saved.Key, out DungeonEntityMembershipEntry? entry)
                || !ReferenceEquals(entry.Saved, saved))
                throw new InvalidOperationException("Saved Warp is missing from its membership plan: " + saved.Key);

            DungeonWarpMutableValues values = ValidateSaved(saved, mapWidth, mapHeight);
            if (entry.Change == DungeonEntityMembershipChange.Matched)
            {
                if (entry.Generated?.Target is not Warp existing)
                    throw new InvalidOperationException("Matched Warp has no exact factory-created runtime instance: " + saved.Key);
                desired.Add(existing);
            }
            else if (entry.Change == DungeonEntityMembershipChange.AddedFromSnapshot)
            {
                desired.Add(new Warp(values.SourceX, values.SourceY, values.TargetName,
                    values.TargetX, values.TargetY, values.FlipFarmer, values.NpcOnly));
            }
            else
            {
                throw new InvalidOperationException("Saved Warp has an invalid membership operation: " + saved.Key);
            }
        }

        return new PreparedRestore(location, original, desired.ToArray(), savedWarps.ToArray());
    }

    public static void Apply(PreparedRestore prepared)
    {
        if (prepared == null) throw new ArgumentNullException(nameof(prepared));
        if (!prepared.HasChanges)
            return;
        if (prepared.Started)
            throw new InvalidOperationException("Warp collection restore was already started.");

        prepared.Started = true;
        prepared.Location.warps.Clear();
        foreach (Warp warp in prepared.Desired)
            prepared.Location.warps.Add(warp);
    }

    public static bool Verify(PreparedRestore prepared)
    {
        if (prepared == null) return false;
        Warp[] live = prepared.Location.warps.ToArray();
        if (live.Length != prepared.Desired.Length)
            return false;
        for (int i = 0; i < live.Length; i++)
            if (!ReferenceEquals(live[i], prepared.Desired[i]))
                return false;

        DungeonEntityRuntimeRecord[] actual = DungeonStateCapture.CaptureEntityRecords(prepared.Location)
            .Where(record => string.Equals(record.State.Collection, "warps", StringComparison.Ordinal))
            .ToArray();
        if (actual.Length != prepared.Expected.Length)
            return false;
        for (int i = 0; i < actual.Length; i++)
        {
            DungeonEntityDto expected = prepared.Expected[i];
            DungeonEntityDto current = actual[i].State;
            if (!string.Equals(expected.Key, current.Key, StringComparison.Ordinal)
                || !string.Equals(expected.TypeId, current.TypeId, StringComparison.Ordinal)
                || expected.PositionX != current.PositionX || expected.PositionY != current.PositionY
                || expected.TileX != current.TileX || expected.TileY != current.TileY
                || !string.Equals(expected.PayloadFormat, current.PayloadFormat, StringComparison.Ordinal)
                || !string.Equals(expected.Payload, current.Payload, StringComparison.Ordinal))
                return false;
        }
        return true;
    }

    public static void RestoreRollback(PreparedRestore prepared)
    {
        if (prepared == null) throw new ArgumentNullException(nameof(prepared));
        if (!prepared.Started)
            return;

        prepared.Location.warps.Clear();
        foreach (Warp warp in prepared.Original)
            prepared.Location.warps.Add(warp);

        Warp[] restored = prepared.Location.warps.ToArray();
        if (restored.Length != prepared.Original.Length)
            throw new InvalidOperationException("Warp collection rollback count verification failed.");
        for (int i = 0; i < restored.Length; i++)
            if (!ReferenceEquals(restored[i], prepared.Original[i]))
                throw new InvalidOperationException("Warp collection rollback reference verification failed at index "
                    + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".");
        prepared.Started = false;
    }

    private static DungeonWarpMutableValues ValidateSaved(DungeonEntityDto saved, int mapWidth, int mapHeight)
    {
        if (saved.TypeId != RuntimeTypeId || saved.PayloadFormat != "json")
            throw new NotSupportedException("Only exact vanilla Warp DTOs can be created from snapshots.");
        DungeonWarpMutableValues values = DungeonWarpPayloadDelta.Preflight(saved.Payload, saved.Payload, saved.Key);
        if (saved.TileX != values.SourceX || saved.TileY != values.SourceY
            || saved.PositionX != values.SourceX * 64f || saved.PositionY != values.SourceY * 64f
            || values.SourceX < 0 || values.SourceX >= mapWidth
            || values.SourceY < 0 || values.SourceY >= mapHeight)
            throw new InvalidDataException("Saved Warp source coordinates are outside the generated floor map: " + saved.Key);
        return values;
    }

    private static void ValidateGenerated(DungeonEntityRuntimeRecord record)
    {
        if (record == null || record.Target.GetType() != typeof(Warp)
            || record.State.TypeId != RuntimeTypeId || record.State.PayloadFormat != "json")
            throw new NotSupportedException("Only exact vanilla Warp factory entries can be removed by snapshot restore.");
        DungeonWarpMutableValues values = DungeonWarpPayloadDelta.Preflight(
            record.State.Payload, record.State.Payload, record.State.Key);
        if (record.State.TileX != values.SourceX || record.State.TileY != values.SourceY
            || record.State.PositionX != values.SourceX * 64f || record.State.PositionY != values.SourceY * 64f)
            throw new InvalidDataException("Factory Warp source coordinates disagree with its captured identity: " + record.State.Key);
    }
}
