using System;
using System.Collections.Generic;
using System.Linq;

namespace QuickSave.Core;

/// <summary>
/// Type-specific entity restore contract. Implementations must never construct arbitrary
/// types from DTO TypeId; they own exact capture, preflight, apply, verify and rollback logic.
/// </summary>
internal interface IDungeonEntityRestoreAdapter
{
    string Collection { get; }
    string RuntimeTypeId { get; }
    void Preflight(object existing, DungeonEntityDto saved);
    object CaptureRollback(object existing);
    void Apply(object existing, DungeonEntityDto saved);
    bool Verify(object existing, DungeonEntityDto saved);
    void Rollback(object existing, object snapshot);
    bool AllowsPositionDelta => false;
    bool AllowsListIndexPayloadDelta => false;
}

/// <summary>
/// Closed allow-list keyed by collection and exact runtime type identity. Missing adapters
/// are rejected during preflight, before any floor or map mutation begins.
/// </summary>
internal sealed class DungeonEntityAdapterRegistry
{
    private readonly Dictionary<string, IDungeonEntityRestoreAdapter> adapters =
        new Dictionary<string, IDungeonEntityRestoreAdapter>(StringComparer.Ordinal);

    public DungeonEntityAdapterRegistry(IEnumerable<IDungeonEntityRestoreAdapter> adapters)
    {
        if (adapters == null) throw new ArgumentNullException(nameof(adapters));
        foreach (IDungeonEntityRestoreAdapter adapter in adapters)
        {
            if (adapter == null || string.IsNullOrWhiteSpace(adapter.Collection)
                || string.IsNullOrWhiteSpace(adapter.RuntimeTypeId))
                throw new ArgumentException("Entity adapter has an empty collection or type identity.", nameof(adapters));
            string key = MakeKey(adapter.Collection, adapter.RuntimeTypeId);
            if (!this.adapters.TryAdd(key, adapter))
                throw new InvalidOperationException("Duplicate dungeon entity adapter registration: " + key);
        }
    }

    public bool TryGet(DungeonEntityDto entity, out IDungeonEntityRestoreAdapter adapter)
    {
        if (entity == null) throw new ArgumentNullException(nameof(entity));
        string key = MakeKey(entity.Collection, entity.TypeId);
        if (adapters.TryGetValue(key, out IDungeonEntityRestoreAdapter? found))
        {
            adapter = found;
            return true;
        }
        adapter = null!;
        return false;
    }

    public IDungeonEntityRestoreAdapter GetRequired(DungeonEntityDto entity)
    {
        if (TryGet(entity, out IDungeonEntityRestoreAdapter adapter))
            return adapter;
        string key = MakeKey(entity.Collection, entity.TypeId);
        throw new NotSupportedException("No safe dungeon entity restore adapter is registered for " + key);
    }

    public void ValidateAll(IEnumerable<DungeonEntityDto> entities)
    {
        if (entities == null) throw new ArgumentNullException(nameof(entities));
        foreach (DungeonEntityDto entity in entities)
            _ = GetRequired(entity);
    }

    private static string MakeKey(string collection, string typeId)
    {
        return collection.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + ":" + collection + "|" + typeId;
    }
}
