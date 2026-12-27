using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace QuickSave.Entity;

public sealed record EntityCollectionSnapshot(int Schema, EntitySessionSnapshot Session, List<EntityId> Order);

/// <summary>
/// Rollback failed. The caller must inspect the store and retain the staged
/// session until no staged objects remain in the store.
/// </summary>
public sealed class EntityCollectionRestoreException : AggregateException
{
    internal EntityCollectionRestoreException(EntityCollectionRollbackException error, RestoredEntitySession staged)
        : base("Collection rollback failed; staged entities remain owned by this exception.", error) => Staged = staged;
    public RestoredEntitySession Staged { get; }
}

public static class EntityCollectionSession
{
    private const int MaxBytes = 20 * 1024 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 40
    };

    public static EntityCollectionSnapshot Capture(PersistentEntityIds ids, EntityEngine engine,
        IEntityCollectionStore store, IEnumerable<object> graph)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(graph);
        EntityMember[] before = store.Read().ToArray();
        object[] entities = graph.ToArray();
        var objects = new HashSet<object>(entities, ReferenceEqualityComparer.Instance);
        if (objects.Count != entities.Length || before.Length > 10_000)
            throw new InvalidDataException("Duplicate graph entity or excessive collection.");
        var order = new List<EntityId>();
        var seen = new HashSet<EntityId>();
        foreach (EntityMember member in before)
        {
            if (member is null || member.Entity is null || !objects.Contains(member.Entity)
                || engine.Identify(ids.Scope, member.Entity) != member.Id || !seen.Add(member.Id))
                throw new InvalidDataException("Invalid collection member.");
            order.Add(member.Id);
        }
        var session = ids.Capture(engine, entities);
        var result = new EntityCollectionSnapshot(1, session, order);
        Validate(engine, result);
        IReadOnlyList<EntityMember> after = store.Read();
        if (after.Count != before.Length || before.Where((m, i) =>
                after[i] is null || after[i].Id != m.Id || !ReferenceEquals(after[i].Entity, m.Entity)).Any())
            throw new InvalidOperationException("Collection changed during capture.");
        return result;
    }

    public static void Validate(EntityEngine engine, EntityCollectionSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(engine);
        if (snapshot is null || snapshot.Schema != 1 || snapshot.Order is null || snapshot.Order.Count > 10_000)
            throw new InvalidDataException("Invalid collection snapshot.");
        PersistentEntityIds.ValidateSession(engine, snapshot.Session);
        var available = snapshot.Session.Entities.Entities.Select(e => e.Id).ToHashSet();
        var seen = new HashSet<EntityId>();
        foreach (EntityId id in snapshot.Order)
            if (id is null || !available.Contains(id) || !seen.Add(id))
                throw new InvalidDataException("Unknown or duplicate collection identity.");
    }

    public static byte[] Serialize(EntityEngine engine, EntityCollectionSnapshot snapshot)
    {
        Validate(engine, snapshot);
        byte[] session = EntitySession.Serialize(engine, snapshot.Session);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteNumber("Schema", snapshot.Schema);
            writer.WritePropertyName("Session"); writer.WriteRawValue(session);
            writer.WritePropertyName("Order"); JsonSerializer.Serialize(writer, snapshot.Order, Options);
            writer.WriteEndObject();
        }
        if (stream.Length > MaxBytes) throw new InvalidDataException("Collection snapshot is too large.");
        return stream.ToArray();
    }

    public static EntityCollectionSnapshot Deserialize(EntityEngine engine, ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length == 0 || bytes.Length > MaxBytes) throw new InvalidDataException("Invalid collection size.");
        try
        {
            using JsonDocument doc = JsonDocument.Parse(bytes.ToArray(), new JsonDocumentOptions { MaxDepth = 40 });
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)
                    .SequenceEqual(new[] { "Order", "Schema", "Session" }, StringComparer.Ordinal))
                throw new InvalidDataException("Invalid collection envelope.");
            JsonElement order = root.GetProperty("Order");
            if (order.ValueKind != JsonValueKind.Array || order.GetArrayLength() > 10_000)
                throw new InvalidDataException("Invalid collection order.");
            foreach (JsonElement id in order.EnumerateArray())
                if (id.ValueKind != JsonValueKind.Object
                    || !id.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)
                        .SequenceEqual(new[] { "Key", "Kind", "Scope" }, StringComparer.Ordinal))
                    throw new InvalidDataException("Invalid collection identity.");
            var session = EntitySession.Deserialize(engine, Encoding.UTF8.GetBytes(root.GetProperty("Session").GetRawText()));
            var ids = order.Deserialize<List<EntityId>>(Options) ?? throw new InvalidDataException("Missing collection order.");
            var result = new EntityCollectionSnapshot(root.GetProperty("Schema").GetInt32(), session, ids);
            Validate(engine, result);
            return result;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException)
        { throw new InvalidDataException("Malformed collection snapshot.", error); }
    }

    /// <summary>The returned session owns the new entities while they are in the store.</summary>
    public static RestoredEntitySession RestoreAndApply(EntityEngine previousEngine,
        Func<PersistentEntityIds, EntityEngine> createEngine, EntityCollectionSnapshot snapshot, IEntityCollectionStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        Validate(previousEngine, snapshot);
        RestoredEntitySession staged = EntitySession.Restore(createEngine, snapshot.Session);
        try
        {
            var desired = snapshot.Order.Select(id => new EntityMember(id, staged.Entities[id])).ToArray();
            EntityCollectionTransaction.Apply(previousEngine, staged.Engine, snapshot.Session.Identity.Scope, store, desired);
            return staged;
        }
        catch (EntityCollectionRollbackException error)
        {
            throw new EntityCollectionRestoreException(error, staged);
        }
        catch (Exception error)
        {
            try { staged.Dispose(); }
            catch (Exception cleanup) { throw new AggregateException(error, cleanup); }
            throw;
        }
    }
}
