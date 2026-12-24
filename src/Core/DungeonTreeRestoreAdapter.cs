using System;

namespace QuickSave.Core;

/// <summary>
/// Narrow adapter for exact vanilla Tree instances. It restores remaining health only;
/// all species, growth, stump, tapper, seed, moss, temporary-tree and mod-owned state
/// must already match the factory-created tree exactly.
/// </summary>
internal sealed class DungeonTreeRestoreAdapter : IDungeonEntityRestoreAdapter
{
    public string Collection => "terrainFeatures";
    public string RuntimeTypeId => typeof(StardewValley.TerrainFeatures.Tree).AssemblyQualifiedName
        ?? throw new InvalidOperationException("Tree has no assembly-qualified type identity.");

    public void Preflight(object existing, DungeonEntityDto saved)
    {
        _ = RequireTree(existing, saved);
        _ = DungeonTreePayloadDelta.Preflight(saved.Payload,
            DungeonStateCapture.CaptureEntityPayloadJson(existing), saved.Key);
    }

    public object CaptureRollback(object existing)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (existing.GetType() != typeof(StardewValley.TerrainFeatures.Tree))
            throw new NotSupportedException("Tree adapter received a derived runtime type.");
        return ((StardewValley.TerrainFeatures.Tree)existing).health.Value;
    }

    public void Apply(object existing, DungeonEntityDto saved)
    {
        StardewValley.TerrainFeatures.Tree tree = RequireTree(existing, saved);
        DungeonTreeMutableValues values = DungeonTreePayloadDelta.Preflight(saved.Payload,
            DungeonStateCapture.CaptureEntityPayloadJson(tree), saved.Key);
        tree.health.Value = values.Health;
    }

    public bool Verify(object existing, DungeonEntityDto saved)
    {
        if (existing == null || existing.GetType() != typeof(StardewValley.TerrainFeatures.Tree))
            return false;
        return string.Equals(DungeonStateCapture.CaptureEntityPayloadJson(existing),
            saved.Payload, StringComparison.Ordinal);
    }

    public void Rollback(object existing, object snapshot)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (existing.GetType() != typeof(StardewValley.TerrainFeatures.Tree))
            throw new NotSupportedException("Tree adapter received a derived runtime type during rollback.");
        if (snapshot is not float health || float.IsNaN(health) || float.IsInfinity(health) || health <= 0f || health > 10f)
            throw new ArgumentException("Invalid Tree rollback health snapshot.", nameof(snapshot));
        ((StardewValley.TerrainFeatures.Tree)existing).health.Value = health;
    }

    private StardewValley.TerrainFeatures.Tree RequireTree(object existing, DungeonEntityDto saved)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (saved == null) throw new ArgumentNullException(nameof(saved));
        if (existing.GetType() != typeof(StardewValley.TerrainFeatures.Tree)
            || saved.Collection != Collection
            || !string.Equals(saved.TypeId, RuntimeTypeId, StringComparison.Ordinal)
            || saved.PayloadFormat != "json")
            throw new NotSupportedException("Tree adapter identity or payload format mismatch.");
        return (StardewValley.TerrainFeatures.Tree)existing;
    }
}
