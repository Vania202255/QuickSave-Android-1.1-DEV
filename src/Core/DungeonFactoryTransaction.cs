using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using StardewValley;
using StardewValley.Locations;

namespace QuickSave.Core;

/// <summary>
/// Runs generated-floor factories without replacing or advancing Game1.random. On failure it
/// restores location registration and generated-floor caches; on every exit it restores the
/// current-location reference, music track, and daily mine-generation bookkeeping touched by
/// vanilla MineShaft.loadLevel/chooseLevelType.
/// </summary>
internal static class DungeonFactoryTransaction
{
    public static T Execute<T>(Func<T> create)
    {
        if (create == null) throw new ArgumentNullException(nameof(create));

        GameLocation? originalCurrentLocation = Game1.currentLocation;
        string originalMusicTrack = Game1.getMusicTrackName();
        GameLocation[] originalLocations = Game1.locations.ToArray();
        Dictionary<string, GameLocation> originalLookup = DungeonLocationLookupCache.CaptureRuntime(typeof(Game1));
        MineShaft[] originalMines = MineShaft.activeMines.ToArray();
        VolcanoDungeon[] originalVolcanoLevels = VolcanoDungeon.activeLevels.ToArray();
        DungeonCollectionSnapshot<int> originalMushroomLevels =
            DungeonCollectionSnapshot<int>.Capture(MineShaft.mushroomLevelsGeneratedToday);
        DungeonCollectionSnapshot<Microsoft.Xna.Framework.Rectangle> originalVolcanoSetPieces =
            DungeonCollectionSnapshot<Microsoft.Xna.Framework.Rectangle>.Capture(VolcanoDungeon.setPieceAreas);

        // MineShaft.loadLevel can advance the Desert Festival's deepest-level tracker
        // and the team's Calico Egg rating while merely reconstructing a floor.
        FieldInfo festivalDepthField = typeof(MineShaft).GetField(
            "deepestLevelOnCurrentDesertFestivalRun", BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(typeof(MineShaft).FullName, "deepestLevelOnCurrentDesertFestivalRun");
        int originalFestivalDepth = Convert.ToInt32(festivalDepthField.GetValue(null),
            System.Globalization.CultureInfo.InvariantCulture);
        object team = Game1.player?.team
            ?? throw new InvalidOperationException("The active farmer team is unavailable during dungeon factory restore.");
        object ratingField = DungeonReflection.ReadMember(team, "calicoEggSkullCavernRating")
            ?? throw new MissingMemberException(team.GetType().FullName, "calicoEggSkullCavernRating");
        PropertyInfo ratingValueProperty = ratingField.GetType().GetProperty("Value",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new MissingMemberException(ratingField.GetType().FullName, "Value");
        if (!ratingValueProperty.CanRead || !ratingValueProperty.CanWrite)
            throw new InvalidOperationException("The Calico Egg rating field cannot be safely snapshotted.");
        object? originalCalicoRating = ratingValueProperty.GetValue(ratingField);

        try
        {
            return create();
        }
        catch (Exception factoryError)
        {
            var rollbackErrors = new List<Exception>();

            // Newly-created floors own temporary xTile content managers. Remove their
            // registrations and dispose those managers without calling gameplay cleanup
            // (which could collect essential debris into the live farmer inventory).
            MineShaft[] newMines = MineShaft.activeMines
                .Where(mine => !originalMines.Contains(mine)).ToArray();
            VolcanoDungeon[] newVolcanoLevels = VolcanoDungeon.activeLevels
                .Where(level => !originalVolcanoLevels.Contains(level)).ToArray();
            DungeonCacheDisposal.DisposeAndClear(newMines,
                mine => DisposeMapContent(mine, typeof(MineShaft)), () => { },
                error => rollbackErrors.Add(error));
            DungeonCacheDisposal.DisposeAndClear(newVolcanoLevels,
                level => DisposeMapContent(level, typeof(VolcanoDungeon)), () => { },
                error => rollbackErrors.Add(error));

            TryRestore(() => Replace(Game1.locations, originalLocations), rollbackErrors);
            TryRestore(() => Replace(MineShaft.activeMines, originalMines), rollbackErrors);
            TryRestore(() => Replace(VolcanoDungeon.activeLevels, originalVolcanoLevels), rollbackErrors);
            TryRestore(() => DungeonLocationLookupCache.RestoreRuntime(typeof(Game1), originalLookup), rollbackErrors);
            if (rollbackErrors.Count > 0)
                throw new AggregateException("Dungeon factory failed and global cache rollback was incomplete.",
                    new[] { factoryError }.Concat(rollbackErrors));
            throw;
        }
        finally
        {
            Game1.currentLocation = originalCurrentLocation;

            // MineShaft.chooseLevelType may add a floor to this daily set while rebuilding
            // its deterministic map. Reconstructing a floor must not consume that gameplay
            // allowance, even when the restore transaction itself succeeds.
            originalMushroomLevels.Restore(MineShaft.mushroomLevelsGeneratedToday);

            // VolcanoDungeon.GenerateLevel uses this static list as generation scratch
            // data (including ApplySetPieces). It is not floor-owned state; leaving the
            // last reconstructed floor's rectangles globally active leaks one floor's
            // layout into later generation work.
            originalVolcanoSetPieces.Restore(VolcanoDungeon.setPieceAreas);

            // Floor reconstruction is not player progression: undo any festival reward
            // bookkeeping performed by MineShaft.loadLevel.
            festivalDepthField.SetValue(null, originalFestivalDepth);
            ratingValueProperty.SetValue(ratingField, originalCalicoRating);

            // MineShaft.loadLevel forces the track to "none" on level 20. That is a
            // location-load side effect, not part of the saved floor state.
            try
            {
                string currentMusicTrack = Game1.getMusicTrackName();
                if (!string.Equals(currentMusicTrack, originalMusicTrack, StringComparison.Ordinal)
                    && !string.IsNullOrEmpty(originalMusicTrack))
                    Game1.changeMusicTrack(originalMusicTrack);
            }
            catch (Exception ex)
            {
                ModLog.Warn("Unable to restore music track after dungeon floor factory: " + ex.Message);
            }
        }
    }

    private static void DisposeMapContent(object location, Type runtimeType)
    {
        FieldInfo? contentField = runtimeType.GetField("mapContent",
            BindingFlags.Instance | BindingFlags.NonPublic);
        if (contentField == null)
            throw new MissingFieldException(runtimeType.FullName, "mapContent");

        object? content = contentField.GetValue(location);
        if (content is IDisposable disposable)
        {
            disposable.Dispose();
            return;
        }
        if (content == null)
            return;

        MethodInfo? dispose = content.GetType().GetMethod("Dispose",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            binder: null, types: Type.EmptyTypes, modifiers: null);
        if (dispose == null)
            throw new MissingMethodException(content.GetType().FullName, "Dispose()");
        dispose.Invoke(content, null);
    }

    private static void Replace<T>(IList<T> target, IReadOnlyList<T> snapshot)
    {
        target.Clear();
        for (int i = 0; i < snapshot.Count; i++)
            target.Add(snapshot[i]);
    }

    private static void TryRestore(Action restore, List<Exception> errors)
    {
        try { restore(); }
        catch (Exception ex) { errors.Add(ex); }
    }
}
