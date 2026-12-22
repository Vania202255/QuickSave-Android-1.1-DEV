using System;
using System.Collections.Generic;
using System.Linq;
using StardewValley;
using StardewValley.Locations;

namespace QuickSave.Core;

/// <summary>
/// Keeps vanilla save serialization separate from transient generated dungeon caches.
/// Stardew's own SaveGame.getSaveEnumerator serializes Game1.locations; generated
/// MineShaft/VolcanoDungeon instances live in static registries and aren't part of that list.
/// </summary>
internal static class DynamicLocationSnapshot
{
    /// <summary>
    /// Return exactly the vanilla location collection for SaveGame XML.
    /// Do not append activeMines or VolcanoDungeon.activeLevels here: those are transient
    /// runtime caches and serializing them as ordinary locations is not a supported vanilla
    /// save path. Their live state is audited separately and currently reported as partial.
    /// </summary>
    public static List<GameLocation> BuildSerializedLocations()
    {
        var result = new List<GameLocation>();
        var visited = new HashSet<GameLocation>(ReferenceEqualityComparer.Instance);
        foreach (GameLocation location in Game1.locations)
            Add(location, result, visited);
        return result;
    }

    /// <summary>Capture all currently reachable locations for passive audit only.</summary>
    public static List<GameLocation> BuildLiveLocations()
    {
        var result = new List<GameLocation>();
        var visited = new HashSet<GameLocation>(ReferenceEqualityComparer.Instance);
        foreach (GameLocation location in Game1.locations)
            Add(location, result, visited);
        foreach (MineShaft mine in MineShaft.activeMines)
        {
            if (IsGeneratedMine(mine))
                Add(mine, result, visited);
        }
        foreach (VolcanoDungeon level in VolcanoDungeon.activeLevels)
        {
            if (IsGeneratedVolcano(level))
                Add(level, result, visited);
        }
        if (IsGeneratedLocation(Game1.currentLocation))
            Add(Game1.currentLocation!, result, visited);
        return result;
    }

    public static bool IsGeneratedLocationName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;
        return MineShaft.IsGeneratedLevel(name) || VolcanoDungeon.IsGeneratedLevel(name);
    }

    /// <summary>
    /// Drop stale generated-floor caches from the world being replaced by QuickLoad.
    /// The quickload target's runtime location is resolved again after vanilla loading.
    /// </summary>
    public static void ClearGeneratedCachesForLoad()
    {
        Game1.locations.RemoveAll(IsGeneratedLocation);
        MineShaft.activeMines.Clear();
        VolcanoDungeon.activeLevels.Clear();
        ModLog.Info("Generated dungeon caches cleared before vanilla QuickLoad; target floor will be resolved after world loading.");
    }

    /// <summary>
    /// Reattach generated locations which are actually present in a legacy serialized
    /// location list. New generations don't serialize these transient locations.
    /// </summary>
    public static DynamicLocationRestoreResult RestoreFromLoadedWorld()
    {
        List<MineShaft> mines = Game1.locations.OfType<MineShaft>().Where(IsGeneratedMine).ToList();
        List<VolcanoDungeon> volcanoLevels = Game1.locations.OfType<VolcanoDungeon>().Where(IsGeneratedVolcano).ToList();
        foreach (MineShaft mine in mines)
            Game1.locations.Remove(mine);
        foreach (VolcanoDungeon level in volcanoLevels)
            Game1.locations.Remove(level);
        MineShaft.activeMines.RemoveAll(IsGeneratedMine);
        VolcanoDungeon.activeLevels.RemoveAll(IsGeneratedVolcano);
        foreach (MineShaft mine in mines)
        {
            if (!MineShaft.activeMines.Any(existing => string.Equals(existing.NameOrUniqueName, mine.NameOrUniqueName, StringComparison.Ordinal)))
                MineShaft.activeMines.Add(mine);
        }
        foreach (VolcanoDungeon level in volcanoLevels)
        {
            if (!VolcanoDungeon.activeLevels.Any(existing => string.Equals(existing.NameOrUniqueName, level.NameOrUniqueName, StringComparison.Ordinal)))
                VolcanoDungeon.activeLevels.Add(level);
        }
        return CaptureCurrentGeneratedLocations();
    }

    public static DynamicLocationRestoreResult CaptureCurrentGeneratedLocations()
    {
        List<MineShaft> mines = MineShaft.activeMines.Where(IsGeneratedMine).ToList();
        List<VolcanoDungeon> volcanoLevels = VolcanoDungeon.activeLevels.Where(IsGeneratedVolcano).ToList();
        return new DynamicLocationRestoreResult(mines, volcanoLevels);
    }

    private static bool IsGeneratedLocation(GameLocation? location)
    {
        return location is MineShaft mine && IsGeneratedMine(mine)
            || location is VolcanoDungeon volcano && IsGeneratedVolcano(volcano);
    }

    private static bool IsGeneratedMine(MineShaft? mine)
    {
        return mine != null && MineShaft.IsGeneratedLevel(mine.NameOrUniqueName);
    }

    private static bool IsGeneratedVolcano(VolcanoDungeon? level)
    {
        return level != null && VolcanoDungeon.IsGeneratedLevel(level.NameOrUniqueName);
    }

    private static void Add(GameLocation location, List<GameLocation> result, HashSet<GameLocation> visited)
    {
        if (location != null && visited.Add(location))
            result.Add(location);
    }
}

internal sealed class DynamicLocationRestoreResult
{
    public DynamicLocationRestoreResult(IReadOnlyCollection<MineShaft> mines, IReadOnlyCollection<VolcanoDungeon> volcanoLevels)
    {
        this.MineCount = mines.Count;
        this.VolcanoCount = volcanoLevels.Count;
        this.MineNames = mines.Select(location => location.NameOrUniqueName).ToArray();
        this.VolcanoNames = volcanoLevels.Select(location => location.NameOrUniqueName).ToArray();
    }

    public int MineCount { get; }
    public int VolcanoCount { get; }
    public string[] MineNames { get; }
    public string[] VolcanoNames { get; }

    public string Describe()
    {
        return "mineLevels=" + this.MineCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + " [" + string.Join(",", this.MineNames) + "]"
            + ", volcanoLevels=" + this.VolcanoCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + " [" + string.Join(",", this.VolcanoNames) + "]";
    }
}
