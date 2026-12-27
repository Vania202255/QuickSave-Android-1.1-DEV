using System.Text;
using System.Text.Json;
using QuickSave.Entity;

var tests = new (string Name, Action Run)[]
{
    ("stable identity and deterministic capture", StableIdentity),
    ("round trip and cyclic references", RoundTrip),
    ("unknown and duplicate identities", InvalidIdentities),
    ("missing and external references", InvalidReferences),
    ("malformed and unsupported snapshots", InvalidSnapshots),
    ("factory failure releases earlier objects", FactoryRollback),
    ("binding failure releases all objects", BindingRollback),
    ("verification failure releases all objects", VerificationRollback),
    ("cleanup failures are reported", CleanupFailure),
    ("exact runtime type allowlist", ExactTypes),
    ("typed codec rejects unknown payload fields", TypedCodecTest),
    ("standard entity graph round trip", StandardEntityTests.RoundTrip),
    ("standard entity payload validation", StandardEntityTests.RejectInvalidPayloads),
    ("field and callback coverage", CollectionAndCoverageTests.Coverage),
    ("ordered membership transaction", CollectionAndCoverageTests.Membership),
    ("partial membership rollback", CollectionAndCoverageTests.Rollback),
    ("membership rollback failure", CollectionAndCoverageTests.RollbackFailure),
    ("NetFields traversal and callback rejection", NetFieldsAuditTests.Run),
    ("persistent identity session round trip", PersistentIdentityTests.RoundTrip),
    ("persistent identity rejects invalid cursors", PersistentIdentityTests.Invalid),
    ("persistent identity never reuses keys", PersistentIdentityTests.NoReuse),
    ("collection session preserves order and graph", CollectionSessionTests.RoundTrip),
    ("collection session rejects invalid order", CollectionSessionTests.Invalid),
    ("collection session rollback and recovery", CollectionSessionTests.Rollback)
};
int failed = 0;
foreach (var test in tests)
{
    try { test.Run(); Console.WriteLine("PASS " + test.Name); }
    catch (Exception error) { failed++; Console.WriteLine("FAIL " + test.Name + ": " + error); }
}
Console.WriteLine($"Entity tests: passed={tests.Length - failed}, failed={failed}");
return failed == 0 ? 0 : 1;

static void Check(bool value, string message = "assertion failed")
{
    if (!value) throw new Exception(message);
}
static void Reject(Action action)
{
    try { action(); }
    catch (InvalidDataException) { return; }
    throw new Exception("Expected InvalidDataException.");
}
static (EntityEngine Engine, NodeCodec Codec, Node A, Node B) Setup()
{
    var codec = new NodeCodec();
    var a = new Node("a", 1);
    var b = new Node("b", 2);
    a.Next = b; b.Next = a;
    return (new EntityEngine(new[] { codec }), codec, a, b);
}
static void StableIdentity()
{
    var (engine, _, a, b) = Setup();
    var before = engine.Capture("mine:12", new object[] { b, a });
    a.Health = 99;
    var after = engine.Capture("mine:12", new object[] { a, b });
    Check(before.Entities.Select(x => x.Id).SequenceEqual(after.Entities.Select(x => x.Id)));
    Check(before.Entities[0].Id.Key == "a");
}
static void RoundTrip()
{
    var (engine, codec, a, b) = Setup();
    var snapshot = engine.Capture("mine:12", new object[] { a, b });
    var loaded = engine.Deserialize(engine.Serialize(snapshot, "mine:12"), "mine:12");
    using (var graph = engine.Restore(loaded, "mine:12"))
    {
        var ra = (Node)graph.Entities[new EntityId("mine:12", "node", "a")];
        var rb = (Node)graph.Entities[new EntityId("mine:12", "node", "b")];
        Check(!ReferenceEquals(ra, a) && ra.Health == 1 && ReferenceEquals(ra.Next, rb)
            && ReferenceEquals(rb.Next, ra));
    }
    Check(codec.Released == 2);
}
static void InvalidIdentities()
{
    var (engine, _, a, b) = Setup();
    b.Key = "a";
    Reject(() => engine.Capture("mine:12", new object[] { a, b }));
    b.Key = "list-index:0";
    Reject(() => engine.Capture("mine:12", new object[] { a, b }));
    var snapshot = engine.Capture("mine:12", Array.Empty<object>());
    snapshot.Entities.Add(new EntityRecord(new EntityId("mine:12", "unknown", "x"), 1,
        JsonSerializer.SerializeToElement(1), new()));
    Reject(() => engine.Validate(snapshot, "mine:12"));
}
static void InvalidReferences()
{
    var (engine, _, a, b) = Setup();
    Reject(() => engine.Capture("mine:12", new object[] { a }));
    var snapshot = engine.Capture("mine:12", new object[] { a, b });
    snapshot.Entities[0].References["next"] = new EntityId("mine:12", "node", "missing");
    Reject(() => engine.Restore(snapshot, "mine:12"));
    snapshot.Entities[0].References["next"] = new EntityId("mine:13", "node", "b");
    Reject(() => engine.Validate(snapshot, "mine:12"));
}
static void InvalidSnapshots()
{
    var (engine, _, a, b) = Setup();
    var snapshot = engine.Capture("mine:12", new object[] { a, b });
    Reject(() => engine.Validate(snapshot with { Schema = 99 }, "mine:12"));
    Reject(() => engine.Validate(snapshot, "mine:13"));
    snapshot.Entities.Add(snapshot.Entities[0]);
    Reject(() => engine.Validate(snapshot, "mine:12"));
    Reject(() => engine.Deserialize(Encoding.UTF8.GetBytes("{\"Schema\":1,\"Schema\":1}"), "mine:12"));
    Reject(() => engine.Deserialize(Encoding.UTF8.GetBytes("{"), "mine:12"));
    snapshot.Entities.RemoveAt(2);
    snapshot.Entities[0] = snapshot.Entities[0] with { Version = 2 };
    Reject(() => engine.Validate(snapshot, "mine:12"));
    snapshot.Entities[0] = snapshot.Entities[0] with { Version = 1, Payload = JsonSerializer.SerializeToElement("bad") };
    Reject(() => engine.Validate(snapshot, "mine:12"));
}
static void FactoryRollback()
{
    var (engine, codec, a, b) = Setup();
    var snapshot = engine.Capture("mine:12", new object[] { a, b });
    codec.FailCreate = true;
    Reject(() => engine.Restore(snapshot, "mine:12"));
    Check(codec.Released == 1);
}
static void BindingRollback()
{
    var (engine, codec, a, b) = Setup();
    var snapshot = engine.Capture("mine:12", new object[] { a, b });
    codec.FailBind = true;
    Reject(() => engine.Restore(snapshot, "mine:12"));
    Check(codec.Released == 2);
}
static void VerificationRollback()
{
    var (engine, codec, a, b) = Setup();
    var snapshot = engine.Capture("mine:12", new object[] { a, b });
    codec.Corrupt = true;
    Reject(() => engine.Restore(snapshot, "mine:12"));
    Check(codec.Released == 2);
}
static void CleanupFailure()
{
    var (engine, codec, a, b) = Setup();
    var snapshot = engine.Capture("mine:12", new object[] { a, b });
    codec.FailBind = true; codec.FailRelease = true;
    try { engine.Restore(snapshot, "mine:12"); }
    catch (AggregateException error) { Check(error.InnerExceptions.Count == 3 && codec.Released == 2); return; }
    throw new Exception("Expected aggregated cleanup errors.");
}
static void ExactTypes()
{
    var (engine, _, _, _) = Setup();
    Reject(() => engine.Capture("mine:12", new object[] { new object() }));
}

static void TypedCodecTest()
{
    var engine = new EntityEngine(new IEntityCodec[] { new TypedNodeCodec() });
    var snapshot = engine.Capture("floor", new object[] { new Node("one", 5) });
    using var graph = engine.Restore(engine.Deserialize(engine.Serialize(snapshot, "floor"), "floor"), "floor");
    Check(((Node)graph.Entities.Single().Value).Health == 5);
    snapshot.Entities[0] = snapshot.Entities[0] with
    {
        Payload = JsonSerializer.SerializeToElement(new { Health = 5, Unexpected = true })
    };
    Reject(() => engine.Validate(snapshot, "floor"));
}

sealed record NodePayload(int Health);
sealed class TypedNodeCodec : EntityCodec<Node, NodePayload>
{
    public override string Kind => "node";
    public override int Version => 1;
    protected override string ReadKey(Node entity) => entity.Key;
    protected override NodePayload ReadPayload(Node entity) => new(entity.Health);
    protected override void CheckPayload(NodePayload payload)
    {
        if (payload.Health < 0) throw new InvalidDataException("Invalid health.");
    }
    protected override Node CreateDetached(EntityId id, NodePayload payload) => new(id.Key, payload.Health);
    protected override IReadOnlyDictionary<string, object> ReadLinks(Node entity) => new Dictionary<string, object>();
    protected override void CheckLinks(IReadOnlyDictionary<string, EntityId> references)
    {
        if (references.Count != 0) throw new InvalidDataException("Unexpected links.");
    }
    protected override void SetLinks(Node entity, IReadOnlyDictionary<string, object> references) { }
}

class Node(string key, int health)
{
    public string Key = key;
    public int Health = health;
    public Node? Next;
}

sealed class NodeCodec : IEntityCodec
{
    public string Kind => "node";
    public int Version => 1;
    public Type RuntimeType => typeof(Node);
    public int Released;
    public bool FailCreate, FailBind, Corrupt, FailRelease;
    public string GetKey(object entity) => ((Node)entity).Key;
    public JsonElement CapturePayload(object entity) => JsonSerializer.SerializeToElement(((Node)entity).Health);
    public IReadOnlyDictionary<string, object> GetReferences(object entity)
    {
        Node? next = ((Node)entity).Next;
        return next is null ? new Dictionary<string, object>() : new Dictionary<string, object> { ["next"] = next };
    }
    public void ValidatePayload(JsonElement payload)
    {
        if (payload.ValueKind != JsonValueKind.Number || !payload.TryGetInt32(out int health) || health < 0)
            throw new InvalidDataException("Invalid health.");
    }
    public void ValidateReferences(IReadOnlyDictionary<string, EntityId> references)
    {
        if (references.Any(p => p.Key != "next" || p.Value.Kind != Kind))
            throw new InvalidDataException("Invalid node reference.");
    }
    public object Create(EntityId id, JsonElement payload)
    {
        if (FailCreate && id.Key == "b") throw new InvalidDataException("Factory failure.");
        return new Node(id.Key, payload.GetInt32() + (Corrupt ? 1 : 0));
    }
    public void BindReferences(object entity, IReadOnlyDictionary<string, object> references)
    {
        if (FailBind) throw new InvalidDataException("Binding failure.");
        if (references.TryGetValue("next", out object? next)) ((Node)entity).Next = (Node)next;
    }
    public void Release(object entity)
    {
        Released++;
        if (FailRelease) throw new InvalidOperationException("Release failure.");
    }
}
