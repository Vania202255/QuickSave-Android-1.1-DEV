using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewValley;

namespace QuickSave.Core;

/// <summary>
/// Transactional, remove-only membership restore for exact vanilla base Objects.
/// It deliberately rejects additions, derived/modded object types, ambiguous overlay
/// collisions, and any entry whose exact backing-store reference cannot be proven.
/// </summary>
internal static class DungeonObjectsCollectionRestoreAdapter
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

    internal enum BackingStore
    {
        NetObjects,
        OverlayObjects
    }

    internal sealed class Removal
    {
        internal Removal(Vector2 key, StardewValley.Object entity, BackingStore store)
        {
            Key = key;
            Entity = entity;
            Store = store;
        }

        internal Vector2 Key { get; }
        internal StardewValley.Object Entity { get; }
        internal BackingStore Store { get; }
    }

    private static string BaseObjectTypeId => typeof(StardewValley.Object).AssemblyQualifiedName
        ?? throw new InvalidOperationException("StardewValley.Object has no assembly-qualified type identity.");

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
            if (!string.Equals(collection, "objects", StringComparison.Ordinal))
                continue;

            if (entry.Change != DungeonEntityMembershipChange.RemovedFromSnapshot
                || entry.Saved != null || entry.Generated == null)
                throw new NotSupportedException(
                    "Object collection restore currently supports only factory-object removals: " + entry.Identity);

            DungeonEntityRuntimeRecord generated = entry.Generated;
            DungeonEntityDto state = generated.State;
            bool exactBaseObject = generated.Target.GetType() == typeof(StardewValley.Object)
                && string.Equals(state.TypeId, BaseObjectTypeId, StringComparison.Ordinal);
            bool exactChest = generated.Target.GetType() == typeof(StardewValley.Objects.Chest)
                && generated.Target.GetType().Assembly == typeof(StardewValley.Objects.Chest).Assembly
                && string.Equals(state.TypeId, typeof(StardewValley.Objects.Chest).AssemblyQualifiedName, StringComparison.Ordinal);
            if (!exactBaseObject && !exactChest)
                throw new NotSupportedException(
                    "Object membership removal is limited to exact vanilla Object or Chest types: " + entry.Identity);

            // A removal is allowed only when the same exact runtime type has a registered
            // payload adapter. This prevents membership support from bypassing type coverage.
            _ = registry.GetRequired(state);
            if (exactChest)
                DungeonChestRestoreAdapter.ValidateForRemoval((StardewValley.Objects.Chest)generated.Target);

            if (state.TileX < 0 || state.TileY < 0)
                throw new InvalidDataException("Object removal has invalid tile coordinates: " + entry.Identity);

            Vector2 key = new Vector2(state.TileX, state.TileY);
            if (!seenKeys.Add(key))
                throw new InvalidOperationException("Multiple object removals resolve to the same tile: " + entry.Identity);

            bool inNet = location.netObjects.TryGetValue(key, out StardewValley.Object? netValue);
            bool inOverlay = location.overlayObjects.TryGetValue(key, out StardewValley.Object? overlayValue);
            if (inNet == inOverlay)
                throw new InvalidOperationException(
                    "Object backing-store identity is ambiguous or missing at " + state.TileX + "," + state.TileY);
            StardewValley.Object actual = inNet ? netValue! : overlayValue!;
            if (!ReferenceEquals(actual, generated.Target))
                throw new InvalidOperationException(
                    "Object backing-store reference differs from the factory capture at " + state.TileX + "," + state.TileY);

            removals.Add(new Removal(key, actual,
                inNet ? BackingStore.NetObjects : BackingStore.OverlayObjects));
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
            throw new InvalidOperationException("Object collection restore was already started.");

        for (int i = 0; i < prepared.Removals.Length; i++)
        {
            Removal removal = prepared.Removals[i];
            prepared.AttemptedCount = i + 1;
            if (!prepared.Location.Objects.Remove(removal.Key))
                throw new InvalidOperationException(
                    "Object collection removal returned false at " + removal.Key.X + "," + removal.Key.Y);
            if (ContainsInEitherStore(prepared.Location, removal.Key))
                throw new InvalidOperationException(
                    "Object collection removal did not remove the exact key at " + removal.Key.X + "," + removal.Key.Y);
        }
    }

    public static bool Verify(PreparedRestore prepared)
    {
        if (prepared == null) return false;
        foreach (Removal removal in prepared.Removals)
        {
            if (ContainsInEitherStore(prepared.Location, removal.Key)
                || prepared.Location.Objects.ContainsKey(removal.Key))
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
            bool inNet = prepared.Location.netObjects.TryGetValue(removal.Key, out StardewValley.Object? netValue);
            bool inOverlay = prepared.Location.overlayObjects.TryGetValue(removal.Key, out StardewValley.Object? overlayValue);

            if (inNet || inOverlay)
            {
                bool alreadyRestored = removal.Store == BackingStore.NetObjects
                    ? inNet && !inOverlay && ReferenceEquals(netValue, removal.Entity)
                    : inOverlay && !inNet && ReferenceEquals(overlayValue, removal.Entity);
                if (!alreadyRestored)
                    throw new InvalidOperationException(
                        "Object collection rollback found a conflicting key at " + removal.Key.X + "," + removal.Key.Y);
                continue;
            }

            if (removal.Store == BackingStore.NetObjects)
                prepared.Location.netObjects.Add(removal.Key, removal.Entity);
            else
                prepared.Location.overlayObjects.Add(removal.Key, removal.Entity);

            bool restoredInNet = prepared.Location.netObjects.TryGetValue(removal.Key, out StardewValley.Object? restoredNet);
            bool restoredInOverlay = prepared.Location.overlayObjects.TryGetValue(removal.Key, out StardewValley.Object? restoredOverlay);
            bool exact = removal.Store == BackingStore.NetObjects
                ? restoredInNet && !restoredInOverlay && ReferenceEquals(restoredNet, removal.Entity)
                : restoredInOverlay && !restoredInNet && ReferenceEquals(restoredOverlay, removal.Entity);
            if (!exact)
                throw new InvalidOperationException(
                    "Object collection rollback reference verification failed at " + removal.Key.X + "," + removal.Key.Y);
        }
        prepared.AttemptedCount = 0;
    }

    public static int CountRemovals(PreparedRestore prepared)
    {
        if (prepared == null) throw new ArgumentNullException(nameof(prepared));
        return prepared.Removals.Length;
    }

    private static bool ContainsInEitherStore(GameLocation location, Vector2 key)
    {
        return location.netObjects.ContainsKey(key) || location.overlayObjects.ContainsKey(key);
    }
}
