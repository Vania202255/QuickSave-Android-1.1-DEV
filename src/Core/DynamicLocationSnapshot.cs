using System;
using System.Collections.Generic;
using System.Linq;
using StardewValley;
using StardewValley.Locations;

namespace QuickSave.Core;

/// <summary>
/// Captures generated mine and volcano locations which live in game-owned static
/// collections instead of the normal Game1.locations list.
/// </summary>
internal static class DynamicLocationSnapshot
{
    public static List<GameLocation> BuildSerializedLocations()
    {
        var result = new List<GameLocation>();
        var visited = new HashSet<GameLocation>(ReferenceEqualityComparer.Instance);

        foreach (GameLocation location in Game1.locations)
        {
            Add(location, result, visited);
        }

        foreach (MineShaft mine in MineShaft.activeMines)
        {
            if (IsGeneratedMine(mine))
            {
                Add(mine, result, visited);
            }
        }

        foreach (VolcanoDungeon level in VolcanoDungeon.activeLevels)
        {
            if (IsGeneratedVolcano(level))
            {
                Add(level, result, visited);
            }
        }

        if (IsGeneratedLocation(Game1.currentLocation))
        {
            Add(Game1.currentLocation!, result, visited);
        }

        return result;
    }

    public static bool IsGeneratedLocationName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        return MineShaft.IsGeneratedLevel(name) || VolcanoDungeon.IsGeneratedLevel(name);
    }

    public static DynamicLocationRestoreResult RestoreFromLoadedWorld()
    {
        // At Preloaded, SMAPI has already raised SaveLoadedLocations, so these
        // deserialized instances are ready to be reattached to the game's static registries.
        List<MineShaft> mines = Game1.locations
            .OfType<MineShaft>()
            .Where(IsGeneratedMine)
            .ToList();
        List<VolcanoDungeon> volcanoLevels = Game1.locations
            .OfType<VolcanoDungeon>()
            .Where(IsGeneratedVolcano)
            .ToList();

        foreach (MineShaft mine in mines)
        {
            Game1.locations.Remove(mine);
        }
        foreach (VolcanoDungeon level in volcanoLevels)
        {
            Game1.locations.Remove(level);
        }

        MineShaft.activeMines.RemoveAll(IsGeneratedMine);
        VolcanoDungeon.activeLevels.RemoveAll(IsGeneratedVolcano);

        foreach (MineShaft mine in mines)
        {
            if (!MineShaft.activeMines.Any(existing => string.Equals(existing.NameOrUniqueName, mine.NameOrUniqueName, StringComparison.Ordinal)))
            {
                MineShaft.activeMines.Add(mine);
            }
        }

        foreach (VolcanoDungeon level in volcanoLevels)
        {
            if (!VolcanoDungeon.activeLevels.Any(existing => string.Equals(existing.NameOrUniqueName, level.NameOrUniqueName, StringComparison.Ordinal)))
            {
                VolcanoDungeon.activeLevels.Add(level);
            }
        }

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
        {
            result.Add(location);
        }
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
