using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.Xna.Framework;
using QuickSave.DungeonEngine;
using StardewValley;
using StardewValley.Locations;

namespace QuickSave.DungeonEngine.StardewAdapter;

/// <summary>
/// Restores vanilla generation bookkeeping and the exact global RNG stream changed
/// while a floor is reconstructed. Game1.random itself is never replaced.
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
        Dictionary<int, MineInfoSnapshot> originalPermanentMineChanges = CapturePermanentMineChanges();
        int originalLowestMineLevel = Game1.netWorldState.Value.LowestMineLevel;
        int originalLowestMineLevelForOrder = Game1.netWorldState.Value.LowestMineLevelForOrder;
        var originalBugLevelLoop = MineShaft.bugLevelLoop;
        Random originalGlobalRandom = Game1.random
            ?? throw new InvalidOperationException("Game1.random is unavailable during dungeon factory creation.");
        DungeonRandomStateDto originalGlobalRandomState = DungeonRandomStateAdapter.Capture(originalGlobalRandom);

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
        TryRestorePermanentMineChanges(originalPermanentMineChanges, restoreErrors);
        TryRestoreMineDepth(originalLowestMineLevel, originalLowestMineLevelForOrder, restoreErrors);

        TryRestore(() =>
        {
            string currentTrack = Game1.getMusicTrackName();
            if (!string.Equals(currentTrack, originalMusicTrack, StringComparison.Ordinal)
                && !string.IsNullOrEmpty(originalMusicTrack))
                Game1.changeMusicTrack(originalMusicTrack);
        }, restoreErrors);

        TryRestoreBugLevelLoop(originalBugLevelLoop, restoreErrors);
        TryRestoreGlobalRandom(originalGlobalRandom, originalGlobalRandomState, restoreErrors);

        if (actionError != null && restoreErrors.Count > 0)
            throw new AggregateException("Dungeon floor factory failed and side-effect rollback was incomplete.",
                new[] { actionError }.Concat(restoreErrors));
        if (actionError != null)
            ExceptionDispatchInfo.Capture(actionError).Throw();
        if (restoreErrors.Count > 0)
            throw new AggregateException("Dungeon floor factory completed but side-effect rollback was incomplete.",
                restoreErrors);

        return result;
    }

    private static Dictionary<int, MineInfoSnapshot> CapturePermanentMineChanges()
    {
        var snapshot = new Dictionary<int, MineInfoSnapshot>();
        foreach (KeyValuePair<int, MineInfo> pair in MineShaft.permanentMineChanges)
        {
            if (pair.Value == null)
                throw new InvalidOperationException("MineShaft.permanentMineChanges contains a null MineInfo entry.");
            snapshot.Add(pair.Key, new MineInfoSnapshot(pair.Value));
        }
        return snapshot;
    }

    private static void RestorePermanentMineChanges(Dictionary<int, MineInfoSnapshot> snapshot)
    {
        if (snapshot == null)
            throw new ArgumentNullException(nameof(snapshot));

        MineShaft.permanentMineChanges.Clear();
        foreach (KeyValuePair<int, MineInfoSnapshot> pair in snapshot)
        {
            pair.Value.RestoreOriginal();
            MineShaft.permanentMineChanges.Add(pair.Key, pair.Value.Original);
        }
    }

    private static void TryRestorePermanentMineChanges(
        Dictionary<int, MineInfoSnapshot> snapshot, List<Exception> errors)
    {
        try { RestorePermanentMineChanges(snapshot); }
        catch (Exception ex) { errors.Add(ex); }
    }

    private static void TryRestoreMineDepth(int lowestMineLevel, int lowestMineLevelForOrder,
        List<Exception> errors)
    {
        try
        {
            Game1.netWorldState.Value.LowestMineLevel = lowestMineLevel;
            Game1.netWorldState.Value.LowestMineLevelForOrder = lowestMineLevelForOrder;
        }
        catch (Exception ex) { errors.Add(ex); }
    }

    private static void TryRestoreBugLevelLoop(StardewValley.ICue originalBugLevelLoop,
        List<Exception> errors)
    {
        try { MineShaft.bugLevelLoop = originalBugLevelLoop; }
        catch (Exception ex) { errors.Add(ex); }
    }

    private static void TryRestoreGlobalRandom(Random originalRandom, DungeonRandomStateDto snapshot,
        List<Exception> errors)
    {
        try
        {
            if (!ReferenceEquals(Game1.random, originalRandom))
                throw new InvalidOperationException("Game1.random instance changed during dungeon factory execution.");
            DungeonRandomStateAdapter.Restore(originalRandom, snapshot);
            if (!DungeonRandomStateAdapter.Verify(originalRandom, snapshot))
                throw new InvalidOperationException("Game1.random state did not verify after dungeon factory rollback.");
        }
        catch (Exception ex) { errors.Add(ex); }
    }

    /// <summary>
    /// MineInfo contains only four integer counters in the audited runtime. Retain each
    /// original object reference and restore its values so external holders don't see
    /// replacement instances after the factory rollback.
    /// </summary>
    private readonly struct MineInfoSnapshot
    {
        public MineInfo Original { get; }
        private readonly int _platformContainersLeft;
        private readonly int _chestsLeft;
        private readonly int _coalCartsLeft;
        private readonly int _elevator;

        public MineInfoSnapshot(MineInfo original)
        {
            Original = original ?? throw new ArgumentNullException(nameof(original));
            _platformContainersLeft = original.platformContainersLeft;
            _chestsLeft = original.chestsLeft;
            _coalCartsLeft = original.coalCartsLeft;
            _elevator = original.elevator;
        }

        public void RestoreOriginal()
        {
            Original.platformContainersLeft = _platformContainersLeft;
            Original.chestsLeft = _chestsLeft;
            Original.coalCartsLeft = _coalCartsLeft;
            Original.elevator = _elevator;
        }
    }

    private static void TryRestore(Action restore, List<Exception> errors)
    {
        try { restore(); }
        catch (Exception ex) { errors.Add(ex); }
    }
}
