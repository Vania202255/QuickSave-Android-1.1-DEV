using Microsoft.Xna.Framework;
using QuickSave.Entity;
using QuickSave.Entity.StardewAdapter;
using StardewValley;
using StardewValley.Monsters;
using System.Text;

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
    var entity = new StardewValley.Object { ItemId = "388", Stack = 12, Quality = 2, TileLocation = new Vector2(3, 4) };
    RoundTrip(entity, "object:2");
});
Test("NPC fields", () =>
{
    var entity = new NPC { Name = "Test", Position = new Vector2(12, 34) };
    RoundTrip(entity, "npc:2");
});
Test("monster fields", () =>
{
    var entity = new Monster { Name = "Test", Position = new Vector2(12, 34), Health = 17 };
    RoundTrip(entity, "monster:2");
});
Test("unmapped state rejected", () =>
{
    var entity = new StardewValley.Object { Name = "Unmapped" };
    keys.Add(entity, "object:unmapped");
    Reject(() => engine.Capture(scope, new[] { entity }));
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
Console.WriteLine($"Stardew adapter tests: passed={passed}, failed={failed}");
Console.WriteLine("BEGIN raw fields");
foreach (object owner in new object[] { new NPC(), new Monster() })
{
    for (Type? t = owner.GetType(); t is not null && t != typeof(object); t = t.BaseType)
        foreach (var field in t.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly))
            if (field.Name == "position")
            {
                object? wrapper = field.GetValue(owner);
                Console.WriteLine($"RAW {owner.GetType().Name} {field.DeclaringType}.{field.Name} {wrapper?.GetType()}");
                if (wrapper is null) continue;
                for (Type? w = wrapper.GetType(); w is not null && w != typeof(object); w = w.BaseType)
                    foreach (var item in w.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly))
                    {
                        object? value = item.GetValue(wrapper);
                        Console.WriteLine($"RAWFIELD {w.FullName}.{item.Name} type={item.FieldType.FullName} value={(value is null ? "null" : value is Vector2 || value.GetType().IsPrimitive ? value.ToString() : value.GetType().FullName)}");
                        if (value is null || !value.GetType().FullName!.Contains("NetVector")) continue;
                        for (Type? v = value.GetType(); v is not null && v != typeof(object); v = v.BaseType)
                            foreach (var inner in v.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly))
                            {
                                object? val = inner.GetValue(value);
                                Console.WriteLine($"RAWINNER {v.FullName}.{inner.Name} type={inner.FieldType.FullName} value={(val is null ? "null" : val is Vector2 || val.GetType().IsPrimitive ? val.ToString() : val.GetType().FullName)}");
                            }
                    }
            }
}
Console.WriteLine("BEGIN named fields");
foreach (object owner in new object[] { new StardewValley.Object(), new NPC(), new Monster() })
    for (Type? t = owner.GetType(); t is not null && t != typeof(object); t = t.BaseType)
        foreach (var field in t.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly))
            if (new[] { "stack", "itemid", "quality", "tilelocation", "name", "position", "health" }.Any(n => field.Name.Equals(n, StringComparison.OrdinalIgnoreCase)))
            {
                object? value = field.GetValue(owner);
                Console.WriteLine($"NAMED {owner.GetType().Name} {t.FullName}.{field.Name} type={field.FieldType.FullName} value={value?.GetType().FullName ?? "null"}");
                if (value is null || value.GetType().Assembly != typeof(StardewValley.Object).Assembly) continue;
                for (Type? u = value.GetType(); u is not null && u != typeof(object); u = u.BaseType)
                    foreach (var inner in u.GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly))
                        if (inner.Name is "value" or "previousValue" or "targetValue" or "Field")
                            Console.WriteLine($"NAMEDINNER {u.FullName}.{inner.Name} {inner.FieldType.FullName} {inner.GetValue(value)?.ToString()}");
            }
return failed == 0 ? 0 : 1;

sealed class UnreviewedObject : StardewValley.Object { }
