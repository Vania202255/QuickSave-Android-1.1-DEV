using System;
using System.Collections.Generic;
using System.Linq;
using StardewValley;
using StardewValley.Locations;

namespace QuickSave.Core;

/// <summary>
/// Tracks generated dungeon floors and enforces the DTO migration safety boundary.
/// Complete MineShaft/VolcanoDungeon XML serialization is disabled because the XML
/// reader can invoke map-dependent callbacks before a factory-created map exists.
///
/// </summary>
internal static class DynamicLocationSnapshot
{
    public const string SerializationMode = "generated-location-dto-pending";

    public static List<GameLocation> BuildLiveLocations()
    {
        var result = new List<GameLocation>();
        var visited = new HashSet<GameLocation>(ReferenceEqualityComparer.Instance);
        foreach (GameLocation location in Game1.locations)
            Add(location, result, visited);
        foreach (MineShaft mine in MineShaft.activeMines)
        {
            if (IsGeneratedMine(mine))
                Add(mine, result, visited);
        }
        foreach (VolcanoDungeon level in VolcanoDungeon.activeLevels)
        {
            if (IsGeneratedVolcano(level))
                Add(level, result, visited);
        }
        if (IsGeneratedLocation(Game1.currentLocation))
            Add(Game1.currentLocation!, result, visited);
        return result;
    }

    /// <summary>Locations inspected by the polymorphic type audit and FTM extraction, including generated sidecar floors.</summary>
    public static List<GameLocation> BuildSerializedLocations() => BuildLiveLocations();

    /// <summary>Only ordinary registered locations belong in Stardew's worker-thread XML graph.</summary>
    public static List<GameLocation> BuildVanillaSaveLocations()
    {
        return Game1.locations.Where(location => !IsGeneratedLocation(location)).ToList();
    }

    /// <summary>
    /// DTO migration safety gate. Full MineShaft/VolcanoDungeon XML serialization is
    /// intentionally disabled: MineShaft deserialization invokes map callbacks before
    /// a factory-created map exists. A generated-floor snapshot is rejected until the
    /// DTO capture adapter is implemented; it is never silently omitted.
    /// </summary>
    public static byte[] SerializeSidecar(IEnumerable<GameLocation> liveLocations)
    {
        List<GameLocation> generated = liveLocations.Where(IsGeneratedLocation).ToList();
        if (generated.Count == 0)
            return Array.Empty<byte>();

        DungeonStateDocument document = DungeonStateCapture.Capture(generated);
        byte[] dtoBytes = document.Serialize();
        int tileRecords = document.Floors.Sum(floor => floor.TileDeltas.Count);
        int entityRecords = document.Floors.Sum(floor => floor.Collections.Count);
        ModLog.Info("Generated dungeon DTO capture completed in read-only mode: floors="
            + document.Floors.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + ", tiles=" + tileRecords.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + ", entities=" + entityRecords.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + ", bytes=" + dtoBytes.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + ", restore=NOT_IMPLEMENTED.");
        throw new NotSupportedException(
            "Generated dungeon DTO was captured and validated, but no transactional DTO restore adapter exists yet. " +
            "The snapshot is deliberately rejected to prevent a QuickLoad that cannot restore these floors.");
    }

    /// <summary>
    /// DTO migration safety gate. Do not deserialize full generated-location objects.
    /// This method remains as a compatibility seam for the load pipeline, but refuses
    /// all legacy XML sidecars before constructing any MineShaft/VolcanoDungeon object.
    /// </summary>
    public static DynamicLocationRestoreResult RestoreFromSidecar(string sidecarPath)
    {
        throw new NotSupportedException(
            "Generated dungeon XML sidecars are disabled because deserialization can fail before a map exists. " +
            "A validated location-independent DTO restore adapter is not yet available.");
    }

    public static bool IsGeneratedLocationName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;
        return MineShaft.IsGeneratedLevel(name) || VolcanoDungeon.IsGeneratedLevel(name);
    }

    public static void ClearGeneratedCachesForLoad()
    {
        Game1.locations.RemoveAll(IsGeneratedLocation);
        MineShaft.clearActiveMines();
        VolcanoDungeon.ClearAllLevels();
        // Game1.getLocationFromName caches dynamic locations; flush disposed instances so
        // the vanilla factories create fresh instances for this load.
        Game1.flushLocationLookup();
        ModLog.Info("Generated dungeon caches cleared before QuickLoad; generated-floor restoration is unavailable until the DTO runtime adapter is implemented.");
    }

    public static DynamicLocationRestoreResult CaptureCurrentGeneratedLocations()
    {
        List<MineShaft> mines = MineShaft.activeMines.Where(IsGeneratedMine).ToList();
        List<VolcanoDungeon> volcanoLevels = VolcanoDungeon.activeLevels.Where(IsGeneratedVolcano).ToList();
        return new DynamicLocationRestoreResult(mines, volcanoLevels);
    }

    private static bool IsGeneratedLocation(GameLocation? location)
    {
        return location is MineShaft mine && IsGeneratedMine(mine)
            || location is VolcanoDungeon volcano && IsGeneratedVolcano(volcano);
    }

    private static bool IsGeneratedMine(MineShaft? mine)
    {
        return mine != null && MineShaft.IsGeneratedLevel(mine.NameOrUniqueName);
    }

    private static bool IsGeneratedVolcano(VolcanoDungeon? level)
    {
        return level != null && VolcanoDungeon.IsGeneratedLevel(level.NameOrUniqueName);
    }

    private static void Add(GameLocation location, List<GameLocation> result, HashSet<GameLocation> visited)
    {
        if (location != null && visited.Add(location))
            result.Add(location);
    }
}

internal sealed class DynamicLocationRestoreResult
{
    public DynamicLocationRestoreResult(IReadOnlyCollection<MineShaft> mines, IReadOnlyCollection<VolcanoDungeon> volcanoLevels)
    {
        this.MineCount = mines.Count;
        this.VolcanoCount = volcanoLevels.Count;
        this.MineNames = mines.Select(location => location.NameOrUniqueName).ToArray();
        this.VolcanoNames = volcanoLevels.Select(location => location.NameOrUniqueName).ToArray();
    }

    public int MineCount { get; }
    public int VolcanoCount { get; }
    public string[] MineNames { get; }
    public string[] VolcanoNames { get; }

    public string Describe()
    {
        return "mineLevels=" + this.MineCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + " [" + string.Join(",", this.MineNames) + "]"
            + ", volcanoLevels=" + this.VolcanoCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + " [" + string.Join(",", this.VolcanoNames) + "]";
    }
}
