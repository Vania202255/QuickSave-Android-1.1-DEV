using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.TerrainFeatures;

namespace QuickSave.Core;

/// <summary>
/// Transactional, remove-only membership restore for exact vanilla TerrainFeature types
/// which already have a registered payload adapter. Removal and rollback deliberately use
/// NetVector2Dictionary so GameLocation's add/remove callbacks maintain derived state.
/// </summary>
internal static class DungeonTerrainFeaturesCollectionRestoreAdapter
{
    internal sealed class PreparedRestore
    {
        internal PreparedRestore(GameLocation location, Removal[] removals)
        {
            Location = location;
            Removals = removals;
        }

        internal GameLocation Location { get; }
        internal Removal[] Removals { get; }
        internal int AttemptedCount { get; set; }
        internal bool HasChanges => Removals.Length > 0;
    }

    internal sealed class Removal
    {
        internal Removal(Vector2 key, TerrainFeature entity)
        {
            Key = key;
            Entity = entity;
        }

        internal Vector2 Key { get; }
        internal TerrainFeature Entity { get; }
    }

    public static PreparedRestore Prepare(
        GameLocation location,
        DungeonEntityCollectionDeltaPlan membership,
        DungeonEntityAdapterRegistry registry)
    {
        if (location == null) throw new ArgumentNullException(nameof(location));
        if (membership == null) throw new ArgumentNullException(nameof(membership));
        if (registry == null) throw new ArgumentNullException(nameof(registry));

        var removals = new List<Removal>();
        var seenKeys = new HashSet<Vector2>();
        foreach (DungeonEntityMembershipEntry entry in membership.Entries)
        {
            if (entry.Change == DungeonEntityMembershipChange.Matched)
                continue;

            string collection = entry.Saved?.Collection ?? entry.Generated?.State.Collection ?? string.Empty;
            if (!string.Equals(collection, "terrainFeatures", StringComparison.Ordinal))
                continue;

            if (entry.Change != DungeonEntityMembershipChange.RemovedFromSnapshot
                || entry.Saved != null || entry.Generated == null)
                throw new NotSupportedException(
                    "Terrain feature membership restore currently supports only factory-feature removals: " + entry.Identity);

            DungeonEntityRuntimeRecord generated = entry.Generated;
            DungeonEntityDto state = generated.State;
            if (generated.Target is not TerrainFeature feature
                || generated.Target.GetType().Assembly != typeof(TerrainFeature).Assembly
                || generated.Target.GetType().AssemblyQualifiedName == null
                || !string.Equals(state.TypeId, generated.Target.GetType().AssemblyQualifiedName, StringComparison.Ordinal))
                throw new NotSupportedException(
                    "Terrain feature membership removal is limited to registered vanilla runtime types: " + entry.Identity);

            // Requiring an exact payload adapter ensures that a collection-only operation
            // cannot make an otherwise unsupported entity type appear restorable.
            _ = registry.GetRequired(state);
            EnsureBaseLifecycleHooks(location, feature);

            if (state.TileX < 0 || state.TileY < 0)
                throw new InvalidDataException("Terrain feature removal has invalid tile coordinates: " + entry.Identity);

            Vector2 key = new Vector2(state.TileX, state.TileY);
            if (!seenKeys.Add(key))
                throw new InvalidOperationException("Multiple terrain feature removals resolve to the same tile: " + entry.Identity);

            if (!location.terrainFeatures.TryGetValue(key, out TerrainFeature actual)
                || !ReferenceEquals(actual, feature))
                throw new InvalidOperationException(
                    "Terrain feature backing-store reference differs from the factory capture at "
                    + state.TileX + "," + state.TileY);

            removals.Add(new Removal(key, actual));
        }

        return new PreparedRestore(location, removals
            .OrderBy(removal => removal.Key.X)
            .ThenBy(removal => removal.Key.Y)
            .ToArray());
    }

    public static void Apply(PreparedRestore prepared)
    {
        if (prepared == null) throw new ArgumentNullException(nameof(prepared));
        if (prepared.AttemptedCount != 0)
            throw new InvalidOperationException("Terrain feature collection restore was already started.");

        for (int i = 0; i < prepared.Removals.Length; i++)
        {
            Removal removal = prepared.Removals[i];
            prepared.AttemptedCount = i + 1;
            if (!prepared.Location.terrainFeatures.Remove(removal.Key))
                throw new InvalidOperationException(
                    "Terrain feature collection removal returned false at " + removal.Key.X + "," + removal.Key.Y);
            if (prepared.Location.terrainFeatures.ContainsKey(removal.Key))
                throw new InvalidOperationException(
                    "Terrain feature collection removal left the key present at " + removal.Key.X + "," + removal.Key.Y);
        }
    }

    public static bool Verify(PreparedRestore prepared)
    {
        if (prepared == null) return false;
        foreach (Removal removal in prepared.Removals)
        {
            if (prepared.Location.terrainFeatures.ContainsKey(removal.Key))
                return false;
        }
        return true;
    }

    public static void RestoreRollback(PreparedRestore prepared)
    {
        if (prepared == null) throw new ArgumentNullException(nameof(prepared));
        for (int i = prepared.AttemptedCount - 1; i >= 0; i--)
        {
            Removal removal = prepared.Removals[i];
            if (prepared.Location.terrainFeatures.TryGetValue(removal.Key, out TerrainFeature existing))
            {
                if (!ReferenceEquals(existing, removal.Entity))
                    throw new InvalidOperationException(
                        "Terrain feature rollback found a conflicting key at " + removal.Key.X + "," + removal.Key.Y);
                continue;
            }

            // NetVector2Dictionary events restore GameLocation's currentLocation,
            // active-update subscription, Flooring/HoeDirt neighbour masks, and callbacks.
            prepared.Location.terrainFeatures.Add(removal.Key, removal.Entity);
            if (!prepared.Location.terrainFeatures.TryGetValue(removal.Key, out TerrainFeature restored)
                || !ReferenceEquals(restored, removal.Entity))
                throw new InvalidOperationException(
                    "Terrain feature rollback reference verification failed at " + removal.Key.X + "," + removal.Key.Y);
        }
        prepared.AttemptedCount = 0;
    }

    public static int CountRemovals(PreparedRestore prepared)
    {
        if (prepared == null) throw new ArgumentNullException(nameof(prepared));
        return prepared.Removals.Length;
    }

    private static void EnsureBaseLifecycleHooks(GameLocation location, TerrainFeature feature)
    {
        MethodInfo? added = location.GetType().GetMethod("OnTerrainFeatureAdded",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        MethodInfo? removed = location.GetType().GetMethod("OnTerrainFeatureRemoved",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        MethodInfo? featureAdded = feature.GetType().GetMethod("OnAddedToLocation",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (added?.DeclaringType != typeof(GameLocation)
            || removed?.DeclaringType != typeof(GameLocation)
            || featureAdded?.DeclaringType != typeof(TerrainFeature))
            throw new NotSupportedException(
                "Terrain feature lifecycle callbacks are overridden; collection removal cannot be proven reversible.");
    }
}
