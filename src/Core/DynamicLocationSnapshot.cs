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
    public const string SerializationMode = "generated-location-sidecar-main-thread";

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
    /// Serialize generated floors while still on the game thread. Deserialization is deferred
    /// until SaveAddedLocations, when Stardew has initialized the world and its content manager.
    /// </summary>
    public static byte[] SerializeSidecar(IEnumerable<GameLocation> liveLocations)
    {
        List<GameLocation> generated = liveLocations
            .Where(IsGeneratedLocation)
            .OrderBy(GetGeneratedLevel)
            .ThenBy(location => location.NameOrUniqueName, StringComparer.Ordinal)
            .ToList();

        if (generated.Count == 0)
            return Array.Empty<byte>();

        foreach (GameLocation location in generated)
        {
            if (location.GetType() != typeof(MineShaft) && location.GetType() != typeof(VolcanoDungeon))
                throw new InvalidOperationException("unsupported generated location runtime type: " + location.GetType().FullName);
        }

        var snapshot = new SaveGame { locations = generated };
        using var stream = new MemoryStream(65536);
        using (XmlWriter writer = XmlWriter.Create(stream, new XmlWriterSettings { CloseOutput = false }))
        {
            writer.WriteStartDocument();
            SaveSerializer.Serialize(writer, snapshot);
            writer.WriteEndDocument();
            writer.Flush();
        }

        byte[] bytes = stream.ToArray();
        XmlProbeResult probe = XmlRootProbe.Probe(bytes);
        if (!probe.Ok || probe.RootName != GenerationFiles.DataRootName || probe.ElementCount <= 1)
            throw new InvalidOperationException("generated-location sidecar XML failed structural validation: " + (probe.Ok ? "unexpected root/empty graph" : probe.Error));
        return bytes;
    }

    /// <summary>
    /// Restore a generated-location sidecar on Stardew's game thread. SaveGame.loadDataToLocations
    /// asks Game1.getLocationFromName for each saved floor; that method calls MineShaft.GetMine
    /// or VolcanoDungeon.GetLevel, creating and registering the correct runtime instance before
    /// transferring saved collections. NetFields.CopyFrom then restores subclass state which the
    /// generic location transfer doesn't copy.
    /// </summary>
    public static DynamicLocationRestoreResult RestoreFromSidecar(string sidecarPath)
    {
        if (Game1.gameMode != 6)
            throw new InvalidOperationException("generated-location sidecar restore must run inside Stardew's loading mode");
        if (SaveGame.loaded == null)
            throw new InvalidOperationException("SaveGame.loaded is unavailable at SaveAddedLocations");
        if (string.IsNullOrWhiteSpace(sidecarPath) || !File.Exists(sidecarPath))
            throw new FileNotFoundException("generated-location sidecar is missing", sidecarPath);

        byte[] bytes = File.ReadAllBytes(sidecarPath);
        XmlProbeResult probe = XmlRootProbe.Probe(bytes);
        if (!probe.Ok || probe.RootName != GenerationFiles.DataRootName)
            throw new InvalidDataException("generated-location sidecar XML is invalid: " + (probe.Ok ? probe.RootName : probe.Error));

        SaveGame? sidecar;
        using (var stream = new MemoryStream(bytes, writable: false))
            sidecar = SaveSerializer.Deserialize<SaveGame>(stream);

        if (sidecar?.locations == null)
            throw new InvalidDataException("generated-location sidecar has no location list");

        List<GameLocation> sources = sidecar.locations
            .OrderBy(GetGeneratedLevel)
            .ThenBy(location => location.NameOrUniqueName, StringComparer.Ordinal)
            .ToList();
        if (sources.Count == 0 || sources.Any(location => !IsGeneratedLocation(location)))
            throw new InvalidDataException("generated-location sidecar contains no floors or contains a non-generated location");

        foreach (GameLocation location in sources)
        {
            if (location.GetType() != typeof(MineShaft) && location.GetType() != typeof(VolcanoDungeon))
                throw new InvalidDataException("unsupported generated location type in sidecar: " + location.GetType().FullName);
        }

        string[] names = sources.Select(location => location.NameOrUniqueName).ToArray();
        if (names.Any(string.IsNullOrWhiteSpace) || names.Distinct(StringComparer.Ordinal).Count() != names.Length)
            throw new InvalidDataException("generated-location sidecar contains empty or duplicate names");

        // First invoke Stardew's own factories on the game thread. This registers each
        // floor in activeMines/activeLevels and gives it a fully initialized map context.
        var pairs = new List<KeyValuePair<GameLocation, GameLocation>>();
        foreach (GameLocation source in sources)
        {
            GameLocation? target = Game1.getLocationFromName(source.NameOrUniqueName);
            if (target == null || target.GetType() != source.GetType())
                throw new InvalidOperationException("vanilla location factory did not register the expected runtime type for " + source.NameOrUniqueName);

            // Copy the complete NetField graph (including subclass-only state) before the
            // vanilla transfer applies its normal collections and initialization steps.
            target.NetFields.CopyFrom(source.NetFields);
            CopySerializableDerivedFields(source, target);
            pairs.Add(new KeyValuePair<GameLocation, GameLocation>(source, target));
        }

        // Reuse the game's normal collection-transfer and post-load initialization path.
        // This operates only on the generated sidecar list; the ordinary save graph is
        // still loaded once by Stardew's own worker task.
        SaveGame.loadDataToLocations(sources);

        foreach (KeyValuePair<GameLocation, GameLocation> pair in pairs)
        {
            GameLocation source = pair.Key;
            GameLocation target = pair.Value;
            foreach (var character in target.characters)
            {
                // Utility.ForEachLocation in vanilla excludes generated floors by default.
                // Set their owner explicitly; preserve the saved position even if an NPC's
                // initialization routine applies its default spawn point.
                var savedPosition = character.Position;
                if (character is StardewValley.Monsters.Monster)
                    character.currentLocation = target;
                else
                    SaveGame.initializeCharacter(character, target);
                character.Position = savedPosition;
                character.reloadSprite();
            }
            DisposeDetachedMapContext(source);
        }

        Game1.flushLocationLookup();
        DynamicLocationRestoreResult restored = CaptureCurrentGeneratedLocations();
        string[] expectedMine = sources.OfType<MineShaft>().Select(location => location.NameOrUniqueName).OrderBy(name => name, StringComparer.Ordinal).ToArray();
        string[] expectedVolcano = sources.OfType<VolcanoDungeon>().Select(location => location.NameOrUniqueName).OrderBy(name => name, StringComparer.Ordinal).ToArray();
        if (!expectedMine.SequenceEqual(restored.MineNames.OrderBy(name => name, StringComparer.Ordinal), StringComparer.Ordinal)
            || !expectedVolcano.SequenceEqual(restored.VolcanoNames.OrderBy(name => name, StringComparer.Ordinal), StringComparer.Ordinal))
            throw new InvalidOperationException("generated floor registration mismatch after sidecar restore; expected mines=[" + string.Join(",", expectedMine)
                + "], actual=[" + string.Join(",", restored.MineNames) + "], expected volcano=[" + string.Join(",", expectedVolcano)
                + "], actual=[" + string.Join(",", restored.VolcanoNames) + "]");

        ModLog.Info("Generated-location sidecar restored through vanilla factories and NetFields transfer: " + restored.Describe() + ".");
        return restored;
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
