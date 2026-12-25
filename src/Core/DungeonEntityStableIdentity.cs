using System;
using System.Globalization;

namespace QuickSave.Core;

/// <summary>
/// Produces entity keys independent of mutable payload fields.
/// Dictionary-backed collections use their stable key; semantic list-backed entities
/// (Warp, Bush, ResourceClump, and Character) use reviewed stable anchors. Other list-backed
/// collections retain factory indices and cannot safely accept membership changes.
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

    public static string CreateCharacter(string runtimeTypeId, string name, float defaultX, float defaultY)
    {
        if (string.IsNullOrWhiteSpace(runtimeTypeId))
            throw new ArgumentException("Character runtime type identity is required.", nameof(runtimeTypeId));
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Character name is required.", nameof(name));
        if (float.IsNaN(defaultX) || float.IsInfinity(defaultX))
            throw new ArgumentOutOfRangeException(nameof(defaultX));
        if (float.IsNaN(defaultY) || float.IsInfinity(defaultY))
            throw new ArgumentOutOfRangeException(nameof(defaultY));
        return Create("character:" + runtimeTypeId + ":" + name + ":"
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
