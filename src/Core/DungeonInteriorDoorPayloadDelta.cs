using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace QuickSave.Core;

/// <summary>
/// Only the boolean open state of an exact vanilla InteriorDoor is mutable. Its source
/// tile and runtime type must match, while map tile deltas restore the corresponding
/// visual tile changes in the same floor transaction.
/// </summary>
internal static class DungeonInteriorDoorPayloadDelta
{
    private static readonly HashSet<string> RequiredFields = new(StringComparer.Ordinal)
    {
        "$type", "$value", "$doorTile", "Position"
    };

    public static bool Preflight(string savedPayload, string currentPayload, string entityKey)
    {
        if (savedPayload == null) throw new ArgumentNullException(nameof(savedPayload));
        if (currentPayload == null) throw new ArgumentNullException(nameof(currentPayload));
        if (entityKey == null) throw new ArgumentNullException(nameof(entityKey));

        Dictionary<string, string> saved = ReadPayload(savedPayload, entityKey, "saved");
        Dictionary<string, string> current = ReadPayload(currentPayload, entityKey, "factory");
        if (!saved.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(RequiredFields)
            || !current.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(RequiredFields))
            throw new InvalidDataException("InteriorDoor payload has missing or unsupported fields at " + entityKey);
        if (!IsExactType(saved["$type"]) || !IsExactType(current["$type"]))
            throw new NotSupportedException("InteriorDoor payload contains a non-vanilla runtime type at " + entityKey);

        if (!string.Equals(saved["$doorTile"], current["$doorTile"], StringComparison.Ordinal))
            throw new NotSupportedException("InteriorDoor retained tile reference changed at " + entityKey);

        string position = saved["Position"];
        if (!string.Equals(position, current["Position"], StringComparison.Ordinal))
            throw new NotSupportedException("InteriorDoor source position changed at " + entityKey);
        string[] coordinates = position.Split(',');
        if (coordinates.Length != 2
            || !int.TryParse(coordinates[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int x) || x < 0
            || !int.TryParse(coordinates[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int y) || y < 0)
            throw new InvalidDataException("InteriorDoor source position is invalid at " + entityKey);
        string prefix = x.ToString(CultureInfo.InvariantCulture) + "," + y.ToString(CultureInfo.InvariantCulture) + "#";
        if (!entityKey.StartsWith(prefix, StringComparison.Ordinal)
            || !int.TryParse(entityKey.Substring(prefix.Length), NumberStyles.None,
                CultureInfo.InvariantCulture, out int ordinal) || ordinal < 0)
            throw new NotSupportedException("InteriorDoor payload position does not match its stable identity at " + entityKey);

        if (!bool.TryParse(saved["$value"], out bool isOpen)
            || !bool.TryParse(current["$value"], out _))
            throw new InvalidDataException("InteriorDoor open state is invalid at " + entityKey);
        return isOpen;
    }

    private static bool IsExactType(string typeId)
    {
        return string.Equals(typeId, "StardewValley.InteriorDoor", StringComparison.Ordinal)
            || typeId.StartsWith("StardewValley.InteriorDoor,", StringComparison.Ordinal);
    }

    private static Dictionary<string, string> ReadPayload(string json, string entityKey, string source)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("InteriorDoor " + source + " payload must be an object at " + entityKey);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (JsonProperty property in document.RootElement.EnumerateObject())
        {
            if (property.Value.ValueKind != JsonValueKind.String)
                throw new InvalidDataException("InteriorDoor payload field must be a string at " + entityKey + ": " + property.Name);
            if (!values.TryAdd(property.Name, property.Value.GetString() ?? string.Empty))
                throw new InvalidDataException("InteriorDoor payload contains a duplicate field at " + entityKey + ": " + property.Name);
        }
        return values;
    }
}
