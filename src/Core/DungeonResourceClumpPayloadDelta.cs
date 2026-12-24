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
