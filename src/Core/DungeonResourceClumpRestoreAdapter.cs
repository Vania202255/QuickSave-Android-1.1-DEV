using System;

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
        return (StardewValley.TerrainFeatures.ResourceClump)existing;
    }

    private sealed class ResourceClumpMutableSnapshot
    {
        public ResourceClumpMutableSnapshot(float health) => Health = health;
        public float Health { get; }
    }
}
