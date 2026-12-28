using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Serialization;
using Netcode;
using Microsoft.Xna.Framework;
using xTile.Tiles;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Characters;
using StardewValley.GameData;
using StardewValley.GameData.Locations;
using StardewValley.Inventories;
using StardewValley.Locations;
using StardewValley.Menus;
using StardewValley.Network;
using StardewValley.Objects;
using StardewValley.SaveSerialization;
using StardewValley.SpecialOrders;
using StardewValley.TerrainFeatures;
using StardewValley.Util;
using QuickSave.WorldSave;

namespace QuickSave.WorldSave.StardewAdapter;

/// <summary>
/// Captures the ordinary vanilla world graph using Stardew Valley 1.6.15.3 SaveSerializer.
/// Generated MineShaft/Volcano floors are deliberately excluded for the separate Dungeon
/// Engine. Unsupported mod runtime types fail closed; this adapter never extracts or mutates
/// objects owned by another mod.
/// </summary>
public sealed class StardewWorldSaveSnapshotSource : IWorldSaveSnapshotSource
{
    public WorldSaveRawSnapshot Capture()
    {
        Farmer player = Game1.player ?? throw new InvalidOperationException("live player is missing");
        FarmerTeam team = player.team ?? throw new InvalidOperationException("live farmer team is missing");
        WorldSaveIdentity identity = StardewWorldSaveRuntimeStateReader.ReadIdentity();
        WorldSaveMetadata metadata = StardewWorldSaveRuntimeStateReader.ReadMetadata();
        List<GameLocation> vanillaLocations = WorldSaveRuntimeCoverageAudit.EnumerateVanillaLocations();
        List<GameLocation> serializedLocationGraph = WorldSaveRuntimeCoverageAudit.EnumerateSerializedLocationGraph(vanillaLocations);
        IReadOnlyList<WorldSaveLocationDescriptor> locationManifest = StardewWorldSaveLocationManifest.Capture(serializedLocationGraph);

        IReadOnlyList<string> findings = WorldSaveRuntimeCoverageAudit.Scan(serializedLocationGraph);
        if (findings.Count > 0)
            return new WorldSaveRawSnapshot(identity, metadata, Array.Empty<byte>(), Array.Empty<byte>(), false, locationManifest, findings);

        int previousSaveTime = player.saveTime;
        string? previousGameVersion = player.gameVersion;
        string? previousGameVersionLabel = player.gameVersionLabel;
        try
        {
            player.gameVersion = Game1.version;
            player.gameVersionLabel = Game1.versionLabel;
            player.saveTime = (int)(DateTime.UtcNow - new DateTime(2012, 6, 22)).TotalMinutes;

            SaveGame snapshot = BuildSaveGame(team, vanillaLocations);
            byte[] saveGameXml = Serialize(snapshot);
            byte[] farmerXml = Serialize(player);

            return new WorldSaveRawSnapshot(identity, metadata, saveGameXml, farmerXml, true, locationManifest);
        }
        finally
        {
            player.saveTime = previousSaveTime;
            player.gameVersion = previousGameVersion;
            player.gameVersionLabel = previousGameVersionLabel;
        }
    }

    internal static SaveGame BuildSaveGame(FarmerTeam team, List<GameLocation> serializedLocations)
    {
        Farm farm = Game1.getFarm() ?? throw new InvalidOperationException("the farm location is missing");
        var snapshot = new SaveGame
        {
            player = Game1.player,
            farmhands = new List<Farmer>(Game1.netWorldState.Value.farmhandData.Values),
            locations = serializedLocations,
            currentSeason = Game1.currentSeason,
            samBandName = Game1.samBandName,
            broadcastedMail = new HashSet<string>(team.broadcastedMail),
            constructedBuildings = new HashSet<string>(team.constructedBuildings),
            bannedUsers = ((IDictionary<string, string>)Game1.bannedUsers).ToSaveableArray<string, string>(),
            skullCavesDifficulty = Game1.netWorldState.Value.SkullCavesDifficulty,
            minesDifficulty = Game1.netWorldState.Value.MinesDifficulty,
            visitsUntilY1Guarantee = Game1.netWorldState.Value.VisitsUntilY1Guarantee,
            shuffleMineChests = Game1.netWorldState.Value.ShuffleMineChests,
            elliottBookName = Game1.elliottBookName,
            dayOfMonth = Game1.dayOfMonth,
            year = Game1.year,
            dailyLuck = team.sharedDailyLuck.Value,
            isRaining = Game1.isRaining,
            isLightning = Game1.isLightning,
            isSnowing = Game1.isSnowing,
            isDebrisWeather = Game1.isDebrisWeather,
            shouldSpawnMonsters = Game1.spawnMonstersAtNight,
            specialOrders = team.specialOrders.ToList(),
            availableSpecialOrders = team.availableSpecialOrders.ToList(),
            completedSpecialOrders = team.completedSpecialOrders.ToList(),
            collectedNutTracker = team.collectedNutTracker.ToList(),
            acceptedSpecialOrderTypes = team.acceptedSpecialOrderTypes.ToList(),
            returnedDonations = team.returnedDonations.ToList(),
            weddingToday = Game1.weddingToday,
            weddingsToday = Game1.weddingsToday?.ToList()
                ?? throw new InvalidOperationException("Game1.weddingsToday is null; refusing to omit vanilla wedding state"),
            shippingBin = ((IEnumerable<Item>)farm.getShippingBin(Game1.player)).ToArray(),
            globalInventories = BuildGlobalInventories(team),
            whichFarm = Game1.GetFarmTypeID(),
            junimoKartLeaderboards = team.junimoKartScores,
            lastAppliedSaveFix = 100,
            locationWeather = SerializableDictionary<string, LocationWeather>.BuildFrom(Game1.netWorldState.Value.LocationWeather.FieldDict, value => value.Value),
            builders = DictionarySaver<string, BuilderData>.ArrayFrom(Game1.netWorldState.Value.Builders.FieldDict, value => value.Value),
            cellarAssignments = DictionarySaver<int, long>.ArrayFrom(team.cellarAssignments.FieldDict, value => value.Value),
            uniqueIDForThisGame = Game1.uniqueIDForThisGame,
            musicVolume = Game1.options.musicVolumeLevel,
            soundVolume = Game1.options.soundVolumeLevel,
            mine_lowestLevelReached = Game1.netWorldState.Value.LowestMineLevel,
            mine_lowestLevelReachedForOrder = Game1.netWorldState.Value.LowestMineLevelForOrder,
            currentGemBirdIndex = Game1.currentGemBirdIndex,
            mine_permanentMineChanges = ((IDictionary<int, MineInfo>)MineShaft.permanentMineChanges).ToSaveableArray<int, MineInfo>(),
            dishOfTheDay = Game1.dishOfTheDay,
            latestID = (long)Game1.Multiplayer.latestID,
            highestPlayerLimit = Game1.netWorldState.Value.HighestPlayerLimit,
            options = Game1.options,
            splitscreenOptions = ((IDictionary<long, Options>)Game1.splitscreenOptions).ToSaveableArray<long, Options>(),
            CustomData = Game1.CustomData,
            worldStateIDs = Game1.worldStateIDs,
            weatherForTomorrow = Game1.weatherForTomorrow,
            goldenWalnuts = Game1.netWorldState.Value.GoldenWalnuts,
            goldenWalnutsFound = Game1.netWorldState.Value.GoldenWalnutsFound,
            miniShippingBinsObtained = Game1.netWorldState.Value.MiniShippingBinsObtained,
            goldenCoconutCracked = Game1.netWorldState.Value.GoldenCoconutCracked,
            parrotPlatformsUnlocked = Game1.netWorldState.Value.ParrotPlatformsUnlocked,
            farmPerfect = team.farmPerfect.Value,
            lostBooksFound = Game1.netWorldState.Value.LostBooksFound,
            foundBuriedNuts = Game1.netWorldState.Value.FoundBuriedNuts.ToList(),
            checkedGarbage = Game1.netWorldState.Value.CheckedGarbage.ToList(),
            mineShrineActivated = team.mineShrineActivated.Value,
            skullShrineActivated = team.skullShrineActivated.Value,
            timesFedRaccoons = Game1.netWorldState.Value.TimesFedRaccoons,
            treasureTotemsUsed = Game1.netWorldState.Value.TreasureTotemsUsed,
            perfectionWaivers = Game1.netWorldState.Value.PerfectionWaivers,
            seasonOfCurrentRaccoonBundle = Game1.netWorldState.Value.SeasonOfCurrentRacconBundle,
            raccoonBundles = Game1.netWorldState.Value.raccoonBundles.ToArray(),
            activatedGoldenParrot = Game1.netWorldState.Value.ActivatedGoldenParrot,
            daysPlayedWhenLastRaccoonBundleWasFinished = Game1.netWorldState.Value.DaysPlayedWhenLastRaccoonBundleWasFinished,
            gameVersion = Game1.version,
            gameVersionLabel = Game1.versionLabel,
            limitedNutDrops = DictionarySaver<string, int>.ArrayFrom(team.limitedNutDrops.FieldDict, value => value.Value),
            bundleData = ((IDictionary<string, string>)Game1.netWorldState.Value.BundleData).ToSaveableArray<string, string>(),
            moveBuildingPermissionMode = (int)team.farmhandsCanMoveBuildings.Value,
            useLegacyRandom = team.useLegacyRandom.Value,
            allowChatCheats = ReadTeamNetBool(team, "allowChatCheats"),
            hasDedicatedHost = ReadTeamNetBool(team, "hasDedicatedHost"),
            hasApplied1_3_UpdateChanges = true,
            hasApplied1_4_UpdateChanges = true,
            farmerFriendships = BuildFarmerFriendships(team),
        };

        CopyTutorialState(snapshot);
        return snapshot;
    }

    private static SaveablePair<string, Item[]>[] BuildGlobalInventories(FarmerTeam team)
    {
        Dictionary<string, NetRef<Inventory>> source = team.globalInventories.FieldDict
            ?? throw new InvalidOperationException("team.globalInventories.FieldDict is null");
        var nonEmpty = new Dictionary<string, NetRef<Inventory>>(source.Comparer);
        foreach (var pair in source)
        {
            Inventory inventory = pair.Value?.Value
                ?? throw new InvalidOperationException("global inventory '" + pair.Key + "' has a null NetRef or Inventory");
            // Vanilla removes entries for which Inventory.HasAny() is false before serializing.
            // Filter the snapshot only; never mutate the live team.
            if (inventory.HasAny())
                nonEmpty.Add(pair.Key, pair.Value);
        }
        return DictionarySaver<string, Item[]>.ArrayFrom(nonEmpty, value => value.Value.ToArray());
    }

    private static SaveablePair<FarmerPair, Friendship>[] BuildFarmerFriendships(FarmerTeam team)
    {
        var source = team.friendshipData;
        Dictionary<FarmerPair, NetRef<Friendship>>? fieldDict = source?.FieldDict;
        if (source == null || fieldDict == null)
            throw new InvalidOperationException("team.friendshipData or its FieldDict is null; refusing to build an incomplete snapshot");

        var clean = new Dictionary<FarmerPair, Friendship>(fieldDict.Comparer);
        int skipped = 0;
        foreach (var pair in fieldDict)
        {
            if (pair.Value != null && pair.Value.Value != null)
                clean[pair.Key] = pair.Value.Value;
            else
                skipped++;
        }

        if (skipped > 0)
            throw new InvalidOperationException("farmerFriendships has " + skipped + " null entr(y/ies); refusing to drop friendship data");

        return DictionarySaver<FarmerPair, Friendship>.ArrayFrom(clean);
    }

    private static bool ReadTeamNetBool(FarmerTeam team, string fieldName)
    {
        FieldInfo field = typeof(FarmerTeam).GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("FarmerTeam." + fieldName + " was not found in this game build");
        object netField = field.GetValue(team) ?? throw new InvalidOperationException("FarmerTeam." + fieldName + " is null");
        object? value = ReadNetFieldValue(netField);
        if (value is bool flag)
            return flag;
        throw new InvalidOperationException("FarmerTeam." + fieldName + " is not a readable NetBool");
    }

    private static void CopyTutorialState(SaveGame snapshot)
    {
        Type managerType = typeof(Game1).Assembly.GetType("StardewValley.Menus.TutorialManager")
            ?? throw new InvalidOperationException("TutorialManager type was not found in this game build");
        object manager = managerType.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null)
            ?? throw new InvalidOperationException("TutorialManager.Instance was not available");
        MethodInfo method = managerType.GetMethod("getCompletedTutorialsList", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("TutorialManager.getCompletedTutorialsList was not found");
        object? completed = method.Invoke(manager, null);
        if (completed is not List<TutorialType> tutorialData)
            throw new InvalidOperationException("TutorialManager.getCompletedTutorialsList returned an unexpected value");

        FieldInfo showField = managerType.GetField("showTheTutorials", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("TutorialManager.showTheTutorials was not found");
        if (showField.GetValue(manager) is not bool showTutorials)
            throw new InvalidOperationException("TutorialManager.showTheTutorials is not readable");

        FieldInfo shopsField = managerType.GetField("shopLocationsVisited", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("TutorialManager.shopLocationsVisited was not found");
        if (shopsField.GetValue(manager) is not List<TutorialShopLocation> shops)
            throw new InvalidOperationException("TutorialManager.shopLocationsVisited is not readable");

        snapshot.tutorialData = tutorialData;
        snapshot.showTutorials = showTutorials;
        snapshot.shopLocationsVisited = shops;
    }

    private static object? ReadNetFieldValue(object netField)
    {
        Type type = netField.GetType();
        PropertyInfo? property = type.GetProperty("Value", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (property != null)
            return property.GetValue(netField);
        FieldInfo? field = type.GetField("Value", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        return field?.GetValue(netField);
    }

    internal static byte[] Serialize<T>(T value)
    {
        using var stream = new MemoryStream(65536);
        var settings = new XmlWriterSettings { CloseOutput = false };
        using (XmlWriter writer = XmlWriter.Create(stream, settings))
        {
            writer.WriteStartDocument();
            SaveSerializer.Serialize(writer, value);
            writer.WriteEndDocument();
            writer.Flush();
        }
        return stream.ToArray();
    }
}

/// <summary>Reads the live identity/state after the host observes the normal vanilla SaveLoaded flow.</summary>
public static class StardewWorldSaveRuntimeStateReader
{
    public static WorldSaveRuntimeState ReadCurrent()
    {
        Farmer player = Game1.player ?? throw new InvalidOperationException("live player is missing");
        FarmerTeam team = player.team ?? throw new InvalidOperationException("live farmer team is missing");
        List<GameLocation> vanillaLocations = WorldSaveRuntimeCoverageAudit.EnumerateVanillaLocations();
        List<GameLocation> serializedGraph = WorldSaveRuntimeCoverageAudit.EnumerateSerializedLocationGraph(vanillaLocations);

        IReadOnlyList<string> findings = WorldSaveRuntimeCoverageAudit.Scan(serializedGraph);
        if (findings.Count > 0)
            throw new InvalidOperationException("post-load save graph coverage is incomplete: "
                + string.Join("; ", findings.Take(20)));

        // Rebuild the same vanilla SaveGame/Farmer payloads from the live, restored objects.
        // The policy engine compares every serialized top-level field after vanilla SaveGame.Load.
        SaveGame liveSnapshot = StardewWorldSaveSnapshotSource.BuildSaveGame(team, vanillaLocations);
        byte[] saveGameXml = StardewWorldSaveSnapshotSource.Serialize(liveSnapshot);
        byte[] farmerXml = StardewWorldSaveSnapshotSource.Serialize(player);

        return new WorldSaveRuntimeState(ReadIdentity(), ReadMetadata(),
            StardewWorldSaveLocationManifest.Capture(serializedGraph), saveGameXml, farmerXml);
    }

    internal static WorldSaveIdentity ReadIdentity()
    {
        Farmer player = Game1.player ?? throw new InvalidOperationException("live player is missing");
        string saveName = Game1.GetSaveGameName(set_value: false) ?? string.Empty;
        return new WorldSaveIdentity((long)Game1.uniqueIDForThisGame, saveName, player.Name ?? string.Empty, player.farmName?.Value ?? string.Empty);
    }

    internal static WorldSaveMetadata ReadMetadata() =>
        new WorldSaveMetadata(Game1.dayOfMonth, Game1.currentSeason ?? string.Empty, Game1.year, Game1.version ?? string.Empty);
}

/// <summary>
/// Thin vanilla load adapter. The caller must prepare the staged save folder first and invoke
/// this method on the game thread at the host's chosen point in the existing async load flow.
/// This class does not schedule SMAPI events, stage files, or observe completion.
/// </summary>
public sealed class StardewWorldSaveLoadAdapter
{
    public void StartVanillaLoad(string stagedSaveName)
    {
        if (string.IsNullOrWhiteSpace(stagedSaveName))
            throw new ArgumentException("staged save name is required", nameof(stagedSaveName));
        if (string.Equals(stagedSaveName, ".", StringComparison.Ordinal)
            || stagedSaveName.IndexOfAny(new[] { '/', '\\' }) >= 0
            || stagedSaveName.Contains("..", StringComparison.Ordinal))
            throw new ArgumentException("staged save name must be a single safe path segment", nameof(stagedSaveName));
        if (SaveGame.saveInProgress || SaveGame.IsProcessing)
            throw new InvalidOperationException("vanilla SaveGame loader is busy");
        SaveGame.Load(stagedSaveName, false, false);
    }
}

internal static class StardewWorldSaveLocationManifest
{
    private const BindingFlags InstanceFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly FieldInfo MapField = typeof(GameLocation).GetField("map", InstanceFlags)
        ?? throw new MissingFieldException(typeof(GameLocation).FullName, "map");
    private static readonly FieldInfo LoadedMapPathField = typeof(GameLocation).GetField("loadedMapPath", InstanceFlags)
        ?? throw new MissingFieldException(typeof(GameLocation).FullName, "loadedMapPath");

    public static IReadOnlyList<WorldSaveLocationDescriptor> Capture(IEnumerable<GameLocation> locations)
    {
        var result = new List<WorldSaveLocationDescriptor>();
        foreach (GameLocation location in locations)
        {
            string name = location.NameOrUniqueName ?? string.Empty;
            string runtimeType = location.GetType().FullName ?? location.GetType().Name;
            string mapPath = location.mapPath?.Value ?? string.Empty;
            object? loadedMap = MapField.GetValue(location);
            string loadedMapPath = Convert.ToString(LoadedMapPathField.GetValue(location), CultureInfo.InvariantCulture) ?? string.Empty;
            bool mapLoaded = loadedMap != null;
            string fingerprint = mapLoaded
                ? StardewWorldSaveMapFingerprint.Compute(loadedMap!, Game1.mapDisplayDevice)
                : string.Empty;
            result.Add(new WorldSaveLocationDescriptor(name, runtimeType, mapPath, mapLoaded, loadedMapPath, fingerprint));
        }
        return result.OrderBy(location => location.Name, StringComparer.Ordinal).ToArray();
    }
}

/// <summary>
/// Fingerprints only an xTile.Map already held in GameLocation.map. It never calls the lazy
/// GameLocation.Map getter, loads assets, calls Texture2D.GetData, or mutates map/cache state.
/// It reads only metadata from textures already present in the xTile display-device cache.
/// </summary>
internal static class StardewWorldSaveMapFingerprint
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const int MaximumCellsPerLayer = 1_000_000;
    public static string Compute(object map, object? displayDevice)
    {
        if (map == null)
            throw new ArgumentNullException(nameof(map));
        var text = new StringBuilder(4096);
        text.Append("xTileMap|").Append(map.GetType().FullName).Append('\n');
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        AppendProperties(text, "map", ReadRequired(map, "Properties"));
        Flush(hash, text);

        // xTile IDs can collide in modded maps. Resolve references by map-owned object identity.
        var tileSheets = Enumerate(ReadRequired(map, "TileSheets"))
            .Where(value => value is TileSheet).Cast<TileSheet>()
            .Select((sheet, index) => (Sheet: sheet, Ordinal: index,
                Id: sheet.Id ?? string.Empty, ImageSource: sheet.ImageSource ?? string.Empty))
            .ToArray();
        var knownSheets = new Dictionary<TileSheet, string>(ReferenceEqualityComparer.Instance);
        foreach (var sheet in tileSheets)
        {
            if (knownSheets.ContainsKey(sheet.Sheet))
                throw new InvalidOperationException("loaded xTile map contains the same tile-sheet object more than once");
            string stableId = "sheet-" + sheet.Ordinal.ToString("D4", CultureInfo.InvariantCulture);
            knownSheets.Add(sheet.Sheet, stableId);
            text.Append("SHEET|").Append(stableId).Append("|")
                .Append(Escape(sheet.Id)).Append("|").Append(Escape(sheet.ImageSource)).Append("|");
            AppendSize(text, sheet.Sheet.SheetSize);
            text.Append("|");
            AppendSize(text, sheet.Sheet.TileSize);
            text.Append("|").Append(sheet.Sheet.MarginWidth)
                .Append("|").Append(sheet.Sheet.MarginHeight)
                .Append("|").Append(sheet.Sheet.SpacingWidth)
                .Append("|").Append(sheet.Sheet.SpacingHeight).Append('\n');
            object? properties = ReadOptional(sheet.Sheet, "Properties");
            if (properties != null)
                AppendProperties(text, "sheet:" + stableId, properties);
            Flush(hash, text);
        }

        var layers = Enumerate(ReadRequired(map, "Layers")).Where(value => value != null).Cast<object>().ToArray();
        for (int layerIndex = 0; layerIndex < layers.Length; layerIndex++)
        {
            object layer = layers[layerIndex];
            string id = ReadText(layer, "Id");
            int width = ReadInt(layer, "LayerWidth");
            int height = ReadInt(layer, "LayerHeight");
            if (width <= 0 || height <= 0 || (long)width * height > MaximumCellsPerLayer)
                throw new InvalidOperationException("xTile layer dimensions are invalid or exceed the safe fingerprint limit: " + id);
            text.Append("LAYER|").Append(layerIndex).Append('|').Append(Escape(id))
                .Append('|').Append(width).Append('|').Append(height)
                .Append('|').Append(ReadInt(layer, "TileWidth"))
                .Append('|').Append(ReadInt(layer, "TileHeight"))
                .Append('|').Append(ReadInt(layer, "DisplayWidth"))
                .Append('|').Append(ReadInt(layer, "DisplayHeight")).Append('\n');
            object? layerProperties = ReadOptional(layer, "Properties");
            if (layerProperties != null)
                AppendProperties(text, "layer:" + id, layerProperties);
            Flush(hash, text);
            object tiles = ReadRequired(layer, "Tiles");
            PropertyInfo indexer = tiles.GetType().GetProperty("Item", Flags, null, null,
                new[] { typeof(int), typeof(int) }, null)
                ?? throw new MissingMemberException(tiles.GetType().FullName, "Item[Int32,Int32]");
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                object? tile = indexer.GetValue(tiles, new object[] { x, y });
                if (tile == null)
                {
                    text.Append("EMPTY|").Append(x).Append('|').Append(y).Append('\n');
                    continue;
                }
                AppendTile(text, tile, knownSheets, id, x, y);
            }
            Flush(hash, text);
        }

        string structuralFingerprint = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
        (bool textureComplete, string textureHash) = ComputeTextureFingerprint(tileSheets, knownSheets, displayDevice);
        return "WSMF2:" + structuralFingerprint + ":" + (textureComplete ? "1" : "0") + ":" + textureHash;
    }

    private static (bool Complete, string Hash) ComputeTextureFingerprint(
        IReadOnlyList<(TileSheet Sheet, int Ordinal, string Id, string ImageSource)> tileSheets,
        IReadOnlyDictionary<TileSheet, string> stableSheetIds, object? displayDevice)
    {
        if (tileSheets.Count == 0)
            return (true, Convert.ToHexString(SHA256.HashData(Array.Empty<byte>())).ToLowerInvariant());
        if (displayDevice == null || !IsTypeOrBase(displayDevice.GetType(), "xTile.Display.XnaDisplayDevice"))
            return (false, string.Empty);

        Type displayDeviceType = displayDevice.GetType();
        FieldInfo cacheField = displayDeviceType.GetField("m_tileSheetTextures", Flags)
            ?? throw new MissingFieldException(displayDeviceType.FullName, "m_tileSheetTextures");
        if (cacheField.GetValue(displayDevice) is not IDictionary cache)
            throw new InvalidOperationException("xTile display-device tile-sheet texture cache is unavailable");

        bool complete = true;
        var text = new StringBuilder();
        foreach (var entry in tileSheets)
        {
            if (!cache.Contains(entry.Sheet))
            {
                complete = false;
                continue;
            }
            object? texture = cache[entry.Sheet];
            if (texture == null || !IsTypeOrBase(texture.GetType(), "Microsoft.Xna.Framework.Graphics.Texture2D"))
                throw new InvalidOperationException("xTile texture cache contains an invalid tile-sheet texture: " + entry.Id);
            int textureWidth = ReadInt(texture, "Width");
            int textureHeight = ReadInt(texture, "Height");
            bool textureDisposed = Convert.ToBoolean(ReadRequired(texture, "IsDisposed"), CultureInfo.InvariantCulture);
            if (textureDisposed || textureWidth <= 0 || textureHeight <= 0)
                throw new InvalidOperationException("loaded tile-sheet texture is disposed or has invalid dimensions: " + entry.Id);
            if (entry.Sheet.TileCount <= 0)
                throw new InvalidOperationException("loaded tile sheet has no tile cells: " + entry.Id);

            // Use the exact xTile rendering bounds; this does not read pixels or touch the GPU.
            xTile.Dimensions.Rectangle lastTile = entry.Sheet.GetTileImageBounds(entry.Sheet.TileCount - 1);
            int requiredWidth = lastTile.X + lastTile.Width;
            int requiredHeight = lastTile.Y + lastTile.Height;
            if (textureWidth < requiredWidth || textureHeight < requiredHeight)
                throw new InvalidOperationException("loaded tile-sheet texture is smaller than its xTile sheet bounds: " + entry.Id);

            text.Append("TEXTURE|").Append(stableSheetIds[entry.Sheet]).Append('|')
                .Append(Escape(entry.Id)).Append('|').Append(Escape(entry.ImageSource))
                .Append('|').Append(textureWidth).Append('|').Append(textureHeight)
                .Append('|').Append(entry.Sheet.MarginWidth).Append('|').Append(entry.Sheet.MarginHeight)
                .Append('|').Append(entry.Sheet.SpacingWidth).Append('|').Append(entry.Sheet.SpacingHeight)
                .Append('|').Append(texture.GetType().FullName).Append('\n');
        }

        if (!complete)
            return (false, string.Empty);
        string fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()))).ToLowerInvariant();
        return (true, fingerprint);
    }

    private static bool IsTypeOrBase(Type type, string fullName)
    {
        for (Type? current = type; current != null; current = current.BaseType)
            if (string.Equals(current.FullName, fullName, StringComparison.Ordinal))
                return true;
        return false;
    }

    private static void Flush(IncrementalHash hash, StringBuilder text)
    {
        if (text.Length == 0)
            return;
        hash.AppendData(Encoding.UTF8.GetBytes(text.ToString()));
        text.Clear();
    }

    private static void AppendTile(StringBuilder text, object tile, IReadOnlyDictionary<TileSheet, string> knownSheets,
        string layer, int x, int y)
    {
        string type = tile.GetType().FullName ?? tile.GetType().Name;
        object sheet = ReadRequired(tile, "TileSheet");
        if (sheet is not TileSheet tileSheet || !knownSheets.TryGetValue(tileSheet, out string? stableSheetId))
            throw new InvalidOperationException("tile references a sheet object absent from its map");
        string sheetId = tileSheet.Id ?? string.Empty;
        text.Append("TILE|").Append(layer).Append('|').Append(x).Append('|').Append(y)
            .Append('|').Append(Escape(type)).Append('|').Append(stableSheetId).Append('|').Append(Escape(sheetId))
            .Append('|').Append(ReadInt(tile, "TileIndex"))
            .Append('|').Append(Escape(ReadText(tile, "BlendMode"))).Append('\n');
        AppendProperties(text, "tile:" + layer + ":" + x + ":" + y, ReadRequired(tile, "Properties"));

        if (string.Equals(type, "xTile.Tiles.AnimatedTile", StringComparison.Ordinal))
        {
            object frames = ReadFirst(tile, "TileFrames", "Frames", "tiles")
                ?? throw new MissingMemberException(type, "TileFrames/Frames");
            long frameInterval = ReadLongFirst(tile, "FrameInterval", "frameInterval");
            text.Append("ANIM|").Append(frameInterval).Append('\n');
            int frameIndex = 0;
            foreach (object? frame in Enumerate(frames))
            {
                if (frame == null)
                    throw new InvalidOperationException("animated tile contains a null frame");
                object frameTile = ReadOptional(frame, "Tile") ?? frame;
                text.Append("FRAME|").Append(frameIndex++).Append('\n');
                AppendTileFrame(text, frameTile, knownSheets);
            }
            if (frameIndex == 0)
                throw new InvalidOperationException("animated tile has no frames");
        }
    }

    private static void AppendTileFrame(StringBuilder text, object tile, IReadOnlyDictionary<TileSheet, string> knownSheets)
    {
        string type = tile.GetType().FullName ?? tile.GetType().Name;
        object sheet = ReadRequired(tile, "TileSheet");
        if (sheet is not TileSheet tileSheet || !knownSheets.TryGetValue(tileSheet, out string? stableSheetId))
            throw new InvalidOperationException("animated tile frame references a sheet object absent from its map");
        string sheetId = tileSheet.Id ?? string.Empty;
        text.Append("FRAME_TILE|").Append(Escape(type)).Append('|').Append(stableSheetId).Append('|').Append(Escape(sheetId))
            .Append('|').Append(ReadInt(tile, "TileIndex"))
            .Append('|').Append(Escape(ReadText(tile, "BlendMode"))).Append('\n');
        AppendProperties(text, "frame", ReadRequired(tile, "Properties"));
    }

    private static void AppendProperties(StringBuilder text, string scope, object collection)
    {
        var entries = new List<(string Key, string Type, string Value)>();
        foreach (object? pair in Enumerate(collection))
        {
            if (pair == null)
                throw new InvalidOperationException("xTile property collection contains a null entry");
            string key = ReadText(pair, "Key");
            object? wrapped = ReadRequired(pair, "Value");
            object? value = UnwrapPropertyValue(wrapped);
            string type = value?.GetType().FullName ?? "null";
            string formatted = value switch
            {
                null => string.Empty,
                string s => s,
                bool b => b ? "true" : "false",
                int i => i.ToString(CultureInfo.InvariantCulture),
                float f when !float.IsNaN(f) && !float.IsInfinity(f) => f.ToString("R", CultureInfo.InvariantCulture),
                _ => throw new InvalidOperationException("unsupported xTile property value type: " + type)
            };
            entries.Add((key, type, formatted));
        }
        foreach (var entry in entries.OrderBy(value => value.Key, StringComparer.Ordinal))
            text.Append("PROP|").Append(Escape(scope)).Append('|').Append(Escape(entry.Key))
                .Append('|').Append(Escape(entry.Type)).Append('|').Append(Escape(entry.Value)).Append('\n');
    }

    private static object? UnwrapPropertyValue(object? value)
    {
        if (value == null || !string.Equals(value.GetType().FullName, "xTile.ObjectModel.PropertyValue", StringComparison.Ordinal))
            return value;
        FieldInfo field = value.GetType().GetField("m_value", Flags)
            ?? throw new MissingFieldException(value.GetType().FullName, "m_value");
        return field.GetValue(value);
    }

    private static void AppendSize(StringBuilder text, object size) =>
        text.Append(ReadInt(size, "Width")).Append('x').Append(ReadInt(size, "Height"));

    private static string ReadText(object target, string member) =>
        Convert.ToString(ReadRequired(target, member), CultureInfo.InvariantCulture) ?? string.Empty;

    private static int ReadInt(object target, string member) =>
        Convert.ToInt32(ReadRequired(target, member), CultureInfo.InvariantCulture);

    private static long ReadLongFirst(object target, params string[] members) =>
        Convert.ToInt64(ReadFirst(target, members) ?? throw new MissingMemberException(target.GetType().FullName, string.Join("/", members)), CultureInfo.InvariantCulture);

    private static object ReadRequired(object target, string member) =>
        ReadOptional(target, member) ?? throw new MissingMemberException(target.GetType().FullName, member);

    private static object? ReadFirst(object target, params string[] members)
    {
        foreach (string member in members)
        {
            object? value = ReadOptional(target, member);
            if (value != null) return value;
        }
        return null;
    }

    private static object? ReadOptional(object target, string member)
    {
        Type type = target.GetType();
        PropertyInfo? property = type.GetProperty(member, Flags);
        if (property != null && property.GetIndexParameters().Length == 0)
            return property.GetValue(target);
        FieldInfo? field = type.GetField(member, Flags);
        return field?.GetValue(target);
    }

    private static IEnumerable<object?> Enumerate(object value)
    {
        if (value is not IEnumerable enumerable)
            throw new InvalidOperationException("xTile member is not enumerable: " + value.GetType().FullName);
        foreach (object? item in enumerable)
            yield return item;
    }

    private static string Escape(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("|", "\\|", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);
}

internal static class WorldSaveRuntimeCoverageAudit
{
    private static readonly HashSet<string> TrustedAssemblies = new HashSet<string>(StringComparer.Ordinal)
    {
        "mscorlib", "netstandard", "System", "StardewValley", "StardewValley.GameData",
        "MonoGame.Framework", "xTile", "BmFont", "Lidgren.Network",
    };

    public static IReadOnlyList<string> Scan(IEnumerable<GameLocation> locations)
    {
        var findings = new List<string>();
        var visited = new HashSet<GameLocation>(ReferenceEqualityComparer.Instance);
        var netFieldsContext = new NetFieldsAuditContext();
        foreach (GameLocation location in locations)
            AuditLocation(location, findings, visited, netFieldsContext);

        NetWorldState worldState = Game1.netWorldState?.Value
            ?? throw new InvalidOperationException("Game1.netWorldState.Value is missing");
        Check(findings, "netWorldState", worldState, netFieldsContext);
        Check(findings, "Game1.bannedUsers", Game1.bannedUsers, netFieldsContext);
        Check(findings, "Game1.options", Game1.options, netFieldsContext);
        Check(findings, "Game1.splitscreenOptions", Game1.splitscreenOptions, netFieldsContext);
        Check(findings, "Game1.CustomData", Game1.CustomData, netFieldsContext);
        Check(findings, "Game1.worldStateIDs", Game1.worldStateIDs, netFieldsContext);
        Check(findings, "MineShaft.permanentMineChanges", MineShaft.permanentMineChanges, netFieldsContext);
        Check(findings, "Game1.dishOfTheDay", Game1.dishOfTheDay, netFieldsContext);
        Check(findings, "Game1.weddingToday", Game1.weddingToday, netFieldsContext);

        Farm? farm = Game1.getFarm();
        if (farm != null)
        {
            string farmName = SafeLocationName(farm);
            foreach (FarmAnimal animal in farm.getAllFarmAnimals())
                Check(findings, farmName + ".farmAnimals", animal, netFieldsContext);
        }

        var auditedFarmers = new HashSet<Farmer>(ReferenceEqualityComparer.Instance);
        foreach (Farmer farmer in Game1.getAllFarmers())
        {
            if (auditedFarmers.Add(farmer))
                AuditFarmer(findings, farmer, "farmer[" + SafeFarmerName(farmer) + "]", netFieldsContext);
        }

        // SaveGame.farmhands is sourced from farmhandData.Values, which can include
        // disconnected farmhands not returned by Game1.getAllFarmers(). Audit that exact
        // serialization source so offline farmhand payloads are never silently skipped.
        foreach (Farmer? farmhand in worldState.farmhandData.Values)
        {
            if (farmhand == null)
            {
                findings.Add("netWorldState.farmhandData contains a null Farmer reference");
                continue;
            }
            if (auditedFarmers.Add(farmhand))
                AuditFarmer(findings, farmhand, "farmhandData[" + SafeFarmerName(farmhand) + "]", netFieldsContext);
        }

        FarmerTeam? team = Game1.player?.team;
        if (team != null)
        {
            Check(findings, "team", team, netFieldsContext);
            foreach (var pair in team.globalInventories.FieldDict)
            {
                Inventory inventory = pair.Value?.Value
                    ?? throw new InvalidOperationException("team.globalInventories contains a null Inventory reference");
                CheckItems(findings, "team.globalInventories[" + pair.Key + "]", inventory, context: netFieldsContext);
            }
            CheckItems(findings, "team.returnedDonations", team.returnedDonations, context: netFieldsContext);
            CheckItems(findings, "team.grangeDisplay", team.grangeDisplay, context: netFieldsContext);
            CheckItems(findings, "team.luauIngredients", team.luauIngredients, context: netFieldsContext);
            // These public serialized status/leaderboard members are not assumed to be
            // reachable through FarmerTeam.NetFields; audit their runtime types explicitly.
            Check(findings, "team.junimoKartScores", team.junimoKartScores, netFieldsContext);
            Check(findings, "team.sleepStatus", team.sleepStatus, netFieldsContext);
            Check(findings, "team.endOfNightStatus", team.endOfNightStatus, netFieldsContext);
            Check(findings, "team.festivalScoreStatus", team.festivalScoreStatus, netFieldsContext);
            Check(findings, "team.junimoKartStatus", team.junimoKartStatus, netFieldsContext);
            foreach (StardewValley.MovieInvitation invitation in team.movieInvitations)
            {
                Check(findings, "team.movieInvitations", invitation, netFieldsContext);
                Check(findings, "team.movieInvitations.farmer", invitation.farmer, netFieldsContext);
                Check(findings, "team.movieInvitations.invitedNPC", invitation.invitedNPC, netFieldsContext);
            }
            foreach (Farmer sleepingFarmer in team.announcedSleepingFarmers)
                Check(findings, "team.announcedSleepingFarmers", sleepingFarmer, netFieldsContext);
            Check(findings, "team.synchronizedShopStock", team.synchronizedShopStock, netFieldsContext);
            foreach (SpecialOrder order in team.specialOrders)
            {
                Check(findings, "team.specialOrders", order, netFieldsContext);
                CheckOrderContents(findings, order, "team.specialOrders", netFieldsContext);
            }
            foreach (SpecialOrder order in team.availableSpecialOrders)
            {
                Check(findings, "team.availableSpecialOrders", order, netFieldsContext);
                CheckOrderContents(findings, order, "team.availableSpecialOrders", netFieldsContext);
            }

            // completedSpecialOrders is a serialized list of order-type identifiers
            // (strings), not SpecialOrder instances. Validate entries without treating them
            // as object graphs or silently accepting null identifiers.
            foreach (string? completedOrderType in team.completedSpecialOrders)
            {
                if (completedOrderType == null)
                    findings.Add("team.completedSpecialOrders contains a null order-type identifier");
            }

            // SaveGame.farmerFriendships is built from this dictionary. Audit the exact values
            // that the adapter will serialize so unknown subclasses or unreadable entries fail
            // closed before XML capture.
            Dictionary<FarmerPair, NetRef<Friendship>> friendshipData = team.friendshipData?.FieldDict
                ?? throw new InvalidOperationException("team.friendshipData or its FieldDict is null");
            foreach (var pair in friendshipData)
            {
                Friendship friendship = pair.Value?.Value
                    ?? throw new InvalidOperationException("team.friendshipData contains a null friendship reference");
                Check(findings, "team.friendshipData[" + pair.Key + "]", friendship, netFieldsContext);
            }
        }

        if (farm != null && Game1.player != null)
            CheckItems(findings, "farm.shippingBin", farm.getShippingBin(Game1.player), context: netFieldsContext);

        return findings;
    }

    public static List<GameLocation> EnumerateVanillaLocations()
    {
        // Vanilla SaveGame.getSaveEnumerator constructs SaveGame.locations from Game1.locations.
        // Preserve that exact list (minus generated floors reserved for Dungeon Engine).
        var result = new List<GameLocation>();
        var seen = new HashSet<GameLocation>(ReferenceEqualityComparer.Instance);
        foreach (GameLocation location in Game1.locations)
        {
            if (location == null)
                throw new InvalidOperationException("Game1.locations contains a null entry");
            if (IsGeneratedFloor(location))
                continue;
            if (!seen.Add(location))
                throw new InvalidOperationException("Game1.locations contains the same location instance more than once: " + SafeLocationName(location));
            result.Add(location);
        }
        return result;
    }

    public static List<GameLocation> EnumerateSerializedLocationGraph(IEnumerable<GameLocation> vanillaLocations)
    {
        var result = new List<GameLocation>();
        var visited = new HashSet<GameLocation>(ReferenceEqualityComparer.Instance);
        foreach (GameLocation location in vanillaLocations)
            AddSerializedLocation(location, result, visited);
        return result;
    }

    private static void AddSerializedLocation(GameLocation location, List<GameLocation> result, HashSet<GameLocation> visited)
    {
        if (location == null || IsGeneratedFloor(location) || !visited.Add(location))
            return;
        result.Add(location);
        if (location.buildings == null)
            return;
        foreach (Building building in location.buildings)
        {
            GameLocation? indoors = building.indoors?.Value;
            if (indoors != null)
                AddSerializedLocation(indoors, result, visited);
        }
    }

    private static bool IsGeneratedFloor(GameLocation location)
    {
        if (location is MineShaft mine && MineShaft.IsGeneratedLevel(mine.NameOrUniqueName))
            return true;
        if (location is VolcanoDungeon volcano && VolcanoDungeon.IsGeneratedLevel(volcano.NameOrUniqueName))
            return true;
        return false;
    }

    private static void AuditFarmer(List<string> findings, Farmer farmer, string prefix,
        NetFieldsAuditContext netFieldsContext)
    {
        Check(findings, prefix, farmer, netFieldsContext);
        // These getter-only public serialized references are audited explicitly as well.
        Check(findings, prefix + ".stats", farmer.stats, netFieldsContext);
        CheckItems(findings, prefix + ".Items", farmer.Items, context: netFieldsContext);
        CheckItems(findings, prefix + ".trinketItems", farmer.trinketItems, context: netFieldsContext);
        CheckItems(findings, prefix + ".itemsLostLastDeath", farmer.itemsLostLastDeath, context: netFieldsContext);
        foreach (StardewValley.Quests.Quest quest in farmer.questLog)
            Check(findings, prefix + ".questLog", quest, netFieldsContext);
        Check(findings, prefix + ".hat", farmer.hat?.Value, netFieldsContext);
        Check(findings, prefix + ".boots", farmer.boots?.Value, netFieldsContext);
        Check(findings, prefix + ".leftRing", farmer.leftRing?.Value, netFieldsContext);
        Check(findings, prefix + ".rightRing", farmer.rightRing?.Value, netFieldsContext);
        Check(findings, prefix + ".shirtItem", farmer.shirtItem?.Value, netFieldsContext);
        Check(findings, prefix + ".pantsItem", farmer.pantsItem?.Value, netFieldsContext);
        Check(findings, prefix + ".toolBeingUpgraded", farmer.toolBeingUpgraded?.Value, netFieldsContext);
        Check(findings, prefix + ".recoveredItem", farmer.recoveredItem, netFieldsContext);
        Check(findings, prefix + ".cursorSlotItem", farmer.CursorSlotItem, netFieldsContext);
    }

    private static void AuditLocation(GameLocation location, List<string> findings, HashSet<GameLocation> visited, NetFieldsAuditContext netFieldsContext)
    {
        if (location == null || !visited.Add(location))
            return;
        string name = SafeLocationName(location);
        Check(findings, "locations", location, netFieldsContext);

        if (location.characters != null)
        {
            foreach (NPC npc in location.characters)
            {
                Check(findings, name + ".characters", npc, netFieldsContext);
                Check(findings, name + ".characters.DirectionsToNewLocation", npc.DirectionsToNewLocation, netFieldsContext);
            }
        }

        if (location.objects != null)
        {
            foreach (var pair in location.objects.Pairs)
            {
                string slot = name + ".objects[" + pair.Key.X + "," + pair.Key.Y + "]";
                Check(findings, slot, pair.Value, netFieldsContext);
                CheckPlacedObjectContents(findings, slot, pair.Value, context: netFieldsContext);
            }
        }

        if (location.terrainFeatures != null)
        {
            foreach (var pair in location.terrainFeatures.Pairs)
            {
                string slot = name + ".terrainFeatures[" + pair.Key.X + "," + pair.Key.Y + "]";
                Check(findings, slot, pair.Value, netFieldsContext);
                if (pair.Value is StardewValley.TerrainFeatures.HoeDirt dirt)
                    Check(findings, slot + ".crop", dirt.crop, netFieldsContext);
            }
        }

        if (location.animals != null)
        {
            foreach (var pair in location.animals.Pairs)
            {
                FarmAnimal animal = pair.Value
                    ?? throw new InvalidOperationException(name + ".animals contains a null FarmAnimal");
                Check(findings, name + ".animals", animal, netFieldsContext);
            }
        }

        if (location.largeTerrainFeatures != null)
            foreach (LargeTerrainFeature feature in location.largeTerrainFeatures)
                Check(findings, name + ".largeTerrainFeatures", feature, netFieldsContext);

        if (location.resourceClumps != null)
            foreach (ResourceClump clump in location.resourceClumps)
                Check(findings, name + ".resourceClumps", clump, netFieldsContext);

        if (location.furniture != null)
        {
            foreach (Furniture furniture in location.furniture)
            {
                Check(findings, name + ".furniture", furniture, netFieldsContext);
                if (furniture is StorageFurniture storage)
                    CheckItems(findings, name + ".furniture.storage", storage.heldItems, context: netFieldsContext);
            }
        }

        if (location is StardewValley.Locations.FarmHouse farmhouse)
        {
            CheckPlacedObjectContents(findings, name + ".fridge", farmhouse.fridge?.Value, context: netFieldsContext);
            Check(findings, name + ".floor", farmhouse.floor, netFieldsContext);
            Check(findings, name + ".wallPaper", farmhouse.wallPaper, netFieldsContext);
            if (farmhouse.cellarWarps != null)
                foreach (Warp warp in farmhouse.cellarWarps)
                    Check(findings, name + ".cellarWarps", warp, netFieldsContext);
        }

        if (location.buildings != null)
        {
            foreach (Building building in location.buildings)
            {
                Check(findings, name + ".buildings", building, netFieldsContext);
                if (building.buildingChests != null)
                {
                    foreach (Chest chest in building.buildingChests)
                        CheckPlacedObjectContents(findings, name + ".buildingChests", chest, context: netFieldsContext);
                }
            }
        }
    }

    private static void CheckPlacedObjectContents(List<string> findings, string slot, StardewValley.Object? obj, HashSet<StardewValley.Object>? visited = null, NetFieldsAuditContext? context = null)
    {
        if (obj == null)
            return;
        visited ??= new HashSet<StardewValley.Object>(ReferenceEqualityComparer.Instance);
        if (!visited.Add(obj))
            return;
        Check(findings, slot, obj, context);

        if (obj is Chest chest)
        {
            CheckItems(findings, slot + ".chest.Items", chest.Items, visited, context);
            Check(findings, slot + ".chest.lastInputItem", chest.lastInputItem?.Value, context);
            if (chest.separateWalletItems != null)
            {
                foreach (var pair in chest.separateWalletItems.Pairs)
                {
                    Inventory inventory = pair.Value
                        ?? throw new InvalidOperationException(slot + ".separateWalletItems contains a null Inventory");
                    CheckItems(findings, slot + ".separateWalletItems[" + pair.Key + "]", inventory, visited, context);
                }
            }
        }
        if (obj is StorageFurniture storage)
        {
            CheckItems(findings, slot + ".storageFurniture.heldItems", storage.heldItems, visited, context);
            Check(findings, slot + ".storageFurniture.lastInputItem", storage.lastInputItem?.Value, context);
        }

        StardewValley.Object? held = obj.heldObject?.Value;
        if (held != null)
            CheckPlacedObjectContents(findings, slot + ".heldObject", held, visited, context);
    }

    private static void CheckOrderContents(List<string> findings, SpecialOrder order, string prefix, NetFieldsAuditContext? context = null)
    {
        if (order == null)
            return;
        CheckItems(findings, prefix + ".donatedItems", order.donatedItems, context: context);
        if (order.objectives != null)
            foreach (var objective in order.objectives)
                Check(findings, prefix + ".objectives", objective, context);
        if (order.rewards != null)
            foreach (var reward in order.rewards)
                Check(findings, prefix + ".rewards", reward, context);
    }

    private static void CheckItems(List<string> findings, string slot, IEnumerable? items, HashSet<StardewValley.Object>? visited = null, NetFieldsAuditContext? context = null)
    {
        if (items == null)
            return;
        visited ??= new HashSet<StardewValley.Object>(ReferenceEqualityComparer.Instance);
        foreach (object? item in items)
        {
            Check(findings, slot, item, context);
            if (item is StardewValley.Object placedObject)
                CheckPlacedObjectContents(findings, slot + ".object", placedObject, visited, context);
        }
    }

    private sealed class NetFieldsAuditContext
    {
        public readonly HashSet<object> Visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        public int Nodes;
        public bool LimitReported;
    }

    private const int MaxNetFieldsAuditNodes = 100000;
    private const int MaxNetFieldsAuditDepth = 64;
    private static readonly BindingFlags NetFieldsAuditFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static void Check(List<string> findings, string slot, object? value, NetFieldsAuditContext? context = null)
    {
        if (value == null)
            return;
        if (context != null)
        {
            AuditNetFieldsGraph(findings, slot, value, context, 0);
            return;
        }
        CheckAssembly(findings, slot, value);
    }

    private static void CheckAssembly(List<string> findings, string slot, object value)
    {
        string assembly = value.GetType().Assembly.GetName().Name ?? string.Empty;
        if (!IsTrustedAssembly(assembly))
            findings.Add(slot + " -> " + (value.GetType().FullName ?? value.GetType().Name) + " [" + assembly + "]");
    }

    private static void AuditNetFieldsGraph(List<string> findings, string slot, object? value, NetFieldsAuditContext context, int depth)
    {
        if (value == null)
            return;
        Type type = value.GetType();
        if (value is string || type.IsPrimitive || type.IsEnum || type == typeof(decimal) || type == typeof(DateTime) || type == typeof(Guid))
            return;
        if (depth > MaxNetFieldsAuditDepth)
        {
            ReportNetFieldsLimit(findings, slot, context, "depth");
            return;
        }
        if (!context.Visited.Add(value))
            return;
        if (++context.Nodes > MaxNetFieldsAuditNodes)
        {
            ReportNetFieldsLimit(findings, slot, context, "node");
            return;
        }

        CheckAssembly(findings, slot, value);
        string assembly = type.Assembly.GetName().Name ?? string.Empty;
        if (!IsTrustedAssembly(assembly))
            return;

        if (value is NetFields netFields)
        {
            FieldInfo? fieldsField = typeof(NetFields).GetField("fields", NetFieldsAuditFlags);
            if (fieldsField == null)
            {
                findings.Add(slot + " -> NetFields private fields collection is unavailable");
                return;
            }
            object? fieldsValue = fieldsField.GetValue(netFields);
            if (fieldsValue is not IEnumerable fields)
            {
                findings.Add(slot + " -> NetFields fields collection is null or not enumerable");
                return;
            }
            try
            {
                foreach (object? field in fields)
                    AuditNetFieldsGraph(findings, slot + ".NetFields", field, context, depth + 1);
            }
            catch (Exception ex)
            {
                findings.Add(slot + " -> NetFields enumeration failed: " + ex.GetType().Name);
            }
            return;
        }

        if (IsPairType(type))
        {
            try
            {
                object? pairValue = ReadPairValue(value, type);
                if (pairValue == null)
                    findings.Add(slot + " -> serialized dictionary pair has no readable Value member");
                else
                    AuditNetFieldsGraph(findings, slot + ".Value", pairValue, context, depth + 1);
            }
            catch (Exception ex)
            {
                findings.Add(slot + " -> serialized dictionary pair read failed: " + ex.GetType().Name);
            }
            return;
        }

        if (value is IEnumerable enumerable)
        {
            try
            {
                foreach (object? item in enumerable)
                    AuditNetFieldsGraph(findings, slot + "[]", item, context, depth + 1);
            }
            catch (Exception ex)
            {
                findings.Add(slot + " -> NetFields collection enumeration failed: " + ex.GetType().Name);
            }
        }

        if (string.Equals(type.Namespace, "Netcode", StringComparison.Ordinal))
        {
            PropertyInfo? valueProperty = type.GetProperty("Value", NetFieldsAuditFlags);
            if (valueProperty != null && valueProperty.GetIndexParameters().Length == 0)
            {
                try
                {
                    AuditNetFieldsGraph(findings, slot + ".Value", valueProperty.GetValue(value), context, depth + 1);
                }
                catch (Exception ex)
                {
                    findings.Add(slot + " -> NetField Value read failed: " + ex.GetType().Name);
                }
            }
            return;
        }

        PropertyInfo? netFieldsProperty = type.GetProperty("NetFields", NetFieldsAuditFlags);
        if (netFieldsProperty != null && netFieldsProperty.GetIndexParameters().Length == 0
            && !netFieldsProperty.IsDefined(typeof(XmlIgnoreAttribute), inherit: true))
        {
            try
            {
                AuditNetFieldsGraph(findings, slot + ".NetFields", netFieldsProperty.GetValue(value), context, depth + 1);
            }
            catch (Exception ex)
            {
                findings.Add(slot + " -> NetFields property read failed: " + ex.GetType().Name);
            }
        }

        if (assembly == "StardewValley" || assembly == "StardewValley.GameData")
            AuditPublicSerializedMembers(findings, slot, value, context, depth);
    }

    private static void AuditPublicSerializedMembers(List<string> findings, string slot,
        object value, NetFieldsAuditContext context, int depth)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public;
        Type type = value.GetType();
        foreach (FieldInfo field in type.GetFields(flags))
        {
            if (field.IsStatic || field.IsDefined(typeof(XmlIgnoreAttribute), inherit: true)
                || field.IsDefined(typeof(NonSerializedAttribute), inherit: true)
                || IsSimpleAuditValue(field.FieldType))
                continue;
            try
            {
                AuditNetFieldsGraph(findings, slot + "." + field.Name, field.GetValue(value), context, depth + 1);
            }
            catch (Exception ex)
            {
                findings.Add(slot + "." + field.Name + " -> serialized field read failed: " + ex.GetType().Name);
            }
        }

        foreach (PropertyInfo property in type.GetProperties(flags))
        {
            MethodInfo? getter = property.GetMethod;
            bool collection = property.PropertyType != typeof(string)
                && typeof(IEnumerable).IsAssignableFrom(property.PropertyType);
            if (property.GetIndexParameters().Length != 0 || getter == null || !getter.IsPublic || getter.IsStatic
                || property.IsDefined(typeof(XmlIgnoreAttribute), inherit: true)
                || (!collection && property.SetMethod?.IsPublic != true)
                || IsSimpleAuditValue(property.PropertyType))
                continue;
            try
            {
                AuditNetFieldsGraph(findings, slot + "." + property.Name, property.GetValue(value), context, depth + 1);
            }
            catch (Exception ex)
            {
                findings.Add(slot + "." + property.Name + " -> serialized property read failed: " + ex.GetType().Name);
            }
        }
    }

    private static bool IsSimpleAuditValue(Type type) =>
        type == typeof(string) || type.IsPrimitive || type.IsEnum || type == typeof(decimal)
        || type == typeof(DateTime) || type == typeof(Guid);

    private static bool IsPairType(Type type) =>
        type == typeof(DictionaryEntry)
        || type.Name.StartsWith("KeyValuePair", StringComparison.Ordinal)
        || type.Name.StartsWith("Pair", StringComparison.Ordinal);

    private static object? ReadPairValue(object pair, Type type)
    {
        PropertyInfo? property = type.GetProperty("Value", NetFieldsAuditFlags);
        if (property != null && property.GetIndexParameters().Length == 0)
            return property.GetValue(pair);
        FieldInfo? field = type.GetField("Value", NetFieldsAuditFlags)
            ?? type.GetField("value", NetFieldsAuditFlags)
            ?? type.GetField("Item2", NetFieldsAuditFlags)
            ?? type.GetField("item2", NetFieldsAuditFlags);
        return field?.GetValue(pair);
    }

    private static void ReportNetFieldsLimit(List<string> findings, string slot, NetFieldsAuditContext context, string kind)
    {
        if (context.LimitReported)
            return;
        context.LimitReported = true;
        findings.Add(slot + " -> NetFields graph " + kind + " limit exceeded; snapshot rejected");
    }

    private static bool IsTrustedAssembly(string name) =>
        TrustedAssemblies.Contains(name) || name.StartsWith("System.", StringComparison.Ordinal);

    private static string SafeLocationName(GameLocation location)
    {
        try { return location.NameOrUniqueName ?? location.Name ?? "location"; }
        catch { return "location"; }
    }

    private static string SafeFarmerName(Farmer farmer)
    {
        try { return farmer.Name ?? "farmer"; }
        catch { return "farmer"; }
    }
}
