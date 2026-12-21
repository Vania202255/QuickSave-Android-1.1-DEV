using System;
using System.Collections.Generic;
using System.Linq;
using StardewValley;
using StardewValley.Locations;

namespace QuickSave.Core;

internal static class DynamicLocationDiagnostics
{
    public static List<GameLocation> BuildLocationList()
    {
        var result = new List<GameLocation>(Game1.locations);
        var names = new HashSet<string>(result.Select(location => location.NameOrUniqueName), StringComparer.OrdinalIgnoreCase);

        void Add(GameLocation? location)
        {
            if (location != null && !string.IsNullOrWhiteSpace(location.NameOrUniqueName) && names.Add(location.NameOrUniqueName))
                result.Add(location);
        }

        foreach (MineShaft mine in MineShaft.activeMines)
            Add(mine);
        foreach (VolcanoDungeon level in VolcanoDungeon.activeLevels)
            Add(level);
        Add(Game1.currentLocation);
        return result;
    }

    public static List<DynamicLocationSummary> Capture(IEnumerable<GameLocation> locations) =>
        locations.Where(IsDynamic).Select(Capture).ToList();

    public static DynamicLocationSummary Capture(GameLocation location)
    {
        int width = 0, height = 0;
        if (location.map != null && location.map.Layers.Count > 0)
        {
            width = location.map.Layers[0].LayerWidth;
            height = location.map.Layers[0].LayerHeight;
        }

        int level = -1, layout = -1;
        string kind;
        if (location is MineShaft mine)
        {
            kind = "MineShaft";
            level = mine.mineLevel;
            layout = mine.loadedMapNumber;
        }
        else if (location is VolcanoDungeon volcano)
        {
            kind = "VolcanoDungeon";
            level = volcano.level.Value;
            layout = volcano.layoutIndex.Value;
        }
        else
        {
            kind = location.GetType().Name;
        }

        return new DynamicLocationSummary
        {
            Name = location.NameOrUniqueName,
            Kind = kind,
            MapPath = location.mapPath.Value ?? string.Empty,
            Level = level,
            LayoutId = layout,
            MapWidth = width,
            MapHeight = height,
            ObjectCount = location.Objects.Count(),
            CharacterCount = location.characters.Count,
            TerrainFeatureCount = location.terrainFeatures.Count(),
            LargeTerrainFeatureCount = location.largeTerrainFeatures.Count,
            ResourceClumpCount = location.resourceClumps.Count,
            DebrisCount = location.debris.Count
        };
    }

    /// <summary>
    /// Rebinds the game's generated-floor caches to the objects deserialized from the
    /// QuickSave SaveGame.locations list. The game resolves UndergroundMine/VolcanoDungeon
    /// names through these static caches; leaving an older cached instance in place makes
    /// GetMine/GetLevel return stale state or generate a fresh floor.
    /// </summary>
    public static bool TryRebindActiveCaches(IEnumerable<DynamicLocationSummary> expectedLocations, out int reboundCount, out string error)
    {
        reboundCount = 0;
        error = string.Empty;

        foreach (DynamicLocationSummary expected in expectedLocations)
        {
            if (expected.Kind == "MineShaft")
            {
                MineShaft? loaded = FindLoaded<MineShaft>(expected.Name);
                if (loaded == null)
                {
                    error = "Serialized MineShaft is missing from the loaded location list: " + expected.Name;
                    return false;
                }

                List<MineShaft> stale = MineShaft.activeMines
                    .Where(mine => string.Equals(mine.NameOrUniqueName, expected.Name, StringComparison.OrdinalIgnoreCase) && !ReferenceEquals(mine, loaded))
                    .ToList();
                foreach (MineShaft mine in stale)
                    MineShaft.activeMines.Remove(mine);

                if (!MineShaft.activeMines.Any(mine => ReferenceEquals(mine, loaded)))
                {
                    MineShaft.activeMines.Add(loaded);
                    reboundCount++;
                }
            }
            else if (expected.Kind == "VolcanoDungeon")
            {
                VolcanoDungeon? loaded = FindLoaded<VolcanoDungeon>(expected.Name);
                if (loaded == null)
                {
                    error = "Serialized VolcanoDungeon is missing from the loaded location list: " + expected.Name;
                    return false;
                }

                List<VolcanoDungeon> stale = VolcanoDungeon.activeLevels
                    .Where(level => string.Equals(level.NameOrUniqueName, expected.Name, StringComparison.OrdinalIgnoreCase) && !ReferenceEquals(level, loaded))
                    .ToList();
                foreach (VolcanoDungeon level in stale)
                    VolcanoDungeon.activeLevels.Remove(level);

                if (!VolcanoDungeon.activeLevels.Any(level => ReferenceEquals(level, loaded)))
                {
                    VolcanoDungeon.activeLevels.Add(loaded);
                    reboundCount++;
                }
            }
            else
            {
                error = "Unsupported generated location kind '" + expected.Kind + "' for " + expected.Name;
                return false;
            }
        }

        return true;
    }

    public static GameLocation? FindLoadedDynamic(string name)
    {
        if (Game1.locations != null)
        {
            GameLocation? loaded = Game1.locations.FirstOrDefault(location =>
                IsDynamic(location) && string.Equals(location.NameOrUniqueName, name, StringComparison.OrdinalIgnoreCase));
            if (loaded != null)
                return loaded;
        }

        return Game1.currentLocation != null && IsDynamic(Game1.currentLocation)
            && string.Equals(Game1.currentLocation.NameOrUniqueName, name, StringComparison.OrdinalIgnoreCase)
            ? Game1.currentLocation
            : null;
    }

    private static T? FindLoaded<T>(string name) where T : GameLocation
    {
        if (Game1.locations != null)
        {
            T? loaded = Game1.locations.OfType<T>().FirstOrDefault(location =>
                string.Equals(location.NameOrUniqueName, name, StringComparison.OrdinalIgnoreCase));
            if (loaded != null)
                return loaded;
        }

        return Game1.currentLocation is T current
            && string.Equals(current.NameOrUniqueName, name, StringComparison.OrdinalIgnoreCase)
            ? current
            : null;
    }

    public static GameLocation? FindActive(string name)
    {
        if (name.StartsWith("UndergroundMine", StringComparison.OrdinalIgnoreCase))
            return MineShaft.activeMines.FirstOrDefault(location => string.Equals(location.NameOrUniqueName, name, StringComparison.OrdinalIgnoreCase));
        if (name.StartsWith("VolcanoDungeon", StringComparison.OrdinalIgnoreCase))
            return VolcanoDungeon.activeLevels.FirstOrDefault(location => string.Equals(location.NameOrUniqueName, name, StringComparison.OrdinalIgnoreCase));
        return null;
    }

    public static bool IsDynamic(GameLocation location) => location is MineShaft || location is VolcanoDungeon;

    public static bool IsDynamicName(string name) =>
        name.StartsWith("UndergroundMine", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("VolcanoDungeon", StringComparison.OrdinalIgnoreCase);
}
