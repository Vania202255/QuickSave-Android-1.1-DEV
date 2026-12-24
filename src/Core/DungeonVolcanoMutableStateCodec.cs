using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace QuickSave.Core;

internal sealed class DungeonVolcanoMutableStateData
{
    public DungeonVolcanoMutableStateData(int width, int height, bool[,] water, bool[,] visible, List<(int X, int Y)> cooled)
    {
        Width = width;
        Height = height;
        Water = water;
        Visible = visible;
        CooledLavaTiles = cooled;
    }

    public int Width { get; }
    public int Height { get; }
    public bool[,] Water { get; }
    public bool[,] Visible { get; }
    public IReadOnlyList<(int X, int Y)> CooledLavaTiles { get; }
}

/// <summary>
/// Strict parser for the two mutable VolcanoDungeon payloads which are not regenerated
/// by the floor factory: the water visibility grid and cooled-lava coordinate set.
/// </summary>
internal static class DungeonVolcanoMutableStateCodec
{
    public static DungeonVolcanoMutableStateData Parse(
        string waterTilesJson, string cooledLavaTilesJson, int expectedWidth, int expectedHeight)
    {
        if (waterTilesJson == null) throw new ArgumentNullException(nameof(waterTilesJson));
        if (cooledLavaTilesJson == null) throw new ArgumentNullException(nameof(cooledLavaTilesJson));
        if (expectedWidth <= 0 || expectedHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(expectedWidth), "Expected volcano dimensions must be positive.");

        bool[,] water;
        bool[,] visible;
        int width;
        int height;
        using (JsonDocument document = JsonDocument.Parse(waterTilesJson))
        {
            Dictionary<string, JsonElement> root = ReadObject(document.RootElement, "waterTiles");
            RequireExactKeys(root, new[] { "width", "height", "cells" }, "waterTiles");
            width = ReadPositiveInt(root["width"], "waterTiles.width");
            height = ReadPositiveInt(root["height"], "waterTiles.height");
            if (width != expectedWidth || height != expectedHeight)
                throw new InvalidDataException("Volcano water grid dimensions do not match the saved map.");
            int expectedCells;
            try { expectedCells = checked(width * height); }
            catch (OverflowException ex) { throw new InvalidDataException("Volcano water grid dimensions overflow.", ex); }
            if (root["cells"].ValueKind != JsonValueKind.Array || root["cells"].GetArrayLength() != expectedCells)
                throw new InvalidDataException("Volcano water grid cell count is invalid.");

            water = new bool[width, height];
            visible = new bool[width, height];
            int index = 0;
            foreach (JsonElement cell in root["cells"].EnumerateArray())
            {
                Dictionary<string, JsonElement> fields = ReadObject(cell, "waterTiles.cells[" + index + "]");
                RequireExactKeys(fields, new[] { "isWater", "isVisible" }, "waterTiles cell");
                int x = index / height;
                int y = index % height;
                water[x, y] = ReadBool(fields["isWater"], "waterTiles.isWater");
                visible[x, y] = ReadBool(fields["isVisible"], "waterTiles.isVisible");
                index++;
            }
        }

        var cooled = new List<(int X, int Y)>();
        var seen = new HashSet<(int X, int Y)>();
        using (JsonDocument document = JsonDocument.Parse(cooledLavaTilesJson))
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("Volcano cooledLavaTiles payload must be a JSON object.");
            foreach (JsonProperty property in document.RootElement.EnumerateObject())
            {
                string[] coordinates = property.Name.Split(',');
                if (coordinates.Length != 2
                    || !int.TryParse(coordinates[0], System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out int x)
                    || !int.TryParse(coordinates[1], System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out int y)
                    || x < 0 || y < 0 || x >= width || y >= height)
                    throw new InvalidDataException("Volcano cooled-lava coordinate is invalid or outside the map: " + property.Name);
                bool isCooled = property.Value.ValueKind == JsonValueKind.True
                    || (property.Value.ValueKind == JsonValueKind.String
                        && bool.TryParse(property.Value.GetString(), out bool parsed) && parsed);
                if (!isCooled)
                    throw new InvalidDataException("Volcano cooled-lava entries must have a true value: " + property.Name);
                var point = (x, y);
                if (!seen.Add(point))
                    throw new InvalidDataException("Volcano cooled-lava payload contains a duplicate coordinate: " + property.Name);
                cooled.Add(point);
            }
        }

        cooled.Sort((left, right) => left.X != right.X ? left.X.CompareTo(right.X) : left.Y.CompareTo(right.Y));
        return new DungeonVolcanoMutableStateData(width, height, water, visible, cooled);
    }

    private static Dictionary<string, JsonElement> ReadObject(JsonElement element, string path)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException(path + " must be a JSON object.");
        var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (JsonProperty property in element.EnumerateObject())
            if (!result.TryAdd(property.Name, property.Value))
                throw new InvalidDataException(path + " contains a duplicate property: " + property.Name);
        return result;
    }

    private static void RequireExactKeys(Dictionary<string, JsonElement> values, string[] required, string path)
    {
        if (values.Count != required.Length)
            throw new InvalidDataException(path + " has an unexpected or missing property.");
        foreach (string name in required)
            if (!values.ContainsKey(name))
                throw new InvalidDataException(path + " is missing " + name + ".");
    }

    private static int ReadPositiveInt(JsonElement value, string path)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int parsed) || parsed <= 0)
            throw new InvalidDataException(path + " must be a positive integer.");
        return parsed;
    }

    private static bool ReadBool(JsonElement value, string path)
    {
        if (value.ValueKind != JsonValueKind.True && value.ValueKind != JsonValueKind.False)
            throw new InvalidDataException(path + " must be a JSON boolean.");
        return value.GetBoolean();
    }
}
