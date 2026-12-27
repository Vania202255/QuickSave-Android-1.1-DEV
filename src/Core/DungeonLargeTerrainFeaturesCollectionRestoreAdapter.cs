using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using StardewValley;
using StardewValley.TerrainFeatures;

namespace QuickSave.Core;

/// <summary>
/// Transactional remove-only membership restore for exact vanilla Bush entries in
/// largeTerrainFeatures. It requires base GameLocation lifecycle hooks and the base
/// TerrainFeature.OnAddedToLocation implementation so rollback is side-effect bounded.
/// </summary>
internal static class DungeonLargeTerrainFeaturesCollectionRestoreAdapter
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
        internal Removal(int originalIndex, Bush entity)
        {
            OriginalIndex = originalIndex;
            Entity = entity;
        }

        internal int OriginalIndex { get; }
        internal Bush Entity { get; }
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
                "largeTerrainFeatures", StringComparison.Ordinal));
        if (hasChanges && membership.Entries.Any(entry =>
        {
            if (!string.Equals(entry.Saved?.Collection ?? entry.Generated?.State.Collection,
                "largeTerrainFeatures", StringComparison.Ordinal))
                return false;
            string? key = entry.Saved?.Key ?? entry.Generated?.State.Key;
            return key == null || key.StartsWith("list-index:", StringComparison.Ordinal);
        }))
            throw new NotSupportedException(
                "Large terrain feature membership changes require stable semantic identities for every entry.");

        IList<LargeTerrainFeature> features = location.largeTerrainFeatures;
        int initialCount = features.Count;
        var removals = new List<Removal>();
        var seenReferences = new HashSet<Bush>(ReferenceEqualityComparer.Instance);

        foreach (DungeonEntityMembershipEntry entry in membership.Entries)
        {
            if (entry.Change == DungeonEntityMembershipChange.Matched)
                continue;

            string collection = entry.Saved?.Collection ?? entry.Generated?.State.Collection ?? string.Empty;
            if (!string.Equals(collection, "largeTerrainFeatures", StringComparison.Ordinal))
                continue;

            if (entry.Change != DungeonEntityMembershipChange.RemovedFromSnapshot
                || entry.Saved != null || entry.Generated == null)
                throw new NotSupportedException(
                    "Large terrain feature membership restore currently supports only factory Bush removals: " + entry.Identity);

            DungeonEntityRuntimeRecord generated = entry.Generated;
            DungeonEntityDto state = generated.State;
            if (generated.Target is not Bush bush
                || generated.Target.GetType() != typeof(Bush)
                || generated.Target.GetType().Assembly != typeof(Bush).Assembly
                || !state.Key.StartsWith("bush:", StringComparison.Ordinal))
                throw new NotSupportedException(
                    "Large terrain feature removal is limited to exact vanilla Bush entries with stable tile identity: " + entry.Identity);

            _ = registry.GetRequired(state);
            EnsureBaseLifecycleHooks(location, bush);

            if (!seenReferences.Add(bush))
                throw new InvalidOperationException("The same Bush reference appears more than once: " + entry.Identity);

            int exactIndex = -1;
            for (int i = 0; i < features.Count; i++)
            {
                LargeTerrainFeature candidate = features[i];
                if (ReferenceEquals(candidate, bush))
                {
                    if (exactIndex >= 0)
                        throw new InvalidOperationException("Bush reference is duplicated in largeTerrainFeatures: " + entry.Identity);
                    exactIndex = i;
                }
                else if (EqualityComparer<LargeTerrainFeature>.Default.Equals(candidate, bush))
                {
                    throw new InvalidOperationException("Large terrain feature equality is ambiguous for Bush removal: " + entry.Identity);
                }
            }
            if (exactIndex < 0)
                throw new InvalidOperationException("Factory Bush reference is missing from largeTerrainFeatures: " + entry.Identity);

            removals.Add(new Removal(exactIndex, bush));
        }

        return new PreparedRestore(location,
            removals.OrderByDescending(removal => removal.OriginalIndex).ToArray(),
            initialCount);
    }

    public static void Apply(PreparedRestore prepared)
    {
        if (prepared == null) throw new ArgumentNullException(nameof(prepared));
        if (prepared.AttemptedCount != 0)
            throw new InvalidOperationException("Large terrain feature collection restore was already started.");

        IList<LargeTerrainFeature> features = prepared.Location.largeTerrainFeatures;
        for (int i = 0; i < prepared.Removals.Length; i++)
        {
            Removal removal = prepared.Removals[i];
            prepared.AttemptedCount = i + 1;
            if (removal.OriginalIndex >= features.Count
                || !ReferenceEquals(features[removal.OriginalIndex], removal.Entity))
                throw new InvalidOperationException(
                    "Large terrain feature list order changed after preflight at index " + removal.OriginalIndex);
            features.RemoveAt(removal.OriginalIndex);
            if (features.Any(candidate => ReferenceEquals(candidate, removal.Entity)))
                throw new InvalidOperationException("Bush remains in largeTerrainFeatures after removal: " + removal.OriginalIndex);
        }
    }

    public static bool Verify(PreparedRestore prepared)
    {
        if (prepared == null) return false;
        IList<LargeTerrainFeature> features = prepared.Location.largeTerrainFeatures;
        if (features.Count != prepared.InitialCount - prepared.Removals.Length)
            return false;
        return prepared.Removals.All(removal =>
            !features.Any(candidate => ReferenceEquals(candidate, removal.Entity)));
    }

    public static void RestoreRollback(PreparedRestore prepared)
    {
        if (prepared == null) throw new ArgumentNullException(nameof(prepared));
        IList<LargeTerrainFeature> features = prepared.Location.largeTerrainFeatures;

        // Reverse the descending-index removal order to restore the exact original ordering.
        for (int i = prepared.AttemptedCount - 1; i >= 0; i--)
        {
            Removal removal = prepared.Removals[i];
            int currentIndex = -1;
            for (int j = 0; j < features.Count; j++)
            {
                if (!ReferenceEquals(features[j], removal.Entity))
                    continue;
                if (currentIndex >= 0)
                    throw new InvalidOperationException("Bush reference is duplicated during rollback.");
                currentIndex = j;
            }

            if (currentIndex >= 0)
            {
                if (currentIndex != removal.OriginalIndex)
                    throw new InvalidOperationException("Bush was restored at the wrong list index during rollback.");
                continue;
            }

            if (removal.OriginalIndex < 0 || removal.OriginalIndex > features.Count)
                throw new InvalidOperationException("Bush rollback index is no longer valid: " + removal.OriginalIndex);
            features.Insert(removal.OriginalIndex, removal.Entity);
            if (!ReferenceEquals(features[removal.OriginalIndex], removal.Entity))
                throw new InvalidOperationException("Bush rollback did not restore the exact instance.");
        }

        prepared.AttemptedCount = 0;
    }

    public static int CountRemovals(PreparedRestore prepared)
    {
        if (prepared == null) throw new ArgumentNullException(nameof(prepared));
        return prepared.Removals.Length;
    }

    private static void EnsureBaseLifecycleHooks(GameLocation location, Bush bush)
    {
        MethodInfo? added = location.GetType().GetMethod("OnTerrainFeatureAdded",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        MethodInfo? removed = location.GetType().GetMethod("OnTerrainFeatureRemoved",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        MethodInfo? featureAdded = bush.GetType().GetMethod("OnAddedToLocation",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (added?.DeclaringType != typeof(GameLocation)
            || removed?.DeclaringType != typeof(GameLocation)
            || featureAdded?.DeclaringType != typeof(TerrainFeature))
            throw new NotSupportedException(
                "Bush lifecycle callbacks are overridden; collection removal cannot be proven reversible.");
    }
}
