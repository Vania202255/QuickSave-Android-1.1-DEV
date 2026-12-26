using System.Text.Json;
using System.Text.Json.Serialization;

namespace QuickSave.Entity;

/// <summary>
/// Base for explicitly registered codecs. TPayload is chosen by application code,
/// never by a type name in the snapshot.
/// </summary>
public abstract class EntityCodec<TEntity, TPayload> : IEntityCodec where TEntity : class
    where TPayload : class
{
    private static readonly JsonSerializerOptions Options = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 32
    };

    public abstract string Kind { get; }
    public abstract int Version { get; }
    public Type RuntimeType => typeof(TEntity);
    protected abstract string ReadKey(TEntity entity);
    protected abstract TPayload ReadPayload(TEntity entity);
    protected abstract void CheckPayload(TPayload payload);
    protected abstract TEntity CreateDetached(EntityId id, TPayload payload);
    protected abstract IReadOnlyDictionary<string, object> ReadLinks(TEntity entity);
    protected abstract void CheckLinks(IReadOnlyDictionary<string, EntityId> references);
    protected abstract void SetLinks(TEntity entity, IReadOnlyDictionary<string, object> references);
    protected virtual void ReleaseDetached(TEntity entity) { }

    private static TPayload Decode(JsonElement payload)
    {
        try
        {
            return payload.Deserialize<TPayload>(Options)
                ?? throw new InvalidDataException("Missing entity payload.");
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("Invalid entity payload.", error);
        }
    }

    public string GetKey(object entity) => ReadKey((TEntity)entity);
    public JsonElement CapturePayload(object entity)
    {
        TPayload payload = ReadPayload((TEntity)entity);
        CheckPayload(payload);
        return JsonSerializer.SerializeToElement(payload, Options);
    }
    public IReadOnlyDictionary<string, object> GetReferences(object entity) => ReadLinks((TEntity)entity);
    public void ValidatePayload(JsonElement payload) => CheckPayload(Decode(payload));
    public void ValidateReferences(IReadOnlyDictionary<string, EntityId> references) => CheckLinks(references);
    public object Create(EntityId id, JsonElement payload)
    {
        TPayload decoded = Decode(payload);
        CheckPayload(decoded);
        return CreateDetached(id, decoded);
    }
    public void BindReferences(object entity, IReadOnlyDictionary<string, object> references) =>
        SetLinks((TEntity)entity, references);
    public void Release(object entity) => ReleaseDetached((TEntity)entity);
}
