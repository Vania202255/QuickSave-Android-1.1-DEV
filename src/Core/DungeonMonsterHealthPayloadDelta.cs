using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace QuickSave.Core;

/// <summary>
/// Payload gate for restoring only Monster.Health. Position, facing, AI-related captured
/// fields, exact runtime type, and all other payload members must remain factory-identical.
/// </summary>
internal static class DungeonMonsterHealthPayloadDelta
{
    private static readonly HashSet<string> MutableHealthFields = new HashSet<string>(StringComparer.Ordinal)
    {
        "Health", "health"
    };

    public static int Preflight(string savedPayload, string currentPayload, string entityKey)
    {
        if (savedPayload == null) throw new ArgumentNullException(nameof(savedPayload));
        if (currentPayload == null) throw new ArgumentNullException(nameof(currentPayload));
        if (string.IsNullOrWhiteSpace(entityKey) || !DungeonEntityStableIdentity.IsListIndex(entityKey))
            throw new NotSupportedException("Monster health restore requires a list-index identity with unchanged collection order.");

        using JsonDocument savedDocument = JsonDocument.Parse(savedPayload);
        using JsonDocument currentDocument = JsonDocument.Parse(currentPayload);
        Dictionary<string, JsonElement> saved = ReadObject(savedDocument.RootElement, "saved");
        Dictionary<string, JsonElement> current = ReadObject(currentDocument.RootElement, "current");

        if (!saved.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(current.Keys))
            throw new InvalidDataException("Monster payload fields changed between snapshot and factory output.");

        string savedType = ReadString(saved, "$type");
        string currentType = ReadString(current, "$type");
        if (!string.Equals(savedType, currentType, StringComparison.Ordinal)
            || !savedType.StartsWith("StardewValley.Monsters.", StringComparison.Ordinal))
            throw new NotSupportedException("Monster health adapter accepts only the exact vanilla Monster runtime type.");

        foreach (KeyValuePair<string, JsonElement> field in saved)
        {
            if (MutableHealthFields.Contains(field.Key))
                continue;
            if (!string.Equals(field.Value.GetRawText(), current[field.Key].GetRawText(), StringComparison.Ordinal))
                throw new NotSupportedException("Monster payload delta exceeds health-only coverage at field "
                    + field.Key + " for " + entityKey);
        }

        int savedHealth = ReadConsistentInt(saved, "Health", "health", "saved health");
        int currentHealth = ReadConsistentInt(current, "Health", "health", "current health");
        int savedMaxHealth = ReadConsistentInt(saved, "MaxHealth", "maxHealth", "saved MaxHealth");
        int currentMaxHealth = ReadConsistentInt(current, "MaxHealth", "maxHealth", "current MaxHealth");
        if (savedMaxHealth != currentMaxHealth)
            throw new NotSupportedException("Monster MaxHealth changed; health-only restore cannot reconcile it.");
        if (savedMaxHealth <= 0 || savedHealth <= 0 || savedHealth > savedMaxHealth
            || currentHealth <= 0 || currentHealth > currentMaxHealth)
            throw new InvalidDataException("Monster health or MaxHealth is outside the supported live range.");

        return savedHealth;
    }

    private static Dictionary<string, JsonElement> ReadObject(JsonElement root, string label)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Monster " + label + " payload root must be a JSON object.");
        var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (JsonProperty property in root.EnumerateObject())
        {
            if (!values.TryAdd(property.Name, property.Value))
                throw new InvalidDataException("Monster " + label + " payload contains a duplicate field: " + property.Name);
        }
        return values;
    }

    private static string ReadString(Dictionary<string, JsonElement> values, string name)
    {
        if (!values.TryGetValue(name, out JsonElement value) || value.ValueKind != JsonValueKind.String)
            throw new InvalidDataException("Monster payload is missing a string " + name + " field.");
        return value.GetString() ?? throw new InvalidDataException("Monster payload has a null " + name + " field.");
    }

    private static int ReadConsistentInt(
        Dictionary<string, JsonElement> values, string primaryName, string fallbackName, string label)
    {
        bool hasPrimary = TryReadInt(values, primaryName, out int primary);
        bool hasFallback = TryReadInt(values, fallbackName, out int fallback);
        if (!hasPrimary && !hasFallback)
            throw new InvalidDataException("Monster payload is missing " + label + ".");
        if (hasPrimary && hasFallback && primary != fallback)
            throw new InvalidDataException("Monster payload has conflicting " + label + " fields.");
        return hasPrimary ? primary : fallback;
    }

    private static bool TryReadInt(Dictionary<string, JsonElement> values, string name, out int result)
    {
        result = 0;
        if (!values.TryGetValue(name, out JsonElement value))
            return false;
        if (value.ValueKind == JsonValueKind.String)
        {
            string? text = value.GetString();
            return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out result);
        }
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out result);
    }
}
