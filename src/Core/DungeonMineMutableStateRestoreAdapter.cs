using System;
using System.IO;
using Microsoft.Xna.Framework;
using StardewValley.Locations;

namespace QuickSave.Core;

/// <summary>
/// Narrow MineShaft scalar adapter for remaining stone count and ladder/elevator tile
/// pointers. It never changes generated room flags, pending events, lighting or RNG.
/// </summary>
internal static class DungeonMineMutableStateRestoreAdapter
{
    internal sealed class PreparedRestore
    {
        internal PreparedRestore(MineShaft location, DungeonMineMutableStateData saved,
            int originalStones, Vector2 originalLadder, Vector2 originalElevator)
        {
            Location = location;
            Saved = saved;
            OriginalStones = originalStones;
            OriginalLadder = originalLadder;
            OriginalElevator = originalElevator;
        }

        internal MineShaft Location { get; }
        internal DungeonMineMutableStateData Saved { get; }
        internal int OriginalStones { get; }
        internal Vector2 OriginalLadder { get; }
        internal Vector2 OriginalElevator { get; }
    }

    public static bool HandlesScalar(string name)
    {
        return name == "netStonesLeftOnThisLevel"
            || name == "netTileBeneathLadder"
            || name == "netTileBeneathElevator";
    }

    public static PreparedRestore Prepare(MineShaft location, DungeonFloorDto saved)
    {
        if (location == null) throw new ArgumentNullException(nameof(location));
        if (saved == null) throw new ArgumentNullException(nameof(saved));
        if (saved.Kind != "mine")
            throw new InvalidOperationException("Mine mutable-state adapter received a non-mine floor.");

        if (!saved.Scalars.TryGetValue("netStonesLeftOnThisLevel", out string? stones)
            || !saved.Scalars.TryGetValue("netTileBeneathLadder", out string? ladder)
            || !saved.Scalars.TryGetValue("netTileBeneathElevator", out string? elevator))
            throw new InvalidDataException("Mine DTO is missing stones, ladder or elevator state.");

        DungeonMineMutableStateData parsed = DungeonMineMutableStateCodec.Parse(
            stones, ladder, elevator, saved.MapWidth, saved.MapHeight);
        return new PreparedRestore(location, parsed,
            location.stonesLeftOnThisLevel, location.tileBeneathLadder, location.tileBeneathElevator);
    }

    public static void Apply(PreparedRestore prepared)
    {
        if (prepared == null) throw new ArgumentNullException(nameof(prepared));
        try
        {
            prepared.Location.stonesLeftOnThisLevel = prepared.Saved.StonesLeft;
            prepared.Location.tileBeneathLadder = new Vector2(prepared.Saved.Ladder.X, prepared.Saved.Ladder.Y);
            prepared.Location.tileBeneathElevator = new Vector2(prepared.Saved.Elevator.X, prepared.Saved.Elevator.Y);
            if (!Verify(prepared))
                throw new InvalidOperationException("Mine mutable scalar verification failed at "
                    + prepared.Location.NameOrUniqueName);
        }
        catch (Exception applyError)
        {
            try { RestoreRollback(prepared); }
            catch (Exception rollbackError)
            {
                throw new AggregateException("Mine mutable-state apply failed and its rollback was incomplete.",
                    applyError, rollbackError);
            }
            throw;
        }
    }

    public static bool Verify(PreparedRestore prepared)
    {
        if (prepared == null) return false;
        return prepared.Location.stonesLeftOnThisLevel == prepared.Saved.StonesLeft
            && prepared.Location.tileBeneathLadder == new Vector2(prepared.Saved.Ladder.X, prepared.Saved.Ladder.Y)
            && prepared.Location.tileBeneathElevator == new Vector2(prepared.Saved.Elevator.X, prepared.Saved.Elevator.Y);
    }

    public static void RestoreRollback(PreparedRestore prepared)
    {
        if (prepared == null) throw new ArgumentNullException(nameof(prepared));
        prepared.Location.stonesLeftOnThisLevel = prepared.OriginalStones;
        prepared.Location.tileBeneathLadder = prepared.OriginalLadder;
        prepared.Location.tileBeneathElevator = prepared.OriginalElevator;
        if (prepared.Location.stonesLeftOnThisLevel != prepared.OriginalStones
            || prepared.Location.tileBeneathLadder != prepared.OriginalLadder
            || prepared.Location.tileBeneathElevator != prepared.OriginalElevator)
            throw new InvalidOperationException("Mine mutable scalar rollback verification failed at "
                + prepared.Location.NameOrUniqueName);
    }
}
