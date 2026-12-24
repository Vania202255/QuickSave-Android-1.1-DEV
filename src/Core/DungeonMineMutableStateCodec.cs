using System;
using System.Globalization;
using System.IO;

namespace QuickSave.Core;

internal sealed class DungeonMineMutableStateData
{
    public DungeonMineMutableStateData(int stonesLeft, (int X, int Y) ladder, (int X, int Y) elevator)
    {
        StonesLeft = stonesLeft;
        Ladder = ladder;
        Elevator = elevator;
    }

    public int StonesLeft { get; }
    public (int X, int Y) Ladder { get; }
    public (int X, int Y) Elevator { get; }
}

/// <summary>
/// Strict parser for the small set of MineShaft runtime pointers/counters which can
/// change without changing entity membership: remaining stones and ladder/elevator tiles.
/// </summary>
internal static class DungeonMineMutableStateCodec
{
    public static DungeonMineMutableStateData Parse(
        string stonesLeft, string ladderTile, string elevatorTile, int mapWidth, int mapHeight)
    {
        if (stonesLeft == null) throw new ArgumentNullException(nameof(stonesLeft));
        if (ladderTile == null) throw new ArgumentNullException(nameof(ladderTile));
        if (elevatorTile == null) throw new ArgumentNullException(nameof(elevatorTile));
        if (mapWidth <= 0 || mapHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(mapWidth), "Mine map dimensions must be positive.");

        long mapCapacity = (long)mapWidth * mapHeight;
        if (mapCapacity > int.MaxValue)
            throw new InvalidDataException("Mine map capacity exceeds the supported scalar range.");
        if (!int.TryParse(stonesLeft, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedStones)
            || parsedStones < 0 || parsedStones > mapCapacity)
            throw new InvalidDataException("Mine stones-left count is outside the supported map range.");

        return new DungeonMineMutableStateData(parsedStones,
            ParseTile(ladderTile, mapWidth, mapHeight, "ladder"),
            ParseTile(elevatorTile, mapWidth, mapHeight, "elevator"));
    }

    private static (int X, int Y) ParseTile(string value, int width, int height, string name)
    {
        string[] parts = value.Split(',');
        if (parts.Length != 2
            || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int x)
            || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int y))
            throw new InvalidDataException("Mine " + name + " tile coordinate is malformed.");

        // Vanilla uses Vector2.Zero as the unset sentinel for these two pointers.
        if (x == 0 && y == 0)
            return (0, 0);
        if (x < 0 || y < 0 || x >= width || y >= height)
            throw new InvalidDataException("Mine " + name + " tile coordinate is outside the saved map.");
        return (x, y);
    }
}
