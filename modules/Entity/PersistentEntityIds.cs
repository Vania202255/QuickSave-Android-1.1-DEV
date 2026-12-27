using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace QuickSave.Entity;

/// <summary>Persist with the entity snapshot. Keys below Next are never reused.</summary>
public sealed record EntityIdentityCursor(int Schema, string Scope, ulong Next);
public sealed record EntitySessionSnapshot(EntityIdentityCursor Identity, EntitySnapshot Entities);

/// <summary>
/// Scoped identity allocation. Register live objects explicitly before capture,
/// then use GetKey as the codec's identity provider. Object references are only
/// used within this session. The cursor and entity IDs carry identity across saves.
/// </summary>
public sealed class PersistentEntityIds
{
    private readonly object gate = new();
    private readonly Dictionary<object, string> byObject = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, object> byKey = new(StringComparer.Ordinal);
    private ulong next;

    public PersistentEntityIds(string scope) : this(new EntityIdentityCursor(1, scope, 1)) { }
    private PersistentEntityIds(EntityIdentityCursor cursor)
    {
        ValidateCursor(cursor);
        Scope = cursor.Scope;
        next = cursor.Next;
    }

    public string Scope { get; }

    public string Register(object entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        lock (gate)
        {
            if (byObject.TryGetValue(entity, out string? existing)) return existing;
            if (next == ulong.MaxValue) throw new InvalidOperationException("Entity identity space exhausted.");
            string key = Format(next++);
            byObject.Add(entity, key);
            byKey.Add(key, entity);
            return key;
        }
    }

    public string GetKey(object entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        lock (gate)
            return byObject.TryGetValue(entity, out string? key) ? key
                : throw new InvalidDataException("Entity has no registered persistent identity.");
    }

    public bool Unregister(object entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        lock (gate)
        {
            if (!byObject.Remove(entity, out string? key)) return false;
            byKey.Remove(key);
            return true;
        }
    }

    /// <summary>Wrap reviewed codecs so detached factories bind their restored IDs before verification.</summary>
    public IReadOnlyList<IEntityCodec> Wrap(IEnumerable<IEntityCodec> codecs) =>
        (codecs ?? throw new ArgumentNullException(nameof(codecs))).Select(codec => (IEntityCodec)new IdentityCodec(this,
            codec ?? throw new ArgumentException("Missing codec.", nameof(codecs)))).ToArray();

    public EntitySessionSnapshot Capture(EntityEngine engine, IEnumerable<object> entities)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(entities);
        lock (gate)
        {
            object[] members = entities.ToArray();
            foreach (object member in members)
                if (engine.Identify(Scope, member).Key != GetKey(member))
                    throw new InvalidDataException("Codec did not use the registered identity.");
            EntitySnapshot snapshot = engine.Capture(Scope, members);
            foreach (EntityRecord record in snapshot.Entities)
                if (!byKey.ContainsKey(record.Id.Key))
                    throw new InvalidDataException("Codec did not use the registered identity.");
            return new EntitySessionSnapshot(new EntityIdentityCursor(1, Scope, next), snapshot);
        }
    }

    internal static void ValidateSession(EntityEngine engine, EntitySessionSnapshot snapshot)
    {
        if (snapshot is null || snapshot.Entities is null || snapshot.Identity is null)
            throw new InvalidDataException("Missing identity session.");
        ValidateCursor(snapshot.Identity);
        engine.Validate(snapshot.Entities, snapshot.Identity.Scope);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (EntityRecord record in snapshot.Entities.Entities)
        {
            ulong number = Parse(record.Id.Key);
            if (number >= snapshot.Identity.Next || !keys.Add(record.Id.Key))
                throw new InvalidDataException("Duplicate identity or invalid identity cursor.");
        }
    }

    internal static PersistentEntityIds Resume(EntityIdentityCursor cursor,
        IReadOnlyDictionary<EntityId, object> entities)
    {
        var result = new PersistentEntityIds(cursor);
        foreach (var pair in entities)
        {
            ulong number = Parse(pair.Key.Key);
            if (pair.Key.Scope != cursor.Scope || number >= cursor.Next
                || !result.byKey.TryAdd(pair.Key.Key, pair.Value)
                || !result.byObject.TryAdd(pair.Value, pair.Key.Key))
                throw new InvalidDataException("Invalid restored identity binding.");
        }
        return result;
    }

    internal void BindRestored(PersistentEntityIds source)
    {
        lock (gate)
        {
            if (Scope != source.Scope || next != source.next || byObject.Count > source.byObject.Count
                || byObject.Any(p => !source.byObject.TryGetValue(p.Key, out string? key) || key != p.Value))
                throw new InvalidDataException("Identity ledger changed during restore.");
            foreach (var pair in source.byObject) byObject.TryAdd(pair.Key, pair.Value);
            foreach (var pair in source.byKey) byKey.TryAdd(pair.Key, pair.Value);
        }
    }

    private void Attach(EntityId id, object entity)
    {
        lock (gate)
        {
            ulong number = Parse(id.Key);
            if (id.Scope != Scope || number >= next || byKey.ContainsKey(id.Key) || byObject.ContainsKey(entity))
                throw new InvalidDataException("Invalid detached identity.");
            byKey.Add(id.Key, entity);
            byObject.Add(entity, id.Key);
        }
    }

    private sealed class IdentityCodec(PersistentEntityIds ids, IEntityCodec inner) : IEntityCodec
    {
        public string Kind => inner.Kind;
        public int Version => inner.Version;
        public Type RuntimeType => inner.RuntimeType;
        public string GetKey(object entity) => ids.GetKey(entity);
        public System.Text.Json.JsonElement CapturePayload(object entity) => inner.CapturePayload(entity);
        public IReadOnlyDictionary<string, object> GetReferences(object entity) => inner.GetReferences(entity);
        public void ValidatePayload(JsonElement payload) => inner.ValidatePayload(payload);
        public void ValidateReferences(IReadOnlyDictionary<string, EntityId> references) => inner.ValidateReferences(references);
        public object Create(EntityId id, JsonElement payload)
        {
            object entity = inner.Create(id, payload) ?? throw new InvalidDataException("Factory returned null.");
            try { ids.Attach(id, entity); }
            catch (Exception error)
            {
                try { inner.Release(entity); }
                catch (Exception cleanup) { throw new AggregateException(error, cleanup); }
                throw;
            }
            return entity;
        }
        public void BindReferences(object entity, IReadOnlyDictionary<string, object> references) =>
            inner.BindReferences(entity, references);
        public void Release(object entity)
        {
            try { inner.Release(entity); }
            finally { ids.Unregister(entity); }
        }
    }

    private static void ValidateCursor(EntityIdentityCursor cursor)
    {
        if (cursor is null || cursor.Schema != 1 || cursor.Next == 0)
            throw new InvalidDataException("Invalid entity identity cursor.");
        new EntityId(cursor.Scope, "scope", "scope").Validate(cursor.Scope);
    }

    private static string Format(ulong number) => "e:" + number.ToString("x16", CultureInfo.InvariantCulture);
    private static ulong Parse(string key)
    {
        if (key is null || key.Length != 18 || !key.StartsWith("e:", StringComparison.Ordinal)
            || !ulong.TryParse(key.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong number)
            || number == 0 || Format(number) != key)
            throw new InvalidDataException("Invalid persistent identity key.");
        return number;
    }
}

public sealed class RestoredEntitySession : IDisposable
{
    private readonly RestoredEntities graph;
    internal RestoredEntitySession(PersistentEntityIds ids, EntityEngine engine, RestoredEntities graph)
    {
        Ids = ids;
        Engine = engine;
        this.graph = graph;
    }
    public PersistentEntityIds Ids { get; }
    public EntityEngine Engine { get; }
    public IReadOnlyDictionary<EntityId, object> Entities => graph.Entities;
    public void Dispose() => graph.Dispose();
}

public static class EntitySession
{
    private const int MaxBytes = 17 * 1024 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 40
    };

    public static byte[] Serialize(EntityEngine engine, EntitySessionSnapshot snapshot)
    {
        PersistentEntityIds.ValidateSession(engine, snapshot);
        byte[] entities = engine.Serialize(snapshot.Entities, snapshot.Identity.Scope);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WritePropertyName("Identity");
            JsonSerializer.Serialize(writer, snapshot.Identity, Options);
            writer.WritePropertyName("Entities");
            writer.WriteRawValue(entities);
            writer.WriteEndObject();
        }
        if (stream.Length > MaxBytes) throw new InvalidDataException("Entity session is too large.");
        return stream.ToArray();
    }

    public static EntitySessionSnapshot Deserialize(EntityEngine engine, ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length == 0 || bytes.Length > MaxBytes) throw new InvalidDataException("Invalid session size.");
        try
        {
            using JsonDocument doc = JsonDocument.Parse(bytes.ToArray(), new JsonDocumentOptions { MaxDepth = 40 });
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)
                    .SequenceEqual(new[] { "Entities", "Identity" }, StringComparer.Ordinal))
                throw new InvalidDataException("Invalid session envelope.");
            JsonElement identity = root.GetProperty("Identity");
            if (identity.ValueKind != JsonValueKind.Object
                || !identity.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)
                    .SequenceEqual(new[] { "Next", "Schema", "Scope" }, StringComparer.Ordinal))
                throw new InvalidDataException("Invalid identity cursor.");
            EntityIdentityCursor cursor = identity.Deserialize<EntityIdentityCursor>(Options)
                ?? throw new InvalidDataException("Missing identity cursor.");
            EntitySnapshot entities = engine.Deserialize(Encoding.UTF8.GetBytes(root.GetProperty("Entities").GetRawText()), cursor.Scope);
            var result = new EntitySessionSnapshot(cursor, entities);
            PersistentEntityIds.ValidateSession(engine, result);
            return result;
        }
        catch (JsonException error) { throw new InvalidDataException("Malformed entity session.", error); }
    }

    public static RestoredEntitySession Restore(Func<PersistentEntityIds, EntityEngine> createEngine,
        EntitySessionSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(createEngine);
        if (snapshot?.Identity is null) throw new InvalidDataException("Missing identity cursor.");
        // Validate the cursor before constructing the engine or any entity.
        var empty = PersistentEntityIds.Resume(snapshot.Identity, new Dictionary<EntityId, object>());
        EntityEngine engine = createEngine(empty) ?? throw new InvalidDataException("Missing entity engine.");
        PersistentEntityIds.ValidateSession(engine, snapshot);
        RestoredEntities graph = engine.Restore(snapshot.Entities, snapshot.Identity.Scope);
        try
        {
            PersistentEntityIds ids = PersistentEntityIds.Resume(snapshot.Identity, graph.Entities);
            // The engine must resolve new live objects through the same ledger.
            // Resume into the ledger supplied to the factory.
            empty.BindRestored(ids);
            return new RestoredEntitySession(empty, engine, graph);
        }
        catch (Exception error)
        {
            try { graph.Dispose(); }
            catch (Exception cleanup) { throw new AggregateException(error, cleanup); }
            throw;
        }
    }
}
