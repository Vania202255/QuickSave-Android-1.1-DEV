using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml;
using Netcode;
using Microsoft.Xna.Framework;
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
        IReadOnlyList<WorldSaveLocationDescriptor> locationManifest = StardewWorldSaveLocationManifest.Capture(vanillaLocations);

        IReadOnlyList<string> findings = WorldSaveRuntimeCoverageAudit.Scan(vanillaLocations);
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
            throw new InvalidOperationException("team.friendshipData or its FieldDict is null; refusing to build an incomplete snapshot");

        var clean = new Dictionary<FarmerPair, Friendship>();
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
}

/// <summary>Reads the live identity/state after the host observes the normal vanilla SaveLoaded flow.</summary>
public static class StardewWorldSaveRuntimeStateReader
{
    public static WorldSaveRuntimeState ReadCurrent() =>
        new WorldSaveRuntimeState(ReadIdentity(), ReadMetadata(),
            StardewWorldSaveLocationManifest.Capture(WorldSaveRuntimeCoverageAudit.EnumerateVanillaLocations()));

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
        if (stagedSaveName.IndexOfAny(new[] { '/', '\\' }) >= 0
            || stagedSaveName.Contains("..", StringComparison.Ordinal))
            throw new ArgumentException("staged save name must be a single safe path segment", nameof(stagedSaveName));
        if (SaveGame.saveInProgress || SaveGame.IsProcessing)
            throw new InvalidOperationException("vanilla SaveGame loader is busy");
        SaveGame.Load(stagedSaveName, false, false);
    }
}

internal static class StardewWorldSaveLocationManifest
{
    public static IReadOnlyList<WorldSaveLocationDescriptor> Capture(IEnumerable<GameLocation> locations)
    {
        var result = new List<WorldSaveLocationDescriptor>();
        foreach (GameLocation location in locations)
        {
            string name = location.NameOrUniqueName ?? string.Empty;
            string runtimeType = location.GetType().FullName ?? location.GetType().Name;
            string mapPath = location.mapPath?.Value ?? string.Empty;
            result.Add(new WorldSaveLocationDescriptor(name, runtimeType, mapPath));
        }
        return result.OrderBy(location => location.Name, StringComparer.Ordinal).ToArray();
    }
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
        foreach (GameLocation location in locations)
            AuditLocation(location, findings, visited);

        Farm? farm = Game1.getFarm();
        if (farm != null)
        {
            string farmName = SafeLocationName(farm);
            foreach (FarmAnimal animal in farm.getAllFarmAnimals())
                Check(findings, farmName + ".farmAnimals", animal);
        }

        foreach (Farmer farmer in Game1.getAllFarmers())
        {
            string prefix = "farmer[" + SafeFarmerName(farmer) + "]";
            Check(findings, prefix, farmer);
            CheckItems(findings, prefix + ".Items", farmer.Items);
            CheckItems(findings, prefix + ".trinketItems", farmer.trinketItems);
            Check(findings, prefix + ".hat", farmer.hat?.Value);
            Check(findings, prefix + ".boots", farmer.boots?.Value);
            Check(findings, prefix + ".leftRing", farmer.leftRing?.Value);
            Check(findings, prefix + ".rightRing", farmer.rightRing?.Value);
            Check(findings, prefix + ".shirtItem", farmer.shirtItem?.Value);
            Check(findings, prefix + ".pantsItem", farmer.pantsItem?.Value);
            Check(findings, prefix + ".toolBeingUpgraded", farmer.toolBeingUpgraded?.Value);
            Check(findings, prefix + ".recoveredItem", farmer.recoveredItem);
            Check(findings, prefix + ".cursorSlotItem", farmer.CursorSlotItem);
        }

        FarmerTeam? team = Game1.player?.team;
        if (team != null)
        {
            foreach (var pair in team.globalInventories.FieldDict)
            {
                if (pair.Value?.Value != null)
                    CheckItems(findings, "team.globalInventories[" + pair.Key + "]", pair.Value.Value);
            }
            CheckItems(findings, "team.returnedDonations", team.returnedDonations);
            foreach (SpecialOrder order in team.specialOrders)
            {
                Check(findings, "team.specialOrders", order);
                CheckOrderContents(findings, order, "team.specialOrders");
            }
            foreach (SpecialOrder order in team.availableSpecialOrders)
            {
                Check(findings, "team.availableSpecialOrders", order);
                CheckOrderContents(findings, order, "team.availableSpecialOrders");
            }
        }

        if (farm != null && Game1.player != null)
            CheckItems(findings, "farm.shippingBin", farm.getShippingBin(Game1.player));

        return findings;
    }

    public static List<GameLocation> EnumerateVanillaLocations()
    {
        var result = new List<GameLocation>();
        var visited = new HashSet<GameLocation>(ReferenceEqualityComparer.Instance);
        foreach (GameLocation location in Game1.locations)
            AddLocation(location, result, visited);
        if (Game1.currentLocation != null)
            AddLocation(Game1.currentLocation, result, visited);
        Farm? farm = Game1.getFarm();
        if (farm != null)
            AddLocation(farm, result, visited);
        return result;
    }

    private static void AddLocation(GameLocation location, List<GameLocation> result, HashSet<GameLocation> visited)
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
                AddLocation(indoors, result, visited);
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

    private static void AuditLocation(GameLocation location, List<string> findings, HashSet<GameLocation> visited)
    {
        if (location == null || !visited.Add(location))
            return;
        string name = SafeLocationName(location);
        Check(findings, "locations", location);

        if (location.characters != null)
            foreach (NPC npc in location.characters)
                Check(findings, name + ".characters", npc);

        if (location.objects != null)
        {
            foreach (var pair in location.objects.Pairs)
            {
                string slot = name + ".objects[" + pair.Key.X + "," + pair.Key.Y + "]";
                Check(findings, slot, pair.Value);
                CheckPlacedObjectContents(findings, slot, pair.Value);
            }
        }

        if (location.terrainFeatures != null)
            foreach (var pair in location.terrainFeatures.Pairs)
                Check(findings, name + ".terrainFeatures[" + pair.Key.X + "," + pair.Key.Y + "]", pair.Value);

        if (location.largeTerrainFeatures != null)
            foreach (LargeTerrainFeature feature in location.largeTerrainFeatures)
                Check(findings, name + ".largeTerrainFeatures", feature);

        if (location.resourceClumps != null)
            foreach (ResourceClump clump in location.resourceClumps)
                Check(findings, name + ".resourceClumps", clump);

        if (location.furniture != null)
        {
            foreach (Furniture furniture in location.furniture)
            {
                Check(findings, name + ".furniture", furniture);
                if (furniture is StorageFurniture storage)
                    CheckItems(findings, name + ".furniture.storage", storage.heldItems);
            }
        }

        if (location.buildings != null)
            foreach (Building building in location.buildings)
                Check(findings, name + ".buildings", building);
    }

    private static void CheckPlacedObjectContents(List<string> findings, string slot, StardewValley.Object? obj)
    {
        if (obj == null)
            return;
        if (obj is Chest chest)
            CheckItems(findings, slot + ".chest.Items", chest.Items);
        StardewValley.Object? held = obj.heldObject?.Value;
        if (held != null)
        {
            Check(findings, slot + ".heldObject", held);
            if (held is Chest heldChest)
                CheckItems(findings, slot + ".heldObject.chest.Items", heldChest.Items);
        }
    }

    private static void CheckOrderContents(List<string> findings, SpecialOrder order, string prefix)
    {
        if (order == null)
            return;
        CheckItems(findings, prefix + ".donatedItems", order.donatedItems);
        if (order.rewards != null)
            foreach (var reward in order.rewards)
                Check(findings, prefix + ".rewards", reward);
    }

    private static void CheckItems(List<string> findings, string slot, IEnumerable? items)
    {
        if (items == null)
            return;
        foreach (object? item in items)
            Check(findings, slot, item);
    }

    private static void Check(List<string> findings, string slot, object? value)
    {
        if (value == null)
            return;
        string assembly = value.GetType().Assembly.GetName().Name ?? string.Empty;
        if (!IsTrustedAssembly(assembly))
            findings.Add(slot + " -> " + (value.GetType().FullName ?? value.GetType().Name) + " [" + assembly + "]");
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
