using System;

namespace QuickSave.Core;

/// <summary>
/// Narrow HoeDirt adapter. It restores only state and fertilizer when the crop is absent
/// and all other captured fields already match the generated terrain feature.
/// </summary>
internal sealed class DungeonHoeDirtRestoreAdapter : IDungeonEntityRestoreAdapter
{
    public string Collection => "terrainFeatures";
    public string RuntimeTypeId => typeof(StardewValley.TerrainFeatures.HoeDirt).AssemblyQualifiedName
        ?? throw new InvalidOperationException("HoeDirt has no assembly-qualified type identity.");

    public void Preflight(object existing, DungeonEntityDto saved)
    {
        StardewValley.TerrainFeatures.HoeDirt dirt = RequireExactHoeDirt(existing, saved);
        _ = DungeonHoeDirtPayloadDelta.Preflight(saved.Payload,
            DungeonStateCapture.CaptureEntityPayloadJson(dirt), saved.Key);
    }

    public object CaptureRollback(object existing)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (existing.GetType() != typeof(StardewValley.TerrainFeatures.HoeDirt))
            throw new NotSupportedException("HoeDirt adapter received a derived runtime type.");
        var dirt = (StardewValley.TerrainFeatures.HoeDirt)existing;
        return new HoeDirtMutableSnapshot(dirt.state.Value, dirt.fertilizer.Value);
    }

    public void Apply(object existing, DungeonEntityDto saved)
    {
        StardewValley.TerrainFeatures.HoeDirt dirt = RequireExactHoeDirt(existing, saved);
        DungeonHoeDirtMutableValues values = DungeonHoeDirtPayloadDelta.Preflight(saved.Payload,
            DungeonStateCapture.CaptureEntityPayloadJson(dirt), saved.Key);
        dirt.state.Value = values.State;
        dirt.fertilizer.Value = values.Fertilizer;
    }

    public bool Verify(object existing, DungeonEntityDto saved)
    {
        if (existing == null || existing.GetType() != typeof(StardewValley.TerrainFeatures.HoeDirt))
            return false;
        return string.Equals(DungeonStateCapture.CaptureEntityPayloadJson(existing),
            saved.Payload, StringComparison.Ordinal);
    }

    public void Rollback(object existing, object snapshot)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (existing.GetType() != typeof(StardewValley.TerrainFeatures.HoeDirt))
            throw new NotSupportedException("HoeDirt adapter received a derived runtime type during rollback.");
        if (snapshot is not HoeDirtMutableSnapshot state)
            throw new ArgumentException("Invalid HoeDirt rollback snapshot.", nameof(snapshot));
        var dirt = (StardewValley.TerrainFeatures.HoeDirt)existing;
        dirt.state.Value = state.State;
        dirt.fertilizer.Value = state.Fertilizer;
    }

    private StardewValley.TerrainFeatures.HoeDirt RequireExactHoeDirt(object existing, DungeonEntityDto saved)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (saved == null) throw new ArgumentNullException(nameof(saved));
        if (existing.GetType() != typeof(StardewValley.TerrainFeatures.HoeDirt)
            || saved.Collection != Collection
            || !string.Equals(saved.TypeId, RuntimeTypeId, StringComparison.Ordinal)
            || saved.PayloadFormat != "json")
            throw new NotSupportedException("HoeDirt adapter identity or payload format mismatch.");
        return (StardewValley.TerrainFeatures.HoeDirt)existing;
    }

    private sealed class HoeDirtMutableSnapshot
    {
        public HoeDirtMutableSnapshot(int state, string fertilizer)
        {
            State = state;
            Fertilizer = fertilizer;
        }

        public int State { get; }
        public string Fertilizer { get; }
    }
}
