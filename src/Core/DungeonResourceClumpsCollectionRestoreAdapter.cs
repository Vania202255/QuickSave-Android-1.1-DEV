using System;
using System.Collections.Generic;
using System.Linq;
using StardewValley;
using StardewValley.TerrainFeatures;

namespace QuickSave.Core;

/// <summary>
/// Transactional remove-only membership restore for exact vanilla ResourceClump entries.
/// GameLocation does not register add/remove lifecycle callbacks for resourceClumps, so the
/// adapter preserves exact instances and original list order without invoking gameplay tools.
/// </summary>
internal static class DungeonResourceClumpsCollectionRestoreAdapter
{
    internal sealed class PreparedRestore
    {
        internal PreparedRestore(GameLocation location, Removal[] removals, int initialCount)
        {
            Location = location;
            Removals = removals;
            InitialCount = initialCount;
        }

        internal GameLocation Location { get; }
        internal Removal[] Removals { get; }
        internal int InitialCount { get; }
        internal int AttemptedCount { get; set; }
        internal bool HasChanges => Removals.Length > 0;
    }

    internal sealed class Removal
    {
        internal Removal(int originalIndex, ResourceClump entity)
        {
            OriginalIndex = originalIndex;
            Entity = entity;
        }

        internal int OriginalIndex { get; }
        internal ResourceClump Entity { get; }
    }

    public static PreparedRestore Prepare(
        GameLocation location,
        DungeonEntityCollectionDeltaPlan membership,
        DungeonEntityAdapterRegistry registry)
    {
        if (location == null) throw new ArgumentNullException(nameof(location));
        if (membership == null) throw new ArgumentNullException(nameof(membership));
        if (registry == null) throw new ArgumentNullException(nameof(registry));

        bool hasChanges = membership.Entries.Any(entry =>
            entry.Change != DungeonEntityMembershipChange.Matched
            && string.Equals(entry.Saved?.Collection ?? entry.Generated?.State.Collection,
                "resourceClumps", StringComparison.Ordinal));
        if (hasChanges && membership.Entries.Any(entry =>
        {
            if (!string.Equals(entry.Saved?.Collection ?? entry.Generated?.State.Collection,
                "resourceClumps", StringComparison.Ordinal))
                return false;
            string? key = entry.Saved?.Key ?? entry.Generated?.State.Key;
            return key == null || key.StartsWith("list-index:", StringComparison.Ordinal);
        }))
            throw new NotSupportedException(
                "ResourceClump membership changes require stable semantic identities for every entry.");

        IList<ResourceClump> clumps = location.resourceClumps;
        int initialCount = clumps.Count;
        var removals = new List<Removal>();
        var seenReferences = new HashSet<ResourceClump>(ReferenceEqualityComparer.Instance);

        foreach (DungeonEntityMembershipEntry entry in membership.Entries)
        {
            if (entry.Change == DungeonEntityMembershipChange.Matched)
                continue;

            string collection = entry.Saved?.Collection ?? entry.Generated?.State.Collection ?? string.Empty;
            if (!string.Equals(collection, "resourceClumps", StringComparison.Ordinal))
                continue;

            if (entry.Change != DungeonEntityMembershipChange.RemovedFromSnapshot
                || entry.Saved != null || entry.Generated == null)
                throw new NotSupportedException(
                    "ResourceClump membership restore currently supports only factory-clump removals: " + entry.Identity);

            DungeonEntityRuntimeRecord generated = entry.Generated;
            DungeonEntityDto state = generated.State;
            if (generated.Target is not ResourceClump clump
                || generated.Target.GetType() != typeof(ResourceClump)
                || generated.Target.GetType().Assembly != typeof(ResourceClump).Assembly
                || !state.Key.StartsWith("resourceClump:", StringComparison.Ordinal))
                throw new NotSupportedException(
                    "ResourceClump removal is limited to exact vanilla ResourceClump entries with stable tile/kind/size identity: "
                    + entry.Identity);

            _ = registry.GetRequired(state);
            if (!seenReferences.Add(clump))
                throw new InvalidOperationException("The same ResourceClump reference appears more than once: " + entry.Identity);

            int exactIndex = -1;
            for (int i = 0; i < clumps.Count; i++)
            {
                ResourceClump candidate = clumps[i];
                if (ReferenceEquals(candidate, clump))
                {
                    if (exactIndex >= 0)
                        throw new InvalidOperationException("ResourceClump reference is duplicated in resourceClumps: " + entry.Identity);
                    exactIndex = i;
                }
                else if (EqualityComparer<ResourceClump>.Default.Equals(candidate, clump))
                {
                    throw new InvalidOperationException("ResourceClump equality is ambiguous for removal: " + entry.Identity);
                }
            }
            if (exactIndex < 0)
                throw new InvalidOperationException("Factory ResourceClump reference is missing from resourceClumps: " + entry.Identity);

            removals.Add(new Removal(exactIndex, clump));
        }

        return new PreparedRestore(location,
            removals.OrderByDescending(removal => removal.OriginalIndex).ToArray(),
            initialCount);
    }

    public static void Apply(PreparedRestore prepared)
    {
        if (prepared == null) throw new ArgumentNullException(nameof(prepared));
        if (prepared.AttemptedCount != 0)
            throw new InvalidOperationException("ResourceClump collection restore was already started.");

        IList<ResourceClump> clumps = prepared.Location.resourceClumps;
        for (int i = 0; i < prepared.Removals.Length; i++)
        {
            Removal removal = prepared.Removals[i];
            prepared.AttemptedCount = i + 1;
            if (removal.OriginalIndex >= clumps.Count
                || !ReferenceEquals(clumps[removal.OriginalIndex], removal.Entity))
                throw new InvalidOperationException(
                    "ResourceClump list order changed after preflight at index " + removal.OriginalIndex);
            clumps.RemoveAt(removal.OriginalIndex);
            if (clumps.Any(candidate => ReferenceEquals(candidate, removal.Entity)))
                throw new InvalidOperationException("ResourceClump remains in collection after removal: " + removal.OriginalIndex);
        }
    }

    public static bool Verify(PreparedRestore prepared)
    {
        if (prepared == null) return false;
        IList<ResourceClump> clumps = prepared.Location.resourceClumps;
        if (clumps.Count != prepared.InitialCount - prepared.Removals.Length)
            return false;
        return prepared.Removals.All(removal =>
            !clumps.Any(candidate => ReferenceEquals(candidate, removal.Entity)));
    }

    public static void RestoreRollback(PreparedRestore prepared)
    {
        if (prepared == null) throw new ArgumentNullException(nameof(prepared));
        IList<ResourceClump> clumps = prepared.Location.resourceClumps;
        for (int i = prepared.AttemptedCount - 1; i >= 0; i--)
        {
            Removal removal = prepared.Removals[i];
            int currentIndex = -1;
            for (int j = 0; j < clumps.Count; j++)
            {
                if (!ReferenceEquals(clumps[j], removal.Entity))
                    continue;
                if (currentIndex >= 0)
                    throw new InvalidOperationException("ResourceClump reference is duplicated during rollback.");
                currentIndex = j;
            }

            if (currentIndex >= 0)
            {
                if (currentIndex != removal.OriginalIndex)
                    throw new InvalidOperationException("ResourceClump was restored at the wrong list index.");
                continue;
            }

            if (removal.OriginalIndex < 0 || removal.OriginalIndex > clumps.Count)
                throw new InvalidOperationException("ResourceClump rollback index is no longer valid: " + removal.OriginalIndex);
            clumps.Insert(removal.OriginalIndex, removal.Entity);
            if (!ReferenceEquals(clumps[removal.OriginalIndex], removal.Entity))
                throw new InvalidOperationException("ResourceClump rollback did not restore the exact instance.");
        }

        prepared.AttemptedCount = 0;
    }

    public static int CountRemovals(PreparedRestore prepared)
    {
        if (prepared == null) throw new ArgumentNullException(nameof(prepared));
        return prepared.Removals.Length;
    }
}
