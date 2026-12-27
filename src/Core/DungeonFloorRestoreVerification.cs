using System;
using System.Collections.Generic;
using System.Linq;

namespace QuickSave.Core;

/// <summary>
/// Compares post-restore floor fingerprints with the persisted DTO. This is the final
/// transaction guard: a restore isn't successful merely because each individual adapter
/// returned without throwing.
/// </summary>
internal static class DungeonFloorRestoreVerification
{
    public static IReadOnlyList<string> FindMismatches(
        IReadOnlyList<DungeonFloorDto> saved,
        IReadOnlyList<DungeonFloorDto> actual)
    {
        if (saved == null) throw new ArgumentNullException(nameof(saved));
        if (actual == null) throw new ArgumentNullException(nameof(actual));

        Dictionary<string, DungeonFloorDto> savedByName = Index(saved, "saved");
        Dictionary<string, DungeonFloorDto> actualByName = Index(actual, "restored");
        var mismatches = new List<string>();

        foreach (string name in savedByName.Keys
            .Union(actualByName.Keys, StringComparer.Ordinal)
            .OrderBy(value => value, StringComparer.Ordinal))
        {
            bool hasSaved = savedByName.TryGetValue(name, out DungeonFloorDto? expected);
            bool hasActual = actualByName.TryGetValue(name, out DungeonFloorDto? observed);
            if (!hasSaved)
            {
                mismatches.Add("unexpected-floor:" + name);
                continue;
            }
            if (!hasActual)
            {
                mismatches.Add("missing-floor:" + name);
                continue;
            }

            string expectedHash = expected!.FloorSha256 ?? string.Empty;
            string actualHash = observed!.FloorSha256 ?? string.Empty;
            if (expectedHash.Length != 64 || actualHash.Length != 64
                || !string.Equals(expectedHash, actualHash, StringComparison.Ordinal))
            {
                mismatches.Add("floor-hash-mismatch:" + name
                    + " expected=" + Prefix(expectedHash)
                    + " actual=" + Prefix(actualHash));
            }
        }

        return mismatches;
    }

    private static Dictionary<string, DungeonFloorDto> Index(
        IReadOnlyList<DungeonFloorDto> floors, string source)
    {
        var result = new Dictionary<string, DungeonFloorDto>(StringComparer.Ordinal);
        foreach (DungeonFloorDto floor in floors)
        {
            if (floor == null || string.IsNullOrWhiteSpace(floor.Name))
                throw new InvalidOperationException("A " + source + " dungeon floor has no name.");
            if (!result.TryAdd(floor.Name, floor))
                throw new InvalidOperationException("Duplicate " + source + " dungeon floor: " + floor.Name);
        }
        return result;
    }

    private static string Prefix(string value)
    {
        return value.Length <= 12 ? value : value.Substring(0, 12);
    }
}
