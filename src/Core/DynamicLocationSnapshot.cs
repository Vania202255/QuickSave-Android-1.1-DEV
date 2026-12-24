using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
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
    public const string SerializationMode = GenerationFiles.DynamicSerializationMode;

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
    /// The DTO capture path is read-only. It remains fail-closed until transactional restore is implemented.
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
        if (Game1.gameMode != 6)
            throw new InvalidOperationException("generated dungeon DTO validation must run inside Stardew's loading mode");
        if (SaveGame.loaded == null)
            throw new InvalidOperationException("SaveGame.loaded is unavailable at SaveLoadedLocations");
        if (string.IsNullOrWhiteSpace(sidecarPath) || !File.Exists(sidecarPath))
            throw new FileNotFoundException("generated dungeon DTO sidecar is missing", sidecarPath);

        DungeonStateDocument document = DungeonStateDocument.Deserialize(File.ReadAllBytes(sidecarPath));
        if (document.SaveUniqueId != (long)Game1.uniqueIDForThisGame)
            throw new InvalidDataException("generated dungeon DTO belongs to a different save slot");
        if (!string.Equals(document.GameVersion, Game1.version, StringComparison.Ordinal))
            throw new InvalidDataException("generated dungeon DTO game version mismatch: saved="
                + document.GameVersion + ", current=" + Game1.version);

        foreach (DungeonFloorDto floor in document.Floors)
        {
            bool validName = floor.Kind == "mine"
                ? MineShaft.IsGeneratedLevel(floor.Name)
                : VolcanoDungeon.IsGeneratedLevel(floor.Name);
            if (!validName)
                throw new InvalidDataException("generated dungeon DTO floor identity does not match its kind: " + floor.Name);
            if (string.IsNullOrWhiteSpace(floor.MapPath) || floor.MapWidth <= 0 || floor.MapHeight <= 0)
                throw new InvalidDataException("generated dungeon DTO has incomplete map identity: " + floor.Name);
        }

        ModLog.Warn("Generated dungeon DTO sidecar passed schema, payload, floor-hash, save-ID and game-version checks, but no transactional DTO apply adapter is available. No saved floor data was applied.");
        throw new NotSupportedException(
            "Generated dungeon DTO was validated, but restore is blocked until the xTile/entity apply adapter and rollback transaction are implemented.");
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
        ClearVolcanoLevelsWithoutGameplayCleanup();
        // Game1.getLocationFromName caches dynamic locations; flush disposed instances so
        // the vanilla factories create fresh instances for this load.
        Game1.flushLocationLookup();
        ModLog.Info("Generated dungeon caches cleared before QuickLoad; generated-floor restoration is unavailable until the DTO runtime adapter is implemented.");
    }

    private static void ClearVolcanoLevelsWithoutGameplayCleanup()
    {
        // VolcanoDungeon.ClearAllLevels() calls CleanUp() before removing each level.
        // On the host, CleanUp() collects essential-item debris into the live farmer
        // inventory. QuickLoad must never grant/duplicate those items while discarding
        // the old runtime cache, so dispose only the per-level content manager here.
        FieldInfo? contentField = typeof(VolcanoDungeon).GetField(
            "mapContent", BindingFlags.Instance | BindingFlags.NonPublic);

        foreach (VolcanoDungeon level in VolcanoDungeon.activeLevels.ToArray())
        {
            try
            {
                object? content = contentField?.GetValue(level);
                if (content is IDisposable disposable)
                {
                    disposable.Dispose();
                }
                else if (content != null)
                {
                    MethodInfo? dispose = content.GetType().GetMethod(
                        "Dispose", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                        binder: null, types: Type.EmptyTypes, modifiers: null);
                    dispose?.Invoke(content, null);
                }
            }
            catch (Exception ex)
            {
                ModLog.Warn("Unable to dispose a cached VolcanoDungeon content manager without gameplay cleanup: "
                    + ex.GetType().Name + ": " + ex.Message);
            }
        }

        VolcanoDungeon.activeLevels.Clear();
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
