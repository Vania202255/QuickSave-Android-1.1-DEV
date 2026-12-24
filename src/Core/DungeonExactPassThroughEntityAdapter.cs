using System;

namespace QuickSave.Core;

/// <summary>
/// Allows an explicitly registered runtime type to pass through only when its complete
/// captured payload is byte-for-byte identical. This adapter never mutates the target.
/// </summary>
internal sealed class DungeonExactPassThroughEntityAdapter : IDungeonEntityRestoreAdapter
{
    private readonly Type runtimeType;
    private readonly string runtimeTypeId;

    public DungeonExactPassThroughEntityAdapter(string collection, Type runtimeType)
    {
        if (string.IsNullOrWhiteSpace(collection))
            throw new ArgumentException("Entity collection is required.", nameof(collection));
        this.runtimeType = runtimeType ?? throw new ArgumentNullException(nameof(runtimeType));
        runtimeTypeId = runtimeType.AssemblyQualifiedName
            ?? throw new ArgumentException("Runtime type has no assembly-qualified identity.", nameof(runtimeType));
        Collection = collection;
    }

    public string Collection { get; }
    public string RuntimeTypeId => runtimeTypeId;

    public void Preflight(object existing, DungeonEntityDto saved)
    {
        RequireIdentity(existing, saved);
        string current = DungeonStateCapture.CaptureEntityPayloadJson(existing);
        if (!string.Equals(current, saved.Payload, StringComparison.Ordinal))
            throw new NotSupportedException("Exact pass-through entity payload differs at "
                + saved.Collection + "/" + saved.Key);
    }

    public object CaptureRollback(object existing)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (existing.GetType() != runtimeType)
            throw new NotSupportedException("Exact pass-through entity runtime type mismatch.");
        return DungeonStateCapture.CaptureEntityPayloadJson(existing);
    }

    public void Apply(object existing, DungeonEntityDto saved)
    {
        Preflight(existing, saved);
    }

    public bool Verify(object existing, DungeonEntityDto saved)
    {
        if (existing == null || existing.GetType() != runtimeType)
            return false;
        return string.Equals(DungeonStateCapture.CaptureEntityPayloadJson(existing),
            saved.Payload, StringComparison.Ordinal);
    }

    public void Rollback(object existing, object snapshot)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (existing.GetType() != runtimeType)
            throw new NotSupportedException("Exact pass-through entity runtime type mismatch during rollback.");
        if (snapshot is not string payload)
            throw new ArgumentException("Invalid exact pass-through rollback snapshot.", nameof(snapshot));
        if (!string.Equals(DungeonStateCapture.CaptureEntityPayloadJson(existing),
            payload, StringComparison.Ordinal))
            throw new InvalidOperationException("Exact pass-through entity changed during a transaction.");
    }

    private void RequireIdentity(object existing, DungeonEntityDto saved)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (saved == null) throw new ArgumentNullException(nameof(saved));
        if (existing.GetType() != runtimeType || saved.Collection != Collection
            || !string.Equals(saved.TypeId, runtimeTypeId, StringComparison.Ordinal)
            || saved.PayloadFormat != "json")
            throw new NotSupportedException("Exact pass-through entity identity or payload format mismatch.");
    }
}
