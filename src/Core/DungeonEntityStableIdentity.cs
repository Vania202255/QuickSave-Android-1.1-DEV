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

    public static string CreateWarp(int tileX, int tileY, int duplicateOrdinal)
    {
        if (tileX < 0) throw new ArgumentOutOfRangeException(nameof(tileX));
        if (tileY < 0) throw new ArgumentOutOfRangeException(nameof(tileY));
        return Create("warp:" + tileX.ToString(CultureInfo.InvariantCulture)
            + "," + tileY.ToString(CultureInfo.InvariantCulture), 0, duplicateOrdinal);
    }

    public static string CreateBush(int tileX, int tileY, int duplicateOrdinal)
    {
        if (tileX < 0) throw new ArgumentOutOfRangeException(nameof(tileX));
        if (tileY < 0) throw new ArgumentOutOfRangeException(nameof(tileY));
        return Create("bush:" + tileX.ToString(CultureInfo.InvariantCulture)
            + "," + tileY.ToString(CultureInfo.InvariantCulture), 0, duplicateOrdinal);
    }

    public static string CreateMonster(string runtimeTypeId, float defaultX, float defaultY)
    {
        if (string.IsNullOrWhiteSpace(runtimeTypeId))
            throw new ArgumentException("Monster runtime type identity is required.", nameof(runtimeTypeId));
        if (float.IsNaN(defaultX) || float.IsInfinity(defaultX))
            throw new ArgumentOutOfRangeException(nameof(defaultX));
        if (float.IsNaN(defaultY) || float.IsInfinity(defaultY))
            throw new ArgumentOutOfRangeException(nameof(defaultY));
        return Create("monster:" + runtimeTypeId + ":"
            + defaultX.ToString("R", CultureInfo.InvariantCulture) + ","
            + defaultY.ToString("R", CultureInfo.InvariantCulture), 0, 0);
    }

    public static string CreateResourceClump(
        int tileX, int tileY, int parentSheetIndex, int width, int height, int duplicateOrdinal)
    {
        if (tileX < 0) throw new ArgumentOutOfRangeException(nameof(tileX));
        if (tileY < 0) throw new ArgumentOutOfRangeException(nameof(tileY));
        if (parentSheetIndex < 0) throw new ArgumentOutOfRangeException(nameof(parentSheetIndex));
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
        string key = "resourceClump:" + tileX.ToString(CultureInfo.InvariantCulture)
            + "," + tileY.ToString(CultureInfo.InvariantCulture) + ":"
            + parentSheetIndex.ToString(CultureInfo.InvariantCulture) + ":"
            + width.ToString(CultureInfo.InvariantCulture) + "x"
            + height.ToString(CultureInfo.InvariantCulture);
        return Create(key, 0, duplicateOrdinal);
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
