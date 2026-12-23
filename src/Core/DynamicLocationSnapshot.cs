using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml;
using System.Xml.Serialization;
using Netcode;
using StardewValley;
using StardewValley.Locations;
using StardewValley.SaveSerialization;

namespace QuickSave.Core;

/// <summary>
/// Captures generated dungeon floors in a separate sidecar. The vanilla SaveGame XML is
/// deliberately limited to Game1.locations: Stardew deserializes that graph on a worker
/// thread, while MineShaft/VolcanoDungeon constructors require the live xTile content
/// manager. The sidecar is deserialized on the game thread at SaveAddedLocations, then
/// restored through the game's own GetMine/GetLevel + loadDataToLocations pipeline.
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

        string[] names = generated.Select(location => location.NameOrUniqueName)
            .OrderBy(name => name, StringComparer.Ordinal).ToArray();
        throw new NotSupportedException(
            "Generated dungeon snapshot was not created. The unsafe full-location XML path is disabled; " +
            "the location-independent DTO capture/apply adapter is not ready. Floors: " + string.Join(", ", names));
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

    private static void CopySerializableDerivedFields(GameLocation source, GameLocation target)
    {
        for (Type? type = source.GetType(); type != null && type != typeof(GameLocation); type = type.BaseType)
        {
            foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
            {
                if (field.IsStatic || field.IsInitOnly || field.GetCustomAttribute<XmlIgnoreAttribute>() != null
                    || typeof(INetSerializable).IsAssignableFrom(field.FieldType))
                    continue;
                field.SetValue(target, field.GetValue(source));
            }
        }
    }

    private static void DisposeDetachedMapContext(GameLocation source)
    {
        try
        {
            FieldInfo? field = source.GetType().GetField("mapContent", BindingFlags.Instance | BindingFlags.NonPublic);
            if (field?.GetValue(source) is IDisposable disposable)
                disposable.Dispose();
        }
        catch (Exception ex)
        {
            ModLog.Warn("Could not dispose detached generated-location map context for '" + source.NameOrUniqueName + "': " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private static int GetGeneratedLevel(GameLocation location)
    {
        if (location is MineShaft mine)
            return mine.mineLevel;
        if (location is VolcanoDungeon volcano)
            return volcano.level.Value;
        return int.MaxValue;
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
        ModLog.Info("Generated dungeon caches cleared before vanilla QuickLoad; the sidecar will be restored at SaveAddedLocations on the game thread.");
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
