using System;
using System.Collections.Generic;

namespace QuickSave.Core;

internal readonly struct DungeonWaterTileState
{
    public DungeonWaterTileState(bool isWater, bool isVisible)
    {
        IsWater = isWater;
        IsVisible = isVisible;
    }

    public bool IsWater { get; }
    public bool IsVisible { get; }
}

/// <summary>
/// Canonical, dimension-preserving snapshot of the two-dimensional water tile grid.
/// The accessor keeps this pure helper independent of Stardew's runtime structs.
/// </summary>
internal static class DungeonWaterTileSnapshot
{
    public static Dictionary<string, object?> Capture(
        int width, int height, Func<int, int, DungeonWaterTileState> readCell)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
        if (readCell == null) throw new ArgumentNullException(nameof(readCell));

        var cells = new List<object?>(checked(width * height));
        for (int x = 0; x < width; x++)
        for (int y = 0; y < height; y++)
        {
            DungeonWaterTileState cell = readCell(x, y);
            cells.Add(new Dictionary<string, object?>
            {
                ["isWater"] = cell.IsWater,
                ["isVisible"] = cell.IsVisible
            });
        }

        return new Dictionary<string, object?>
        {
            ["width"] = width,
            ["height"] = height,
            ["cells"] = cells
        };
    }
}
