using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace QuickSave.Core;

/// <summary>
/// Allows factory pass-through only when every captured entity exactly matches the DTO.
/// This is not an entity restore adapter: changed, missing, or additional entities fail closed.
/// </summary>
internal static class DungeonEntityPayloadCompatibility
{
    public static IReadOnlyList<string> FindMismatches(
        IReadOnlyList<DungeonEntityDto> saved,
        IReadOnlyList<DungeonEntityDto> generated)
    {
        if (saved == null) throw new ArgumentNullException(nameof(saved));
        if (generated == null) throw new ArgumentNullException(nameof(generated));

        Dictionary<string, DungeonEntityDto> savedByKey = Index(saved, "saved");
        Dictionary<string, DungeonEntityDto> generatedByKey = Index(generated, "factory");
        var mismatches = new List<string>();

        foreach (string key in savedByKey.Keys
            .Union(generatedByKey.Keys, StringComparer.Ordinal)
            .OrderBy(value => value, StringComparer.Ordinal))
        {
            bool hasSaved = savedByKey.TryGetValue(key, out DungeonEntityDto? before);
            bool hasGenerated = generatedByKey.TryGetValue(key, out DungeonEntityDto? after);
            if (!hasSaved || !hasGenerated)
            {
                mismatches.Add((hasSaved ? "missing-from-factory:" : "unexpected-from-factory:")
                    + key);
                continue;
            }

            if (!string.Equals(before!.TypeId, after!.TypeId, StringComparison.Ordinal)
                || before.PositionX != after.PositionX
                || before.PositionY != after.PositionY
                || before.TileX != after.TileX
                || before.TileY != after.TileY
                || !string.Equals(before.PayloadFormat, after.PayloadFormat, StringComparison.Ordinal)
                || !string.Equals(before.Payload, after.Payload, StringComparison.Ordinal))
            {
                mismatches.Add("changed:" + key);
            }
        }
        return mismatches;
    }

    private static Dictionary<string, DungeonEntityDto> Index(
        IReadOnlyList<DungeonEntityDto> entities,
        string source)
    {
        var result = new Dictionary<string, DungeonEntityDto>(StringComparer.Ordinal);
        foreach (DungeonEntityDto entity in entities)
        {
            if (entity == null || string.IsNullOrWhiteSpace(entity.Collection)
                || string.IsNullOrWhiteSpace(entity.Key))
                throw new InvalidOperationException("Invalid " + source + " dungeon entity identity.");
            string key = entity.Collection.Length.ToString(CultureInfo.InvariantCulture)
                + ":" + entity.Collection + "|" + entity.Key;
            if (!result.TryAdd(key, entity))
                throw new InvalidOperationException("Duplicate " + source + " dungeon entity identity: " + key);
        }
        return result;
    }
}
