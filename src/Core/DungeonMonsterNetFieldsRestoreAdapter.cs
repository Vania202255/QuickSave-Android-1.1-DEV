using System;
using System.Text.Json;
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
    private readonly string expectedFloorName;

    public DungeonMonsterNetFieldsRestoreAdapter(Type runtimeType, string expectedFloorName)
    {
        this.runtimeType = runtimeType ?? throw new ArgumentNullException(nameof(runtimeType));
        this.expectedFloorName = string.IsNullOrWhiteSpace(expectedFloorName)
            ? throw new ArgumentException("Expected generated floor name is required.", nameof(expectedFloorName))
            : expectedFloorName;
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
        Monster monster = (Monster)existing;
        EnsureCurrentFloor(monster);
        return DungeonMonsterNetFieldsCodec.Capture(monster);
    }

    public void Apply(object existing, DungeonEntityDto saved)
    {
        Monster monster = RequireMonster(existing, saved);
        DungeonMonsterNetFieldsCodec.Restore(monster, DungeonMonsterNetFieldsCodec.FromDto(saved));
        EnsureCurrentFloor(monster);
    }

    public bool Verify(object existing, DungeonEntityDto saved)
    {
        if (existing == null || existing.GetType() != runtimeType || saved == null)
            return false;
        Monster monster = (Monster)existing;
        try { EnsureSavedAndCurrentFloor(monster, saved); }
        catch (Exception) { return false; }
        DungeonNetFieldsSnapshot current = DungeonMonsterNetFieldsCodec.Capture(monster);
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
        EnsureCurrentFloor((Monster)existing);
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
        Monster monster = (Monster)existing;
        EnsureSavedAndCurrentFloor(monster, saved);
        return monster;
    }

    private void EnsureCurrentFloor(Monster monster)
    {
        string currentName = monster.currentLocation?.NameOrUniqueName ?? string.Empty;
        if (!string.Equals(currentName, expectedFloorName, StringComparison.Ordinal))
            throw new NotSupportedException("Monster NetLocationRef does not point to the expected generated floor: "
                + expectedFloorName);
    }

    private void EnsureSavedAndCurrentFloor(Monster monster, DungeonEntityDto saved)
    {
        EnsureCurrentFloor(monster);
        using JsonDocument document = JsonDocument.Parse(saved.Payload);
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("currentLocationRef", out JsonElement locationRef)
            || locationRef.ValueKind != JsonValueKind.Object
            || !locationRef.TryGetProperty("locationName", out JsonElement locationName)
            || locationName.ValueKind != JsonValueKind.String
            || !string.Equals(locationName.GetString(), expectedFloorName, StringComparison.Ordinal)
            || !locationRef.TryGetProperty("isStructure", out JsonElement isStructure)
            || isStructure.ValueKind != JsonValueKind.False)
            throw new NotSupportedException("Saved Monster NetLocationRef context does not match the generated floor: "
                + expectedFloorName);
    }
}
