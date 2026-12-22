using System;
using System.Collections.Generic;
using System.Linq;
using StardewValley;
using StardewValley.Locations;

namespace QuickSave.Core;

/// <summary>
/// Builds the location graph written into QuickSave's vanilla-format SaveGame XML.
/// Generated MineShaft and VolcanoDungeon instances are held in game-owned static
/// registries, so they must be added to the snapshot graph explicitly. On load they
/// are reattached to those registries at Preloaded, before the player location is restored.
/// </summary>
internal static class DynamicLocationSnapshot
{
    public static List<GameLocation> BuildSerializedLocations()
    {
        var result = new List<GameLocation>();
        var visited = new HashSet<GameLocation>(ReferenceEqualityComparer.Instance);

        foreach (GameLocation location in Game1.locations)
            Add(location, result, visited);

        // These are the actual live floor instances, not regenerated replacements.
        // Including them in SaveGame.locations lets the game's normal serializer persist
        // their objects, terrain features, resource clumps, characters and doors.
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

    /// <summary>Capture all currently reachable locations, including dynamic caches.</summary>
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
    /// Clear stale instances from the world being replaced. The target instances will be
    /// deserialized from the staged SaveGame XML and reattached at Preloaded.
    /// </summary>
    public static void ClearGeneratedCachesForLoad()
    {
        Game1.locations.RemoveAll(IsGeneratedLocation);
        MineShaft.clearActiveMines();
        VolcanoDungeon.ClearAllLevels();
        ModLog.Info("Generated dungeon caches cleared before vanilla QuickLoad; serialized floor instances will be reattached after SaveGame.Load.");
    }

    /// <summary>
    /// Reattach generated locations deserialized from SaveGame.locations to their
    /// owning game registries. Never create a replacement floor here.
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
