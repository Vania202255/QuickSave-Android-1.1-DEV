using System;

namespace QuickSave.Core;

/// <summary>
/// Narrow adapter for exact Grass instances. It restores only the remaining weed count.
/// </summary>
internal sealed class DungeonGrassRestoreAdapter : IDungeonEntityRestoreAdapter
{
    public string Collection => "terrainFeatures";
    public string RuntimeTypeId => typeof(StardewValley.TerrainFeatures.Grass).AssemblyQualifiedName
        ?? throw new InvalidOperationException("Grass has no assembly-qualified type identity.");

    public void Preflight(object existing, DungeonEntityDto saved)
    {
        StardewValley.TerrainFeatures.Grass grass = RequireExactGrass(existing, saved);
        _ = DungeonGrassPayloadDelta.Preflight(saved.Payload,
            DungeonStateCapture.CaptureEntityPayloadJson(grass), saved.Key);
    }

    public object CaptureRollback(object existing)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (existing.GetType() != typeof(StardewValley.TerrainFeatures.Grass))
            throw new NotSupportedException("Grass adapter received a derived runtime type.");
        return new GrassMutableSnapshot(((StardewValley.TerrainFeatures.Grass)existing).numberOfWeeds.Value);
    }

    public void Apply(object existing, DungeonEntityDto saved)
    {
        StardewValley.TerrainFeatures.Grass grass = RequireExactGrass(existing, saved);
        DungeonGrassMutableValues values = DungeonGrassPayloadDelta.Preflight(
            saved.Payload, DungeonStateCapture.CaptureEntityPayloadJson(grass), saved.Key);
        grass.numberOfWeeds.Value = values.NumberOfWeeds;
    }

    public bool Verify(object existing, DungeonEntityDto saved)
    {
        if (existing == null || existing.GetType() != typeof(StardewValley.TerrainFeatures.Grass))
            return false;
        return string.Equals(DungeonStateCapture.CaptureEntityPayloadJson(existing),
            saved.Payload, StringComparison.Ordinal);
    }

    public void Rollback(object existing, object snapshot)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (existing.GetType() != typeof(StardewValley.TerrainFeatures.Grass))
            throw new NotSupportedException("Grass adapter received a derived runtime type during rollback.");
        if (snapshot is not GrassMutableSnapshot state)
            throw new ArgumentException("Invalid Grass rollback snapshot.", nameof(snapshot));
        ((StardewValley.TerrainFeatures.Grass)existing).numberOfWeeds.Value = state.NumberOfWeeds;
    }

    private StardewValley.TerrainFeatures.Grass RequireExactGrass(object existing, DungeonEntityDto saved)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (saved == null) throw new ArgumentNullException(nameof(saved));
        if (existing.GetType() != typeof(StardewValley.TerrainFeatures.Grass)
            || saved.Collection != Collection
            || !string.Equals(saved.TypeId, RuntimeTypeId, StringComparison.Ordinal)
            || saved.PayloadFormat != "json")
            throw new NotSupportedException("Grass adapter identity or payload format mismatch.");
        return (StardewValley.TerrainFeatures.Grass)existing;
    }

    private sealed class GrassMutableSnapshot
    {
        public GrassMutableSnapshot(int numberOfWeeds) => NumberOfWeeds = numberOfWeeds;
        public int NumberOfWeeds { get; }
    }
}
