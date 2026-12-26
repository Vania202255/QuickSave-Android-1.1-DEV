using QuickSave.Entity;

static class CollectionSessionTests
{
    private const string Scope = "mine:collection";
    private static EntityEngine Engine(PersistentEntityIds ids) => new(ids.Wrap(new[] { new NodeCodec() }));
    private static void Check(bool condition)
    {
        if (!condition) throw new Exception("Collection session assertion failed.");
    }
    private static void Reject(Action run)
    {
        try { run(); } catch (InvalidDataException) { return; }
        throw new Exception("Expected invalid collection.");
    }
    private static (PersistentEntityIds Ids, EntityEngine Engine, Store Store, EntityCollectionSnapshot Snapshot)
        Setup()
    {
        var ids = new PersistentEntityIds(Scope); var engine = Engine(ids);
        var a = new Node("unused", 1); var b = new Node("unused", 2); var child = new Node("unused", 3);
        ids.Register(a); ids.Register(b); ids.Register(child);
        a.Next = child; child.Next = a;
        var store = new Store(new[] { new EntityMember(engine.Identify(Scope, b), b),
            new EntityMember(engine.Identify(Scope, a), a) });
        var snapshot = EntityCollectionSession.Capture(ids, engine, store, new object[] { a, b, child });
        return (ids, engine, store, snapshot);
    }
    public static void RoundTrip()
    {
        var (_, engine, store, snapshot) = Setup();
        var original = store.Read().ToArray();
        var decoded = EntityCollectionSession.Deserialize(engine, EntityCollectionSession.Serialize(engine, snapshot));
        using RestoredEntitySession restored = EntityCollectionSession.RestoreAndApply(engine, Engine, decoded, store);
        var members = store.Read();
        Check(members.Count == 2 && members.Select(m => m.Id).SequenceEqual(snapshot.Order));
        var a = (Node)members[1].Entity;
        Check(a.Next is not null && ReferenceEquals(a.Next.Next, a));
        Check(restored.Entities.Count == 3 && restored.Ids.GetKey(a) == members[1].Id.Key);
        store.Replace(original);
    }
    public static void Invalid()
    {
        var (_, engine, store, snapshot) = Setup();
        int calls = store.Calls;
        var duplicate = snapshot with { Order = new List<EntityId> { snapshot.Order[0], snapshot.Order[0] } };
        Reject(() => EntityCollectionSession.RestoreAndApply(engine, Engine, duplicate, store));
        var missing = snapshot with { Order = new List<EntityId> { snapshot.Order[0] with { Key = "missing" } } };
        Reject(() => EntityCollectionSession.Validate(engine, missing));
        Check(store.Calls == calls);
    }
    public static void Rollback()
    {
        var (_, engine, store, snapshot) = Setup();
        var before = store.Read().ToArray();
        store.FailFirst = true;
        try { EntityCollectionSession.RestoreAndApply(engine, Engine, snapshot, store); throw new Exception("Expected failure."); }
        catch (InvalidOperationException)
        {
            Check(store.Read().Select(m => m.Entity).SequenceEqual(before.Select(m => m.Entity)));
        }
        store = new Store(before) { FailFirst = true, FailRollback = true };
        try { EntityCollectionSession.RestoreAndApply(engine, Engine, snapshot, store); throw new Exception("Expected rollback failure."); }
        catch (EntityCollectionRestoreException error)
        {
            Check(store.Read().All(m => error.Staged.Entities.ContainsKey(m.Id)));
            store.FailFirst = store.FailRollback = false;
            store.Replace(before);
            error.Staged.Dispose();
        }
    }
    private sealed class Store(IReadOnlyList<EntityMember> initial) : IEntityCollectionStore
    {
        private EntityMember[] members = initial.ToArray();
        public int Calls;
        public bool FailFirst, FailRollback;
        public IReadOnlyList<EntityMember> Read() => members.ToArray();
        public void Replace(IReadOnlyList<EntityMember> desired)
        {
            Calls++;
            if (Calls == 1 && FailFirst) { members = desired.Take(1).ToArray(); throw new InvalidOperationException("mutation"); }
            if (Calls == 2 && FailRollback) throw new InvalidOperationException("rollback");
            members = desired.ToArray();
        }
    }
}
