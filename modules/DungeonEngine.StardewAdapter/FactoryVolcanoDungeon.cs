using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Extensions;
using StardewValley.Locations;
using StardewValley.Objects;
using xTile;
using xTile.Layers;
using xTile.Tiles;

namespace QuickSave.DungeonEngine.StardewAdapter;

/// <summary>
/// Factory-only VolcanoDungeon runtime type. Vanilla GenerateLevel dispatches
/// ApplySetPieces and GenerateEntities virtually. These overrides preserve the
/// map-generation RNG sequence while bypassing vanilla helpers that consume Game1.random.
/// Saved entity/object payloads are restored by a later independent stage.
/// </summary>
internal sealed class FactoryVolcanoDungeon : VolcanoDungeon
{
    private bool _factoryGeneration = true;

    public FactoryVolcanoDungeon(int level)
        : base(level)
    {
    }

    /// <summary>Re-enables vanilla behavior after the factory-only generation phase is complete.</summary>
    public void CompleteFactoryGeneration()
    {
        _factoryGeneration = false;
    }

    public override void GenerateEntities()
    {
        if (!_factoryGeneration)
            base.GenerateEntities();
        // During factory generation, entities come from the saved payload. Vanilla
        // GenerateEntities uses Game1.random through createStone and related helpers.
    }

    public override void SpawnChest(int tile_x, int tile_y)
    {
        if (!_factoryGeneration)
        {
            base.SpawnChest(tile_x, tile_y);
            return;
        }

        // Vanilla SpawnChest consumes exactly one generationRandom value to seed its
        // chest-local Random, then PopulateChest may consume Game1.random. Preserve
        // the per-floor stream position but let the saved chest payload supply contents.
        if (generationRandom == null)
            throw new System.InvalidOperationException("Volcano generationRandom is unavailable during chest suppression.");
        _ = generationRandom.Next();
    }

    public override void ApplySetPieces()
    {
        if (!_factoryGeneration)
        {
            base.ApplySetPieces();
            return;
        }

        // Exact Stardew 1.6.15.3 algorithm. The only change is replacing
        // GetBarrelForVolcanoDungeon, which consumes Game1.random, with direct construction.
        for (int i = 0; i < setPieceAreas.Count; i++)
        {
            Rectangle area = setPieceAreas[i];
            int size = 3;
            if (area.Width >= 32)
                size = 32;
            else if (area.Width >= 16)
                size = 16;
            else if (area.Width >= 8)
                size = 8;
            else if (area.Width >= 4)
                size = 4;

            Map setPieceMap = Game1.game1.xTileContent.Load<Map>("Maps\\Mines\\Volcano_SetPieces_" + size);
            int maxX = setPieceMap.Layers[0].LayerWidth / size;
            int maxY = setPieceMap.Layers[0].LayerHeight / size;
            int sourceX = generationRandom.Next(0, maxX);
            int sourceY = generationRandom.Next(0, maxY);
            ApplyMapOverride(setPieceMap, "area_" + i,
                new Rectangle(sourceX * size, sourceY * size, size, size), area);

            Layer? paths = setPieceMap.GetLayer("Paths");
            if (paths == null)
                continue;

            for (int x = 0; x < size; x++)
            {
                for (int y = 0; y <= size; y++)
                {
                    int sourceTileX = sourceX * size + x;
                    int sourceTileY = sourceY * size + y;
                    int targetX = area.Left + x;
                    int targetY = area.Top + y;
                    if (!paths.IsValidTileLocation(sourceTileX, sourceTileY))
                        continue;

                    Tile? tile = paths.Tiles[sourceTileX, sourceTileY];
                    int tileIndex = tile?.TileIndex ?? -1;
                    if (tileIndex >= GetTileIndex(10, 14) && tileIndex <= GetTileIndex(15, 14))
                    {
                        int gateIndex = tileIndex - GetTileIndex(10, 14);
                        if (gateIndex > 0)
                            gateIndex += i * 10;

                        double chance = 1.0;
                        if (tile != null
                            && FrameworkExtensions.TryGetValue(tile.Properties, "Chance", out string? chanceText)
                            && !double.TryParse(chanceText, out chance))
                            chance = 1.0;

                        if (generationRandom.NextDouble() < chance)
                            AddPossibleGateLocation(gateIndex, targetX, targetY);
                    }
                    else if (tileIndex >= GetTileIndex(10, 15) && tileIndex <= GetTileIndex(15, 15))
                    {
                        int switchIndex = tileIndex - GetTileIndex(10, 15);
                        if (switchIndex > 0)
                            switchIndex += i * 10;
                        AddPossibleSwitchLocation(switchIndex, targetX, targetY);
                    }
                    else if (tileIndex == GetTileIndex(10, 20))
                    {
                        SetPixelMap(targetX, targetY, new Color(0, 255, 255));
                    }
                    else if (tileIndex == GetTileIndex(11, 20))
                    {
                        SetPixelMap(targetX, targetY, new Color(0, 0, 255));
                    }
                    else if (tileIndex == GetTileIndex(12, 20))
                    {
                        SpawnChest(targetX, targetY);
                    }
                    else if (tileIndex == GetTileIndex(13, 20))
                    {
                        SetPixelMap(targetX, targetY, new Color(0, 0, 0));
                    }
                    else if (tileIndex == GetTileIndex(14, 20) && generationRandom.NextBool())
                    {
                        if (Game1.IsMasterGame)
                        {
                            // Entity Engine will create the saved BreakableContainer after map restoration.
                        }
                    }
                    else if (tileIndex == GetTileIndex(15, 20) && generationRandom.NextBool())
                    {
                        if (Game1.IsMasterGame)
                        {
                            // Entity Engine will create the saved object after map restoration.
                        }
                    }
                    else if (tileIndex == GetTileIndex(10, 21))
                    {
                        SetPixelMap(targetX, targetY, new Color(0, 128, 255));
                    }
                }
            }
        }
    }
}
