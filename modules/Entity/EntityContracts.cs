using System.Text.Json;

namespace QuickSave.Entity;

/// <summary>Identity supplied by a reviewed codec using a persistent domain key.</summary>
public sealed record EntityId(string Scope, string Kind, string Key)
{
    internal void Validate(string scope)
    {
        if (Scope != scope || !Valid(Scope) || !Valid(Kind) || !Valid(Key)
            || Key.StartsWith("list-index:", StringComparison.Ordinal))
            throw new InvalidDataException("Invalid or nonpersistent entity identity.");
    }

    private static bool Valid(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 512
        && !value.Any(char.IsControl) && value == value.Trim();
}

public sealed record EntityRecord(
    EntityId Id, int Version, JsonElement Payload, Dictionary<string, EntityId> References);

public sealed record EntitySnapshot(int Schema, string Scope, List<EntityRecord> Entities);

/// <summary>
/// A registered codec is trusted code. Creation must return a new detached object;
/// it must not access global game state. Keys must survive payload changes.
/// </summary>
public interface IEntityCodec
{
    string Kind { get; }
    int Version { get; }
    Type RuntimeType { get; }
    string GetKey(object entity);
    JsonElement CapturePayload(object entity);
    IReadOnlyDictionary<string, object> GetReferences(object entity);
    void ValidatePayload(JsonElement payload);
    void ValidateReferences(IReadOnlyDictionary<string, EntityId> references);
    object Create(EntityId id, JsonElement payload);
    void BindReferences(object entity, IReadOnlyDictionary<string, object> references);
    void Release(object entity);
}
