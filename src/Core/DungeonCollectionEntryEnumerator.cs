using System;
using System.Collections;
using System.Reflection;

namespace QuickSave.Core;

/// <summary>
/// Normalizes Stardew dictionary-backed collections to their public Pairs view.
/// NetDictionary and OverlaidDictionary enumerate serialization wrapper dictionaries
/// through IEnumerable; their Pairs property is the actual per-entry enumeration.
/// List-backed collections continue using their native enumerator.
/// </summary>
internal static class DungeonCollectionEntryEnumerator
{
    public static IEnumerable GetEntries(object collection, string identity)
    {
        if (collection == null) throw new ArgumentNullException(nameof(collection));
        if (string.IsNullOrWhiteSpace(identity))
            throw new ArgumentException("Collection identity is required.", nameof(identity));

        PropertyInfo? pairsProperty = collection.GetType().GetProperty(
            "Pairs", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (pairsProperty != null)
        {
            object? pairs = DungeonReflection.ReadMember(collection, "Pairs");
            if (pairs is IEnumerable pairEntries)
                return pairEntries;
            throw new InvalidOperationException("Dungeon collection Pairs view is unavailable or not enumerable: " + identity);
        }

        if (collection is IEnumerable entries)
            return entries;

        throw new InvalidOperationException("Dungeon collection is unavailable: " + identity);
    }
}
