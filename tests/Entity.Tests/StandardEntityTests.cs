using System.Text.Json;
using QuickSave.Entity;

internal static class StandardEntityTests
{
    public static void RoundTrip()
    {
        var engine = StandardEntityCodecs.CreateEngine();
        var npc = new NpcNode("npc-1") { Name = "Abigail", X = 1, Y = 2 };
        var monster = new MonsterNode("spawn-1") { MonsterId = "slime", Health = 7, Target = npc };
        var item = new ObjectNode("tile-3-4") { ItemId = "(O)72", Stack = 2, Quality = 1, Holder = monster };
        var snap = engine.Capture("mine:12", new EntityNode[] { item, monster, npc });
        using var result = engine.Restore(engine.Deserialize(engine.Serialize(snap, "mine:12"), "mine:12"), "mine:12");
        var copy = (ObjectNode)result.Entities[new EntityId("mine:12", "object", "tile-3-4")];
        var target = ((MonsterNode)copy.Holder!).Target as NpcNode;
        if (ReferenceEquals(copy, item) || copy.Stack != 2 || target?.Name != "Abigail")
            throw new Exception("Normalized graph mismatch.");
    }

    public static void RejectInvalidPayloads()
    {
        var engine = StandardEntityCodecs.CreateEngine();
        var item = new ObjectNode("tile") { ItemId = "72", Stack = 0 };
        Reject(() => engine.Capture("floor", new object[] { item }));
        item.Stack = 1; item.X = float.NaN;
        Reject(() => engine.Capture("floor", new object[] { item }));
        item.X = 0;
        var snapshot = engine.Capture("floor", new object[] { item });
        snapshot.Entities[0] = snapshot.Entities[0] with
        {
            Payload = JsonSerializer.SerializeToElement(new { ItemId = "72", Stack = 1, Quality = 0, X = 0, Y = 0, Extra = 1 })
        };
        Reject(() => engine.Validate(snapshot, "floor"));
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new Exception("Expected invalid data rejection.");
    }
}
