using System;
using System.IO;
using StardewValley.Monsters;

namespace QuickSave.Core;

/// <summary>
/// Narrow adapter for exact vanilla Monster subtypes. It restores Health only; position,
/// membership, MaxHealth, facing, and every other captured field must match factory output.
/// </summary>
internal sealed class DungeonMonsterHealthRestoreAdapter : IDungeonEntityRestoreAdapter
{
    private readonly Type runtimeType;

    public DungeonMonsterHealthRestoreAdapter(Type runtimeType)
    {
        this.runtimeType = runtimeType ?? throw new ArgumentNullException(nameof(runtimeType));
        if (!typeof(Monster).IsAssignableFrom(runtimeType)
            || runtimeType.Assembly != typeof(Monster).Assembly)
            throw new ArgumentException("Only exact vanilla Stardew Monster subtypes are supported.", nameof(runtimeType));
    }

    public string Collection => "characters";
    public string RuntimeTypeId => runtimeType.AssemblyQualifiedName
        ?? throw new InvalidOperationException("Monster subtype has no assembly-qualified type identity.");
    public bool AllowsListIndexPayloadDelta => false;

    public void Preflight(object existing, DungeonEntityDto saved)
    {
        Monster monster = RequireMonster(existing, saved);
        int health = DungeonMonsterHealthPayloadDelta.Preflight(
            saved.Payload, DungeonStateCapture.CaptureEntityPayloadJson(monster), saved.Key);
        if (health > monster.MaxHealth)
            throw new InvalidDataException("Saved monster health exceeds the live MaxHealth value.");
    }

    public object CaptureRollback(object existing)
    {
        if (existing == null || existing.GetType() != runtimeType)
            throw new NotSupportedException("Monster health adapter received a different runtime type during rollback capture.");
        return ((Monster)existing).Health;
    }

    public void Apply(object existing, DungeonEntityDto saved)
    {
        Monster monster = RequireMonster(existing, saved);
        int health = DungeonMonsterHealthPayloadDelta.Preflight(
            saved.Payload, DungeonStateCapture.CaptureEntityPayloadJson(monster), saved.Key);
        monster.Health = health;
    }

    public bool Verify(object existing, DungeonEntityDto saved)
    {
        if (existing == null || existing.GetType() != runtimeType)
            return false;
        Monster monster = (Monster)existing;
        return monster.Health == DungeonMonsterHealthPayloadDelta.Preflight(
            saved.Payload, DungeonStateCapture.CaptureEntityPayloadJson(monster), saved.Key)
            && string.Equals(DungeonStateCapture.CaptureEntityPayloadJson(monster), saved.Payload, StringComparison.Ordinal);
    }

    public void Rollback(object existing, object snapshot)
    {
        if (existing == null || existing.GetType() != runtimeType)
            throw new NotSupportedException("Monster health adapter received a different runtime type during rollback.");
        if (snapshot is not int health || health <= 0)
            throw new ArgumentException("Invalid monster health rollback snapshot.", nameof(snapshot));
        ((Monster)existing).Health = health;
    }

    private Monster RequireMonster(object existing, DungeonEntityDto saved)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (saved == null) throw new ArgumentNullException(nameof(saved));
        if (existing.GetType() != runtimeType || saved.Collection != Collection
            || !string.Equals(saved.TypeId, RuntimeTypeId, StringComparison.Ordinal)
            || saved.PayloadFormat != "json")
            throw new NotSupportedException("Monster health adapter identity or payload format mismatch.");
        return (Monster)existing;
    }
}
