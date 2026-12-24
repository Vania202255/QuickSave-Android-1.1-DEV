using System;
using System.Collections.Generic;
using System.Linq;

namespace QuickSave.Core;

/// <summary>
/// Explicit collection-specific mutation contract. Implementations own safe object creation,
/// removal, rollback snapshots, and final membership verification for one exact collection.
/// No reflection-based constructors or generic object recreation are provided here.
/// </summary>
internal interface IDungeonEntityCollectionMutationAdapter
{
    string Collection { get; }
    void Preflight(IReadOnlyList<DungeonEntityMembershipEntry> changes);
    object CaptureRollback(IReadOnlyList<DungeonEntityMembershipEntry> changes);
    void Apply(IReadOnlyList<DungeonEntityMembershipEntry> changes);
    bool Verify(IReadOnlyList<DungeonEntityMembershipEntry> changes);
    void RestoreRollback(object snapshot);
}

/// <summary>
/// Coordinates all collection membership changes as one transaction. Every collection adapter
/// must preflight before rollback capture starts; the underlying transaction captures every
/// rollback snapshot before the first mutation and rolls back in reverse order on any failure.
/// </summary>
internal static class DungeonEntityCollectionMutationTransaction
{
    public static void Execute(
        DungeonEntityCollectionDeltaPlan plan,
        IEnumerable<IDungeonEntityCollectionMutationAdapter> adapters)
    {
        if (plan == null) throw new ArgumentNullException(nameof(plan));
        if (adapters == null) throw new ArgumentNullException(nameof(adapters));

        var adapterByCollection = new Dictionary<string, IDungeonEntityCollectionMutationAdapter>(StringComparer.Ordinal);
        foreach (IDungeonEntityCollectionMutationAdapter adapter in adapters)
        {
            if (adapter == null || string.IsNullOrWhiteSpace(adapter.Collection))
                throw new ArgumentException("Collection mutation adapter has an empty collection identity.", nameof(adapters));
            if (!adapterByCollection.TryAdd(adapter.Collection, adapter))
                throw new InvalidOperationException("Duplicate collection mutation adapter: " + adapter.Collection);
        }

        var changesByCollection = new SortedDictionary<string, List<DungeonEntityMembershipEntry>>(StringComparer.Ordinal);
        foreach (DungeonEntityMembershipEntry entry in plan.Entries)
        {
            if (entry == null)
                throw new InvalidOperationException("Collection delta plan contains a null entry.");
            if (entry.Change == DungeonEntityMembershipChange.Matched)
                continue;
            if (entry.Change != DungeonEntityMembershipChange.AddedFromSnapshot
                && entry.Change != DungeonEntityMembershipChange.RemovedFromSnapshot)
                throw new InvalidOperationException("Collection delta plan contains an unknown membership change.");

            string collection = entry.Change == DungeonEntityMembershipChange.AddedFromSnapshot
                ? entry.Saved?.Collection ?? string.Empty
                : entry.Generated?.State.Collection ?? string.Empty;
            if (string.IsNullOrWhiteSpace(collection))
                throw new InvalidOperationException("Collection delta entry has no collection identity.");

            if (!changesByCollection.TryGetValue(collection, out List<DungeonEntityMembershipEntry>? changes))
            {
                changes = new List<DungeonEntityMembershipEntry>();
                changesByCollection.Add(collection, changes);
            }
            changes.Add(entry);
        }

        if (changesByCollection.Count == 0)
            return;

        var steps = new List<DungeonRestoreStep<IDungeonEntityCollectionMutationAdapter, object>>(
            changesByCollection.Count);
        foreach (KeyValuePair<string, List<DungeonEntityMembershipEntry>> group in changesByCollection)
        {
            if (!adapterByCollection.TryGetValue(group.Key, out IDungeonEntityCollectionMutationAdapter? adapter))
                throw new NotSupportedException("No safe collection mutation adapter is registered for " + group.Key);

            IReadOnlyList<DungeonEntityMembershipEntry> changes = group.Value.AsReadOnly();
            adapter.Preflight(changes);
            steps.Add(new DungeonRestoreStep<IDungeonEntityCollectionMutationAdapter, object>(
                "collection:" + group.Key,
                adapter,
                target => target.CaptureRollback(changes)
                    ?? throw new InvalidOperationException("Collection adapter returned a null rollback snapshot for " + group.Key),
                (target, _) => target.Apply(changes),
                target => target.Verify(changes),
                (target, snapshot) => target.RestoreRollback(snapshot)));
        }

        DungeonRestoreTransaction.Execute(steps);
    }
}
