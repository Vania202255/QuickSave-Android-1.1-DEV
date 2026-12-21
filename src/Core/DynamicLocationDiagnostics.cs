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
        void Add(GameLocation? location) { if (location != null && !string.IsNullOrWhiteSpace(location.NameOrUniqueName) && names.Add(location.NameOrUniqueName)) result.Add(location); }
        foreach (MineShaft mine in MineShaft.activeMines) Add(mine);
        foreach (VolcanoDungeon level in VolcanoDungeon.activeLevels) Add(level);
        Add(Game1.currentLocation);
        return result;
    }
    public static List<DynamicLocationSummary> Capture(IEnumerable<GameLocation> locations) => locations.Where(IsDynamic).Select(Capture).ToList();
    public static DynamicLocationSummary Capture(GameLocation location)
    {
        int width = 0, height = 0;
        if (location.map != null && location.map.Layers.Count > 0) { width = location.map.Layers[0].LayerWidth; height = location.map.Layers[0].LayerHeight; }
        int level = -1, layout = -1; string kind;
        if (location is MineShaft mine) { kind = "MineShaft"; level = mine.mineLevel; layout = mine.loadedMapNumber; }
        else if (location is VolcanoDungeon volcano) { kind = "VolcanoDungeon"; level = volcano.level.Value; layout = volcano.layoutIndex.Value; }
        else kind = location.GetType().Name;
        return new DynamicLocationSummary { Name = location.NameOrUniqueName, Kind = kind, MapPath = location.mapPath.Value ?? string.Empty,
            Level = level, LayoutId = layout, MapWidth = width, MapHeight = height, ObjectCount = location.Objects.Count(),
            CharacterCount = location.characters.Count, TerrainFeatureCount = location.terrainFeatures.Count(),
            LargeTerrainFeatureCount = location.largeTerrainFeatures.Count, ResourceClumpCount = location.resourceClumps.Count, DebrisCount = location.debris.Count };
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
    public static bool IsDynamicName(string name) => name.StartsWith("UndergroundMine", StringComparison.OrdinalIgnoreCase) || name.StartsWith("VolcanoDungeon", StringComparison.OrdinalIgnoreCase);
}
