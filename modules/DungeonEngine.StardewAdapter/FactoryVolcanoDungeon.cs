using StardewValley.Locations;

namespace QuickSave.DungeonEngine.StardewAdapter;

/// <summary>
/// GenerateLevel calls GenerateEntities virtually on the master host. Suppress that one
/// generation-time call because the vanilla GenerateEntities path consumes Game1.random
/// in createStone/PopulateChest. The saved entity collections are restored separately.
/// Once map generation finishes, normal vanilla behavior is re-enabled.
/// </summary>
internal sealed class FactoryVolcanoDungeon : VolcanoDungeon
{
    private bool _suppressFactoryGenerationSideEffects = true;

    public FactoryVolcanoDungeon(int level)
        : base(level)
    {
    }

    public override void GenerateEntities()
    {
        if (_suppressFactoryGenerationSideEffects)
            return;
        base.GenerateEntities();
    }

    public override void SpawnChest(int tile_x, int tile_y)
    {
        if (_suppressFactoryGenerationSideEffects)
        {
            // Vanilla SpawnChest consumes exactly one generationRandom value to seed
            // the chest-local Random, then PopulateChest can consume Game1.random.
            // Preserve the per-floor stream position without creating a chest.
            if (generationRandom == null)
                throw new System.InvalidOperationException("Volcano generationRandom is unavailable during set-piece chest suppression.");
            _ = generationRandom.Next();
            return;
        }
        base.SpawnChest(tile_x, tile_y);
    }

    public void CompleteFactoryGenerationSuppression()
    {
        _suppressFactoryGenerationSideEffects = false;
    }
}
