using System;
using StardewValley.Monsters;

namespace QuickSave.Core;

/// <summary>
/// Restores full NetFields state for one exact vanilla Monster instance already created by
/// the dungeon factory. Collection membership and list order must match the snapshot; this
/// adapter never creates, removes, or reorders monsters.
/// </summary>
internal sealed class DungeonMonsterNetFieldsRestoreAdapter : IDungeonEntityRestoreAdapter
{
    private readonly Type runtimeType;

    public DungeonMonsterNetFieldsRestoreAdapter(Type runtimeType)
    {
        this.runtimeType = runtimeType ?? throw new ArgumentNullException(nameof(runtimeType));
        if (!typeof(Monster).IsAssignableFrom(runtimeType)
            || runtimeType.IsAbstract
            || runtimeType.Assembly != typeof(Monster).Assembly)
            throw new ArgumentException("Only exact concrete vanilla Monster types can be registered.", nameof(runtimeType));
    }

    public string Collection => "characters";
    public string RuntimeTypeId => runtimeType.AssemblyQualifiedName
        ?? throw new InvalidOperationException("Monster runtime type has no assembly-qualified identity.");
    public bool AllowsPositionDelta => true;
    public bool AllowsListIndexPayloadDelta => true;

    public void Preflight(object existing, DungeonEntityDto saved)
    {
        Monster monster = RequireMonster(existing, saved);
        DungeonMonsterNetFieldsCodec.ValidateFor(monster, saved);
    }

    public object CaptureRollback(object existing)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (existing.GetType() != runtimeType)
            throw new NotSupportedException("Monster rollback received a different exact runtime type.");
        return DungeonMonsterNetFieldsCodec.Capture((Monster)existing);
    }

    public void Apply(object existing, DungeonEntityDto saved)
    {
        Monster monster = RequireMonster(existing, saved);
        DungeonMonsterNetFieldsCodec.Restore(monster, DungeonMonsterNetFieldsCodec.FromDto(saved));
    }

    public bool Verify(object existing, DungeonEntityDto saved)
    {
        if (existing == null || existing.GetType() != runtimeType || saved == null)
            return false;
        DungeonNetFieldsSnapshot current = DungeonMonsterNetFieldsCodec.Capture((Monster)existing);
        if (!string.Equals(current.Schema, saved.NetworkStateSchema, StringComparison.Ordinal)
            || !string.Equals(current.Sha256, saved.NetworkStateSha256, StringComparison.Ordinal)
            || !string.Equals(current.Payload, saved.NetworkStatePayload, StringComparison.Ordinal))
            return false;
        return string.Equals(
            DungeonStateCapture.CaptureEntityPayloadJson(existing),
            saved.Payload,
            StringComparison.Ordinal);
    }

    public void Rollback(object existing, object snapshot)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (existing.GetType() != runtimeType)
            throw new NotSupportedException("Monster rollback received a different exact runtime type.");
        if (snapshot is not DungeonNetFieldsSnapshot network)
            throw new ArgumentException("Invalid Monster NetFields rollback snapshot.", nameof(snapshot));
        DungeonMonsterNetFieldsCodec.Restore((Monster)existing, network);
    }

    private Monster RequireMonster(object existing, DungeonEntityDto saved)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (saved == null) throw new ArgumentNullException(nameof(saved));
        if (existing.GetType() != runtimeType
            || saved.Collection != Collection
            || !string.Equals(saved.TypeId, RuntimeTypeId, StringComparison.Ordinal)
            || saved.PayloadFormat != "json"
            || !DungeonEntityStableIdentity.IsListIndex(saved.Key))
            throw new NotSupportedException("Monster adapter identity, collection, or payload format mismatch.");
        return (Monster)existing;
    }
}
