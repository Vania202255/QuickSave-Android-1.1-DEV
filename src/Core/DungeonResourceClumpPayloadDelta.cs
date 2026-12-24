using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace QuickSave.Core;

internal readonly struct DungeonResourceClumpMutableValues
{
    public DungeonResourceClumpMutableValues(float health)
    {
        Health = health;
    }

    public float Health { get; }
}

/// <summary>
/// Pure payload gate for ResourceClump. Only its remaining health may differ.
/// Location, dimensions, clump kind, texture, mod data and all other state must match.
/// </summary>
internal static class DungeonResourceClumpPayloadDelta
{
    public static DungeonResourceClumpMutableValues Preflight(
        string savedPayload, string currentPayload, string entityKey)
    {
        if (savedPayload == null) throw new ArgumentNullException(nameof(savedPayload));
        if (currentPayload == null) throw new ArgumentNullException(nameof(currentPayload));
        if (entityKey == null) throw new ArgumentNullException(nameof(entityKey));

        Dictionary<string, string> expected = ReadPayload(savedPayload);
        Dictionary<string, string> current = ReadPayload(currentPayload);

        if (!IsExactType(ReadString(expected, "$type", entityKey, "saved"))
            || !IsExactType(ReadString(current, "$type", entityKey, "factory")))
            throw new NotSupportedException("ResourceClump adapter only supports the exact vanilla type at " + entityKey);
        (int savedX, int savedY) = ReadTile(expected, entityKey, "saved");
        (int currentX, int currentY) = ReadTile(current, entityKey, "factory");
        int parentSheetIndex = ReadInt(expected, "parentSheetIndex", entityKey, "saved");
        int width = ReadInt(expected, "width", entityKey, "saved");
        int height = ReadInt(expected, "height", entityKey, "saved");
        if (savedX != currentX || savedY != currentY
            || ReadInt(current, "parentSheetIndex", entityKey, "factory") != parentSheetIndex
            || ReadInt(current, "width", entityKey, "factory") != width
            || ReadInt(current, "height", entityKey, "factory") != height)
            throw new NotSupportedException("ResourceClump identity changed at " + entityKey);
        if (parentSheetIndex < 0 || width <= 0 || height <= 0)
            throw new InvalidDataException("ResourceClump identity fields are invalid at " + entityKey);
        string identityPrefix = "resourceClump:" + savedX.ToString(CultureInfo.InvariantCulture)
            + "," + savedY.ToString(CultureInfo.InvariantCulture) + ":"
            + parentSheetIndex.ToString(CultureInfo.InvariantCulture) + ":"
            + width.ToString(CultureInfo.InvariantCulture) + "x"
            + height.ToString(CultureInfo.InvariantCulture) + "#";
        if (!entityKey.StartsWith(identityPrefix, StringComparison.Ordinal)
            || !int.TryParse(entityKey.Substring(identityPrefix.Length), NumberStyles.None,
                CultureInfo.InvariantCulture, out int duplicateOrdinal) || duplicateOrdinal < 0)
            throw new NotSupportedException("ResourceClump payload does not match its stable identity at " + entityKey);

        foreach (string name in expected.Keys.Union(current.Keys, StringComparer.Ordinal))
        {
            if (name == "health")
                continue;
            if (!expected.TryGetValue(name, out string? savedValue)
                || !current.TryGetValue(name, out string? currentValue)
                || !string.Equals(savedValue, currentValue, StringComparison.Ordinal))
                throw new NotSupportedException("ResourceClump adapter cannot restore non-health state at "
                    + entityKey + " (field " + name + ").");
        }

        float savedHealth = ReadHealth(expected, entityKey, "saved");
        _ = ReadHealth(current, entityKey, "factory");
        return new DungeonResourceClumpMutableValues(savedHealth);
    }

    private static bool IsExactType(string typeId)
    {
        return string.Equals(typeId, "StardewValley.TerrainFeatures.ResourceClump", StringComparison.Ordinal)
            || typeId.StartsWith("StardewValley.TerrainFeatures.ResourceClump,", StringComparison.Ordinal);
    }

    private static string ReadString(Dictionary<string, string> values, string name, string entityKey, string source)
    {
        if (!values.TryGetValue(name, out string? raw))
            throw new InvalidDataException("ResourceClump " + source + " payload is missing " + name + " at " + entityKey);
        using JsonDocument document = JsonDocument.Parse(raw);
        if (document.RootElement.ValueKind != JsonValueKind.String)
            throw new InvalidDataException("ResourceClump field is not a string at " + entityKey + ": " + name);
        return document.RootElement.GetString() ?? string.Empty;
    }

    private static int ReadInt(Dictionary<string, string> values, string name, string entityKey, string source)
    {
        string raw = ReadString(values, name, entityKey, source);
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
            throw new InvalidDataException("ResourceClump " + name + " is invalid at " + entityKey);
        return value;
    }

    private static (int X, int Y) ReadTile(Dictionary<string, string> values, string entityKey, string source)
    {
        string raw = ReadString(values, "tile", entityKey, source);
        string[] parts = raw.Split(',');
        if (parts.Length != 2
            || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int x) || x < 0
            || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int y) || y < 0)
            throw new InvalidDataException("ResourceClump tile is invalid at " + entityKey);
        return (x, y);
    }

    private static float ReadHealth(Dictionary<string, string> values, string entityKey, string source)
    {
        if (!values.TryGetValue("health", out string? raw))
            throw new InvalidDataException("ResourceClump " + source + " payload is missing health at " + entityKey);
        using JsonDocument value = JsonDocument.Parse(raw);
        if (value.RootElement.ValueKind != JsonValueKind.String
            || !float.TryParse(value.RootElement.GetString(), NumberStyles.Float,
                CultureInfo.InvariantCulture, out float parsed)
            || float.IsNaN(parsed) || float.IsInfinity(parsed) || parsed <= 0f)
            throw new InvalidDataException("ResourceClump " + source + " health is invalid at " + entityKey);
        return parsed;
    }

    private static Dictionary<string, string> ReadPayload(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("ResourceClump payload must be a JSON object.");
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (JsonProperty property in document.RootElement.EnumerateObject())
        {
            if (!values.TryAdd(property.Name, property.Value.GetRawText()))
                throw new InvalidDataException("ResourceClump payload contains a duplicate field: " + property.Name);
        }
        return values;
    }
}
