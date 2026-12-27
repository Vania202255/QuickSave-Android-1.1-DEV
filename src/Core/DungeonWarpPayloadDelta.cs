using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace QuickSave.Core;

internal readonly struct DungeonWarpMutableValues
{
    public DungeonWarpMutableValues(int sourceX, int sourceY, string targetName, int targetX, int targetY, bool flipFarmer, bool npcOnly)
    {
        SourceX = sourceX;
        SourceY = sourceY;
        TargetName = targetName;
        TargetX = targetX;
        TargetY = targetY;
        FlipFarmer = flipFarmer;
        NpcOnly = npcOnly;
    }

    public int SourceX { get; }
    public int SourceY { get; }
    public string TargetName { get; }
    public int TargetX { get; }
    public int TargetY { get; }
    public bool FlipFarmer { get; }
    public bool NpcOnly { get; }
}

/// <summary>
/// Narrow payload gate for exact vanilla Warp instances. Source coordinates and runtime
/// type are immutable identity; only destination name/coordinates and the two vanilla
/// behavior flags may differ. Any extra, missing, or changed field fails closed.
/// </summary>
internal static class DungeonWarpPayloadDelta
{
    private static readonly HashSet<string> MutableFields = new(StringComparer.Ordinal)
    {
        "TargetName", "TargetX", "TargetY", "flipFarmer", "npcOnly"
    };

    private static readonly HashSet<string> RequiredFields = new(StringComparer.Ordinal)
    {
        "$type", "x", "y", "X", "Y", "TargetName", "TargetX", "TargetY", "flipFarmer", "npcOnly"
    };

    public static DungeonWarpMutableValues Preflight(string savedPayload, string currentPayload, string entityKey)
    {
        if (savedPayload == null) throw new ArgumentNullException(nameof(savedPayload));
        if (currentPayload == null) throw new ArgumentNullException(nameof(currentPayload));
        if (entityKey == null) throw new ArgumentNullException(nameof(entityKey));

        Dictionary<string, string> saved = ReadPayload(savedPayload, entityKey, "saved");
        Dictionary<string, string> current = ReadPayload(currentPayload, entityKey, "factory");
        if (!saved.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(RequiredFields)
            || !current.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(RequiredFields))
            throw new InvalidDataException("Warp payload has missing or unsupported fields at " + entityKey);
        if (!IsExactWarpTypeId(saved["$type"]) || !IsExactWarpTypeId(current["$type"]))
            throw new NotSupportedException("Warp payload contains a non-vanilla runtime type at " + entityKey);

        int savedX = ReadNonNegativeInt(saved, "X", entityKey);
        int savedY = ReadNonNegativeInt(saved, "Y", entityKey);
        int savedFieldX = ReadNonNegativeInt(saved, "x", entityKey);
        int savedFieldY = ReadNonNegativeInt(saved, "y", entityKey);
        int currentX = ReadNonNegativeInt(current, "X", entityKey);
        int currentY = ReadNonNegativeInt(current, "Y", entityKey);
        int currentFieldX = ReadNonNegativeInt(current, "x", entityKey);
        int currentFieldY = ReadNonNegativeInt(current, "y", entityKey);
        if (savedX != savedFieldX || savedY != savedFieldY
            || currentX != currentFieldX || currentY != currentFieldY)
            throw new InvalidDataException("Warp source fields disagree at " + entityKey);
        string identityPrefix = "warp:" + savedX.ToString(CultureInfo.InvariantCulture)
            + "," + savedY.ToString(CultureInfo.InvariantCulture) + "#";
        if (!entityKey.StartsWith(identityPrefix, StringComparison.Ordinal)
            || !int.TryParse(entityKey.Substring(identityPrefix.Length), NumberStyles.None,
                CultureInfo.InvariantCulture, out int duplicateOrdinal) || duplicateOrdinal < 0)
            throw new NotSupportedException("Warp payload source tile does not match its stable identity at " + entityKey);

        foreach (string name in saved.Keys.Union(current.Keys, StringComparer.Ordinal))
        {
            if (MutableFields.Contains(name)) continue;
            if (!current.TryGetValue(name, out string? actual)
                || !string.Equals(saved[name], actual, StringComparison.Ordinal))
                throw new NotSupportedException("Warp adapter cannot restore source identity or unknown state at "
                    + entityKey + " (field " + name + ").");
        }

        string targetName = saved["TargetName"];
        if (string.IsNullOrWhiteSpace(targetName))
            throw new InvalidDataException("Warp target name is empty at " + entityKey);

        return new DungeonWarpMutableValues(
            savedX,
            savedY,
            targetName,
            ReadNonNegativeInt(saved, "TargetX", entityKey),
            ReadNonNegativeInt(saved, "TargetY", entityKey),
            ReadBoolean(saved, "flipFarmer", entityKey),
            ReadBoolean(saved, "npcOnly", entityKey));
    }

    private static bool IsExactWarpTypeId(string typeId)
    {
        return string.Equals(typeId, "StardewValley.Warp", StringComparison.Ordinal)
            || typeId.StartsWith("StardewValley.Warp,", StringComparison.Ordinal);
    }

    private static Dictionary<string, string> ReadPayload(string json, string entityKey, string source)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Warp " + source + " payload must be a JSON object at " + entityKey);

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (JsonProperty property in document.RootElement.EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.String)
                throw new InvalidDataException("Warp payload field must be a string at " + entityKey + ": " + property.Name);
            if (!values.TryAdd(property.Name, property.Value.GetString() ?? string.Empty))
                throw new InvalidDataException("Warp payload contains a duplicate field at " + entityKey + ": " + property.Name);
        }
        return values;
    }

    private static int ReadNonNegativeInt(Dictionary<string, string> values, string name, string entityKey)
    {
        if (!int.TryParse(values[name], NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) || value < 0)
            throw new InvalidDataException("Warp " + name + " is invalid at " + entityKey);
        return value;
    }

    private static bool ReadBoolean(Dictionary<string, string> values, string name, string entityKey)
    {
        if (!bool.TryParse(values[name], out bool value))
            throw new InvalidDataException("Warp " + name + " is invalid at " + entityKey);
        return value;
    }
}
