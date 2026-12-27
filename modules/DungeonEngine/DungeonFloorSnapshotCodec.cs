using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace QuickSave.DungeonEngine;

/// <summary>
/// Strict bounded JSON codec for the versioned one-floor Dungeon snapshot.
/// Unknown fields, duplicate keys, unsupported schema versions and malformed RNG
/// payloads fail closed.
/// </summary>
public static class DungeonFloorSnapshotCodec
{
    public const int MaximumJsonBytes = 2 * 1024 * 1024;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 64,
        WriteIndented = false
    };

    public static string Serialize(DungeonFloorSnapshot snapshot)
    {
        if (snapshot == null)
            throw new ArgumentNullException(nameof(snapshot));
        snapshot.Validate();
        string json = JsonSerializer.Serialize(snapshot, Options);
        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaximumJsonBytes)
            throw new InvalidDataException("Dungeon floor snapshot JSON exceeds the size limit.");
        return json;
    }

    public static DungeonFloorSnapshot Deserialize(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidDataException("Dungeon floor snapshot JSON is empty.");
        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaximumJsonBytes)
            throw new InvalidDataException("Dungeon floor snapshot JSON exceeds the size limit.");

        try
        {
            using JsonDocument document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
                MaxDepth = 64
            });
            EnsureNoDuplicateProperties(document.RootElement, "$");
            DungeonFloorSnapshot snapshot = JsonSerializer.Deserialize<DungeonFloorSnapshot>(json, Options)
                ?? throw new InvalidDataException("Dungeon floor snapshot JSON produced null.");
            snapshot.Validate();
            return snapshot;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Dungeon floor snapshot JSON is malformed or contains unknown fields.", ex);
        }
    }

    private static void EnsureNoDuplicateProperties(JsonElement element, string path)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (!names.Add(property.Name))
                    throw new InvalidDataException("Duplicate JSON property at " + path + "." + property.Name + ".");
                EnsureNoDuplicateProperties(property.Value, path + "." + property.Name);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            int index = 0;
            foreach (JsonElement item in element.EnumerateArray())
                EnsureNoDuplicateProperties(item, path + "[" + index++ + "]");
        }
    }
}
