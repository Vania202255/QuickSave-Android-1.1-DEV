using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace QuickSave.Core;

internal readonly struct DungeonGrassMutableValues
{
    public DungeonGrassMutableValues(int numberOfWeeds)
    {
        NumberOfWeeds = numberOfWeeds;
    }

    public int NumberOfWeeds { get; }
}

/// <summary>
/// Pure payload gate for Grass. Only numberOfWeeds may differ; grass type, source offset,
/// tile identity and every other captured field must already match the factory output.
/// </summary>
internal static class DungeonGrassPayloadDelta
{
    public static DungeonGrassMutableValues Preflight(
        string savedPayload, string currentPayload, string entityKey)
    {
        if (savedPayload == null) throw new ArgumentNullException(nameof(savedPayload));
        if (currentPayload == null) throw new ArgumentNullException(nameof(currentPayload));
        if (entityKey == null) throw new ArgumentNullException(nameof(entityKey));

        Dictionary<string, string> expected = ReadPayload(savedPayload);
        Dictionary<string, string> current = ReadPayload(currentPayload);
        foreach (string name in expected.Keys.Union(current.Keys, StringComparer.Ordinal))
        {
            if (name == "numberOfWeeds")
                continue;
            if (!expected.TryGetValue(name, out string? savedValue)
                || !current.TryGetValue(name, out string? currentValue)
                || !string.Equals(savedValue, currentValue, StringComparison.Ordinal))
                throw new NotSupportedException("Grass adapter cannot restore non-weed state at "
                    + entityKey + " (field " + name + ").");
        }

        int savedWeeds = ReadWeeds(expected, entityKey, "saved");
        _ = ReadWeeds(current, entityKey, "factory");
        return new DungeonGrassMutableValues(savedWeeds);
    }

    private static int ReadWeeds(Dictionary<string, string> values, string entityKey, string source)
    {
        if (!values.TryGetValue("numberOfWeeds", out string? raw))
            throw new InvalidDataException("Grass " + source + " payload is missing numberOfWeeds at " + entityKey);
        using JsonDocument value = JsonDocument.Parse(raw);
        if (value.RootElement.ValueKind != JsonValueKind.String
            || !int.TryParse(value.RootElement.GetString(), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out int parsed)
            || parsed < 0 || parsed > 4)
            throw new InvalidDataException("Grass " + source + " numberOfWeeds is outside the supported range at " + entityKey);
        return parsed;
    }

    private static Dictionary<string, string> ReadPayload(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Grass payload must be a JSON object.");
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (JsonProperty property in document.RootElement.EnumerateObject())
        {
            if (!values.TryAdd(property.Name, property.Value.GetRawText()))
                throw new InvalidDataException("Grass payload contains a duplicate field: " + property.Name);
        }
        return values;
    }
}
