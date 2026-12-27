using System;
using System.Collections.Generic;
using System.IO;

namespace QuickSave.Core;

internal readonly struct DungeonTileCellReplacement
{
    public DungeonTileCellReplacement(string layer, int x, int y, bool replacesExistingCell)
    {
        Layer = layer;
        X = x;
        Y = y;
        ReplacesExistingCell = replacesExistingCell;
    }

    public string Layer { get; }
    public int X { get; }
    public int Y { get; }
    public bool ReplacesExistingCell { get; }
}

/// <summary>
/// xTile restoration replaces changed cell objects. InteriorDoor retains its source tile
/// reference, so only an actual replacement beneath that source coordinate is forbidden.
/// Cells which already match the DTO retain their original object and are safe.
/// </summary>
internal static class DungeonInteriorDoorTileReferenceGuard
{
    public static IReadOnlyList<string> FindConflicts(
        IReadOnlyList<DungeonEntityDto> entities,
        IReadOnlyList<DungeonTileCellReplacement> replacements)
    {
        if (entities == null) throw new ArgumentNullException(nameof(entities));
        if (replacements == null) throw new ArgumentNullException(nameof(replacements));

        var doors = new List<DungeonEntityDto>();
        foreach (DungeonEntityDto entity in entities)
        {
            if (entity == null)
                throw new InvalidDataException("Dungeon entity list contains a null entry.");
            if (string.Equals(entity.Collection, "interiorDoors", StringComparison.Ordinal))
            {
                if (string.IsNullOrWhiteSpace(entity.Key) || entity.TileX < 0 || entity.TileY < 0)
                    throw new InvalidDataException("InteriorDoor has an incomplete or invalid tile identity.");
                doors.Add(entity);
            }
        }

        if (doors.Count == 0 || replacements.Count == 0)
            return Array.Empty<string>();

        var conflicts = new List<string>();
        foreach (DungeonTileCellReplacement replacement in replacements)
        {
            if (string.IsNullOrWhiteSpace(replacement.Layer) || replacement.X < 0 || replacement.Y < 0)
                throw new InvalidDataException("Dungeon tile replacement has an incomplete or invalid cell identity.");
            if (!replacement.ReplacesExistingCell)
                continue;

            foreach (DungeonEntityDto door in doors)
            {
                if (door.TileX == replacement.X && door.TileY == replacement.Y)
                {
                    conflicts.Add("interiorDoors/" + door.Key + " retains the tile at "
                        + replacement.Layer + ":" + replacement.X.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "," + replacement.Y.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
            }
        }

        return conflicts.AsReadOnly();
    }
}
