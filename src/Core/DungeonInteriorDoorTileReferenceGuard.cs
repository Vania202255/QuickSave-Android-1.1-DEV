using System;
using System.Collections.Generic;
using System.IO;

namespace QuickSave.Core;

/// <summary>
/// xTile restoration replaces changed cell objects. InteriorDoor retains a reference to
/// its source tile, so replacing that cell would leave the door pointing at a detached tile.
/// Reject those floors before any map or entity mutation.
/// </summary>
internal static class DungeonInteriorDoorTileReferenceGuard
{
    public static IReadOnlyList<string> FindConflicts(
        IReadOnlyList<DungeonEntityDto> entities,
        IReadOnlyList<DungeonTileDeltaDto> tileDeltas)
    {
        if (entities == null) throw new ArgumentNullException(nameof(entities));
        if (tileDeltas == null) throw new ArgumentNullException(nameof(tileDeltas));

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

        if (doors.Count == 0 || tileDeltas.Count == 0)
            return Array.Empty<string>();

        var conflicts = new List<string>();
        foreach (DungeonTileDeltaDto delta in tileDeltas)
        {
            if (delta == null || string.IsNullOrWhiteSpace(delta.Layer) || delta.X < 0 || delta.Y < 0)
                throw new InvalidDataException("Dungeon tile delta has an incomplete or invalid cell identity.");

            foreach (DungeonEntityDto door in doors)
            {
                if (door.TileX == delta.X && door.TileY == delta.Y)
                {
                    conflicts.Add("interiorDoors/" + door.Key + " retains the tile at "
                        + delta.Layer + ":" + delta.X.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "," + delta.Y.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
            }
        }

        return conflicts.AsReadOnly();
    }
}
