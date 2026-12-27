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

        return result;
    }

    private static void TryRestore(Action restore, List<Exception> errors)
    {
        try { restore(); }
        catch (Exception ex) { errors.Add(ex); }
    }
}
