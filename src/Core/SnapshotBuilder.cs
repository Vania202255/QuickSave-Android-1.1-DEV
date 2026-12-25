using System;
using System.Collections.Generic;
using QuickSave.API;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Xml;
using Netcode;
using StardewValley;
using StardewValley.GameData;
using StardewValley.GameData.Characters;
using StardewValley.GameData.Locations;
using StardewValley.Inventories;
using StardewValley.Locations;
using StardewValley.Network;
using StardewValley.Menus;
using StardewValley.SaveSerialization;
using StardewValley.SpecialOrders;
using StardewValley.Util;

namespace QuickSave.Core;

internal sealed class SnapshotPayload
{
    public byte[] DataBytes { get; set; } = Array.Empty<byte>();

    public byte[] InfoBytes { get; set; } = Array.Empty<byte>();

    public byte[] DynamicLocationsBytes { get; set; } = Array.Empty<byte>();

    public GenerationSummary Summary { get; set; } = new GenerationSummary();
}

/// <summary>
/// Builds a vanilla-format save snapshot (<c>&lt;SaveGame&gt;</c> + <c>&lt;Farmer&gt;</c>)
/// from the live world without mutating game state outside the few player fields that are
/// set temporarily and restored in a <c>finally</c> block.
///
/// The field mapping was originally derived from the 1.6.15.2 Android reference assembly's
/// <c>SaveGame.getSaveEnumerator()</c>; this development branch must be compiled and rechecked
/// against the exact 1.6.15.3 Android assemblies before release. Differences from a vanilla save:
///   - <c>GameLocation.cleanupBeforeSave()</c> is NOT called (it would remove live Junimos,
///     WitchHut NPCs and tents); the snapshot simply captures them as they are.
///   - Empty team global inventories are filtered only in the snapshot copy (vanilla
///     removes them from the live team first).
///   - Farm Type Manager objects are extracted by the caller before serialization.
/// </summary>
internal static class SnapshotBuilder
{
    public static SnapshotPayload Build(bool verifyRoundTrip, bool diagnostics, QuickSaveApi? api = null)
    {
        DungeonCaptureTrace? trace = api == null ? null : new DungeonCaptureTrace(api);
        trace?.Emit("SNAPSHOT_BUILD_BEGIN", floorName: Game1.currentLocation?.NameOrUniqueName, outcome: "STARTED");
        Farmer player = Game1.player ?? throw new InvalidOperationException("live player is missing");
        FarmerTeam team = player.team ?? throw new InvalidOperationException("live farmer team is missing");

        int previousSaveTime = player.saveTime;
        string? previousGameVersion = player.gameVersion;
        string? previousGameVersionLabel = player.gameVersionLabel;

        try
        {
            player.gameVersion = Game1.version;
            player.gameVersionLabel = Game1.versionLabel;
            player.saveTime = (int)(DateTime.UtcNow - new DateTime(2012, 6, 22)).TotalMinutes;

            List<GameLocation> liveLocations = DynamicLocationSnapshot.BuildLiveLocations();
            List<GameLocation> serializedLocations = DynamicLocationSnapshot.BuildVanillaSaveLocations();
            trace?.Emit("LOCATION_SCOPE_CAPTURED", floorName: Game1.currentLocation?.NameOrUniqueName, outcome: "SUCCESS",
                entityCount: liveLocations.Count, reason: "Generated-floor DTO is current-only; ordinary world remains in vanilla SaveGame graph. vanillaLocations=" + serializedLocations.Count);
            trace?.Emit("DUNGEON_AUDIT_BEGIN", floorName: Game1.currentLocation?.NameOrUniqueName, outcome: "STARTED");
            List<DungeonLocationState> dungeonState = DungeonLocationState.Capture(liveLocations);
            trace?.Emit("DUNGEON_AUDIT_COMPLETE", floorName: Game1.currentLocation?.NameOrUniqueName, outcome: "SUCCESS", entityCount: dungeonState.Count);
            foreach (DungeonLocationState state in dungeonState)
            {
                ModLog.Info("Dungeon audit captured (read-only): " + state.LocationName + " type=" + state.RuntimeType
                    + ", level=" + state.Level + ", mapPath=" + state.MapPath
                    + ", collections=[" + string.Join(",", state.Counts.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Key + "=" + pair.Value.ToString(CultureInfo.InvariantCulture)))
                    + "], fingerprint=" + state.Digest + ".");
            }
            string[] dynamicMineNames = liveLocations.OfType<MineShaft>()
                .Where(location => MineShaft.IsGeneratedLevel(location.NameOrUniqueName))
                .Select(location => location.NameOrUniqueName)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            string[] dynamicVolcanoNames = liveLocations.OfType<VolcanoDungeon>()
                .Where(location => VolcanoDungeon.IsGeneratedLevel(location.NameOrUniqueName))
                .Select(location => location.NameOrUniqueName)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            int dynamicMineCount = dynamicMineNames.Length;
            int dynamicVolcanoCount = dynamicVolcanoNames.Length;
            trace?.Emit("DUNGEON_SIDECAR_BEGIN", floorName: Game1.currentLocation?.NameOrUniqueName, outcome: "STARTED", entityCount: dynamicMineCount + dynamicVolcanoCount);
            byte[] dynamicLocationsBytes = DynamicLocationSnapshot.SerializeSidecar(liveLocations, trace);
            trace?.Emit("DUNGEON_SIDECAR_RESULT", floorName: Game1.currentLocation?.NameOrUniqueName,
                outcome: dynamicLocationsBytes.Length > 0 ? "SUCCESS" : "NOT_APPLICABLE", payloadFormat: "json",
                payloadLength: dynamicLocationsBytes.Length, payloadSha256: dynamicLocationsBytes.Length > 0 ? DungeonCaptureTrace.Sha256(dynamicLocationsBytes) : string.Empty);
            SaveGame snapshot = BuildSaveGame(team, serializedLocations);
            trace?.Emit("VANILLA_XML_SERIALIZATION_BEGIN", floorName: Game1.currentLocation?.NameOrUniqueName, outcome: "STARTED");
            byte[] dataBytes = Serialize(snapshot);
            trace?.Emit("VANILLA_XML_SERIALIZATION_COMPLETE", floorName: Game1.currentLocation?.NameOrUniqueName, outcome: "SUCCESS",
                payloadFormat: "xml", payloadLength: dataBytes.Length, payloadSha256: DungeonCaptureTrace.Sha256(dataBytes));
            byte[] infoBytes = Serialize(player);
            trace?.Emit("SAVE_INFO_XML_SERIALIZATION_COMPLETE", floorName: Game1.currentLocation?.NameOrUniqueName, outcome: "SUCCESS",
                payloadFormat: "xml", payloadLength: infoBytes.Length, payloadSha256: DungeonCaptureTrace.Sha256(infoBytes));
            trace?.Emit("XML_ROOT_VALIDATION_BEGIN", floorName: Game1.currentLocation?.NameOrUniqueName, outcome: "STARTED");
            XmlProbeResult dataProbe = XmlRootProbe.Probe(dataBytes);
            if (!dataProbe.Ok || dataProbe.RootName != GenerationFiles.DataRootName)
            {
                throw new InvalidOperationException("serialized save data failed the XML check: " + (dataProbe.Ok ? "root is " + dataProbe.RootName : dataProbe.Error));
            }

            XmlProbeResult infoProbe = XmlRootProbe.Probe(infoBytes);
            if (!infoProbe.Ok || infoProbe.RootName != GenerationFiles.InfoRootName)
            {
                throw new InvalidOperationException("serialized SaveGameInfo failed the XML check: " + (infoProbe.Ok ? "root is " + infoProbe.RootName : infoProbe.Error));
            }

            trace?.Emit("XML_ROOT_VALIDATION_COMPLETE", floorName: Game1.currentLocation?.NameOrUniqueName, outcome: "SUCCESS",
                reason: "SaveGame root=" + dataProbe.RootName + "; SaveGameInfo root=" + infoProbe.RootName);

            // Generated MineShaft/VolcanoDungeon instances are the highest-risk part of
            // mid-day snapshots. Their isolated world-graph deserialization needs vanilla
            // map/tilesheet initialization, so VerifyRoundTrip performs XML + farmer checks
            // and explicitly reports a partial verification for those snapshots.
            bool hasGeneratedLocations = dynamicMineCount > 0 || dynamicVolcanoCount > 0;
            bool verifyThisSnapshot = verifyRoundTrip || hasGeneratedLocations;
            if (verifyThisSnapshot)
            {
                trace?.Emit("ROUNDTRIP_VALIDATION_BEGIN", floorName: Game1.currentLocation?.NameOrUniqueName, outcome: "STARTED");
                try
                {
                    VerifyRoundTrip(dataBytes, infoBytes, dataProbe, infoProbe, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<DungeonLocationState>());
                    trace?.Emit("ROUNDTRIP_VALIDATION_COMPLETE", floorName: Game1.currentLocation?.NameOrUniqueName,
                        outcome: hasGeneratedLocations ? "PARTIAL" : "SUCCESS",
                        reason: hasGeneratedLocations ? "PARTIAL_XML_AND_FARMER_ONLY" : "FULL_WORLD_GRAPH_VERIFIED");
                }
                catch (Exception ex)
                {
                    trace?.Emit("ROUNDTRIP_VALIDATION_FAILED", floorName: Game1.currentLocation?.NameOrUniqueName, outcome: "FAILED",
                        reason: ex.GetType().Name + ": " + ex.Message);
                    throw;
                }
                ModLog.Info("Snapshot validation status="
                    + (hasGeneratedLocations ? "PARTIAL_XML_AND_FARMER_ONLY" : "FULL_WORLD_GRAPH_VERIFIED")
                    + " (reason=" + (hasGeneratedLocations ? "generated dynamic locations" : "config")
                    + ", mineLevels=" + dynamicMineCount.ToString(CultureInfo.InvariantCulture)
                    + ", volcanoLevels=" + dynamicVolcanoCount.ToString(CultureInfo.InvariantCulture) + ").");
            }

            trace?.Emit("SNAPSHOT_BUILD_COMPLETE", floorName: Game1.currentLocation?.NameOrUniqueName, outcome: "SUCCESS",
                payloadFormat: "xml+json", payloadLength: dataBytes.Length + infoBytes.Length + dynamicLocationsBytes.Length,
                payloadSha256: DungeonCaptureTrace.Sha256(dataBytes) + ";" + DungeonCaptureTrace.Sha256(infoBytes) + ";" + (dynamicLocationsBytes.Length > 0 ? DungeonCaptureTrace.Sha256(dynamicLocationsBytes) : "none"),
                reason: "dataXml=" + dataBytes.Length + "; infoXml=" + infoBytes.Length + "; dungeonJson=" + dynamicLocationsBytes.Length);
            return new SnapshotPayload
            {
                DataBytes = dataBytes,
                InfoBytes = infoBytes,
                DynamicLocationsBytes = dynamicLocationsBytes,
                Summary = new GenerationSummary
                {
                    SaveName = SafeSaveName(),
                    FarmName = player.farmName?.Value ?? string.Empty,
                    PlayerName = player.Name ?? string.Empty,
                    Day = Game1.dayOfMonth,
                    Season = Game1.currentSeason ?? string.Empty,
                    Year = Game1.year,
                    GameVersion = Game1.version ?? string.Empty,
                    GameVersionLabel = Game1.versionLabel ?? string.Empty,
                    UniqueId = (long)Game1.uniqueIDForThisGame,
                    TimeOfDay = CaptureTimeOfDay(),
                    LocationName = CaptureLocationName(),
                    PlayerX = player.Position.X,
                    PlayerY = player.Position.Y,
                    FacingDirection = player.FacingDirection,
                    DynamicSerializationMode = DynamicLocationSnapshot.SerializationMode,
                    DynamicMineCount = dynamicMineCount,
                    DynamicVolcanoCount = dynamicVolcanoCount,
                    DynamicMineNames = dynamicMineNames,
                    DynamicVolcanoNames = dynamicVolcanoNames,
                    DungeonStateAudit = dungeonState.Select(state => state.ToAuditRecord()).ToArray(),
                    SnapshotValidationStatus = !verifyThisSnapshot
                        ? "NOT_REQUESTED"
                        : hasGeneratedLocations
                            ? "PARTIAL_XML_AND_FARMER_ONLY"
                            : "FULL_WORLD_GRAPH_VERIFIED",
                    DataProbe = dataProbe,
                    InfoProbe = infoProbe,
                },
            };
        }
        catch (Exception ex)
        {
            trace?.Emit("SNAPSHOT_BUILD_FAILED", floorName: Game1.currentLocation?.NameOrUniqueName, outcome: "FAILED",
                reason: ex.GetType().Name + ": " + ex.Message);
            throw;
        }
        finally
        {
            player.saveTime = previousSaveTime;
            player.gameVersion = previousGameVersion;
            player.gameVersionLabel = previousGameVersionLabel;
        }
    }

    private static int CaptureTimeOfDay()
    {
        int value = Game1.timeOfDay;
        if (value < 600 || value > 2600)
        {
            throw new InvalidOperationException("current in-game time is outside the supported range: " + value.ToString(CultureInfo.InvariantCulture));
        }

        return value;
    }

    private static string CaptureLocationName()
    {
        string? value = Game1.currentLocation?.NameOrUniqueName;
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException("current location name is unavailable; refusing to create a snapshot without runtime location state");
        }

        return value;
    }

    private static string SafeSaveName()
    {
        try
        {
            return Game1.GetSaveGameName(set_value: false) ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static SaveGame BuildSaveGame(FarmerTeam team, List<GameLocation> serializedLocations)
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
            weddingsToday = Game1.weddingsToday?.ToList() ?? new List<long>(),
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

    /// <summary>
    /// Vanilla removes empty inventories from the live team before serializing. QuickSave
    /// never mutates the live team; it omits empty entries from the snapshot array only.
    /// </summary>
    private static SaveablePair<string, Item[]>[] BuildGlobalInventories(FarmerTeam team)
    {
        var pairs = DictionarySaver<string, Item[]>.ArrayFrom(team.globalInventories.FieldDict, value => value.Value.ToArray());
        return pairs.Where(pair => pair.Value != null && pair.Value.Length > 0).ToArray();
    }

    private static SaveablePair<FarmerPair, Friendship>[] BuildFarmerFriendships(FarmerTeam team)
    {
        var source = team.friendshipData;
        Dictionary<FarmerPair, NetRef<Friendship>>? fieldDict = source?.FieldDict;
        if (source == null || fieldDict == null)
        {
            // Fail closed: a snapshot without the friendship table would silently lose relationships.
            throw new InvalidOperationException("team.friendshipData or its FieldDict is null; refusing to build an incomplete snapshot");
        }

        var clean = new Dictionary<FarmerPair, Friendship>();
        int skipped = 0;
        foreach (var pair in fieldDict)
        {
            if (pair.Value != null && pair.Value.Value != null)
            {
                clean[pair.Key] = pair.Value.Value;
            }
            else
            {
                skipped++;
            }
        }

        if (skipped > 0)
        {
            // Fail closed: dropping unreadable entries silently is not acceptable.
            throw new InvalidOperationException("farmerFriendships has " + skipped + " null entr(y/ies); refusing to drop friendship data");
        }

        return DictionarySaver<FarmerPair, Friendship>.ArrayFrom(clean);
    }

    /// <summary><c>FarmerTeam.allowChatCheats</c> and <c>hasDedicatedHost</c> are internal NetBool fields.</summary>
    private static bool ReadTeamNetBool(FarmerTeam team, string fieldName)
    {
        FieldInfo field = typeof(FarmerTeam).GetField(fieldName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("FarmerTeam." + fieldName + " was not found in this game build");
        object? netField = field.GetValue(team) ?? throw new InvalidOperationException("FarmerTeam." + fieldName + " is null");
        object? value = ReadNetFieldValue(netField);
        if (value is bool flag)
        {
            return flag;
        }

        throw new InvalidOperationException("FarmerTeam." + fieldName + " is not a readable NetBool");
    }

    /// <summary><c>StardewValley.Menus.TutorialManager</c> is internal, so its state is copied via reflection.</summary>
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
        {
            throw new InvalidOperationException("TutorialManager.getCompletedTutorialsList returned an unexpected value");
        }

        FieldInfo showField = managerType.GetField("showTheTutorials", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("TutorialManager.showTheTutorials was not found");
        if (showField.GetValue(manager) is not bool showTutorials)
        {
            throw new InvalidOperationException("TutorialManager.showTheTutorials is not readable");
        }

        FieldInfo shopsField = managerType.GetField("shopLocationsVisited", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("TutorialManager.shopLocationsVisited was not found");
        if (shopsField.GetValue(manager) is not List<TutorialShopLocation> shops)
        {
            throw new InvalidOperationException("TutorialManager.shopLocationsVisited is not readable");
        }

        snapshot.tutorialData = tutorialData;
        snapshot.showTutorials = showTutorials;
        snapshot.shopLocationsVisited = shops;
    }

    private static object? ReadNetFieldValue(object netField)
    {
        Type type = netField.GetType();
        PropertyInfo? property = type.GetProperty("Value", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (property != null)
        {
            return property.GetValue(netField);
        }

        FieldInfo? field = type.GetField("Value", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        return field?.GetValue(netField);
    }

    private static byte[] Serialize<T>(T value)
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

    /// <summary>
    /// Optional extra check: the freshly serialized XML must deserialize back into a
    /// SaveGame/Farmer with the same identity. Costs a full extra parse and object graph.
    /// </summary>
    private static void VerifyRoundTrip(byte[] dataBytes, byte[] infoBytes, XmlProbeResult dataProbe, XmlProbeResult infoProbe, string[] expectedMineNames, string[] expectedVolcanoNames, IReadOnlyList<DungeonLocationState> expectedDungeonState)
    {
        // Generated MineShaft instances may require a live map/tilesheet context while
        // their mapPath NetField is deserialized. The isolated SaveSerializer round-trip
        // used by QuickSave does not run the vanilla location/map initialization pipeline,
        // so probing a generated dungeon here can throw from RequireTileSheet even though
        // the original serialization succeeded. Keep the XML/root checks and farmer-info
        // round-trip, but don't deserialize the world graph in this unsupported context.
        // The live dungeon manifest was captured before serialization and remains available
        // for diagnostics; vanilla XML stays authoritative for actual restoration.
        if (expectedMineNames.Length > 0 || expectedVolcanoNames.Length > 0)
        {
            using (var infoStream = new MemoryStream(infoBytes, writable: false))
            {
                Farmer? infoFarmer = SaveSerializer.Deserialize<Farmer>(infoStream);
                if (infoFarmer == null || infoFarmer.Name != Game1.player.Name)
                    throw new InvalidOperationException("round-trip SaveGameInfo farmer name mismatch");
            }

            if (dataProbe.ElementCount == 0 || infoProbe.ElementCount == 0)
                throw new InvalidOperationException("round-trip XML probe was empty");

            ModLog.Warn("World graph round-trip skipped for generated dungeon snapshot: isolated deserialization lacks the vanilla MineShaft map/tilesheet initialization context. XML structure and farmer info were verified; live dungeon state was captured before serialization.");
            return;
        }

        // Match the vanilla SaveGame.Load lifecycle while probing the XML.
        // Stardew sets Game1.gameMode = 6 before deserializing a save; game callbacks
        // such as SandDuggy.OnWhackedChanged explicitly rely on that mode to avoid
        // touching runtime-only state (e.g. XmlIgnore holeLocations) during loading.
        // Running this probe in gameplay mode (3) invokes those callbacks against
        // incomplete deserialized objects and can produce false snapshot failures.
        byte previousGameMode = Game1.gameMode;
        SaveGame? world;
        Farmer? farmer;
        try
        {
            Game1.gameMode = (byte)6;
            using (var stream = new MemoryStream(dataBytes, writable: false))
            {
                world = SaveSerializer.Deserialize<SaveGame>(stream);
            }

            using (var stream = new MemoryStream(infoBytes, writable: false))
            {
                farmer = SaveSerializer.Deserialize<Farmer>(stream);
            }
        }
        finally
        {
            // The probe must never leave the live game in the vanilla loading mode.
            Game1.gameMode = previousGameMode;
        }

        if (world == null || farmer == null)
        {
            throw new InvalidOperationException("round-trip deserialization returned null");
        }

        if (world.uniqueIDForThisGame != Game1.uniqueIDForThisGame)
        {
            throw new InvalidOperationException("round-trip uniqueIDForThisGame mismatch");
        }

        if (world.dayOfMonth != Game1.dayOfMonth || world.year != Game1.year)
        {
            throw new InvalidOperationException("round-trip date mismatch");
        }

        if (world.player == null || world.locations == null || world.farmhands == null)
        {
            throw new InvalidOperationException("round-trip world is missing core members");
        }

        string[] actualMineNames = world.locations.OfType<MineShaft>()
            .Where(location => MineShaft.IsGeneratedLevel(location.NameOrUniqueName))
            .Select(location => location.NameOrUniqueName)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
        string[] actualVolcanoNames = world.locations.OfType<VolcanoDungeon>()
            .Where(location => VolcanoDungeon.IsGeneratedLevel(location.NameOrUniqueName))
            .Select(location => location.NameOrUniqueName)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        if (!actualMineNames.SequenceEqual(expectedMineNames.OrderBy(name => name, StringComparer.Ordinal), StringComparer.Ordinal))
        {
            throw new InvalidOperationException("round-trip dynamic mine level names mismatch: expected=["
                + string.Join(",", expectedMineNames) + "], actual=[" + string.Join(",", actualMineNames) + "]");
        }
        if (!actualVolcanoNames.SequenceEqual(expectedVolcanoNames.OrderBy(name => name, StringComparer.Ordinal), StringComparer.Ordinal))
        {
            throw new InvalidOperationException("round-trip dynamic volcano level names mismatch: expected=["
                + string.Join(",", expectedVolcanoNames) + "], actual=[" + string.Join(",", actualVolcanoNames) + "]");
        }

        List<DungeonLocationState> actualDungeonState = DungeonLocationState.Capture(world.locations);
        DungeonLocationState.Verify(expectedDungeonState, actualDungeonState);

        if (farmer.Name != Game1.player.Name)
        {
            throw new InvalidOperationException("round-trip SaveGameInfo farmer name mismatch");
        }

        if (dataProbe.ElementCount == 0 || infoProbe.ElementCount == 0)
        {
            throw new InvalidOperationException("round-trip XML probe was empty");
        }
    }
}
