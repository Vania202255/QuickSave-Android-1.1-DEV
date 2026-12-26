namespace QuickSave.Entity;

/// <summary>Detached, normalized entities. Keys are supplied by a trusted adapter.</summary>
public abstract class EntityNode(string key)
{
    public string Key { get; } = key;
    public float X { get; set; }
    public float Y { get; set; }
}

public sealed class ObjectNode(string key) : EntityNode(key)
{
    public string ItemId { get; set; } = string.Empty;
    public int Stack { get; set; }
    public int Quality { get; set; }
    public EntityNode? Holder { get; set; }
}

public sealed class NpcNode(string key) : EntityNode(key)
{
    public string Name { get; set; } = string.Empty;
}

public sealed class MonsterNode(string key) : EntityNode(key)
{
    public string MonsterId { get; set; } = string.Empty;
    public int Health { get; set; }
    public EntityNode? Target { get; set; }
}

public sealed class ObjectPayload
{
    public required string ItemId { get; init; }
    public required int Stack { get; init; }
    public required int Quality { get; init; }
    public required float X { get; init; }
    public required float Y { get; init; }
}

public sealed class NpcPayload
{
    public required string Name { get; init; }
    public required float X { get; init; }
    public required float Y { get; init; }
}

public sealed class MonsterPayload
{
    public required string MonsterId { get; init; }
    public required int Health { get; init; }
    public required float X { get; init; }
    public required float Y { get; init; }
}

/// <summary>Explicit whitelist for the normalized model. No game types are constructed.</summary>
public static class StandardEntityCodecs
{
    public static EntityEngine CreateEngine() => new(new IEntityCodec[]
    {
        new ObjectCodec(), new NpcCodec(), new MonsterCodec()
    });

    private static void Position(float x, float y)
    {
        if (!float.IsFinite(x) || !float.IsFinite(y))
            throw new InvalidDataException("Invalid entity position.");
    }

    private static void Text(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 512 || value.Any(char.IsControl))
            throw new InvalidDataException("Invalid entity text.");
    }

    private static IReadOnlyDictionary<string, object> Link(string role, EntityNode? target) =>
        target is null ? new Dictionary<string, object>() : new Dictionary<string, object> { [role] = target };

    private static void CheckLink(IReadOnlyDictionary<string, EntityId> links, string role)
    {
        if (links.Count > 1 || links.Any(p => p.Key != role || (p.Value.Kind != "npc" && p.Value.Kind != "monster")))
            throw new InvalidDataException("Invalid actor reference.");
    }

    private static EntityNode? ReadLink(IReadOnlyDictionary<string, object> links, string role) =>
        links.TryGetValue(role, out object? value) ? value as EntityNode
            ?? throw new InvalidDataException("Invalid actor reference.") : null;

    private sealed class ObjectCodec : EntityCodec<ObjectNode, ObjectPayload>
    {
        public override string Kind => "object";
        public override int Version => 1;
        protected override string ReadKey(ObjectNode entity) => entity.Key;
        protected override ObjectPayload ReadPayload(ObjectNode entity) => new()
        {
            ItemId = entity.ItemId, Stack = entity.Stack, Quality = entity.Quality, X = entity.X, Y = entity.Y
        };
        protected override void CheckPayload(ObjectPayload p)
        {
            Text(p.ItemId); Position(p.X, p.Y);
            if (p.Stack <= 0 || p.Quality is not (0 or 1 or 2 or 4))
                throw new InvalidDataException("Invalid object stack or quality.");
        }
        protected override ObjectNode CreateDetached(EntityId id, ObjectPayload p) =>
            new(id.Key) { ItemId = p.ItemId, Stack = p.Stack, Quality = p.Quality, X = p.X, Y = p.Y };
        protected override IReadOnlyDictionary<string, object> ReadLinks(ObjectNode entity) => Link("holder", entity.Holder);
        protected override void CheckLinks(IReadOnlyDictionary<string, EntityId> links) => CheckLink(links, "holder");
        protected override void SetLinks(ObjectNode entity, IReadOnlyDictionary<string, object> links) =>
            entity.Holder = ReadLink(links, "holder");
    }

    private sealed class NpcCodec : EntityCodec<NpcNode, NpcPayload>
    {
        public override string Kind => "npc";
        public override int Version => 1;
        protected override string ReadKey(NpcNode entity) => entity.Key;
        protected override NpcPayload ReadPayload(NpcNode entity) => new() { Name = entity.Name, X = entity.X, Y = entity.Y };
        protected override void CheckPayload(NpcPayload p) { Text(p.Name); Position(p.X, p.Y); }
        protected override NpcNode CreateDetached(EntityId id, NpcPayload p) =>
            new(id.Key) { Name = p.Name, X = p.X, Y = p.Y };
        protected override IReadOnlyDictionary<string, object> ReadLinks(NpcNode entity) => new Dictionary<string, object>();
        protected override void CheckLinks(IReadOnlyDictionary<string, EntityId> links)
        {
            if (links.Count != 0) throw new InvalidDataException("Unexpected NPC references.");
        }
        protected override void SetLinks(NpcNode entity, IReadOnlyDictionary<string, object> links) { }
    }

    private sealed class MonsterCodec : EntityCodec<MonsterNode, MonsterPayload>
    {
        public override string Kind => "monster";
        public override int Version => 1;
        protected override string ReadKey(MonsterNode entity) => entity.Key;
        protected override MonsterPayload ReadPayload(MonsterNode entity) => new()
        {
            MonsterId = entity.MonsterId, Health = entity.Health, X = entity.X, Y = entity.Y
        };
        protected override void CheckPayload(MonsterPayload p)
        {
            Text(p.MonsterId); Position(p.X, p.Y);
            if (p.Health < 0) throw new InvalidDataException("Invalid monster health.");
        }
        protected override MonsterNode CreateDetached(EntityId id, MonsterPayload p) =>
            new(id.Key) { MonsterId = p.MonsterId, Health = p.Health, X = p.X, Y = p.Y };
        protected override IReadOnlyDictionary<string, object> ReadLinks(MonsterNode entity) => Link("target", entity.Target);
        protected override void CheckLinks(IReadOnlyDictionary<string, EntityId> links) => CheckLink(links, "target");
        protected override void SetLinks(MonsterNode entity, IReadOnlyDictionary<string, object> links) =>
            entity.Target = ReadLink(links, "target");
    }
}
