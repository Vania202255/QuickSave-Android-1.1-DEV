using QuickSave.Entity;

internal static class CollectionAndCoverageTests
{
    private static void Reject(Action action)
    {
        try { action(); } catch (InvalidDataException) { return; }
        throw new Exception("Expected invalid data rejection.");
    }

    public static void Coverage()
    {
        var rules = new[] { new EntityFieldRule("sprite", "NetRef", "sprite-v1", new[] { "on-change" }) };
        var observed = new[] { new EntityFieldObservation("sprite", "NetRef", new[] { "on-change" }) };
        EntityFieldCoverage.Validate(rules, observed);
        Reject(() => EntityFieldCoverage.Validate(rules, Array.Empty<EntityFieldObservation>()));
        Reject(() => EntityFieldCoverage.Validate(rules, new[] { observed[0] with { Callbacks = Array.Empty<string>() } }));
        Reject(() => EntityFieldCoverage.Validate(rules, new[] { observed[0], observed[0] }));
        Reject(() => EntityFieldCoverage.Validate(rules, new[] { observed[0] with { WireType = "unknown" } }));
        Reject(() => EntityFieldCoverage.Validate(rules, new[] { observed[0] with { Name = "unknown" } }));
    }

    private static (EntityEngine Engine, Store Store, EntityMember A, EntityMember B) Setup()
    {
        var engine = StandardEntityCodecs.CreateEngine();
        var a = new NpcNode("a") { Name = "A" };
        var b = new NpcNode("b") { Name = "B" };
        var ma = new EntityMember(engine.Identify("floor", a), a);
        var mb = new EntityMember(engine.Identify("floor", b), b);
        return (engine, new Store(new[] { ma }), ma, mb);
    }

    public static void Membership()
    {
        var (engine, store, a, b) = Setup();
        EntityCollectionTransaction.Apply(engine, "floor", store, new[] { b, a });
        if (!ReferenceEquals(store.Read()[0].Entity, b.Entity) || store.Read().Count != 2)
            throw new Exception("Order was not preserved.");
        int calls = store.Calls;
        Reject(() => EntityCollectionTransaction.Apply(engine, "floor", store, new[] { a, a }));
        if (store.Calls != calls) throw new Exception("Invalid preflight mutated the collection.");
    }

    public static void Rollback()
    {
        var (engine, store, a, b) = Setup();
        store.FailFirst = true;
        try { EntityCollectionTransaction.Apply(engine, "floor", store, new[] { b, a }); }
        catch (InvalidOperationException)
        {
            if (store.Read().Count != 1 || !ReferenceEquals(store.Read()[0].Entity, a.Entity))
                throw new Exception("Rollback did not restore original membership.");
            return;
        }
        throw new Exception("Expected mutation failure.");
    }

    public static void RollbackFailure()
    {
        var (engine, store, a, b) = Setup();
        store.FailFirst = true; store.FailRollback = true;
        try { EntityCollectionTransaction.Apply(engine, "floor", store, new[] { b, a }); }
        catch (AggregateException error)
        {
            if (error.InnerExceptions.Count != 2) throw new Exception("Missing failure details.");
            return;
        }
        throw new Exception("Expected rollback failure.");
    }

    private sealed class Store(IReadOnlyList<EntityMember> initial) : IEntityCollectionStore
    {
        private List<EntityMember> items = initial.ToList();
        public int Calls { get; private set; }
        public bool FailFirst, FailRollback;
        public IReadOnlyList<EntityMember> Read() => items.ToArray();
        public void Replace(IReadOnlyList<EntityMember> members)
        {
            Calls++;
            if ((FailFirst && Calls == 1) || (FailRollback && Calls == 2))
            {
                items = members.Take(1).ToList();
                throw new InvalidOperationException("Injected failure.");
            }
            items = members.ToList();
        }
    }
}
