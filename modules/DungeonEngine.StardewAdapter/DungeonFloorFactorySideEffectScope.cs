using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Locations;

namespace QuickSave.DungeonEngine.StardewAdapter;

/// <summary>
/// Restores vanilla generation bookkeeping changed while a floor is reconstructed.
/// It deliberately never reads, replaces, advances, or rewinds Game1.random.
/// </summary>
internal static class DungeonFloorFactorySideEffectScope
{
    public static T Execute<T>(Func<T> action)
    {
        if (action == null)
            throw new ArgumentNullException(nameof(action));

        GameLocation? originalCurrentLocation = Game1.currentLocation;
        string originalMusicTrack = Game1.getMusicTrackName();
        int[] originalMushroomLevels = MineShaft.mushroomLevelsGeneratedToday.ToArray();
        Rectangle[] originalSetPieceAreas = VolcanoDungeon.setPieceAreas.ToArray();
        Dictionary<int, MineInfo> originalPermanentMineChanges = CapturePermanentMineChanges();
        int originalLowestMineLevel = Game1.netWorldState.Value.LowestMineLevel;
        int originalLowestMineLevelForOrder = Game1.netWorldState.Value.LowestMineLevelForOrder;
        var originalBugLevelLoop = MineShaft.bugLevelLoop;

        FieldInfo festivalDepthField = typeof(MineShaft).GetField(
            "deepestLevelOnCurrentDesertFestivalRun",
            BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(typeof(MineShaft).FullName,
                "deepestLevelOnCurrentDesertFestivalRun");
        int originalFestivalDepth = Convert.ToInt32(festivalDepthField.GetValue(null),
            System.Globalization.CultureInfo.InvariantCulture);

        if (Game1.player == null || Game1.player.team == null)
            throw new InvalidOperationException("The active farmer team is unavailable during dungeon factory execution.");
        int originalCalicoRating = Game1.player.team.calicoEggSkullCavernRating.Value;

        // chooseLevelType stops this static cue when non-null. Keep the live game's
        // existing loop untouched while building an unregistered floor.
        MineShaft.bugLevelLoop = null;

        T result = default!;
        Exception? actionError = null;
        try
        {
            result = action();
        }
        catch (Exception ex)
        {
            actionError = ex;
        }

        var restoreErrors = new List<Exception>();
        TryRestore(() => Game1.currentLocation = originalCurrentLocation, restoreErrors);
        TryRestore(() =>
        {
            MineShaft.mushroomLevelsGeneratedToday.Clear();
            foreach (int level in originalMushroomLevels)
                MineShaft.mushroomLevelsGeneratedToday.Add(level);
        }, restoreErrors);
        TryRestore(() =>
        {
            VolcanoDungeon.setPieceAreas.Clear();
            VolcanoDungeon.setPieceAreas.AddRange(originalSetPieceAreas);
        }, restoreErrors);
        TryRestore(() => festivalDepthField.SetValue(null, originalFestivalDepth), restoreErrors);
        TryRestore(() => Game1.player.team.calicoEggSkullCavernRating.Value = originalCalicoRating,
            restoreErrors);
        TryRestore(() => RestorePermanentMineChanges(originalPermanentMineChanges), restoreErrors);
        TryRestore(() =>
        {
            Game1.netWorldState.Value.LowestMineLevel = originalLowestMineLevel;
            Game1.netWorldState.Value.LowestMineLevelForOrder = originalLowestMineLevelForOrder;
        }, restoreErrors);

        TryRestore(() =>
        {
            string currentTrack = Game1.getMusicTrackName();
            if (!string.Equals(currentTrack, originalMusicTrack, StringComparison.Ordinal)
                && !string.IsNullOrEmpty(originalMusicTrack))
                Game1.changeMusicTrack(originalMusicTrack);
        }, restoreErrors);

        if (actionError != null && restoreErrors.Count > 0)
            throw new AggregateException("Dungeon floor factory failed and side-effect rollback was incomplete.",
                new[] { actionError }.Concat(restoreErrors));
        if (actionError != null)
            ExceptionDispatchInfo.Capture(actionError).Throw();
        if (restoreErrors.Count > 0)
            throw new AggregateException("Dungeon floor factory completed but side-effect rollback was incomplete.",
                restoreErrors);

        TryRestore(() => MineShaft.bugLevelLoop = originalBugLevelLoop, restoreErrors);
        if (restoreErrors.Count > 0)
            throw new AggregateException("Dungeon floor factory completed but audio rollback was incomplete.",
                restoreErrors);

        return result;
    }

    private static Dictionary<int, MineInfo> CapturePermanentMineChanges()
    {
        var snapshot = new Dictionary<int, MineInfo>();
        foreach (KeyValuePair<int, MineInfo> pair in MineShaft.permanentMineChanges)
        {
            if (pair.Value == null)
                throw new InvalidOperationException("MineShaft.permanentMineChanges contains a null MineInfo entry.");
            snapshot.Add(pair.Key, CloneMineInfo(pair.Value));
        }
        return snapshot;
    }

    private static void RestorePermanentMineChanges(Dictionary<int, MineInfo> snapshot)
    {
        if (snapshot == null)
            throw new ArgumentNullException(nameof(snapshot));

        MineShaft.permanentMineChanges.Clear();
        foreach (KeyValuePair<int, MineInfo> pair in snapshot)
            MineShaft.permanentMineChanges.Add(pair.Key, CloneMineInfo(pair.Value));
    }

    private static MineInfo CloneMineInfo(MineInfo source)
    {
        if (source == null)
            throw new ArgumentNullException(nameof(source));

        return new MineInfo
        {
            platformContainersLeft = source.platformContainersLeft,
            chestsLeft = source.chestsLeft,
            coalCartsLeft = source.coalCartsLeft,
            elevator = source.elevator
        };
    }

    private static void TryRestore(Action restore, List<Exception> errors)
    {
        try { restore(); }
        catch (Exception ex) { errors.Add(ex); }
    }
}
