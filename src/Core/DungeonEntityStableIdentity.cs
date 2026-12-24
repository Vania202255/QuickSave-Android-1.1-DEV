using System;
using System.Globalization;

namespace QuickSave.Core;

/// <summary>
/// Produces an entity key independent of mutable payload fields.
/// Dictionary-backed collections use their stable key; list-backed collections use
/// their factory enumeration slot. The planner still validates exact type and position,
/// and adapters remain responsible for authorizing payload changes.
/// </summary>
internal static class DungeonEntityStableIdentity
{
    public static bool IsListIndex(string key)
    {
        return key != null && key.StartsWith("list-index:", StringComparison.Ordinal);
    }

    public static string Create(string? dictionaryKey, int collectionIndex, int duplicateOrdinal)
    {
        if (collectionIndex < 0)
            throw new ArgumentOutOfRangeException(nameof(collectionIndex));
        if (duplicateOrdinal < 0)
            throw new ArgumentOutOfRangeException(nameof(duplicateOrdinal));

        if (dictionaryKey != null)
            return dictionaryKey + "#" + duplicateOrdinal.ToString(CultureInfo.InvariantCulture);

        return "list-index:" + collectionIndex.ToString(CultureInfo.InvariantCulture);
    }
}
