using System;
using System.Globalization;

namespace QuickSave.Core;

/// <summary>
/// Narrow adapter for exact ResourceClump instances. It restores only remaining health;
/// tile identity, dimensions, clump kind, texture and every other captured field must match.
/// </summary>
internal sealed class DungeonResourceClumpRestoreAdapter : IDungeonEntityRestoreAdapter
{
    public string Collection => "resourceClumps";
    public string RuntimeTypeId => typeof(StardewValley.TerrainFeatures.ResourceClump).AssemblyQualifiedName
        ?? throw new InvalidOperationException("ResourceClump has no assembly-qualified type identity.");

    public void Preflight(object existing, DungeonEntityDto saved)
    {
        StardewValley.TerrainFeatures.ResourceClump clump = RequireExactClump(existing, saved);
        _ = DungeonResourceClumpPayloadDelta.Preflight(saved.Payload,
            DungeonStateCapture.CaptureEntityPayloadJson(clump), saved.Key);
    }

    public object CaptureRollback(object existing)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (existing.GetType() != typeof(StardewValley.TerrainFeatures.ResourceClump))
            throw new NotSupportedException("ResourceClump adapter received a derived runtime type.");
        return new ResourceClumpMutableSnapshot(
            ((StardewValley.TerrainFeatures.ResourceClump)existing).health.Value);
    }

    public void Apply(object existing, DungeonEntityDto saved)
    {
        StardewValley.TerrainFeatures.ResourceClump clump = RequireExactClump(existing, saved);
        DungeonResourceClumpMutableValues values = DungeonResourceClumpPayloadDelta.Preflight(
            saved.Payload, DungeonStateCapture.CaptureEntityPayloadJson(clump), saved.Key);
        clump.health.Value = values.Health;
    }

    public bool Verify(object existing, DungeonEntityDto saved)
    {
        if (existing == null || existing.GetType() != typeof(StardewValley.TerrainFeatures.ResourceClump))
            return false;
        return string.Equals(DungeonStateCapture.CaptureEntityPayloadJson(existing),
            saved.Payload, StringComparison.Ordinal);
    }

    public void Rollback(object existing, object snapshot)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (existing.GetType() != typeof(StardewValley.TerrainFeatures.ResourceClump))
            throw new NotSupportedException("ResourceClump adapter received a derived runtime type during rollback.");
        if (snapshot is not ResourceClumpMutableSnapshot state)
            throw new ArgumentException("Invalid ResourceClump rollback snapshot.", nameof(snapshot));
        ((StardewValley.TerrainFeatures.ResourceClump)existing).health.Value = state.Health;
    }

    private StardewValley.TerrainFeatures.ResourceClump RequireExactClump(object existing, DungeonEntityDto saved)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (saved == null) throw new ArgumentNullException(nameof(saved));
        if (existing.GetType() != typeof(StardewValley.TerrainFeatures.ResourceClump)
            || saved.Collection != Collection
            || !string.Equals(saved.TypeId, RuntimeTypeId, StringComparison.Ordinal)
            || saved.PayloadFormat != "json")
            throw new NotSupportedException("ResourceClump adapter identity or payload format mismatch.");

        StardewValley.TerrainFeatures.ResourceClump clump =
            (StardewValley.TerrainFeatures.ResourceClump)existing;
        object? tilePosition = DungeonReflection.UnwrapNetFieldValue(
            DungeonReflection.ReadMember(clump, "tile"));
        float tileX = ReadCoordinate(tilePosition, "X");
        float tileY = ReadCoordinate(tilePosition, "Y");
        if (tileX < 0 || tileY < 0 || tileX != MathF.Floor(tileX) || tileY != MathF.Floor(tileY)
            || saved.TileX != (int)tileX || saved.TileY != (int)tileY
            || saved.PositionX != tileX * 64f || saved.PositionY != tileY * 64f)
            throw new NotSupportedException("ResourceClump DTO coordinates do not match its runtime tile.");
        return clump;
    }

    private static float ReadCoordinate(object? value, string member)
    {
        object? coordinate = DungeonReflection.ReadMember(value, member);
        if (coordinate == null)
            throw new NotSupportedException("ResourceClump tile is unavailable.");
        return Convert.ToSingle(coordinate, CultureInfo.InvariantCulture);
    }

    private sealed class ResourceClumpMutableSnapshot
    {
        public ResourceClumpMutableSnapshot(float health) => Health = health;
        public float Health { get; }
    }
}
