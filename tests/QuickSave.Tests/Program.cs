using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using QuickSave.Core;
using xTile.ObjectModel;

namespace QuickSave.Tests;

/// <summary>
/// Offline logic tests for QuickSave Android 1.1 DEV. They exercise the exact pure source
/// files compiled into the mod (hashing, key-value metadata, XML probing, generation
/// verification, crash recovery, transactions, FTM sidecar snapshots/restore, busy guard).
/// They do NOT run Stardew Valley or SMAPI.
/// </summary>
internal static class Program
{
    private const string Slot = "TestFarm_1234567890";
    private static readonly List<string> Failed = new List<string>();
    private static int passed;
    private static string baseDir = string.Empty;

    private sealed class FloorAdapterStub : IDungeonFloorAdapter<string>
    {
        public string Kind { get; }
        private readonly string result;

        public FloorAdapterStub(string kind, string result)
        {
            Kind = kind;
            this.result = result;
        }

        public string Create(DungeonFloorDto floor) => result + ":" + floor.Name;
    }

    private sealed class FtmFarmDataStub
    {
        public FtmPackStub? Pack { get; set; }
    }

    private sealed class FtmPackStub
    {
        public FtmManifestStub? Manifest { get; set; }
    }

    private sealed class FtmManifestStub
    {
        public string UniqueID { get; set; } = string.Empty;
    }

    private sealed class FtmRuntimeOwnerSourceStub : IFtmRuntimeOwnerSource
    {
        private readonly IEnumerable? farmDataList;

        public FtmRuntimeOwnerSourceStub(IEnumerable? farmDataList)
        {
            this.farmDataList = farmDataList;
        }

        public IEnumerable? GetFarmDataList() => this.farmDataList;
    }

    private sealed class FtmRuntimeOwnerSourceFailureStub : IFtmRuntimeOwnerSource
    {
        public IEnumerable? GetFarmDataList()
        {
            throw new InvalidOperationException("Injected FarmDataList access failure.");
        }
    }

    private static int Main()
    {
        // Every test run gets a private unique temp root. Never delete a fixed/shared directory.
        baseDir = Directory.CreateTempSubdirectory("quicksave-tests-").FullName;
        ModLog.Configure(null, (message, level) => { });
        QuickSaveCoreContractTests.Register(Run);
        WorldSaveCoreTests.Register(Run);
        WorldFloorArchiveCoreTests.Register(Run);

        Run("volcano cache disposal never invokes gameplay cleanup", TestDungeonCacheDisposal);
        Run("dungeon factory order is numeric and dependency-aware", TestDungeonFloorOrdering);
        Run("dungeon floor adapter registry requires one exact adapter per kind", TestDungeonFloorAdapterRegistry);
        Run("QuickSave dungeon snapshot is restricted to exactly the current floor", TestDungeonCurrentFloorContract);
        Run("NetFields payloads require exact format, schema, bytes and hash", TestDungeonNetFieldsPayloadContract);
        Run("NetFields embedded type names are limited to factory types", TestDungeonNetFieldsTypeManifest);
        Run("generated-floor Character location context is validated before restore", TestDungeonCharacterLocationContext);
        Run("Debris and Chunk CLR state round-trips with guarded Character reference binding", TestDungeonDebrisClrStateCodec);
        Run("vanilla Monster NetFields snapshot round-trips and rejects unsafe callbacks", TestDungeonMonsterNetFieldsCodec);
        Run("dungeon DTO JSON round-trip and validation", TestDungeonStateDtoRoundTrip);
        Run("dungeon DTO migrates legacy collection order metadata", TestDungeonStateDocumentMigration);
        Run("dungeon DTO persists captured entities independently of restore adapter coverage", TestDungeonDtoPersistsUnsupportedRestoreTypes);
        Run("dungeon DTO hashes empty floors", TestDungeonDtoEmptyFloorHash);
        Run("dungeon restore verification compares complete floor hashes", TestDungeonFloorRestoreVerification);
        Run("dungeon restore transaction rolls back all changed floors", TestDungeonRestoreTransactionCore);
        Run("global dungeon rollback journal reverses touched steps and continues after failures", TestDungeonRollbackJournal);
        Run("global dungeon rollback journal restores a partially applied failing step", TestDungeonRollbackJournalPartialApplyFailure);
        Run("dungeon restore transaction rejects null rollback snapshots before mutation", TestDungeonRestoreTransactionRejectsNullSnapshot);
        Run("dungeon restore transaction freezes mutable step lists", TestDungeonRestoreTransactionFreezesSteps);
        Run("dungeon entity stable identity ignores mutable payload", TestDungeonEntityStableIdentity);
        Run("warp semantic identity is stable across destination changes", TestDungeonWarpStableIdentity);
        Run("bush semantic identity is stable across health changes", TestDungeonBushStableIdentity);
        Run("resource clump semantic identity is stable across list reordering", TestDungeonResourceClumpStableIdentity);
        Run("bush payload delta restores only non-walnut health", TestDungeonBushPayloadDelta);
        Run("warp destination deltas preserve membership identity", TestDungeonWarpMembershipDelta);
        Run("warp payload delta restores only destination and flags", TestDungeonWarpPayloadDelta);
        Run("monster health payload delta restores only health on exact vanilla types", TestDungeonMonsterHealthPayloadDelta);
        Run("interior door payload delta restores only open state", TestDungeonInteriorDoorPayloadDelta);
        Run("interior door tile references are not detached by map deltas", TestDungeonInteriorDoorTileReferenceGuard);
        Run("dungeon entity adapter registry rejects unknown and duplicate types", TestDungeonEntityAdapterRegistry);
        Run("dungeon entity coverage report aggregates all unsupported types", TestDungeonEntityCoverageReport);
        Run("dungeon entity inventory reports exact collection and runtime types", TestDungeonEntityInventory);
        Run("dungeon dictionary collections enumerate Pairs rather than wrapper dictionaries", TestDungeonCollectionEntryEnumerator);
        Run("dungeon entity restore planner is identity-safe and preflighted", TestDungeonEntityRestorePlanner);
        Run("dungeon entity collection delta planner classifies membership without mutation", TestDungeonEntityCollectionDeltaPlanner);
        Run("vanilla object removals preserve backing store and rollback exact references", TestDungeonObjectsCollectionRestoreAdapter);
        Run("vanilla terrain feature removals preserve callbacks and rollback exact references", TestDungeonTerrainFeaturesCollectionRestoreAdapter);
        Run("vanilla monster removals preserve stable identity and exact list order", TestDungeonCharactersCollectionRestoreAdapter);
        Run("factory characters bind to their owning floor before NetFields capture", TestDungeonCharacterLocationBinding);
        Run("vanilla Bush removals preserve lifecycle callbacks and original list order", TestDungeonLargeTerrainFeaturesCollectionRestoreAdapter);
        Run("vanilla ResourceClump removals preserve exact instances and original list order", TestDungeonResourceClumpsCollectionRestoreAdapter);
        Run("dungeon entity collection mutations preflight and rollback transactionally", TestDungeonEntityCollectionMutationTransaction);
        Run("base object payload gate allows only stack and quality deltas", TestDungeonObjectPayloadDelta);
        Run("primitive entity root values are captured explicitly", TestDungeonEntityRootValue);
        Run("HoeDirt payload gate permits only state and fertilizer changes", TestDungeonHoeDirtPayloadDelta);
        Run("ResourceClump payload gate permits only health changes", TestDungeonResourceClumpPayloadDelta);
        Run("Grass payload gate permits only weed-count changes", TestDungeonGrassPayloadDelta);
        Run("BreakableContainer payload gate permits only health changes", TestDungeonBreakableContainerPayloadDelta);
        Run("Tree payload gate permits only remaining health changes", TestDungeonTreePayloadDelta);
        Run("DwarfGate pass-through rejects pending network events", TestDungeonDwarfGateEventSafety);
        Run("dungeon entity collection counts compare both directions", TestDungeonEntityCountCompatibility);
        Run("dungeon entities require exact factory payload equality", TestDungeonEntityPayloadCompatibility);
        Run("dungeon factory collection snapshots restore scratch state", TestDungeonCollectionSnapshot);
        Run("generated floor lookup invalidation removes only target entries and restores exact index", TestDungeonLocationLookupCache);
        Run("volcano water tile snapshots preserve dimensions and visibility", TestDungeonWaterTileSnapshot);
        Run("volcano mutable-state codec validates water and cooled-lava payloads", TestDungeonVolcanoMutableStateCodec);
        Run("mine mutable-state codec validates counters and tile pointers", TestDungeonMineMutableStateCodec);
        Run("mine Random state adapters preserve supported internal streams", TestDungeonRandomStateAdapter);
        Run("dungeon map compatibility preflight is fail-closed and read-only", TestDungeonMapCompatibility);
        Run("dungeon document preflight detects missing and unexpected floors", TestDungeonDocumentCompatibility);
        Run("xTile tile-index property keys are decoded safely", TestDungeonTileIndexPropertyKey);
        Run("xTile PropertyValue wrappers retain native CLR types", TestUnwrapXTilePropertyValue);
        Run("dungeon reflection reader fails closed on getter errors", TestDungeonReflectionReader);
        Run("dungeon capture unwraps NetField values including null", TestDungeonNetFieldUnwrap);
                Run("dungeon DTO rejects duplicate floors and invalid map deltas", TestDungeonStateDtoRejectsInvalidData);
        Run("dungeon DTO detects entity payload tampering", TestDungeonStateDtoPayloadTamper);
        Run("hashing known vector", TestHashing);
        Run("file path safety", TestPathSafety);
        Run("QuickSave storage selects private primary and safe fallback", TestStorageResolver);
        Run("durable write", TestDurableWrite);
        Run("key-value escaping and parsing", TestKeyValue);
        Run("Android emergency marker validates exact generation identity", TestEmergencyBackupMarker);
        Run("busy guard single flight", TestBusyGuard);
        Run("XML root probe", TestXmlProbe);
        Run("load staging deletion requires exact ownership marker", TestLoadStagingOwnership);
        Run("generation build and verify includes runtime and dynamic location sidecar", TestGenerationVerify);
        Run("generation dynamic sidecar path is allow-listed", TestDynamicSidecarPathAllowList);
        Run("tampered generated-location sidecar is rejected", TestDynamicLocationSidecarTamper);
        Run("re-signed dungeon DTO with wrong save identity is rejected", TestDynamicLocationDtoIdentityTamper);
        Run("legacy generation without runtime metadata remains loadable", TestLegacyGenerationVerify);
        Run("invalid runtime metadata is rejected", TestInvalidRuntimeMetadataRejected);
        Run("format 2 without runtime state is rejected", TestFormat2MissingRuntimeStateRejected);
        Run("incomplete dungeon audit metadata is rejected", TestIncompleteDungeonAuditRejected);
        Run("invalid FTM owner count is rejected", TestInvalidFtmOwnerCountRejected);
        Run("unsafe FTM owner path is rejected", TestUnsafeFtmOwnerPathRejected);
        Run("signed generation with wrong XML root is rejected", TestWrongRootRejected);
        Run("commit first generation", TestCommitFirst);
        Run("commit rotates generations and cleans trash", TestCommitRotate);
        Run("commit over damaged active moves it to corrupt", TestDiscardCommit);
        Run("prepared journal recovery removes staging", TestRecoverPrepared);
        Run("orphan staging removed without journal", TestOrphanStaging);
        Run("recovery rolls COMMITTING forward before moves", TestRollForwardBeforeMoves);
        Run("recovery rolls COMMITTING forward after previous stashed", TestRollForwardAfterPrevStash);
        Run("recovery rolls COMMITTING forward after active rotated", TestRollForwardAfterActiveRotate);
        Run("recovery finalizes already committed active", TestRecoveryAlreadyCommitted);
        Run("recovery rolls back with invalid staging", TestRollbackInvalidStaging);
        Run("recovery rolls back after active rotated", TestRollbackAfterActiveRotate);
        Run("recovery rolls back discard when staging invalid", TestRollbackDiscard);
        Run("recovery handles unreadable journal conservatively", TestUnreadableJournal);
        Run("unreadable journal promotes previous when active missing", TestUnreadableJournalPromote);
        Run("load selection prefers active, falls back to previous", TestLoadSelection);
        Run("load selection reports nosave and corrupt", TestLoadSelectionFailure);
        Run("FTM discovery finds mod and content pack only", TestFtmDiscovery);
        Run("FTM runtime owner resolver maps only active FarmData entries", TestFtmRuntimeOwnerResolverActiveOwners);
        Run("FTM runtime owner resolver fails closed on unknown or malformed owners", TestFtmRuntimeOwnerResolverFailClosed);
        Run("FTM runtime owner resolver deduplicates repeated FarmData owners", TestFtmRuntimeOwnerResolverDeduplicates);
        Run("FTM save-time sidecar coverage matches runtime owners exactly", TestFtmRuntimeOwnerCoverage);
        Run("FTM save-time sidecar coverage rejects missing stale and unresolved owners", TestFtmRuntimeOwnerCoverageFailClosed);
        Run("FTM capture distinguishes fresh active sidecars from stale inactive owner files", TestFtmFreshSidecarCapture);
        Run("FTM capture rejects empty and malformed freshly written sidecars", TestFtmFreshSidecarRejectsInvalidJson);
        Run("Mods root resolution finds outer FTM root for nested Mods/Mods/QuickSave", TestModsRootResolutionNestedQuickSave);
        Run("FTM discovery accepts SMAPI trailing commas and captures all three owners", TestFtmThreeOwnerDiscovery);
        Run("FTM restore quarantines stale sidecars for newly installed owners", TestFtmNewOwnerSidecarQuarantined);
        Run("FTM empty or missing manifests quarantine all current owner sidecars", TestFtmEmptyOrMissingManifestQuarantinesCurrentOwners);
        Run("FTM capture ignores temporary staging sidecars", TestFtmCaptureIgnoresTempStagingSidecars);
        Run("FTM restore filters legacy temporary staging sidecars", TestFtmLegacyTempSidecarsIgnoredOnRestore);
        Run("FTM owner without sidecar yields partial assessment", TestFtmMissingSidecarAssessment);
        Run("complete FTM sidecar restore passes assessment", TestFtmCompleteAssessment);
        Run("changed FTM owner paths yield partial assessment", TestFtmOwnerChangeAssessment);
        Run("inactive installed FTM packs do not cause a false partial result", TestFtmInactiveInstalledOwners);
        Run("newly active FTM owner causes a partial result", TestFtmNewActiveOwner);
        Run("FTM owner manifests without loaded runtime yield partial assessment", TestFtmNotLoadedAssessment);
        Run("loaded FTM runtime without owner manifests yields partial assessment", TestFtmLoadedWithoutOwnersAssessment);
        Run("missing one FTM owner sidecar yields partial assessment", TestFtmOwnerSidecarCoverageAssessment);
        Run("root Mods manifest does not hide nested FTM folders", TestFtmRootManifestDoesNotHideNestedOwners);
        Run("FTM capture, store and restore with quarantine and rollback", TestFtmRestore);
        Run("FTM tampered payload is rejected before touching live files", TestFtmTamper);
        Run("FTM manifest rejects unsafe entries", TestFtmManifestSafety);
        Run("FTM missing owner folder is skipped", TestFtmMissingOwner);
        Run("startup RecoverAll processes every slot", TestRecoverAll);

        Console.WriteLine();
        Console.WriteLine("=== QuickSave offline logic tests ===");
        Console.WriteLine("PASSED=" + passed.ToString());
        Console.WriteLine("FAILED=" + Failed.Count.ToString());
        foreach (string failure in Failed)
        {
            Console.WriteLine("FAIL: " + failure);
        }

        Console.WriteLine("RESULT=" + (Failed.Count == 0 ? "PASS" : "FAIL"));
        if (Failed.Count == 0)
        {
            try { Directory.Delete(baseDir, recursive: true); }
            catch (Exception ex) { Console.WriteLine("WARN: test temp cleanup failed: " + ex.Message); }
        }
        else
        {
            Console.WriteLine("TEST_ARTIFACTS=" + baseDir);
        }
        return Failed.Count == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------
    // Minimal test framework
    // ------------------------------------------------------------------

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            passed++;
            Console.WriteLine("PASS " + name);
        }
        catch (Exception ex)
        {
            Failed.Add(name + " -> " + ex.Message);
            Console.WriteLine("FAIL " + name + " -> " + ex.Message);
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new Exception(message);
        }
    }

    private static void AssertEqual<T>(T expected, T actual, string message)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new Exception(message + " (expected=" + expected + ", actual=" + actual + ")");
        }
    }

    private static void AssertThrows<TException>(Action action, string message)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        throw new Exception(message + " (no " + typeof(TException).Name + " thrown)");
    }

    private static string NewDir(string name)
    {
        string dir = Path.Combine(baseDir, name + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(dir);
        return dir;
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private static DungeonStateDocument CreateTestDungeonDocument(long saveId = 1234567890, string gameVersion = "1.6.15.2")
    {
        var document = new DungeonStateDocument
        {
            GameVersion = gameVersion,
            SaveUniqueId = saveId,
            CapturedUtc = "2026-12-23T07:04:30Z",
            Floors = new List<DungeonFloorDto>
            {
                CreateTestDungeonFloor("UndergroundMine95", "mine", 95),
                CreateTestDungeonFloor("UndergroundMine96", "mine", 96),
                CreateTestDungeonFloor("VolcanoDungeon5", "volcano", 5)
            }
        };
        return document;
    }

    private static DungeonFloorDto CreateTestDungeonFloor(string name, string kind, int level)
    {
        return new DungeonFloorDto
        {
            Name = name, Kind = kind, Level = level, MapPath = "Maps\\TestDungeon", MapWidth = 1, MapHeight = 1,
            Layers = new List<DungeonLayerDto> { new DungeonLayerDto { Id = "Back", Width = 1, Height = 1, TileWidth = 64, TileHeight = 64 } },
            Tilesheets = new List<DungeonTilesheetDto> { new DungeonTilesheetDto { Id = "test", ImageSource = "Maps\\TestDungeon", SheetWidth = 16, SheetHeight = 16, TileWidth = 16, TileHeight = 16 } }
        };
    }

    private static GenerationBuild Build(
        string slot,
        string nonce,
        string txId,
        string dataXml = "<SaveGame><day>1</day></SaveGame>",
        string infoXml = "<Farmer><name>Bob</name></Farmer>",
        FtmSidecarSet? ftm = null,
        byte[]? dynamicLocationsOverride = null)
    {
        byte[] data = Encoding.UTF8.GetBytes(dataXml);
        byte[] info = Encoding.UTF8.GetBytes(infoXml);
        var summary = new GenerationSummary
        {
            SaveName = "TestFarm",
            FarmName = "TestFarm",
            PlayerName = "Bob",
            Day = 1,
            Season = "spring",
            Year = 1,
            GameVersion = "1.6.15.2",
            GameVersionLabel = "1.6.15",
            UniqueId = 1234567890,
            TimeOfDay = 1430,
            LocationName = "Farm",
            PlayerX = 123.5f,
            PlayerY = 456.25f,
            FacingDirection = 2,
            DynamicMineCount = 2,
            DynamicVolcanoCount = 1,
            DynamicMineNames = new[] { "UndergroundMine95", "UndergroundMine96" },
            DynamicVolcanoNames = new[] { "VolcanoDungeon5" },
            FtmOwnerCount = 2,
            FtmOwnerPaths = new[] { "FarmTypeManager", "Packs/MyPack" },
            SnapshotValidationStatus = "PARTIAL_XML_AND_FARMER_ONLY",
            DataProbe = XmlRootProbe.Probe(data),
            InfoProbe = XmlRootProbe.Probe(info),
        };
        byte[] dynamicLocations = dynamicLocationsOverride ?? CreateTestDungeonDocument().Serialize();
        summary.DynamicSerializationMode = GenerationFiles.DynamicSerializationMode;
        return GenerationFiles.Build(slot, nonce, txId, data, info, dynamicLocations, ftm ?? new FtmSidecarSet(), summary);
    }

    private static void WriteStaging(string dir, GenerationBuild build)
    {
        Directory.CreateDirectory(dir);
        foreach (var pair in build.Files)
        {
            string target = FileOps.ResolveUnder(dir, pair.Key);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllBytes(target, pair.Value);
        }

        File.WriteAllBytes(Path.Combine(dir, GenerationFiles.ReadyFileName), build.ReadyBytes);
    }

    private static Dictionary<string, string> CommittingJournal(
        SlotStore store,
        string slot,
        string nonce,
        string txId,
        GenerationBuild build,
        string action,
        bool oldValid,
        bool stashPrev,
        string trashPrevRel,
        string corruptRel)
    {
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["format"] = "1",
            ["kind"] = "transaction",
            ["slot"] = slot,
            ["txId"] = txId,
            ["nonce"] = nonce,
            ["phase"] = "COMMITTING",
            ["stagingDir"] = store.Rel(store.StagingDir(slot)),
            ["activeDir"] = store.Rel(store.ActiveDir(slot)),
            ["previousDir"] = store.Rel(store.PreviousDir(slot)),
            ["action"] = action,
            ["oldValid"] = oldValid ? "1" : "0",
            ["oldNonce"] = string.Empty,
            ["stashPrev"] = stashPrev ? "1" : "0",
            ["trashPrevDir"] = trashPrevRel,
            ["corruptDir"] = corruptRel,
            ["newDataSha256"] = KeyValueFile.Get(build.Meta, "dataSha256"),
            ["newInfoSha256"] = KeyValueFile.Get(build.Meta, "infoSha256"),
            ["newFtmManifestSha256"] = KeyValueFile.Get(build.Meta, "ftmManifestSha256"),
            ["createdUtc"] = "2026-12-19T00:00:00.000Z",
        };
    }

    private static SlotStore NewStoreWithTwoGenerations(string name, out string dir)
    {
        dir = NewDir(name);
        var store = new SlotStore(dir);
        CommitResult r1 = store.Commit(Slot, Build(Slot, "n1", "t1", "<SaveGame><day>1</day></SaveGame>"), "t1", "n1", false);
        Assert(r1.Ok, "setup commit 1: " + r1.Error);
        CommitResult r2 = store.Commit(Slot, Build(Slot, "n2", "t2", "<SaveGame><day>2</day></SaveGame>"), "t2", "n2", false);
        Assert(r2.Ok, "setup commit 2: " + r2.Error);
        return store;
    }

    private static string MakeFtmTree(string modsRoot, string slot)
    {
        string ftm = Path.Combine(modsRoot, "FarmTypeManager");
        string pack = Path.Combine(modsRoot, "Packs", "MyPack");
        string other = Path.Combine(modsRoot, "OtherMod");
        Directory.CreateDirectory(Path.Combine(ftm, "data"));
        Directory.CreateDirectory(Path.Combine(pack, "data"));
        Directory.CreateDirectory(Path.Combine(other, "data"));
        File.WriteAllText(Path.Combine(ftm, "manifest.json"), "{\"Name\":\"Farm Type Manager\",\"UniqueID\":\"Esca.FarmTypeManager\",\"Version\":\"1.26.1\"}");
        File.WriteAllText(Path.Combine(pack, "manifest.json"), "{\"Name\":\"My Pack\",\"UniqueID\":\"tester.MyPack\",\"ContentPackFor\":{\"UniqueID\":\"Esca.FarmTypeManager\"}}");
        File.WriteAllText(Path.Combine(other, "manifest.json"), "{\"Name\":\"Other\",\"UniqueID\":\"tester.Other\"}");
        File.WriteAllText(Path.Combine(ftm, "data", slot + "_QuickSave_SaveData.save"), "{\"ftm\":\"saved\"}");
        File.WriteAllText(Path.Combine(pack, "data", slot + "_QuickSave_SaveData.save"), "{\"pack\":\"saved\"}");
        File.WriteAllText(Path.Combine(ftm, "data", slot + "_SaveData.save"), "{\"normal\":true}");
        return ftm;
    }

    // ------------------------------------------------------------------
    // Tests
    // ------------------------------------------------------------------

    private static void TestLoadStagingOwnership()
    {
        string root = NewDir("staging-owner-root");

        string validName = LoadStagingOwnership.CreateName();
        Assert(LoadStagingOwnership.IsGeneratedName(validName), "generated temp name is recognized");
        Assert(!validName.Contains("_"), "generated temp name avoids underscore save-name parsing");
        string validDir = Path.Combine(root, validName);
        Directory.CreateDirectory(validDir);
        LoadStagingOwnership.WriteMarker(validDir, validName, "attempt-A");
        File.WriteAllText(Path.Combine(validDir, validName), "save-data");
        File.WriteAllText(Path.Combine(validDir, GenerationFiles.InfoFileName), "save-info");
        Assert(LoadStagingOwnership.TryDelete(validDir, root, "attempt-A", out string validError), "owned staging folder can be deleted: " + validError);
        Assert(!Directory.Exists(validDir), "owned staging folder removed");

        string noMarkerName = LoadStagingOwnership.CreateName();
        string noMarkerDir = Path.Combine(root, noMarkerName);
        Directory.CreateDirectory(noMarkerDir);
        File.WriteAllText(Path.Combine(noMarkerDir, noMarkerName), "foreign-data");
        Assert(!LoadStagingOwnership.TryDelete(noMarkerDir, root, null, out _), "folder without marker is not deleted");
        Assert(Directory.Exists(noMarkerDir), "unowned folder remains intact");

        string foreignName = LoadStagingOwnership.CreateName();
        string foreignDir = Path.Combine(root, foreignName);
        Directory.CreateDirectory(foreignDir);
        KeyValueFile.WriteAtomic(Path.Combine(foreignDir, LoadStagingOwnership.MarkerFileName), new Dictionary<string, string>
        {
            ["format"] = "1",
            ["owner"] = "Other.Mod",
            ["tempLoadName"] = foreignName,
            ["attempt"] = "attempt-foreign",
            ["createdUtc"] = DateTime.UtcNow.ToString("O"),
        });
        Assert(!LoadStagingOwnership.TryDelete(foreignDir, root, null, out _), "foreign owner marker is not accepted");
        Assert(Directory.Exists(foreignDir), "foreign owner folder remains intact");

        string wrongAttemptName = LoadStagingOwnership.CreateName();
        string wrongAttemptDir = Path.Combine(root, wrongAttemptName);
        Directory.CreateDirectory(wrongAttemptDir);
        LoadStagingOwnership.WriteMarker(wrongAttemptDir, wrongAttemptName, "attempt-A");
        Assert(!LoadStagingOwnership.TryDelete(wrongAttemptDir, root, "attempt-B", out _), "another attempt cannot delete staging");
        Assert(Directory.Exists(wrongAttemptDir), "wrong-attempt folder remains intact");

        string extraName = LoadStagingOwnership.CreateName();
        string extraDir = Path.Combine(root, extraName);
        Directory.CreateDirectory(extraDir);
        LoadStagingOwnership.WriteMarker(extraDir, extraName, "attempt-C");
        File.WriteAllText(Path.Combine(extraDir, "unexpected.bin"), "do not delete");
        Assert(!LoadStagingOwnership.TryDelete(extraDir, root, "attempt-C", out _), "unexpected file blocks recursive deletion");
        Assert(Directory.Exists(extraDir), "folder with unexpected file remains intact");

        string outsideRoot = NewDir("staging-outside-root");
        string outsideName = LoadStagingOwnership.CreateName();
        string outsideDir = Path.Combine(outsideRoot, outsideName);
        Directory.CreateDirectory(outsideDir);
        LoadStagingOwnership.WriteMarker(outsideDir, outsideName, "attempt-D");
        Assert(!LoadStagingOwnership.TryDelete(outsideDir, root, "attempt-D", out _), "path outside Saves root is not deleted");
        Assert(Directory.Exists(outsideDir), "outside folder remains intact");

        string symlinkTarget = NewDir("staging-symlink-target");
        string symlinkName = LoadStagingOwnership.CreateName();
        string symlinkPath = Path.Combine(root, symlinkName);
        try
        {
            Directory.CreateSymbolicLink(symlinkPath, symlinkTarget);
            if (!Directory.Exists(symlinkPath))
            {
                Console.WriteLine("SKIP: symbolic-link path is not visible to Directory.Exists on this filesystem.");
            }
            else
            {
                Assert(!LoadStagingOwnership.TryDelete(symlinkPath, root, null, out _), "symlink staging path is rejected");
                Assert(Directory.Exists(symlinkTarget), "symlink target remains intact");
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException || ex is PlatformNotSupportedException || ex is NotSupportedException)
        {
            Console.WriteLine("SKIP: symbolic-link test unavailable on this filesystem: " + ex.GetType().Name);
        }
    }

    private static void TestHashing()
    {
        AssertEqual("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", Hashing.Sha256Hex("abc"), "sha256(abc)");
        string dir = NewDir("hash");
        string file = Path.Combine(dir, "f.bin");
        File.WriteAllBytes(file, Encoding.UTF8.GetBytes("abc"));
        FileStamp stamp = Hashing.StampFile(file);
        AssertEqual(3L, stamp.Size, "stamp size");
        AssertEqual(Hashing.Sha256Hex("abc"), stamp.Sha256, "stamp hash");
    }

    private static void TestStorageResolver()
    {
        string root = NewDir("storage-resolver");
        string mod = Path.Combine(root, "Mods", "QuickSaveAndroid");
        string saves = Path.Combine(root, "Saves");
        Directory.CreateDirectory(mod);
        Directory.CreateDirectory(saves);

        string primaryRoot = Path.Combine(mod, StorageResolver.DataFolderName);
        Directory.CreateDirectory(primaryRoot);
        string primarySentinel = Path.Combine(primaryRoot, "existing-generation-marker.txt");
        File.WriteAllText(primarySentinel, "preserve existing QuickSave data");
        StorageResolution primary = StorageResolver.Resolve(mod, saves);
        Assert(!primary.IsFallback, "writable mod folder should be selected");
        AssertEqual(primaryRoot, primary.Root, "primary root");
        Assert(Directory.Exists(primary.Root), "primary storage created");
        AssertEqual("preserve existing QuickSave data", File.ReadAllText(primarySentinel),
            "storage probe must not alter existing QuickSave data");
        Assert(!Directory.GetDirectories(primary.Root).Any(path =>
            Path.GetFileName(path).StartsWith(".quicksave-storage-probe-", StringComparison.Ordinal)),
            "primary storage probe leaves no temporary directories");

        string blockedMod = Path.Combine(root, "BlockedMods", "QuickSaveAndroid");
        Directory.CreateDirectory(blockedMod);
        File.WriteAllText(Path.Combine(blockedMod, StorageResolver.DataFolderName), "not a directory");
        string fallbackRoot = Path.Combine(saves, StorageResolver.FallbackFolderName);
        Directory.CreateDirectory(fallbackRoot);
        string fallbackSentinel = Path.Combine(fallbackRoot, "existing-generation-marker.txt");
        File.WriteAllText(fallbackSentinel, "preserve fallback data");
        StorageResolution fallback = StorageResolver.Resolve(blockedMod, saves);
        Assert(fallback.IsFallback, "blocked primary should select fallback");
        AssertEqual(fallbackRoot, fallback.Root, "fallback root");
        Assert(Directory.Exists(fallback.Root), "fallback storage created");
        AssertEqual("preserve fallback data", File.ReadAllText(fallbackSentinel),
            "fallback storage probe must not alter existing data");
        Assert(!Directory.GetDirectories(fallback.Root).Any(path =>
            Path.GetFileName(path).StartsWith(".quicksave-storage-probe-", StringComparison.Ordinal)),
            "fallback storage probe leaves no temporary directories");
        Assert(File.Exists(Path.Combine(blockedMod, StorageResolver.DataFolderName)), "blocked primary marker remains untouched");
    }

    private static void TestPathSafety()
    {
        Assert(FileOps.IsSafeRelativePath("FarmTypeManager/data/x.save", allowSeparators: true), "safe nested path");
        Assert(!FileOps.IsSafeRelativePath("../evil", allowSeparators: true), "parent traversal");
        Assert(!FileOps.IsSafeRelativePath("a/../b", allowSeparators: true), "embedded traversal");
        Assert(!FileOps.IsSafeRelativePath("/abs", allowSeparators: true), "rooted");
        Assert(!FileOps.IsSafeRelativePath("a/b", allowSeparators: false), "separator disallowed");
        Assert(!FileOps.IsSafeRelativePath("", allowSeparators: true), "empty");
        Assert(!FileOps.IsSafeRelativePath("C:evil", allowSeparators: true), "drive colon");
        string root = Path.Combine(baseDir, "within-root");
        Assert(FileOps.IsWithin(root, Path.Combine(root, "a", "b")), "within");
        Assert(!FileOps.IsWithin(root, root + "-sibling"), "prefix sibling rejected");
        AssertThrows<InvalidOperationException>(() => FileOps.ResolveUnder(root, "../x"), "ResolveUnder traversal");
        AssertEqual(Path.Combine(root, "a", "b"), FileOps.ResolveUnder(root, "a/b"), "ResolveUnder ok");
        AssertEqual("a/b", FileOps.ToManifestPath("a\\b"), "manifest path");
    }

    private static void TestDurableWrite()
    {
        string dir = NewDir("durable");
        string file = Path.Combine(dir, "sub", "x.bin");
        FileOps.WriteAllBytesDurable(file, new byte[] { 1, 2, 3 });
        FileOps.WriteAllBytesDurable(file, new byte[] { 4, 5 });
        Assert(File.ReadAllBytes(file).SequenceEqual(new byte[] { 4, 5 }), "overwrite content");
        string[] files = Directory.GetFiles(Path.GetDirectoryName(file)!);
        AssertEqual(1, files.Length, "no temp file left behind");
        Assert(FileOps.TryDeleteDirectory(Path.Combine(dir, "sub")), "delete dir");
        Assert(!Directory.Exists(Path.Combine(dir, "sub")), "dir removed");
    }

    private static void TestEmergencyBackupMarker()
    {
        var marker = new EmergencyBackupMarkerData
        {
            Slot = Slot, Nonce = "0123456789abcdef0123456789abcdef", SaveName = "TestFarm",
            UniqueId = 1234567890, CreatedUtcTicks = DateTime.UtcNow.Ticks,
            Day = 12, Season = "summer", Year = 3, TimeOfDay = 1430, LocationName = "UndergroundMine95",
        };
        byte[] bytes = EmergencyBackupMarker.Serialize(marker);
        Assert(EmergencyBackupMarker.TryParse(bytes, out EmergencyBackupMarkerData? parsed, out string error), "valid marker rejected: " + error);
        Assert(parsed != null, "parsed marker is null");
        AssertEqual(marker.Slot, parsed!.Slot, "slot changed");
        AssertEqual(marker.Nonce, parsed.Nonce, "nonce changed");
        AssertEqual(marker.SaveName, parsed.SaveName, "save name changed");
        AssertEqual(marker.UniqueId, parsed.UniqueId, "unique ID changed");
        AssertEqual(marker.LocationName, parsed.LocationName, "location changed");
        var invalid = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["format"] = "1", ["slot"] = Slot, ["nonce"] = "../unsafe", ["saveName"] = "TestFarm",
            ["uniqueId"] = "1234567890", ["createdUtcTicks"] = marker.CreatedUtcTicks.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        Assert(!EmergencyBackupMarker.TryParse(KeyValueFile.SerializeToBytes(invalid), out _, out _), "unsafe nonce was accepted");
        Assert(!EmergencyBackupMarker.TryParse(Encoding.UTF8.GetBytes("format=1\nformat=1\n"), out _, out _), "duplicate key was accepted");
    }

    private static void TestKeyValue()
    {
        var values = new Dictionary<string, string>
        {
            ["a"] = "hello world",
            ["b.c_d-1"] = "line1\nline2=%20&x=y",
            ["ru"] = "Привет, мир! / path\\file",
            ["empty"] = string.Empty,
        };
        byte[] bytes = KeyValueFile.SerializeToBytes(values);
        Dictionary<string, string> parsed = KeyValueFile.Parse(bytes);
        foreach (var pair in values)
        {
            AssertEqual(pair.Value, parsed[pair.Key], "roundtrip key " + pair.Key);
        }

        Assert(Encoding.UTF8.GetString(bytes).IndexOf("line1", StringComparison.Ordinal) >= 0, "serialized text");
        AssertThrows<FormatException>(() => KeyValueFile.Parse("noequals"), "missing equals");
        AssertThrows<FormatException>(() => KeyValueFile.Parse("=value"), "empty key");
        AssertThrows<FormatException>(() => KeyValueFile.Parse("a=1\na=2"), "duplicate key");
        AssertThrows<FormatException>(() => KeyValueFile.Parse("Bad Key=1"), "invalid key");
        AssertThrows<FormatException>(() => KeyValueFile.Parse("\"k\"=1"), "quoted key");
        AssertEqual("fallback", KeyValueFile.Get(new Dictionary<string, string>(), "missing", "fallback"), "Get fallback");
        AssertEqual(7, KeyValueFile.GetInt(new Dictionary<string, string> { ["x"] = "7" }, "x", -1), "GetInt");
        AssertThrows<FormatException>(() => KeyValueFile.GetInt(new Dictionary<string, string> { ["x"] = "abc" }, "x", -1), "GetInt invalid");
        AssertThrows<FormatException>(() => KeyValueFile.Require(new Dictionary<string, string>(), "missing"), "Require missing");
    }

    private static void TestBusyGuard()
    {
        var guard = new BusyGuard();
        Assert(guard.TryAcquire("save", out string token1), "first acquire");
        Assert(guard.IsBusy, "busy after acquire");
        Assert(!guard.TryAcquire("save", out string token2), "second acquire rejected");
        AssertEqual(string.Empty, token2, "failed token empty");
        Assert(token1.Contains("save#"), "token carries operation");
        guard.Release("wrong-token");
        Assert(guard.IsBusy, "wrong token does not release");
        guard.Release(token1);
        Assert(!guard.IsBusy, "released");
        Assert(guard.TryAcquire("load", out string token3), "acquire after release");
        System.Threading.Thread.Sleep(5);
        Assert(guard.TryBreakStuck(TimeSpan.FromMilliseconds(1), out string previous), "stuck guard broken");
        Assert(previous.StartsWith("load#", StringComparison.Ordinal), "previous op reported");
        Assert(!guard.IsBusy, "not busy after break");
        Assert(guard.TryAcquire("save", out string token4), "acquire after break");
        Assert(!guard.TryBreakStuck(TimeSpan.FromMinutes(10), out _), "fresh guard not broken");
        guard.Release(token4);
    }

    private static void TestXmlProbe()
    {
        XmlProbeResult ok = XmlRootProbe.Probe(Encoding.UTF8.GetBytes("<?xml version=\"1.0\"?><SaveGame><player><name>Bob</name></player></SaveGame>"));
        Assert(ok.Ok, "valid xml: " + ok.Error);
        AssertEqual("SaveGame", ok.RootName, "root");
        AssertEqual(3L, ok.ElementCount, "element count");
        AssertEqual("Farmer", XmlRootProbe.Probe(Encoding.UTF8.GetBytes("<Farmer><name>Bob</name></Farmer>")).RootName, "farmer root");
        Assert(!XmlRootProbe.Probe(Encoding.UTF8.GetBytes("<SaveGame><x></SaveGame>")).Ok, "mismatched tags");
        Assert(!XmlRootProbe.Probe(Encoding.UTF8.GetBytes("<SaveGame/>trailing")).Ok, "trailing garbage");
        Assert(!XmlRootProbe.Probe(Encoding.UTF8.GetBytes("<!DOCTYPE SaveGame [<!ENTITY x \"y\">]><SaveGame/>")).Ok, "DTD prohibited");
        Assert(!XmlRootProbe.Probe(Array.Empty<byte>()).Ok, "empty");
        Assert(!XmlRootProbe.Probe(Encoding.UTF8.GetBytes("<SaveGame/>" )).RootName.Contains("x"), "sanity");
        Assert(!XmlRootProbe.Probe(Encoding.UTF8.GetBytes("plain text")).Ok, "text only");
    }

    private static void TestDynamicSidecarPathAllowList()
    {
        var result = new GenerationVerifyResult
        {
            Dir = "generation-root",
            Meta = new Dictionary<string, string> { ["dynamicLocationsFile"] = GenerationFiles.DynamicLocationsFileName }
        };
        AssertEqual(Path.Combine("generation-root", GenerationFiles.DynamicLocationsFileName), result.DynamicLocationsPath, "JSON DTO sidecar path");
        result.Meta["dynamicLocationsFile"] = GenerationFiles.LegacyDynamicLocationsFileName;
        AssertEqual(Path.Combine("generation-root", GenerationFiles.LegacyDynamicLocationsFileName), result.DynamicLocationsPath, "legacy XML sidecar path");
        result.Meta["dynamicLocationsFile"] = "../outside.json";
        AssertEqual(string.Empty, result.DynamicLocationsPath, "path traversal is rejected");
    }
    private static void TestGenerationVerify()
    {
        string dir = NewDir("verify");
        var store = new SlotStore(dir);
        GenerationBuild build = Build(Slot, "n1", "t1");
        string genDir = Path.Combine(dir, "gen");
        WriteStaging(genDir, build);
        GenerationVerifyResult ok = GenerationVerifier.Verify(genDir, Slot);
        Assert(ok.Ok, "valid generation: " + ok.Code + " " + ok.Error);
        AssertEqual("n1", ok.Nonce, "nonce");
        AssertEqual(GenerationFiles.DataFileName(Slot), Path.GetFileName(ok.DataPath), "data file name");
        AssertEqual(0, ok.FtmEntries.Count, "empty ftm count");
        Assert(File.Exists(ok.DynamicLocationsPath), "generated-location sidecar exists");
        AssertEqual(GenerationFiles.DynamicLocationsFileName, Path.GetFileName(ok.DynamicLocationsPath), "dynamic sidecar filename");
        AssertEqual("2", KeyValueFile.Get(ok.Meta!, "format"), "generation format version");
        AssertEqual("1430", KeyValueFile.Get(ok.Meta!, "timeOfDay"), "runtime time metadata");
        AssertEqual("Farm", KeyValueFile.Get(ok.Meta!, "locationName"), "runtime location metadata");
        AssertEqual("2", KeyValueFile.Get(ok.Meta!, "facingDirection"), "runtime facing metadata");
        AssertEqual("3", KeyValueFile.Get(ok.Meta!, "dynamicStateVersion"), "dynamic location snapshot version");
        AssertEqual(GenerationFiles.DynamicSerializationMode, KeyValueFile.Get(ok.Meta!, "dynamicSerializationMode"), "generated dungeon instances use the main-thread sidecar");
        AssertEqual("2", KeyValueFile.Get(ok.Meta!, "dynamicMineCount"), "generated mine count metadata");
        AssertEqual("1", KeyValueFile.Get(ok.Meta!, "dynamicVolcanoCount"), "generated volcano count metadata");
        AssertEqual("PARTIAL_XML_AND_FARMER_ONLY", KeyValueFile.Get(ok.Meta!, "snapshotValidationStatus"), "partial dungeon validation status is persisted");
        AssertEqual("1", KeyValueFile.Get(ok.Meta!, "dungeonAuditVersion"), "dungeon audit version");
        AssertEqual("0", KeyValueFile.Get(ok.Meta!, "dungeonAuditCount"), "empty dungeon audit count");
        AssertEqual("UndergroundMine95", KeyValueFile.Get(ok.Meta!, "dynamicMine.0"), "first generated mine name metadata");
        AssertEqual("UndergroundMine96", KeyValueFile.Get(ok.Meta!, "dynamicMine.1"), "second generated mine name metadata");
        AssertEqual("VolcanoDungeon5", KeyValueFile.Get(ok.Meta!, "dynamicVolcano.0"), "generated volcano name metadata");
        AssertEqual("2", KeyValueFile.Get(ok.Meta!, "ftmOwnerCount"), "FTM owner count metadata");
        AssertEqual("FarmTypeManager", KeyValueFile.Get(ok.Meta!, "ftmOwner.0"), "first FTM owner path metadata");
        AssertEqual("Packs/MyPack", KeyValueFile.Get(ok.Meta!, "ftmOwner.1"), "second FTM owner path metadata");
    }

    private static void ResignMetaAndReady(string genDir, Dictionary<string, string> meta)
    {
        string metaPath = Path.Combine(genDir, GenerationFiles.MetaFileName);
        FileOps.WriteAllBytesDurable(metaPath, KeyValueFile.SerializeToBytes(meta));
        Dictionary<string, string> ready = KeyValueFile.ReadFile(Path.Combine(genDir, GenerationFiles.ReadyFileName));
        ready["metaSha256"] = Hashing.Sha256Hex(File.ReadAllBytes(metaPath));
        FileOps.WriteAllBytesDurable(Path.Combine(genDir, GenerationFiles.ReadyFileName), KeyValueFile.SerializeToBytes(ready));
    }

    private static void TestDynamicLocationSidecarTamper()
    {
        string dir = NewDir("dynamic-sidecar-tamper");
        GenerationBuild build = Build(Slot, "n-sidecar", "t-sidecar");
        string genDir = Path.Combine(dir, "gen");
        WriteStaging(genDir, build);
        string sidecar = Path.Combine(genDir, GenerationFiles.DynamicLocationsFileName);
        File.WriteAllText(sidecar, "<SaveGame><locations><Changed /></locations></SaveGame>");
        GenerationVerifyResult result = GenerationVerifier.Verify(genDir, Slot);
        Assert(!result.Ok, "tampered dynamic sidecar must be rejected");
        AssertEqual("hash-mismatch", result.Code, "dynamic sidecar hash mismatch code");
    }

    private static void TestDynamicLocationDtoIdentityTamper()
    {
        string dir = NewDir("dynamic-dto-identity");
        GenerationBuild build = Build(Slot, "n-dto-identity", "t-dto-identity");
        string genDir = Path.Combine(dir, "gen");
        WriteStaging(genDir, build);
        string sidecar = Path.Combine(genDir, GenerationFiles.DynamicLocationsFileName);
        byte[] wrongIdentity = CreateTestDungeonDocument(saveId: 987654321).Serialize();
        File.WriteAllBytes(sidecar, wrongIdentity);
        Dictionary<string, string> meta = KeyValueFile.ReadFile(Path.Combine(genDir, GenerationFiles.MetaFileName));
        meta["dynamicLocationsSha256"] = Hashing.Sha256Hex(wrongIdentity);
        meta["dynamicLocationsSize"] = wrongIdentity.LongLength.ToString(System.Globalization.CultureInfo.InvariantCulture);
        FileOps.WriteAllBytesDurable(Path.Combine(genDir, GenerationFiles.MetaFileName), KeyValueFile.SerializeToBytes(meta));
        Dictionary<string, string> ready = KeyValueFile.ReadFile(Path.Combine(genDir, GenerationFiles.ReadyFileName));
        ready["dynamicLocationsSha256"] = meta["dynamicLocationsSha256"];
        ready["dynamicLocationsSize"] = meta["dynamicLocationsSize"];
        ready["metaSha256"] = Hashing.Sha256Hex(File.ReadAllBytes(Path.Combine(genDir, GenerationFiles.MetaFileName)));
        FileOps.WriteAllBytesDurable(Path.Combine(genDir, GenerationFiles.ReadyFileName), KeyValueFile.SerializeToBytes(ready));
        GenerationVerifyResult result = GenerationVerifier.Verify(genDir, Slot);
        Assert(!result.Ok, "DTO for a different save identity must be rejected");
        AssertEqual("dto-identity-mismatch", result.Code, "wrong DTO save identity code");
    }
    private static void TestLegacyGenerationVerify()
    {
        string dir = NewDir("legacy-runtime");
        string genDir = Path.Combine(dir, "gen");
        GenerationBuild build = Build(Slot, "n1", "t1");
        WriteStaging(genDir, build);
        Dictionary<string, string> meta = KeyValueFile.ReadFile(Path.Combine(genDir, GenerationFiles.MetaFileName));
        foreach (string key in new[] { "runtimeStateVersion", "timeOfDay", "locationName", "playerX", "playerY", "facingDirection", "ftmOwnerCount", "ftmOwner.0", "ftmOwner.1" })
        {
            meta.Remove(key);
        }
        meta["format"] = "1";
        Dictionary<string, string> legacyReady = KeyValueFile.ReadFile(Path.Combine(genDir, GenerationFiles.ReadyFileName));
        legacyReady["format"] = "1";
        FileOps.WriteAllBytesDurable(Path.Combine(genDir, GenerationFiles.ReadyFileName), KeyValueFile.SerializeToBytes(legacyReady));
        ResignMetaAndReady(genDir, meta);
        GenerationVerifyResult result = GenerationVerifier.Verify(genDir, Slot);
        Assert(result.Ok, "legacy generation remains loadable: " + result.Code + " " + result.Error);
    }

    private static void TestInvalidRuntimeMetadataRejected()
    {
        string dir = NewDir("invalid-runtime");
        string genDir = Path.Combine(dir, "gen");
        GenerationBuild build = Build(Slot, "n1", "t1");
        WriteStaging(genDir, build);
        Dictionary<string, string> meta = KeyValueFile.ReadFile(Path.Combine(genDir, GenerationFiles.MetaFileName));
        meta["timeOfDay"] = "300";
        ResignMetaAndReady(genDir, meta);
        GenerationVerifyResult result = GenerationVerifier.Verify(genDir, Slot);
        Assert(!result.Ok, "invalid runtime state must be rejected");
        AssertEqual("runtime-state-invalid", result.Code, "runtime state error code");
    }

    private static void TestIncompleteDungeonAuditRejected()
    {
        string dir = NewDir("incomplete-dungeon-audit");
        string genDir = Path.Combine(dir, "gen");
        GenerationBuild build = Build(Slot, "n1", "t1");
        WriteStaging(genDir, build);
        Dictionary<string, string> meta = KeyValueFile.ReadFile(Path.Combine(genDir, GenerationFiles.MetaFileName));
        meta["dungeonAuditVersion"] = "1";
        meta["dungeonAuditCount"] = "1";
        // The declared record is intentionally absent.
        ResignMetaAndReady(genDir, meta);
        GenerationVerifyResult result = GenerationVerifier.Verify(genDir, Slot);
        Assert(!result.Ok, "missing dungeon audit record must be rejected");
        AssertEqual("dungeon-audit-invalid", result.Code, "dungeon audit metadata error code");
    }

    private static void TestFormat2MissingRuntimeStateRejected()
    {
        string dir = NewDir("format2-missing-runtime-state");
        string genDir = Path.Combine(dir, "gen");
        GenerationBuild build = Build(Slot, "n1", "t1");
        WriteStaging(genDir, build);
        Dictionary<string, string> meta = KeyValueFile.ReadFile(Path.Combine(genDir, GenerationFiles.MetaFileName));
        foreach (string key in new[] { "runtimeStateVersion", "timeOfDay", "locationName", "playerX", "playerY", "facingDirection" })
        {
            meta.Remove(key);
        }
        ResignMetaAndReady(genDir, meta);
        GenerationVerifyResult result = GenerationVerifier.Verify(genDir, Slot);
        Assert(!result.Ok, "format 2 must require runtime state");
        AssertEqual("runtime-state-invalid", result.Code, "missing runtime state error code");
    }

    private static void TestInvalidFtmOwnerCountRejected()
    {
        string dir = NewDir("invalid-ftm-owner-count");
        string genDir = Path.Combine(dir, "gen");
        GenerationBuild build = Build(Slot, "n1", "t1");
        WriteStaging(genDir, build);
        Dictionary<string, string> meta = KeyValueFile.ReadFile(Path.Combine(genDir, GenerationFiles.MetaFileName));
        meta["ftmOwnerCount"] = "-1";
        ResignMetaAndReady(genDir, meta);
        GenerationVerifyResult result = GenerationVerifier.Verify(genDir, Slot);
        Assert(!result.Ok, "negative FTM owner count must be rejected");
        AssertEqual("ftm-owner-count-invalid", result.Code, "FTM owner count error code");
    }

    private static void TestUnsafeFtmOwnerPathRejected()
    {
        string dir = NewDir("unsafe-ftm-owner-path");
        string genDir = Path.Combine(dir, "gen");
        GenerationBuild build = Build(Slot, "n1", "t1");
        WriteStaging(genDir, build);
        Dictionary<string, string> meta = KeyValueFile.ReadFile(Path.Combine(genDir, GenerationFiles.MetaFileName));
        meta["ftmOwner.0"] = "../outside";
        ResignMetaAndReady(genDir, meta);
        GenerationVerifyResult result = GenerationVerifier.Verify(genDir, Slot);
        Assert(!result.Ok, "traversal owner path must be rejected");
        AssertEqual("ftm-owner-path-invalid", result.Code, "FTM owner path error code");
    }

    private static void TestWrongRootRejected()
    {
        string dir = NewDir("wrongroot");
        string genDir = Path.Combine(dir, "gen");
        GenerationBuild build = Build(Slot, "n1", "t1");
        WriteStaging(genDir, build);

        // Re-sign SaveGameInfo with a different root and valid hashes: only the root check can catch it.
        string infoPath = Path.Combine(genDir, "SaveGameInfo");
        byte[] wrong = Encoding.UTF8.GetBytes("<SaveGameInfo><name>Bob</name></SaveGameInfo>");
        File.WriteAllBytes(infoPath, wrong);
        Dictionary<string, string> meta = KeyValueFile.ReadFile(Path.Combine(genDir, GenerationFiles.MetaFileName));
        string infoSha = Hashing.Sha256Hex(wrong);
        meta["infoSha256"] = infoSha;
        meta["infoSize"] = wrong.LongLength.ToString();
        string metaPath = Path.Combine(genDir, GenerationFiles.MetaFileName);
        FileOps.WriteAllBytesDurable(metaPath, KeyValueFile.SerializeToBytes(meta));
        Dictionary<string, string> ready = KeyValueFile.ReadFile(Path.Combine(genDir, GenerationFiles.ReadyFileName));
        ready["metaSha256"] = Hashing.Sha256Hex(File.ReadAllBytes(metaPath));
        ready["infoSha256"] = infoSha;
        ready["infoSize"] = wrong.LongLength.ToString();
        FileOps.WriteAllBytesDurable(Path.Combine(genDir, GenerationFiles.ReadyFileName), KeyValueFile.SerializeToBytes(ready));

        GenerationVerifyResult result = GenerationVerifier.Verify(genDir, Slot);
        Assert(!result.Ok, "wrong info root rejected");
        AssertEqual("xml-invalid", result.Code, "code");

        // Build itself refuses wrong roots up front.
        byte[] data = Encoding.UTF8.GetBytes("<SaveGame/>");
        var summary = new GenerationSummary { DataProbe = XmlRootProbe.Probe(data), InfoProbe = XmlRootProbe.Probe(Encoding.UTF8.GetBytes("<SaveGameInfo/>")) };
        AssertThrows<InvalidOperationException>(() => GenerationFiles.Build(Slot, "n", "t", data, Encoding.UTF8.GetBytes("<SaveGameInfo/>"), Array.Empty<byte>(), new FtmSidecarSet(), summary), "Build rejects wrong info root");
    }

    private static void TestCommitFirst()
    {
        string dir = NewDir("first");
        var store = new SlotStore(dir);
        CommitResult r = store.Commit(Slot, Build(Slot, "n1", "t1"), "t1", "n1", false);
        Assert(r.Ok, "commit ok: " + r.Error);
        AssertEqual("none", r.Action, "first action");
        Assert(r.Committed, "committed flag");
        GenerationVerifyResult active = GenerationVerifier.Verify(store.ActiveDir(Slot), Slot);
        Assert(active.Ok && active.Nonce == "n1", "active verify");
        Assert(!Directory.Exists(store.PreviousDir(Slot)), "no previous");
        Assert(!Directory.Exists(store.StagingDir(Slot)), "staging removed");
        Assert(!File.Exists(store.JournalPath(Slot)), "journal removed");
        Assert(Directory.Exists(store.ModDataRoot), "ModData namespace created");
        Assert(Directory.Exists(store.WorldStateRoot), "WorldState namespace created");
        Assert(Directory.Exists(store.DiagnosticsRoot), "Diagnostics namespace created");
        Assert(Directory.Exists(store.TransactionsRoot), "Transactions namespace created");
        AssertEqual(0, active.FtmEntries.Count, "empty ftm entries");
    }

    private static void TestCommitRotate()
    {
        string dir;
        SlotStore store = NewStoreWithTwoGenerations("rotate", out dir);
        GenerationVerifyResult active = GenerationVerifier.Verify(store.ActiveDir(Slot), Slot);
        GenerationVerifyResult previous = GenerationVerifier.Verify(store.PreviousDir(Slot), Slot);
        Assert(active.Ok && active.Nonce == "n2", "active is n2");
        Assert(previous.Ok && previous.Nonce == "n1", "previous is n1");
        CommitResult r3 = store.Commit(Slot, Build(Slot, "n3", "t3", "<SaveGame><day>3</day></SaveGame>"), "t3", "n3", false);
        Assert(r3.Ok, "third commit: " + r3.Error);
        AssertEqual("rotate", r3.Action, "rotate action");
        GenerationVerifyResult a3 = GenerationVerifier.Verify(store.ActiveDir(Slot), Slot);
        GenerationVerifyResult p3 = GenerationVerifier.Verify(store.PreviousDir(Slot), Slot);
        Assert(a3.Ok && a3.Nonce == "n3", "active n3");
        Assert(p3.Ok && p3.Nonce == "n2", "previous n2");
        Assert(!Directory.Exists(store.StagingDir(Slot)), "staging gone");
        Assert(!File.Exists(store.JournalPath(Slot)), "journal gone");
        AssertEqual(0, Directory.GetDirectories(store.TrashRoot).Length, "trash cleaned");
        Assert(!File.Exists(Path.Combine(store.PreviousDir(Slot), "QuickSave.meta.old")), "sanity");
    }

    private static void TestDiscardCommit()
    {
        string dir;
        SlotStore store = NewStoreWithTwoGenerations("discard", out dir);
        string active = store.ActiveDir(Slot);
        File.WriteAllBytes(Path.Combine(active, GenerationFiles.DataFileName(Slot)), Encoding.UTF8.GetBytes("garbage"));
        GenerationVerifyResult damaged = GenerationVerifier.Verify(active, Slot);
        Assert(!damaged.Ok, "active is damaged");
        CommitResult r = store.Commit(Slot, Build(Slot, "n3", "t3", "<SaveGame><day>3</day></SaveGame>"), "t3", "n3", false);
        Assert(r.Ok, "commit over damaged active: " + r.Error);
        AssertEqual("discard", r.Action, "discard action");
        GenerationVerifyResult a = GenerationVerifier.Verify(store.ActiveDir(Slot), Slot);
        Assert(a.Ok && a.Nonce == "n3", "new active valid");
        GenerationVerifyResult p = GenerationVerifier.Verify(store.PreviousDir(Slot), Slot);
        Assert(p.Ok && p.Nonce == "n1", "previous kept");
        string[] corrupt = Directory.GetDirectories(store.CorruptRoot);
        AssertEqual(1, corrupt.Length, "damaged active kept in corrupt");
        AssertEqual("garbage", File.ReadAllText(Path.Combine(corrupt[0], GenerationFiles.DataFileName(Slot))), "corrupt content preserved");
        Assert(!File.Exists(store.JournalPath(Slot)), "journal gone");
        AssertEqual(0, Directory.GetDirectories(store.TrashRoot).Length, "trash cleaned");
    }

    private static void TestRecoverPrepared()
    {
        string dir = NewDir("prepared");
        var store = new SlotStore(dir);
        store.EnsureLayout();
        string staging = store.StagingDir(Slot);
        WriteStaging(staging, Build(Slot, "n1", "t1"));
        var journal = new Dictionary<string, string>
        {
            ["format"] = "1",
            ["kind"] = "transaction",
            ["slot"] = Slot,
            ["txId"] = "t1",
            ["nonce"] = "n1",
            ["phase"] = "PREPARED",
            ["stagingDir"] = store.Rel(staging),
            ["activeDir"] = store.Rel(store.ActiveDir(Slot)),
            ["previousDir"] = store.Rel(store.PreviousDir(Slot)),
        };
        KeyValueFile.WriteAtomic(store.JournalPath(Slot), journal);
        RecoveryResult r = store.RecoverSlot(Slot, false);
        Assert(r.Ok, "recovery ok");
        Assert(r.Changed, "recovery changed something");
        Assert(!Directory.Exists(staging), "staging removed");
        Assert(!File.Exists(store.JournalPath(Slot)), "journal removed");
        Assert(!Directory.Exists(store.ActiveDir(Slot)), "active untouched/absent");
        AssertEqual(0, Directory.GetDirectories(store.TrashRoot).Length, "prepared staging deleted from trash");
    }

    private static void TestOrphanStaging()
    {
        string dir = NewDir("orphan");
        var store = new SlotStore(dir);
        store.EnsureLayout();
        WriteStaging(store.StagingDir(Slot), Build(Slot, "n1", "t1"));
        Assert(!File.Exists(store.JournalPath(Slot)), "no journal");
        RecoveryResult r = store.RecoverSlot(Slot, false);
        Assert(r.Ok && r.Changed, "orphan cleaned");
        Assert(!Directory.Exists(store.StagingDir(Slot)), "staging removed");
    }

    private static void TestRollForwardBeforeMoves()
    {
        string dir;
        SlotStore store = NewStoreWithTwoGenerations("rf0", out dir);
        string active = store.ActiveDir(Slot);
        string previous = store.PreviousDir(Slot);
        string staging = store.StagingDir(Slot);
        GenerationBuild n3 = Build(Slot, "n3", "t3", "<SaveGame><day>3</day></SaveGame>");
        WriteStaging(staging, n3);
        string trashPrev = store.Rel(Path.Combine(store.TrashRoot, "n3-prev"));
        KeyValueFile.WriteAtomic(store.JournalPath(Slot), CommittingJournal(store, Slot, "n3", "t3", n3, "rotate", true, true, trashPrev, string.Empty));
        RecoveryResult r = store.RecoverSlot(Slot, false);
        Assert(r.Ok, "recover ok: " + r.Summary);
        AssertEqual("n3", GenerationVerifier.Verify(active, Slot).Nonce, "active n3");
        AssertEqual("n2", GenerationVerifier.Verify(previous, Slot).Nonce, "previous n2");
        Assert(!Directory.Exists(staging), "staging moved");
        Assert(!File.Exists(store.JournalPath(Slot)), "journal gone");
        Assert(!Directory.Exists(store.Abs(trashPrev)), "previous stash removed");
    }

    private static void TestRollForwardAfterPrevStash()
    {
        string dir;
        SlotStore store = NewStoreWithTwoGenerations("rf1", out dir);
        string active = store.ActiveDir(Slot);
        string previous = store.PreviousDir(Slot);
        string staging = store.StagingDir(Slot);
        GenerationBuild n3 = Build(Slot, "n3", "t3", "<SaveGame><day>3</day></SaveGame>");
        WriteStaging(staging, n3);
        string trashPrevAbs = Path.Combine(store.TrashRoot, "n3-prev");
        FileOps.MoveDirectory(previous, trashPrevAbs);
        string trashPrevRel = store.Rel(trashPrevAbs);
        KeyValueFile.WriteAtomic(store.JournalPath(Slot), CommittingJournal(store, Slot, "n3", "t3", n3, "rotate", true, true, trashPrevRel, string.Empty));
        Assert(GenerationVerifier.Verify(previous, Slot).Code == "missing", "previous stashed");
        RecoveryResult r = store.RecoverSlot(Slot, false);
        Assert(r.Ok, "recover ok: " + r.Summary);
        AssertEqual("n3", GenerationVerifier.Verify(active, Slot).Nonce, "active n3");
        AssertEqual("n2", GenerationVerifier.Verify(previous, Slot).Nonce, "previous n2");
        Assert(!Directory.Exists(trashPrevAbs), "previous stash cleaned");
        Assert(!File.Exists(store.JournalPath(Slot)), "journal gone");
    }

    private static void TestRollForwardAfterActiveRotate()
    {
        string dir;
        SlotStore store = NewStoreWithTwoGenerations("rf2", out dir);
        string active = store.ActiveDir(Slot);
        string previous = store.PreviousDir(Slot);
        string staging = store.StagingDir(Slot);
        GenerationBuild n3 = Build(Slot, "n3", "t3", "<SaveGame><day>3</day></SaveGame>");
        WriteStaging(staging, n3);
        string trashPrevAbs = Path.Combine(store.TrashRoot, "n3-prev");
        FileOps.MoveDirectory(previous, trashPrevAbs);
        FileOps.MoveDirectory(active, previous);
        string trashPrevRel = store.Rel(trashPrevAbs);
        KeyValueFile.WriteAtomic(store.JournalPath(Slot), CommittingJournal(store, Slot, "n3", "t3", n3, "rotate", true, true, trashPrevRel, string.Empty));
        RecoveryResult r = store.RecoverSlot(Slot, false);
        Assert(r.Ok, "recover ok: " + r.Summary);
        AssertEqual("n3", GenerationVerifier.Verify(active, Slot).Nonce, "active n3");
        AssertEqual("n2", GenerationVerifier.Verify(previous, Slot).Nonce, "previous n2");
        Assert(!Directory.Exists(staging), "staging moved");
        Assert(!Directory.Exists(trashPrevAbs), "previous stash cleaned");
        Assert(!File.Exists(store.JournalPath(Slot)), "journal gone");
    }

    private static void TestRecoveryAlreadyCommitted()
    {
        string dir;
        SlotStore store = NewStoreWithTwoGenerations("rf3", out dir);
        GenerationBuild n3 = Build(Slot, "n3", "t3", "<SaveGame><day>3</day></SaveGame>");
        CommitResult r3 = store.Commit(Slot, n3, "t3", "n3", false);
        Assert(r3.Ok, "commit n3");
        // Simulate a crash that left the COMMITTING journal behind after the new active was sealed.
        string trashPrevRel = store.Rel(Path.Combine(store.TrashRoot, "n3-prev-extra"));
        KeyValueFile.WriteAtomic(store.JournalPath(Slot), CommittingJournal(store, Slot, "n3", "t3", n3, "rotate", true, true, trashPrevRel, string.Empty));
        RecoveryResult r = store.RecoverSlot(Slot, false);
        Assert(r.Ok && r.Changed, "recovery finalizes: " + r.Summary);
        AssertEqual("n3", GenerationVerifier.Verify(store.ActiveDir(Slot), Slot).Nonce, "active n3");
        Assert(!File.Exists(store.JournalPath(Slot)), "journal gone");
    }

    private static void TestRollbackInvalidStaging()
    {
        string dir;
        SlotStore store = NewStoreWithTwoGenerations("rb1", out dir);
        string active = store.ActiveDir(Slot);
        string previous = store.PreviousDir(Slot);
        string staging = store.StagingDir(Slot);
        GenerationBuild n3 = Build(Slot, "n3", "t3", "<SaveGame><day>3</day></SaveGame>");
        WriteStaging(staging, n3);
        File.WriteAllBytes(Path.Combine(staging, GenerationFiles.DataFileName(Slot)), Encoding.UTF8.GetBytes("damaged staging"));
        string trashPrevAbs = Path.Combine(store.TrashRoot, "n3-prev");
        FileOps.MoveDirectory(previous, trashPrevAbs);
        KeyValueFile.WriteAtomic(store.JournalPath(Slot), CommittingJournal(store, Slot, "n3", "t3", n3, "rotate", true, true, store.Rel(trashPrevAbs), string.Empty));
        RecoveryResult r = store.RecoverSlot(Slot, false);
        Assert(r.Ok, "recover ok: " + r.Summary);
        AssertEqual("n2", GenerationVerifier.Verify(active, Slot).Nonce, "active stays n2");
        AssertEqual("n1", GenerationVerifier.Verify(previous, Slot).Nonce, "previous restored n1");
        Assert(!Directory.Exists(staging), "staging removed");
        Assert(!Directory.Exists(trashPrevAbs), "trash restored");
        Assert(!File.Exists(store.JournalPath(Slot)), "journal gone");
    }

    private static void TestRollbackAfterActiveRotate()
    {
        string dir;
        SlotStore store = NewStoreWithTwoGenerations("rb2", out dir);
        string active = store.ActiveDir(Slot);
        string previous = store.PreviousDir(Slot);
        string staging = store.StagingDir(Slot);
        GenerationBuild n3 = Build(Slot, "n3", "t3", "<SaveGame><day>3</day></SaveGame>");
        WriteStaging(staging, n3);
        File.WriteAllBytes(Path.Combine(staging, GenerationFiles.DataFileName(Slot)), Encoding.UTF8.GetBytes("damaged staging"));
        string trashPrevAbs = Path.Combine(store.TrashRoot, "n3-prev");
        FileOps.MoveDirectory(previous, trashPrevAbs);
        FileOps.MoveDirectory(active, previous);
        KeyValueFile.WriteAtomic(store.JournalPath(Slot), CommittingJournal(store, Slot, "n3", "t3", n3, "rotate", true, true, store.Rel(trashPrevAbs), string.Empty));
        Assert(!Directory.Exists(active), "active missing in crash state");
        RecoveryResult r = store.RecoverSlot(Slot, false);
        Assert(r.Ok, "recover ok: " + r.Summary);
        AssertEqual("n2", GenerationVerifier.Verify(active, Slot).Nonce, "active restored n2");
        AssertEqual("n1", GenerationVerifier.Verify(previous, Slot).Nonce, "previous restored n1");
        Assert(!Directory.Exists(staging), "staging removed");
        Assert(!File.Exists(store.JournalPath(Slot)), "journal gone");
    }

    private static void TestRollbackDiscard()
    {
        string dir;
        SlotStore store = NewStoreWithTwoGenerations("rb3", out dir);
        string active = store.ActiveDir(Slot);
        string previous = store.PreviousDir(Slot);
        string staging = store.StagingDir(Slot);
        // Make the active generation invalid.
        File.WriteAllBytes(Path.Combine(active, GenerationFiles.DataFileName(Slot)), Encoding.UTF8.GetBytes("bad active"));
        Assert(GenerationVerifier.Verify(active, Slot).Code == "hash-mismatch", "active hash mismatch");
        GenerationBuild n3 = Build(Slot, "n3", "t3", "<SaveGame><day>3</day></SaveGame>");
        WriteStaging(staging, n3);
        File.WriteAllBytes(Path.Combine(staging, GenerationFiles.DataFileName(Slot)), Encoding.UTF8.GetBytes("damaged staging"));
        string corruptRel = store.Rel(Path.Combine(store.CorruptRoot, "t3-corrupt"));
        KeyValueFile.WriteAtomic(store.JournalPath(Slot), CommittingJournal(store, Slot, "n3", "t3", n3, "discard", false, false, string.Empty, corruptRel));
        RecoveryResult r = store.RecoverSlot(Slot, false);
        Assert(r.Ok, "recover ok: " + r.Summary);
        Assert(!GenerationVerifier.Verify(active, Slot).Exists, "invalid active moved to corrupt, none left");
        AssertEqual("n1", GenerationVerifier.Verify(previous, Slot).Nonce, "previous untouched");
        Assert(Directory.GetDirectories(store.CorruptRoot).Length == 1, "one corrupt folder");
        Assert(!Directory.Exists(staging), "staging removed");
        Assert(!File.Exists(store.JournalPath(Slot)), "journal gone");
        LoadSelection selection = store.SelectForLoad(Slot, false);
        AssertEqual("previous", selection.Kind, "load falls back to previous");
        AssertEqual("n1", selection.Generation!.Nonce, "previous generation n1");
    }

    private static void TestUnreadableJournal()
    {
        string dir = NewDir("badjournal");
        var store = new SlotStore(dir);
        CommitResult r1 = store.Commit(Slot, Build(Slot, "n1", "t1"), "t1", "n1", false);
        Assert(r1.Ok, "setup commit");
        File.WriteAllText(store.JournalPath(Slot), "this is not a journal\n===\n");
        RecoveryResult r = store.RecoverSlot(Slot, false);
        Assert(r.Ok, "recovery ok: " + r.Summary);
        Assert(!File.Exists(store.JournalPath(Slot)), "journal moved away");
        Assert(Directory.GetDirectories(store.QuarantineRoot).Length == 1, "journal quarantined");
        AssertEqual("n1", GenerationVerifier.Verify(store.ActiveDir(Slot), Slot).Nonce, "active untouched");
        string[] quarantined = Directory.GetFiles(Directory.GetDirectories(store.QuarantineRoot)[0]);
        Assert(quarantined.Length == 1 && File.ReadAllText(quarantined[0]).Contains("not a journal", StringComparison.Ordinal), "quarantined journal preserved");
    }

    private static void TestUnreadableJournalPromote()
    {
        string dir = NewDir("badjournal2");
        var store = new SlotStore(dir);
        Assert(store.Commit(Slot, Build(Slot, "n1", "t1"), "t1", "n1", false).Ok, "setup c1");
        Assert(store.Commit(Slot, Build(Slot, "n2", "t2", "<SaveGame><day>2</day></SaveGame>"), "t2", "n2", false).Ok, "setup c2");
        // Crash-like state: active is gone, previous (n1) is valid, journal is garbage.
        FileOps.TryDeleteDirectory(store.ActiveDir(Slot));
        File.WriteAllText(store.JournalPath(Slot), "garbage journal");
        RecoveryResult r = store.RecoverSlot(Slot, false);
        Assert(r.Ok, "recovery ok: " + r.Summary);
        AssertEqual("n1", GenerationVerifier.Verify(store.ActiveDir(Slot), Slot).Nonce, "previous promoted to active");
        Assert(!File.Exists(store.JournalPath(Slot)), "journal quarantined");
        Assert(!Directory.Exists(store.PreviousDir(Slot)), "previous moved");
    }

    private static void TestLoadSelection()
    {
        string dir = NewDir("select");
        var store = new SlotStore(dir);
        AssertEqual("nosave", store.SelectForLoad(Slot, false).Kind, "fresh is nosave");
        Assert(store.Commit(Slot, Build(Slot, "n1", "t1"), "t1", "n1", false).Ok, "c1");
        LoadSelection s1 = store.SelectForLoad(Slot, false);
        AssertEqual("active", s1.Kind, "active selected");
        AssertEqual("n1", s1.Generation!.Nonce, "active nonce");
        Assert(store.Commit(Slot, Build(Slot, "n2", "t2", "<SaveGame><day>2</day></SaveGame>"), "t2", "n2", false).Ok, "c2");
        // Damage the active generation; load must fall back to previous without mutating folders.
        string active = store.ActiveDir(Slot);
        File.WriteAllBytes(Path.Combine(active, GenerationFiles.ReadyFileName), Encoding.UTF8.GetBytes("ready=0\n"));
        LoadSelection s2 = store.SelectForLoad(Slot, false);
        AssertEqual("previous", s2.Kind, "previous selected after active damage");
        AssertEqual("n1", s2.Generation!.Nonce, "previous nonce");
        Assert(Directory.Exists(active), "damaged active left in place for inspection");
        AssertEqual("bad", File.ReadAllText(Path.Combine(active, GenerationFiles.ReadyFileName)) == "ready=0\n" ? "bad" : "ok", "active untouched");
    }

    private static void TestLoadSelectionFailure()
    {
        string dir = NewDir("selectfail");
        var store = new SlotStore(dir);
        Assert(store.Commit(Slot, Build(Slot, "n1", "t1"), "t1", "n1", false).Ok, "c1");
        File.WriteAllText(Path.Combine(store.ActiveDir(Slot), GenerationFiles.DataFileName(Slot)), "corrupt");
        LoadSelection onlyActive = store.SelectForLoad(Slot, false);
        AssertEqual("corrupt", onlyActive.Kind, "corrupt when no fallback");
        Assert(onlyActive.Error.Contains("hash-mismatch", StringComparison.Ordinal), "error detail: " + onlyActive.Error);
        // Both generations damaged: keep two valid commits (n1 in previous, n2 active), then corrupt both.
        // (A second commit on top of an already damaged active takes the 'discard' path and leaves no previous.)
        Assert(store.Commit(Slot, Build(Slot, "n2", "t2", "<SaveGame><day>2</day></SaveGame>"), "t2", "n2", false).Ok, "c2");
        Assert(store.Commit(Slot, Build(Slot, "n3", "t3", "<SaveGame><day>3</day></SaveGame>"), "t3", "n3", false).Ok, "c3");
        Assert(Directory.Exists(store.PreviousDir(Slot)), "previous exists after rotation");
        File.WriteAllText(Path.Combine(store.ActiveDir(Slot), GenerationFiles.DataFileName(Slot)), "corrupt3");
        File.WriteAllText(Path.Combine(store.PreviousDir(Slot), GenerationFiles.DataFileName(Slot)), "corrupt2");
        LoadSelection both = store.SelectForLoad(Slot, false);
        AssertEqual("corrupt", both.Kind, "both damaged");
        Assert(both.Error.Contains("active: hash-mismatch", StringComparison.Ordinal) && both.Error.Contains("previous: hash-mismatch", StringComparison.Ordinal), "both errors reported: " + both.Error);
        // Selection never repairs or deletes the damaged generations; files stay for inspection.
        Assert(File.ReadAllText(Path.Combine(store.ActiveDir(Slot), GenerationFiles.DataFileName(Slot))) == "corrupt3", "active untouched");
        Assert(File.ReadAllText(Path.Combine(store.PreviousDir(Slot), GenerationFiles.DataFileName(Slot))) == "corrupt2", "previous untouched");
    }

    private static void TestModsRootResolutionNestedQuickSave()
    {
        string dir = NewDir("nested-quicksave-mods-root");
        string outerMods = Path.Combine(dir, "Mods");
        Directory.CreateDirectory(outerMods);
        MakeFtmTree(outerMods, Slot);

        string innerMods = Path.Combine(outerMods, "Mods");
        string quickSaveDir = Path.Combine(innerMods, "QuickSave");
        Directory.CreateDirectory(quickSaveDir);

        string? resolved = ModsRootResolver.Resolve(new[] { innerMods, outerMods }, false);
        AssertEqual(Path.GetFullPath(outerMods), resolved,
            "the outer Mods root containing FTM manifests must win over the nearer empty Mods folder");

        string normalMods = Path.Combine(dir, "NormalInstall", "Mods");
        Directory.CreateDirectory(normalMods);
        MakeFtmTree(normalMods, Slot);
        string? normalResolved = ModsRootResolver.Resolve(new[] { normalMods }, false);
        AssertEqual(Path.GetFullPath(normalMods), normalResolved,
            "a normal Mods/QuickSave installation must still resolve its single Mods root");

        string emptyInner = Path.Combine(dir, "Empty", "Mods");
        string emptyOuter = Path.Combine(dir, "Empty", "ParentMods");
        Directory.CreateDirectory(emptyInner);
        Directory.CreateDirectory(emptyOuter);
        string? fallback = ModsRootResolver.Resolve(new[] { emptyInner, emptyOuter }, false);
        AssertEqual(Path.GetFullPath(emptyInner), fallback,
            "when no FTM manifests exist, retain nearest existing candidate so the caller's fail-closed guard remains authoritative");
    }

    private static void TestFtmDiscovery()
    {
        string dir = NewDir("ftmdisc");
        string mods = Path.Combine(dir, "Mods");
        Directory.CreateDirectory(mods);
        MakeFtmTree(mods, Slot);
        string malformedMod = Path.Combine(mods, "MalformedManifestMod");
        Directory.CreateDirectory(malformedMod);
        File.WriteAllText(Path.Combine(malformedMod, "manifest.json"), "{not-json");
        List<string> owners = FtmSidecarStore.FindFtmOwners(mods, true);
        AssertEqual(2, owners.Count, "two FTM owners found");
        AssertEqual("FarmTypeManager", owners[0], "FTM mod owner");
        AssertEqual("Packs/MyPack", owners[1], "content pack owner");
        FtmSidecarSet set = FtmSidecarStore.CaptureLive(mods, owners, Slot + FtmSidecarStore.Suffix, false);
        AssertEqual(2, set.Entries.Count, "captured only QuickSave sidecars");
        AssertEqual("FarmTypeManager", set.Entries[0].Owner, "entry 0 owner");
        AssertEqual(Slot + "_QuickSave_SaveData.save", set.Entries[0].FileName, "entry 0 file");
        AssertEqual("Packs/MyPack", set.Entries[1].Owner, "entry 1 owner");
        Assert(set.Entries[0].Sha256.Length == 64, "sha recorded");
        AssertEqual(0, FtmSidecarStore.FindFtmOwners(Path.Combine(dir, "does-not-exist"), false).Count, "missing root");
    }

    private static void TestFtmRuntimeOwnerResolverActiveOwners()
    {
        string dir = NewDir("ftm-runtime-active-owners");
        string mods = Path.Combine(dir, "Mods");
        Directory.CreateDirectory(mods);
        MakeFtmTree(mods, Slot);

        string inactive = Path.Combine(mods, "Packs", "InactivePack");
        Directory.CreateDirectory(inactive);
        File.WriteAllText(Path.Combine(inactive, "manifest.json"),
            "{\"Name\":\"Inactive pack\",\"UniqueID\":\"tester.Inactive\",\"ContentPackFor\":{\"UniqueID\":\"Esca.FarmTypeManager\"},}");

        List<string> discovered = FtmSidecarStore.FindFtmOwners(mods, false);
        AssertEqual(3, discovered.Count, "FTM core and both installed packs are discovered");

        var runtime = new FtmRuntimeOwnerSourceStub(new[]
        {
            new FtmFarmDataStub { Pack = null },
            new FtmFarmDataStub
            {
                Pack = new FtmPackStub
                {
                    Manifest = new FtmManifestStub { UniqueID = "TESTER.MYPACK" }
                }
            }
        });
        FtmRuntimeOwnerResolution resolution = FtmRuntimeOwnerResolver.Resolve(mods, discovered, runtime, false);
        Assert(resolution.IsResolved, "runtime owner mapping resolves: " + resolution.Error);
        AssertEqual(2, resolution.ActiveOwnerPaths.Count, "only two active FarmData owners are returned");
        AssertEqual("FarmTypeManager", resolution.ActiveOwnerPaths[0], "local FTM FarmData maps to FTM manifest");
        AssertEqual("Packs/MyPack", resolution.ActiveOwnerPaths[1], "active content pack maps by manifest UniqueID");
        Assert(!resolution.ActiveOwnerPaths.Contains("Packs/InactivePack"), "installed but inactive pack is excluded");

        FtmStateAssessment assessment = FtmStateVerifier.Assess(
            enabled: true,
            modsRootAvailable: true,
            savedOwnerPaths: resolution.ActiveOwnerPaths,
            savedOwnerCount: 2,
            expectedSidecarCount: 2,
            currentOwnerPaths: discovered,
            restoredSidecarCount: 2,
            skippedSidecarCount: 0,
            ftmRuntimeLoaded: true,
            currentActiveOwnerPaths: resolution.ActiveOwnerPaths,
            activeOwnersResolved: resolution.IsResolved,
            compareOwnerPaths: true);
        Assert(assessment.IsComplete, "runtime-active owner set can verify complete sidecar coverage: " + assessment.Reason);
    }

    private static void TestFtmRuntimeOwnerResolverFailClosed()
    {
        string dir = NewDir("ftm-runtime-owner-fail-closed");
        string mods = Path.Combine(dir, "Mods");
        Directory.CreateDirectory(mods);
        MakeFtmTree(mods, Slot);
        List<string> discovered = FtmSidecarStore.FindFtmOwners(mods, false);

        var unknownOwner = new FtmRuntimeOwnerSourceStub(new[]
        {
            new FtmFarmDataStub
            {
                Pack = new FtmPackStub
                {
                    Manifest = new FtmManifestStub { UniqueID = "tester.NotInstalled" }
                }
            }
        });
        FtmRuntimeOwnerResolution missing = FtmRuntimeOwnerResolver.Resolve(mods, discovered, unknownOwner, false);
        Assert(!missing.IsResolved, "active owner without an installed manifest is unresolved");
        AssertEqual(0, missing.ActiveOwnerPaths.Count, "unresolved owner paths are cleared");
        Assert(missing.Error.Contains("tester.NotInstalled", StringComparison.Ordinal), "missing UniqueID is diagnosed");

        var malformed = new FtmRuntimeOwnerSourceStub(new object?[] { null });
        FtmRuntimeOwnerResolution nullEntry = FtmRuntimeOwnerResolver.Resolve(mods, discovered, malformed, false);
        Assert(!nullEntry.IsResolved, "null FarmData entry is unresolved");
        Assert(nullEntry.Error.Contains("null entry", StringComparison.Ordinal), "null FarmData failure is diagnosed");

        FtmRuntimeOwnerResolution sourceFailure = FtmRuntimeOwnerResolver.Resolve(
            mods, discovered, new FtmRuntimeOwnerSourceFailureStub(), false);
        Assert(!sourceFailure.IsResolved, "runtime source exceptions are unresolved");
        Assert(sourceFailure.Error.Contains("Injected FarmDataList access failure", StringComparison.Ordinal),
            "runtime source failure is retained");

        FtmRuntimeOwnerResolution missingRoot = FtmRuntimeOwnerResolver.Resolve(
            Path.Combine(dir, "missing"), discovered, new FtmRuntimeOwnerSourceStub(Array.Empty<FtmFarmDataStub>()), false);
        Assert(!missingRoot.IsResolved, "missing Mods root is unresolved");
    }

    private static void TestFtmRuntimeOwnerResolverDeduplicates()
    {
        string dir = NewDir("ftm-runtime-owner-deduplicate");
        string mods = Path.Combine(dir, "Mods");
        Directory.CreateDirectory(mods);
        MakeFtmTree(mods, Slot);
        List<string> discovered = FtmSidecarStore.FindFtmOwners(mods, false);
        var runtime = new FtmRuntimeOwnerSourceStub(new[]
        {
            new FtmFarmDataStub { Pack = null },
            new FtmFarmDataStub { Pack = null },
            new FtmFarmDataStub
            {
                Pack = new FtmPackStub
                {
                    Manifest = new FtmManifestStub { UniqueID = "tester.MyPack" }
                }
            },
            new FtmFarmDataStub
            {
                Pack = new FtmPackStub
                {
                    Manifest = new FtmManifestStub { UniqueID = "tester.MyPack" }
                }
            }
        });

        FtmRuntimeOwnerResolution resolution = FtmRuntimeOwnerResolver.Resolve(mods, discovered, runtime, false);
        Assert(resolution.IsResolved, "duplicate FarmData entries don't break resolution: " + resolution.Error);
        AssertEqual(2, resolution.ActiveOwnerPaths.Count, "owner paths are unique");
        AssertEqual("FarmTypeManager", resolution.ActiveOwnerPaths[0], "local owner remains first");
        AssertEqual("Packs/MyPack", resolution.ActiveOwnerPaths[1], "content pack remains once");
    }

    private static void TestFtmRuntimeOwnerCoverage()
    {
        var runtime = new FtmRuntimeOwnerResolution { IsResolved = true };
        runtime.ActiveOwnerPaths.Add("FarmTypeManager");
        runtime.ActiveOwnerPaths.Add("Packs/MyPack");

        FtmRuntimeOwnerCoverageAssessment exact = FtmRuntimeOwnerCoverage.Assess(
            runtime, new[] { "Packs/MyPack", "FarmTypeManager" });
        Assert(exact.IsComplete, "fresh sidecar set exactly covers runtime FarmData owners: " + exact.Reason);
        AssertEqual(0, exact.MissingOwners.Count, "exact coverage has no missing owners");
        AssertEqual(0, exact.UnexpectedOwners.Count, "exact coverage has no unexpected owners");
    }

    private static void TestFtmRuntimeOwnerCoverageFailClosed()
    {
        var runtime = new FtmRuntimeOwnerResolution { IsResolved = true };
        runtime.ActiveOwnerPaths.Add("FarmTypeManager");
        runtime.ActiveOwnerPaths.Add("Packs/MyPack");

        FtmRuntimeOwnerCoverageAssessment missing = FtmRuntimeOwnerCoverage.Assess(
            runtime, new[] { "FarmTypeManager" });
        Assert(!missing.IsComplete, "missing active owner sidecar is incomplete");
        AssertEqual(1, missing.MissingOwners.Count, "one active owner sidecar is missing");
        AssertEqual("Packs/MyPack", missing.MissingOwners[0], "missing owner path is precise");

        FtmRuntimeOwnerCoverageAssessment stale = FtmRuntimeOwnerCoverage.Assess(
            runtime, new[] { "FarmTypeManager", "Packs/InactivePack" });
        Assert(!stale.IsComplete, "fresh sidecar from an inactive installed pack is rejected");
        AssertEqual("Packs/InactivePack", stale.UnexpectedOwners.Single(), "unexpected stale owner path is precise");

        FtmRuntimeOwnerCoverageAssessment unresolved = FtmRuntimeOwnerCoverage.Assess(
            new FtmRuntimeOwnerResolution { IsResolved = false, Error = "injected reflection failure" },
            new[] { "FarmTypeManager", "Packs/MyPack" });
        Assert(!unresolved.IsComplete, "unresolved runtime FarmDataList is incomplete");
        Assert(unresolved.Reason.Contains("injected reflection failure", StringComparison.Ordinal),
            "runtime resolution failure is retained");

        FtmRuntimeOwnerCoverageAssessment duplicate = FtmRuntimeOwnerCoverage.Assess(
            runtime, new[] { "FarmTypeManager", "FarmTypeManager", "Packs/MyPack" });
        Assert(!duplicate.IsComplete, "duplicate sidecar owner entries are rejected");
        Assert(duplicate.Reason.Contains("duplicate owner path", StringComparison.Ordinal),
            "duplicate owner failure is diagnosed");
    }

    private static void TestFtmFreshSidecarCapture()
    {
        string dir = NewDir("ftm-fresh-sidecar");
        string mods = Path.Combine(dir, "Mods");
        Directory.CreateDirectory(mods);
        MakeFtmTree(mods, Slot);

        string ftmFile = Path.Combine(mods, "FarmTypeManager", "data", Slot + FtmSidecarStore.Suffix);
        string packFile = Path.Combine(mods, "Packs", "MyPack", "data", Slot + FtmSidecarStore.Suffix);
        string newOwnerDir = Path.Combine(mods, "NewActivePack");
        Directory.CreateDirectory(Path.Combine(newOwnerDir, "data"));
        File.WriteAllText(Path.Combine(newOwnerDir, "manifest.json"),
            "{\"Name\":\"New active pack\",\"UniqueID\":\"tester.NewActive\",\"ContentPackFor\":{\"UniqueID\":\"Esca.FarmTypeManager\"}}");

        DateTime oldWrite = DateTime.UtcNow.AddMinutes(-10);
        File.SetLastWriteTimeUtc(ftmFile, oldWrite);
        File.SetLastWriteTimeUtc(packFile, oldWrite);
        List<string> owners = FtmSidecarStore.FindFtmOwners(mods, false);
        AssertEqual(3, owners.Count, "FTM core and both content pack owners discovered");

        string expectedName = Slot + FtmSidecarStore.Suffix;
        FtmSidecarBaseline baseline = FtmSidecarStore.CaptureBaseline(mods, owners, expectedName, false);

        // FTM uses File.WriteAllText even when serialized JSON is identical; the write time
        // must change, while an inactive pack's stale sidecar remains untouched.
        File.WriteAllText(ftmFile, "{\"ftm\":\"saved\"}");
        File.SetLastWriteTimeUtc(ftmFile, oldWrite.AddMinutes(1));
        File.WriteAllText(Path.Combine(newOwnerDir, "data", expectedName), "{\"newOwner\":\"saved\"}");

        FtmSidecarSet captured = FtmSidecarStore.CaptureLive(mods, owners, expectedName, baseline, false);
        AssertEqual(2, captured.Entries.Count, "only freshly written active-owner sidecars are captured");
        Assert(captured.Entries.Any(entry => entry.Owner == "FarmTypeManager"), "rewritten FTM core sidecar is captured");
        Assert(captured.Entries.Any(entry => entry.Owner == "NewActivePack"), "newly created active sidecar is captured");
        Assert(captured.UnchangedOwners.Contains("Packs/MyPack"), "unchanged stale sidecar is classified as inactive/unwritten");
        AssertEqual(0, captured.MissingOwners.Count, "no owner sidecar is missing after the event");
    }

    private static void TestFtmFreshSidecarRejectsInvalidJson()
    {
        foreach (string invalidPayload in new[] { string.Empty, "{not-json" })
        {
            string dir = NewDir("ftm-invalid-fresh-sidecar");
            string mods = Path.Combine(dir, "Mods");
            Directory.CreateDirectory(mods);
            MakeFtmTree(mods, Slot);

            List<string> owners = FtmSidecarStore.FindFtmOwners(mods, false);
            string expectedName = Slot + FtmSidecarStore.Suffix;
            string ftmFile = Path.Combine(mods, "FarmTypeManager", "data", expectedName);
            DateTime oldWrite = DateTime.UtcNow.AddMinutes(-10);
            File.SetLastWriteTimeUtc(ftmFile, oldWrite);
            FtmSidecarBaseline baseline = FtmSidecarStore.CaptureBaseline(mods, owners, expectedName, false);

            File.WriteAllText(ftmFile, invalidPayload);
            File.SetLastWriteTimeUtc(ftmFile, oldWrite.AddMinutes(1));
            AssertThrows<InvalidDataException>(
                () => FtmSidecarStore.CaptureLive(mods, owners, expectedName, baseline, false),
                "empty or malformed FTM JSON must not be captured as a valid active sidecar");
        }
    }

    private static void TestFtmThreeOwnerDiscovery()
    {
        string dir = NewDir("ftm-three-owners");
        string mods = Path.Combine(dir, "Mods");
        Directory.CreateDirectory(mods);
        MakeFtmTree(mods, Slot);

        // The real target setup has the FTM mod plus the SVE and Grandpa's Farm FTM packs.
        FileOps.TryDeleteDirectory(Path.Combine(mods, "Packs", "MyPack"));

        string sve = Path.Combine(mods, "Stardew Valley Expanded", "[FTM] SVE");
        string grandpasFarm = Path.Combine(mods, "Stardew Valley Expanded", "[FTM] Grandpa's Farm");
        string decoy = Path.Combine(mods, "UnrelatedMod");
        string contentPatcherPack = Path.Combine(mods, "ContentPatcherMapPack");
        Directory.CreateDirectory(Path.Combine(sve, "data"));
        Directory.CreateDirectory(Path.Combine(grandpasFarm, "data"));
        Directory.CreateDirectory(decoy);
        Directory.CreateDirectory(contentPatcherPack);
        File.WriteAllText(Path.Combine(sve, "manifest.json"),
            "{\"Name\":\"SVE FTM pack\",\"UniqueID\":\"tester.SVE.FTM\",\"ContentPackFor\":{\"UniqueID\":\"Esca.FarmTypeManager\",},}");
        File.WriteAllText(Path.Combine(grandpasFarm, "manifest.json"),
            "{\"Name\":\"Grandpa's Farm FTM pack\",\"UniqueID\":\"tester.GrandpasFarm.FTM\",\"ContentPackFor\":{\"UniqueID\":\"Esca.FarmTypeManager\",},}");
        File.WriteAllText(Path.Combine(decoy, "manifest.json"),
            "{\"Name\":\"Unrelated mod\",\"UniqueID\":\"tester.Unrelated\",\"Dependencies\":[{\"UniqueID\":\"Esca.FarmTypeManager\"}]}");
        File.WriteAllText(Path.Combine(contentPatcherPack, "manifest.json"),
            "{\"Name\":\"Content Patcher map pack\",\"UniqueID\":\"tester.CPMap\",\"ContentPackFor\":{\"UniqueID\":\"Pathoschild.ContentPatcher\"}}");
        File.WriteAllText(Path.Combine(sve, "data", Slot + FtmSidecarStore.Suffix), "{\"sve\":\"saved\"}");
        File.WriteAllText(Path.Combine(grandpasFarm, "data", Slot + FtmSidecarStore.Suffix), "{\"grandpasFarm\":\"saved\"}");

        List<string> owners = FtmSidecarStore.FindFtmOwners(mods, false);
        AssertEqual(3, owners.Count, "exactly the FTM mod and two target content packs are detected");
        Assert(owners.Contains("FarmTypeManager"), "FTM mod is detected");
        Assert(owners.Contains("Stardew Valley Expanded/[FTM] SVE"), "SVE FTM content pack is detected");
        Assert(owners.Contains("Stardew Valley Expanded/[FTM] Grandpa's Farm"), "Grandpa's Farm FTM content pack is detected");
        Assert(!owners.Contains("UnrelatedMod"), "an unrelated dependency mentioning FTM is not misclassified");
        Assert(!owners.Contains("ContentPatcherMapPack"), "a Content Patcher pack is not misclassified as an FTM owner");

        FtmSidecarSet captured = FtmSidecarStore.CaptureLive(mods, owners, Slot + FtmSidecarStore.Suffix, false);
        AssertEqual(3, captured.Entries.Count, "FTM plus SVE and Grandpa's Farm sidecars are captured");
        Assert(captured.Entries.Any(entry => entry.Owner == "Stardew Valley Expanded/[FTM] SVE"), "SVE sidecar is included");
        Assert(captured.Entries.Any(entry => entry.Owner == "Stardew Valley Expanded/[FTM] Grandpa's Farm"), "Grandpa's Farm sidecar is included");

        var store = new SlotStore(Path.Combine(dir, "saves"));
        CommitResult commit = store.Commit(Slot, Build(Slot, "three-owner", "three-owner-tx", ftm: captured), "three-owner-tx", "three-owner", false);
        Assert(commit.Ok, "three-owner FTM generation commit: " + commit.Error);
        GenerationVerifyResult verified = GenerationVerifier.Verify(store.ActiveDir(Slot), Slot);
        Assert(verified.Ok, "three-owner FTM generation verifies: " + verified.Code + " " + verified.Error);
        AssertEqual(3, verified.FtmEntries.Count, "all three owner sidecars are stored in the generation");

        string ftmFile = Path.Combine(mods, "FarmTypeManager", "data", Slot + FtmSidecarStore.Suffix);
        string sveFile = Path.Combine(sve, "data", Slot + FtmSidecarStore.Suffix);
        string farmFile = Path.Combine(grandpasFarm, "data", Slot + FtmSidecarStore.Suffix);
        File.WriteAllText(ftmFile, "live FTM mutation");
        File.WriteAllText(sveFile, "live SVE mutation");
        File.WriteAllText(farmFile, "live Grandpa's Farm mutation");

        FtmRestoreTransaction restored = FtmSidecarStore.PrepareRestore(
            store.ActiveDir(Slot), mods, Path.Combine(dir, "quarantine"), owners, Slot + FtmSidecarStore.Suffix, false);
        AssertEqual(3, restored.RestoredCount, "FTM, SVE, and Grandpa's Farm sidecars restore together");
        AssertEqual("{\"ftm\":\"saved\"}", File.ReadAllText(ftmFile), "FTM sidecar bytes restored");
        AssertEqual("{\"sve\":\"saved\"}", File.ReadAllText(sveFile), "SVE sidecar bytes restored");
        AssertEqual("{\"grandpasFarm\":\"saved\"}", File.ReadAllText(farmFile), "Grandpa's Farm sidecar bytes restored");
        Assert(restored.Rollback(), "three-owner sidecar transaction can roll back");
        AssertEqual("live FTM mutation", File.ReadAllText(ftmFile), "FTM rollback restores live bytes");
        AssertEqual("live SVE mutation", File.ReadAllText(sveFile), "SVE rollback restores live bytes");
        AssertEqual("live Grandpa's Farm mutation", File.ReadAllText(farmFile), "Grandpa's Farm rollback restores live bytes");
    }


    private static void TestFtmNewOwnerSidecarQuarantined()
    {
        string dir = NewDir("ftm-new-owner-quarantine");
        string mods = Path.Combine(dir, "Mods");
        Directory.CreateDirectory(mods);
        MakeFtmTree(mods, Slot);
        List<string> savedOwners = FtmSidecarStore.FindFtmOwners(mods, false);
        FtmSidecarSet captured = FtmSidecarStore.CaptureLive(mods, savedOwners, Slot + FtmSidecarStore.Suffix, false);
        var store = new SlotStore(Path.Combine(dir, "saves"));
        Assert(store.Commit(Slot, Build(Slot, "ftm-new-owner", "ftm-new-owner-tx", ftm: captured),
            "ftm-new-owner-tx", "ftm-new-owner", false).Ok, "saved-owner generation commit");

        string newOwner = Path.Combine(mods, "Packs", "NewPack");
        string newData = Path.Combine(newOwner, "data");
        Directory.CreateDirectory(newData);
        File.WriteAllText(Path.Combine(newOwner, "manifest.json"),
            "{\"Name\":\"New FTM pack\",\"UniqueID\":\"tester.New.FTM\",\"ContentPackFor\":{\"UniqueID\":\"Esca.FarmTypeManager\"}}");
        string newOwnerSidecar = Path.Combine(newData, Slot + FtmSidecarStore.Suffix);
        File.WriteAllText(newOwnerSidecar, "stale state from a different generation");
        List<string> currentOwners = FtmSidecarStore.FindFtmOwners(mods, false);
        AssertEqual(savedOwners.Count + 1, currentOwners.Count, "newly installed FTM owner is discovered");

        string ftmFile = Path.Combine(mods, "FarmTypeManager", "data", Slot + FtmSidecarStore.Suffix);
        File.WriteAllText(ftmFile, "live FTM state");
        FtmRestoreTransaction tx = FtmSidecarStore.PrepareRestore(store.ActiveDir(Slot), mods,
            Path.Combine(dir, "quarantine"), currentOwners, Slot + FtmSidecarStore.Suffix, false);
        AssertEqual(savedOwners.Count, tx.RestoredCount, "only sidecars from saved owners are restored");
        Assert(!File.Exists(newOwnerSidecar), "new owner's stale sidecar is removed from the live FTM data folder");
        AssertEqual(1, tx.Quarantined.Count, "new owner's stale sidecar is quarantined");
        Assert(File.Exists(tx.Quarantined[0].Quarantined), "quarantined new-owner sidecar is preserved");

        FtmStateAssessment assessment = FtmStateVerifier.Assess(
            enabled: true, modsRootAvailable: true, savedOwnerPaths: savedOwners,
            savedOwnerCount: savedOwners.Count, expectedSidecarCount: tx.ExpectedCount,
            currentOwnerPaths: currentOwners, restoredSidecarCount: tx.RestoredCount,
            skippedSidecarCount: tx.Skipped.Count);
        Assert(!assessment.IsComplete, "new owner still correctly marks this generation partial");
        Assert(assessment.Reason.Contains("owner paths changed", StringComparison.Ordinal),
            "owner mismatch remains visible after stale state is quarantined");

        Assert(tx.Rollback(), "rollback restores new owner's quarantined sidecar");
        AssertEqual("stale state from a different generation", File.ReadAllText(newOwnerSidecar),
            "rollback restores the new owner's original sidecar bytes");
        AssertEqual("live FTM state", File.ReadAllText(ftmFile),
            "rollback restores saved owner's pre-restore live bytes");
    }

    private static void TestFtmEmptyOrMissingManifestQuarantinesCurrentOwners()
    {
        string dir = NewDir("ftm-empty-manifest-quarantine");
        string mods = Path.Combine(dir, "Mods");
        Directory.CreateDirectory(mods);
        MakeFtmTree(mods, Slot);
        string newOwner = Path.Combine(mods, "Packs", "NewPack");
        string newData = Path.Combine(newOwner, "data");
        Directory.CreateDirectory(newData);
        File.WriteAllText(Path.Combine(newOwner, "manifest.json"),
            "{\"Name\":\"New FTM pack\",\"UniqueID\":\"tester.New.FTM\",\"ContentPackFor\":{\"UniqueID\":\"Esca.FarmTypeManager\"}}");
        List<string> currentOwners = FtmSidecarStore.FindFtmOwners(mods, false);
        string generation = Path.Combine(dir, "generation");
        Directory.CreateDirectory(generation);
        FtmSidecarStore.WriteToGeneration(generation, new FtmSidecarSet(), false);

        foreach (string owner in currentOwners)
        {
            string data = Path.Combine(FtmSidecarStore.ResolveOwnerDir(mods, owner), "data");
            Directory.CreateDirectory(data);
            File.WriteAllText(Path.Combine(data, Slot + FtmSidecarStore.Suffix), "stale " + owner);
        }

        string quarantine = Path.Combine(dir, "quarantine-empty");
        FtmRestoreTransaction emptyManifestTx = FtmSidecarStore.PrepareRestore(generation, mods, quarantine,
            currentOwners, Slot + FtmSidecarStore.Suffix, false);
        AssertEqual(0, emptyManifestTx.ExpectedCount, "empty manifest expects no restored sidecars");
        AssertEqual(currentOwners.Count, emptyManifestTx.Quarantined.Count,
            "empty manifest quarantines stale sidecars for every current owner");
        foreach (string owner in currentOwners)
            Assert(!File.Exists(Path.Combine(FtmSidecarStore.ResolveOwnerDir(mods, owner), "data", Slot + FtmSidecarStore.Suffix)),
                "empty manifest leaves no stale sidecar for " + owner);
        Assert(emptyManifestTx.Rollback(), "empty manifest rollback restores quarantined sidecars");

        File.Delete(Path.Combine(generation, FtmSidecarStore.ManifestRelPath.Replace('/', Path.DirectorySeparatorChar)));
        string missingManifestQuarantine = Path.Combine(dir, "quarantine-missing");
        FtmRestoreTransaction missingManifestTx = FtmSidecarStore.PrepareRestore(generation, mods, missingManifestQuarantine,
            currentOwners, Slot + FtmSidecarStore.Suffix, false);
        AssertEqual(currentOwners.Count, missingManifestTx.Quarantined.Count,
            "missing manifest also quarantines stale sidecars for every current owner");
        Assert(missingManifestTx.Rollback(), "missing manifest rollback restores quarantined sidecars");
    }

    private static void TestFtmCaptureIgnoresTempStagingSidecars()
    {
        string dir = NewDir("ftm-ignore-temp");
        string mods = Path.Combine(dir, "Mods");
        Directory.CreateDirectory(mods);
        MakeFtmTree(mods, Slot);

        // Mirror the archived Android generation: three FTM owners, one current-save
        // sidecar and six stale QuickSaveAndroidLoadTemp sidecars per owner (21 files).
        string sveOwner = Path.Combine("SVE", "[FTM] SVE");
        string sveData = Path.Combine(mods, sveOwner, "data");
        Directory.CreateDirectory(sveData);
        File.WriteAllText(Path.Combine(mods, sveOwner, "manifest.json"),
            @"{""Name"":""SVE FTM Pack"",""UniqueID"":""tester.SVE"",""ContentPackFor"":{""UniqueID"":""Esca.FarmTypeManager""}}");
        File.WriteAllText(Path.Combine(sveData, Slot + FtmSidecarStore.Suffix), @"{""sve"":""saved""}");

        List<string> owners = FtmSidecarStore.FindFtmOwners(mods, false);
        AssertEqual(3, owners.Count, "FTM, Grandpa-style content pack and SVE content pack owners are discovered");

        string[] temporaryPrefixes =
        {
            "QuickSaveAndroidLoadTemp448037d4b62e42cab8a9182ae4b4c90f_1234567890",
            "QuickSaveAndroidLoadTemp4939281b2292409aaae3e846d8ad103d_1234567890",
            "QuickSaveAndroidLoadTemp6e88cf8ca2574e1b8429036bc8406252_1234567890",
            "QuickSaveAndroidLoadTemp_1234567890",
            "QuickSaveAndroidLoadTempd2b833aeb282420580ae9793f7cc8b51_1234567890",
            "QuickSaveAndroidLoadTempf63ab4c307be4f0a98fc77b8eb5ee745_1234567890"
        };

        foreach (string owner in owners)
        {
            string ownerData = Path.Combine(mods, owner.Replace('/', Path.DirectorySeparatorChar), "data");
            foreach (string prefix in temporaryPrefixes)
                File.WriteAllText(Path.Combine(ownerData, prefix + FtmSidecarStore.Suffix), "stale temporary sidecar");
        }

        int activeCandidateCount = owners.Sum(owner => Directory.GetFiles(
            Path.Combine(mods, owner.Replace('/', Path.DirectorySeparatorChar), "data"),
            "*" + FtmSidecarStore.Suffix).Length);
        AssertEqual(21, activeCandidateCount, "archived active generation shape has 21 candidate sidecars");

        FtmSidecarSet activeCaptured = FtmSidecarStore.CaptureLive(mods, owners, Slot + FtmSidecarStore.Suffix, false);
        AssertEqual(3, activeCaptured.Entries.Count, "only the three exact current-save sidecars are captured");
        Assert(activeCaptured.Entries.All(entry => entry.FileName == Slot + FtmSidecarStore.Suffix),
            "no temporary staging filename enters the active generation");

        // The archived previous generation had 18 candidates; remove one stale temp
        // file per owner and prove capture still returns exactly the same three owners.
        foreach (string owner in owners)
        {
            string ownerData = Path.Combine(mods, owner.Replace('/', Path.DirectorySeparatorChar), "data");
            File.Delete(Path.Combine(ownerData, temporaryPrefixes[5] + FtmSidecarStore.Suffix));
        }

        int previousCandidateCount = owners.Sum(owner => Directory.GetFiles(
            Path.Combine(mods, owner.Replace('/', Path.DirectorySeparatorChar), "data"),
            "*" + FtmSidecarStore.Suffix).Length);
        AssertEqual(18, previousCandidateCount, "archived previous generation shape has 18 candidate sidecars");

        FtmSidecarSet previousCaptured = FtmSidecarStore.CaptureLive(mods, owners, Slot + FtmSidecarStore.Suffix, false);
        AssertEqual(3, previousCaptured.Entries.Count, "previous generation capture still keeps one sidecar per owner");
        Assert(previousCaptured.Entries.All(entry => entry.FileName == Slot + FtmSidecarStore.Suffix),
            "previous generation excludes every stale temporary sidecar");
    }

    private static void TestFtmMissingSidecarAssessment()
    {
        FtmStateAssessment result = FtmStateVerifier.Assess(
            enabled: true,
            modsRootAvailable: true,
            savedOwnerPaths: new[] { "." },
            savedOwnerCount: 1,
            expectedSidecarCount: 0,
            currentOwnerPaths: new[] { "." },
            restoredSidecarCount: 0,
            skippedSidecarCount: 0);
        Assert(!result.IsComplete, "FTM owner without sidecar must not be full success");
        Assert(result.Reason.Contains("zero FTM sidecar", StringComparison.Ordinal), "missing sidecar reason is reported");
    }

    private static void TestFtmCompleteAssessment()
    {
        FtmStateAssessment result = FtmStateVerifier.Assess(
            enabled: true,
            modsRootAvailable: true,
            savedOwnerPaths: new[] { "FarmTypeManager" },
            savedOwnerCount: 1,
            expectedSidecarCount: 1,
            currentOwnerPaths: new[] { "FarmTypeManager" },
            restoredSidecarCount: 1,
            skippedSidecarCount: 0);
        Assert(result.IsComplete, "matching owner set and restored sidecar should pass");
        AssertEqual(string.Empty, result.Reason, "complete assessment has no reason");
    }

    private static void TestFtmOwnerChangeAssessment()
    {
        FtmStateAssessment result = FtmStateVerifier.Assess(
            enabled: true,
            modsRootAvailable: true,
            savedOwnerPaths: new[] { "FarmTypeManager" },
            savedOwnerCount: 1,
            expectedSidecarCount: 1,
            currentOwnerPaths: new[] { "." },
            restoredSidecarCount: 1,
            skippedSidecarCount: 0);
        Assert(!result.IsComplete, "changed FTM owner paths must be partial");
        Assert(result.Reason.Contains("owner paths changed", StringComparison.Ordinal), "owner path mismatch is reported");
    }

    private static void TestFtmInactiveInstalledOwners()
    {
        FtmStateAssessment result = FtmStateVerifier.Assess(
            enabled: true,
            modsRootAvailable: true,
            savedOwnerPaths: new[] { "." },
            savedOwnerCount: 1,
            expectedSidecarCount: 1,
            currentOwnerPaths: new[] { ".", "SVE/[FTM] SVE", "SVE/[FTM] Grandpa's Farm" },
            restoredSidecarCount: 1,
            skippedSidecarCount: 0,
            ftmRuntimeLoaded: true,
            currentActiveOwnerPaths: new[] { "." },
            activeOwnersResolved: true,
            compareOwnerPaths: true);
        Assert(result.IsComplete, "installed but inactive FTM packs must not invalidate the saved active-owner set");
    }

    private static void TestFtmNewActiveOwner()
    {
        FtmStateAssessment result = FtmStateVerifier.Assess(
            enabled: true,
            modsRootAvailable: true,
            savedOwnerPaths: new[] { "." },
            savedOwnerCount: 1,
            expectedSidecarCount: 1,
            currentOwnerPaths: new[] { ".", "SVE/[FTM] SVE", "SVE/[FTM] Grandpa's Farm" },
            restoredSidecarCount: 1,
            skippedSidecarCount: 0,
            ftmRuntimeLoaded: true,
            currentActiveOwnerPaths: new[] { ".", "SVE/[FTM] SVE" },
            activeOwnersResolved: true,
            compareOwnerPaths: true);
        Assert(!result.IsComplete, "a content pack active now but absent from the saved sidecar set must remain partial");
        Assert(result.Reason.Contains("active owner paths changed", StringComparison.Ordinal), "active-owner mismatch is reported");
    }

    private static void TestFtmNotLoadedAssessment()
    {
        FtmStateAssessment result = FtmStateVerifier.Assess(
            enabled: true,
            modsRootAvailable: true,
            savedOwnerPaths: new[] { "FarmTypeManager", "SVE/[FTM] SVE", "SVE/[FTM] Grandpa's Farm" },
            savedOwnerCount: 3,
            expectedSidecarCount: 3,
            currentOwnerPaths: new[] { "FarmTypeManager", "SVE/[FTM] SVE", "SVE/[FTM] Grandpa's Farm" },
            restoredSidecarCount: 3,
            skippedSidecarCount: 0,
            ftmRuntimeLoaded: false);
        Assert(!result.IsComplete, "sidecars alone must not imply a complete FTM restore when the FTM mod is not loaded");
        Assert(result.Reason.Contains("Farm Type Manager is not loaded", StringComparison.Ordinal), "missing runtime reason is reported");
    }

    private static void TestFtmLoadedWithoutOwnersAssessment()
    {
        FtmStateAssessment result = FtmStateVerifier.Assess(
            enabled: true,
            modsRootAvailable: true,
            savedOwnerPaths: Array.Empty<string>(),
            savedOwnerCount: 0,
            expectedSidecarCount: 0,
            currentOwnerPaths: Array.Empty<string>(),
            restoredSidecarCount: 0,
            skippedSidecarCount: 0,
            ftmRuntimeLoaded: true);
        Assert(!result.IsComplete, "loaded FTM must have at least its own discoverable manifest");
        Assert(result.Reason.Contains("no FTM owner manifests", StringComparison.Ordinal), "missing owner manifest reason is reported");
    }

    private static void TestFtmOwnerSidecarCoverageAssessment()
    {
        string[] owners =
        {
            "FarmTypeManager",
            "Stardew Valley Expanded/[FTM] SVE",
            "Stardew Valley Expanded/[FTM] Grandpa's Farm"
        };
        FtmStateAssessment result = FtmStateVerifier.Assess(
            enabled: true,
            modsRootAvailable: true,
            savedOwnerPaths: owners,
            savedOwnerCount: owners.Length,
            expectedSidecarCount: 2,
            currentOwnerPaths: owners,
            restoredSidecarCount: 2,
            skippedSidecarCount: 0,
            ftmRuntimeLoaded: true);
        Assert(!result.IsComplete, "two sidecars cannot fully represent three discovered FTM owners");
        Assert(result.Reason.Contains("sidecar coverage is incomplete", StringComparison.Ordinal), "missing owner sidecar reason is reported");
    }

    private static void TestFtmRootManifestDoesNotHideNestedOwners()
    {
        string dir = NewDir("ftm-root-manifest");
        string mods = Path.Combine(dir, "Mods");
        Directory.CreateDirectory(mods);
        MakeFtmTree(mods, Slot);

        // Simulate a misplaced FTM content-pack manifest in Mods root, matching the
        // user's SMAPI warning and the production log's owner="." observation.
        File.WriteAllText(Path.Combine(mods, "manifest.json"),
            "{\"Name\":\"Misplaced FTM pack\",\"UniqueID\":\"tester.RootPack\",\"ContentPackFor\":{\"UniqueID\":\"Esca.FarmTypeManager\"}}");
        Directory.CreateDirectory(Path.Combine(mods, "data"));
        File.WriteAllText(Path.Combine(mods, "data", Slot + "_QuickSave_SaveData.save"), "{\"root\":true}");

        List<string> owners = FtmSidecarStore.FindFtmOwners(mods, false);
        AssertEqual(3, owners.Count, "root content pack, nested FTM mod and nested content pack found");
        Assert(owners.Contains("."), "root content pack owner retained");
        Assert(owners.Contains("FarmTypeManager"), "nested FTM mod not hidden by root manifest");
        Assert(owners.Contains("Packs/MyPack"), "nested FTM content pack not hidden by root manifest");
        FtmSidecarSet captured = FtmSidecarStore.CaptureLive(mods, owners, Slot + FtmSidecarStore.Suffix, false);
        AssertEqual(3, captured.Entries.Count, "all three owner sidecars captured");
    }

    private static void TestFtmRestore()
    {
        string dir = NewDir("ftmrestore");
        string mods = Path.Combine(dir, "Mods");
        Directory.CreateDirectory(mods);
        string ftmDir = MakeFtmTree(mods, Slot);
        string packData = Path.Combine(mods, "Packs", "MyPack", "data");
        List<string> owners = FtmSidecarStore.FindFtmOwners(mods, false);
        FtmSidecarSet captured = FtmSidecarStore.CaptureLive(mods, owners, Slot + FtmSidecarStore.Suffix, false);
        var store = new SlotStore(Path.Combine(dir, "saves"));

        CommitResult commit = store.Commit(Slot, Build(Slot, "n1", "t1", ftm: captured), "t1", "n1", false);
        Assert(commit.Ok, "commit with ftm: " + commit.Error);
        GenerationVerifyResult verified = GenerationVerifier.Verify(store.ActiveDir(Slot), Slot);
        Assert(verified.Ok, "verify with ftm: " + verified.Code + " " + verified.Error);
        AssertEqual(2, verified.FtmEntries.Count, "ftm entries in verified generation");

        // Mutate live state: overwrite one sidecar, add a stale one, keep normal files.
        string ftmSidecar = Path.Combine(ftmDir, "data", Slot + "_QuickSave_SaveData.save");
        File.WriteAllText(ftmSidecar, "{\"ftm\":\"live-modified\"}");
        string stale = Path.Combine(ftmDir, "data", "OtherSlot_QuickSave_SaveData.save");
        File.WriteAllText(stale, "stale");
        File.Delete(Path.Combine(packData, Slot + "_QuickSave_SaveData.save"));
        string normal = Path.Combine(ftmDir, "data", Slot + "_SaveData.save");
        string quarantine = Path.Combine(dir, "quarantine");

        FtmRestoreTransaction tx = FtmSidecarStore.PrepareRestore(store.ActiveDir(Slot), mods, quarantine, owners, Slot + FtmSidecarStore.Suffix, false);
        AssertEqual(2, tx.RestoredCount, "restored two sidecars");
        AssertEqual("{\"ftm\":\"saved\"}", File.ReadAllText(ftmSidecar), "ftm sidecar restored");
        AssertEqual("{\"pack\":\"saved\"}", File.ReadAllText(Path.Combine(packData, Slot + "_QuickSave_SaveData.save")), "pack sidecar restored");
        Assert(!File.Exists(stale), "stale sidecar quarantined");
        Assert(Directory.GetFiles(quarantine, "OtherSlot_QuickSave_SaveData.save*", SearchOption.AllDirectories).Length == 1, "stale file in quarantine");
        AssertEqual("{\"normal\":true}", File.ReadAllText(normal), "normal save data untouched");

        Assert(tx.Rollback(), "rollback ok");
        AssertEqual("{\"ftm\":\"live-modified\"}", File.ReadAllText(ftmSidecar), "rollback restores live sidecar bytes");
        AssertEqual("stale", File.ReadAllText(stale), "rollback restores quarantined stale file");
        Assert(!File.Exists(Path.Combine(packData, Slot + "_QuickSave_SaveData.save")), "rollback removes newly created sidecar");
        AssertEqual("{\"normal\":true}", File.ReadAllText(normal), "normal file untouched by rollback");

        // Apply again and keep it (successful load).
        FtmRestoreTransaction tx2 = FtmSidecarStore.PrepareRestore(store.ActiveDir(Slot), mods, quarantine, owners, Slot + FtmSidecarStore.Suffix, false);
        AssertEqual("{\"ftm\":\"saved\"}", File.ReadAllText(ftmSidecar), "second restore ftm");
        AssertEqual("{\"pack\":\"saved\"}", File.ReadAllText(Path.Combine(packData, Slot + "_QuickSave_SaveData.save")), "second restore pack");
        AssertEqual(2, tx2.RestoredCount, "second restore count");
    }

    private static void TestFtmLegacyTempSidecarsIgnoredOnRestore()
    {
        string dir = NewDir("ftm-legacy-temp-restore");
        string mods = Path.Combine(dir, "Mods");
        Directory.CreateDirectory(mods);
        string ftmDir = MakeFtmTree(mods, Slot);
        List<string> owners = FtmSidecarStore.FindFtmOwners(mods, false);

        string staleName = "QuickSaveAndroidLoadTemp96c9d9d01606404aa2523dc24c2cbce2_1234567890" + FtmSidecarStore.Suffix;
        var legacy = new FtmSidecarSet();
        legacy.Add("FarmTypeManager", Slot + FtmSidecarStore.Suffix, Encoding.UTF8.GetBytes("{\"ftm\":\"saved\"}"));
        legacy.Add("FarmTypeManager", staleName, Encoding.UTF8.GetBytes("legacy temp payload"));
        legacy.Add("Packs/MyPack", Slot + FtmSidecarStore.Suffix, Encoding.UTF8.GetBytes("{\"pack\":\"saved\"}"));

        var store = new SlotStore(Path.Combine(dir, "saves"));
        Assert(store.Commit(Slot, Build(Slot, "legacy1", "legacytx", ftm: legacy), "legacytx", "legacy1", false).Ok, "legacy generation commit");

        string ftmSidecar = Path.Combine(ftmDir, "data", Slot + FtmSidecarStore.Suffix);
        File.WriteAllText(ftmSidecar, "live modified");
        string liveStale = Path.Combine(ftmDir, "data", staleName);
        File.WriteAllText(liveStale, "stale live temp sidecar");
        string packSidecar = Path.Combine(mods, "Packs", "MyPack", "data", Slot + FtmSidecarStore.Suffix);
        File.Delete(packSidecar);

        string quarantine = Path.Combine(dir, "quarantine");
        FtmRestoreTransaction tx = FtmSidecarStore.PrepareRestore(
            store.ActiveDir(Slot), mods, quarantine, owners, Slot + FtmSidecarStore.Suffix, false);

        AssertEqual(2, tx.ExpectedCount, "only current-save entries count as expected");
        AssertEqual(1, tx.IgnoredLegacyCount, "legacy temp entry ignored");
        AssertEqual(2, tx.RestoredCount, "both current-save sidecars restored");
        AssertEqual("{\"ftm\":\"saved\"}", File.ReadAllText(ftmSidecar), "current FTM sidecar restored");
        AssertEqual("{\"pack\":\"saved\"}", File.ReadAllText(packSidecar), "current pack sidecar restored");
        Assert(!File.Exists(liveStale), "legacy temp sidecar quarantined instead of restored");
        AssertEqual(1, Directory.GetFiles(quarantine, staleName + "*", SearchOption.AllDirectories).Length, "legacy temp sidecar present in quarantine");

        FtmStateAssessment assessment = FtmStateVerifier.Assess(
            enabled: true,
            modsRootAvailable: true,
            savedOwnerPaths: owners,
            savedOwnerCount: owners.Count,
            expectedSidecarCount: tx.ExpectedCount,
            currentOwnerPaths: owners,
            restoredSidecarCount: tx.RestoredCount,
            skippedSidecarCount: tx.Skipped.Count);
        Assert(assessment.IsComplete, "ignored legacy staging files must not make current FTM restore partial: " + assessment.Reason);

        Assert(tx.Rollback(), "legacy restore rollback");
        AssertEqual("live modified", File.ReadAllText(ftmSidecar), "rollback restores current FTM sidecar");
        AssertEqual("stale live temp sidecar", File.ReadAllText(liveStale), "rollback restores quarantined temp sidecar");
        Assert(!File.Exists(packSidecar), "rollback removes newly created pack sidecar");
    }

    private static void TestFtmTamper()
    {
        string dir = NewDir("ftmtamper");
        string mods = Path.Combine(dir, "Mods");
        Directory.CreateDirectory(mods);
        string ftmDir = MakeFtmTree(mods, Slot);
        List<string> owners = FtmSidecarStore.FindFtmOwners(mods, false);
        FtmSidecarSet captured = FtmSidecarStore.CaptureLive(mods, owners, Slot + FtmSidecarStore.Suffix, false);
        var store = new SlotStore(Path.Combine(dir, "saves"));
        Assert(store.Commit(Slot, Build(Slot, "n1", "t1", ftm: captured), "t1", "n1", false).Ok, "commit");
        string before = File.ReadAllText(Path.Combine(ftmDir, "data", Slot + "_QuickSave_SaveData.save"));

        // Tamper with the stored payload.
        string payload = Path.Combine(store.ActiveDir(Slot), "ftm", "files", "0.bin");
        File.WriteAllText(payload, "{\"ftm\":\"TAMPERED\"}");
        GenerationVerifyResult v = GenerationVerifier.Verify(store.ActiveDir(Slot), Slot);
        Assert(!v.Ok && v.Code == "ftm-invalid", "tampered stored sidecar rejected: " + v.Code);
        AssertThrows<InvalidOperationException>(() => FtmSidecarStore.PrepareRestore(store.ActiveDir(Slot), mods, Path.Combine(dir, "q"), owners, Slot + FtmSidecarStore.Suffix, false), "PrepareRestore refuses tampered payload");
        AssertEqual(before, File.ReadAllText(Path.Combine(ftmDir, "data", Slot + "_QuickSave_SaveData.save")), "live file unchanged after refused restore");
    }

    private static void TestFtmManifestSafety()
    {
        var unsafeValues = new Dictionary<string, string>
        {
            ["format"] = "1",
            ["kind"] = "ftm-sidecars",
            ["count"] = "1",
            ["m0.owner"] = "FarmTypeManager",
            ["m0.file"] = "../evil_QuickSave_SaveData.save",
            ["m0.stored"] = "ftm/files/0.bin",
            ["m0.size"] = "1",
            ["m0.sha256"] = new string('a', 64),
        };
        AssertThrows<FormatException>(() => FtmSidecarStore.ParseManifest(KeyValueFile.SerializeToBytes(unsafeValues)), "unsafe file name rejected");

        unsafeValues["m0.file"] = Slot + "_QuickSave_SaveData.save";
        unsafeValues["m0.owner"] = "../outside";
        AssertThrows<FormatException>(() => FtmSidecarStore.ParseManifest(KeyValueFile.SerializeToBytes(unsafeValues)), "unsafe owner rejected");

        unsafeValues["m0.owner"] = "FarmTypeManager";
        unsafeValues["m0.stored"] = "ftm/files/../../x";
        AssertThrows<FormatException>(() => FtmSidecarStore.ParseManifest(KeyValueFile.SerializeToBytes(unsafeValues)), "unsafe stored path rejected");

        unsafeValues["m0.stored"] = "ftm/files/0.bin";
        unsafeValues["count"] = "999999";
        AssertThrows<FormatException>(() => FtmSidecarStore.ParseManifest(KeyValueFile.SerializeToBytes(unsafeValues)), "huge count rejected");

        var set = new FtmSidecarSet();
        set.Add("FarmTypeManager", "X_QuickSave_SaveData.save", new byte[] { 1, 2 });
        byte[] manifest = FtmSidecarStore.BuildManifest(set);
        List<FtmManifestEntry> parsed = FtmSidecarStore.ParseManifest(manifest);
        AssertEqual(1, parsed.Count, "valid manifest parses");
        AssertEqual(2L, parsed[0].Size, "size preserved");
        AssertEqual("ftm/files/0.bin", parsed[0].Stored, "stored path");
    }

    private static void TestFtmMissingOwner()
    {
        string dir = NewDir("ftmmissing");
        string mods = Path.Combine(dir, "Mods");
        Directory.CreateDirectory(mods);
        MakeFtmTree(mods, Slot);
        List<string> owners = FtmSidecarStore.FindFtmOwners(mods, false);
        FtmSidecarSet captured = FtmSidecarStore.CaptureLive(mods, owners, Slot + FtmSidecarStore.Suffix, false);
        var store = new SlotStore(Path.Combine(dir, "saves"));
        Assert(store.Commit(Slot, Build(Slot, "n1", "t1", ftm: captured), "t1", "n1", false).Ok, "commit");
        FileOps.TryDeleteDirectory(Path.Combine(mods, "Packs", "MyPack"));
        FtmRestoreTransaction tx = FtmSidecarStore.PrepareRestore(store.ActiveDir(Slot), mods, Path.Combine(dir, "q"), owners, Slot + FtmSidecarStore.Suffix, false);
        AssertEqual(1, tx.RestoredCount, "only existing owner restored");
        AssertEqual(1, tx.Skipped.Count, "missing owner skipped");
        Assert(tx.Skipped[0].Contains("Packs/MyPack", StringComparison.Ordinal), "skip detail names owner");
        Assert(!Directory.Exists(Path.Combine(mods, "Packs", "MyPack")), "missing owner folder not recreated");
    }

    private static void TestRecoverAll()
    {
        string dir = NewDir("recoverall");
        var store = new SlotStore(dir);
        const string SlotB = "SecondFarm_999";
        Assert(store.Commit(Slot, Build(Slot, "a1", "ta1"), "ta1", "a1", false).Ok, "commit slot A");
        Assert(store.Commit(SlotB, Build(SlotB, "b1", "tb1"), "tb1", "b1", false).Ok, "commit slot B");
        WriteStaging(store.StagingDir(Slot), Build(Slot, "a2", "ta2"));
        WriteStaging(store.StagingDir(SlotB), Build(SlotB, "b2", "tb2"));
        var preparedA = new Dictionary<string, string>
        {
            ["format"] = "1", ["kind"] = "transaction", ["slot"] = Slot, ["txId"] = "ta2", ["nonce"] = "a2", ["phase"] = "PREPARED",
            ["stagingDir"] = store.Rel(store.StagingDir(Slot)), ["activeDir"] = store.Rel(store.ActiveDir(Slot)), ["previousDir"] = store.Rel(store.PreviousDir(Slot)),
        };
        KeyValueFile.WriteAtomic(store.JournalPath(Slot), preparedA);
        bool changed = store.RecoverAll(false);
        Assert(changed, "RecoverAll reports changes");
        Assert(!Directory.Exists(store.StagingDir(Slot)), "slot A staging cleaned by journal");
        Assert(!Directory.Exists(store.StagingDir(SlotB)), "slot B orphan staging cleaned");
        Assert(!File.Exists(store.JournalPath(Slot)), "slot A journal removed");
        AssertEqual("a1", GenerationVerifier.Verify(store.ActiveDir(Slot), Slot).Nonce, "slot A active untouched");
        AssertEqual("b1", GenerationVerifier.Verify(store.ActiveDir(SlotB), SlotB).Nonce, "slot B active untouched");
    }

    private static void TestUnwrapXTilePropertyValue()
    {
        object? text = XTilePropertyValueCodec.Unwrap(new PropertyValue("Stone"));
        object? nullString = XTilePropertyValueCodec.Unwrap(new PropertyValue((string)null!));
        object? boolean = XTilePropertyValueCodec.Unwrap(new PropertyValue(true));
        object? integer = XTilePropertyValueCodec.Unwrap(new PropertyValue(42));
        object? single = XTilePropertyValueCodec.Unwrap(new PropertyValue(1.25f));
        AssertEqual(typeof(string), text?.GetType(), "xTile string native type");
        AssertEqual(typeof(bool), boolean?.GetType(), "xTile bool native type");
        AssertEqual(typeof(int), integer?.GetType(), "xTile int native type");
        AssertEqual(typeof(float), single?.GetType(), "xTile float native type");
        AssertEqual("Stone", text, "xTile string value");
        AssertEqual(null, nullString, "xTile nullable string value is preserved");
        AssertEqual(true, boolean, "xTile bool value");
        AssertEqual(42, integer, "xTile int value");
        AssertEqual(1.25f, single, "xTile float value");
        AssertEqual("ordinary", XTilePropertyValueCodec.Unwrap("ordinary"), "non-wrapper values pass through");
        AssertEqual(null, XTilePropertyValueCodec.Unwrap(null), "null values pass through");
        AssertThrows<InvalidOperationException>(() => XTilePropertyValueCodec.Unwrap(new PropertyValue((object)1.5d)), "unsupported native xTile type is rejected");
    }
    private static void TestDungeonCharacterLocationContext()
    {
        const string valid = "{\"currentLocationRef\":{\"locationName\":\"UndergroundMine60\",\"isStructure\":false}}";
        DungeonCharacterLocationContext.ValidateSavedPayload(valid, "UndergroundMine60");
        DungeonCharacterLocationContext.ValidateCurrentLocation("UndergroundMine60", "UndergroundMine60");

        AssertThrows<NotSupportedException>(() =>
            DungeonCharacterLocationContext.ValidateSavedPayload(valid, "UndergroundMine70"),
            "saved Character location must match the exact generated floor");
        AssertThrows<NotSupportedException>(() =>
            DungeonCharacterLocationContext.ValidateSavedPayload(
                "{\"currentLocationRef\":{\"locationName\":\"UndergroundMine60\",\"isStructure\":true}}",
                "UndergroundMine60"),
            "a structure reference is not a generated floor reference");
        AssertThrows<NotSupportedException>(() =>
            DungeonCharacterLocationContext.ValidateCurrentLocation("IslandSouth", "UndergroundMine60"),
            "live Character must still belong to the generated floor");
        AssertThrows<NotSupportedException>(() =>
            DungeonCharacterLocationContext.ValidateSavedPayload("{}", "UndergroundMine60"),
            "missing location reference must fail closed");
        AssertThrows<InvalidDataException>(() =>
            DungeonCharacterLocationContext.ValidateSavedPayload("{invalid", "UndergroundMine60"),
            "malformed Character payload must be rejected");
    }

    private static void TestDungeonDebrisClrStateCodec()
    {
        static FieldInfo Field(object target, string name) =>
            target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public
                | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            ?? throw new MissingFieldException(target.GetType().FullName, name);
        static void Set(object target, string name, object value) => Field(target, name).SetValue(target, value);
        static T Read<T>(object target, string name) => (T)Field(target, name).GetValue(target)!;

        var debris = new StardewValley.Debris();
        var first = new StardewValley.Chunk();
        var second = new StardewValley.Chunk();
        debris.Chunks.Add(first);
        debris.Chunks.Add(second);
        var hover = new StardewValley.NPC { Name = "Target", DefaultPosition = new Microsoft.Xna.Framework.Vector2(128f, 192f) };
        debris.toHover = hover;

        Set(debris, "relativeXPosition", 12.5f);
        Set(debris, "timeSinceDoneBouncing", 345.25f);
        Set(debris, "movingUp", true);
        Set(debris, "isFishable", true);
        Set(debris, "movingFinalYLevel", true);
        Set(debris, "animationTimer", 611.5f);
        Set(debris, "timeBeforeReturnToDroppingPlayer", 735);
        Set(first, "bounces", 2);
        Set(first, "bob", 1.25f);
        Set(first, "hitWall", true);
        Set(first, "rotation", 0.75f);
        Set(first, "rotationVelocity", -0.125f);
        Set(second, "bounces", 4);
        Set(second, "bob", -2.5f);
        Set(second, "hitWall", false);
        Set(second, "rotation", 1.5f);
        Set(second, "rotationVelocity", 0.25f);

        DungeonDebrisClrState captured = DungeonDebrisClrStateCodec.Capture(
            debris, typeof(StardewValley.Debris), typeof(StardewValley.Chunk),
            target => ReferenceEquals(target, hover) ? "character:target" : null);
        AssertEqual(2, captured.Chunks.Count, "all actual Chunk CLR records are captured");
        AssertEqual("character:target", captured.HoverReference!, "toHover is stored as a stable reference token");
        DungeonDebrisClrState decoded = DungeonDebrisClrStateCodec.Deserialize(
            DungeonDebrisClrStateCodec.Serialize(captured));

        Set(debris, "relativeXPosition", -1f);
        Set(debris, "timeSinceDoneBouncing", 1f);
        Set(debris, "movingUp", false);
        Set(debris, "isFishable", false);
        Set(debris, "movingFinalYLevel", false);
        Set(debris, "animationTimer", 0f);
        Set(debris, "timeBeforeReturnToDroppingPlayer", 0);
        debris.toHover = null;
        Set(first, "bounces", 0);
        Set(first, "bob", 0f);
        Set(first, "hitWall", false);
        Set(first, "rotation", 0f);
        Set(first, "rotationVelocity", 0f);
        Set(second, "bounces", 0);
        Set(second, "bob", 0f);
        Set(second, "hitWall", false);
        Set(second, "rotation", 0f);
        Set(second, "rotationVelocity", 0f);

        DungeonDebrisClrStateCodec.Restore(
            debris, typeof(StardewValley.Debris), typeof(StardewValley.Chunk), decoded,
            token => token == "character:target" ? hover : null);
        AssertEqual(12.5f, Read<float>(debris, "relativeXPosition"), "relativeXPosition is restored");
        AssertEqual(345.25f, Read<float>(debris, "timeSinceDoneBouncing"), "debris age timer is restored");
        Assert(Read<bool>(debris, "movingUp") && Read<bool>(debris, "isFishable")
            && Read<bool>(debris, "movingFinalYLevel"), "debris movement and fishing flags are restored");
        AssertEqual(611.5f, Read<float>(debris, "animationTimer"), "debris animation timer is restored");
        AssertEqual(735, Read<int>(debris, "timeBeforeReturnToDroppingPlayer"), "player return timer is restored");
        Assert(ReferenceEquals(hover, debris.toHover), "toHover is rebound to the exact resolved Character reference");
        AssertEqual(2, Read<int>(first, "bounces"), "first Chunk bounce count is restored");
        AssertEqual(1.25f, Read<float>(first, "bob"), "first Chunk bob is restored");
        Assert(Read<bool>(first, "hitWall"), "first Chunk wall state is restored");
        AssertEqual(0.75f, Read<float>(first, "rotation"), "first Chunk rotation is restored");
        AssertEqual(-0.125f, Read<float>(first, "rotationVelocity"), "first Chunk rotation velocity is restored");
        AssertEqual(4, Read<int>(second, "bounces"), "second Chunk bounce count is restored");
        AssertEqual(-2.5f, Read<float>(second, "bob"), "second Chunk bob is restored");

        Set(debris, "relativeXPosition", 999f);
        DungeonDebrisClrState missingReference = DungeonDebrisClrStateCodec.Deserialize(
            DungeonDebrisClrStateCodec.Serialize(captured));
        AssertThrows<NotSupportedException>(() => DungeonDebrisClrStateCodec.Restore(
            debris, typeof(StardewValley.Debris), typeof(StardewValley.Chunk), missingReference,
            _ => null), "unresolved toHover references are rejected before mutation");
        AssertEqual(999f, Read<float>(debris, "relativeXPosition"),
            "failed reference resolution leaves the target CLR state untouched");

        DungeonDebrisClrState wrongChunkCount = DungeonDebrisClrStateCodec.Deserialize(
            DungeonDebrisClrStateCodec.Serialize(captured));
        wrongChunkCount.Chunks.RemoveAt(0);
        AssertThrows<InvalidDataException>(() => DungeonDebrisClrStateCodec.Restore(
            debris, typeof(StardewValley.Debris), typeof(StardewValley.Chunk), wrongChunkCount,
            _ => hover), "CLR restore requires the NetFields-restored Chunk count to match exactly");
        AssertEqual(999f, Read<float>(debris, "relativeXPosition"),
            "Chunk count mismatch is detected before any CLR field is changed");

        DungeonDebrisClrState nonFinite = DungeonDebrisClrStateCodec.Deserialize(
            DungeonDebrisClrStateCodec.Serialize(captured));
        nonFinite.AnimationTimer = float.NaN;
        AssertThrows<InvalidDataException>(() => DungeonDebrisClrStateCodec.Restore(
            debris, typeof(StardewValley.Debris), typeof(StardewValley.Chunk), nonFinite,
            _ => hover), "non-finite Debris CLR values are rejected");

        AssertThrows<NotSupportedException>(() => DungeonDebrisClrStateCodec.Capture(
            debris, typeof(StardewValley.NPC), typeof(StardewValley.Chunk), _ => "unused"),
            "a non-exact Debris runtime type cannot be captured");
        AssertThrows<NotSupportedException>(() => DungeonDebrisClrStateCodec.Capture(
            debris, typeof(StardewValley.Debris), typeof(StardewValley.Chunk), _ => null),
            "non-null toHover cannot be captured without a stable reference token");
    }

    private static void TestDungeonMonsterNetFieldsCodec()
    {
        var monster = new StardewValley.Monsters.Monster();
        monster.currentLocationRef.locationName.Value = "UndergroundMine121";
        monster.currentLocationRef.isStructure.Value = false;
        monster.health.Value = 9;
        DungeonNetFieldsSnapshot saved = DungeonMonsterNetFieldsCodec.Capture(monster);
        monster.health.Value = 2;
        monster.currentLocationRef.Dirty = false;
        monster.currentLocationRef.locationName.Value = "DifferentLocation";
        monster.currentLocationRef.isStructure.Value = true;
        Assert(monster.currentLocationRef.Dirty, "NetLocationRef visible callbacks mark only their own dirty state");
        monster.currentLocationRef.Dirty = false;
        monster.sprite.Value = new StardewValley.AnimatedSprite();
        DungeonMonsterNetFieldsCodec.Restore(monster, saved);
        AssertEqual(9, monster.health.Value, "full NetFields restore must recover the exact captured health value");
        AssertEqual("UndergroundMine121", monster.currentLocationRef.locationName.Value, "NetLocationRef name restores from snapshot");
        Assert(!monster.currentLocationRef.isStructure.Value, "NetLocationRef structure flag restores from snapshot");
        Assert(monster.currentLocationRef.Dirty, "reviewed NetLocationRef callbacks mark dirty during NetFields restore");
        DungeonNetFieldsSnapshot verified = DungeonMonsterNetFieldsCodec.Capture(monster);
        AssertEqual(saved.Schema, verified.Schema, "NetFields schema remains stable after restore");
        AssertEqual(saved.Sha256, verified.Sha256, "NetFields binary payload round-trips exactly");

        var referenceMonster = new StardewValley.Monsters.Monster();
        var reference = new Netcode.FakeNetRef(new Netcode.FakeNetRefTarget());
        referenceMonster.NetFields.AddFields(reference);
        DungeonNetFieldsSnapshot referenceSnapshot = DungeonMonsterNetFieldsCodec.Capture(referenceMonster);
        reference.Value = new Netcode.FakeNetRefTarget();
        DungeonMonsterNetFieldsCodec.Restore(referenceMonster, referenceSnapshot);
        Assert(reference.Value is Netcode.FakeNetRefTarget,
            "NetRef target type must be restored only when present in the factory-created graph allow-list");

        var callbackMonster = new StardewValley.Monsters.Monster();
        callbackMonster.health.AddVisibleHandler((Action)(() => { }));
        AssertThrows<NotSupportedException>(() => DungeonMonsterNetFieldsCodec.Capture(callbackMonster),
            "unknown NetField callbacks must block full-state capture");

        var serializerMonster = new StardewValley.Monsters.Monster();
        var serializedReference = new Netcode.FakeNetRef(new Netcode.FakeNetRefTarget())
        {
            Serializer = new System.Xml.Serialization.XmlSerializer(typeof(Netcode.FakeNetRefTarget))
        };
        serializerMonster.NetFields.AddFields(serializedReference);
        AssertThrows<NotSupportedException>(() => DungeonMonsterNetFieldsCodec.Capture(serializerMonster),
            "XML-backed NetRef serializers must remain unsupported");

        var conflictMonster = new StardewValley.Monsters.Monster();
        var conflictReference = new Netcode.FakeNetRef(new Netcode.FakeNetRefTarget());
        conflictReference.AddConflictHandler((Action)(() => { }));
        conflictMonster.NetFields.AddFields(conflictReference);
        AssertThrows<NotSupportedException>(() => DungeonMonsterNetFieldsCodec.Capture(conflictMonster),
            "unreviewed NetRef conflict callbacks must remain unsupported");
    }

    private static void TestDungeonNetFieldsTypeManifest()
    {
        byte[] allowedBytes;
        using (var stream = new MemoryStream())
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write("StardewValley.Monsters.GreenSlime");
            writer.Write("VolcanoDungeon1");
            writer.Flush();
            allowedBytes = stream.ToArray();
        }
        DungeonNetFieldsPayloadContract.ValidateEmbeddedTypeNames(
            allowedBytes, new HashSet<string>(new[] { "StardewValley.Monsters.GreenSlime" }, StringComparer.Ordinal));

        byte[] unknownType;
        using (var stream = new MemoryStream())
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write("ModdedNamespace.CustomMonster");
            writer.Flush();
            unknownType = stream.ToArray();
        }
        AssertThrows<NotSupportedException>(() =>
            DungeonNetFieldsPayloadContract.ValidateEmbeddedTypeNames(
                unknownType, new HashSet<string>(new[] { "StardewValley.Monsters.GreenSlime" }, StringComparer.Ordinal)),
            "unknown NetRef types must be rejected before NetFields.ReadFull can instantiate them");

        byte[] dottedValue;
        using (var stream = new MemoryStream())
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            writer.Write("mod.data");
            writer.Flush();
            dottedValue = stream.ToArray();
        }
        AssertThrows<NotSupportedException>(() =>
            DungeonNetFieldsPayloadContract.ValidateEmbeddedTypeNames(
                dottedValue, new HashSet<string>(StringComparer.Ordinal)),
            "ambiguous dotted strings fail closed rather than being treated as harmless values");
    }

    private static void TestDungeonNetFieldsPayloadContract()
    {
        byte[] bytes = { 1, 2, 3, 4, 5 };
        string payload = Convert.ToBase64String(bytes);
        string hash = DungeonNetFieldsPayloadContract.ComputeSha256(bytes);
        string schema = DungeonNetFieldsPayloadContract.ComputeSha256(System.Text.Encoding.UTF8.GetBytes("NetFields-v1|NetInt|NetVector2"));

        byte[] decoded = DungeonNetFieldsPayloadContract.Validate(
            DungeonNetFieldsPayloadContract.CurrentFormat, schema, payload, hash, "netfields test");
        Assert(decoded.SequenceEqual(bytes), "valid NetFields payload is preserved exactly");

        AssertThrows<InvalidDataException>(() =>
            DungeonNetFieldsPayloadContract.Validate("xml", schema, payload, hash, "bad format"),
            "unknown NetFields formats are rejected");
        AssertThrows<InvalidDataException>(() =>
            DungeonNetFieldsPayloadContract.Validate(DungeonNetFieldsPayloadContract.CurrentFormat, "bad-schema", payload, hash, "bad schema"),
            "invalid NetFields schema fingerprints are rejected");
        AssertThrows<InvalidDataException>(() =>
            DungeonNetFieldsPayloadContract.Validate(DungeonNetFieldsPayloadContract.CurrentFormat, schema, "not-base64", hash, "bad base64"),
            "malformed NetFields bytes are rejected");
        AssertThrows<InvalidDataException>(() =>
            DungeonNetFieldsPayloadContract.Validate(DungeonNetFieldsPayloadContract.CurrentFormat, schema, payload, new string('0', 64), "bad hash"),
            "tampered NetFields payloads are rejected");
        AssertThrows<InvalidDataException>(() =>
            DungeonNetFieldsPayloadContract.Validate(DungeonNetFieldsPayloadContract.CurrentFormat, schema,
                Convert.ToBase64String(new byte[DungeonNetFieldsPayloadContract.MaximumPayloadBytes + 1]),
                DungeonNetFieldsPayloadContract.ComputeSha256(new byte[DungeonNetFieldsPayloadContract.MaximumPayloadBytes + 1]),
                "oversized payload"),
            "oversized NetFields payloads are rejected");

        long maxEncodedLength = ((DungeonNetFieldsPayloadContract.MaximumPayloadBytes + 2L) / 3L) * 4L;
        AssertThrows<InvalidDataException>(() =>
            DungeonNetFieldsPayloadContract.Validate(DungeonNetFieldsPayloadContract.CurrentFormat, schema,
                new string('A', checked((int)maxEncodedLength + 4)), hash, "oversized base64"),
            "oversized base64 strings are rejected before decoding and allocating the byte array");
    }

    private static void TestDungeonCurrentFloorContract()
    {
        DungeonCurrentFloorContract.ValidateSingleFloor(
            new[] { "UndergroundMine90" }, "UndergroundMine90", "current-floor test");

        AssertThrows<InvalidDataException>(() =>
            DungeonCurrentFloorContract.ValidateSingleFloor(
                new[] { "UndergroundMine90", "UndergroundMine95" }, "UndergroundMine90", "two-floor test"),
            "a sidecar containing all cached floors is rejected");
        AssertThrows<InvalidDataException>(() =>
            DungeonCurrentFloorContract.ValidateSingleFloor(
                Array.Empty<string>(), "UndergroundMine90", "empty-floor test"),
            "a missing current floor is rejected");
        AssertThrows<InvalidDataException>(() =>
            DungeonCurrentFloorContract.ValidateSingleFloor(
                new[] { "UndergroundMine95" }, "UndergroundMine90", "wrong-floor test"),
            "a sidecar for a different floor is rejected");
        AssertThrows<InvalidDataException>(() =>
            DungeonCurrentFloorContract.ValidateSingleFloor(
                new[] { "UndergroundMine90" }, string.Empty, "untrusted-current-floor test"),
            "an unknown current floor identity is rejected");

        DungeonCurrentFloorContract.ValidateRuntimeLocationIdentity("UndergroundMine90", "UndergroundMine90");
        DungeonCurrentFloorContract.ValidateRuntimeLocationIdentity("Farm", "Farm");
        AssertThrows<InvalidDataException>(() =>
            DungeonCurrentFloorContract.ValidateRuntimeLocationIdentity(null, "Farm"),
            "a missing game current location is not misclassified as an ordinary-world save");
        AssertThrows<InvalidDataException>(() =>
            DungeonCurrentFloorContract.ValidateRuntimeLocationIdentity("Farm", null),
            "a missing farmer location is not misclassified as an ordinary-world save");
        AssertThrows<InvalidDataException>(() =>
            DungeonCurrentFloorContract.ValidateRuntimeLocationIdentity("UndergroundMine90", "Farm"),
            "a game/farmer location mismatch is rejected before snapshot selection");
    }

    private static void TestDungeonFloorAdapterRegistry()
    {
        var registry = new DungeonFloorAdapterRegistry<string>(new IDungeonFloorAdapter<string>[]
        {
            new FloorAdapterStub("mine", "mine-factory"),
            new FloorAdapterStub("volcano", "volcano-factory")
        });

        AssertEqual("mine-factory:UndergroundMine90",
            registry.Create(new DungeonFloorDto { Kind = "mine", Name = "UndergroundMine90" }),
            "mine DTO dispatches only to its exact adapter");
        AssertEqual("volcano-factory:VolcanoDungeon5",
            registry.Create(new DungeonFloorDto { Kind = "volcano", Name = "VolcanoDungeon5" }),
            "volcano DTO dispatches only to its exact adapter");
        AssertThrows<NotSupportedException>(
            () => registry.Create(new DungeonFloorDto { Kind = "unknown", Name = "Unknown" }),
            "unknown floor kinds must fail closed");
        AssertThrows<InvalidOperationException>(
            () => new DungeonFloorAdapterRegistry<string>(new IDungeonFloorAdapter<string>[]
            {
                new FloorAdapterStub("mine", "first"),
                new FloorAdapterStub("mine", "second")
            }),
            "duplicate floor adapter kinds must be rejected");
        AssertThrows<InvalidDataException>(
            () => registry.Create(new DungeonFloorDto { Name = "MissingKind" }),
            "a floor DTO without a kind must be rejected");
    }

    private static void TestDungeonFloorOrdering()
    {
        var floors = new List<DungeonFloorDto>
        {
            new DungeonFloorDto { Kind = "volcano", Name = "VolcanoDungeon10", Level = 10 },
            new DungeonFloorDto { Kind = "mine", Name = "UndergroundMine10", Level = 10 },
            new DungeonFloorDto { Kind = "mine", Name = "UndergroundMine2", Level = 2 },
            new DungeonFloorDto { Kind = "volcano", Name = "VolcanoDungeon2", Level = 2 }
        };

        List<DungeonFloorDto> ordered = DungeonFloorOrdering.InFactoryOrder(floors);
        AssertEqual("UndergroundMine2", ordered[0].Name, "mine levels are ordered numerically");
        AssertEqual("UndergroundMine10", ordered[1].Name, "mine floors precede volcano floors");
        AssertEqual("VolcanoDungeon2", ordered[2].Name, "volcano levels are ordered numerically");
        AssertEqual("VolcanoDungeon10", ordered[3].Name, "higher volcano floor follows lower floor");
    }

    private static void TestDungeonCacheDisposal()
    {
        var first = new CacheDisposalFixture(throwOnDispose: true);
        var second = new CacheDisposalFixture(throwOnDispose: false);
        var items = new List<CacheDisposalFixture> { first, second };
        int reported = 0;
        int clearCalls = 0;

        DungeonCacheDisposal.DisposeAndClear(
            items,
            item => item.Dispose(),
            () => { items.Clear(); clearCalls++; },
            _ => reported++);

        AssertEqual(1, first.DisposeCalls, "first resource disposal attempted");
        AssertEqual(1, second.DisposeCalls, "later resources still disposed after one failure");
        AssertEqual(0, first.GameplayCleanupCalls, "gameplay cleanup is never invoked");
        AssertEqual(0, second.GameplayCleanupCalls, "gameplay cleanup is never invoked for later items");
        AssertEqual(1, reported, "disposal failure is reported once");
        AssertEqual(1, clearCalls, "cache collection is cleared exactly once");
        AssertEqual(0, items.Count, "cache collection is empty");
    }

    private sealed class CacheDisposalFixture
    {
        private readonly bool throwOnDispose;
        public CacheDisposalFixture(bool throwOnDispose) => this.throwOnDispose = throwOnDispose;
        public int DisposeCalls { get; private set; }
        public int GameplayCleanupCalls { get; private set; }
        public void GameplayCleanup() => this.GameplayCleanupCalls++;
        public void Dispose()
        {
            this.DisposeCalls++;
            if (this.throwOnDispose)
                throw new InvalidOperationException("fixture disposal failure");
        }
    }

    private static void TestDungeonReflectionReader()
    {
        var fixture = new ReflectionReaderFixture();
        AssertEqual("public-value", DungeonReflection.ReadMember(fixture, "Good"), "public property read");
        AssertEqual("private-value", DungeonReflection.ReadMember(fixture, "hidden"), "private field read");
        AssertEqual("base-private-value", DungeonReflection.ReadMember(new ReflectionReaderDerivedFixture(), "baseHidden"),
            "private base-class field read");
        AssertEqual(null, DungeonReflection.ReadMember(fixture, "Missing"), "missing optional member returns null");
        AssertThrows<InvalidOperationException>(() => DungeonReflection.ReadMember(fixture, "Broken"), "throwing property getter is not silently treated as missing");
    }
    private sealed class ReflectionReaderFixture
    {
        private readonly string hidden = "private-value";
        public string Good => "public-value";
        public string Broken => throw new InvalidOperationException("fixture getter failure");
        public string ReadHidden() => this.hidden;
    }
    private class ReflectionReaderBaseFixture
    {
        private readonly string baseHidden = "base-private-value";
        public string ReadBaseHidden() => this.baseHidden;
    }
    private sealed class ReflectionReaderDerivedFixture : ReflectionReaderBaseFixture { }

    private static void TestDungeonNetFieldUnwrap()
    {
        var integer = new Netcode.NetField<int> { Value = 42 };
        AssertEqual(42, DungeonReflection.UnwrapNetFieldValue(integer), "NetField integer Value is unwrapped");

        var nullable = new Netcode.NetField<string?> { Value = null };
        AssertEqual(null, DungeonReflection.UnwrapNetFieldValue(nullable), "a null NetField.Value remains null");

        var ordinary = new OrdinaryValueFixture { Value = "keep-wrapper" };
        Assert(ReferenceEquals(ordinary, DungeonReflection.UnwrapNetFieldValue(ordinary)),
            "ordinary Value properties must not be mistaken for NetField wrappers");
    }

    private sealed class OrdinaryValueFixture
    {
        public string Value { get; set; } = string.Empty;
    }

    private static void TestDungeonTileIndexPropertyKey()
    {
        Assert(
            DungeonTileIndexPropertyKey.TryParse("@TileIndex@124@Type", out int tileIndex, out string propertyName),
            "valid xTile tile-index property key must parse");
        AssertEqual(124, tileIndex, "tile index is preserved");
        AssertEqual("Type", propertyName, "property name is preserved");

        Assert(
            DungeonTileIndexPropertyKey.TryParse("@TileIndex@0@Action", out int zeroIndex, out string zeroProperty),
            "zero tile index must parse");
        AssertEqual(0, zeroIndex, "zero tile index is preserved");
        AssertEqual("Action", zeroProperty, "zero-index property name is preserved");

        Assert(!DungeonTileIndexPropertyKey.TryParse("@TileIndex@-1@Type", out _, out _),
            "negative tile indices must be rejected");
        Assert(!DungeonTileIndexPropertyKey.TryParse("@TileIndex@124@", out _, out _),
            "empty property names must be rejected");
        Assert(!DungeonTileIndexPropertyKey.TryParse("OrdinarySheetProperty", out _, out _),
            "ordinary sheet properties must not be mistaken for tile-index properties");
    }

    private static void TestDungeonRollbackJournal()
    {
        var order = new List<string>();
        var journal = new DungeonRollbackJournal();
        journal.Enlist("map", () => order.Add("map"));
        journal.Enlist("entity", () =>
        {
            order.Add("entity");
            throw new InvalidOperationException("injected rollback failure");
        });
        journal.Enlist("collection", () => order.Add("collection"));

        IReadOnlyList<Exception> failures = journal.Rollback();
        AssertEqual("collection,entity,map", string.Join(",", order),
            "rollback runs only enlisted mutations in reverse order and continues after a failed step");
        AssertEqual(1, failures.Count, "one rollback failure is reported");
        Assert(failures[0].Message.Contains("entity", StringComparison.Ordinal),
            "rollback failure identifies the failed named step");
        Assert(failures[0].InnerException is InvalidOperationException,
            "rollback failure preserves the original exception");
        AssertThrows<InvalidOperationException>(() => journal.Rollback(),
            "a rollback journal cannot be executed twice");
        AssertThrows<InvalidOperationException>(() => journal.Enlist("late", () => { }),
            "a rollback journal cannot accept new actions after execution");
    }

    private static void TestDungeonRollbackJournalPartialApplyFailure()
    {
        var world = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["map"] = "before-map",
            ["entity"] = "before-entity",
            ["untouched-collection"] = "before-collection"
        };
        var order = new List<string>();
        var journal = new DungeonRollbackJournal();

        try
        {
            // The integration contract is enlist-before-mutate, so even an Apply method
            // which changes state and then throws has a rollback action already recorded.
            journal.Enlist("map", () => { order.Add("map"); world["map"] = "before-map"; });
            world["map"] = "after-map";
            journal.Enlist("entity", () => { order.Add("entity"); world["entity"] = "before-entity"; });
            world["entity"] = "partially-applied-entity";
            throw new InvalidOperationException("injected failure after partial entity mutation");
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("partial entity mutation", StringComparison.Ordinal))
        {
            IReadOnlyList<Exception> failures = journal.Rollback();
            AssertEqual(0, failures.Count, "partial-apply rollback has no failures");
        }

        AssertEqual("before-map", world["map"], "earlier map mutation is restored");
        AssertEqual("before-entity", world["entity"], "partially applied failing entity is restored");
        AssertEqual("before-collection", world["untouched-collection"],
            "a collection not yet reached by the restore pipeline is not mutated");
        AssertEqual("entity,map", string.Join(",", order),
            "only reached mutation phases are rolled back in reverse order");
    }

    private static void TestDungeonRestoreTransactionCore()
    {
        var world = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["mine1"] = "before-1",
            ["mine2"] = "before-2",
            ["volcano1"] = "before-3"
        };
        var applied = new List<string>();
        var steps = new List<DungeonRestoreStep<Dictionary<string, string>, string>>
        {
            new DungeonRestoreStep<Dictionary<string, string>, string>(
                "mine1", world, target => target["mine1"],
                (target, _) => { target["mine1"] = "after-1"; applied.Add("mine1"); },
                target => target["mine1"] == "after-1",
                (target, state) => target["mine1"] = state),
            new DungeonRestoreStep<Dictionary<string, string>, string>(
                "mine2", world, target => target["mine2"],
                (target, _) => { target["mine2"] = "after-2"; applied.Add("mine2"); },
                target => target["mine2"] == "after-2",
                (target, state) => target["mine2"] = state),
            new DungeonRestoreStep<Dictionary<string, string>, string>(
                "volcano1", world, target => target["volcano1"],
                (target, _) => { target["volcano1"] = "corrupt"; throw new InvalidOperationException("injected apply failure"); },
                target => target["volcano1"] == "after-3",
                (target, state) => target["volcano1"] = state)
        };

        DungeonRestoreTransactionException? failure = null;
        try
        {
            DungeonRestoreTransaction.Execute(steps);
        }
        catch (DungeonRestoreTransactionException ex)
        {
            failure = ex;
        }
        if (failure == null)
            throw new Exception("failed floor apply must abort the entire restore transaction");
        AssertEqual("volcano1", failure.FailedStep, "transaction reports the failing floor");
        AssertEqual("before-1", world["mine1"], "first floor is rolled back");
        AssertEqual("before-2", world["mine2"], "second floor is rolled back");
        AssertEqual("before-3", world["volcano1"], "partially-mutated failing floor is rolled back");
        AssertEqual(0, failure.RollbackFailures.Count, "successful rollback has no rollback failures");

        var captureCount = 0;
        var captureFailureSteps = new List<DungeonRestoreStep<Dictionary<string, string>, string>>
        {
            new DungeonRestoreStep<Dictionary<string, string>, string>(
                "mine1", world, target => { captureCount++; return target["mine1"]; },
                (target, _) => target["mine1"] = "should-not-apply",
                target => true, (target, state) => target["mine1"] = state),
            new DungeonRestoreStep<Dictionary<string, string>, string>(
                "mine2", world, _ => throw new InvalidOperationException("rollback snapshot unavailable"),
                (target, _) => target["mine2"] = "should-not-apply",
                target => true, (target, state) => target["mine2"] = state)
        };
        AssertThrows<InvalidOperationException>(() => DungeonRestoreTransaction.Execute(captureFailureSteps),
            "rollback snapshots must be captured before any mutation");
        AssertEqual(1, captureCount, "all rollback captures run before apply begins");
        AssertEqual("before-1", world["mine1"], "capture failure leaves world untouched");
    }

    private static void TestDungeonRestoreTransactionRejectsNullSnapshot()
    {
        var world = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["mine"] = "before"
        };
        int applyCalls = 0;
        var steps = new List<DungeonRestoreStep<Dictionary<string, string>, object>>
        {
            new DungeonRestoreStep<Dictionary<string, string>, object>(
                "mine-valid", world, _ => new object(),
                (target, _) => { applyCalls++; target["mine"] = "after"; },
                target => target["mine"] == "after",
                (target, _) => target["mine"] = "before"),
            new DungeonRestoreStep<Dictionary<string, string>, object>(
                "mine-null-snapshot", world, _ => null!,
                (target, _) => { applyCalls++; target["mine"] = "must-not-apply"; },
                _ => true,
                (_, _) => { })
        };

        AssertThrows<InvalidOperationException>(() => DungeonRestoreTransaction.Execute(steps),
            "a null rollback snapshot must reject the transaction during capture");
        AssertEqual(0, applyCalls, "null rollback snapshot prevents every apply callback");
        AssertEqual("before", world["mine"], "null rollback snapshot leaves all targets untouched");
    }

    private static void TestDungeonRestoreTransactionFreezesSteps()
    {
        var world = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["first"] = "before",
            ["second"] = "before"
        };
        int applyCalls = 0;
        var steps = new List<DungeonRestoreStep<Dictionary<string, string>, object>>();
        steps.Add(new DungeonRestoreStep<Dictionary<string, string>, object>(
            "first", world,
            _ => { steps.Clear(); return new object(); },
            (target, _) => { applyCalls++; target["first"] = "after"; },
            target => target["first"] == "after",
            (target, _) => target["first"] = "before"));
        steps.Add(new DungeonRestoreStep<Dictionary<string, string>, object>(
            "second", world, _ => new object(),
            (target, _) => { applyCalls++; target["second"] = "after"; },
            target => target["second"] == "after",
            (target, _) => target["second"] = "before"));

        DungeonRestoreTransaction.Execute(steps);
        AssertEqual(0, steps.Count, "the callback was able to mutate only the caller-owned list");
        AssertEqual(2, applyCalls, "the frozen transaction still applies every originally planned step");
        AssertEqual("after", world["first"], "first frozen step is applied");
        AssertEqual("after", world["second"], "second frozen step is applied");
    }

    private sealed class PairsTestCollection : IEnumerable
    {
        public PairsTestCollection(IEnumerable<KeyValuePair<string, int>> pairs)
        {
            Pairs = pairs.ToArray();
        }

        public IEnumerable<KeyValuePair<string, int>> Pairs { get; }

        public IEnumerator GetEnumerator()
        {
            yield return new Dictionary<string, int> { ["wrapper"] = 0 };
        }
    }

    private sealed class InvalidPairsTestCollection : IEnumerable
    {
        public object Pairs => new object();
        public IEnumerator GetEnumerator()
        {
            yield return "fallback-must-not-run";
        }
    }

    private sealed class NullPairsTestCollection : IEnumerable
    {
        public object? Pairs => null;
        public IEnumerator GetEnumerator()
        {
            yield return "fallback-must-not-run";
        }
    }

    private sealed class FakeDungeonEntityAdapter : IDungeonEntityRestoreAdapter
    {
        private readonly string collection;
        private readonly string runtimeTypeId;
        public FakeDungeonEntityAdapter(string collection = "objects", string runtimeTypeId = "StardewValley.Object")
        {
            this.collection = collection;
            this.runtimeTypeId = runtimeTypeId;
        }
        public string Collection => collection;
        public string RuntimeTypeId => runtimeTypeId;
        public bool AllowsPositionDelta { get; set; }
        public bool AllowsListIndexPayloadDelta { get; set; }
        public int PreflightCalls { get; private set; }
        public void Preflight(object existing, DungeonEntityDto saved) => PreflightCalls++;
        public object CaptureRollback(object existing) => existing.ToString() ?? string.Empty;
        public void Apply(object existing, DungeonEntityDto saved) { }
        public bool Verify(object existing, DungeonEntityDto saved) => true;
        public void Rollback(object existing, object snapshot) { }
    }


    private sealed class FakeDungeonEntityCollectionMutationAdapter : IDungeonEntityCollectionMutationAdapter
    {
        private readonly List<string> members;
        private HashSet<string> expectedMembers = new HashSet<string>(StringComparer.Ordinal);
        public string Collection { get; }
        public bool FailPreflight { get; set; }
        public bool FailAfterFirstMutation { get; set; }
        public bool FailVerification { get; set; }
        public bool ReturnNullSnapshot { get; set; }
        public bool FailCapture { get; set; }
        public int CaptureCalls { get; private set; }
        public int ApplyCalls { get; private set; }

        public FakeDungeonEntityCollectionMutationAdapter(string collection, List<string> members)
        {
            Collection = collection;
            this.members = members;
        }

        public void Preflight(IReadOnlyList<DungeonEntityMembershipEntry> plannedChanges)
        {
            if (FailPreflight)
                throw new NotSupportedException("injected collection preflight rejection");
            foreach (DungeonEntityMembershipEntry entry in plannedChanges)
            {
                string actualCollection = entry.Change == DungeonEntityMembershipChange.AddedFromSnapshot
                    ? entry.Saved!.Collection
                    : entry.Generated!.State.Collection;
                if (!string.Equals(actualCollection, Collection, StringComparison.Ordinal))
                    throw new InvalidOperationException("collection adapter received a foreign entity");
            }
            expectedMembers = new HashSet<string>(members, StringComparer.Ordinal);
            foreach (DungeonEntityMembershipEntry entry in plannedChanges)
            {
                if (entry.Change == DungeonEntityMembershipChange.AddedFromSnapshot)
                    expectedMembers.Add(entry.Saved!.Key);
                else if (entry.Change == DungeonEntityMembershipChange.RemovedFromSnapshot)
                    expectedMembers.Remove(entry.Generated!.State.Key);
            }
        }

        public object CaptureRollback(IReadOnlyList<DungeonEntityMembershipEntry> plannedChanges)
        {
            CaptureCalls++;
            if (FailCapture)
                throw new IOException("injected rollback snapshot capture failure");
            if (ReturnNullSnapshot)
                return null!;
            return members.ToArray();
        }

        public void Apply(IReadOnlyList<DungeonEntityMembershipEntry> plannedChanges)
        {
            ApplyCalls++;
            int changed = 0;
            foreach (DungeonEntityMembershipEntry entry in plannedChanges)
            {
                if (entry.Change == DungeonEntityMembershipChange.AddedFromSnapshot)
                    members.Add(entry.Saved!.Key);
                else if (entry.Change == DungeonEntityMembershipChange.RemovedFromSnapshot)
                    members.Remove(entry.Generated!.State.Key);
                changed++;
                if (FailAfterFirstMutation && changed == 1)
                    throw new InvalidOperationException("injected partial collection mutation");
            }
        }

        public bool Verify(IReadOnlyList<DungeonEntityMembershipEntry> plannedChanges)
        {
            if (FailVerification)
                return false;
            // The fake checks exact membership; concrete adapters must also verify
            // collection-specific ordering and object state where those semantics apply.
            return members.Count == expectedMembers.Count
                && expectedMembers.SetEquals(members);
        }

        public void RestoreRollback(object snapshot)
        {
            members.Clear();
            members.AddRange((string[])snapshot);
        }
    }

    private static void TestDungeonEntityStableIdentity()
    {
        string listIdentity = DungeonEntityStableIdentity.Create(null, 4, 0);
        AssertEqual("list-index:4", listIdentity,
            "list-backed identity must use the stable collection slot");
        Assert(DungeonEntityStableIdentity.IsListIndex(listIdentity),
            "list-index identities must be distinguishable from dictionary identities");
        Assert(!DungeonEntityStableIdentity.IsListIndex("12,18#0"),
            "dictionary-backed identities must not be classified as list indices");

        string afterPayloadMutation = DungeonEntityStableIdentity.Create(null, 4, 99);
        AssertEqual(listIdentity, afterPayloadMutation,
            "mutable payload and duplicate ordinals must not affect list identity");

        string movedEntry = DungeonEntityStableIdentity.Create(null, 5, 0);
        Assert(listIdentity != movedEntry,
            "a different list slot must have a different identity");

        AssertEqual("12,18#0", DungeonEntityStableIdentity.Create("12,18", 0, 0),
            "dictionary-backed identity must preserve its stable key");
        AssertEqual("12,18#1", DungeonEntityStableIdentity.Create("12,18", 1, 1),
            "duplicate dictionary keys must retain deterministic ordinals");

        AssertThrows<ArgumentOutOfRangeException>(() => DungeonEntityStableIdentity.Create(null, -1, 0),
            "negative list indices must be rejected");
        AssertThrows<ArgumentOutOfRangeException>(() => DungeonEntityStableIdentity.Create("key", 0, -1),
            "negative duplicate ordinals must be rejected");

        string character = DungeonEntityStableIdentity.CreateCharacter(
            "StardewValley.Monsters.GreenSlime, Stardew Valley", "Green Slime", 128f, 192f);
        AssertEqual(character, DungeonEntityStableIdentity.CreateCharacter(
            "StardewValley.Monsters.GreenSlime, Stardew Valley", "Green Slime", 128f, 192f),
            "character identity is stable across mutable position and list-index changes");
        Assert(character != DungeonEntityStableIdentity.CreateCharacter(
            "StardewValley.Monsters.GreenSlime, Stardew Valley", "Green Slime", 192f, 192f),
            "different spawn anchors must produce different character identities");
        Assert(character != DungeonEntityStableIdentity.CreateCharacter(
            "StardewValley.Monsters.GreenSlime, Stardew Valley", "Blue Slime", 128f, 192f),
            "different character names must produce different identities");
        Assert(DungeonEntityStableIdentity.IsUnverifiedCharacterComposite(character),
            "assembly-qualified character composites are diagnostic only until deterministic floor identity is proven");
        Assert(!DungeonEntityStableIdentity.IsUnverifiedCharacterComposite("character:fake:Green Slime:128,192#0"),
            "synthetic test keys are not mistaken for runtime assembly-qualified composites");

        Guid debrisGuid = Guid.ParseExact("0123456789abcdef0123456789abcdef", "N");
        string debrisKey = DungeonEntityStableIdentity.CreateDebris(3, debrisGuid);
        AssertEqual("debris:0000000003:0123456789abcdef0123456789abcdef#0", debrisKey,
            "Debris identity includes fixed-width collection order and exact NetCollection GUID");
        Assert(DungeonEntityStableIdentity.TryParseDebris(debrisKey, out int debrisOrder, out Guid parsedGuid),
            "Debris identity token must parse");
        AssertEqual(3, debrisOrder, "Debris collection order survives identity parsing");
        AssertEqual(debrisGuid, parsedGuid, "Debris NetCollection GUID survives identity parsing");
        string tenthDebrisKey = DungeonEntityStableIdentity.CreateDebris(10, Guid.ParseExact(
            "fedcba9876543210fedcba9876543210", "N"));
        Assert(string.CompareOrdinal(debrisKey, tenthDebrisKey) < 0,
            "lexicographic entity planner order must preserve numeric Debris collection order");
        Assert(!DungeonEntityStableIdentity.TryParseDebris("debris:3:" + debrisGuid.ToString("N") + "#0",
            out _, out _), "non-canonical Debris order widths must be rejected");
        Assert(!DungeonEntityStableIdentity.TryParseDebris(debrisKey.Replace("#0", "#1", StringComparison.Ordinal),
            out _, out _), "non-zero duplicate ordinals must be rejected for GUID-keyed Debris");
        AssertThrows<ArgumentOutOfRangeException>(() => DungeonEntityStableIdentity.CreateDebris(-1, debrisGuid),
            "negative Debris collection order must be rejected");
        AssertThrows<ArgumentException>(() => DungeonEntityStableIdentity.CreateDebris(0, Guid.Empty),
            "empty Debris collection GUID must be rejected");
    }

    private static void TestDungeonEntityInventory()
    {
        DungeonEntityDto Entity(string collection, string typeId, string key) => new DungeonEntityDto
        {
            Collection = collection, Key = key, TypeId = typeId,
            PayloadFormat = "json", Payload = "{}"
        };

        string inventory = DungeonEntityCoverageReport.DescribeEntityTypes(new[]
        {
            Entity("characters", "StardewValley.Monsters.GreenSlime", "list-index:0"),
            Entity("characters", "StardewValley.Monsters.GreenSlime", "list-index:1"),
            Entity("objects", "StardewValley.Object", "1,1"),
            Entity("debris", "StardewValley.Debris", "list-index:0")
        });
        AssertEqual("characters | StardewValley.Monsters.GreenSlime | count=2; debris | StardewValley.Debris | count=1; objects | StardewValley.Object | count=1",
            inventory, "entity inventory must be deterministic and aggregate collection/type counts");
        AssertEqual("none", DungeonEntityCoverageReport.DescribeEntityTypes(Array.Empty<DungeonEntityDto>()),
            "empty entity inventory must be explicit");
        AssertThrows<InvalidOperationException>(() => DungeonEntityCoverageReport.DescribeEntityTypes(
            new DungeonEntityDto[] { null! }), "entity inventory must reject null entries");
        AssertThrows<InvalidOperationException>(() => DungeonEntityCoverageReport.DescribeEntityTypes(
            new[] { Entity("characters", "", "list-index:0") }), "entity inventory must reject incomplete type identity");
    }

    private static void TestDungeonEntityCoverageReport()
    {
        const string monsterTypeId = "StardewValley.Monsters.GreenSlime, Stardew Valley";
        var registry = new DungeonEntityAdapterRegistry(new IDungeonEntityRestoreAdapter[]
        {
            new FakeDungeonEntityAdapter(),
            new FakeDungeonEntityAdapter("characters", monsterTypeId)
        });
        DungeonEntityDto Entity(string collection, string typeId, string key) => new DungeonEntityDto
        {
            Collection = collection,
            Key = key,
            TypeId = typeId,
            PayloadFormat = "json",
            Payload = "{}"
        };

        IReadOnlyList<string> unsupported = DungeonEntityCoverageReport.FindUnsupported(
            new[]
            {
                Entity("objects", "StardewValley.Object", "1,1"),
                Entity("characters", monsterTypeId, "list-index:0"),
                Entity("characters", monsterTypeId, "list-index:1"),
                Entity("characters", monsterTypeId,
                    DungeonEntityStableIdentity.CreateCharacter(monsterTypeId, "Green Slime", 128f, 192f)),
                Entity("debris", "StardewValley.Debris", "list-index:0")
            },
            registry);

        AssertEqual(2, unsupported.Count, "coverage report groups unsupported adapter and identity coverage pairs");
        AssertEqual("characters | " + monsterTypeId + " | reason=identity-unverified | count=3", unsupported[0],
            "coverage report marks registered monster types PARTIAL when identity is unverified");
        AssertEqual("debris | StardewValley.Debris | reason=adapter-missing | count=1", unsupported[1],
            "coverage report includes unsupported debris adapter types");
        AssertEqual("all entity types have registered adapters and stable identities",
            DungeonEntityCoverageReport.Format(Array.Empty<string>()),
            "empty unsupported set has a positive identity-aware diagnostic");
        Assert(DungeonEntityCoverageReport.Format(unsupported).Contains("StardewValley.Debris", StringComparison.Ordinal),
            "formatted report retains every unsupported type");
        AssertThrows<InvalidOperationException>(() => DungeonEntityCoverageReport.FindUnsupported(
            new DungeonEntityDto[] { null! }, registry),
            "coverage report must reject null entries instead of silently omitting them");
        AssertThrows<InvalidOperationException>(() => DungeonEntityCoverageReport.FindUnsupported(
            new[] { Entity("", "StardewValley.Object", "bad") }, registry),
            "coverage report must reject incomplete collection/type identities");
    }


    private static void TestDungeonEntityCollectionDeltaPlanner()
    {
        DungeonEntityDto Entity(string collection, string key, string typeId = "StardewValley.Object") =>
            new DungeonEntityDto
            {
                Collection = collection, Key = key, TypeId = typeId,
                PayloadFormat = "json", Payload = "{}"
            };

        var existingTarget = new object();
        DungeonEntityDto savedMatch = Entity("objects", "1,1");
        DungeonEntityDto savedAddition = Entity("debris", "list-index:0", "StardewValley.Debris");
        DungeonEntityDto generatedMatch = Entity("objects", "1,1");
        DungeonEntityDto generatedRemoval = Entity("characters", "list-index:2", "StardewValley.Monsters.GreenSlime");

        DungeonEntityCollectionDeltaPlan plan = DungeonEntityCollectionDeltaPlanner.CreatePlan(
            new[] { savedMatch, savedAddition },
            new[]
            {
                new DungeonEntityRuntimeRecord(generatedMatch, existingTarget),
                new DungeonEntityRuntimeRecord(generatedRemoval, new object())
            });

        AssertEqual(3, plan.Entries.Count, "membership diff emits one entry for every identity");
        var mutableEntries = new List<DungeonEntityMembershipEntry>(plan.Entries);
        var immutablePlan = new DungeonEntityCollectionDeltaPlan(mutableEntries);
        mutableEntries.Clear();
        AssertEqual(3, immutablePlan.Entries.Count, "delta plan takes an immutable defensive copy of its entries");
        AssertEqual(1, plan.Matched.Count(), "existing identity is matched");
        AssertEqual(1, plan.Additions.Count(), "snapshot-only identity is an addition candidate");
        AssertEqual(1, plan.Removals.Count(), "factory-only identity is a removal candidate");
        Assert(ReferenceEquals(savedMatch, plan.Matched.Single().Saved),
            "matched entry retains the exact saved DTO");
        Assert(ReferenceEquals(existingTarget, plan.Matched.Single().Generated!.Target),
            "matched entry retains the exact runtime target");
        AssertEqual("debris", plan.Additions.Single().Saved!.Collection,
            "addition candidate points to the saved entity");
        AssertEqual("characters", plan.Removals.Single().Generated!.State.Collection,
            "removal candidate points to the generated entity");

        AssertThrows<InvalidOperationException>(() =>
            DungeonEntityCollectionDeltaPlanner.CreatePlan(
                new[] { Entity("objects", "duplicate"), Entity("objects", "duplicate") },
                Array.Empty<DungeonEntityRuntimeRecord>()),
            "duplicate saved identities are rejected");

        AssertThrows<InvalidOperationException>(() =>
            DungeonEntityCollectionDeltaPlanner.CreatePlan(
                Array.Empty<DungeonEntityDto>(),
                new[]
                {
                    new DungeonEntityRuntimeRecord(Entity("objects", "duplicate"), new object()),
                    new DungeonEntityRuntimeRecord(Entity("objects", "duplicate"), new object())
                }),
            "duplicate generated identities are rejected");

        AssertThrows<InvalidOperationException>(() =>
            DungeonEntityCollectionDeltaPlanner.CreatePlan(
                new[] { Entity("objects", "same", "StardewValley.Object") },
                new[] { new DungeonEntityRuntimeRecord(Entity("objects", "same", "StardewValley.Furniture"), new object()) }),
            "same identity with a changed runtime type is rejected");

        AssertThrows<InvalidOperationException>(() =>
            DungeonEntityCollectionDeltaPlanner.CreatePlan(
                new[] { Entity("objects", "same") },
                new[] { new DungeonEntityRuntimeRecord(
                    new DungeonEntityDto { Collection = "objects", Key = "same", TypeId = "StardewValley.Object", PayloadFormat = "xml-fragment", Payload = "<x/>" },
                    new object()) }),
            "same identity with a changed payload format is rejected");

        DungeonEntityDto movedSaved = Entity("characters", "list-index:0", "StardewValley.Monsters.GreenSlime");
        DungeonEntityDto movedGenerated = Entity("characters", "list-index:0", "StardewValley.Monsters.GreenSlime");
        movedSaved.PositionX = 64f;
        movedSaved.PositionY = 128f;
        movedSaved.TileX = 1;
        movedSaved.TileY = 2;
        movedGenerated.PositionX = 128f;
        movedGenerated.PositionY = 128f;
        movedGenerated.TileX = 2;
        movedGenerated.TileY = 2;
        DungeonEntityCollectionDeltaPlan movedPlan = DungeonEntityCollectionDeltaPlanner.CreatePlan(
            new[] { movedSaved },
            new[] { new DungeonEntityRuntimeRecord(movedGenerated, new object()) });
        AssertEqual(1, movedPlan.Matched.Count(),
            "membership planning defers mutable character position checks to the exact restore adapter");

        DungeonEntityDto listSaved = Entity("debris", "list-index:0", "StardewValley.Debris");
        DungeonEntityDto listGenerated = Entity("debris", "list-index:0", "StardewValley.Debris");
        listSaved.Payload = "{\"health\":10}";
        listGenerated.Payload = "{\"health\":5}";
        DungeonEntityCollectionDeltaPlan listPlan = DungeonEntityCollectionDeltaPlanner.CreatePlan(
            new[] { listSaved },
            new[] { new DungeonEntityRuntimeRecord(listGenerated, new object()) });
        AssertEqual(1, listPlan.Matched.Count(),
            "membership planning defers list-backed payload safety to the registered restore adapter");

        DungeonEntityDto monsterSaved = Entity("characters", "list-index:0", "StardewValley.Monsters.GreenSlime");
        DungeonEntityDto monsterGenerated = Entity("characters", "list-index:0", "StardewValley.Monsters.GreenSlime");
        monsterSaved.Payload = "{\"Health\":\"10\",\"MaxHealth\":\"10\"}";
        monsterGenerated.Payload = "{\"Health\":\"5\",\"MaxHealth\":\"10\"}";
        DungeonEntityCollectionDeltaPlan monsterPlan = DungeonEntityCollectionDeltaPlanner.CreatePlan(
            new[] { monsterSaved },
            new[] { new DungeonEntityRuntimeRecord(monsterGenerated, new object()) });
        AssertEqual(DungeonEntityMembershipChange.Matched, monsterPlan.Matched.Single().Change,
            "character list-index identity may defer payload differences to its exact type adapter");
    }


    private static void TestDungeonEntityCollectionMutationTransaction()
    {
        DungeonEntityDto Entity(string collection, string key) => new DungeonEntityDto
        {
            Collection = collection, Key = key, TypeId = "StardewValley.Object",
            PayloadFormat = "json", Payload = "{}"
        };

        DungeonEntityCollectionDeltaPlan CreatePlan() =>
            DungeonEntityCollectionDeltaPlanner.CreatePlan(
                new[] { Entity("objects", "keep"), Entity("objects", "add") },
                new[]
                {
                    new DungeonEntityRuntimeRecord(Entity("objects", "keep"), new object()),
                    new DungeonEntityRuntimeRecord(Entity("objects", "remove"), new object())
                });

        var members = new List<string> { "keep", "remove" };
        var adapter = new FakeDungeonEntityCollectionMutationAdapter("objects", members);
        DungeonEntityCollectionMutationTransaction.Execute(CreatePlan(), new[] { adapter });
        AssertEqual(1, adapter.CaptureCalls, "collection rollback snapshot captured once");
        AssertEqual(1, adapter.ApplyCalls, "collection mutation applied once");
        Assert(members.Contains("keep") && members.Contains("add") && !members.Contains("remove"),
            "successful collection transaction applies additions and removals");

        var missingAdapterMembers = new List<string> { "keep", "remove" };
        AssertThrows<NotSupportedException>(() =>
            DungeonEntityCollectionMutationTransaction.Execute(CreatePlan(),
                Array.Empty<IDungeonEntityCollectionMutationAdapter>()),
            "membership deltas without a safe collection adapter are rejected");
        Assert(missingAdapterMembers.Contains("keep") && missingAdapterMembers.Contains("remove"),
            "missing adapter path does not mutate live collections");

        var preflightMembers = new List<string> { "keep", "remove" };
        var preflightAdapter = new FakeDungeonEntityCollectionMutationAdapter("objects", preflightMembers)
        {
            FailPreflight = true
        };
        AssertThrows<NotSupportedException>(() =>
            DungeonEntityCollectionMutationTransaction.Execute(CreatePlan(), new[] { preflightAdapter }),
            "collection preflight rejection aborts before mutation");
        AssertEqual(0, preflightAdapter.CaptureCalls, "rollback capture does not start after failed preflight");
        Assert(preflightMembers.SequenceEqual(new[] { "keep", "remove" }),
            "failed preflight leaves collection unchanged");

        var nullSnapshotMembers = new List<string> { "keep", "remove" };
        var nullSnapshotAdapter = new FakeDungeonEntityCollectionMutationAdapter("objects", nullSnapshotMembers)
        {
            ReturnNullSnapshot = true
        };
        AssertThrows<InvalidOperationException>(() =>
            DungeonEntityCollectionMutationTransaction.Execute(CreatePlan(), new[] { nullSnapshotAdapter }),
            "null rollback snapshots are rejected before any collection mutation");
        AssertEqual(0, nullSnapshotAdapter.ApplyCalls, "null rollback snapshot prevents collection apply");
        Assert(nullSnapshotMembers.SequenceEqual(new[] { "keep", "remove" }),
            "null rollback snapshot leaves collection membership unchanged");

        var applyMembers = new List<string> { "keep", "remove" };
        var applyAdapter = new FakeDungeonEntityCollectionMutationAdapter("objects", applyMembers)
        {
            FailAfterFirstMutation = true
        };
        AssertThrows<DungeonRestoreTransactionException>(() =>
            DungeonEntityCollectionMutationTransaction.Execute(CreatePlan(), new[] { applyAdapter }),
            "partial collection mutation failure is wrapped by the transaction");
        Assert(applyMembers.SequenceEqual(new[] { "keep", "remove" }),
            "partially applied collection changes are rolled back");

        var verifyMembers = new List<string> { "keep", "remove" };
        var verifyAdapter = new FakeDungeonEntityCollectionMutationAdapter("objects", verifyMembers)
        {
            FailVerification = true
        };
        AssertThrows<DungeonRestoreTransactionException>(() =>
            DungeonEntityCollectionMutationTransaction.Execute(CreatePlan(), new[] { verifyAdapter }),
            "failed collection membership verification aborts the transaction");
        Assert(verifyMembers.SequenceEqual(new[] { "keep", "remove" }),
            "verification failure restores original collection membership");

        AssertThrows<InvalidOperationException>(() =>
            DungeonEntityCollectionMutationTransaction.Execute(CreatePlan(), new[]
            {
                new FakeDungeonEntityCollectionMutationAdapter("objects", new List<string>()),
                new FakeDungeonEntityCollectionMutationAdapter("objects", new List<string>())
            }),
            "duplicate collection mutation adapters are rejected");

        DungeonEntityCollectionDeltaPlan multiCollectionPlan =
            DungeonEntityCollectionDeltaPlanner.CreatePlan(
                new[]
                {
                    Entity("objects", "object-keep"), Entity("objects", "object-add"),
                    Entity("terrainFeatures", "terrain-keep"), Entity("terrainFeatures", "terrain-add")
                },
                new[]
                {
                    new DungeonEntityRuntimeRecord(Entity("objects", "object-keep"), new object()),
                    new DungeonEntityRuntimeRecord(Entity("objects", "object-remove"), new object()),
                    new DungeonEntityRuntimeRecord(Entity("terrainFeatures", "terrain-keep"), new object()),
                    new DungeonEntityRuntimeRecord(Entity("terrainFeatures", "terrain-remove"), new object())
                });
        var preflightObjectMembers = new List<string> { "object-keep", "object-remove" };
        var preflightTerrainMembers = new List<string> { "terrain-keep", "terrain-remove" };
        var preflightObjectAdapter = new FakeDungeonEntityCollectionMutationAdapter("objects", preflightObjectMembers);
        var preflightTerrainAdapter = new FakeDungeonEntityCollectionMutationAdapter("terrainFeatures", preflightTerrainMembers)
        {
            FailPreflight = true
        };
        AssertThrows<NotSupportedException>(() =>
            DungeonEntityCollectionMutationTransaction.Execute(multiCollectionPlan,
                new IDungeonEntityCollectionMutationAdapter[] { preflightObjectAdapter, preflightTerrainAdapter }),
            "every collection must pass preflight before rollback snapshots are captured");
        AssertEqual(0, preflightObjectAdapter.CaptureCalls,
            "an earlier collection is not snapshotted when a later collection fails preflight");
        AssertEqual(0, preflightObjectAdapter.ApplyCalls,
            "no collection is mutated when any collection fails preflight");
        Assert(preflightObjectMembers.SequenceEqual(new[] { "object-keep", "object-remove" })
            && preflightTerrainMembers.SequenceEqual(new[] { "terrain-keep", "terrain-remove" }),
            "multi-collection preflight failure leaves every collection untouched");

        var objectMembers = new List<string> { "object-keep", "object-remove" };
        var terrainMembers = new List<string> { "terrain-keep", "terrain-remove" };
        var objectAdapter = new FakeDungeonEntityCollectionMutationAdapter("objects", objectMembers);
        var terrainAdapter = new FakeDungeonEntityCollectionMutationAdapter("terrainFeatures", terrainMembers)
        {
            FailAfterFirstMutation = true
        };
        AssertThrows<DungeonRestoreTransactionException>(() =>
            DungeonEntityCollectionMutationTransaction.Execute(multiCollectionPlan,
                new IDungeonEntityCollectionMutationAdapter[] { terrainAdapter, objectAdapter }),
            "failure in a later collection aborts the complete multi-collection transaction");
        Assert(objectMembers.SequenceEqual(new[] { "object-keep", "object-remove" }),
            "an earlier successfully applied collection is rolled back after a later collection fails");
        Assert(terrainMembers.SequenceEqual(new[] { "terrain-keep", "terrain-remove" }),
            "the partially applied failing collection is also rolled back");
        AssertEqual(1, objectAdapter.CaptureCalls,
            "the earlier collection rollback snapshot is captured before any apply");
        AssertEqual(1, terrainAdapter.CaptureCalls,
            "the failing collection rollback snapshot is captured before any apply");

        var captureObjectMembers = new List<string> { "object-keep", "object-remove" };
        var captureTerrainMembers = new List<string> { "terrain-keep", "terrain-remove" };
        var captureObjectAdapter = new FakeDungeonEntityCollectionMutationAdapter("objects", captureObjectMembers);
        var captureTerrainAdapter = new FakeDungeonEntityCollectionMutationAdapter("terrainFeatures", captureTerrainMembers)
        {
            FailCapture = true
        };
        AssertThrows<IOException>(() =>
            DungeonEntityCollectionMutationTransaction.Execute(multiCollectionPlan,
                new IDungeonEntityCollectionMutationAdapter[] { captureObjectAdapter, captureTerrainAdapter }),
            "a later collection snapshot failure aborts before the first mutation");
        AssertEqual(1, captureObjectAdapter.CaptureCalls,
            "the earlier collection snapshot may be captured before a later snapshot fails");
        AssertEqual(1, captureTerrainAdapter.CaptureCalls,
            "the failing collection snapshot is attempted exactly once");
        AssertEqual(0, captureObjectAdapter.ApplyCalls,
            "no earlier collection is applied when a later rollback snapshot fails");
        AssertEqual(0, captureTerrainAdapter.ApplyCalls,
            "the failing collection is never applied");
        Assert(captureObjectMembers.SequenceEqual(new[] { "object-keep", "object-remove" })
            && captureTerrainMembers.SequenceEqual(new[] { "terrain-keep", "terrain-remove" }),
            "snapshot capture failure leaves every collection unchanged");
    }

    private static void TestDungeonCollectionEntryEnumerator()
    {
        var expected = new[]
        {
            new KeyValuePair<string, int>("first", 1),
            new KeyValuePair<string, int>("second", 2)
        };
        var collection = new PairsTestCollection(expected);
        object[] actual = DungeonCollectionEntryEnumerator.GetEntries(collection, "test.Pairs").Cast<object>().ToArray();
        AssertEqual(2, actual.Length, "dictionary wrapper must enumerate individual pairs");
        AssertEqual("first", ((KeyValuePair<string, int>)actual[0]).Key, "first dictionary key is retained");
        AssertEqual(2, ((KeyValuePair<string, int>)actual[1]).Value, "second dictionary value is retained");

        int[] listValues = DungeonCollectionEntryEnumerator.GetEntries(new[] { 4, 5, 6 }, "test.List")
            .Cast<int>().ToArray();
        Assert(listValues.SequenceEqual(new[] { 4, 5, 6 }), "ordinary list collections keep their native enumeration");

        AssertThrows<InvalidOperationException>(() =>
            DungeonCollectionEntryEnumerator.GetEntries(new InvalidPairsTestCollection(), "test.InvalidPairs"),
            "a non-enumerable Pairs property is rejected instead of silently enumerating the wrapper");
        AssertThrows<InvalidOperationException>(() =>
            DungeonCollectionEntryEnumerator.GetEntries(new NullPairsTestCollection(), "test.NullPairs"),
            "a null Pairs property is rejected instead of silently enumerating the wrapper");
        AssertThrows<ArgumentNullException>(() =>
            DungeonCollectionEntryEnumerator.GetEntries(null!, "test.Null"),
            "null collections are rejected");
    }

    private static void TestDungeonWarpStableIdentity()
    {
        string first = DungeonEntityStableIdentity.CreateWarp(12, 34, 0);
        string duplicate = DungeonEntityStableIdentity.CreateWarp(12, 34, 1);
        string other = DungeonEntityStableIdentity.CreateWarp(13, 34, 0);
        AssertEqual("warp:12,34#0", first, "warp identity is based on source tile");
        AssertEqual("warp:12,34#1", duplicate, "duplicate source tiles receive deterministic ordinals");
        Assert(first != other, "different source tiles have different identities");
        Assert(!DungeonEntityStableIdentity.IsListIndex(first), "warp semantic identity is not treated as a list index");
        AssertThrows<ArgumentOutOfRangeException>(() => DungeonEntityStableIdentity.CreateWarp(-1, 0, 0),
            "negative warp source coordinates are rejected");
    }

    private static void TestDungeonWarpPayloadDelta()
    {
        const string saved = "{\"$type\":\"StardewValley.Warp\",\"x\":\"12\",\"y\":\"34\",\"X\":\"12\",\"Y\":\"34\",\"TargetName\":\"VolcanoDungeon1\",\"TargetX\":\"8\",\"TargetY\":\"9\",\"flipFarmer\":\"True\",\"npcOnly\":\"False\"}";
        const string current = "{\"$type\":\"StardewValley.Warp\",\"x\":\"12\",\"y\":\"34\",\"X\":\"12\",\"Y\":\"34\",\"TargetName\":\"VolcanoDungeon0\",\"TargetX\":\"4\",\"TargetY\":\"5\",\"flipFarmer\":\"False\",\"npcOnly\":\"True\"}";
        DungeonWarpMutableValues values = DungeonWarpPayloadDelta.Preflight(saved, current, "warp:12,34#0");
        AssertEqual(12, values.SourceX, "saved warp source X is captured");
        AssertEqual(34, values.SourceY, "saved warp source Y is captured");
        AssertEqual("VolcanoDungeon1", values.TargetName, "saved warp destination name is captured");
        AssertEqual(8, values.TargetX, "saved warp target X is captured");
        AssertEqual(9, values.TargetY, "saved warp target Y is captured");
        Assert(values.FlipFarmer, "saved flipFarmer flag is captured");
        Assert(!values.NpcOnly, "saved npcOnly flag is captured");
        AssertThrows<NotSupportedException>(() => DungeonWarpPayloadDelta.Preflight(saved, current, "warp:13,34#0"),
            "payload coordinates must match the stable source-tile identity");

        const string wrongType = "{\"$type\":\"StardewValley.Objects.Warp\",\"x\":\"12\",\"y\":\"34\",\"X\":\"12\",\"Y\":\"34\",\"TargetName\":\"VolcanoDungeon1\",\"TargetX\":\"8\",\"TargetY\":\"9\",\"flipFarmer\":\"True\",\"npcOnly\":\"False\"}";
        AssertThrows<NotSupportedException>(() => DungeonWarpPayloadDelta.Preflight(wrongType, current, "warp:12,34#0"),
            "derived or non-vanilla warp runtime types are rejected");

        const string changedSource = "{\"$type\":\"StardewValley.Warp\",\"x\":\"13\",\"y\":\"34\",\"X\":\"13\",\"Y\":\"34\",\"TargetName\":\"VolcanoDungeon1\",\"TargetX\":\"8\",\"TargetY\":\"9\",\"flipFarmer\":\"True\",\"npcOnly\":\"False\"}";
        AssertThrows<NotSupportedException>(() => DungeonWarpPayloadDelta.Preflight(saved, changedSource, "warp:12,34#0"),
            "warp source tile cannot be restored as a mutable destination delta");

        const string changedExtra = "{\"$type\":\"StardewValley.Warp\",\"x\":\"12\",\"y\":\"34\",\"X\":\"12\",\"Y\":\"34\",\"TargetName\":\"VolcanoDungeon1\",\"TargetX\":\"8\",\"TargetY\":\"9\",\"flipFarmer\":\"True\",\"npcOnly\":\"False\",\"customState\":\"changed\"}";
        AssertThrows<InvalidDataException>(() => DungeonWarpPayloadDelta.Preflight(saved, changedExtra, "warp:12,34#0"),
            "unknown or mod-owned warp fields cannot be silently discarded");

        const string invalidCoordinate = "{\"$type\":\"StardewValley.Warp\",\"x\":\"12\",\"y\":\"34\",\"X\":\"12\",\"Y\":\"34\",\"TargetName\":\"VolcanoDungeon1\",\"TargetX\":\"-1\",\"TargetY\":\"9\",\"flipFarmer\":\"True\",\"npcOnly\":\"False\"}";
        AssertThrows<InvalidDataException>(() => DungeonWarpPayloadDelta.Preflight(invalidCoordinate, current, "warp:12,34#0"),
            "negative warp destination coordinates are rejected");

        const string missingFlag = "{\"$type\":\"StardewValley.Warp\",\"x\":\"12\",\"y\":\"34\",\"X\":\"12\",\"Y\":\"34\",\"TargetName\":\"VolcanoDungeon1\",\"TargetX\":\"8\",\"TargetY\":\"9\",\"flipFarmer\":\"True\"}";
        AssertThrows<InvalidDataException>(() => DungeonWarpPayloadDelta.Preflight(missingFlag, current, "warp:12,34#0"),
            "incomplete warp payloads are rejected");
    }

    private static void TestDungeonMonsterHealthPayloadDelta()
    {
        const string saved = "{\"$type\":\"StardewValley.Monsters.GreenSlime\",\"Health\":\"7\",\"health\":\"7\",\"MaxHealth\":\"10\",\"Position\":\"64,128\",\"FacingDirection\":\"2\",\"isHardModeMonster\":\"False\"}";
        const string current = "{\"$type\":\"StardewValley.Monsters.GreenSlime\",\"Health\":\"5\",\"health\":\"5\",\"MaxHealth\":\"10\",\"Position\":\"64,128\",\"FacingDirection\":\"2\",\"isHardModeMonster\":\"False\"}";
        AssertEqual(7, DungeonMonsterHealthPayloadDelta.Preflight(saved, current, "list-index:0"),
            "saved monster health is extracted while all other captured fields remain exact");

        const string changedPosition = "{\"$type\":\"StardewValley.Monsters.GreenSlime\",\"Health\":\"5\",\"health\":\"5\",\"MaxHealth\":\"10\",\"Position\":\"128,128\",\"FacingDirection\":\"2\",\"isHardModeMonster\":\"False\"}";
        AssertThrows<NotSupportedException>(() => DungeonMonsterHealthPayloadDelta.Preflight(saved, changedPosition, "list-index:0"),
            "monster movement is not included in the health-only adapter");

        const string changedAi = "{\"$type\":\"StardewValley.Monsters.GreenSlime\",\"Health\":\"5\",\"health\":\"5\",\"MaxHealth\":\"10\",\"Position\":\"64,128\",\"FacingDirection\":\"3\",\"isHardModeMonster\":\"False\"}";
        AssertThrows<NotSupportedException>(() => DungeonMonsterHealthPayloadDelta.Preflight(saved, changedAi, "list-index:0"),
            "captured monster facing/AI fields must remain exact");

        const string zeroHealth = "{\"$type\":\"StardewValley.Monsters.GreenSlime\",\"Health\":\"0\",\"health\":\"0\",\"MaxHealth\":\"10\",\"Position\":\"64,128\",\"FacingDirection\":\"2\",\"isHardModeMonster\":\"False\"}";
        AssertThrows<InvalidDataException>(() => DungeonMonsterHealthPayloadDelta.Preflight(zeroHealth, current, "list-index:0"),
            "dead monster health is rejected");

        const string overHealth = "{\"$type\":\"StardewValley.Monsters.GreenSlime\",\"Health\":\"11\",\"health\":\"11\",\"MaxHealth\":\"10\",\"Position\":\"64,128\",\"FacingDirection\":\"2\",\"isHardModeMonster\":\"False\"}";
        AssertThrows<InvalidDataException>(() => DungeonMonsterHealthPayloadDelta.Preflight(overHealth, current, "list-index:0"),
            "monster health above MaxHealth is rejected");

        AssertThrows<NotSupportedException>(() => DungeonMonsterHealthPayloadDelta.Preflight(saved, current, "10,12#0"),
            "monster health adapter requires list-index identity");
    }

    private static void TestDungeonBushStableIdentity()
    {
        string first = DungeonEntityStableIdentity.CreateBush(6, 7, 0);
        string duplicate = DungeonEntityStableIdentity.CreateBush(6, 7, 1);
        string other = DungeonEntityStableIdentity.CreateBush(7, 7, 0);
        AssertEqual("bush:6,7#0", first, "bush identity is based on tile position");
        AssertEqual("bush:6,7#1", duplicate, "duplicate bush tiles receive deterministic ordinals");
        Assert(first != other, "different bush tiles have different identities");
        Assert(!DungeonEntityStableIdentity.IsListIndex(first), "bush semantic identity is not treated as a list index");
        AssertThrows<ArgumentOutOfRangeException>(() => DungeonEntityStableIdentity.CreateBush(0, -1, 0),
            "negative bush coordinates are rejected");
    }

    private static void TestDungeonResourceClumpStableIdentity()
    {
        string first = DungeonEntityStableIdentity.CreateResourceClump(4, 6, 622, 2, 2, 0);
        string duplicate = DungeonEntityStableIdentity.CreateResourceClump(4, 6, 622, 2, 2, 1);
        string otherKind = DungeonEntityStableIdentity.CreateResourceClump(4, 6, 600, 2, 2, 0);
        string otherSize = DungeonEntityStableIdentity.CreateResourceClump(4, 6, 622, 3, 2, 0);
        AssertEqual("resourceClump:4,6:622:2x2#0", first, "clump identity includes tile, kind and dimensions");
        AssertEqual("resourceClump:4,6:622:2x2#1", duplicate, "duplicate clump identities receive deterministic ordinals");
        Assert(first != otherKind && first != otherSize, "different clump kinds or dimensions have distinct identities");
        Assert(!DungeonEntityStableIdentity.IsListIndex(first), "clump semantic identity is not a list index");
    }

    private static void TestDungeonBushPayloadDelta()
    {
        const string saved = "{\"$type\":\"StardewValley.TerrainFeatures.Bush, Stardew Valley\",\"health\":\"-0.5\",\"size\":\"3\",\"tilePosition\":\"6,7\",\"greenhouseBush\":\"False\",\"overrideSeason\":\"-1\",\"sourceRect\":\"0,224,16,32\"}";
        const string current = "{\"$type\":\"StardewValley.TerrainFeatures.Bush, Stardew Valley\",\"health\":\"0\",\"size\":\"3\",\"tilePosition\":\"6,7\",\"greenhouseBush\":\"False\",\"overrideSeason\":\"-1\",\"sourceRect\":\"0,224,16,32\"}";
        DungeonBushMutableValues values = DungeonBushPayloadDelta.Preflight(saved, current, "bush:6,7#0");
        AssertEqual(-0.5f, values.Health, "saved non-walnut bush health is captured");

        const string changedPosition = "{\"$type\":\"StardewValley.TerrainFeatures.Bush, Stardew Valley\",\"health\":\"-0.5\",\"size\":\"3\",\"tilePosition\":\"7,7\",\"greenhouseBush\":\"False\",\"overrideSeason\":\"-1\",\"sourceRect\":\"0,224,16,32\"}";
        AssertThrows<NotSupportedException>(() => DungeonBushPayloadDelta.Preflight(saved, changedPosition, "bush:6,7#0"),
            "bush tile position cannot change during a health-only restore");

        const string walnut = "{\"$type\":\"StardewValley.TerrainFeatures.Bush, Stardew Valley\",\"health\":\"0\",\"size\":\"4\",\"tilePosition\":\"6,7\",\"greenhouseBush\":\"False\",\"overrideSeason\":\"1\",\"sourceRect\":\"0,224,16,32\"}";
        AssertThrows<NotSupportedException>(() => DungeonBushPayloadDelta.Preflight(walnut, walnut, "bush:6,7#0"),
            "walnut bushes with unique spawn mutex state remain unsupported");

        const string invalidHealth = "{\"$type\":\"StardewValley.TerrainFeatures.Bush, Stardew Valley\",\"health\":\"-1\",\"size\":\"3\",\"tilePosition\":\"6,7\",\"greenhouseBush\":\"False\",\"overrideSeason\":\"-1\",\"sourceRect\":\"0,224,16,32\"}";
        AssertThrows<InvalidDataException>(() => DungeonBushPayloadDelta.Preflight(invalidHealth, current, "bush:6,7#0"),
            "destroyed bush health is rejected because the bush should no longer be present");
    }

    private static void TestDungeonWarpMembershipDelta()
    {
        string identity = DungeonEntityStableIdentity.CreateWarp(12, 34, 0);
        var saved = new DungeonEntityDto
        {
            Collection = "warps", Key = identity, TypeId = "StardewValley.Warp, Stardew Valley",
            PositionX = 768f, PositionY = 2176f, TileX = 12, TileY = 34,
            PayloadFormat = "json", Payload = "{\"TargetName\":\"VolcanoDungeon1\"}"
        };
        var generated = new DungeonEntityDto
        {
            Collection = "warps", Key = identity, TypeId = saved.TypeId,
            PositionX = saved.PositionX, PositionY = saved.PositionY, TileX = saved.TileX, TileY = saved.TileY,
            PayloadFormat = "json", Payload = "{\"TargetName\":\"VolcanoDungeon0\"}"
        };

        DungeonEntityCollectionDeltaPlan matched = DungeonEntityCollectionDeltaPlanner.CreatePlan(
            new[] { saved }, new[] { new DungeonEntityRuntimeRecord(generated, new object()) });
        AssertEqual(1, matched.Matched.Count(), "destination changes keep the same source-tile membership identity");
        AssertEqual(0, matched.Additions.Count(), "destination changes are not misclassified as additions");
        AssertEqual(0, matched.Removals.Count(), "destination changes are not misclassified as removals");

        var moved = new DungeonEntityDto
        {
            Collection = "warps", Key = DungeonEntityStableIdentity.CreateWarp(13, 34, 0),
            TypeId = saved.TypeId, PositionX = 832f, PositionY = 2176f, TileX = 13, TileY = 34,
            PayloadFormat = "json", Payload = generated.Payload
        };
        DungeonEntityCollectionDeltaPlan changedSource = DungeonEntityCollectionDeltaPlanner.CreatePlan(
            new[] { saved }, new[] { new DungeonEntityRuntimeRecord(moved, new object()) });
        AssertEqual(1, changedSource.Additions.Count(), "a new source tile is reported as an addition candidate");
        AssertEqual(1, changedSource.Removals.Count(), "a changed source tile is reported as a removal candidate");
    }

    private static void TestDungeonObjectsCollectionRestoreAdapter()
    {
        string typeId = typeof(StardewValley.Object).AssemblyQualifiedName!;
        var registry = new DungeonEntityAdapterRegistry(new IDungeonEntityRestoreAdapter[]
        {
            new FakeDungeonEntityAdapter("objects", typeId)
        });
        var location = new StardewValley.GameLocation();
        var key = new Microsoft.Xna.Framework.Vector2(2, 3);
        var item = new StardewValley.Object();
        location.netObjects.Add(key, item);
        var generated = new DungeonEntityDto
        {
            Collection = "objects", Key = "2,3#0", TypeId = typeId,
            TileX = 2, TileY = 3, PositionX = 128f, PositionY = 192f,
            PayloadFormat = "json", Payload = "{}"
        };
        DungeonEntityCollectionDeltaPlan plan = DungeonEntityCollectionDeltaPlanner.CreatePlan(
            Array.Empty<DungeonEntityDto>(),
            new[] { new DungeonEntityRuntimeRecord(generated, item) });
        var prepared = DungeonObjectsCollectionRestoreAdapter.Prepare(location, plan, registry);
        AssertEqual(1, DungeonObjectsCollectionRestoreAdapter.CountRemovals(prepared),
            "one exact base object removal is planned");
        DungeonObjectsCollectionRestoreAdapter.Apply(prepared);
        Assert(DungeonObjectsCollectionRestoreAdapter.Verify(prepared),
            "removed object is absent from both backing stores");
        Assert(!location.netObjects.ContainsKey(key), "network object key was removed");
        DungeonObjectsCollectionRestoreAdapter.RestoreRollback(prepared);
        Assert(location.netObjects.TryGetValue(key, out StardewValley.Object restored)
            && ReferenceEquals(item, restored), "rollback restores the same network object reference");

        var overlayLocation = new StardewValley.GameLocation();
        var overlayItem = new StardewValley.Object();
        overlayLocation.overlayObjects.Add(key, overlayItem);
        DungeonEntityCollectionDeltaPlan overlayPlan = DungeonEntityCollectionDeltaPlanner.CreatePlan(
            Array.Empty<DungeonEntityDto>(),
            new[] { new DungeonEntityRuntimeRecord(generated, overlayItem) });
        var overlayPrepared = DungeonObjectsCollectionRestoreAdapter.Prepare(overlayLocation, overlayPlan, registry);
        DungeonObjectsCollectionRestoreAdapter.Apply(overlayPrepared);
        Assert(DungeonObjectsCollectionRestoreAdapter.Verify(overlayPrepared),
            "overlay removal leaves no hidden base entry");
        DungeonObjectsCollectionRestoreAdapter.RestoreRollback(overlayPrepared);
        Assert(overlayLocation.overlayObjects.TryGetValue(key, out StardewValley.Object? restoredOverlay)
            && ReferenceEquals(overlayItem, restoredOverlay), "rollback restores the original overlay backing store");

        var ambiguousLocation = new StardewValley.GameLocation();
        ambiguousLocation.netObjects.Add(key, new StardewValley.Object());
        ambiguousLocation.overlayObjects.Add(key, new StardewValley.Object());
        DungeonEntityCollectionDeltaPlan ambiguousPlan = DungeonEntityCollectionDeltaPlanner.CreatePlan(
            Array.Empty<DungeonEntityDto>(),
            new[] { new DungeonEntityRuntimeRecord(generated, item) });
        AssertThrows<InvalidOperationException>(
            () => DungeonObjectsCollectionRestoreAdapter.Prepare(ambiguousLocation, ambiguousPlan, registry),
            "overlapping network and overlay keys are rejected");

        var addition = new DungeonEntityDto
        {
            Collection = "objects", Key = "2,3#0", TypeId = typeId,
            TileX = 2, TileY = 3, PayloadFormat = "json", Payload = "{}"
        };
        DungeonEntityCollectionDeltaPlan additionPlan = DungeonEntityCollectionDeltaPlanner.CreatePlan(
            new[] { addition }, Array.Empty<DungeonEntityRuntimeRecord>());
        AssertThrows<NotSupportedException>(
            () => DungeonObjectsCollectionRestoreAdapter.Prepare(location, additionPlan, registry),
            "object additions remain fail-closed");

        var derived = new DerivedTestStardewObject();
        var derivedDto = new DungeonEntityDto
        {
            Collection = "objects", Key = "2,3#0",
            TypeId = typeof(DerivedTestStardewObject).AssemblyQualifiedName!,
            TileX = 2, TileY = 3, PayloadFormat = "json", Payload = "{}"
        };
        DungeonEntityCollectionDeltaPlan derivedPlan = DungeonEntityCollectionDeltaPlanner.CreatePlan(
            Array.Empty<DungeonEntityDto>(),
            new[] { new DungeonEntityRuntimeRecord(derivedDto, derived) });
        AssertThrows<NotSupportedException>(
            () => DungeonObjectsCollectionRestoreAdapter.Prepare(location, derivedPlan, registry),
            "derived and modded object types remain fail-closed");
    }

    private sealed class DerivedTestStardewObject : StardewValley.Object { }

    private static void TestDungeonTerrainFeaturesCollectionRestoreAdapter()
    {
        string typeId = typeof(StardewValley.TerrainFeatures.TerrainFeature).AssemblyQualifiedName!;
        var registry = new DungeonEntityAdapterRegistry(new IDungeonEntityRestoreAdapter[]
        {
            new FakeDungeonEntityAdapter("terrainFeatures", typeId)
        });
        var location = new StardewValley.GameLocation();
        var key = new Microsoft.Xna.Framework.Vector2(4, 5);
        var feature = new StardewValley.TerrainFeatures.TerrainFeature();
        location.terrainFeatures.Add(key, feature);
        var saved = new DungeonEntityDto
        {
            Collection = "terrainFeatures", Key = "4,5#0", TypeId = typeId,
            TileX = 4, TileY = 5, PayloadFormat = "json", Payload = "{}"
        };
        DungeonEntityCollectionDeltaPlan plan = DungeonEntityCollectionDeltaPlanner.CreatePlan(
            Array.Empty<DungeonEntityDto>(),
            new[] { new DungeonEntityRuntimeRecord(saved, feature) });
        var prepared = DungeonTerrainFeaturesCollectionRestoreAdapter.Prepare(location, plan, registry);
        AssertEqual(1, DungeonTerrainFeaturesCollectionRestoreAdapter.CountRemovals(prepared),
            "one exact vanilla terrain feature removal is planned");
        DungeonTerrainFeaturesCollectionRestoreAdapter.Apply(prepared);
        Assert(DungeonTerrainFeaturesCollectionRestoreAdapter.Verify(prepared),
            "removed terrain feature is absent");
        Assert(feature.currentLocation == null, "remove callback clears current location");
        AssertEqual(1, feature.RemovedCallbacks, "remove callback ran exactly once");
        DungeonTerrainFeaturesCollectionRestoreAdapter.RestoreRollback(prepared);
        Assert(location.terrainFeatures.TryGetValue(key, out StardewValley.TerrainFeatures.TerrainFeature restored)
            && ReferenceEquals(feature, restored), "rollback restores the same terrain feature reference");
        Assert(ReferenceEquals(location, feature.currentLocation), "add callback restores current location");
        AssertEqual(2, feature.AddedCallbacks, "initial add and rollback add callbacks ran");

        var addition = new DungeonEntityDto
        {
            Collection = "terrainFeatures", Key = "4,5#0", TypeId = typeId,
            TileX = 4, TileY = 5, PayloadFormat = "json", Payload = "{}"
        };
        DungeonEntityCollectionDeltaPlan additionPlan = DungeonEntityCollectionDeltaPlanner.CreatePlan(
            new[] { addition }, Array.Empty<DungeonEntityRuntimeRecord>());
        AssertThrows<NotSupportedException>(
            () => DungeonTerrainFeaturesCollectionRestoreAdapter.Prepare(location, additionPlan, registry),
            "terrain feature additions remain fail-closed");

        var wrongType = new DerivedTestTerrainFeature();
        var wrongDto = new DungeonEntityDto
        {
            Collection = "terrainFeatures", Key = "4,5#0",
            TypeId = typeof(DerivedTestTerrainFeature).AssemblyQualifiedName!,
            TileX = 4, TileY = 5, PayloadFormat = "json", Payload = "{}"
        };
        var wrongPlan = DungeonEntityCollectionDeltaPlanner.CreatePlan(
            Array.Empty<DungeonEntityDto>(),
            new[] { new DungeonEntityRuntimeRecord(wrongDto, wrongType) });
        AssertThrows<NotSupportedException>(
            () => DungeonTerrainFeaturesCollectionRestoreAdapter.Prepare(location, wrongPlan, registry),
            "unregistered derived terrain features remain fail-closed");
    }

    private sealed class DerivedTestTerrainFeature : StardewValley.TerrainFeatures.TerrainFeature { }

    private static void TestDungeonCharactersCollectionRestoreAdapter()
    {
        string npcType = typeof(StardewValley.NPC).AssemblyQualifiedName!;
        string monsterType = typeof(TestVanillaMonster).AssemblyQualifiedName!;
        var registry = new DungeonEntityAdapterRegistry(new IDungeonEntityRestoreAdapter[]
        {
            new FakeDungeonEntityAdapter("characters", monsterType)
        });
        var location = new StardewValley.GameLocation();
        var firstNpc = new StardewValley.NPC();
        var removedMonster = new TestVanillaMonster();
        var secondNpc = new StardewValley.NPC();
        location.characters.Add(firstNpc);
        location.characters.Add(removedMonster);
        location.characters.Add(secondNpc);
        DungeonCharacterLocationContext.BindFactoryCharacters(location);

        DungeonEntityDto firstSaved = CharacterDto(npcType, "character:first#0");
        DungeonEntityDto secondSaved = CharacterDto(npcType, "character:second#0");
        DungeonEntityDto firstGenerated = CharacterDto(npcType, "character:first#0");
        DungeonEntityDto monsterGenerated = CharacterDto(monsterType, "character:monster:slime:128,192#0");
        monsterGenerated.NetworkStateFormat = DungeonNetFieldsPayloadContract.CurrentFormat;
        DungeonEntityDto secondGenerated = CharacterDto(npcType, "character:second#0");

        DungeonEntityCollectionDeltaPlan plan = DungeonEntityCollectionDeltaPlanner.CreatePlan(
            new[] { firstSaved, secondSaved },
            new[]
            {
                new DungeonEntityRuntimeRecord(firstGenerated, firstNpc),
                new DungeonEntityRuntimeRecord(monsterGenerated, removedMonster),
                new DungeonEntityRuntimeRecord(secondGenerated, secondNpc)
            });
        var prepared = DungeonCharactersCollectionRestoreAdapter.Prepare(location, plan, registry);
        AssertEqual(1, DungeonCharactersCollectionRestoreAdapter.CountRemovals(prepared),
            "one killed vanilla monster removal is planned");
        DungeonCharactersCollectionRestoreAdapter.Apply(prepared);
        Assert(DungeonCharactersCollectionRestoreAdapter.Verify(prepared),
            "removed monster is absent and character count matches");
        AssertEqual(2, location.characters.Count, "surviving characters remain");
        AssertEqual(1, location.characters.RemovalCallbacks, "NPC.Removed lifecycle callback ran once");
        DungeonCharactersCollectionRestoreAdapter.RestoreRollback(prepared);
        AssertEqual(3, location.characters.Count, "rollback restores original character count");
        Assert(ReferenceEquals(firstNpc, location.characters[0])
            && ReferenceEquals(removedMonster, location.characters[1])
            && ReferenceEquals(secondNpc, location.characters[2]),
            "rollback restores the exact monster reference at its original list index");

        var additionPlan = DungeonEntityCollectionDeltaPlanner.CreatePlan(
            new[] { monsterGenerated }, Array.Empty<DungeonEntityRuntimeRecord>());
        AssertThrows<NotSupportedException>(
            () => DungeonCharactersCollectionRestoreAdapter.Prepare(location, additionPlan, registry),
            "monster additions remain fail-closed");

        var unsafeMonster = new TestUnsafeMonster();
        DungeonEntityDto unsafeDto = CharacterDto(typeof(TestUnsafeMonster).AssemblyQualifiedName!,
            "character:unsafe:128,192#0");
        unsafeDto.NetworkStateFormat = DungeonNetFieldsPayloadContract.CurrentFormat;
        var unsafePlan = DungeonEntityCollectionDeltaPlanner.CreatePlan(
            Array.Empty<DungeonEntityDto>(),
            new[] { new DungeonEntityRuntimeRecord(unsafeDto, unsafeMonster) });
        location.characters.Add(unsafeMonster);
        AssertThrows<NotSupportedException>(
            () => DungeonCharactersCollectionRestoreAdapter.Prepare(location, unsafePlan,
                new DungeonEntityAdapterRegistry(new IDungeonEntityRestoreAdapter[]
                {
                    new FakeDungeonEntityAdapter("characters", typeof(TestUnsafeMonster).AssemblyQualifiedName!)
                })),
            "monsters overriding NPC.Removed are rejected");

        DungeonEntityDto unstableSaved = CharacterDto(npcType, "list-index:0");
        DungeonEntityDto unstableGenerated = CharacterDto(npcType, "list-index:0");
        var unstablePlan = DungeonEntityCollectionDeltaPlanner.CreatePlan(
            new[] { unstableSaved },
            new[]
            {
                new DungeonEntityRuntimeRecord(unstableGenerated, firstNpc),
                new DungeonEntityRuntimeRecord(monsterGenerated, removedMonster)
            });
        AssertThrows<NotSupportedException>(
            () => DungeonCharactersCollectionRestoreAdapter.Prepare(location, unstablePlan, registry),
            "list-index identities are rejected when character membership changes");
    }

    private static DungeonEntityDto CharacterDto(string typeId, string key)
    {
        return new DungeonEntityDto
        {
            Collection = "characters",
            Key = key,
            TypeId = typeId,
            TileX = 0,
            TileY = 0,
            PayloadFormat = "json",
            Payload = "{}"
        };
    }

    private sealed class TestVanillaMonster : StardewValley.Monsters.Monster { }

    private sealed class TestUnsafeMonster : StardewValley.Monsters.Monster
    {
        public override void Removed() { }
    }

    private static void TestDungeonCharacterLocationBinding()
    {
        var location = new StardewValley.GameLocation();
        var unbound = new StardewValley.NPC();
        var alreadyBound = new StardewValley.NPC { currentLocation = location };
        location.characters.Add(unbound);
        location.characters.Add(alreadyBound);
        DungeonCharacterLocationContext.BindFactoryCharacters(location);
        Assert(ReferenceEquals(location, unbound.currentLocation),
            "unbound factory character is assigned to its owning floor");
        Assert(ReferenceEquals(location, alreadyBound.currentLocation),
            "already-correct character location is preserved");

        var otherLocation = new StardewValley.GameLocation();
        var foreign = new StardewValley.NPC { currentLocation = otherLocation };
        location.characters.Add(foreign);
        var notYetBound = new StardewValley.NPC();
        location.characters.Add(notYetBound);
        AssertThrows<NotSupportedException>(
            () => DungeonCharacterLocationContext.BindFactoryCharacters(location),
            "cross-floor character references are rejected");
        Assert(notYetBound.currentLocation == null,
            "preflight rejects cross-floor references before binding any new character");
    }

    private static void TestDungeonLargeTerrainFeaturesCollectionRestoreAdapter()
    {
        string bushType = typeof(StardewValley.TerrainFeatures.Bush).AssemblyQualifiedName!;
        var registry = new DungeonEntityAdapterRegistry(new IDungeonEntityRestoreAdapter[]
        {
            new FakeDungeonEntityAdapter("largeTerrainFeatures", bushType)
        });
        var location = new StardewValley.GameLocation();
        var bush = new StardewValley.TerrainFeatures.Bush
        {
            currentTileLocation = new Microsoft.Xna.Framework.Vector2(4, 5)
        };
        location.largeTerrainFeatures.Add(bush);
        Assert(ReferenceEquals(location, bush.currentLocation),
            "GameLocation add callback binds the Bush to its owning floor");

        var state = new DungeonEntityDto
        {
            Collection = "largeTerrainFeatures", Key = "bush:4,5#0", TypeId = bushType,
            TileX = 4, TileY = 5, PayloadFormat = "json", Payload = "{}"
        };
        DungeonEntityCollectionDeltaPlan plan = DungeonEntityCollectionDeltaPlanner.CreatePlan(
            Array.Empty<DungeonEntityDto>(),
            new[] { new DungeonEntityRuntimeRecord(state, bush) });
        var prepared = DungeonLargeTerrainFeaturesCollectionRestoreAdapter.Prepare(location, plan, registry);
        AssertEqual(1, DungeonLargeTerrainFeaturesCollectionRestoreAdapter.CountRemovals(prepared),
            "one exact vanilla Bush removal is planned");
        DungeonLargeTerrainFeaturesCollectionRestoreAdapter.Apply(prepared);
        Assert(DungeonLargeTerrainFeaturesCollectionRestoreAdapter.Verify(prepared),
            "removed Bush is absent from largeTerrainFeatures");
        Assert(bush.currentLocation == null, "remove callback clears Bush current location");
        AssertEqual(1, bush.RemovedCallbacks, "remove lifecycle callback ran once");

        DungeonLargeTerrainFeaturesCollectionRestoreAdapter.RestoreRollback(prepared);
        Assert(location.largeTerrainFeatures.Count == 1
            && ReferenceEquals(bush, location.largeTerrainFeatures[0]),
            "rollback restores the exact Bush instance and original list position");
        Assert(ReferenceEquals(location, bush.currentLocation),
            "add callback restores Bush current location");
        AssertEqual(2, bush.AddedCallbacks, "initial add and rollback add callbacks ran");

        var additionPlan = DungeonEntityCollectionDeltaPlanner.CreatePlan(
            new[] { state }, Array.Empty<DungeonEntityRuntimeRecord>());
        AssertThrows<NotSupportedException>(
            () => DungeonLargeTerrainFeaturesCollectionRestoreAdapter.Prepare(location, additionPlan, registry),
            "Bush additions remain fail-closed");

        var derived = new DerivedTestBush();
        derived.currentTileLocation = new Microsoft.Xna.Framework.Vector2(4, 5);
        var derivedState = new DungeonEntityDto
        {
            Collection = "largeTerrainFeatures", Key = "bush:4,5#0",
            TypeId = typeof(DerivedTestBush).AssemblyQualifiedName!,
            TileX = 4, TileY = 5, PayloadFormat = "json", Payload = "{}"
        };
        var derivedPlan = DungeonEntityCollectionDeltaPlanner.CreatePlan(
            Array.Empty<DungeonEntityDto>(),
            new[] { new DungeonEntityRuntimeRecord(derivedState, derived) });
        AssertThrows<NotSupportedException>(
            () => DungeonLargeTerrainFeaturesCollectionRestoreAdapter.Prepare(location, derivedPlan, registry),
            "derived and modded Bush types remain fail-closed");
    }

    private sealed class DerivedTestBush : StardewValley.TerrainFeatures.Bush { }

    private static void TestDungeonResourceClumpsCollectionRestoreAdapter()
    {
        string clumpType = typeof(StardewValley.TerrainFeatures.ResourceClump).AssemblyQualifiedName!;
        var registry = new DungeonEntityAdapterRegistry(new IDungeonEntityRestoreAdapter[]
        {
            new FakeDungeonEntityAdapter("resourceClumps", clumpType)
        });
        var location = new StardewValley.GameLocation();
        var removed = new StardewValley.TerrainFeatures.ResourceClump();
        var retained = new StardewValley.TerrainFeatures.ResourceClump();
        location.resourceClumps.Add(removed);
        location.resourceClumps.Add(retained);

        DungeonEntityDto removedState = ResourceClumpDto(clumpType, "resourceClump:4,5:622:2x2#0");
        DungeonEntityDto retainedState = ResourceClumpDto(clumpType, "resourceClump:8,5:622:2x2#0");
        DungeonEntityCollectionDeltaPlan plan = DungeonEntityCollectionDeltaPlanner.CreatePlan(
            new[] { retainedState },
            new[]
            {
                new DungeonEntityRuntimeRecord(removedState, removed),
                new DungeonEntityRuntimeRecord(retainedState, retained)
            });
        var prepared = DungeonResourceClumpsCollectionRestoreAdapter.Prepare(location, plan, registry);
        AssertEqual(1, DungeonResourceClumpsCollectionRestoreAdapter.CountRemovals(prepared),
            "one exact vanilla ResourceClump removal is planned");
        DungeonResourceClumpsCollectionRestoreAdapter.Apply(prepared);
        Assert(DungeonResourceClumpsCollectionRestoreAdapter.Verify(prepared),
            "removed ResourceClump is absent");
        Assert(location.resourceClumps.Count == 1 && ReferenceEquals(retained, location.resourceClumps[0]),
            "retained clump remains unchanged");
        DungeonResourceClumpsCollectionRestoreAdapter.RestoreRollback(prepared);
        Assert(location.resourceClumps.Count == 2
            && ReferenceEquals(removed, location.resourceClumps[0])
            && ReferenceEquals(retained, location.resourceClumps[1]),
            "rollback restores exact clump references and original ordering");

        var additionPlan = DungeonEntityCollectionDeltaPlanner.CreatePlan(
            new[] { removedState }, Array.Empty<DungeonEntityRuntimeRecord>());
        AssertThrows<NotSupportedException>(
            () => DungeonResourceClumpsCollectionRestoreAdapter.Prepare(location, additionPlan, registry),
            "ResourceClump additions remain fail-closed");

        var derived = new DerivedTestResourceClump();
        DungeonEntityDto derivedState = ResourceClumpDto(
            typeof(DerivedTestResourceClump).AssemblyQualifiedName!,
            "resourceClump:4,5:622:2x2#0");
        var derivedPlan = DungeonEntityCollectionDeltaPlanner.CreatePlan(
            Array.Empty<DungeonEntityDto>(),
            new[] { new DungeonEntityRuntimeRecord(derivedState, derived) });
        AssertThrows<NotSupportedException>(
            () => DungeonResourceClumpsCollectionRestoreAdapter.Prepare(location, derivedPlan, registry),
            "derived and modded ResourceClump types remain fail-closed");
    }

    private static DungeonEntityDto ResourceClumpDto(string typeId, string key)
    {
        return new DungeonEntityDto
        {
            Collection = "resourceClumps", Key = key, TypeId = typeId,
            TileX = 4, TileY = 5, PayloadFormat = "json", Payload = "{}"
        };
    }

    private sealed class DerivedTestResourceClump : StardewValley.TerrainFeatures.ResourceClump { }

    private static void TestDungeonInteriorDoorPayloadDelta()
    {
        const string saved = "{\"$type\":\"StardewValley.InteriorDoor, Stardew Valley\",\"$value\":\"True\",\"$doorTile\":\"StaticTile|Buildings|Maps/Mines/Volcano|120\",\"Position\":\"4,5\"}";
        const string current = "{\"$type\":\"StardewValley.InteriorDoor, Stardew Valley\",\"$value\":\"False\",\"$doorTile\":\"StaticTile|Buildings|Maps/Mines/Volcano|120\",\"Position\":\"4,5\"}";
        Assert(DungeonInteriorDoorPayloadDelta.Preflight(saved, current, "4,5#0"),
            "saved interior door open state is restored");

        const string moved = "{\"$type\":\"StardewValley.InteriorDoor, Stardew Valley\",\"$value\":\"True\",\"$doorTile\":\"StaticTile|Buildings|Maps/Mines/Volcano|120\",\"Position\":\"5,5\"}";
        AssertThrows<NotSupportedException>(() => DungeonInteriorDoorPayloadDelta.Preflight(saved, moved, "4,5#0"),
            "interior door source position cannot be changed by the adapter");

        const string unknown = "{\"$type\":\"StardewValley.InteriorDoor, Stardew Valley\",\"$value\":\"True\",\"$doorTile\":\"StaticTile|Buildings|Maps/Mines/Volcano|120\",\"Position\":\"4,5\",\"custom\":\"x\"}";
        AssertThrows<InvalidDataException>(() => DungeonInteriorDoorPayloadDelta.Preflight(saved, unknown, "4,5#0"),
            "unknown interior door fields are rejected");

        const string invalid = "{\"$type\":\"StardewValley.InteriorDoor, Stardew Valley\",\"$value\":\"yes\",\"$doorTile\":\"StaticTile|Buildings|Maps/Mines/Volcano|120\",\"Position\":\"4,5\"}";
        AssertThrows<InvalidDataException>(() => DungeonInteriorDoorPayloadDelta.Preflight(invalid, current, "4,5#0"),
            "invalid interior door state is rejected");
        const string changedTile = "{\"$type\":\"StardewValley.InteriorDoor, Stardew Valley\",\"$value\":\"True\",\"$doorTile\":\"StaticTile|Buildings|Maps/Mines/Volcano|121\",\"Position\":\"4,5\"}";
        AssertThrows<NotSupportedException>(() => DungeonInteriorDoorPayloadDelta.Preflight(saved, changedTile, "4,5#0"),
            "interior door retained tile reference must match before restoring open state");
    }

    private static void TestDungeonInteriorDoorTileReferenceGuard()
    {
        var door = new DungeonEntityDto
        {
            Collection = "interiorDoors",
            Key = "4,5#0",
            TypeId = "StardewValley.InteriorDoor, Stardew Valley",
            TileX = 4,
            TileY = 5
        };
        var conflicting = new DungeonTileCellReplacement("Buildings", 4, 5, replacesExistingCell: true);
        var unchanged = new DungeonTileCellReplacement("Buildings", 4, 5, replacesExistingCell: false);
        var unrelated = new DungeonTileCellReplacement("Buildings", 6, 5, replacesExistingCell: true);

        IReadOnlyList<string> conflicts = DungeonInteriorDoorTileReferenceGuard.FindConflicts(
            new[] { door }, new[] { conflicting, unrelated });
        AssertEqual(1, conflicts.Count, "an actual cell replacement at the retained door tile is rejected");
        Assert(conflicts[0].Contains("interiorDoors/4,5#0", StringComparison.Ordinal),
            "the conflict identifies the exact interior door");
        AssertEqual(0, DungeonInteriorDoorTileReferenceGuard.FindConflicts(
            new[] { door }, new[] { unchanged }).Count,
            "a cell which already matches and retains its object reference does not block door restoration");
        AssertEqual(0, DungeonInteriorDoorTileReferenceGuard.FindConflicts(
            new[] { door }, new[] { unrelated }).Count,
            "unrelated tile replacements do not block door restoration");
        AssertEqual(0, DungeonInteriorDoorTileReferenceGuard.FindConflicts(
            Array.Empty<DungeonEntityDto>(), new[] { conflicting }).Count,
            "tile replacements are unrestricted when no interior door retains their cells");
    }

    private static void TestDungeonEntityAdapterRegistry()
    {
        var adapter = new FakeDungeonEntityAdapter();
        var registry = new DungeonEntityAdapterRegistry(new[] { adapter });
        var supported = new DungeonEntityDto
        {
            Collection = adapter.Collection,
            TypeId = adapter.RuntimeTypeId
        };
        Assert(ReferenceEquals(adapter, registry.GetRequired(supported)),
            "exact collection and runtime type must resolve the registered adapter");

        var unsupported = new DungeonEntityDto
        {
            Collection = "characters",
            TypeId = "Unknown.Mod.Monster, Unknown.Mod"
        };
        AssertThrows<NotSupportedException>(() => registry.GetRequired(unsupported),
            "unknown entity types must fail before runtime mutation");
        AssertThrows<InvalidOperationException>(() => new DungeonEntityAdapterRegistry(new[] { adapter, adapter }),
            "duplicate adapter registrations must be rejected");
        AssertThrows<NotSupportedException>(() => registry.ValidateAll(new[] { supported, unsupported }),
            "bulk entity preflight must reject a document containing any unsupported type");
    }

    private static void TestDungeonEntityRestorePlanner()
    {
        var adapter = new FakeDungeonEntityAdapter();
        var registry = new DungeonEntityAdapterRegistry(new[] { adapter });
        var saved = new DungeonEntityDto
        {
            Collection = "objects", Key = "10,12#0", TypeId = adapter.RuntimeTypeId,
            PositionX = 640f, PositionY = 768f, TileX = 10, TileY = 12,
            PayloadFormat = "json", Payload = "{\"Stack\":\"4\",\"Quality\":\"2\"}"
        };
        var same = new DungeonEntityDto
        {
            Collection = saved.Collection, Key = saved.Key, TypeId = saved.TypeId,
            PositionX = saved.PositionX, PositionY = saved.PositionY, TileX = saved.TileX, TileY = saved.TileY,
            PayloadFormat = saved.PayloadFormat, Payload = saved.Payload
        };
        var runtime = new DungeonEntityRuntimeRecord(same, new object());
        AssertEqual(0, DungeonEntityRestorePlanner.CreatePlan(new[] { saved }, new[] { runtime }, registry).Count,
            "identical factory entities need no mutation operation");
        AssertEqual(1, adapter.PreflightCalls, "registered entities must be preflighted even for exact pass-through");

        var changed = new DungeonEntityDto
        {
            Collection = same.Collection, Key = same.Key, TypeId = same.TypeId,
            PositionX = same.PositionX, PositionY = same.PositionY, TileX = same.TileX, TileY = same.TileY,
            PayloadFormat = same.PayloadFormat, Payload = "{\"Stack\":\"2\",\"Quality\":\"0\"}"
        };
        IReadOnlyList<DungeonEntityRestoreOperation> plan = DungeonEntityRestorePlanner.CreatePlan(
            new[] { saved }, new[] { new DungeonEntityRuntimeRecord(changed, runtime.Target) }, registry);
        AssertEqual(1, plan.Count, "registered adapter must authorize one supported payload delta");
        AssertEqual(2, adapter.PreflightCalls, "payload delta must be preflighted before a plan is returned");
        Assert(ReferenceEquals(runtime.Target, plan[0].Target), "plan must retain the exact runtime entity reference");

        AssertThrows<InvalidOperationException>(() =>
            DungeonEntityRestorePlanner.CreatePlan(new[] { saved }, Array.Empty<DungeonEntityRuntimeRecord>(), registry),
            "missing factory entities must fail closed");
        AssertThrows<InvalidOperationException>(() =>
            DungeonEntityRestorePlanner.CreatePlan(Array.Empty<DungeonEntityDto>(), new[] { runtime }, registry),
            "unexpected factory entities must fail closed");
        AssertEqual(0, DungeonEntityRestorePlanner.CreatePlan(new[] { saved },
            Array.Empty<DungeonEntityRuntimeRecord>(), registry, allowMembershipChanges: true).Count,
            "explicit membership mode defers saved-only entities to their collection adapter");
        AssertEqual(0, DungeonEntityRestorePlanner.CreatePlan(Array.Empty<DungeonEntityDto>(),
            new[] { runtime }, registry, allowMembershipChanges: true).Count,
            "explicit membership mode defers factory-only entities to their collection adapter");

        var wrongType = new DungeonEntityDto
        {
            Collection = same.Collection, Key = same.Key, TypeId = "Other.Object",
            PositionX = same.PositionX, PositionY = same.PositionY, TileX = same.TileX, TileY = same.TileY,
            PayloadFormat = same.PayloadFormat, Payload = same.Payload
        };
        AssertThrows<InvalidOperationException>(() =>
            DungeonEntityRestorePlanner.CreatePlan(new[] { saved }, new[] { new DungeonEntityRuntimeRecord(wrongType, runtime.Target) }, registry),
            "runtime type changes must fail closed");

        var wrongPosition = new DungeonEntityDto
        {
            Collection = same.Collection, Key = same.Key, TypeId = same.TypeId,
            PositionX = same.PositionX + 64f, PositionY = same.PositionY, TileX = same.TileX + 1, TileY = same.TileY,
            PayloadFormat = same.PayloadFormat, Payload = same.Payload
        };
        AssertThrows<InvalidOperationException>(() =>
            DungeonEntityRestorePlanner.CreatePlan(new[] { saved }, new[] { new DungeonEntityRuntimeRecord(wrongPosition, runtime.Target) }, registry),
            "runtime position changes must fail closed");

        AssertThrows<NotSupportedException>(() =>
            DungeonEntityRestorePlanner.CreatePlan(new[] { saved },
                new[] { new DungeonEntityRuntimeRecord(changed, runtime.Target) },
                new DungeonEntityAdapterRegistry(Array.Empty<IDungeonEntityRestoreAdapter>())),
            "payload deltas without an exact registered adapter must fail closed");

        AssertThrows<NotSupportedException>(() =>
            DungeonEntityRestorePlanner.CreatePlan(new[] { saved }, new[] { runtime },
                new DungeonEntityAdapterRegistry(Array.Empty<IDungeonEntityRestoreAdapter>())),
            "unknown entity types must fail closed even when their payloads match");

        var compositeAdapter = new FakeDungeonEntityAdapter("characters",
            "StardewValley.Monsters.GreenSlime, Stardew Valley");
        var compositeRegistry = new DungeonEntityAdapterRegistry(new[] { compositeAdapter });
        string compositeKey = DungeonEntityStableIdentity.CreateCharacter(
            compositeAdapter.RuntimeTypeId, "Green Slime", 128f, 192f);
        var compositeEntity = new DungeonEntityDto
        {
            Collection = "characters", Key = compositeKey, TypeId = compositeAdapter.RuntimeTypeId,
            PositionX = 640f, PositionY = 768f, TileX = 10, TileY = 12,
            PayloadFormat = "json", Payload = "{}"
        };
        AssertThrows<NotSupportedException>(() => DungeonEntityRestorePlanner.CreatePlan(
            new[] { compositeEntity },
            new[] { new DungeonEntityRuntimeRecord(compositeEntity, new object()) },
            compositeRegistry, allowMembershipChanges: true),
            "assembly-qualified character composites must fail closed until deterministic factory identity is proven");
        AssertThrows<NotSupportedException>(() => DungeonEntityRestorePlanner.CreatePlan(
            new[] { compositeEntity }, Array.Empty<DungeonEntityRuntimeRecord>(),
            compositeRegistry, allowMembershipChanges: true),
            "saved-only character composites must fail closed before membership mutation");
        AssertThrows<NotSupportedException>(() => DungeonEntityRestorePlanner.CreatePlan(
            Array.Empty<DungeonEntityDto>(),
            new[] { new DungeonEntityRuntimeRecord(compositeEntity, new object()) },
            compositeRegistry, allowMembershipChanges: true),
            "factory-only character composites must fail closed before membership mutation");

        var listSaved = new DungeonEntityDto
        {
            Collection = "debris", Key = "list-index:0", TypeId = "StardewValley.Debris",
            PositionX = 640f, PositionY = 768f, TileX = 10, TileY = 12,
            PayloadFormat = "json", Payload = "{\"health\":10}"
        };
        var listCurrent = new DungeonEntityDto
        {
            Collection = listSaved.Collection, Key = listSaved.Key, TypeId = listSaved.TypeId,
            PositionX = listSaved.PositionX, PositionY = listSaved.PositionY, TileX = listSaved.TileX, TileY = listSaved.TileY,
            PayloadFormat = listSaved.PayloadFormat, Payload = "{\"health\":5}"
        };
        AssertThrows<NotSupportedException>(() =>
            DungeonEntityRestorePlanner.CreatePlan(
                new[] { listSaved },
                new[] { new DungeonEntityRuntimeRecord(listCurrent, new object()) },
                registry),
            "runtime restore planner must reject changed payloads for non-character list-index identities");

        var characterAdapter = new FakeDungeonEntityAdapter("characters", "StardewValley.Monsters.GreenSlime")
        {
            AllowsListIndexPayloadDelta = true,
            AllowsPositionDelta = true
        };
        var characterRegistry = new DungeonEntityAdapterRegistry(new[] { characterAdapter });
        var characterSaved = new DungeonEntityDto
        {
            Collection = "characters", Key = "list-index:0", TypeId = characterAdapter.RuntimeTypeId,
            PositionX = 640f, PositionY = 768f, TileX = 10, TileY = 12,
            PayloadFormat = "json", Payload = "{\"Health\":\"10\",\"MaxHealth\":\"10\"}"
        };
        var characterCurrent = new DungeonEntityDto
        {
            Collection = characterSaved.Collection, Key = characterSaved.Key, TypeId = characterSaved.TypeId,
            PositionX = characterSaved.PositionX, PositionY = characterSaved.PositionY, TileX = characterSaved.TileX, TileY = characterSaved.TileY,
            PayloadFormat = characterSaved.PayloadFormat, Payload = "{\"Health\":\"5\",\"MaxHealth\":\"10\"}"
        };
        AssertThrows<NotSupportedException>(() => DungeonEntityRestorePlanner.CreatePlan(
            new[] { characterSaved },
            new[] { new DungeonEntityRuntimeRecord(characterCurrent, new object()) },
            characterRegistry),
            "character health changes must not be matched by list index even if an adapter opts in");

        var changedCharacterPosition = new DungeonEntityDto
        {
            Collection = characterSaved.Collection, Key = characterSaved.Key, TypeId = characterSaved.TypeId,
            PositionX = characterSaved.PositionX + 64f, PositionY = characterSaved.PositionY,
            TileX = characterSaved.TileX + 1, TileY = characterSaved.TileY,
            PayloadFormat = characterSaved.PayloadFormat, Payload = characterSaved.Payload
        };
        AssertThrows<NotSupportedException>(() => DungeonEntityRestorePlanner.CreatePlan(
            new[] { characterSaved },
            new[] { new DungeonEntityRuntimeRecord(changedCharacterPosition, new object()) },
            characterRegistry),
            "character movement cannot be restored when the only identity is a collection index");

        var missingNetworkCapture = new DungeonEntityDto
        {
            Collection = characterSaved.Collection, Key = characterSaved.Key, TypeId = characterSaved.TypeId,
            PositionX = characterSaved.PositionX, PositionY = characterSaved.PositionY,
            TileX = characterSaved.TileX, TileY = characterSaved.TileY,
            PayloadFormat = characterSaved.PayloadFormat, Payload = characterSaved.Payload,
            NetworkStateFormat = DungeonNetFieldsPayloadContract.CurrentFormat,
            NetworkStateSchema = new string('a', 64),
            NetworkStatePayload = Convert.ToBase64String(new byte[] { 1 }),
            NetworkStateSha256 = DungeonNetFieldsPayloadContract.ComputeSha256(new byte[] { 1 })
        };
        AssertThrows<NotSupportedException>(() => DungeonEntityRestorePlanner.CreatePlan(
            new[] { missingNetworkCapture },
            new[] { new DungeonEntityRuntimeRecord(characterCurrent, new object()) },
            characterRegistry),
            "a snapshot with NetFields state cannot silently downgrade to a factory entity without it");
    }

    private static void TestDungeonObjectPayloadDelta()
    {
        const string saved = "{\"Stack\":\"4\",\"Quality\":\"2\",\"ItemId\":\"(O)390\",\"Name\":\"Stone\",\"modData\":[],\"tempData\":[]}";
        const string current = "{\"Stack\":\"1\",\"Quality\":\"0\",\"ItemId\":\"(O)390\",\"Name\":\"Stone\",\"modData\":[],\"tempData\":[]}";
        DungeonObjectMutableValues values = DungeonObjectPayloadDelta.Preflight(saved, current, "10,12#0");
        AssertEqual(4, values.Stack, "saved stack must be extracted");
        AssertEqual(2, values.Quality, "saved quality must be extracted");

        const string changedIdentity = "{\"Stack\":\"4\",\"Quality\":\"2\",\"ItemId\":\"(O)766\",\"Name\":\"Stone\",\"modData\":[],\"tempData\":[]}";
        AssertThrows<NotSupportedException>(() =>
            DungeonObjectPayloadDelta.Preflight(changedIdentity, current, "10,12#0"),
            "item identity changes must not be treated as stack/quality deltas");

        const string nested = "{\"Stack\":\"4\",\"Quality\":\"2\",\"ItemId\":\"(O)390\",\"Name\":\"Stone\",\"heldObject\":{\"$type\":\"StardewValley.Object\"}}";
        AssertThrows<NotSupportedException>(() =>
            DungeonObjectPayloadDelta.Preflight(nested, nested, "10,12#0"),
            "nested held objects must remain unsupported");

        const string tempData = "{\"Stack\":\"4\",\"Quality\":\"2\",\"ItemId\":\"(O)390\",\"Name\":\"Stone\",\"tempData\":{\"custom\":\"value\"}}";
        AssertThrows<NotSupportedException>(() =>
            DungeonObjectPayloadDelta.Preflight(tempData, tempData, "10,12#0"),
            "non-empty tempData must remain unsupported");

        const string invalidQuality = "{\"Stack\":\"4\",\"Quality\":\"5\",\"ItemId\":\"(O)390\",\"Name\":\"Stone\",\"modData\":[],\"tempData\":[]}";
        AssertThrows<InvalidDataException>(() =>
            DungeonObjectPayloadDelta.Preflight(invalidQuality, current, "10,12#0"),
            "quality values above the supported range must be rejected");

        const string missingStack = "{\"Quality\":\"2\",\"ItemId\":\"(O)390\",\"Name\":\"Stone\",\"modData\":[],\"tempData\":[]}";
        AssertThrows<InvalidDataException>(() =>
            DungeonObjectPayloadDelta.Preflight(missingStack, current, "10,12#0"),
            "missing mutable fields must be rejected");
    }

    private static void TestDungeonEntityRootValue()
    {
        AssertEqual("True", DungeonEntityRootValue.TryCapture(true),
            "boolean root values must be captured");
        AssertEqual("42", DungeonEntityRootValue.TryCapture(42),
            "integer root values must be captured");
        AssertEqual("hello", DungeonEntityRootValue.TryCapture("hello"),
            "string root values must be captured");
        AssertEqual("1.5", DungeonEntityRootValue.TryCapture(1.5m),
            "decimal root values must use invariant formatting");
        AssertEqual("Sample", DungeonEntityRootValue.TryCapture(RootValueTestEnum.Sample),
            "enum root values must be captured by name");
        AssertEqual(null, DungeonEntityRootValue.TryCapture(new object()),
            "complex root objects must not be flattened into a scalar");
    }

    private enum RootValueTestEnum
    {
        Sample
    }

    private static void TestDungeonHoeDirtPayloadDelta()
    {
        const string saved = "{\"state\":\"1\",\"fertilizer\":\"369\",\"nearWaterForPaddy\":\"-1\",\"c\":\"255,255,255,255\",\"modData\":[]}";
        const string current = "{\"state\":\"0\",\"fertilizer\":\"\",\"nearWaterForPaddy\":\"-1\",\"c\":\"255,255,255,255\",\"modData\":[]}";
        DungeonHoeDirtMutableValues values = DungeonHoeDirtPayloadDelta.Preflight(saved, current, "8,9#0");
        AssertEqual(1, values.State, "saved HoeDirt state must be extracted");
        AssertEqual("369", values.Fertilizer, "saved fertilizer ID must be extracted");

        const string changedPaddy = "{\"state\":\"1\",\"fertilizer\":\"369\",\"nearWaterForPaddy\":\"2\",\"c\":\"255,255,255,255\",\"modData\":[]}";
        AssertThrows<NotSupportedException>(() =>
            DungeonHoeDirtPayloadDelta.Preflight(changedPaddy, current, "8,9#0"),
            "paddy state changes must remain outside this adapter");

        const string withCrop = "{\"state\":\"1\",\"fertilizer\":\"369\",\"nearWaterForPaddy\":\"-1\",\"crop\":{\"$type\":\"StardewValley.Crop\"}}";
        AssertThrows<NotSupportedException>(() =>
            DungeonHoeDirtPayloadDelta.Preflight(withCrop, withCrop, "8,9#0"),
            "HoeDirt with a crop must remain unsupported");

        const string queued = "{\"state\":\"1\",\"fertilizer\":\"369\",\"queuedActions\":[{\"$type\":\"System.Action\"}]}";
        AssertThrows<NotSupportedException>(() =>
            DungeonHoeDirtPayloadDelta.Preflight(queued, queued, "8,9#0"),
            "queued actions must remain unsupported");

        const string negative = "{\"state\":\"-1\",\"fertilizer\":\"369\"}";
        AssertThrows<InvalidDataException>(() =>
            DungeonHoeDirtPayloadDelta.Preflight(negative, negative, "8,9#0"),
            "negative HoeDirt state must be rejected");
    }

    private static void TestDungeonResourceClumpPayloadDelta()
    {
        const string current = """{"$type":"StardewValley.TerrainFeatures.ResourceClump","width":"2","height":"2","parentSheetIndex":"622","health":"5.5","tile":"4,6","textureName":"Texture"}""";
        const string saved = """{"$type":"StardewValley.TerrainFeatures.ResourceClump","width":"2","height":"2","parentSheetIndex":"622","health":"2.25","tile":"4,6","textureName":"Texture"}""";

        DungeonResourceClumpMutableValues values =
            DungeonResourceClumpPayloadDelta.Preflight(saved, current, "resourceClump:4,6:622:2x2#0");
        AssertEqual(2.25f, values.Health, "saved ResourceClump health is restored");

        string changedKind = current.Replace("\"622\"", "\"600\"", StringComparison.Ordinal);
        AssertThrows<NotSupportedException>(() =>
            DungeonResourceClumpPayloadDelta.Preflight(saved, changedKind, "resourceClump:4,6:622:2x2#0"),
            "different clump kind must be rejected");

        string changedTile = current.Replace("\"4,6\"", "\"5,6\"", StringComparison.Ordinal);
        AssertThrows<NotSupportedException>(() =>
            DungeonResourceClumpPayloadDelta.Preflight(saved, changedTile, "resourceClump:4,6:622:2x2#0"),
            "different clump tile must be rejected");

        string missingHealth = current.Replace(",\"health\":\"5.5\"", string.Empty, StringComparison.Ordinal);
        AssertThrows<InvalidDataException>(() =>
            DungeonResourceClumpPayloadDelta.Preflight(saved, missingHealth, "resourceClump:4,6:622:2x2#0"),
            "missing health must be rejected");

        string zeroHealth = saved.Replace("\"2.25\"", "\"0\"", StringComparison.Ordinal);
        AssertThrows<InvalidDataException>(() =>
            DungeonResourceClumpPayloadDelta.Preflight(zeroHealth, current, "resourceClump:4,6:622:2x2#0"),
            "destroyed clump health must be rejected");

        string infiniteHealth = saved.Replace("\"2.25\"", "\"Infinity\"", StringComparison.Ordinal);
        AssertThrows<InvalidDataException>(() =>
            DungeonResourceClumpPayloadDelta.Preflight(infiniteHealth, current, "resourceClump:4,6:622:2x2#0"),
            "non-finite health must be rejected");
    }

    private static void TestDungeonGrassPayloadDelta()
    {
        const string current = """{"$type":"StardewValley.TerrainFeatures.Grass","grassType":"1","numberOfWeeds":"4","grassSourceOffset":"40","tilePosition":"8,9"}""";
        const string saved = """{"$type":"StardewValley.TerrainFeatures.Grass","grassType":"1","numberOfWeeds":"2","grassSourceOffset":"40","tilePosition":"8,9"}""";

        DungeonGrassMutableValues values =
            DungeonGrassPayloadDelta.Preflight(saved, current, "terrainFeatures/8,9");
        AssertEqual(2, values.NumberOfWeeds, "saved Grass weed count is restored");

        string changedType = current.Replace("\"1\"", "\"2\"", StringComparison.Ordinal);
        AssertThrows<NotSupportedException>(() =>
            DungeonGrassPayloadDelta.Preflight(saved, changedType, "grass-type"),
            "different grass type must be rejected");

        string invalidCount = saved.Replace("\"2\"", "\"5\"", StringComparison.Ordinal);
        AssertThrows<InvalidDataException>(() =>
            DungeonGrassPayloadDelta.Preflight(invalidCount, current, "grass-count"),
            "weed count above four must be rejected");

        string missingCount = current.Replace(",\"numberOfWeeds\":\"4\"", string.Empty, StringComparison.Ordinal);
        AssertThrows<InvalidDataException>(() =>
            DungeonGrassPayloadDelta.Preflight(saved, missingCount, "missing-count"),
            "missing weed count must be rejected");
    }

    private static void TestDungeonBreakableContainerPayloadDelta()
    {
        const string current = """{"$type":"StardewValley.Objects.BreakableContainer","health":"3","debris":"12","hitSound":"woodWhack","breakSound":"barrelBreak","breakDebrisSource":"0,0,16,16","breakDebrisSource2":"0,0,16,16","QualifiedItemId":"(O)590"}""";
        const string saved = """{"$type":"StardewValley.Objects.BreakableContainer","health":"1","debris":"12","hitSound":"woodWhack","breakSound":"barrelBreak","breakDebrisSource":"0,0,16,16","breakDebrisSource2":"0,0,16,16","QualifiedItemId":"(O)590"}""";

        DungeonBreakableContainerMutableValues values =
            DungeonBreakableContainerPayloadDelta.Preflight(saved, current, "objects/6,8");
        AssertEqual(1, values.Health, "saved barrel health is restored");

        string changedSound = current.Replace("barrelBreak", "stoneCrack", StringComparison.Ordinal);
        AssertThrows<NotSupportedException>(() =>
            DungeonBreakableContainerPayloadDelta.Preflight(saved, changedSound, "barrel-sound"),
            "different break configuration must be rejected");

        string zeroHealth = saved.Replace("\"1\"", "\"0\"", StringComparison.Ordinal);
        AssertThrows<InvalidDataException>(() =>
            DungeonBreakableContainerPayloadDelta.Preflight(zeroHealth, current, "zero-barrel-health"),
            "destroyed barrel health must be rejected");
    }

    private static void TestDungeonTreePayloadDelta()
    {
        const string current = """{"$type":"StardewValley.TerrainFeatures.Tree","growthStage":"5","treeType":"1","health":"10","flipped":"False","stump":"False","tapped":"False","hasSeed":"False","hasMoss":"True","isTemporaryGreenRainTree":"False","fertilized":"False","stopGrowingMoss":"False","modData":{}}""";
        const string saved = """{"$type":"StardewValley.TerrainFeatures.Tree","growthStage":"5","treeType":"1","health":"4.5","flipped":"False","stump":"False","tapped":"False","hasSeed":"False","hasMoss":"True","isTemporaryGreenRainTree":"False","fertilized":"False","stopGrowingMoss":"False","modData":{}}""";

        DungeonTreeMutableValues values = DungeonTreePayloadDelta.Preflight(saved, current, "terrainFeatures/2,3");
        AssertEqual(4.5f, values.Health, "saved tree health is restored");

        string changedType = current.Replace("\"treeType\":\"1\"", "\"treeType\":\"2\"", StringComparison.Ordinal);
        AssertThrows<NotSupportedException>(() =>
            DungeonTreePayloadDelta.Preflight(saved, changedType, "tree-type"),
            "tree type changes must be rejected");

        string changedMoss = current.Replace("\"hasMoss\":\"True\"", "\"hasMoss\":\"False\"", StringComparison.Ordinal);
        AssertThrows<NotSupportedException>(() =>
            DungeonTreePayloadDelta.Preflight(saved, changedMoss, "tree-moss"),
            "moss state changes must be rejected");

        string invalidHealth = saved.Replace("\"4.5\"", "\"NaN\"", StringComparison.Ordinal);
        AssertThrows<InvalidDataException>(() =>
            DungeonTreePayloadDelta.Preflight(invalidHealth, current, "tree-health-nan"),
            "non-finite tree health must be rejected");

        string outOfRange = saved.Replace("\"4.5\"", "\"10.5\"", StringComparison.Ordinal);
        AssertThrows<InvalidDataException>(() =>
            DungeonTreePayloadDelta.Preflight(outOfRange, current, "tree-health-range"),
            "tree health above its vanilla maximum must be rejected");

        string missingField = saved.Replace(",\"stopGrowingMoss\":\"False\"", string.Empty, StringComparison.Ordinal);
        AssertThrows<NotSupportedException>(() =>
            DungeonTreePayloadDelta.Preflight(missingField, current, "tree-missing-state"),
            "missing persistent tree state must be rejected");
    }

    private static void TestDungeonDwarfGateEventSafety()
    {
        DungeonDwarfGateEventSafety.Validate(null, null, 0, 0);
        DungeonDwarfGateEventSafety.Validate(4, 4, 0, 0);
        AssertThrows<NotSupportedException>(() =>
            DungeonDwarfGateEventSafety.Validate(4, 3, 0, 0),
            "unprocessed open event counters must block pass-through");
        AssertThrows<NotSupportedException>(() =>
            DungeonDwarfGateEventSafety.Validate(null, 3, 0, 0),
            "incomplete open event counters must block pass-through");
        AssertThrows<NotSupportedException>(() =>
            DungeonDwarfGateEventSafety.Validate(4, 4, 1, 0),
            "incoming press events must block pass-through");
        AssertThrows<NotSupportedException>(() =>
            DungeonDwarfGateEventSafety.Validate(4, 4, 0, 1),
            "outgoing press events must block pass-through");
    }

    private static void TestDungeonDtoEmptyFloorHash()
    {
        var document = new DungeonStateDocument
        {
            GameVersion = "1.6.15.3",
            SaveUniqueId = 434910128,
            CapturedUtc = "2026-12-24T00:00:00Z",
            Floors = new List<DungeonFloorDto>
            {
                CreateTestDungeonFloor("UndergroundMine1", "mine", 1)
            }
        };

        byte[] bytes = document.Serialize();
        AssertEqual(64, document.Floors[0].FloorSha256.Length,
            "empty generated floor still receives a SHA-256 floor hash");
        DungeonStateDocument restored = DungeonStateDocument.Deserialize(bytes);
        AssertEqual(0, restored.Floors[0].Collections.Count,
            "empty floor round-trips without inventing entity records");
    }

    private static void TestDungeonStateDocumentMigration()
    {
        var document = new DungeonStateDocument
        {
            SchemaVersion = DungeonStateDocument.LegacySchemaVersion,
            Floors = new List<DungeonFloorDto>
            {
                new DungeonFloorDto
                {
                    Name = "UndergroundMine121",
                    Kind = "mine",
                    Collections = new List<DungeonEntityDto>
                    {
                        new DungeonEntityDto { Collection = "characters", Key = "character:a" },
                        new DungeonEntityDto { Collection = "objects", Key = "object:b" },
                        new DungeonEntityDto { Collection = "characters", Key = "character:c" }
                    }
                }
            }
        };
        document.MigrateToCurrent();
        AssertEqual(DungeonStateDocument.CurrentSchemaVersion, document.SchemaVersion,
            "legacy document migrates to current schema");
        AssertEqual(0, document.Floors[0].Collections[0].CollectionIndex!.Value,
            "first entity index starts at zero within its collection");
        AssertEqual(0, document.Floors[0].Collections[1].CollectionIndex!.Value,
            "each collection has its own independent order index");
        AssertEqual(1, document.Floors[0].Collections[2].CollectionIndex!.Value,
            "subsequent entity index increments within the same collection");
        Assert(document.Floors[0].VolcanoRandomState == null,
            "legacy Volcano snapshots remain readable but have no fabricated random state");
    }

    private static void TestDungeonStateDtoRoundTrip()
    {
        var document = new DungeonStateDocument
        {
            GameVersion = "1.6.15.3",
            SaveUniqueId = 434910128,
            CapturedUtc = "2026-12-23T07:04:30Z",
            Floors = new List<DungeonFloorDto>
            {
                new DungeonFloorDto
                {
                    Name = "UndergroundMine90",
                    Kind = "mine",
                    Level = 90,
                    MapPath = "Maps\\Mines\\10",
                    MapWidth = 64,
                    MapHeight = 64,
                    MineRandomState = new DungeonRandomStateDto
                    {
                        Algorithm = "dotnet-xoshiro256**-v1",
                        State64 = new ulong[] { 0x123456789abcdef0UL, 0x0fedcba987654321UL, 0x1122334455667788UL, 0x8877665544332211UL }
                    },
                    Layers = new List<DungeonLayerDto>
                    {
                        new DungeonLayerDto { Id = "Buildings", Width = 64, Height = 64, TileWidth = 64, TileHeight = 64, Visible = false, Properties = new Dictionary<string, string?> { ["LayerProp"] = "LayerValue" }, PropertyTypes = new Dictionary<string, string> { ["LayerProp"] = "System.String" } },
                        new DungeonLayerDto { Id = "Back", Width = 64, Height = 64, TileWidth = 64, TileHeight = 64 }
                    },
                    Tilesheets = new List<DungeonTilesheetDto>
                    {
                        new DungeonTilesheetDto { Id = "mine", ImageSource = "Maps\\Mines\\mine", SheetWidth = 16, SheetHeight = 16, TileWidth = 16, TileHeight = 16, MarginWidth = 2, MarginHeight = 3, SpacingWidth = 1, SpacingHeight = 2, Properties = new Dictionary<string, string?> { ["SheetProp"] = "SheetValue" }, PropertyTypes = new Dictionary<string, string> { ["SheetProp"] = "System.String" }, TileIndexProperties = new Dictionary<int, Dictionary<string, string?>> { [124] = new Dictionary<string, string?> { ["Type"] = "Stone" } }, TileIndexPropertyTypes = new Dictionary<int, Dictionary<string, string>> { [124] = new Dictionary<string, string> { ["Type"] = "System.String" } } }
                    },
                    Scalars = new Dictionary<string, string>(StringComparer.Ordinal) { ["mapImageSource"] = "Maps\\Mines\\mine" },
                    Collections = new List<DungeonEntityDto>
                    {
                        new DungeonEntityDto { Collection = "objects", Key = "12,18", CollectionIndex = 0, TypeId = "StardewValley.Object", TileX = 12, TileY = 18, PayloadFormat = "json", Payload = "{\"qualifiedItemId\":\"(O)751\",\"stack\":3,\"quality\":2}" }
                    },
                    TileDeltas = new List<DungeonTileDeltaDto>
                    {
                        new DungeonTileDeltaDto { Layer = "Buildings", X = 12, Y = 18, TileSheetId = "mine", TileType = "xTile.Tiles.StaticTile", BlendMode = "Alpha", TileIndex = 124, Properties = new Dictionary<string, string?>(StringComparer.Ordinal) { ["Action"] = "Mine" }, PropertyTypes = new Dictionary<string, string>(StringComparer.Ordinal) { ["Action"] = "System.String" } },
                        new DungeonTileDeltaDto { Layer = "Back", X = 13, Y = 18, TileSheetId = "mine", TileType = "xTile.Tiles.AnimatedTile", BlendMode = "Alpha", TileIndex = 124, FrameInterval = 120, Frames = new List<DungeonTileFrameDto> { new DungeonTileFrameDto { TileSheetId = "mine", TileIndex = 124, BlendMode = "Alpha" }, new DungeonTileFrameDto { TileSheetId = "mine", TileIndex = 125, BlendMode = "Alpha" } } }
                    }
                }
            }
        };
        document.Floors[0].MapProperties["NullMapProp"] = null;
        document.Floors[0].MapPropertyTypes["NullMapProp"] = "System.String";
        document.Floors[0].Layers[0].Properties["NullLayerProp"] = null;
        document.Floors[0].Layers[0].PropertyTypes["NullLayerProp"] = "System.String";
        document.Floors[0].Tilesheets[0].Properties["NullSheetProp"] = null;
        document.Floors[0].Tilesheets[0].PropertyTypes["NullSheetProp"] = "System.String";
        document.Floors[0].Tilesheets[0].TileIndexProperties[124]["NullType"] = null;
        document.Floors[0].Tilesheets[0].TileIndexPropertyTypes[124]["NullType"] = "System.String";
        document.Floors[0].TileDeltas[0].Properties["NullAction"] = null;
        document.Floors[0].TileDeltas[0].PropertyTypes["NullAction"] = "System.String";
        document.Floors[0].TileDeltas[1].Frames[0].Properties["@Flip"] = "1";
        document.Floors[0].TileDeltas[1].Frames[0].PropertyTypes["@Flip"] = "System.String";
        document.Floors[0].TileDeltas[1].Frames[0].Properties["NullFrameProp"] = null;
        document.Floors[0].TileDeltas[1].Frames[0].PropertyTypes["NullFrameProp"] = "System.String";
        byte[] bytes = document.Serialize();
        DungeonStateDocument restored = DungeonStateDocument.Deserialize(bytes);
        AssertEqual(1, restored.Floors.Count, "one floor round-trips");
        AssertEqual("UndergroundMine90", restored.Floors[0].Name, "floor identity round-trips");
        AssertEqual("dotnet-xoshiro256**-v1", restored.Floors[0].MineRandomState!.Algorithm,
            "mine random algorithm round-trips");
        Assert(restored.Floors[0].MineRandomState!.State64.SequenceEqual(new ulong[]
            { 0x123456789abcdef0UL, 0x0fedcba987654321UL, 0x1122334455667788UL, 0x8877665544332211UL }),
            "mine random state words round-trip");
        AssertEqual(64, restored.Floors[0].FloorSha256.Length, "floor hash is populated");
        AssertEqual("mine", restored.Floors[0].TileDeltas[0].TileSheetId, "tile sheet identity round-trips");
        AssertEqual("xTile.Tiles.StaticTile", restored.Floors[0].TileDeltas[0].TileType, "tile runtime type round-trips");
        AssertEqual(2, restored.Floors[0].TileDeltas[1].Frames.Count, "animated tile frames round-trip");
        AssertEqual(120L, restored.Floors[0].TileDeltas[1].FrameInterval, "animated tile frame interval round-trips");
        Assert(restored.Floors[0].MapProperties.ContainsKey("NullMapProp") && restored.Floors[0].MapProperties["NullMapProp"] == null, "null map property remains present");
        Assert(restored.Floors[0].Layers[0].Properties.ContainsKey("NullLayerProp") && restored.Floors[0].Layers[0].Properties["NullLayerProp"] == null, "null layer property remains present");
        Assert(restored.Floors[0].Tilesheets[0].Properties.ContainsKey("NullSheetProp") && restored.Floors[0].Tilesheets[0].Properties["NullSheetProp"] == null, "null tilesheet property remains present");
        Assert(restored.Floors[0].Tilesheets[0].TileIndexProperties[124].ContainsKey("NullType") && restored.Floors[0].Tilesheets[0].TileIndexProperties[124]["NullType"] == null, "null tile-index property remains present");
        Assert(restored.Floors[0].TileDeltas[0].Properties.ContainsKey("NullAction") && restored.Floors[0].TileDeltas[0].Properties["NullAction"] == null, "null tile property remains present");
        AssertEqual("1", restored.Floors[0].TileDeltas[1].Frames[0].Properties["@Flip"], "animated frame transform property round-trips");
        Assert(restored.Floors[0].TileDeltas[1].Frames[0].Properties.ContainsKey("NullFrameProp") && restored.Floors[0].TileDeltas[1].Frames[0].Properties["NullFrameProp"] == null, "null animated frame property remains present");
        AssertEqual("Stone", restored.Floors[0].Tilesheets[0].TileIndexProperties[124]["Type"], "tile-index properties round-trip");
        AssertEqual(2, restored.Floors[0].Tilesheets[0].MarginWidth, "tilesheet horizontal margin round-trips");
        AssertEqual(3, restored.Floors[0].Tilesheets[0].MarginHeight, "tilesheet vertical margin round-trips");
        AssertEqual(1, restored.Floors[0].Tilesheets[0].SpacingWidth, "tilesheet horizontal spacing round-trips");
        AssertEqual(2, restored.Floors[0].Tilesheets[0].SpacingHeight, "tilesheet vertical spacing round-trips");
        AssertEqual("LayerValue", restored.Floors[0].Layers[0].Properties["LayerProp"], "layer properties round-trip");
        AssertEqual(64, restored.Floors[0].Layers[0].TileWidth, "layer tile width round-trips");
        AssertEqual(64, restored.Floors[0].Layers[0].TileHeight, "layer tile height round-trips");
        Assert(!restored.Floors[0].Layers[0].Visible, "layer visibility round-trips");
        AssertEqual("SheetValue", restored.Floors[0].Tilesheets[0].Properties["SheetProp"], "tilesheet properties round-trip");
        AssertEqual("System.String", restored.Floors[0].Layers[0].PropertyTypes["LayerProp"], "layer property native type round-trips");
        AssertEqual("System.String", restored.Floors[0].Tilesheets[0].PropertyTypes["SheetProp"], "tilesheet property native type round-trips");
        AssertEqual("System.String", restored.Floors[0].Tilesheets[0].TileIndexPropertyTypes[124]["Type"], "tile-index property native type round-trips");
        restored.Floors[0].Layers[0].PropertyTypes["LayerProp"] = "System.Int32";
        AssertThrows<InvalidDataException>(() => restored.Serialize(), "property type metadata with a changed type must be rejected");
        restored.Floors[0].Layers[0].PropertyTypes["LayerProp"] = "System.String";
        restored.Floors[0].Layers[0].PropertyTypes["NullLayerProp"] = "System.Int32";
        AssertThrows<InvalidDataException>(() => restored.Serialize(), "null values must be rejected for non-string xTile types");
        restored.Floors[0].Layers[0].PropertyTypes["NullLayerProp"] = "System.String";
        restored.Floors[0].Layers[0].PropertyTypes.Remove("LayerProp");
        AssertThrows<InvalidDataException>(() => restored.Serialize(), "missing property type metadata must be rejected");
        restored.Floors[0].Layers[0].PropertyTypes["LayerProp"] = "System.String";
        restored.Floors[0].Tilesheets[0].SpacingWidth = -1;
        AssertThrows<InvalidDataException>(() => restored.Validate(), "negative tilesheet spacing must be rejected");
        restored.Floors[0].Tilesheets[0].SpacingWidth = 1;
        AssertEqual("StardewValley.Object", restored.Floors[0].Collections[0].TypeId, "entity runtime type round-trips");
        AssertEqual(document.SaveUniqueId, restored.SaveUniqueId, "save identity round-trips");

        DungeonStateDocument unknownTileType = DungeonStateDocument.Deserialize(bytes);
        unknownTileType.Floors[0].TileDeltas[0].TileType = "Evil.CustomTile";
        AssertThrows<InvalidDataException>(() => unknownTileType.Validate(),
            "unknown tile runtime types must be rejected before any future apply");

        DungeonStateDocument staticWithFrames = DungeonStateDocument.Deserialize(bytes);
        staticWithFrames.Floors[0].TileDeltas[0].Frames.Add(new DungeonTileFrameDto
        {
            TileSheetId = "mine", TileIndex = 124, BlendMode = "Alpha"
        });
        AssertThrows<InvalidDataException>(() => staticWithFrames.Validate(),
            "static tiles must not carry animated frame payloads");

        DungeonStateDocument removedWithPayload = DungeonStateDocument.Deserialize(bytes);
        DungeonTileDeltaDto removedTile = removedWithPayload.Floors[0].TileDeltas[0];
        removedTile.Removed = true;
        AssertThrows<InvalidDataException>(() => removedWithPayload.Validate(),
            "removed tile records must not retain live tile payload");
    }

    private static void TestDungeonEntityCountCompatibility()
    {
        var saved = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["objects"] = 2,
            ["characters"] = 0,
            ["moddedCollection"] = 1
        };
        var generated = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["objects"] = 2,
            ["characters"] = 0
        };

        IReadOnlyList<string> missing = DungeonEntityCountCompatibility.FindMismatches(saved, generated);
        AssertEqual(1, missing.Count, "a saved-only collection must be reported");
        Assert(missing[0].StartsWith("moddedCollection:", StringComparison.Ordinal),
            "the saved-only collection name must be reported");

        generated["extraFactoryCollection"] = 1;
        IReadOnlyList<string> extra = DungeonEntityCountCompatibility.FindMismatches(saved, generated);
        AssertEqual(2, extra.Count, "saved-only and factory-only collections must both be reported");
        Assert(extra.Any(item => item.StartsWith("extraFactoryCollection:", StringComparison.Ordinal)),
            "the factory-only collection name must be reported");

        generated.Remove("extraFactoryCollection");
        saved.Remove("moddedCollection");
        AssertEqual(0, DungeonEntityCountCompatibility.FindMismatches(saved, generated).Count,
            "matching counts including explicit zero counts must pass");
    }

    private static void TestDungeonEntityPayloadCompatibility()
    {
        var saved = new List<DungeonEntityDto>
        {
            new DungeonEntityDto
            {
                Collection = "objects", Key = "10,12#0", TypeId = "StardewValley.Object",
                PositionX = 640f, PositionY = 768f, TileX = 10, TileY = 12,
                PayloadFormat = "json", Payload = "{\"qualifiedItemId\":\"(O)751\",\"stack\":3}"
            }
        };
        var generated = new List<DungeonEntityDto>
        {
            new DungeonEntityDto
            {
                Collection = "objects", Key = "10,12#0", TypeId = "StardewValley.Object",
                PositionX = 640f, PositionY = 768f, TileX = 10, TileY = 12,
                PayloadFormat = "json", Payload = "{\"qualifiedItemId\":\"(O)751\",\"stack\":3}"
            }
        };

        AssertEqual(0, DungeonEntityPayloadCompatibility.FindMismatches(saved, generated).Count,
            "identical generated entities may safely pass through unchanged");
        generated[0].Payload = "{\"qualifiedItemId\":\"(O)766\",\"stack\":3}";
        IReadOnlyList<string> changed = DungeonEntityPayloadCompatibility.FindMismatches(saved, generated);
        AssertEqual(1, changed.Count, "changed entity payload must be rejected");
        Assert(changed[0].StartsWith("changed:", StringComparison.Ordinal),
            "changed entity diagnostic must identify the entity");
        generated.Clear();
        IReadOnlyList<string> missing = DungeonEntityPayloadCompatibility.FindMismatches(saved, generated);
        AssertEqual(1, missing.Count, "missing generated entity must be rejected");
        Assert(missing[0].StartsWith("missing-from-factory:", StringComparison.Ordinal),
            "missing entity diagnostic must identify its direction");
    }

    private static void TestDungeonLocationLookupCache()
    {
        object farm = new object();
        object targetFloor = new object();
        object volcanoFloor = new object();
        var lookup = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
        {
            ["Farm"] = farm,
            ["UndergroundMine121"] = targetFloor,
            ["MineAlias"] = targetFloor,
            ["VolcanoDungeon0"] = volcanoFloor
        };

        Dictionary<string, object> snapshot = DungeonLocationLookupCache.Capture(lookup);
        Assert(lookup.Comparer.Equals(snapshot.Comparer), "lookup snapshot preserves the original key comparer");
        int removed = DungeonLocationLookupCache.RemoveTargetEntries(
            lookup, "UndergroundMine121", new[] { targetFloor });
        AssertEqual(2, removed, "only target floor name and aliases pointing at its exact instance are removed");
        AssertEqual(2, lookup.Count, "other floor lookup entries remain intact");
        Assert(ReferenceEquals(farm, lookup["Farm"]), "farm lookup entry remains the exact same instance");
        Assert(ReferenceEquals(volcanoFloor, lookup["VolcanoDungeon0"]), "other generated floor lookup entry remains intact");

        lookup["Transient"] = new object();
        DungeonLocationLookupCache.Restore(lookup, snapshot);
        AssertEqual(4, lookup.Count, "rollback restores the exact pre-factory lookup entry count");
        Assert(ReferenceEquals(targetFloor, lookup["UndergroundMine121"]), "rollback restores target lookup reference");
        Assert(ReferenceEquals(targetFloor, lookup["MineAlias"]), "rollback restores target aliases");
        Assert(!lookup.ContainsKey("Transient"), "rollback removes factory-only lookup entries");

        var staleNameOnly = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
        {
            ["undergroundmine121"] = new object(),
            ["Farm"] = farm
        };
        AssertEqual(1, DungeonLocationLookupCache.RemoveTargetEntries(
            staleNameOnly, "UndergroundMine121", Array.Empty<object>()),
            "target name is removed even when the lookup value is a stale different instance");
        AssertEqual(1, staleNameOnly.Count, "name-only invalidation retains unrelated locations");
    }

    private static void TestDungeonCollectionSnapshot()
    {
        var source = new List<string> { "original-a", "original-b" };
        DungeonCollectionSnapshot<string> snapshot = DungeonCollectionSnapshot<string>.Capture(source);
        source.Clear();
        source.Add("mutated");
        snapshot.Restore(source);
        AssertEqual(2, source.Count, "restore must replace the complete collection");
        AssertEqual("original-a", source[0], "first original entry must be restored");
        AssertEqual("original-b", source[1], "second original entry must be restored");

        var empty = new List<string>();
        DungeonCollectionSnapshot<string>.Capture(empty).Restore(source);
        AssertEqual(0, source.Count, "empty original collection must restore as empty");

        var set = new HashSet<int> { 3, 7 };
        DungeonCollectionSnapshot<int> setSnapshot = DungeonCollectionSnapshot<int>.Capture(set);
        set.Add(11);
        setSnapshot.Restore(set);
        Assert(set.SetEquals(new[] { 3, 7 }),
            "set-backed factory bookkeeping must restore the exact original members");
    }

    private static void TestDungeonWaterTileSnapshot()
    {
        var water = new bool[2, 3]
        {
            { false, true, false },
            { true, true, false }
        };
        var visible = new bool[2, 3]
        {
            { true, true, false },
            { false, true, true }
        };

        Dictionary<string, object?> snapshot = DungeonWaterTileSnapshot.Capture(2, 3,
            (x, y) => new DungeonWaterTileState(water[x, y], visible[x, y]));
        AssertEqual(2, (int)snapshot["width"]!, "water grid width must be retained");
        AssertEqual(3, (int)snapshot["height"]!, "water grid height must be retained");
        var cells = (List<object?>)snapshot["cells"]!;
        AssertEqual(6, cells.Count, "every cell must be captured");
        var cell = (Dictionary<string, object?>)cells[1]!;
        AssertEqual(true, (bool)cell["isWater"]!, "water state must be captured");
        AssertEqual(true, (bool)cell["isVisible"]!, "visibility state must be captured");
        var last = (Dictionary<string, object?>)cells[5]!;
        AssertEqual(false, (bool)last["isWater"]!, "last cell must preserve false water state");
        AssertEqual(true, (bool)last["isVisible"]!, "last cell must preserve visibility");
        AssertThrows<ArgumentOutOfRangeException>(() => DungeonWaterTileSnapshot.Capture(0, 1,
            (_, _) => new DungeonWaterTileState(false, false)),
            "empty dimensions must be rejected");
    }

    private static void TestDungeonVolcanoMutableStateCodec()
    {
        const string water = """{"width":2,"height":2,"cells":[{"isWater":false,"isVisible":true},{"isWater":true,"isVisible":true},{"isWater":false,"isVisible":false},{"isWater":true,"isVisible":false}]}""";
        const string cooled = """{"0,1":"True","1,0":"True"}""";

        DungeonVolcanoMutableStateData parsed =
            DungeonVolcanoMutableStateCodec.Parse(water, cooled, 2, 2);
        AssertEqual(2, parsed.Width, "volcano water width");
        AssertEqual(2, parsed.Height, "volcano water height");
        Assert(!parsed.Water[0, 0] && parsed.Visible[0, 0], "first water cell values");
        Assert(parsed.Water[0, 1] && parsed.Visible[0, 1], "second water cell values");
        Assert(!parsed.Water[1, 0] && !parsed.Visible[1, 0], "third water cell values");
        Assert(parsed.Water[1, 1] && !parsed.Visible[1, 1], "fourth water cell values");
        AssertEqual(2, parsed.CooledLavaTiles.Count, "cooled lava count");
        AssertEqual((0, 1), parsed.CooledLavaTiles[0], "cooled lava first coordinate");

        AssertThrows<InvalidDataException>(() =>
            DungeonVolcanoMutableStateCodec.Parse(water, cooled, 3, 2),
            "water dimensions must match the saved map");
        AssertThrows<InvalidDataException>(() =>
            DungeonVolcanoMutableStateCodec.Parse(
                """{"width":2,"height":2,"cells":[{"isWater":false,"isVisible":true}]}""", cooled, 2, 2),
            "incomplete water grids must be rejected");
        AssertThrows<InvalidDataException>(() =>
            DungeonVolcanoMutableStateCodec.Parse(water, """{"2,0":"True"}""", 2, 2),
            "cooled lava outside the map must be rejected");
        AssertThrows<InvalidDataException>(() =>
            DungeonVolcanoMutableStateCodec.Parse(water, """{"0,1":"False"}""", 2, 2),
            "false cooled-lava entries must be rejected");
        AssertThrows<InvalidDataException>(() =>
            DungeonVolcanoMutableStateCodec.Parse(water, """{"0,1":"True","0,1":"True"}""", 2, 2),
            "duplicate cooled-lava coordinates must be rejected");
        AssertThrows<InvalidDataException>(() =>
            DungeonVolcanoMutableStateCodec.Parse(
                """{"width":2,"height":2,"cells":[{"isWater":"true","isVisible":true},{"isWater":true,"isVisible":true},{"isWater":true,"isVisible":true},{"isWater":true,"isVisible":true}]}""",
                cooled, 2, 2),
            "non-boolean water cell values must be rejected");
    }

    private static void TestDungeonMineMutableStateCodec()
    {
        DungeonMineMutableStateData parsed = DungeonMineMutableStateCodec.Parse(
            "17", "12,24", "0,0", "True", "False", "True", """["1,2","3,4","1,2"]""", 64, 64);
        AssertEqual(17, parsed.StonesLeft, "mine stones-left counter");
        AssertEqual((12, 24), parsed.Ladder, "mine ladder pointer");
        AssertEqual((0, 0), parsed.Elevator, "unset elevator pointer sentinel");
        Assert(parsed.LadderHasSpawned, "ladder spawn guard is restored");
        Assert(!parsed.GhostAdded, "ghost spawn guard is restored");
        Assert(parsed.LoadedDarkArea, "dark-area runtime flag is restored");
        AssertEqual(3, parsed.BrownSpots.Count, "brown spots preserve exact count and order");
        AssertEqual((1, 2), parsed.BrownSpots[0], "first brown spot coordinate");
        AssertEqual((3, 4), parsed.BrownSpots[1], "second brown spot coordinate");
        AssertEqual((1, 2), parsed.BrownSpots[2], "duplicate brown spots are preserved rather than silently deduplicated");

        AssertThrows<InvalidDataException>(() =>
            DungeonMineMutableStateCodec.Parse("-1", "12,24", "0,0", "True", "False", "False", "[]", 64, 64),
            "negative stones-left counter must be rejected");
        AssertThrows<InvalidDataException>(() =>
            DungeonMineMutableStateCodec.Parse("4097", "12,24", "0,0", "True", "False", "False", "[]", 64, 64),
            "stones-left counter above map capacity must be rejected");
        AssertThrows<InvalidDataException>(() =>
            DungeonMineMutableStateCodec.Parse("17", "64,24", "0,0", "True", "False", "False", "[]", 64, 64),
            "ladder pointer outside the map must be rejected");
        AssertThrows<InvalidDataException>(() =>
            DungeonMineMutableStateCodec.Parse("17", "12;24", "0,0", "True", "False", "False", "[]", 64, 64),
            "malformed ladder pointer must be rejected");
        AssertThrows<InvalidDataException>(() =>
            DungeonMineMutableStateCodec.Parse("0", "0,0", "0,0", "True", "False", "False", "[]", int.MaxValue, int.MaxValue),
            "overflowing mine map capacity must be rejected");
        AssertThrows<InvalidDataException>(() =>
            DungeonMineMutableStateCodec.Parse("17", "12,24", "-1,0", "True", "False", "False", "[]", 64, 64),
            "negative elevator pointer must be rejected");
        AssertThrows<InvalidDataException>(() =>
            DungeonMineMutableStateCodec.Parse("17", "12,24", "0,0", "maybe", "False", "False", "[]", 64, 64),
            "invalid ladderHasSpawned flag must be rejected");
        AssertThrows<InvalidDataException>(() =>
            DungeonMineMutableStateCodec.Parse("17", "12,24", "0,0", "True", "False", "False", "{\"0\":\"1,2\"}", 64, 64),
            "brownSpots must be a JSON array");
        AssertThrows<InvalidDataException>(() =>
            DungeonMineMutableStateCodec.Parse("17", "12,24", "0,0", "True", "False", "False", """["64,2"]""", 64, 64),
            "brownSpots outside the map must be rejected");
        AssertThrows<InvalidDataException>(() =>
            DungeonMineMutableStateCodec.Parse("17", "12,24", "0,0", "True", "False", "False", """["1;2"]""", 64, 64),
            "malformed brownSpots coordinate must be rejected");
        AssertThrows<InvalidDataException>(() =>
            DungeonMineMutableStateCodec.Parse("17", "12,24", "0,0", "True", "False", "False", """[1]""", 64, 64),
            "non-string brownSpots entry must be rejected");
    }

    private static void TestDungeonRandomStateAdapter()
    {
        var legacy = new FakeLegacyRandom();
        DungeonRandomStateDto legacyState =
            DungeonRandomStateAdapter.CaptureCore(legacy, typeof(FakeLegacyRandom));
        AssertEqual("mono-legacy-subtractive-v1", legacyState.Algorithm,
            "legacy Mono Random layout must be identified");
        AssertEqual(56, legacyState.SeedArray.Length, "legacy seed array must be complete");
        legacy.Mutate();
        DungeonRandomStateAdapter.RestoreCore(legacy, typeof(FakeLegacyRandom), legacyState);
        DungeonRandomStateDto legacyRestored =
            DungeonRandomStateAdapter.CaptureCore(legacy, typeof(FakeLegacyRandom));
        AssertEqual(legacyState.Inext, legacyRestored.Inext, "legacy inext must be restored");
        AssertEqual(legacyState.Inextp, legacyRestored.Inextp, "legacy inextp must be restored");
        Assert(legacyState.SeedArray.SequenceEqual(legacyRestored.SeedArray),
            "legacy seed array must be restored exactly");

        var xoshiro = new FakeXoshiroRandom();
        DungeonRandomStateDto xoshiroState =
            DungeonRandomStateAdapter.CaptureCore(xoshiro, typeof(FakeXoshiroRandom));
        AssertEqual("dotnet-xoshiro256**-v1", xoshiroState.Algorithm,
            ".NET 9 Xoshiro256 implementation must be identified");
        AssertEqual(4, xoshiroState.State64.Length, "all four Xoshiro state words must be captured");
        xoshiro.Mutate();
        DungeonRandomStateAdapter.RestoreCore(xoshiro, typeof(FakeXoshiroRandom), xoshiroState);
        DungeonRandomStateDto xoshiroRestored =
            DungeonRandomStateAdapter.CaptureCore(xoshiro, typeof(FakeXoshiroRandom));
        Assert(xoshiroState.State64.SequenceEqual(xoshiroRestored.State64),
            "all Xoshiro state words must be restored exactly");
        Assert(xoshiro.Snapshot().SequenceEqual(xoshiroState.State64),
            "fake Xoshiro fields must be directly observable after restore");

        var runtimeRandom = new Random();
        DungeonRandomStateDto runtimeState = DungeonRandomStateAdapter.Capture(runtimeRandom);
        int expectedNext = runtimeRandom.Next();
        DungeonRandomStateAdapter.Restore(runtimeRandom, runtimeState);
        Assert(DungeonRandomStateAdapter.Verify(runtimeRandom, runtimeState),
            "actual .NET runtime Random state must verify immediately after restoration");
        AssertEqual(expectedNext, runtimeRandom.Next(),
            "actual .NET runtime Random must resume at the exact next value");

        var runtimeSeededRandom = new Random(123456789);
        DungeonRandomStateDto seededState = DungeonRandomStateAdapter.Capture(runtimeSeededRandom);
        AssertEqual("dotnet-net5-compat-subtractive-v1", seededState.Algorithm,
            "seeded .NET 9 Random must identify its Net5CompatSeedImpl state");
        int expectedSeededNext = runtimeSeededRandom.Next();
        DungeonRandomStateAdapter.Restore(runtimeSeededRandom, seededState);
        Assert(DungeonRandomStateAdapter.Verify(runtimeSeededRandom, seededState),
            "seeded .NET runtime Random state must verify after restoration");
        AssertEqual(expectedSeededNext, runtimeSeededRandom.Next(),
            "seeded .NET runtime Random must resume at the exact next value");

        DungeonRandomStateDto invalid = new DungeonRandomStateDto
        {
            Algorithm = "dotnet-xoshiro256**-v1",
            State64 = new ulong[4]
        };
        AssertThrows<InvalidOperationException>(() => DungeonRandomStateAdapter.Validate(invalid),
            "all-zero Xoshiro state must be rejected");
        AssertThrows<NotSupportedException>(() =>
            DungeonRandomStateAdapter.RestoreCore(xoshiro, typeof(FakeXoshiroRandom), legacyState),
            "state from another random algorithm must be rejected");
    }

    private sealed class FakeLegacyRandom
    {
        private int inext = 7;
        private int inextp = 22;
        private int[] SeedArray = Enumerable.Range(0, 56).ToArray();

        public void Mutate()
        {
            inext = 1;
            inextp = 2;
            SeedArray = Enumerable.Repeat(123, 56).ToArray();
        }

        public int[] Snapshot() => new[] { inext, inextp }.Concat(SeedArray).ToArray();
    }

    private sealed class FakeXoshiroRandom
    {
        private readonly FakeXoshiroImplementation _impl = new FakeXoshiroImplementation();

        public void Mutate() => _impl.Mutate();
        public ulong[] Snapshot() => _impl.Snapshot();
    }

    private sealed class FakeXoshiroImplementation
    {
        private ulong _s0 = 0x123456789abcdef0UL;
        private ulong _s1 = 0x0fedcba987654321UL;
        private ulong _s2 = 0x1122334455667788UL;
        private ulong _s3 = 0x8877665544332211UL;

        public void Mutate()
        {
            _s0 = 10;
            _s1 = 20;
            _s2 = 30;
            _s3 = 40;
        }

        public ulong[] Snapshot() => new[] { _s0, _s1, _s2, _s3 };
    }

    private static void TestDungeonMapCompatibility()
    {
        DungeonFloorDto saved = new DungeonFloorDto
        {
            Name = "UndergroundMine90",
            Kind = "mine",
            Level = 90,
            MapPath = "Maps\\Mines\\10",
            MapWidth = 64,
            MapHeight = 64,
            Layers = new List<DungeonLayerDto>
            {
                new DungeonLayerDto { Id = "Back", Width = 64, Height = 64, TileWidth = 64, TileHeight = 64, Properties = new Dictionary<string, string?> { ["Type"] = "Back" }, PropertyTypes = new Dictionary<string, string> { ["Type"] = "System.String" } },
                new DungeonLayerDto { Id = "Buildings", Width = 64, Height = 64, TileWidth = 64, TileHeight = 64 }
            },
            Tilesheets = new List<DungeonTilesheetDto>
            {
                new DungeonTilesheetDto { Id = "mine", ImageSource = "Maps\\Mines\\mine", SheetWidth = 16, SheetHeight = 16, TileWidth = 16, TileHeight = 16, MarginWidth = 2, MarginHeight = 3, SpacingWidth = 1, SpacingHeight = 2, Properties = new Dictionary<string, string?>(), TileIndexProperties = new Dictionary<int, Dictionary<string, string?>>() }
            }
        };

        DungeonFloorDto current = new DungeonFloorDto
        {
            Name = saved.Name,
            Kind = saved.Kind,
            Level = saved.Level,
            MapPath = saved.MapPath,
            MapWidth = saved.MapWidth,
            MapHeight = saved.MapHeight,
            Layers = new List<DungeonLayerDto>
            {
                new DungeonLayerDto { Id = "Buildings", Width = 64, Height = 64, TileWidth = 64, TileHeight = 64 },
                new DungeonLayerDto { Id = "Back", Width = 64, Height = 64, TileWidth = 64, TileHeight = 64, Properties = new Dictionary<string, string?> { ["Type"] = "Back" }, PropertyTypes = new Dictionary<string, string> { ["Type"] = "System.String" } }
            },
            Tilesheets = new List<DungeonTilesheetDto>
            {
                new DungeonTilesheetDto { Id = "mine", ImageSource = "Maps\\Mines\\mine", SheetWidth = 16, SheetHeight = 16, TileWidth = 16, TileHeight = 16, MarginWidth = 2, MarginHeight = 3, SpacingWidth = 1, SpacingHeight = 2, Properties = new Dictionary<string, string?>(), TileIndexProperties = new Dictionary<int, Dictionary<string, string?>>() }
            }
        };

        saved.MapProperties["MapFlag"] = "1";
        saved.MapPropertyTypes["MapFlag"] = "System.String";
        current.MapProperties["MapFlag"] = "1";
        current.MapPropertyTypes["MapFlag"] = "System.String";

        DungeonMapCompatibilityResult matching = DungeonMapCompatibility.Compare(saved, current);
        Assert(matching.IsCompatible, "same structure is compatible regardless of layer order");
        AssertEqual(0, matching.Mismatches.Count, "matching map has no diagnostics");

        current.MapPropertyTypes["MapFlag"] = "System.Int32";
        DungeonMapCompatibilityResult wrongMapPropertyType = DungeonMapCompatibility.Compare(saved, current);
        Assert(!wrongMapPropertyType.IsCompatible, "map-level property type mismatch is rejected");
        Assert(wrongMapPropertyType.Mismatches.Any(x => x.Contains("map.propertyTypes", StringComparison.Ordinal)), "map property type mismatch has a precise path");
        current.MapPropertyTypes["MapFlag"] = "System.String";
        current.MapProperties["MapFlag"] = "2";
        DungeonMapCompatibilityResult wrongMapPropertyValue = DungeonMapCompatibility.Compare(saved, current);
        Assert(!wrongMapPropertyValue.IsCompatible, "map-level property value mismatch is rejected");
        current.MapProperties["MapFlag"] = "1";

        current.Tilesheets[0].ImageSource = "Mods/OtherPack/Maps/mine";
        DungeonMapCompatibilityResult wrongSheet = DungeonMapCompatibility.Compare(saved, current);
        Assert(!wrongSheet.IsCompatible, "changed tilesheet image source is rejected");
        Assert(wrongSheet.Mismatches.Any(x => x.Contains("imageSource", StringComparison.Ordinal)), "tilesheet mismatch has a precise path");

        current.Tilesheets[0].ImageSource = "Maps\\Mines\\mine";
        current.Layers[0].TileWidth = 32;
        DungeonMapCompatibilityResult wrongLayer = DungeonMapCompatibility.Compare(saved, current);
        Assert(!wrongLayer.IsCompatible, "changed layer tile geometry is rejected");

        current.Layers[0].TileWidth = 64;

        current.Layers[0].Visible = !saved.Layers[0].Visible;
        DungeonMapCompatibilityResult wrongLayerVisibility = DungeonMapCompatibility.Compare(saved, current);
        Assert(!wrongLayerVisibility.IsCompatible, "changed layer visibility is rejected");
        Assert(wrongLayerVisibility.Mismatches.Any(x => x.Contains("visible", StringComparison.OrdinalIgnoreCase)), "layer visibility mismatch has a precise path");
        current.Layers[0].Visible = saved.Layers[0].Visible;

        current.Tilesheets[0].MarginWidth = saved.Tilesheets[0].MarginWidth + 1;
        DungeonMapCompatibilityResult wrongSheetMargin = DungeonMapCompatibility.Compare(saved, current);
        Assert(!wrongSheetMargin.IsCompatible, "changed tilesheet margin is rejected");
        Assert(wrongSheetMargin.Mismatches.Any(x => x.Contains("marginWidth", StringComparison.Ordinal)), "tilesheet margin mismatch has a precise path");
        current.Tilesheets[0].MarginWidth = saved.Tilesheets[0].MarginWidth;

        current.Tilesheets[0].SpacingHeight = saved.Tilesheets[0].SpacingHeight + 1;
        DungeonMapCompatibilityResult wrongSheetSpacing = DungeonMapCompatibility.Compare(saved, current);
        Assert(!wrongSheetSpacing.IsCompatible, "changed tilesheet spacing is rejected");
        Assert(wrongSheetSpacing.Mismatches.Any(x => x.Contains("spacingHeight", StringComparison.Ordinal)), "tilesheet spacing mismatch has a precise path");
        current.Tilesheets[0].SpacingHeight = saved.Tilesheets[0].SpacingHeight;

        current.Tilesheets.Clear();
        DungeonMapCompatibilityResult missingSheet = DungeonMapCompatibility.Compare(saved, current);
        Assert(!missingSheet.IsCompatible, "missing tilesheet is rejected");

        current.Tilesheets.Add(new DungeonTilesheetDto { Id = "unexpected", ImageSource = "Mods/Extra/map", SheetWidth = 1, SheetHeight = 1, TileWidth = 16, TileHeight = 16 });
        DungeonMapCompatibilityResult extraSheet = DungeonMapCompatibility.Compare(saved, current);
        Assert(!extraSheet.IsCompatible, "unexpected tilesheet is rejected");

        current.Tilesheets.Clear();
        current.Tilesheets.Add(new DungeonTilesheetDto { Id = "mine", ImageSource = "Maps\\Mines\\mine", SheetWidth = 16, SheetHeight = 16, TileWidth = 16, TileHeight = 16, MarginWidth = 2, MarginHeight = 3, SpacingWidth = 1, SpacingHeight = 2, Properties = new Dictionary<string, string?>(), TileIndexProperties = new Dictionary<int, Dictionary<string, string?>>() });
        current.Layers.Add(new DungeonLayerDto { Id = "Back", Width = 64, Height = 64, TileWidth = 64, TileHeight = 64 });
        DungeonMapCompatibilityResult duplicateLayer = DungeonMapCompatibility.Compare(saved, current);
        Assert(!duplicateLayer.IsCompatible, "duplicate layer identity is rejected");

        AssertEqual("Maps\\Mines\\mine", saved.Tilesheets[0].ImageSource, "preflight does not mutate the saved DTO");
    }

    private static void TestDungeonDocumentCompatibility()
    {
        DungeonFloorDto mine = new DungeonFloorDto
        {
            Name = "UndergroundMine90", Kind = "mine", Level = 90, MapPath = "Maps\\Mines\\10",
            MapWidth = 64, MapHeight = 64,
            Layers = new List<DungeonLayerDto> { new DungeonLayerDto { Id = "Back", Width = 64, Height = 64, TileWidth = 64, TileHeight = 64 } },
            Tilesheets = new List<DungeonTilesheetDto> { new DungeonTilesheetDto { Id = "mine", ImageSource = "Maps\\Mines\\mine", SheetWidth = 16, SheetHeight = 16, TileWidth = 16, TileHeight = 16 } }
        };
        DungeonFloorDto second = new DungeonFloorDto
        {
            Name = "UndergroundMine91", Kind = "mine", Level = 91, MapPath = "Maps\\Mines\\11",
            MapWidth = 64, MapHeight = 64,
            Layers = new List<DungeonLayerDto> { new DungeonLayerDto { Id = "Back", Width = 64, Height = 64, TileWidth = 64, TileHeight = 64 } },
            Tilesheets = new List<DungeonTilesheetDto> { new DungeonTilesheetDto { Id = "mine", ImageSource = "Maps\\Mines\\mine", SheetWidth = 16, SheetHeight = 16, TileWidth = 16, TileHeight = 16 } }
        };
        var saved = new DungeonStateDocument { SchemaVersion = 1, GameVersion = "1.6.15.3", SaveUniqueId = 434910128, Floors = new List<DungeonFloorDto> { mine, second } };
        var current = new DungeonStateDocument { SchemaVersion = 1, GameVersion = "1.6.15.3", SaveUniqueId = 434910128, Floors = new List<DungeonFloorDto> { second, mine } };

        DungeonMapCompatibilityResult matching = DungeonMapCompatibility.CompareDocuments(saved, current);
        Assert(matching.IsCompatible, "all expected floors match regardless of collection order");

        current.Floors.RemoveAt(1);
        DungeonMapCompatibilityResult missing = DungeonMapCompatibility.CompareDocuments(saved, current);
        Assert(!missing.IsCompatible, "missing generated floor is rejected");
        Assert(missing.Mismatches.Any(x => x.Contains("UndergroundMine90", StringComparison.Ordinal)), "missing floor diagnostic identifies exact floor");

        current.Floors.Add(new DungeonFloorDto
        {
            Name = "VolcanoDungeon5", Kind = "volcano", Level = 5, MapPath = "Maps\\VolcanoDungeon",
            MapWidth = 64, MapHeight = 64,
            Layers = new List<DungeonLayerDto> { new DungeonLayerDto { Id = "Back", Width = 64, Height = 64, TileWidth = 64, TileHeight = 64 } },
            Tilesheets = new List<DungeonTilesheetDto> { new DungeonTilesheetDto { Id = "volcano", ImageSource = "Maps\\VolcanoDungeon", SheetWidth = 16, SheetHeight = 16, TileWidth = 16, TileHeight = 16 } }
        });
        DungeonMapCompatibilityResult unexpected = DungeonMapCompatibility.CompareDocuments(saved, current);
        Assert(!unexpected.IsCompatible, "unexpected runtime floor is rejected");
        Assert(unexpected.Mismatches.Any(x => x.Contains("VolcanoDungeon5", StringComparison.Ordinal)), "unexpected floor diagnostic identifies exact floor");
    }

    private static void TestDungeonFloorRestoreVerification()
    {
        DungeonFloorDto Floor(string name, string hash) =>
            new DungeonFloorDto { Name = name, FloorSha256 = hash };

        string hashA = new string('a', 64);
        string hashB = new string('b', 64);
        AssertEqual(0, DungeonFloorRestoreVerification.FindMismatches(
            new[] { Floor("UndergroundMine90", hashA) },
            new[] { Floor("UndergroundMine90", hashA) }).Count,
            "identical post-restore floor hashes must pass");

        IReadOnlyList<string> changed = DungeonFloorRestoreVerification.FindMismatches(
            new[] { Floor("UndergroundMine90", hashA) },
            new[] { Floor("UndergroundMine90", hashB) });
        AssertEqual(1, changed.Count, "changed floor content must fail whole-floor verification");
        Assert(changed[0].StartsWith("floor-hash-mismatch:", StringComparison.Ordinal),
            "hash mismatch must identify the floor");

        IReadOnlyList<string> missing = DungeonFloorRestoreVerification.FindMismatches(
            new[] { Floor("UndergroundMine90", hashA) },
            Array.Empty<DungeonFloorDto>());
        AssertEqual("missing-floor:UndergroundMine90", missing[0],
            "missing restored floor must be reported");

        IReadOnlyList<string> unexpected = DungeonFloorRestoreVerification.FindMismatches(
            Array.Empty<DungeonFloorDto>(),
            new[] { Floor("VolcanoDungeon5", hashA) });
        AssertEqual("unexpected-floor:VolcanoDungeon5", unexpected[0],
            "unexpected restored floor must be reported");

        AssertThrows<InvalidOperationException>(() =>
            DungeonFloorRestoreVerification.FindMismatches(
                new[] { Floor("UndergroundMine90", hashA), Floor("UndergroundMine90", hashA) },
                new[] { Floor("UndergroundMine90", hashA) }),
            "duplicate saved floor identities must be rejected");
    }

    private static void TestDungeonDtoPersistsUnsupportedRestoreTypes()
    {
        DungeonStateDocument document = CreateTestDungeonDocument(gameVersion: "1.6.15.2");
        DungeonFloorDto floor = document.Floors[0];
        floor.Collections.Add(new DungeonEntityDto
        {
            Collection = "characters",
            Key = "list-index:0",
            CollectionIndex = 0,
            TypeId = "StardewValley.Monsters.Monster, Stardew Valley",
            TileX = 12,
            TileY = 18,
            PositionX = 800f,
            PositionY = 1200f,
            PayloadFormat = "json",
            Payload = "{\"$type\":\"StardewValley.Monsters.Monster\",\"Health\":12}"
        });

        byte[] bytes = document.Serialize();
        DungeonStateDocument restored = DungeonStateDocument.Deserialize(bytes);
        DungeonEntityDto monster = restored.Floors[0].Collections.Single(
            entity => entity.Collection == "characters");

        AssertEqual("characters", monster.Collection,
            "unsupported restore collection is retained in the sidecar DTO");
        AssertEqual("list-index:0", monster.Key,
            "captured entity identity is retained without claiming it can be recreated");
        AssertEqual("{\"$type\":\"StardewValley.Monsters.Monster\",\"Health\":12}", monster.Payload,
            "captured entity payload is retained byte-for-byte through JSON round-trip");

        // Exercise the same persistence path used by QuickSave: GenerationFiles.Build writes
        // the DTO as DynamicLocations.json, and GenerationVerifier validates its hash,
        // schema, save identity, game version, and generated-floor manifest.
        string dir = NewDir("dungeon-dto-generation");
        GenerationBuild generation = Build(Slot, "n-dungeon-dto", "t-dungeon-dto",
            dynamicLocationsOverride: bytes);
        string generationDir = Path.Combine(dir, "generation");
        WriteStaging(generationDir, generation);
        GenerationVerifyResult verified = GenerationVerifier.Verify(generationDir, Slot);
        Assert(verified.Ok, "generation containing unsupported-but-captured entities verifies: "
            + verified.Code + " " + verified.Error);
        AssertEqual(GenerationFiles.DynamicLocationsFileName, Path.GetFileName(verified.DynamicLocationsPath),
            "DTO sidecar is persisted under the versioned JSON filename");
        DungeonStateDocument persisted = DungeonStateDocument.Deserialize(File.ReadAllBytes(verified.DynamicLocationsPath));
        DungeonEntityDto persistedMonster = persisted.Floors[0].Collections.Single(
            entity => entity.Collection == "characters");
        AssertEqual(monster.Payload, persistedMonster.Payload,
            "unsupported entity payload survives generation write and verifier readback");
    }

    private static void TestDungeonStateDtoRejectsInvalidData()
    {
        AssertThrows<InvalidDataException>(() =>
            new DungeonStateDocument { SchemaVersion = 11 }.Validate(),
            "pre-stable-identity DTO schema must be rejected rather than misread with the new identity rules");

        var legacyCharacterSchema = new DungeonStateDocument
        {
            SchemaVersion = DungeonStateDocument.LegacySchemaVersion,
            GameVersion = "1.6.15.3",
            SaveUniqueId = 1,
            CapturedUtc = "2026-12-25T00:00:00Z",
            Floors = new List<DungeonFloorDto>
            {
                CreateTestDungeonFloor("UndergroundMine90", "mine", 90)
            }
        };
        _ = legacyCharacterSchema.Serialize();

        var duplicate = new DungeonStateDocument
        {
            GameVersion = "1.6.15.3",
            SaveUniqueId = 1,
            CapturedUtc = "2026-12-23T07:04:30Z",
            Floors = new List<DungeonFloorDto>
            {
                new DungeonFloorDto { Name = "UndergroundMine90", Kind = "mine", Level = 90 },
                new DungeonFloorDto { Name = "UndergroundMine90", Kind = "mine", Level = 90 }
            }
        };
        AssertThrows<InvalidDataException>(() => duplicate.Validate(), "duplicate floor names must be rejected");

        var invalidTile = new DungeonStateDocument
        {
            GameVersion = "1.6.15.3",
            SaveUniqueId = 1,
            CapturedUtc = "2026-12-23T07:04:30Z",
            Floors = new List<DungeonFloorDto>
            {
                new DungeonFloorDto
                {
                    Name = "UndergroundMine91",
                    Kind = "mine",
                    Level = 91,
                    MapPath = "Maps\\Mines\\11",
                    MapWidth = 20,
                    MapHeight = 20,
                    Layers = new List<DungeonLayerDto> { new DungeonLayerDto { Id = "Buildings", Width = 20, Height = 20, TileWidth = 64, TileHeight = 64 } },
                    Tilesheets = new List<DungeonTilesheetDto>
                    {
                        new DungeonTilesheetDto { Id = "mine", ImageSource = "Maps\\Mines\\mine", SheetWidth = 16, SheetHeight = 16, TileWidth = 16, TileHeight = 16 }
                    },
                    TileDeltas = new List<DungeonTileDeltaDto>
                    {
                        new DungeonTileDeltaDto { Layer = "Buildings", X = 20, Y = 2, TileSheetId = "mine", TileType = "xTile.Tiles.StaticTile", BlendMode = "Alpha", TileIndex = 1 }
                    }
                }
            }
        };
        AssertThrows<InvalidDataException>(() => invalidTile.Validate(), "out-of-bounds tile deltas must be rejected");
    }


    private static void TestDungeonStateDtoPayloadTamper()
    {
        var document = new DungeonStateDocument
        {
            GameVersion = "1.6.15.3",
            SaveUniqueId = 434910128,
            CapturedUtc = "2026-12-23T07:04:30Z",
            Floors = new List<DungeonFloorDto>
            {
                new DungeonFloorDto
                {
                    Name = "UndergroundMine90",
                    Kind = "mine",
                    Level = 90,
                    MapPath = "Maps\\Mines\\10",
                    MapWidth = 64,
                    MapHeight = 64,
                    Layers = new List<DungeonLayerDto> { new DungeonLayerDto { Id = "Buildings", Width = 64, Height = 64, TileWidth = 64, TileHeight = 64 } },
                    Tilesheets = new List<DungeonTilesheetDto>
                    {
                        new DungeonTilesheetDto { Id = "mine", ImageSource = "Maps\\Mines\\mine", SheetWidth = 16, SheetHeight = 16, TileWidth = 16, TileHeight = 16 }
                    },
                    Collections = new List<DungeonEntityDto>
                    {
                        new DungeonEntityDto
                        {
                            Collection = "objects",
                            Key = "12,18",
                            CollectionIndex = 0,
                            TypeId = "StardewValley.Object",
                            PayloadFormat = "json",
                            Payload = "{\"qualifiedItemId\":\"(O)751\",\"stack\":3}"
                        }
                    }
                }
            }
        };

        byte[] bytes = document.Serialize();
        DungeonStateDocument restored = DungeonStateDocument.Deserialize(bytes);
        AssertEqual(64, restored.Floors[0].Collections[0].PayloadSha256.Length, "payload hash is populated");

        string json = Encoding.UTF8.GetString(bytes);
        string tampered = json.Replace("(O)751", "(O)766", StringComparison.Ordinal);
        Assert(tampered != json, "tamper fixture changed payload");
        AssertThrows<InvalidDataException>(
            () => DungeonStateDocument.Deserialize(Encoding.UTF8.GetBytes(tampered)),
            "payload tampering must be rejected");

        string mapTampered = json.Replace("\"mapWidth\":64", "\"mapWidth\":65", StringComparison.Ordinal);
        Assert(mapTampered != json, "map tamper fixture changed layer property");
        AssertThrows<InvalidDataException>(
            () => DungeonStateDocument.Deserialize(Encoding.UTF8.GetBytes(mapTampered)),
            "map/tile tampering must be rejected by the floor hash");

        document.Floors[0].Collections[0].Payload = "{not-json";
        AssertThrows<InvalidDataException>(
            () => document.Serialize(),
            "malformed JSON entity payloads must be rejected before a snapshot is committed");
    }

}
