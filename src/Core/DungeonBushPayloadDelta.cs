using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace QuickSave.Core;

internal readonly struct DungeonBushMutableValues
{
    public DungeonBushMutableValues(float health) => Health = health;
    public float Health { get; }
}

/// <summary>
/// Only remaining health on an exact vanilla non-walnut Bush is mutable. Walnut bushes
/// are excluded because they carry a NetMutex used for one-time walnut collection.
/// Every other captured field, including source position, season, greenhouse state and
/// source rectangle, must match exactly.
/// </summary>
internal static class DungeonBushPayloadDelta
{
    public static DungeonBushMutableValues Preflight(string savedPayload, string currentPayload, string entityKey)
    {
        if (savedPayload == null) throw new ArgumentNullException(nameof(savedPayload));
        if (currentPayload == null) throw new ArgumentNullException(nameof(currentPayload));
        if (entityKey == null) throw new ArgumentNullException(nameof(entityKey));

        Dictionary<string, string> saved = ReadPayload(savedPayload, entityKey, "saved");
        Dictionary<string, string> current = ReadPayload(currentPayload, entityKey, "factory");
        if (!IsExactType(ReadString(saved, "$type", entityKey, "saved"))
            || !IsExactType(ReadString(current, "$type", entityKey, "factory")))
            throw new NotSupportedException("Bush adapter only supports the exact vanilla Bush type at " + entityKey);

        int savedSize = ReadInt(saved, "size", entityKey, "saved");
        int currentSize = ReadInt(current, "size", entityKey, "factory");
        if (savedSize < 0 || savedSize > 3 || currentSize < 0 || currentSize > 3)
            throw new NotSupportedException("Walnut or unknown Bush sizes are not supported at " + entityKey);

        (int savedX, int savedY) = ReadTilePosition(saved, entityKey, "saved");
        (int currentX, int currentY) = ReadTilePosition(current, entityKey, "factory");
        if (savedX != currentX || savedY != currentY)
            throw new NotSupportedException("Bush tile position changed at " + entityKey);
        string identityPrefix = "bush:" + savedX.ToString(CultureInfo.InvariantCulture)
            + "," + savedY.ToString(CultureInfo.InvariantCulture) + "#";
        if (!entityKey.StartsWith(identityPrefix, StringComparison.Ordinal)
            || !int.TryParse(entityKey.Substring(identityPrefix.Length), NumberStyles.None,
                CultureInfo.InvariantCulture, out int ordinal) || ordinal < 0)
            throw new NotSupportedException("Bush payload tile does not match its stable identity at " + entityKey);

        foreach (string name in saved.Keys.Union(current.Keys, StringComparer.Ordinal))
        {
            if (name == "health") continue;
            if (!current.TryGetValue(name, out string? actual)
                || !saved.TryGetValue(name, out string? expected)
                || !string.Equals(expected, actual, StringComparison.Ordinal))
                throw new NotSupportedException("Bush adapter cannot restore non-health state at "
                    + entityKey + " (field " + name + ").");
        }

        float savedHealth = ReadHealth(saved, entityKey, "saved");
        _ = ReadHealth(current, entityKey, "factory");
        return new DungeonBushMutableValues(savedHealth);
    }

    private static bool IsExactType(string typeId)
    {
        return string.Equals(typeId, "StardewValley.TerrainFeatures.Bush", StringComparison.Ordinal)
            || typeId.StartsWith("StardewValley.TerrainFeatures.Bush,", StringComparison.Ordinal);
    }

    private static Dictionary<string, string> ReadPayload(string json, string entityKey, string source)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Bush " + source + " payload must be a JSON object at " + entityKey);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (JsonProperty property in document.RootElement.EnumerateObject())
            if (!values.TryAdd(property.Name, property.Value.GetRawText()))
                throw new InvalidDataException("Bush payload contains a duplicate field at " + entityKey + ": " + property.Name);
        return values;
    }

    private static string ReadString(Dictionary<string, string> values, string name, string entityKey, string source)
    {
        if (!values.TryGetValue(name, out string? raw))
            throw new InvalidDataException("Bush " + source + " payload is missing " + name + " at " + entityKey);
        using JsonDocument document = JsonDocument.Parse(raw);
        if (document.RootElement.ValueKind != JsonValueKind.String)
            throw new InvalidDataException("Bush payload field is not a string at " + entityKey + ": " + name);
        return document.RootElement.GetString() ?? string.Empty;
    }

    private static int ReadInt(Dictionary<string, string> values, string name, string entityKey, string source)
    {
        string raw = ReadString(values, name, entityKey, source);
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
            throw new InvalidDataException("Bush " + name + " is invalid at " + entityKey);
        return value;
    }

    private static (int X, int Y) ReadTilePosition(Dictionary<string, string> values, string entityKey, string source)
    {
        string raw = ReadString(values, "tilePosition", entityKey, source);
        string[] parts = raw.Split(',');
        if (parts.Length != 2
            || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int x) || x < 0
            || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int y) || y < 0)
            throw new InvalidDataException("Bush tilePosition is invalid at " + entityKey);
        return (x, y);
    }

    private static float ReadHealth(Dictionary<string, string> values, string entityKey, string source)
    {
        string raw = ReadString(values, "health", entityKey, source);
        if (!float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float health)
            || !float.IsFinite(health) || health <= -1f || health > 0f)
            throw new InvalidDataException("Bush " + source + " health is outside the supported non-walnut range at " + entityKey);
        return health;
    }
}
