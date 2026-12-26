namespace QuickSave.Entity;

public sealed record EntityMember(EntityId Id, object Entity);

/// <summary>
/// A host adapter for one selected collection. Replace may fail after partial mutation.
/// Calls must be serialized by the host on the owning thread.
/// </summary>
public interface IEntityCollectionStore
{
    IReadOnlyList<EntityMember> Read();
    void Replace(IReadOnlyList<EntityMember> members);
}

public sealed class EntityCollectionRollbackException(Exception mutation, Exception rollback)
    : AggregateException("Collection mutation and rollback failed.", mutation, rollback);

public static class EntityCollectionTransaction
{
    /// <summary>
    /// Replaces membership and order in one selected collection. The caller retains
    /// ownership of all entities and must validate their complete graph beforehand.
    /// </summary>
    public static void Apply(EntityEngine engine, string scope, IEntityCollectionStore store,
        IReadOnlyList<EntityMember> desired)
        => Apply(engine, engine, scope, store, desired);

    internal static void Apply(EntityEngine previousEngine, EntityEngine nextEngine, string scope,
        IEntityCollectionStore store, IReadOnlyList<EntityMember> desired)
    {
        ArgumentNullException.ThrowIfNull(previousEngine);
        ArgumentNullException.ThrowIfNull(nextEngine);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(desired);
        EntityMember[] before = store.Read().ToArray();
        EntityMember[] after = desired.ToArray();
        Validate(previousEngine, scope, before);
        Validate(nextEngine, scope, after);
        if (!Same(before, store.Read()))
            throw new InvalidOperationException("Collection changed during preflight.");
        try
        {
            store.Replace(Array.AsReadOnly(after));
            if (!Same(after, store.Read()))
                throw new InvalidDataException("Collection membership or order failed verification.");
        }
        catch (Exception error)
        {
            try
            {
                store.Replace(Array.AsReadOnly(before));
                if (!Same(before, store.Read()))
                    throw new InvalidDataException("Collection rollback failed verification.");
            }
            catch (Exception rollback)
            {
                throw new EntityCollectionRollbackException(error, rollback);
            }
            throw;
        }
    }

    private static void Validate(EntityEngine engine, string scope, IReadOnlyList<EntityMember> members)
    {
        if (members.Count > 10_000) throw new InvalidDataException("Collection limit exceeded.");
        var ids = new HashSet<EntityId>();
        var objects = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (EntityMember member in members)
        {
            if (member is null || member.Id is null || member.Entity is null
                || engine.Identify(scope, member.Entity) != member.Id
                || !ids.Add(member.Id) || !objects.Add(member.Entity))
                throw new InvalidDataException("Invalid or duplicate collection member.");
        }
    }

    private static bool Same(IReadOnlyList<EntityMember> expected, IReadOnlyList<EntityMember> actual)
    {
        if (actual is null || expected.Count != actual.Count) return false;
        for (int i = 0; i < expected.Count; i++)
            if (actual[i] is null || expected[i].Id != actual[i].Id
                || !ReferenceEquals(expected[i].Entity, actual[i].Entity)) return false;
        return true;
    }
}
