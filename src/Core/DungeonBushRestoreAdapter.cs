using System;
using System.Globalization;

namespace QuickSave.Core;

/// <summary>
/// Restores remaining health on an exact vanilla non-walnut Bush. Source tile and all
/// other captured persistent fields must match; walnut bushes remain passively unsupported.
/// </summary>
internal sealed class DungeonBushRestoreAdapter : IDungeonEntityRestoreAdapter
{
    public string Collection => "largeTerrainFeatures";
    public string RuntimeTypeId => typeof(StardewValley.TerrainFeatures.Bush).AssemblyQualifiedName
        ?? throw new InvalidOperationException("Bush has no assembly-qualified type identity.");

    public void Preflight(object existing, DungeonEntityDto saved)
    {
        StardewValley.TerrainFeatures.Bush bush = RequireBush(existing, saved);
        _ = DungeonBushPayloadDelta.Preflight(saved.Payload,
            DungeonStateCapture.CaptureEntityPayloadJson(bush), saved.Key);
    }

    public object CaptureRollback(object existing)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (existing.GetType() != typeof(StardewValley.TerrainFeatures.Bush))
            throw new NotSupportedException("Bush adapter received a derived runtime type.");
        return ((StardewValley.TerrainFeatures.Bush)existing).health;
    }

    public void Apply(object existing, DungeonEntityDto saved)
    {
        StardewValley.TerrainFeatures.Bush bush = RequireBush(existing, saved);
        DungeonBushMutableValues values = DungeonBushPayloadDelta.Preflight(saved.Payload,
            DungeonStateCapture.CaptureEntityPayloadJson(bush), saved.Key);
        bush.health = values.Health;
    }

    public bool Verify(object existing, DungeonEntityDto saved)
    {
        if (existing == null || existing.GetType() != typeof(StardewValley.TerrainFeatures.Bush))
            return false;
        return string.Equals(DungeonStateCapture.CaptureEntityPayloadJson(existing),
            saved.Payload, StringComparison.Ordinal);
    }

    public void Rollback(object existing, object snapshot)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (existing.GetType() != typeof(StardewValley.TerrainFeatures.Bush))
            throw new NotSupportedException("Bush adapter received a derived runtime type during rollback.");
        if (snapshot is not float health || !float.IsFinite(health) || health <= -1f || health > 0f)
            throw new ArgumentException("Invalid Bush rollback health snapshot.", nameof(snapshot));
        ((StardewValley.TerrainFeatures.Bush)existing).health = health;
    }

    private StardewValley.TerrainFeatures.Bush RequireBush(object existing, DungeonEntityDto saved)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (saved == null) throw new ArgumentNullException(nameof(saved));
        if (existing.GetType() != typeof(StardewValley.TerrainFeatures.Bush)
            || saved.Collection != Collection
            || !string.Equals(saved.TypeId, RuntimeTypeId, StringComparison.Ordinal)
            || saved.PayloadFormat != "json")
            throw new NotSupportedException("Bush adapter identity or payload format mismatch.");

        StardewValley.TerrainFeatures.Bush bush = (StardewValley.TerrainFeatures.Bush)existing;
        object? tilePosition = DungeonReflection.UnwrapNetFieldValue(
            DungeonReflection.ReadMember(bush, "tilePosition"));
        float tileX = ReadCoordinate(tilePosition, "X");
        float tileY = ReadCoordinate(tilePosition, "Y");
        if (tileX < 0 || tileY < 0 || tileX != MathF.Floor(tileX) || tileY != MathF.Floor(tileY)
            || saved.TileX != (int)tileX || saved.TileY != (int)tileY
            || saved.PositionX != tileX * 64f || saved.PositionY != tileY * 64f)
            throw new NotSupportedException("Bush DTO coordinates do not match its runtime tilePosition.");
        return bush;
    }

    private static float ReadCoordinate(object? value, string member)
    {
        object? coordinate = DungeonReflection.ReadMember(value, member);
        if (coordinate == null)
            throw new NotSupportedException("Bush tilePosition is unavailable.");
        return Convert.ToSingle(coordinate, CultureInfo.InvariantCulture);
    }
}
