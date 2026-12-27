using StardewValley;

namespace QuickSave.DungeonEngine.StardewAdapter;

/// <summary>
/// A generated floor after its deterministic base map has been reconstructed.
/// It is deliberately not registered and is not ready to expose to gameplay until
/// World Save applies saved map mutations and Entity Engine restores entity membership/state.
/// </summary>
public sealed class DungeonFloorRuntimeResult
{
    public GameLocation Location { get; }
    public string FloorName { get; }
    public string MapPath { get; }
    public int MapWidth { get; }
    public int MapHeight { get; }
    public bool RequiresMapStateRestore => true;
    public bool RequiresEntityRestore => true;
    public bool IsRegistered => false;

    internal DungeonFloorRuntimeResult(
        GameLocation location,
        string floorName,
        string mapPath,
        int mapWidth,
        int mapHeight)
    {
        Location = location;
        FloorName = floorName;
        MapPath = mapPath;
        MapWidth = mapWidth;
        MapHeight = mapHeight;
    }
}
