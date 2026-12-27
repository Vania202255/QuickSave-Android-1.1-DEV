using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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
            bool originalLadderHasSpawned, bool originalGhostAdded, bool originalLoadedDarkArea,
            Vector2[] originalBrownSpots)
        {
            Location = location;
            Saved = saved;
            OriginalStones = originalStones;
            OriginalLadder = originalLadder;
            OriginalElevator = originalElevator;
            OriginalLadderHasSpawned = originalLadderHasSpawned;
            OriginalGhostAdded = originalGhostAdded;
            OriginalLoadedDarkArea = originalLoadedDarkArea;
            OriginalBrownSpots = originalBrownSpots ?? throw new ArgumentNullException(nameof(originalBrownSpots));
        }

        internal MineShaft Location { get; }
        internal DungeonMineMutableStateData Saved { get; }
        internal int OriginalStones { get; }
        internal Vector2 OriginalLadder { get; }
        internal Vector2 OriginalElevator { get; }
        internal bool OriginalLadderHasSpawned { get; }
        internal bool OriginalGhostAdded { get; }
        internal bool OriginalLoadedDarkArea { get; }
        internal Vector2[] OriginalBrownSpots { get; }
    }

    public static bool HandlesScalar(string name)
    {
        return name == "netStonesLeftOnThisLevel"
            || name == "netTileBeneathLadder"
            || name == "netTileBeneathElevator"
            || name == "ladderHasSpawned"
            || name == "ghostAdded"
            || name == "loadedDarkArea"
            || name == "brownSpots";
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
            || !saved.Scalars.TryGetValue("loadedDarkArea", out string? loadedDarkArea)
            || !saved.Scalars.TryGetValue("brownSpots", out string? brownSpots))
            throw new InvalidDataException("Mine DTO is missing mutable stone, ladder, elevator or spawn state.");

        DungeonMineMutableStateData parsed = DungeonMineMutableStateCodec.Parse(
            stones, ladder, elevator, ladderHasSpawned, ghostAdded, loadedDarkArea,
            brownSpots, saved.MapWidth, saved.MapHeight);
        return new PreparedRestore(location, parsed,
            location.stonesLeftOnThisLevel, location.tileBeneathLadder, location.tileBeneathElevator,
            location.ladderHasSpawned, location.ghostAdded, location.loadedDarkArea,
            ReadBrownSpots(location));
    }

    private static Vector2[] ReadBrownSpots(MineShaft location)
    {
        FieldInfo field = typeof(MineShaft).GetField("brownSpots",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(typeof(MineShaft).FullName, "brownSpots");
        if (field.GetValue(location) is not IEnumerable entries)
            throw new NotSupportedException("Mine brownSpots field is not enumerable.");
        var result = new List<Vector2>();
        foreach (object? entry in entries)
        {
            if (entry is not Vector2 point || float.IsNaN(point.X) || float.IsInfinity(point.X)
                || float.IsNaN(point.Y) || float.IsInfinity(point.Y))
                throw new InvalidDataException("Mine brownSpots contains an invalid runtime coordinate.");
            result.Add(point);
        }
        return result.ToArray();
    }

    private static void WriteBrownSpots(MineShaft location, IEnumerable<(int X, int Y)> points)
    {
        WriteBrownSpots(location, points.Select(point => new Vector2(point.X, point.Y)).ToArray());
    }

    private static void WriteBrownSpots(MineShaft location, IEnumerable<Vector2> points)
    {
        FieldInfo field = typeof(MineShaft).GetField("brownSpots",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(typeof(MineShaft).FullName, "brownSpots");
        if (field.GetValue(location) is not IList list)
            throw new NotSupportedException("Mine brownSpots field is not a mutable IList.");
        list.Clear();
        foreach (Vector2 point in points)
            list.Add(point);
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
            WriteBrownSpots(prepared.Location, prepared.Saved.BrownSpots);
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
            && prepared.Location.loadedDarkArea == prepared.Saved.LoadedDarkArea
            && ReadBrownSpots(prepared.Location).SequenceEqual(
                prepared.Saved.BrownSpots.Select(point => new Vector2(point.X, point.Y)));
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
        WriteBrownSpots(prepared.Location, prepared.OriginalBrownSpots);
        if (prepared.Location.stonesLeftOnThisLevel != prepared.OriginalStones
            || prepared.Location.tileBeneathLadder != prepared.OriginalLadder
            || prepared.Location.tileBeneathElevator != prepared.OriginalElevator
            || prepared.Location.ladderHasSpawned != prepared.OriginalLadderHasSpawned
            || prepared.Location.ghostAdded != prepared.OriginalGhostAdded
            || prepared.Location.loadedDarkArea != prepared.OriginalLoadedDarkArea
            || !ReadBrownSpots(prepared.Location).SequenceEqual(prepared.OriginalBrownSpots))
            throw new InvalidOperationException("Mine mutable scalar rollback verification failed at "
                + prepared.Location.NameOrUniqueName);
    }
}
