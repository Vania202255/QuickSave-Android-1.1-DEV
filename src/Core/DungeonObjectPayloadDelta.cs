using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace QuickSave.Core;

internal readonly struct DungeonObjectMutableValues
{
    public DungeonObjectMutableValues(int stack, int quality)
    {
        Stack = stack;
        Quality = quality;
    }

    public int Stack { get; }
    public int Quality { get; }
}

/// <summary>
/// Pure payload gate for the narrow base-object adapter. It allows only Stack and Quality
/// to differ and rejects nested runtime state which the adapter cannot reconstruct.
/// </summary>
internal static class DungeonObjectPayloadDelta
{
    private static readonly string[] UnsupportedNestedNames =
    {
        "Items", "items", "heldObject", "heldItems", "lastInputItem", "netLightSource",
        "lightSource", "customBuff", "internalSound", "_machineAnimation",
        "inventory", "attachments", "boots", "rings", "item", "Item", "chunks", "Chunks"
    };

    public static DungeonObjectMutableValues Preflight(
        string savedPayload, string currentPayload, string entityKey)
    {
        if (savedPayload == null) throw new ArgumentNullException(nameof(savedPayload));
        if (currentPayload == null) throw new ArgumentNullException(nameof(currentPayload));
        if (entityKey == null) throw new ArgumentNullException(nameof(entityKey));

        Dictionary<string, string> expected = ReadPayload(savedPayload);
        Dictionary<string, string> current = ReadPayload(currentPayload);
        EnsureNoUnsupportedNestedState(expected, entityKey);
        EnsureNoUnsupportedNestedState(current, entityKey);
        EnsureEmptyDictionary(expected, "tempData", entityKey);
        EnsureEmptyDictionary(current, "tempData", entityKey);

        foreach (string name in expected.Keys.Union(current.Keys, StringComparer.Ordinal))
        {
            if (name == "Stack" || name == "Quality")
                continue;
            if (!expected.TryGetValue(name, out string? savedValue)
                || !current.TryGetValue(name, out string? currentValue)
                || !string.Equals(savedValue, currentValue, StringComparison.Ordinal))
                throw new NotSupportedException("Base object adapter cannot restore non-stack state at "
                    + entityKey + " (field " + name + ").");
        }

        int savedStack = ReadInt(expected, "Stack", entityKey);
        int savedQuality = ReadInt(expected, "Quality", entityKey);
        _ = ReadInt(current, "Stack", entityKey);
        _ = ReadInt(current, "Quality", entityKey);
        if (savedStack < 0 || savedQuality < 0 || savedQuality > 4)
            throw new InvalidDataException("Saved base object stack or quality is outside the supported range: " + entityKey);

        return new DungeonObjectMutableValues(savedStack, savedQuality);
    }

    private static void EnsureNoUnsupportedNestedState(Dictionary<string, string> values, string entityKey)
    {
        foreach (string name in UnsupportedNestedNames)
        {
            if (values.TryGetValue(name, out string? raw) && !IsEmptyJsonContainer(raw))
                throw new NotSupportedException("Base object adapter does not restore nested state at "
                    + entityKey + " (field " + name + ").");
        }
    }

    private static void EnsureEmptyDictionary(Dictionary<string, string> values, string name, string entityKey)
    {
        if (values.TryGetValue(name, out string? raw) && !IsEmptyJsonContainer(raw))
            throw new NotSupportedException("Base object adapter does not restore non-empty " + name + " at " + entityKey);
    }

    private static bool IsEmptyJsonContainer(string raw)
    {
        using JsonDocument document = JsonDocument.Parse(raw);
        JsonElement root = document.RootElement;
        return root.ValueKind == JsonValueKind.Null
            || (root.ValueKind == JsonValueKind.Object && !root.EnumerateObject().Any())
            || (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() == 0);
    }

    private static Dictionary<string, string> ReadPayload(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Dungeon entity payload must be a JSON object.");
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (JsonProperty property in document.RootElement.EnumerateObject())
        {
            if (!values.TryAdd(property.Name, property.Value.GetRawText()))
                throw new InvalidDataException("Dungeon entity payload contains a duplicate field: " + property.Name);
        }
        return values;
    }

    private static int ReadInt(Dictionary<string, string> values, string name, string entityKey)
    {
        if (!values.TryGetValue(name, out string? raw))
            throw new InvalidDataException("Dungeon entity payload is missing " + name + " at " + entityKey);
        using JsonDocument value = JsonDocument.Parse(raw);
        if (value.RootElement.ValueKind != JsonValueKind.String
            || !int.TryParse(value.RootElement.GetString(), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out int parsed))
            throw new InvalidDataException("Dungeon entity payload has invalid " + name + " at " + entityKey);
        return parsed;
    }
}
