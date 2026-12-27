using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace QuickSave.Core;

internal readonly struct DungeonTreeMutableValues
{
    public DungeonTreeMutableValues(float health) => Health = health;
    public float Health { get; }
}

/// <summary>
/// Pure payload gate for the exact vanilla Tree type. Remaining health is the only
/// mutable value this adapter may restore. Tree species, growth, stump/tap/seed/moss,
/// temporary-green-rain, fertilizer, modData and every other persisted field must match.
/// </summary>
internal static class DungeonTreePayloadDelta
{
    public static DungeonTreeMutableValues Preflight(string savedPayload, string currentPayload, string entityKey)
    {
        if (savedPayload == null) throw new ArgumentNullException(nameof(savedPayload));
        if (currentPayload == null) throw new ArgumentNullException(nameof(currentPayload));
        if (entityKey == null) throw new ArgumentNullException(nameof(entityKey));

        Dictionary<string, string> expected = ReadPayload(savedPayload);
        Dictionary<string, string> current = ReadPayload(currentPayload);
        foreach (string name in expected.Keys.Union(current.Keys, StringComparer.Ordinal))
        {
            if (name == "health") continue;
            if (!expected.TryGetValue(name, out string? before)
                || !current.TryGetValue(name, out string? after)
                || !string.Equals(before, after, StringComparison.Ordinal))
                throw new NotSupportedException("Tree adapter cannot restore non-health state at "
                    + entityKey + " (field " + name + ").");
        }

        float savedHealth = ReadHealth(expected, entityKey, "saved");
        _ = ReadHealth(current, entityKey, "factory");
        return new DungeonTreeMutableValues(savedHealth);
    }

    private static float ReadHealth(Dictionary<string, string> values, string entityKey, string source)
    {
        if (!values.TryGetValue("health", out string? raw))
            throw new InvalidDataException("Tree " + source + " payload is missing health at " + entityKey);
        using JsonDocument value = JsonDocument.Parse(raw);
        if (value.RootElement.ValueKind != JsonValueKind.String
            || !float.TryParse(value.RootElement.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float health)
            || float.IsNaN(health) || float.IsInfinity(health) || health <= 0f || health > 10f)
            throw new InvalidDataException("Tree " + source + " health is outside the supported vanilla range at " + entityKey);
        return health;
    }

    private static Dictionary<string, string> ReadPayload(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Tree payload must be a JSON object.");
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (JsonProperty property in document.RootElement.EnumerateObject())
            if (!values.TryAdd(property.Name, property.Value.GetRawText()))
                throw new InvalidDataException("Tree payload contains a duplicate field: " + property.Name);
        return values;
    }
}
