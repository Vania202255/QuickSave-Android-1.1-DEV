using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace QuickSave.Core;

internal readonly struct DungeonBreakableContainerMutableValues
{
    public DungeonBreakableContainerMutableValues(int health)
    {
        Health = health;
    }

    public int Health { get; }
}

/// <summary>
/// Pure payload gate for BreakableContainer. Only remaining health may differ; item identity,
/// break configuration, position, mod data and every other captured field must match.
/// </summary>
internal static class DungeonBreakableContainerPayloadDelta
{
    public static DungeonBreakableContainerMutableValues Preflight(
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
                throw new NotSupportedException("BreakableContainer adapter cannot restore non-health state at "
                    + entityKey + " (field " + name + ").");
        }

        int savedHealth = ReadHealth(expected, entityKey, "saved");
        _ = ReadHealth(current, entityKey, "factory");
        return new DungeonBreakableContainerMutableValues(savedHealth);
    }

    private static int ReadHealth(Dictionary<string, string> values, string entityKey, string source)
    {
        if (!values.TryGetValue("health", out string? raw))
            throw new InvalidDataException("BreakableContainer " + source + " payload is missing health at " + entityKey);
        using JsonDocument value = JsonDocument.Parse(raw);
        if (value.RootElement.ValueKind != JsonValueKind.String
            || !int.TryParse(value.RootElement.GetString(), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out int parsed)
            || parsed <= 0)
            throw new InvalidDataException("BreakableContainer " + source + " health is invalid at " + entityKey);
        return parsed;
    }

    private static Dictionary<string, string> ReadPayload(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("BreakableContainer payload must be a JSON object.");
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (JsonProperty property in document.RootElement.EnumerateObject())
        {
            if (!values.TryAdd(property.Name, property.Value.GetRawText()))
                throw new InvalidDataException("BreakableContainer payload contains a duplicate field: " + property.Name);
        }
        return values;
    }
}
