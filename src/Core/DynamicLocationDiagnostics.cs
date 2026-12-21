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
            // Generated-floor APIs resolve by GameLocation.Name (GetMine/GetLevel),
            // not NameOrUniqueName. Store that exact lookup key in the runtime manifest.
            Name = location.Name,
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
    /// Resolves generated floors using the same caches as Stardew's GetMine/GetLevel APIs.
    /// Vanilla SaveGame.loadDataToLocations resolves each serialized generated location by
    /// calling Game1.getLocationFromName, which obtains the live instance from activeMines
    /// or activeLevels and copies the serialized collections into that instance. These
    /// locations are not required to be present in Game1.locations.
    /// </summary>
    public static bool TryRebindActiveCaches(IEnumerable<DynamicLocationSummary> expectedLocations, out int reboundCount, out string error)
    {
        reboundCount = 0;
        error = string.Empty;

        foreach (DynamicLocationSummary expected in expectedLocations)
        {
            GameLocation? active = FindActive(expected.Name);
            if (active == null)
            {
                // Some game/mod combinations may expose the generated instance through the
                // regular location list instead. Only adopt that exact loaded object; never
                // generate a replacement floor from a name-only lookup.
                active = FindLoadedDynamic(expected.Name);
                if (active == null)
                {
                    error = "Vanilla load did not expose the saved generated location in its active cache or loaded location list: "
                        + expected.Name
                        + " (mine cache=" + MineShaft.activeMines.Count.ToString()
                        + ", volcano cache=" + VolcanoDungeon.activeLevels.Count.ToString() + ")";
                    return false;
                }

                if (active is MineShaft loadedMine && expected.Kind == "MineShaft")
                {
                    if (!MineShaft.activeMines.Any(mine => ReferenceEquals(mine, loadedMine)))
                    {
                        MineShaft.activeMines.Add(loadedMine);
                        reboundCount++;
                    }
                }
                else if (active is VolcanoDungeon loadedVolcano && expected.Kind == "VolcanoDungeon")
                {
                    if (!VolcanoDungeon.activeLevels.Any(level => ReferenceEquals(level, loadedVolcano)))
                    {
                        VolcanoDungeon.activeLevels.Add(loadedVolcano);
                        reboundCount++;
                    }
                }
                else
                {
                    error = "Loaded generated location type does not match the snapshot for " + expected.Name;
                    return false;
                }
            }
            else if ((expected.Kind == "MineShaft" && active is not MineShaft)
                || (expected.Kind == "VolcanoDungeon" && active is not VolcanoDungeon))
            {
                error = "Active generated location type does not match the snapshot for " + expected.Name;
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
            return MineShaft.activeMines.FirstOrDefault(location => string.Equals(location.Name, name, StringComparison.OrdinalIgnoreCase));
        if (name.StartsWith("VolcanoDungeon", StringComparison.OrdinalIgnoreCase))
            return VolcanoDungeon.activeLevels.FirstOrDefault(location => string.Equals(location.Name, name, StringComparison.OrdinalIgnoreCase));
        return null;
    }

    public static bool IsDynamic(GameLocation location) => location is MineShaft || location is VolcanoDungeon;

    public static bool IsDynamicName(string name) =>
        name.StartsWith("UndergroundMine", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("VolcanoDungeon", StringComparison.OrdinalIgnoreCase);
}
