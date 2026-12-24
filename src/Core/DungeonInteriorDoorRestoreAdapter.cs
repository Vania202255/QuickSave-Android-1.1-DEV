using System;
using System.Globalization;

namespace QuickSave.Core;

/// <summary>
/// Restores the open bit on an exact existing InteriorDoor field. It never creates,
/// removes, or repositions doors; map cell restoration and this bit share the floor rollback.
/// </summary>
internal sealed class DungeonInteriorDoorRestoreAdapter : IDungeonEntityRestoreAdapter
{
    public string Collection => "interiorDoors";
    public string RuntimeTypeId => typeof(StardewValley.InteriorDoor).AssemblyQualifiedName
        ?? throw new InvalidOperationException("InteriorDoor has no assembly-qualified type identity.");

    public void Preflight(object existing, DungeonEntityDto saved)
    {
        StardewValley.InteriorDoor door = RequireDoor(existing, saved);
        _ = DungeonInteriorDoorPayloadDelta.Preflight(saved.Payload,
            DungeonStateCapture.CaptureEntityPayloadJson(door), saved.Key);
    }

    public object CaptureRollback(object existing)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (existing.GetType() != typeof(StardewValley.InteriorDoor))
            throw new NotSupportedException("InteriorDoor adapter received a derived runtime type.");
        return ((StardewValley.InteriorDoor)existing).Value;
    }

    public void Apply(object existing, DungeonEntityDto saved)
    {
        StardewValley.InteriorDoor door = RequireDoor(existing, saved);
        door.Value = DungeonInteriorDoorPayloadDelta.Preflight(saved.Payload,
            DungeonStateCapture.CaptureEntityPayloadJson(door), saved.Key);
    }

    public bool Verify(object existing, DungeonEntityDto saved)
    {
        if (existing == null || existing.GetType() != typeof(StardewValley.InteriorDoor))
            return false;
        return string.Equals(DungeonStateCapture.CaptureEntityPayloadJson(existing),
            saved.Payload, StringComparison.Ordinal);
    }

    public void Rollback(object existing, object snapshot)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (existing.GetType() != typeof(StardewValley.InteriorDoor))
            throw new NotSupportedException("InteriorDoor adapter received a derived runtime type during rollback.");
        if (snapshot is not bool wasOpen)
            throw new ArgumentException("Invalid InteriorDoor rollback snapshot.", nameof(snapshot));
        ((StardewValley.InteriorDoor)existing).Value = wasOpen;
    }

    private StardewValley.InteriorDoor RequireDoor(object existing, DungeonEntityDto saved)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (saved == null) throw new ArgumentNullException(nameof(saved));
        if (existing.GetType() != typeof(StardewValley.InteriorDoor)
            || saved.Collection != Collection
            || !string.Equals(saved.TypeId, RuntimeTypeId, StringComparison.Ordinal)
            || saved.PayloadFormat != "json")
            throw new NotSupportedException("InteriorDoor adapter identity or payload format mismatch.");

        StardewValley.InteriorDoor door = (StardewValley.InteriorDoor)existing;
        if (saved.TileX != door.Position.X || saved.TileY != door.Position.Y
            || saved.PositionX != door.Position.X * 64f || saved.PositionY != door.Position.Y * 64f)
            throw new NotSupportedException("InteriorDoor DTO coordinates do not match its runtime position.");
        return door;
    }
}
