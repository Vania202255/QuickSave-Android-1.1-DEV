using System;
using System.Globalization;
using System.IO;
using StardewValley;
using StardewValley.Locations;
using xTile;

namespace QuickSave.DungeonEngine.StardewAdapter;

/// <summary>
/// Read-only capture of the exact inputs required to recreate the one current generated floor.
/// It captures only floor identity, base-map dimensions, factory selectors, and the complete
/// per-floor Random state. Tile mutations and entity payloads remain separate restore contracts.
/// </summary>
public static class DungeonFloorSnapshotCapture
{
    public static DungeonFloorSnapshot? CaptureCurrentFloor(
        GameLocation gameCurrentLocation,
        string farmerCurrentLocationName)
    {
        if (gameCurrentLocation == null)
            throw new ArgumentNullException(nameof(gameCurrentLocation));
        string gameName = gameCurrentLocation.NameOrUniqueName;
        if (string.IsNullOrWhiteSpace(gameName) || string.IsNullOrWhiteSpace(farmerCurrentLocationName))
            throw new InvalidDataException("Dungeon capture requires trusted game and farmer location identities.");
        if (!string.Equals(gameName, farmerCurrentLocationName, StringComparison.Ordinal))
            throw new InvalidDataException("Game and farmer locations do not identify the same current floor.");

        if (gameCurrentLocation is MineShaft mine && MineShaft.IsGeneratedLevel(gameName, out int mineLevel))
            return CaptureMine(mine, gameName, mineLevel);
        if (gameCurrentLocation is VolcanoDungeon volcano
            && VolcanoDungeon.IsGeneratedLevel(gameName, out int volcanoLevel))
            return CaptureVolcano(volcano, gameName, volcanoLevel);

        return null;
    }

    private static DungeonFloorSnapshot CaptureMine(MineShaft mine, string name, int parsedLevel)
    {
        int actualLevel = ReadInt(mine, "mineLevel");
        if (actualLevel != parsedLevel
            || !string.Equals(MineShaft.GetLevelName(actualLevel), name, StringComparison.Ordinal))
            throw new InvalidDataException("Current MineShaft name and level do not match: " + name);

        int loadedMapNumber = ReadInt(mine, "loadedMapNumber");
        string mapPath = ReadString(mine, "mapPath");
        string expectedMapPath = DungeonFloorSnapshot.MineMapPrefix
            + loadedMapNumber.ToString(CultureInfo.InvariantCulture);
        if (loadedMapNumber < 0 || !string.Equals(mapPath, expectedMapPath, StringComparison.Ordinal))
            throw new InvalidDataException("Current MineShaft map identity is inconsistent: " + name);

        var random = DungeonRuntimeReflection.ReadMember(mine, "mineRandom") as Random
            ?? throw new NotSupportedException("Current MineShaft does not expose a supported local System.Random.");
        (int width, int height) = ReadMapDimensions(mine);

        var snapshot = new DungeonFloorSnapshot
        {
            Floor = new DungeonFloorDescriptor(name, "mine", actualLevel, mapPath),
            LoadedMapNumber = loadedMapNumber,
            MapWidth = width,
            MapHeight = height,
            RandomState = DungeonRandomStateAdapter.Capture(random)
        };
        snapshot.Validate();
        return snapshot;
    }

    private static DungeonFloorSnapshot CaptureVolcano(VolcanoDungeon volcano, string name, int parsedLevel)
    {
        int actualLevel = ReadInt(volcano, "level");
        if (actualLevel != parsedLevel
            || !string.Equals(VolcanoDungeon.GetLevelName(actualLevel), name, StringComparison.Ordinal))
            throw new InvalidDataException("Current VolcanoDungeon name and level do not match: " + name);

        int generationSeed = ReadInt(volcano, "generationSeed");
        int layoutIndex = ReadInt(volcano, "layoutIndex");
        string mapPath = ReadString(volcano, "mapPath");
        if (!string.Equals(mapPath, DungeonFloorSnapshot.VolcanoTemplateMapPath, StringComparison.Ordinal))
            throw new InvalidDataException("Current VolcanoDungeon map identity is unsupported: " + name);

        var random = DungeonRuntimeReflection.ReadMember(volcano, "generationRandom") as Random
            ?? throw new NotSupportedException("Current VolcanoDungeon does not expose a supported local System.Random.");
        (int width, int height) = ReadMapDimensions(volcano);

        var snapshot = new DungeonFloorSnapshot
        {
            Floor = new DungeonFloorDescriptor(name, "volcano", actualLevel, mapPath),
            GenerationSeed = generationSeed,
            LayoutIndex = layoutIndex,
            MapWidth = width,
            MapHeight = height,
            RandomState = DungeonRandomStateAdapter.Capture(random)
        };
        snapshot.Validate();
        return snapshot;
    }

    private static (int Width, int Height) ReadMapDimensions(GameLocation location)
    {
        object rawMap = DungeonRuntimeReflection.ReadMember(location, "Map")
            ?? DungeonRuntimeReflection.ReadMember(location, "map")
            ?? throw new InvalidOperationException("Current generated floor has no initialized xTile map.");
        if (rawMap is not Map map || map.Layers.Count == 0)
            throw new InvalidOperationException("Current generated floor has no readable xTile layers.");

        int width = map.Layers[0].LayerWidth;
        int height = map.Layers[0].LayerHeight;
        if (width <= 0 || height <= 0)
            throw new InvalidDataException("Current generated floor has invalid map dimensions.");
        for (int i = 1; i < map.Layers.Count; i++)
        {
            if (map.Layers[i].LayerWidth != width || map.Layers[i].LayerHeight != height)
                throw new NotSupportedException("Generated floor layers have inconsistent dimensions; capture is fail-closed.");
        }
        return (width, height);
    }

    private static int ReadInt(object target, string member)
    {
        object value = DungeonRuntimeReflection.UnwrapNetFieldValue(
            DungeonRuntimeReflection.ReadMember(target, member))
            ?? throw new InvalidDataException("Required dungeon factory field is missing: " + member);
        return Convert.ToInt32(value, CultureInfo.InvariantCulture);
    }

    private static string ReadString(object target, string member)
    {
        object value = DungeonRuntimeReflection.UnwrapNetFieldValue(
            DungeonRuntimeReflection.ReadMember(target, member))
            ?? throw new InvalidDataException("Required dungeon factory field is missing: " + member);
        return Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
    }
}
