using System;
using System.Collections.Generic;
using System.Linq;

namespace QuickSave.Core;

/// <summary>
/// Compares the persisted and factory-generated entity counts in both directions.
/// A collection present on only one side is a mismatch, not an implicit zero-state success.
/// </summary>
internal static class DungeonEntityCountCompatibility
{
    public static IReadOnlyList<string> FindMismatches(
        IReadOnlyDictionary<string, int> saved,
        IReadOnlyDictionary<string, int> generated)
    {
        if (saved == null) throw new ArgumentNullException(nameof(saved));
        if (generated == null) throw new ArgumentNullException(nameof(generated));

        var mismatches = new List<string>();
        foreach (string collection in saved.Keys
            .Union(generated.Keys, StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal))
        {
            saved.TryGetValue(collection, out int savedCount);
            generated.TryGetValue(collection, out int generatedCount);
            if (savedCount != generatedCount)
                mismatches.Add(collection + ": saved=" + savedCount + ", factory=" + generatedCount);
        }
        return mismatches;
    }
}
