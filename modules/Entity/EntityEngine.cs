using System.Text.Json;
using System.Text.Json.Serialization;

namespace QuickSave.Entity;

public sealed class EntityEngine
{
    public const int CurrentSchema = 1;
    private const int MaxEntities = 10_000;
    private const int MaxBytes = 16 * 1024 * 1024;
    private readonly Dictionary<string, IEntityCodec> byKind = new(StringComparer.Ordinal);
    private readonly Dictionary<Type, IEntityCodec> byType = new();
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 32
    };

    public EntityEngine(IEnumerable<IEntityCodec> codecs)
    {
        ArgumentNullException.ThrowIfNull(codecs);
        foreach (IEntityCodec codec in codecs)
        {
            if (codec is null || string.IsNullOrWhiteSpace(codec.Kind)
                || codec.Kind != codec.Kind.Trim() || codec.Version < 1
                || codec.RuntimeType is null || codec.RuntimeType.IsAbstract
                || !byKind.TryAdd(codec.Kind, codec) || !byType.TryAdd(codec.RuntimeType, codec))
                throw new ArgumentException("Invalid or duplicate entity codec.", nameof(codecs));
        }
    }

    public EntityId Identify(string scope, object entity)
    {
        if (entity is null || !byType.TryGetValue(entity.GetType(), out IEntityCodec? codec))
            throw new InvalidDataException("Unregistered runtime entity type.");
        var id = new EntityId(scope, codec.Kind, codec.GetKey(entity));
        id.Validate(scope);
        return id;
    }

    public EntitySnapshot Capture(string scope, IEnumerable<object> entities)
    {
        ArgumentNullException.ThrowIfNull(entities);
        var ids = new Dictionary<object, EntityId>(ReferenceEqualityComparer.Instance);
        var entries = new List<(object Entity, IEntityCodec Codec, EntityId Id)>();
        var unique = new HashSet<EntityId>();
        foreach (object entity in entities)
        {
            if (entity is null || !byType.TryGetValue(entity.GetType(), out IEntityCodec? codec))
                throw new InvalidDataException("Unregistered runtime entity type.");
            if (entries.Count >= MaxEntities)
                throw new InvalidDataException("Entity limit exceeded.");
            var id = new EntityId(scope, codec.Kind, codec.GetKey(entity));
            id.Validate(scope);
            if (!unique.Add(id) || !ids.TryAdd(entity, id))
                throw new InvalidDataException("Duplicate entity identity.");
            entries.Add((entity, codec, id));
        }

        var records = new List<EntityRecord>(entries.Count);
        foreach (var entry in entries.OrderBy(e => e.Id.Kind, StringComparer.Ordinal)
                     .ThenBy(e => e.Id.Key, StringComparer.Ordinal))
        {
            var links = new Dictionary<string, EntityId>(StringComparer.Ordinal);
            foreach (var link in entry.Codec.GetReferences(entry.Entity))
            {
                if (link.Value is null || !ids.TryGetValue(link.Value, out EntityId? target))
                    throw new InvalidDataException("Reference points outside the captured scope.");
                if (!links.TryAdd(link.Key, target))
                    throw new InvalidDataException("Duplicate reference role.");
            }
            records.Add(new EntityRecord(entry.Id, entry.Codec.Version,
                entry.Codec.CapturePayload(entry.Entity).Clone(), links));
        }
        var snapshot = new EntitySnapshot(CurrentSchema, scope, records);
        Validate(snapshot, scope);
        return snapshot;
    }

    public byte[] Serialize(EntitySnapshot snapshot, string scope)
    {
        Validate(snapshot, scope);
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(snapshot, JsonOptions);
        if (bytes.Length > MaxBytes) throw new InvalidDataException("Snapshot is too large.");
        return bytes;
    }

    public EntitySnapshot Deserialize(ReadOnlySpan<byte> bytes, string scope)
    {
        if (bytes.Length == 0 || bytes.Length > MaxBytes)
            throw new InvalidDataException("Invalid snapshot size.");
        try
        {
            using JsonDocument doc = JsonDocument.Parse(bytes.ToArray(), new JsonDocumentOptions { MaxDepth = 32 });
            RejectDuplicateProperties(doc.RootElement);
            EntitySnapshot snapshot = doc.RootElement.Deserialize<EntitySnapshot>(JsonOptions)
                ?? throw new InvalidDataException("Missing snapshot.");
            Validate(snapshot, scope);
            return snapshot;
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("Malformed entity snapshot.", error);
        }
    }

    public void Validate(EntitySnapshot snapshot, string scope)
    {
        if (snapshot is null || snapshot.Schema != CurrentSchema || snapshot.Scope != scope
            || snapshot.Entities is null || snapshot.Entities.Count > MaxEntities)
            throw new InvalidDataException("Invalid entity snapshot header.");
        new EntityId(scope, "scope", "scope").Validate(scope);
        var ids = new HashSet<EntityId>();
        foreach (EntityRecord record in snapshot.Entities)
        {
            if (record is null || record.Id is null || record.References is null)
                throw new InvalidDataException("Missing entity data.");
            record.Id.Validate(scope);
            if (!ids.Add(record.Id)) throw new InvalidDataException("Duplicate entity identity.");
            IEntityCodec codec = GetCodec(record.Id.Kind);
            if (record.Version != codec.Version || record.Payload.ValueKind == JsonValueKind.Undefined)
                throw new InvalidDataException("Unsupported entity payload version.");
            codec.ValidatePayload(record.Payload);
            foreach (var link in record.References)
            {
                if (string.IsNullOrWhiteSpace(link.Key) || link.Key.Length > 128 || link.Value is null)
                    throw new InvalidDataException("Invalid reference role.");
                link.Value.Validate(scope);
            }
            codec.ValidateReferences(record.References);
        }
        foreach (EntityRecord record in snapshot.Entities)
            foreach (EntityId target in record.References.Values)
                if (!ids.Contains(target))
                    throw new InvalidDataException("Dangling entity reference.");
    }

    /// <summary>Builds and verifies a detached graph. The caller owns the returned graph.</summary>
    public RestoredEntities Restore(EntitySnapshot snapshot, string scope)
    {
        Validate(snapshot, scope);
        var created = new List<(IEntityCodec Codec, object Entity)>();
        var objects = new Dictionary<EntityId, object>();
        var seenObjects = new HashSet<object>(ReferenceEqualityComparer.Instance);
        try
        {
            foreach (EntityRecord record in snapshot.Entities)
            {
                IEntityCodec codec = GetCodec(record.Id.Kind);
                object entity = codec.Create(record.Id, record.Payload)
                    ?? throw new InvalidDataException("Factory returned null.");
                if (!seenObjects.Add(entity))
                    throw new InvalidDataException("Factory reused a detached entity.");
                created.Add((codec, entity));
                if (entity.GetType() != codec.RuntimeType || codec.GetKey(entity) != record.Id.Key)
                    throw new InvalidDataException("Factory returned an invalid entity.");
                objects.Add(record.Id, entity);
            }
            foreach (EntityRecord record in snapshot.Entities)
            {
                var links = record.References.ToDictionary(p => p.Key, p => objects[p.Value], StringComparer.Ordinal);
                GetCodec(record.Id.Kind).BindReferences(objects[record.Id], links);
            }

            EntitySnapshot observed = Capture(scope, objects.Values);
            var observedById = observed.Entities.ToDictionary(e => e.Id);
            foreach (EntityRecord expected in snapshot.Entities)
            {
                if (!observedById.TryGetValue(expected.Id, out EntityRecord? actual)
                    || !JsonElement.DeepEquals(expected.Payload, actual.Payload)
                    || expected.References.Count != actual.References.Count
                    || expected.References.Any(p => !actual.References.TryGetValue(p.Key, out EntityId? id) || id != p.Value))
                    throw new InvalidDataException("Restored entity failed verification.");
            }
            return new RestoredEntities(objects, created);
        }
        catch (Exception error)
        {
            List<Exception> failures = Release(created);
            if (failures.Count > 0)
                throw new AggregateException("Detached restore and cleanup failed.", new[] { error }.Concat(failures));
            throw;
        }
    }

    private IEntityCodec GetCodec(string kind) =>
        byKind.TryGetValue(kind, out IEntityCodec? codec) ? codec
            : throw new InvalidDataException("Unknown entity kind.");

    private static void RejectDuplicateProperties(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new InvalidDataException("Duplicate JSON property.");
                RejectDuplicateProperties(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (JsonElement item in element.EnumerateArray()) RejectDuplicateProperties(item);
    }

    internal static List<Exception> Release(List<(IEntityCodec Codec, object Entity)> created)
    {
        var errors = new List<Exception>();
        for (int i = created.Count - 1; i >= 0; i--)
            try { created[i].Codec.Release(created[i].Entity); }
            catch (Exception error) { errors.Add(error); }
        created.Clear();
        return errors;
    }
}

public sealed class RestoredEntities : IDisposable
{
    private readonly List<(IEntityCodec Codec, object Entity)> owned;
    private bool disposed;
    internal RestoredEntities(Dictionary<EntityId, object> entities, List<(IEntityCodec, object)> owned)
    {
        Entities = new System.Collections.ObjectModel.ReadOnlyDictionary<EntityId, object>(entities);
        this.owned = owned;
    }

    public IReadOnlyDictionary<EntityId, object> Entities { get; }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        List<Exception> errors = EntityEngine.Release(owned);
        if (errors.Count > 0) throw new AggregateException("Entity cleanup failed.", errors);
    }
}
