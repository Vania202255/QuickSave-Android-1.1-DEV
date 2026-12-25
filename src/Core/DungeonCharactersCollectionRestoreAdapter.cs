using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using StardewValley;
using StardewValley.Monsters;

namespace QuickSave.Core;

/// <summary>
/// Transactional remove-only membership restore for vanilla monsters whose effective
/// NPC.Removed implementation is the empty base method. The stable spawn identity is
/// captured separately; this adapter preserves original list order for rollback.
/// </summary>
internal static class DungeonCharactersCollectionRestoreAdapter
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
        internal Removal(int originalIndex, Monster entity)
        {
            OriginalIndex = originalIndex;
            Entity = entity;
        }

        internal int OriginalIndex { get; }
        internal Monster Entity { get; }
    }

    public static PreparedRestore Prepare(
        GameLocation location,
        DungeonEntityCollectionDeltaPlan membership,
        DungeonEntityAdapterRegistry registry)
    {
        if (location == null) throw new ArgumentNullException(nameof(location));
        if (membership == null) throw new ArgumentNullException(nameof(membership));
        if (registry == null) throw new ArgumentNullException(nameof(registry));

        bool hasCharacterMembershipChanges = membership.Entries.Any(entry =>
            entry.Change != DungeonEntityMembershipChange.Matched
            && string.Equals(entry.Saved?.Collection ?? entry.Generated?.State.Collection,
                "characters", StringComparison.Ordinal));
        if (hasCharacterMembershipChanges && membership.Entries.Any(entry =>
        {
            if (!string.Equals(entry.Saved?.Collection ?? entry.Generated?.State.Collection,
                "characters", StringComparison.Ordinal))
                return false;
            string? key = entry.Saved?.Key ?? entry.Generated?.State.Key;
            return key == null || key.StartsWith("list-index:", StringComparison.Ordinal);
        }))
            throw new NotSupportedException(
                "Character membership changes require stable semantic identities for every character in the collection.");

        IList<NPC> characters = location.characters;
        int initialCount = characters.Count;
        var removals = new List<Removal>();
        var seenReferences = new HashSet<Monster>(ReferenceEqualityComparer.Instance);

        foreach (DungeonEntityMembershipEntry entry in membership.Entries)
        {
            if (entry.Change == DungeonEntityMembershipChange.Matched)
                continue;

            string collection = entry.Saved?.Collection ?? entry.Generated?.State.Collection ?? string.Empty;
            if (!string.Equals(collection, "characters", StringComparison.Ordinal))
                continue;

            if (entry.Change != DungeonEntityMembershipChange.RemovedFromSnapshot
                || entry.Saved != null || entry.Generated == null)
                throw new NotSupportedException(
                    "Character membership restore currently supports only factory-monster removals: " + entry.Identity);

            DungeonEntityRuntimeRecord generated = entry.Generated;
            DungeonEntityDto state = generated.State;
            if (generated.Target is not Monster monster
                || generated.Target.GetType().Assembly != typeof(Monster).Assembly
                || !string.Equals(state.TypeId, generated.Target.GetType().AssemblyQualifiedName, StringComparison.Ordinal)
                || !state.Key.StartsWith("character:", StringComparison.Ordinal))
                throw new NotSupportedException(
                    "Character membership removal requires a vanilla monster with stable spawn identity: " + entry.Identity);

            // GameLocation.characters invokes NPC.Removed() when removing an entry.
            // Only the empty vanilla base implementation is safe to call transactionally.
            MethodInfo? removedMethod = generated.Target.GetType().GetMethod(
                "Removed", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (removedMethod == null || removedMethod.DeclaringType != typeof(NPC))
                throw new NotSupportedException(
                    "Monster overrides NPC.Removed(); collection removal is not side-effect reversible: " + entry.Identity);

            if (!string.Equals(state.NetworkStateFormat, DungeonNetFieldsPayloadContract.CurrentFormat, StringComparison.Ordinal))
                throw new NotSupportedException("Vanilla monster NetFields snapshot is unavailable: " + entry.Identity);

            _ = registry.GetRequired(state);
            if (!ReferenceEquals(monster.currentLocation, location))
                throw new InvalidOperationException("Factory monster is not bound to its owning floor: " + entry.Identity);
            if (!seenReferences.Add(monster))
                throw new InvalidOperationException("The same monster reference appears more than once: " + entry.Identity);

            int exactIndex = -1;
            for (int i = 0; i < characters.Count; i++)
            {
                NPC candidate = characters[i];
                if (ReferenceEquals(candidate, monster))
                {
                    if (exactIndex >= 0)
                        throw new InvalidOperationException("Monster reference is duplicated in characters: " + entry.Identity);
                    exactIndex = i;
                }
                else if (EqualityComparer<NPC>.Default.Equals(candidate, monster))
                {
                    throw new InvalidOperationException("Character equality is ambiguous for monster removal: " + entry.Identity);
                }
            }
            if (exactIndex < 0)
                throw new InvalidOperationException("Factory monster reference is missing from characters: " + entry.Identity);

            removals.Add(new Removal(exactIndex, monster));
        }

        // Remove highest original indices first so every remaining captured index stays valid.
        return new PreparedRestore(location,
            removals.OrderByDescending(removal => removal.OriginalIndex).ToArray(),
            initialCount);
    }

    public static void Apply(PreparedRestore prepared)
    {
        if (prepared == null) throw new ArgumentNullException(nameof(prepared));
        if (prepared.AttemptedCount != 0)
            throw new InvalidOperationException("Character collection restore was already started.");

        IList<NPC> characters = prepared.Location.characters;
        for (int i = 0; i < prepared.Removals.Length; i++)
        {
            Removal removal = prepared.Removals[i];
            prepared.AttemptedCount = i + 1;
            if (removal.OriginalIndex >= characters.Count
                || !ReferenceEquals(characters[removal.OriginalIndex], removal.Entity))
                throw new InvalidOperationException(
                    "Character list order changed after preflight at index " + removal.OriginalIndex);
            characters.RemoveAt(removal.OriginalIndex);
            if (characters.Any(candidate => ReferenceEquals(candidate, removal.Entity)))
                throw new InvalidOperationException("Monster remains in characters after removal: " + removal.OriginalIndex);
        }
    }

    public static bool Verify(PreparedRestore prepared)
    {
        if (prepared == null) return false;
        IList<NPC> characters = prepared.Location.characters;
        if (characters.Count != prepared.InitialCount - prepared.Removals.Length)
            return false;
        return prepared.Removals.All(removal =>
            !characters.Any(candidate => ReferenceEquals(candidate, removal.Entity)));
    }

    public static void RestoreRollback(PreparedRestore prepared)
    {
        if (prepared == null) throw new ArgumentNullException(nameof(prepared));
        IList<NPC> characters = prepared.Location.characters;

        // Reverse the descending-index removal order to reinsert at the exact original slots.
        for (int i = prepared.AttemptedCount - 1; i >= 0; i--)
        {
            Removal removal = prepared.Removals[i];
            int currentIndex = -1;
            for (int j = 0; j < characters.Count; j++)
            {
                if (!ReferenceEquals(characters[j], removal.Entity))
                    continue;
                if (currentIndex >= 0)
                    throw new InvalidOperationException("Monster reference is duplicated during rollback.");
                currentIndex = j;
            }

            if (currentIndex >= 0)
            {
                if (currentIndex != removal.OriginalIndex)
                    throw new InvalidOperationException("Monster was restored at the wrong list index during rollback.");
                continue;
            }

            if (removal.OriginalIndex < 0 || removal.OriginalIndex > characters.Count)
                throw new InvalidOperationException("Monster rollback index is no longer valid: " + removal.OriginalIndex);
            characters.Insert(removal.OriginalIndex, removal.Entity);
            if (!ReferenceEquals(characters[removal.OriginalIndex], removal.Entity))
                throw new InvalidOperationException("Monster rollback did not restore the exact instance.");
        }

        prepared.AttemptedCount = 0;
    }

    public static int CountRemovals(PreparedRestore prepared)
    {
        if (prepared == null) throw new ArgumentNullException(nameof(prepared));
        return prepared.Removals.Length;
    }
}
