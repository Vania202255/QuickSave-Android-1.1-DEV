using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace QuickSave.Core;

internal readonly struct DungeonHoeDirtMutableValues
{
    public DungeonHoeDirtMutableValues(int state, string fertilizer)
    {
        State = state;
        Fertilizer = fertilizer;
    }

    public int State { get; }
    public string Fertilizer { get; }
}

/// <summary>
/// Pure payload gate for HoeDirt. Only state and fertilizer may differ; crop and queued
/// actions remain unsupported and every other captured field must already match.
/// </summary>
internal static class DungeonHoeDirtPayloadDelta
{
    public static DungeonHoeDirtMutableValues Preflight(
        string savedPayload, string currentPayload, string entityKey)
    {
        if (savedPayload == null) throw new ArgumentNullException(nameof(savedPayload));
        if (currentPayload == null) throw new ArgumentNullException(nameof(currentPayload));
        if (entityKey == null) throw new ArgumentNullException(nameof(entityKey));

        Dictionary<string, string> expected = ReadPayload(savedPayload);
        Dictionary<string, string> current = ReadPayload(currentPayload);
        EnsureUnsupportedNestedStateAbsent(expected, entityKey);
        EnsureUnsupportedNestedStateAbsent(current, entityKey);

        foreach (string name in expected.Keys.Union(current.Keys, StringComparer.Ordinal))
        {
            if (name == "state" || name == "fertilizer")
                continue;
            if (!expected.TryGetValue(name, out string? savedValue)
                || !current.TryGetValue(name, out string? currentValue)
                || !string.Equals(savedValue, currentValue, StringComparison.Ordinal))
                throw new NotSupportedException("HoeDirt adapter cannot restore non-state payload at "
                    + entityKey + " (field " + name + ").");
        }

        int savedState = ReadInt(expected, "state", entityKey);
        _ = ReadInt(current, "state", entityKey);
        string savedFertilizer = ReadString(expected, "fertilizer", entityKey);
        _ = ReadString(current, "fertilizer", entityKey);
        if (savedState < 0)
            throw new InvalidDataException("Saved HoeDirt state is negative at " + entityKey);
        return new DungeonHoeDirtMutableValues(savedState, savedFertilizer);
    }

    private static void EnsureUnsupportedNestedStateAbsent(Dictionary<string, string> values, string entityKey)
    {
        foreach (string name in new[] { "crop", "queuedActions" })
        {
            if (values.TryGetValue(name, out string? raw) && !IsEmptyJsonContainer(raw))
                throw new NotSupportedException("HoeDirt adapter does not restore nested state at "
                    + entityKey + " (field " + name + ").");
        }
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
            throw new InvalidDataException("HoeDirt payload must be a JSON object.");
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (JsonProperty property in document.RootElement.EnumerateObject())
        {
            if (!values.TryAdd(property.Name, property.Value.GetRawText()))
                throw new InvalidDataException("HoeDirt payload contains a duplicate field: " + property.Name);
        }
        return values;
    }

    private static int ReadInt(Dictionary<string, string> values, string name, string entityKey)
    {
        if (!values.TryGetValue(name, out string? raw))
            throw new InvalidDataException("HoeDirt payload is missing " + name + " at " + entityKey);
        using JsonDocument value = JsonDocument.Parse(raw);
        if (value.RootElement.ValueKind != JsonValueKind.String
            || !int.TryParse(value.RootElement.GetString(), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out int parsed))
            throw new InvalidDataException("HoeDirt payload has invalid " + name + " at " + entityKey);
        return parsed;
    }

    private static string ReadString(Dictionary<string, string> values, string name, string entityKey)
    {
        if (!values.TryGetValue(name, out string? raw))
            throw new InvalidDataException("HoeDirt payload is missing " + name + " at " + entityKey);
        using JsonDocument value = JsonDocument.Parse(raw);
        if (value.RootElement.ValueKind != JsonValueKind.String)
            throw new InvalidDataException("HoeDirt payload has invalid " + name + " at " + entityKey);
        return value.RootElement.GetString() ?? string.Empty;
    }
}
