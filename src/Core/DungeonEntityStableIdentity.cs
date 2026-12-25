using System;
using System.Globalization;

namespace QuickSave.Core;

/// <summary>
/// Produces entity keys independent of mutable payload fields.
/// Dictionary-backed collections use their stable key; Warp, Bush, and ResourceClump
/// use reviewed anchors. Character type/name/DefaultPosition composites are provisional only:
/// they are not accepted for restore until a floor adapter proves deterministic factory identity.
/// Other list-backed collections retain factory indices and cannot safely accept membership changes.
/// </summary>
internal static class DungeonEntityStableIdentity
{
    public static bool IsListIndex(string key)
    {
        return key != null && key.StartsWith("list-index:", StringComparison.Ordinal);
    }

    public static bool IsUnverifiedCharacterComposite(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || !key.StartsWith("character:", StringComparison.Ordinal))
            return false;
        int typeStart = "character:".Length;
        int typeEnd = key.IndexOf(':', typeStart);
        if (typeEnd <= typeStart)
            return false;
        string runtimeTypeId = key.Substring(typeStart, typeEnd - typeStart);
        // Runtime capture uses AssemblyQualifiedName. The assembly-qualified composite is
        // useful for diagnostics but not a proven factory-spawn identity.
        return runtimeTypeId.IndexOf(',', StringComparison.Ordinal) >= 0;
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

    public static string CreateDebris(int collectionOrder, Guid collectionGuid)
    {
        if (collectionOrder < 0)
            throw new ArgumentOutOfRangeException(nameof(collectionOrder));
        if (collectionGuid == Guid.Empty)
            throw new ArgumentException("Debris NetCollection GUID must be non-empty.", nameof(collectionGuid));
        return Create("debris:" + collectionOrder.ToString("D10", CultureInfo.InvariantCulture)
            + ":" + collectionGuid.ToString("N"), 0, 0);
    }

    public static bool TryParseDebris(string key, out int collectionOrder, out Guid collectionGuid)
    {
        collectionOrder = -1;
        collectionGuid = Guid.Empty;
        if (string.IsNullOrWhiteSpace(key) || !key.StartsWith("debris:", StringComparison.Ordinal))
            return false;

        string[] parts = key.Substring("debris:".Length).Split(':');
        if (parts.Length != 2 || parts[0].Length != 10
            || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int order)
            || order < 0 || order.ToString("D10", CultureInfo.InvariantCulture) != parts[0])
            return false;

        string guidAndOrdinal = parts[1];
        if (guidAndOrdinal.Length != 34 || !guidAndOrdinal.EndsWith("#0", StringComparison.Ordinal))
            return false;
        string guidText = guidAndOrdinal.Substring(0, 32);
        if (!Guid.TryParseExact(guidText, "N", out Guid guid) || guid == Guid.Empty
            || guid.ToString("N") != guidText)
            return false;

        collectionOrder = order;
        collectionGuid = guid;
        return true;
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
