using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace QuickSave.Core;

/// <summary>
/// Narrow adapter for the exact base StardewValley.Object type. It can restore only Stack
/// and Quality; identity, item data, modData, nested items and every other payload field
/// must already match the factory-created object exactly.
/// </summary>
internal sealed class DungeonObjectRestoreAdapter : IDungeonEntityRestoreAdapter
{
    public string Collection => "objects";
    public string RuntimeTypeId => typeof(StardewValley.Object).AssemblyQualifiedName
        ?? throw new InvalidOperationException("StardewValley.Object has no assembly-qualified type identity.");

    public void Preflight(object existing, DungeonEntityDto saved)
    {
        StardewValley.Object item = RequireExactObject(existing, saved);
        Dictionary<string, string> expected = ReadPayload(saved.Payload);
        Dictionary<string, string> current = ReadPayload(DungeonStateCapture.CaptureEntityPayloadJson(item));

        EnsureNoUnsupportedNestedState(expected, saved.Key);
        EnsureNoUnsupportedNestedState(current, saved.Key);
        EnsureEmptyDictionary(expected, "tempData", saved.Key);
        EnsureEmptyDictionary(current, "tempData", saved.Key);

        foreach (string name in expected.Keys.Union(current.Keys, StringComparer.Ordinal))
        {
            if (name == "Stack" || name == "Quality")
                continue;
            if (!expected.TryGetValue(name, out string? savedValue)
                || !current.TryGetValue(name, out string? currentValue)
                || !string.Equals(savedValue, currentValue, StringComparison.Ordinal))
                throw new NotSupportedException("Base object adapter cannot restore non-stack state at "
                    + saved.Key + " (field " + name + ").");
        }

        int savedStack = ReadInt(expected, "Stack", saved.Key);
        int savedQuality = ReadInt(expected, "Quality", saved.Key);
        _ = ReadInt(current, "Stack", saved.Key);
        _ = ReadInt(current, "Quality", saved.Key);
        if (savedStack < 0 || savedQuality < 0 || savedQuality > 4)
            throw new InvalidDataException("Saved base object stack or quality is outside the supported range: " + saved.Key);
    }

    public object CaptureRollback(object existing)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (existing.GetType() != typeof(StardewValley.Object))
            throw new NotSupportedException("Base object adapter received a derived runtime type.");
        var item = (StardewValley.Object)existing;
        return new ObjectMutableSnapshot(item.Stack, item.Quality);
    }

    public void Apply(object existing, DungeonEntityDto saved)
    {
        Preflight(existing, saved);
        StardewValley.Object item = (StardewValley.Object)existing;
        Dictionary<string, string> values = ReadPayload(saved.Payload);
        item.Stack = ReadInt(values, "Stack", saved.Key);
        item.Quality = ReadInt(values, "Quality", saved.Key);
    }

    public bool Verify(object existing, DungeonEntityDto saved)
    {
        if (existing == null || existing.GetType() != typeof(StardewValley.Object))
            return false;
        return string.Equals(DungeonStateCapture.CaptureEntityPayloadJson(existing),
            saved.Payload, StringComparison.Ordinal);
    }

    public void Rollback(object existing, object snapshot)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (existing.GetType() != typeof(StardewValley.Object))
            throw new NotSupportedException("Base object adapter received a derived runtime type during rollback.");
        if (snapshot is not ObjectMutableSnapshot state)
            throw new ArgumentException("Invalid base object rollback snapshot.", nameof(snapshot));
        var item = (StardewValley.Object)existing;
        item.Stack = state.Stack;
        item.Quality = state.Quality;
    }

    private StardewValley.Object RequireExactObject(object existing, DungeonEntityDto saved)
    {
        if (existing == null) throw new ArgumentNullException(nameof(existing));
        if (saved == null) throw new ArgumentNullException(nameof(saved));
        if (existing.GetType() != typeof(StardewValley.Object)
            || saved.Collection != Collection
            || !string.Equals(saved.TypeId, RuntimeTypeId, StringComparison.Ordinal)
            || saved.PayloadFormat != "json")
            throw new NotSupportedException("Base object adapter identity or payload format mismatch.");
        return (StardewValley.Object)existing;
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

    private static void EnsureNoUnsupportedNestedState(Dictionary<string, string> values, string entityKey)
    {
        string[] nestedNames =
        {
            "Items", "items", "heldObject", "heldItems", "lastInputItem", "netLightSource",
            "lightSource", "customBuff", "internalSound", "_machineAnimation",
            "inventory", "attachments", "boots", "rings", "item", "Item", "chunks", "Chunks"
        };
        foreach (string name in nestedNames)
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

    private sealed class ObjectMutableSnapshot
    {
        public ObjectMutableSnapshot(int stack, int quality)
        {
            Stack = stack;
            Quality = quality;
        }

        public int Stack { get; }
        public int Quality { get; }
    }
}
