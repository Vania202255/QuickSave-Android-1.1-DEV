using System;
using System.IO;

namespace QuickSave.DungeonEngine;

/// <summary>
/// Game-independent identity for one generated dungeon floor.
/// This project deliberately has no Stardew, SMAPI, xTile, or QuickSaveCore dependency.
/// </summary>
public sealed class DungeonFloorDescriptor
{
    public string Name { get; }
    public string Kind { get; }
    public int Level { get; }
    public string MapPath { get; }

    public DungeonFloorDescriptor(string name, string kind, int level, string mapPath)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidDataException("Dungeon floor name is required.");
        if (!string.Equals(kind, "mine", StringComparison.Ordinal)
            && !string.Equals(kind, "volcano", StringComparison.Ordinal))
            throw new NotSupportedException("Unsupported generated dungeon floor kind: " + (kind ?? "<null>"));
        if (level < 0 || (string.Equals(kind, "mine", StringComparison.Ordinal) && level == 0))
            throw new InvalidDataException("Dungeon floor level is outside the supported range.");
        if (string.IsNullOrWhiteSpace(mapPath))
            throw new InvalidDataException("Dungeon floor map path is required.");

        Name = name;
        Kind = kind;
        Level = level;
        MapPath = mapPath;
    }
}
