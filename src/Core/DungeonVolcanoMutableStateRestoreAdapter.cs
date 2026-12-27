using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Locations;

namespace QuickSave.Core;

/// <summary>
/// Transactional restore for mutable VolcanoDungeon water and cooled-lava state.
/// The derived local render cache is cleared and rebuilt by the game's resetLocalState.
/// </summary>
internal static class DungeonVolcanoMutableStateRestoreAdapter
{
    internal sealed class PreparedRestore
    {
        internal PreparedRestore(
            VolcanoDungeon location,
            WaterTiles waterTiles,
            DungeonVolcanoMutableStateData saved,
            WaterTiles.WaterTileData[,] originalWater,
            KeyValuePair<Vector2, bool>[] originalCooled,
            KeyValuePair<Vector2, Point>[] originalLocalCooled)
        {
            Location = location;
            WaterTiles = waterTiles;
            Saved = saved;
            OriginalWater = originalWater;
            OriginalCooled = originalCooled;
            OriginalLocalCooled = originalLocalCooled;
        }

        internal VolcanoDungeon Location { get; }
        internal WaterTiles WaterTiles { get; }
        internal DungeonVolcanoMutableStateData Saved { get; }
        internal WaterTiles.WaterTileData[,] OriginalWater { get; }
        internal KeyValuePair<Vector2, bool>[] OriginalCooled { get; }
        internal KeyValuePair<Vector2, Point>[] OriginalLocalCooled { get; }
    }

    public static bool HandlesScalar(string name)
    {
        return name == "waterTiles" || name == "cooledLavaTiles";
    }

    public static PreparedRestore Prepare(VolcanoDungeon location, DungeonFloorDto saved)
    {
        if (location == null) throw new ArgumentNullException(nameof(location));
        if (saved == null) throw new ArgumentNullException(nameof(saved));
        if (saved.Kind != "volcano")
            throw new InvalidOperationException("Volcano mutable-state adapter received a non-volcano floor.");

        if (!saved.Scalars.TryGetValue("waterTiles", out string? waterJson)
            || !saved.Scalars.TryGetValue("cooledLavaTiles", out string? cooledJson))
            throw new InvalidDataException("Volcano DTO is missing waterTiles or cooledLavaTiles state.");

        DungeonVolcanoMutableStateData parsed = DungeonVolcanoMutableStateCodec.Parse(
            waterJson, cooledJson, saved.MapWidth, saved.MapHeight);

        object? rawWaterTiles = DungeonReflection.ReadMember(location, "waterTiles");
        if (rawWaterTiles is not WaterTiles waterTiles || waterTiles.waterTiles == null)
            throw new NotSupportedException("Volcano runtime WaterTiles grid is unavailable or has an unexpected type.");
        if (waterTiles.waterTiles.GetLength(0) != parsed.Width
            || waterTiles.waterTiles.GetLength(1) != parsed.Height)
            throw new InvalidOperationException("Volcano runtime water grid dimensions differ from the saved DTO.");

        var originalWater = (WaterTiles.WaterTileData[,])waterTiles.waterTiles.Clone();
        var originalCooled = location.cooledLavaTiles.Pairs
            .Select(pair => new KeyValuePair<Vector2, bool>(pair.Key, pair.Value)).ToArray();
        var originalLocalCooled = location.localCooledLavaTiles.ToArray();

        return new PreparedRestore(location, waterTiles, parsed,
            originalWater, originalCooled, originalLocalCooled);
    }

    public static void Apply(PreparedRestore prepared)
    {
        if (prepared == null) throw new ArgumentNullException(nameof(prepared));
        try
        {
            for (int x = 0; x < prepared.Saved.Width; x++)
            for (int y = 0; y < prepared.Saved.Height; y++)
            {
                prepared.WaterTiles.waterTiles[x, y] = new WaterTiles.WaterTileData(
                    prepared.Saved.Water[x, y], prepared.Saved.Visible[x, y]);
            }

            prepared.Location.cooledLavaTiles.Clear();
            foreach ((int X, int Y) point in prepared.Saved.CooledLavaTiles)
                prepared.Location.cooledLavaTiles[new Vector2(point.X, point.Y)] = true;

            // This cache is derived from cooledLavaTiles and is rebuilt by VolcanoDungeon
            // when the location next becomes current. Do not serialize or trust stale cache entries.
            prepared.Location.localCooledLavaTiles.Clear();

            if (!Verify(prepared))
                throw new InvalidOperationException("Volcano mutable water/lava state verification failed at "
                    + prepared.Location.NameOrUniqueName);
        }
        catch (Exception applyError)
        {
            try { RestoreRollback(prepared); }
            catch (Exception rollbackError)
            {
                throw new AggregateException("Volcano mutable-state apply failed and its rollback was incomplete.",
                    applyError, rollbackError);
            }
            throw;
        }
    }

    public static bool Verify(PreparedRestore prepared)
    {
        if (prepared == null) return false;
        WaterTiles.WaterTileData[,] grid = prepared.WaterTiles.waterTiles;
        if (grid == null || grid.GetLength(0) != prepared.Saved.Width || grid.GetLength(1) != prepared.Saved.Height)
            return false;

        for (int x = 0; x < prepared.Saved.Width; x++)
        for (int y = 0; y < prepared.Saved.Height; y++)
        {
            WaterTiles.WaterTileData cell = grid[x, y];
            if (cell.isWater != prepared.Saved.Water[x, y]
                || cell.isVisible != prepared.Saved.Visible[x, y])
                return false;
        }

        var actual = new HashSet<(int X, int Y)>();
        foreach (KeyValuePair<Vector2, bool> pair in prepared.Location.cooledLavaTiles.Pairs)
        {
            if (!pair.Value || pair.Key.X != MathF.Truncate(pair.Key.X)
                || pair.Key.Y != MathF.Truncate(pair.Key.Y))
                return false;
            actual.Add(((int)pair.Key.X, (int)pair.Key.Y));
        }
        return actual.SetEquals(prepared.Saved.CooledLavaTiles);
    }

    public static void RestoreRollback(PreparedRestore prepared)
    {
        if (prepared == null) throw new ArgumentNullException(nameof(prepared));
        WaterTiles.WaterTileData[,] grid = prepared.WaterTiles.waterTiles;
        if (grid == null || grid.GetLength(0) != prepared.OriginalWater.GetLength(0)
            || grid.GetLength(1) != prepared.OriginalWater.GetLength(1))
            throw new InvalidOperationException("Volcano water grid changed shape during rollback.");

        for (int x = 0; x < prepared.OriginalWater.GetLength(0); x++)
        for (int y = 0; y < prepared.OriginalWater.GetLength(1); y++)
            grid[x, y] = prepared.OriginalWater[x, y];

        prepared.Location.cooledLavaTiles.Clear();
        foreach (KeyValuePair<Vector2, bool> pair in prepared.OriginalCooled)
            prepared.Location.cooledLavaTiles[pair.Key] = pair.Value;

        prepared.Location.localCooledLavaTiles.Clear();
        foreach (KeyValuePair<Vector2, Point> pair in prepared.OriginalLocalCooled)
            prepared.Location.localCooledLavaTiles.Add(pair.Key, pair.Value);

        for (int x = 0; x < prepared.OriginalWater.GetLength(0); x++)
        for (int y = 0; y < prepared.OriginalWater.GetLength(1); y++)
        {
            WaterTiles.WaterTileData actual = grid[x, y];
            WaterTiles.WaterTileData expected = prepared.OriginalWater[x, y];
            if (actual.isWater != expected.isWater || actual.isVisible != expected.isVisible)
                throw new InvalidOperationException("Volcano water grid rollback verification failed.");
        }

        var restoredCooled = prepared.Location.cooledLavaTiles.Pairs.ToDictionary(pair => pair.Key, pair => pair.Value);
        if (restoredCooled.Count != prepared.OriginalCooled.Length
            || prepared.OriginalCooled.Any(pair => !restoredCooled.TryGetValue(pair.Key, out bool value) || value != pair.Value))
            throw new InvalidOperationException("Volcano cooled-lava rollback verification failed.");

        if (prepared.Location.localCooledLavaTiles.Count != prepared.OriginalLocalCooled.Length
            || prepared.OriginalLocalCooled.Any(pair =>
                !prepared.Location.localCooledLavaTiles.TryGetValue(pair.Key, out Point value) || value != pair.Value))
            throw new InvalidOperationException("Volcano local cooled-lava cache rollback verification failed.");
    }
}
