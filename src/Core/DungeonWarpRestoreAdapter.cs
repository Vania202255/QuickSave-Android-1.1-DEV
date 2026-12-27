using System;
using System.Globalization;

namespace QuickSave.Core;

/// <summary>
/// Restores only vanilla Warp destination and behavior flags on an exact factory-created
/// Warp whose source tile identity is unchanged. Collection membership and ordering remain
/// factory-owned and must match exactly.
/// </summary>
internal sealed class DungeonWarpRestoreAdapter : IDungeonEntityRestoreAdapter
{
    private sealed class RollbackState
    {
        public RollbackState(string targetName, int targetX, int targetY, bool flipFarmer, bool npcOnly)
        {
            TargetName = targetName;
            TargetX = targetX;
            TargetY = targetY;
            FlipFarmer = flipFarmer;
            NpcOnly = npcOnly;
        }

        public string TargetName { get; }
        public int TargetX { get; }
        public int TargetY { get; }
        public bool FlipFarmer { get; }
        public bool NpcOnly { get; }
    }

    public string Collection => "warps";
    public string RuntimeTypeId => typeof(StardewValley.Warp).AssemblyQualifiedName
        ?? throw new InvalidOperationException("Warp has no assembly-qualified type identity.");

    public void Preflight(object existing, DungeonEntityDto saved)
    {
        StardewValley.Warp warp = RequireWarp(existing, saved);
        _ = DungeonWarpPayloadDelta.Preflight(saved.Payload,
            DungeonStateCapture.CaptureEntityPayloadJson(warp), saved.Key);
    }

    public object CaptureRollback(object existing)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (existing.GetType() != typeof(StardewValley.Warp))
            throw new NotSupportedException("Warp adapter received a derived runtime type.");
        StardewValley.Warp warp = (StardewValley.Warp)existing;
        return new RollbackState(warp.TargetName, warp.TargetX, warp.TargetY,
            warp.flipFarmer.Value, warp.npcOnly.Value);
    }

    public void Apply(object existing, DungeonEntityDto saved)
    {
        StardewValley.Warp warp = RequireWarp(existing, saved);
        DungeonWarpMutableValues values = DungeonWarpPayloadDelta.Preflight(saved.Payload,
            DungeonStateCapture.CaptureEntityPayloadJson(warp), saved.Key);
        warp.TargetName = values.TargetName;
        warp.TargetX = values.TargetX;
        warp.TargetY = values.TargetY;
        warp.flipFarmer.Value = values.FlipFarmer;
        warp.npcOnly.Value = values.NpcOnly;
    }

    public bool Verify(object existing, DungeonEntityDto saved)
    {
        if (existing == null || existing.GetType() != typeof(StardewValley.Warp))
            return false;
        return string.Equals(DungeonStateCapture.CaptureEntityPayloadJson(existing),
            saved.Payload, StringComparison.Ordinal);
    }

    public void Rollback(object existing, object snapshot)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (existing.GetType() != typeof(StardewValley.Warp))
            throw new NotSupportedException("Warp adapter received a derived runtime type during rollback.");
        if (snapshot is not RollbackState state || string.IsNullOrWhiteSpace(state.TargetName)
            || state.TargetX < 0 || state.TargetY < 0)
            throw new ArgumentException("Invalid Warp rollback snapshot.", nameof(snapshot));

        StardewValley.Warp warp = (StardewValley.Warp)existing;
        warp.TargetName = state.TargetName;
        warp.TargetX = state.TargetX;
        warp.TargetY = state.TargetY;
        warp.flipFarmer.Value = state.FlipFarmer;
        warp.npcOnly.Value = state.NpcOnly;
    }

    private StardewValley.Warp RequireWarp(object existing, DungeonEntityDto saved)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (saved == null) throw new ArgumentNullException(nameof(saved));
        if (existing.GetType() != typeof(StardewValley.Warp)
            || saved.Collection != Collection
            || !string.Equals(saved.TypeId, RuntimeTypeId, StringComparison.Ordinal)
            || saved.PayloadFormat != "json")
            throw new NotSupportedException("Warp adapter identity or payload format mismatch.");

        StardewValley.Warp warp = (StardewValley.Warp)existing;
        string identityPrefix = "warp:" + warp.X.ToString(CultureInfo.InvariantCulture)
            + "," + warp.Y.ToString(CultureInfo.InvariantCulture) + "#";
        if (!saved.Key.StartsWith(identityPrefix, StringComparison.Ordinal)
            || !int.TryParse(saved.Key.Substring(identityPrefix.Length), NumberStyles.None,
                CultureInfo.InvariantCulture, out int duplicateOrdinal) || duplicateOrdinal < 0)
            throw new NotSupportedException("Warp source-tile identity mismatch.");
        float expectedX = warp.X * 64f;
        float expectedY = warp.Y * 64f;
        if (saved.TileX != warp.X || saved.TileY != warp.Y
            || saved.PositionX != expectedX || saved.PositionY != expectedY)
            throw new NotSupportedException("Warp DTO coordinates do not match the factory-created source tile.");

        return warp;
    }
}
