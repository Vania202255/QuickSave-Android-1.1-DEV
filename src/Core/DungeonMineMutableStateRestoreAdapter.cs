using System;
using System.IO;
using Microsoft.Xna.Framework;
using StardewValley.Locations;

namespace QuickSave.Core;

/// <summary>
/// Transactional MineShaft scalar adapter for remaining stones, ladder/elevator pointers,
/// ladder/ghost spawn guards, and the dark-area flag. Pending events, fog effects and RNG
/// remain factory-validated and are not mutated by this adapter.
/// </summary>
internal static class DungeonMineMutableStateRestoreAdapter
{
    internal sealed class PreparedRestore
    {
        internal PreparedRestore(MineShaft location, DungeonMineMutableStateData saved,
            int originalStones, Vector2 originalLadder, Vector2 originalElevator,
            bool originalLadderHasSpawned, bool originalGhostAdded, bool originalLoadedDarkArea)
        {
            Location = location;
            Saved = saved;
            OriginalStones = originalStones;
            OriginalLadder = originalLadder;
            OriginalElevator = originalElevator;
            OriginalLadderHasSpawned = originalLadderHasSpawned;
            OriginalGhostAdded = originalGhostAdded;
            OriginalLoadedDarkArea = originalLoadedDarkArea;
        }

        internal MineShaft Location { get; }
        internal DungeonMineMutableStateData Saved { get; }
        internal int OriginalStones { get; }
        internal Vector2 OriginalLadder { get; }
        internal Vector2 OriginalElevator { get; }
        internal bool OriginalLadderHasSpawned { get; }
        internal bool OriginalGhostAdded { get; }
        internal bool OriginalLoadedDarkArea { get; }
    }

    public static bool HandlesScalar(string name)
    {
        return name == "netStonesLeftOnThisLevel"
            || name == "netTileBeneathLadder"
            || name == "netTileBeneathElevator"
            || name == "ladderHasSpawned"
            || name == "ghostAdded"
            || name == "loadedDarkArea";
    }

    public static PreparedRestore Prepare(MineShaft location, DungeonFloorDto saved)
    {
        if (location == null) throw new ArgumentNullException(nameof(location));
        if (saved == null) throw new ArgumentNullException(nameof(saved));
        if (saved.Kind != "mine")
            throw new InvalidOperationException("Mine mutable-state adapter received a non-mine floor.");

        if (!saved.Scalars.TryGetValue("netStonesLeftOnThisLevel", out string? stones)
            || !saved.Scalars.TryGetValue("netTileBeneathLadder", out string? ladder)
            || !saved.Scalars.TryGetValue("netTileBeneathElevator", out string? elevator)
            || !saved.Scalars.TryGetValue("ladderHasSpawned", out string? ladderHasSpawned)
            || !saved.Scalars.TryGetValue("ghostAdded", out string? ghostAdded)
            || !saved.Scalars.TryGetValue("loadedDarkArea", out string? loadedDarkArea))
            throw new InvalidDataException("Mine DTO is missing mutable stone, ladder, elevator or spawn state.");

        DungeonMineMutableStateData parsed = DungeonMineMutableStateCodec.Parse(
            stones, ladder, elevator, ladderHasSpawned, ghostAdded, loadedDarkArea,
            saved.MapWidth, saved.MapHeight);
        return new PreparedRestore(location, parsed,
            location.stonesLeftOnThisLevel, location.tileBeneathLadder, location.tileBeneathElevator,
            location.ladderHasSpawned, location.ghostAdded, location.loadedDarkArea);
    }

    public static void Apply(PreparedRestore prepared)
    {
        if (prepared == null) throw new ArgumentNullException(nameof(prepared));
        try
        {
            prepared.Location.stonesLeftOnThisLevel = prepared.Saved.StonesLeft;
            prepared.Location.tileBeneathLadder = new Vector2(prepared.Saved.Ladder.X, prepared.Saved.Ladder.Y);
            prepared.Location.tileBeneathElevator = new Vector2(prepared.Saved.Elevator.X, prepared.Saved.Elevator.Y);
            prepared.Location.ladderHasSpawned = prepared.Saved.LadderHasSpawned;
            prepared.Location.ghostAdded = prepared.Saved.GhostAdded;
            prepared.Location.loadedDarkArea = prepared.Saved.LoadedDarkArea;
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
            && prepared.Location.tileBeneathElevator == new Vector2(prepared.Saved.Elevator.X, prepared.Saved.Elevator.Y)
            && prepared.Location.ladderHasSpawned == prepared.Saved.LadderHasSpawned
            && prepared.Location.ghostAdded == prepared.Saved.GhostAdded
            && prepared.Location.loadedDarkArea == prepared.Saved.LoadedDarkArea;
    }

    public static void RestoreRollback(PreparedRestore prepared)
    {
        if (prepared == null) throw new ArgumentNullException(nameof(prepared));
        prepared.Location.stonesLeftOnThisLevel = prepared.OriginalStones;
        prepared.Location.tileBeneathLadder = prepared.OriginalLadder;
        prepared.Location.tileBeneathElevator = prepared.OriginalElevator;
        prepared.Location.ladderHasSpawned = prepared.OriginalLadderHasSpawned;
        prepared.Location.ghostAdded = prepared.OriginalGhostAdded;
        prepared.Location.loadedDarkArea = prepared.OriginalLoadedDarkArea;
        if (prepared.Location.stonesLeftOnThisLevel != prepared.OriginalStones
            || prepared.Location.tileBeneathLadder != prepared.OriginalLadder
            || prepared.Location.tileBeneathElevator != prepared.OriginalElevator
            || prepared.Location.ladderHasSpawned != prepared.OriginalLadderHasSpawned
            || prepared.Location.ghostAdded != prepared.OriginalGhostAdded
            || prepared.Location.loadedDarkArea != prepared.OriginalLoadedDarkArea)
            throw new InvalidOperationException("Mine mutable scalar rollback verification failed at "
                + prepared.Location.NameOrUniqueName);
    }
}
