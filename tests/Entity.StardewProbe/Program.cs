using Microsoft.Xna.Framework;
using QuickSave.Entity;
using QuickSave.Entity.StardewAdapter;
using StardewValley;
using StardewValley.Monsters;
using System.Text;

var sample = new StardewValley.Object();
var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly;
object root = sample.GetType().GetProperty("NetFields")!.GetValue(sample)!;
object? mod = null;
Action<object> visit = child => { if (child.GetType().FullName == "StardewValley.Mods.ModDataDictionary") mod = child; };
root.GetType().GetMethod("ForEachChild", flags)!.Invoke(root, new object[] { visit });
if (mod is null) throw new Exception("No mod-data node.");
Type mt = mod.GetType();
mt.GetMethod("Add", new[] { typeof(string), typeof(string) })!.Invoke(mod, new object[] { "example:a", "1" });
foreach (object entry in (System.Collections.IEnumerable)mod)
{
    Console.WriteLine("MODENTRY " + entry.GetType().FullName);
    foreach (var prop in entry.GetType().GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public))
        Console.WriteLine("MODPROP " + prop + " value=" + (prop.GetIndexParameters().Length == 0 ? prop.GetValue(entry) : "index"));
    foreach (var field in entry.GetType().GetFields(flags)) Console.WriteLine("MODFIELD " + field + " value=" + field.GetValue(entry));
}
int passed = 0;
int failed = 0;
void Test(string name, Action run)
{
    try { run(); passed++; Console.WriteLine("PASS " + name); }
    catch (Exception error)
    {
        failed++;
        Console.WriteLine("FAIL " + name + ": " + error);
    }
}
void Require(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}
void Reject(Action run)
{
    try { run(); }
    catch (InvalidDataException) { return; }
    throw new Exception("Expected fail-closed rejection.");
}

var keys = new Dictionary<object, string>(ReferenceEqualityComparer.Instance);
var engine = StardewEntityCodecs.CreateEngine(entity => keys.TryGetValue(entity, out string? key)
    ? key : throw new InvalidDataException("Missing persistent key."));
const string scope = "mine:current";
void RoundTrip(object entity, string key)
{
    keys.Add(entity, key);
    EntitySnapshot snapshot = engine.Capture(scope, new[] { entity });
    byte[] bytes = engine.Serialize(snapshot, scope);
    EntitySnapshot decoded = engine.Deserialize(bytes, scope);
    using RestoredEntities restored = engine.Restore(decoded, scope);
    object result = restored.Entities.Values.Single();
    Require(!ReferenceEquals(entity, result) && result.GetType() == entity.GetType(), "Factory must be detached and exact.");
    Require(StardewEntityStateAudit.Inspect(entity) == StardewEntityStateAudit.Inspect(result), "State differs.");
    Require(engine.Identify(scope, result) == snapshot.Entities.Single().Id, "Identity changed.");
}
Test("default object", () => RoundTrip(new StardewValley.Object(), "object:1"));
Test("default NPC", () => RoundTrip(new NPC(), "npc:1"));
Test("default monster", () => RoundTrip(new Monster(), "monster:1"));
Test("object fields", () =>
{
    var entity = new StardewValley.Object();
    StardewRawFields.SetObject(entity, "388", 12, 2, new Vector2(3, 4));
    RoundTrip(entity, "object:2");
});
Test("NPC fields", () =>
{
    var entity = new NPC();
    StardewRawFields.SetActor(entity, "Test", new Vector2(12, 34));
    RoundTrip(entity, "npc:2");
});
Test("monster fields", () =>
{
    var entity = new Monster();
    StardewRawFields.SetActor(entity, "Test", new Vector2(12, 34));
    StardewRawFields.SetHealth(entity, 17);
    RoundTrip(entity, "monster:2");
});
Test("additional CLR scalar", () =>
{
    var entity = new StardewValley.Object();
    typeof(StardewValley.Object).GetField("health", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)!.SetValue(entity, 123456);
    RoundTrip(entity, "object:clr");
});
Test("unknown exact type rejected", () =>
{
    var entity = new UnreviewedObject();
    keys.Add(entity, "object:unknown");
    Reject(() => engine.Capture(scope, new[] { entity }));
});
Test("corrupt fingerprint rejected", () =>
{
    var entity = new NPC();
    keys.Add(entity, "npc:corrupt");
    EntitySnapshot snapshot = engine.Capture(scope, new[] { entity });
    string json = Encoding.UTF8.GetString(engine.Serialize(snapshot, scope));
    string schema = StardewEntityStateAudit.Inspect(entity).Schema;
    json = json.Replace(schema, new string('0', 64), StringComparison.Ordinal);
    Reject(() => engine.Deserialize(Encoding.UTF8.GetBytes(json), scope));
});
Test("duplicate stable keys rejected", () =>
{
    var a = new NPC(); var b = new NPC();
    keys.Add(a, "npc:duplicate"); keys.Add(b, "npc:duplicate");
    Reject(() => engine.Capture(scope, new object[] { a, b }));
});
Test("missing CLR field rejected", () =>
{
    var entity = new NPC(); keys.Add(entity, "npc:missing");
    EntitySnapshot snapshot = engine.Capture(scope, new[] { entity });
    var node = System.Text.Json.Nodes.JsonNode.Parse(snapshot.Entities[0].Payload.GetRawText())!;
    node["ClrScalars"]!.AsArray().RemoveAt(0);
    snapshot.Entities[0] = snapshot.Entities[0] with { Payload = System.Text.Json.JsonSerializer.SerializeToElement(node) };
    Reject(() => engine.Restore(snapshot, scope));
});
Test("mod data round trip", () =>
{
    var entity = new StardewValley.Object();
    StardewModData.Apply(entity, new[] { new ModDataEntry("example:a", "1"), new ModDataEntry("example:b", "2") });
    RoundTrip(entity, "object:moddata");
    Reject(() => StardewModData.Apply(new StardewValley.Object(),
        new[] { new ModDataEntry("duplicate", "1"), new ModDataEntry("duplicate", "2") }));
});
Test("nullable enum network scalar", () =>
{
    var entity = new StardewValley.Object();
    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public
        | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly;
    object? slot = null;
    for (Type? t = entity.GetType(); t is not null && slot is null; t = t.BaseType)
        foreach (var field in t.GetFields(flags))
            if (field.FieldType.IsGenericType && field.FieldType.GetGenericTypeDefinition().FullName == "Netcode.NetNullableEnum`1")
                slot = field.GetValue(entity);
    Require(slot is not null, "Nullable enum field missing.");
    for (Type? t = slot!.GetType(); t is not null; t = t.BaseType)
        foreach (string name in new[] { "value", "previousValue", "targetValue" })
            if (t.GetField(name, flags) is { } field)
            {
                Type valueType = Nullable.GetUnderlyingType(field.FieldType) ?? field.FieldType;
                object value = valueType.IsEnum ? Enum.ToObject(valueType, 1) : 1;
                field.SetValue(slot, value);
            }
    RoundTrip(entity, "object:enum");
});
Test("additional network scalar", () =>
{
    var entity = new StardewValley.Object();
    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
    object slot = typeof(StardewValley.Object).GetField("bigCraftable", flags)!.GetValue(entity)!;
    for (Type? t = slot.GetType(); t is not null; t = t.BaseType)
        foreach (string name in new[] { "value", "previousValue", "targetValue" })
            if (t.GetField(name, flags | System.Reflection.BindingFlags.DeclaredOnly) is { } field)
                field.SetValue(slot, true);
    RoundTrip(entity, "object:scalar");
});
Test("persistent game identity session", () =>
{
    var ids = new PersistentEntityIds(scope);
    EntityEngine game = StardewEntityCodecs.CreateEngine(ids);
    var a = new StardewValley.Object(); var b = new StardewValley.Object();
    string ka = ids.Register(a), kb = ids.Register(b);
    StardewRawFields.SetHeld(a, b);
    var session = ids.Capture(game, new object[] { b, a });
    byte[] bytes = EntitySession.Serialize(game, session);
    using RestoredEntitySession restored = EntitySession.Restore(StardewEntityCodecs.CreateEngine,
        EntitySession.Deserialize(game, bytes));
    var ra = (StardewValley.Object)restored.Entities[new EntityId(scope, "stardew-object", ka)];
    var rb = (StardewValley.Object)restored.Entities[new EntityId(scope, "stardew-object", kb)];
    Require(ReferenceEquals(StardewRawFields.Held(ra), rb) && restored.Ids.GetKey(ra) == ka, "Identity graph lost.");
    Require(restored.Ids.Register(new StardewValley.Object()) != ka, "Identity reused.");
});
Test("held item graph and cycle", () =>
{
    var a = new StardewValley.Object();
    var b = new StardewValley.Object();
    keys.Add(a, "object:a"); keys.Add(b, "object:b");
    StardewRawFields.SetHeld(a, b); StardewRawFields.SetHeld(b, a);
    EntitySnapshot snapshot = engine.Capture(scope, new object[] { a, b });
    byte[] data = engine.Serialize(snapshot, scope);
    using RestoredEntities restored = engine.Restore(engine.Deserialize(data, scope), scope);
    var ra = (StardewValley.Object)restored.Entities[new EntityId(scope, "stardew-object", "object:a")];
    var rb = (StardewValley.Object)restored.Entities[new EntityId(scope, "stardew-object", "object:b")];
    Require(ReferenceEquals(StardewRawFields.Held(ra), rb) && ReferenceEquals(StardewRawFields.Held(rb), ra), "Cycle lost.");
    Require(ReferenceEquals(StardewRawFields.Held(a), b), "Source changed.");
});
Test("external held item rejected", () =>
{
    var a = new StardewValley.Object(); var b = new StardewValley.Object();
    keys.Add(a, "object:external"); StardewRawFields.SetHeld(a, b);
    Reject(() => engine.Capture(scope, new[] { a }));
});
Test("inconsistent held flag rejected", () =>
{
    var a = new StardewValley.Object(); keys.Add(a, "object:flag");
    System.Reflection.FieldInfo flag = typeof(StardewValley.Object).GetField("_hasHeldObject",
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
    flag.SetValue(a, true);
    Reject(() => engine.Capture(scope, new[] { a }));
});
Console.WriteLine($"Stardew adapter tests: passed={passed}, failed={failed}");
return failed == 0 ? 0 : 1;

sealed class UnreviewedObject : StardewValley.Object { }
