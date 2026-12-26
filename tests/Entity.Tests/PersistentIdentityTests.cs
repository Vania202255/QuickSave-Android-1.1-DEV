using System.Text;
using QuickSave.Entity;

static class PersistentIdentityTests
{
    private static void Check(bool condition)
    {
        if (!condition) throw new Exception("Identity assertion failed.");
    }
    private static void Reject(Action run)
    {
        try { run(); }
        catch (InvalidDataException) { return; }
        throw new Exception("Expected identity rejection.");
    }
    private static EntityEngine Engine(PersistentEntityIds ids) => new(ids.Wrap(new[] { new NodeCodec() }));

    public static void RoundTrip()
    {
        var ids = new PersistentEntityIds("mine:42");
        var engine = Engine(ids);
        var a = new Node("unused", 1); var b = new Node("unused", 2);
        a.Next = b; b.Next = a;
        string ka = ids.Register(a), kb = ids.Register(b);
        Check(ka != kb && ids.Register(a) == ka);
        var session = ids.Capture(engine, new object[] { b, a });
        byte[] bytes = EntitySession.Serialize(engine, session);
        var decoded = EntitySession.Deserialize(engine, bytes);
        using RestoredEntitySession restored = EntitySession.Restore(Engine, decoded);
        var ra = (Node)restored.Entities[new EntityId("mine:42", "node", ka)];
        var rb = (Node)restored.Entities[new EntityId("mine:42", "node", kb)];
        Check(!ReferenceEquals(ra, a) && ReferenceEquals(ra.Next, rb) && ReferenceEquals(rb.Next, ra));
        Check(restored.Ids.GetKey(ra) == ka && restored.Engine.Identify("mine:42", rb).Key == kb);
        var next = restored.Ids.Register(new Node("unused", 3));
        Check(next != ka && next != kb);
        Check(EntitySession.Serialize(restored.Engine, restored.Ids.Capture(restored.Engine, new object[] { ra, rb }))
            .SequenceEqual(bytes) == false); // Cursor advanced when the new entity was registered.
    }
    public static void Invalid()
    {
        var ids = new PersistentEntityIds("mine:42"); var engine = Engine(ids);
        var a = new Node("unused", 1); ids.Register(a);
        var session = ids.Capture(engine, new object[] { a });
        Reject(() => EntitySession.Restore(Engine, session with { Identity = session.Identity with { Next = 1 } }));
        Reject(() => EntitySession.Serialize(engine, session with { Identity = session.Identity with { Schema = 9 } }));
        string json = Encoding.UTF8.GetString(EntitySession.Serialize(engine, session));
        json = json.Replace("\"Next\":2", "\"Next\":2,\"Next\":2", StringComparison.Ordinal);
        Reject(() => EntitySession.Deserialize(engine, Encoding.UTF8.GetBytes(json)));
        Reject(() => ids.Capture(engine, new object[] { new Node("unused", 2) }));
    }
    public static void NoReuse()
    {
        var ids = new PersistentEntityIds("mine:42");
        var a = new object(); var b = new object();
        string first = ids.Register(a);
        Check(ids.Unregister(a) && !ids.Unregister(a));
        Check(ids.Register(b) != first && ids.Register(a) != first);
    }
}
