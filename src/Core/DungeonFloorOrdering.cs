using System;
using System.Collections.Generic;
using System.Linq;

namespace QuickSave.Core;

/// <summary>
/// Orders generated floors in the same dependency order used by the game's factories.
/// Higher dungeon levels can consult previously active lower levels during generation.
/// </summary>
internal static class DungeonFloorOrdering
{
    public static List<DungeonFloorDto> InFactoryOrder(IEnumerable<DungeonFloorDto> floors)
    {
        if (floors == null)
            throw new ArgumentNullException(nameof(floors));

        return floors
            .OrderBy(floor => floor.Kind == "mine" ? 0 : 1)
            .ThenBy(floor => floor.Level)
            .ThenBy(floor => floor.Name, StringComparer.Ordinal)
            .ToList();
    }
}
