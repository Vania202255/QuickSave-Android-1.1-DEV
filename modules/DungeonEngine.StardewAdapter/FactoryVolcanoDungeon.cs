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
    private bool _suppressFactoryEntityGeneration = true;

    public FactoryVolcanoDungeon(int level)
        : base(level)
    {
    }

    public override void GenerateEntities()
    {
        if (_suppressFactoryEntityGeneration)
            return;
        base.GenerateEntities();
    }

    public void CompleteFactoryEntitySuppression()
    {
        _suppressFactoryEntityGeneration = false;
    }
}
