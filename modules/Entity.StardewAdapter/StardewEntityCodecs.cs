using Microsoft.Xna.Framework;
using QuickSave.Entity;
using StardewValley;
using StardewValley.Monsters;
using System.Runtime.CompilerServices;

namespace QuickSave.Entity.StardewAdapter;

public sealed class ObjectState
{
    public required string? ItemId { get; init; }
    public required int Stack { get; init; }
    public required int Quality { get; init; }
    public required float X { get; init; }
    public required float Y { get; init; }
    public required StardewStateFingerprint Fingerprint { get; init; }
    public required List<NetScalarState> Scalars { get; init; }
    public required List<NetScalarState> ClrScalars { get; init; }
    public required List<ModDataEntry> ModData { get; init; }
}

public sealed class ActorState
{
    public required string? Name { get; init; }
    public required float X { get; init; }
    public required float Y { get; init; }
    public required int? Health { get; init; }
    public required StardewStateFingerprint Fingerprint { get; init; }
    public required List<NetScalarState> Scalars { get; init; }
    public required List<NetScalarState> ClrScalars { get; init; }
    public required List<ModDataEntry> ModData { get; init; }
}

/// <summary>
/// Standalone adapters for exact vanilla base types. A caller must supply persistent
/// identities for live entities. No collection index or runtime hash is used.
/// Only states reproducible by the explicit factories and projections are accepted.
/// </summary>
public static class StardewEntityCodecs
{
    public static EntityEngine CreateEngine(Func<object, string> persistentKey)
    {
        ArgumentNullException.ThrowIfNull(persistentKey);
        return new EntityEngine(ReviewCodecs(new Keys(persistentKey)));
    }

    public static EntityEngine CreateEngine(PersistentEntityIds identities)
    {
        ArgumentNullException.ThrowIfNull(identities);
        return new EntityEngine(identities.Wrap(ReviewCodecs(new Keys(identities.GetKey))));
    }

    private static IEntityCodec[] ReviewCodecs(Keys keys) => new IEntityCodec[]
    {
        new ObjectCodec(keys), new NpcCodec(keys), new MonsterCodec(keys)
    };

    private sealed record Key(string Value);
    private sealed class Keys(Func<object, string> resolve)
    {
        private readonly ConditionalWeakTable<object, Key> restored = new();
        public string Read(object entity) => restored.TryGetValue(entity, out Key? key) ? key.Value : resolve(entity);
        public void Assign(object entity, string key) => restored.Add(entity, new Key(key));
    }

    private static void Check(float x, float y, StardewStateFingerprint? fingerprint, string schema)
    {
        static bool Digest(string? s) => s is { Length: 64 } && s.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
        if (!float.IsFinite(x) || !float.IsFinite(y) || fingerprint is null
            || fingerprint.Schema != schema || !Digest(fingerprint.Network) || !Digest(fingerprint.Clr))
            throw new InvalidDataException("Invalid or unsupported Stardew entity state.");
    }

    private const string ObjectSchema = "31d47319ed01b31eb0e5681f7db0a0da6c24cb1e33b346ec9a43c2a67470ee10";
    private const string NpcSchema = "c052085e36befa2b010d4cdf39224ab99431bc3af81f8c6cf5ec81e2ea4e571d";
    private const string MonsterSchema = "7061470258c9682598e377c91fb307629458f6d2357b14f2dbed2b7b15fd15ae";

    private static void Verify(object entity, StardewStateFingerprint expected)
    {
        if (StardewEntityStateAudit.Inspect(entity) != expected)
            throw new InvalidDataException("Entity state cannot be reproduced by the reviewed factory.");
    }

    private abstract class Base<TEntity, TPayload>(Keys keys) : EntityCodec<TEntity, TPayload>
        where TEntity : class where TPayload : class
    {
        public override int Version => 1;
        protected override string ReadKey(TEntity entity) => keys.Read(entity);
        protected void Assign(TEntity entity, EntityId id) => keys.Assign(entity, id.Key);
        protected override IReadOnlyDictionary<string, object> ReadLinks(TEntity entity) => new Dictionary<string, object>();
        protected override void CheckLinks(IReadOnlyDictionary<string, EntityId> links)
        {
            if (links.Count != 0) throw new InvalidDataException("Unreviewed Stardew entity references.");
        }
        protected override void SetLinks(TEntity entity, IReadOnlyDictionary<string, object> links)
        {
            if (links.Count != 0) throw new InvalidDataException("Unreviewed Stardew entity references.");
        }
    }

    private sealed class ObjectCodec(Keys keys) : Base<StardewValley.Object, ObjectState>(keys)
    {
        public override string Kind => "stardew-object";
        protected override ObjectState ReadPayload(StardewValley.Object entity)
        {
            Vector2 pos = StardewRawFields.ObjectPosition(entity);
            var state = new ObjectState { ItemId = StardewRawFields.ItemId(entity), Stack = StardewRawFields.Stack(entity), Quality = StardewRawFields.Quality(entity),
                X = pos.X, Y = pos.Y, Fingerprint = StardewEntityStateAudit.Inspect(entity),
                Scalars = StardewScalarFields.Read(entity), ClrScalars = StardewClrFields.Read(entity), ModData = StardewModData.Read(entity) };
            CheckPayload(state);
            _ = Build(state); // Prove the projection is complete before accepting a capture.
            return state;
        }
        protected override void CheckPayload(ObjectState p)
        {
            Check(p.X, p.Y, p.Fingerprint, ObjectSchema);
            StardewScalarFields.Validate(p.Scalars);
            StardewScalarFields.Validate(p.ClrScalars);
        StardewModData.Validate(p.ModData);
            if (p.ItemId is { Length: > 512 } || p.ItemId?.Any(char.IsControl) == true
                || p.Stack < 0 || p.Quality is not (0 or 1 or 2 or 4))
                throw new InvalidDataException("Invalid object fields.");
        }
        private static StardewValley.Object Build(ObjectState p)
        {
            var entity = new StardewValley.Object();
            StardewScalarFields.Apply(entity, p.Scalars);
            StardewClrFields.Apply(entity, p.ClrScalars);
            StardewModData.Apply(entity, p.ModData);
            StardewRawFields.SetObject(entity, p.ItemId, p.Stack, p.Quality, new Vector2(p.X, p.Y));
            Verify(entity, p.Fingerprint);
            return entity;
        }
        protected override IReadOnlyDictionary<string, object> ReadLinks(StardewValley.Object entity) =>
            StardewRawFields.Held(entity) is { } held
                ? new Dictionary<string, object> { ["held-object"] = held } : new Dictionary<string, object>();
        protected override void CheckLinks(IReadOnlyDictionary<string, EntityId> links)
        {
            if (links.Count > 1 || links.Any(p => p.Key != "held-object" || p.Value.Kind != "stardew-object"))
                throw new InvalidDataException("Unreviewed held-object reference.");
        }
        protected override void SetLinks(StardewValley.Object entity, IReadOnlyDictionary<string, object> links)
        {
            if (links.Count == 0) { StardewRawFields.SetHeld(entity, null); return; }
            if (links.Count != 1 || !links.TryGetValue("held-object", out object? target)
                || target.GetType() != typeof(StardewValley.Object))
                throw new InvalidDataException("Invalid held-object reference.");
            StardewRawFields.SetHeld(entity, (StardewValley.Object)target);
        }
        protected override StardewValley.Object CreateDetached(EntityId id, ObjectState p)
        {
            var entity = Build(p);
            Assign(entity, id);
            return entity;
        }
    }

    private static ActorState ReadActor(NPC entity, int? health)
    {
        Vector2 pos = StardewRawFields.ActorPosition(entity);
        return new ActorState { Name = StardewRawFields.ActorName(entity), X = pos.X, Y = pos.Y, Health = health,
            Fingerprint = StardewEntityStateAudit.Inspect(entity), Scalars = StardewScalarFields.Read(entity), ClrScalars = StardewClrFields.Read(entity), ModData = StardewModData.Read(entity) };
    }

    private static void SetActor(NPC entity, ActorState p)
    {
        StardewRawFields.SetActor(entity, p.Name, new Vector2(p.X, p.Y));
    }

    private static void CheckActor(ActorState p, string schema, bool monster)
    {
        Check(p.X, p.Y, p.Fingerprint, schema);
        StardewScalarFields.Validate(p.Scalars);
            StardewScalarFields.Validate(p.ClrScalars);
        StardewModData.Validate(p.ModData);
        if (p.Name is { Length: > 512 } || p.Name?.Any(char.IsControl) == true
            || (monster ? p.Health is null or < 0 : p.Health is not null))
            throw new InvalidDataException("Invalid actor fields.");
    }

    private sealed class NpcCodec(Keys keys) : Base<NPC, ActorState>(keys)
    {
        public override string Kind => "stardew-npc";
        protected override ActorState ReadPayload(NPC entity)
        {
            ActorState state = ReadActor(entity, null);
            CheckPayload(state);
            var probe = new NPC();
            StardewScalarFields.Apply(probe, state.Scalars);
            StardewClrFields.Apply(probe, state.ClrScalars);
            StardewModData.Apply(probe, state.ModData);
            SetActor(probe, state);
            Verify(probe, state.Fingerprint);
            return state;
        }
        protected override void CheckPayload(ActorState p) => CheckActor(p, NpcSchema, false);
        protected override NPC CreateDetached(EntityId id, ActorState p)
        {
            var entity = new NPC();
            StardewScalarFields.Apply(entity, p.Scalars);
            StardewClrFields.Apply(entity, p.ClrScalars);
            StardewModData.Apply(entity, p.ModData);
            SetActor(entity, p);
            Verify(entity, p.Fingerprint);
            Assign(entity, id);
            return entity;
        }
    }

    private sealed class MonsterCodec(Keys keys) : Base<Monster, ActorState>(keys)
    {
        public override string Kind => "stardew-monster";
        protected override ActorState ReadPayload(Monster entity)
        {
            ActorState state = ReadActor(entity, StardewRawFields.Health(entity));
            CheckPayload(state);
            var probe = new Monster();
            StardewScalarFields.Apply(probe, state.Scalars);
            StardewClrFields.Apply(probe, state.ClrScalars);
            StardewModData.Apply(probe, state.ModData);
            SetActor(probe, state);
            StardewRawFields.SetHealth(probe, state.Health!.Value);
            Verify(probe, state.Fingerprint);
            return state;
        }
        protected override void CheckPayload(ActorState p) => CheckActor(p, MonsterSchema, true);
        protected override Monster CreateDetached(EntityId id, ActorState p)
        {
            var entity = new Monster();
            StardewScalarFields.Apply(entity, p.Scalars);
            StardewClrFields.Apply(entity, p.ClrScalars);
            StardewModData.Apply(entity, p.ModData);
            SetActor(entity, p);
            StardewRawFields.SetHealth(entity, p.Health!.Value);
            Verify(entity, p.Fingerprint);
            Assign(entity, id);
            return entity;
        }
    }
}
