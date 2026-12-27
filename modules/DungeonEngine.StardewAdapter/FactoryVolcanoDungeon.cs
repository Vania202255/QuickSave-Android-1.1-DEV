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
    public FactoryVolcanoDungeon(int level)
        : base(level)
    {
    }

    public override void GenerateEntities()
    {
        // Entities, stones, monsters, debris and chests come from the saved payload.
        // Vanilla GenerateEntities uses Game1.random through createStone and related helpers.
    }

    public override void SpawnChest(int tile_x, int tile_y)
    {
        // Vanilla SpawnChest consumes exactly one generationRandom value to seed its
        // chest-local Random, then PopulateChest may consume Game1.random. Preserve
        // the per-floor stream position but let the saved chest payload supply contents.
        if (generationRandom == null)
            throw new System.InvalidOperationException("Volcano generationRandom is unavailable during chest suppression.");
        _ = generationRandom.Next();
    }

    public override void ApplySetPieces()
    {
        // This is the exact 1.6.15.3 map/set-piece algorithm with one intentional
        // substitution: GetBarrelForVolcanoDungeon uses Game1.random for showNextIndex.
        // Construct the same barrel directly; its mutable state is restored from the DTO.
        for (int i = 0; i < setPieceAreas.Count; i++)
        {
            Rectangle area = setPieceAreas[i];
            int setPieceIndex = generationRandom.Next(0, 10);
            Map setPieceMap = Game1.game1.xTileContent.Load<Map>(
                "Maps\\Mines\\Volcano_SetPieces_" + setPieceIndex);
            ApplyMapOverride(setPieceMap, "area_" + i, new Rectangle(0, 0, 16, 16), area);

            Layer? paths = setPieceMap.GetLayer("Paths");
            if (paths == null)
                continue;

            for (int x = 0; x < paths.LayerWidth; x++)
            {
                for (int y = 0; y < paths.LayerHeight; y++)
                {
                    if (!paths.IsValidTileLocation(x, y))
                        continue;

                    Tile? tile = paths.Tiles[x, y];
                    if (tile == null)
                        continue;

                    int tileIndex = tile.TileIndex;
                    int targetX = area.X + x;
                    int targetY = area.Y + y;

                    if (tileIndex >= GetTileIndex(10, 14) && tileIndex <= GetTileIndex(15, 14))
                    {
                        AddPossibleGateLocation(new Vector2(targetX, targetY));
                    }
                    else if (tileIndex == GetTileIndex(14, 20) && generationRandom.NextBool())
                    {
                        if (Game1.IsMasterGame)
                        {
                            var barrel = new BreakableContainer(
                                new Vector2(targetX, targetY), "174", 4, 14, "clank", "boulderBreak");
                            barrel.showNextIndex.Value = false;
                            objects.Add(new Vector2(targetX, targetY), barrel);
                        }
                    }
                    else if (tileIndex == GetTileIndex(13, 20))
                    {
                        if (Game1.IsMasterGame)
                        {
                            objects.Add(new Vector2(targetX, targetY),
                                new StardewValley.Object("852", 1)
                                {
                                    IsSpawnedObject = true,
                                    CanBeGrabbed = true
                                });
                        }
                    }
                    else if (tileIndex == GetTileIndex(11, 20))
                    {
                        AddPossibleSwitchLocation(new Vector2(targetX, targetY));
                    }
                    else if (tileIndex == GetTileIndex(12, 20))
                    {
                        SetPixelMap(new Vector2(targetX, targetY), Color.Black);
                    }
                    else if (FrameworkExtensions.TryGetValue(tile.Properties, "Chance", out string? chanceText))
                    {
                        if (double.TryParse(chanceText, out double chance) && generationRandom.NextDouble() > chance)
                            SetPixelMap(new Vector2(targetX, targetY), Color.Black);
                    }
                }
            }
        }
    }
}
