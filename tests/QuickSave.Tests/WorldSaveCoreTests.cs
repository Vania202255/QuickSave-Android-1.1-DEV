using System;
using System.Collections.Generic;
using QuickSave.WorldSave;

namespace QuickSave.Tests;

internal static class WorldSaveCoreTests
{
    private static readonly byte[] SaveXml = System.Text.Encoding.UTF8.GetBytes("<?xml version=\"1.0\"?><SaveGame><day>12</day></SaveGame>");
    private static readonly byte[] FarmerXml = System.Text.Encoding.UTF8.GetBytes("<?xml version=\"1.0\"?><Farmer><name>Test</name></Farmer>");

    private sealed class Source : IWorldSaveSnapshotSource
    {
        private readonly WorldSaveRawSnapshot? value;
        private readonly Exception? error;
        public Source(WorldSaveRawSnapshot? value, Exception? error = null) { this.value = value; this.error = error; }
        public WorldSaveRawSnapshot Capture()
        {
            if (this.error != null) throw this.error;
            return this.value!;
        }
    }

    public static void Register(Action<string, Action> run)
    {
        run("World Save capture creates a versioned vanilla document with SHA-256", CaptureCreatesDocument);
        run("World Save capture rejects incomplete graph coverage", CaptureRejectsIncompleteCoverage);
        run("World Save capture rejects an invalid save identity", CaptureRejectsInvalidIdentity);
        run("World Save contract schema and status codes remain versioned", ContractSchemaAndEnumValues);
        run("World Save capture rejects invalid date metadata", CaptureRejectsInvalidMetadata);
        run("World Save capture rejects an empty location/map manifest", CaptureRejectsEmptyLocationManifest);
        run("World Save capture rejects duplicate location identities", CaptureRejectsDuplicateLocationIdentities);
        run("World Save capture rejects a missing map asset path", CaptureRejectsMissingMapPath);
        run("World Save capture rejects a loaded map without a complete fingerprint", CaptureRejectsLoadedMapWithoutFingerprint);
        run("World Save capture rejects a fingerprint on a map marked unloaded", CaptureRejectsFingerprintOnUnloadedMap);
        run("World Save capture rejects empty SaveGame and Farmer payloads", CaptureRejectsEmptyPayloads);
        run("World Save capture rejects malformed XML and wrong roots", CaptureRejectsMalformedAndWrongRoots);
        run("World Save capture prohibits DTD and external entity declarations", CaptureRejectsDtd);
        run("World Save source exceptions are structured failures", CaptureHandlesSourceException);
        run("World Save raw snapshot owns defensive input copies", RawSnapshotCopiesInputs);
        run("World Save document returns defensive payload copies", DocumentCopiesPayloads);
        run("World Save restore preflight accepts a matching snapshot", PreflightAcceptsMatchingSnapshot);
        run("World Save restore preflight rejects unsupported schema", PreflightRejectsSchema);
        run("World Save restore preflight rejects identity mismatch", PreflightRejectsIdentityMismatch);
        run("World Save restore preflight rejects an invalid location manifest", PreflightRejectsInvalidLocationManifest);
        run("World Save restore preflight detects both payload hashes", PreflightDetectsPayloadTamper);
        run("World Save restore preflight rejects invalid payload before producing a plan", PreflightRejectsTamperBeforePlan);
        run("World Save post-load validation accepts a game-version provenance change", CompleteRestoreAcceptsVersionChange);
        run("World Save post-load validation rejects identity mismatch", CompleteRestoreRejectsIdentityMismatch);
        run("World Save post-load validation rejects calendar mismatch", CompleteRestoreRejectsMetadataMismatch);
        run("World Save post-load validation rejects location or map identity mismatch", CompleteRestoreRejectsLocationManifestMismatch);
        run("World Save post-load validation accepts a map loaded after an unloaded snapshot", CompleteRestoreAcceptsMapLoadedAfterCapture);
        run("World Save post-load validation rejects an unavailable map fingerprint captured as loaded", CompleteRestoreRejectsCapturedLoadedMapNowUnloaded);
        run("World Save post-load validation rejects changed loaded map content", CompleteRestoreRejectsLoadedMapFingerprintMismatch);
        run("World Save map fingerprint rejects changed loaded texture metadata", CompleteRestoreRejectsTextureMetadataMismatch);
        run("World Save map fingerprint tolerates texture cache coverage differences", CompleteRestoreAcceptsTextureCacheCoverageDifference);
        run("World Save map fingerprint supports legacy schema-v3 hashes", CompleteRestoreAcceptsLegacyMapFingerprintAgainstComposite);
        run("World Save map fingerprint rejects malformed composite values", CompleteRestoreRejectsMalformedCompositeMapFingerprint);
        run("World Save post-load validation compares serialized SaveGame field values", CompleteRestoreRejectsSaveGameFieldMismatch);
        run("World Save semantic comparison checks all 84 serialized field slots", CompleteRestoreDetectsMutationAmong84Fields);
        run("World Save runtime semantic payloads are defensively copied", RuntimeStatePayloadsAreDefensiveCopies);
        run("World Save semantic comparison preserves whitespace-only field values", CompleteRestoreDetectsWhitespaceValueChange);
        run("World Save semantic comparison remains strict for same-version provenance fields", CompleteRestoreRejectsSameVersionGameVersionMutation);
        run("World Save post-load validation compares the serialized Farmer graph", CompleteRestoreRejectsFarmerFieldMismatch);
        run("World Save semantic comparison ignores top-level field ordering", CompleteRestoreAcceptsTopLevelFieldOrderChange);
        run("World Save semantic comparison preserves repeated field order", CompleteRestoreRejectsRepeatedFieldOrderChange);
        run("World Save semantic comparison rejects missing or malformed live payloads", CompleteRestoreRejectsInvalidLivePayload);
        run("World Save post-load validation reports vanilla load failure", CompleteRestoreReportsLoadFailure);
        run("World Save post-load validation reports missing runtime state", CompleteRestoreReportsMissingState);
        run("World Save post-load validation rejects a missing restore plan", CompleteRestoreRejectsMissingPlan);
    }

    private static WorldSaveIdentity Identity() => new WorldSaveIdentity(123456789L, "TestFarm_123456789", "Test", "Test Farm");
    private static WorldSaveMetadata Metadata() => new WorldSaveMetadata(12, "summer", 3, "1.6.15.3");
    private static WorldSaveLocationDescriptor[] Locations(string mapPath = "Maps/TestFarm", string name = "TestFarm", string runtimeType = "StardewValley.Locations.Farm") =>
        new[] { new WorldSaveLocationDescriptor(name, runtimeType, mapPath) };

    private static WorldSaveRuntimeState RuntimeState(string version = "1.6.15.3",
        IEnumerable<WorldSaveLocationDescriptor>? locations = null, byte[]? saveGameXml = null, byte[]? farmerXml = null) =>
        new WorldSaveRuntimeState(Identity(), new WorldSaveMetadata(12, "summer", 3, version),
            locations ?? Locations(), saveGameXml ?? SaveXml, farmerXml ?? FarmerXml);

    private static WorldSaveRawSnapshot Raw(byte[]? save = null, byte[]? farmer = null, bool coverage = true, IEnumerable<string>? findings = null, IEnumerable<WorldSaveLocationDescriptor>? locations = null) =>
        new WorldSaveRawSnapshot(Identity(), Metadata(), save ?? SaveXml, farmer ?? FarmerXml, coverage, locations ?? Locations(), findings);

    private static WorldSaveDocument CaptureDocument()
    {
        WorldSaveCaptureResult result = new WorldSaveEngine().Capture(new Source(Raw()));
        if (!result.Success || result.Document == null)
            throw new InvalidOperationException("test setup failed: " + result.ErrorCode + " " + result.Message);
        return result.Document;
    }

    private static WorldSaveRestorePlan PreparePlan(WorldSaveDocument? document = null)
    {
        WorldSavePreflightResult result = new WorldSaveEngine().PrepareRestore(document ?? CaptureDocument(), Identity());
        if (!result.Success || result.Plan == null)
            throw new InvalidOperationException("test setup failed: " + result.ErrorCode + " " + result.Message);
        return result.Plan;
    }

    private static void CaptureCreatesDocument()
    {
        WorldSaveCaptureResult result = new WorldSaveEngine().Capture(new Source(Raw()));
        Assert(result.Success && result.Document != null, "capture should succeed");
        Assert(result.Document!.SchemaVersion == WorldSaveContract.CurrentVersion, "schema version mismatch");
        Assert(result.Document.SaveGameSha256.Length == 64 && result.Document.FarmerSha256.Length == 64, "SHA-256 hashes must be present");
        Assert(result.Document.SaveGameLength == SaveXml.LongLength && result.Document.FarmerLength == FarmerXml.LongLength, "payload lengths mismatch");
    }

    private static void CaptureRejectsIncompleteCoverage()
    {
        WorldSaveCaptureResult result = new WorldSaveEngine().Capture(new Source(Raw(coverage: false, findings: new[] { "unknown runtime type" })));
        Assert(!result.Success && result.ErrorCode == WorldSaveErrorCode.IncompleteCoverage, "incomplete graph must fail closed");
        Assert(result.Message.Contains("unknown runtime type", StringComparison.Ordinal), "finding must be retained");
    }

    private static void CaptureRejectsInvalidIdentity()
    {
        var invalid = new WorldSaveIdentity(0, "", "Test", "Farm");
        var raw = new WorldSaveRawSnapshot(invalid, Metadata(), SaveXml, FarmerXml, true, Locations());
        WorldSaveCaptureResult result = new WorldSaveEngine().Capture(new Source(raw));
        Assert(!result.Success && result.ErrorCode == WorldSaveErrorCode.InvalidIdentity, "invalid identity must fail");
    }

    private static void ContractSchemaAndEnumValues()
    {
        Assert(WorldSaveContract.CurrentVersion == 3, "map content fingerprint requires World Save document schema v3");
        Assert((int)WorldSaveErrorCode.AdapterFailure == 18, "existing error enum numeric values must remain stable");
        Assert((int)WorldSaveErrorCode.InvalidLocationManifest == 19, "new location error must be appended");
        Assert((int)WorldSaveErrorCode.PostLoadLocationManifestMismatch == 20, "new post-load location error must be appended");
        Assert((int)WorldSaveRestoreStatus.Restored == 5, "existing restore status numeric values must remain stable");
        Assert((int)WorldSaveRestoreStatus.PostLoadLocationMismatch == 6, "new restore status must be appended");
        Assert((int)WorldSaveErrorCode.PostLoadSemanticMismatch == 21, "semantic mismatch error must be appended");
        Assert((int)WorldSaveRestoreStatus.PostLoadSemanticMismatch == 7, "semantic mismatch status must be appended");
    }

    private static void CaptureRejectsInvalidMetadata()
    {
        var invalid = new WorldSaveMetadata(0, "", 0, "");
        var raw = new WorldSaveRawSnapshot(Identity(), invalid, SaveXml, FarmerXml, true, Locations());
        WorldSaveCaptureResult result = new WorldSaveEngine().Capture(new Source(raw));
        Assert(!result.Success && result.ErrorCode == WorldSaveErrorCode.InvalidMetadata, "invalid metadata must fail");
    }

    private static void CaptureRejectsEmptyLocationManifest()
    {
        var raw = new WorldSaveRawSnapshot(Identity(), Metadata(), SaveXml, FarmerXml, true, Array.Empty<WorldSaveLocationDescriptor>());
        WorldSaveCaptureResult result = new WorldSaveEngine().Capture(new Source(raw));
        Assert(!result.Success && result.ErrorCode == WorldSaveErrorCode.InvalidLocationManifest, "empty location manifest must fail closed");
    }

    private static void CaptureRejectsDuplicateLocationIdentities()
    {
        var duplicate = new[]
        {
            new WorldSaveLocationDescriptor("TestFarm", "StardewValley.Locations.Farm", "Maps/TestFarm"),
            new WorldSaveLocationDescriptor("TestFarm", "StardewValley.Locations.Farm", "Maps/TestFarmAlt"),
        };
        var raw = new WorldSaveRawSnapshot(Identity(), Metadata(), SaveXml, FarmerXml, true, duplicate);
        WorldSaveCaptureResult result = new WorldSaveEngine().Capture(new Source(raw));
        Assert(!result.Success && result.ErrorCode == WorldSaveErrorCode.InvalidLocationManifest, "duplicate location identity must fail closed");
    }

    private static void CaptureRejectsMissingMapPath()
    {
        var invalid = new[] { new WorldSaveLocationDescriptor("TestFarm", "StardewValley.Locations.Farm", "") };
        var raw = new WorldSaveRawSnapshot(Identity(), Metadata(), SaveXml, FarmerXml, true, invalid);
        WorldSaveCaptureResult result = new WorldSaveEngine().Capture(new Source(raw));
        Assert(!result.Success && result.ErrorCode == WorldSaveErrorCode.InvalidLocationManifest, "missing map path must fail closed");
    }

    private static void CaptureRejectsLoadedMapWithoutFingerprint()
    {
        var invalid = new[] { new WorldSaveLocationDescriptor("TestFarm", "StardewValley.Locations.Farm",
            "Maps/TestFarm", true, "Maps/TestFarm", "") };
        WorldSaveCaptureResult result = new WorldSaveEngine().Capture(new Source(Raw(locations: invalid)));
        Assert(!result.Success && result.ErrorCode == WorldSaveErrorCode.InvalidLocationManifest,
            "loaded map without a SHA-256 fingerprint must fail closed");
    }

    private static void CaptureRejectsFingerprintOnUnloadedMap()
    {
        var invalid = new[] { new WorldSaveLocationDescriptor("TestFarm", "StardewValley.Locations.Farm",
            "Maps/TestFarm", false, "", new string('a', 64)) };
        WorldSaveCaptureResult result = new WorldSaveEngine().Capture(new Source(Raw(locations: invalid)));
        Assert(!result.Success && result.ErrorCode == WorldSaveErrorCode.InvalidLocationManifest,
            "unloaded map must not claim a content fingerprint");
    }

    private static void CaptureRejectsEmptyPayloads()
    {
        WorldSaveEngine engine = new WorldSaveEngine();
        WorldSaveCaptureResult save = engine.Capture(new Source(Raw(save: Array.Empty<byte>())));
        WorldSaveCaptureResult farmer = engine.Capture(new Source(Raw(farmer: Array.Empty<byte>())));
        Assert(!save.Success && save.ErrorCode == WorldSaveErrorCode.EmptySaveGamePayload, "empty SaveGame must fail");
        Assert(!farmer.Success && farmer.ErrorCode == WorldSaveErrorCode.EmptyFarmerPayload, "empty Farmer must fail");
    }

    private static void CaptureRejectsMalformedAndWrongRoots()
    {
        WorldSaveEngine engine = new WorldSaveEngine();
        WorldSaveCaptureResult malformed = engine.Capture(new Source(Raw(save: System.Text.Encoding.UTF8.GetBytes("<SaveGame><x></SaveGame>"))));
        WorldSaveCaptureResult wrongSave = engine.Capture(new Source(Raw(save: System.Text.Encoding.UTF8.GetBytes("<Other />"))));
        WorldSaveCaptureResult wrongFarmer = engine.Capture(new Source(Raw(farmer: System.Text.Encoding.UTF8.GetBytes("<SaveGameInfo />"))));
        Assert(!malformed.Success && malformed.ErrorCode == WorldSaveErrorCode.InvalidSaveGameXml, "malformed XML must fail");
        Assert(!wrongSave.Success && wrongSave.ErrorCode == WorldSaveErrorCode.WrongSaveGameRoot, "wrong SaveGame root must fail");
        Assert(!wrongFarmer.Success && wrongFarmer.ErrorCode == WorldSaveErrorCode.WrongFarmerRoot, "wrong Farmer root must fail");
    }

    private static void CaptureRejectsDtd()
    {
        byte[] xml = System.Text.Encoding.UTF8.GetBytes("<!DOCTYPE SaveGame [<!ENTITY x SYSTEM \"file:///etc/passwd\">]><SaveGame>&x;</SaveGame>");
        WorldSaveCaptureResult result = new WorldSaveEngine().Capture(new Source(Raw(save: xml)));
        Assert(!result.Success && result.ErrorCode == WorldSaveErrorCode.InvalidSaveGameXml, "DTD must be prohibited");
    }

    private static void CaptureHandlesSourceException()
    {
        WorldSaveCaptureResult result = new WorldSaveEngine().Capture(new Source(null, new InvalidOperationException("injected")));
        Assert(!result.Success && result.ErrorCode == WorldSaveErrorCode.AdapterFailure, "source exception must be structured");
    }

    private static void RawSnapshotCopiesInputs()
    {
        byte[] save = (byte[])SaveXml.Clone();
        byte[] farmer = (byte[])FarmerXml.Clone();
        var raw = new WorldSaveRawSnapshot(Identity(), Metadata(), save, farmer, true, Locations());
        save[0] = 0;
        farmer[0] = 0;
        Assert(raw.SaveGameXml[0] == SaveXml[0] && raw.FarmerXml[0] == FarmerXml[0], "input buffers leaked");
    }

    private static void DocumentCopiesPayloads()
    {
        WorldSaveDocument document = CaptureDocument();
        byte[] save = document.SaveGameXml;
        byte[] farmer = document.FarmerXml;
        save[0] = 0;
        farmer[0] = 0;
        Assert(document.SaveGameXml[0] == SaveXml[0] && document.FarmerXml[0] == FarmerXml[0], "document payload buffers leaked");
    }

    private static void PreflightAcceptsMatchingSnapshot()
    {
        WorldSavePreflightResult result = new WorldSaveEngine().PrepareRestore(CaptureDocument(), Identity());
        Assert(result.Success && result.Plan != null, "matching snapshot should pass preflight");
    }

    private static void PreflightRejectsSchema()
    {
        WorldSaveDocument valid = CaptureDocument();
        var unsupported = new WorldSaveDocument(valid.SchemaVersion + 1, valid.Identity, valid.Metadata, valid.Locations, valid.SaveGameXml, valid.FarmerXml, valid.SaveGameSha256, valid.FarmerSha256);
        WorldSavePreflightResult result = new WorldSaveEngine().PrepareRestore(unsupported, Identity());
        Assert(!result.Success && result.ErrorCode == WorldSaveErrorCode.UnsupportedSchemaVersion, "future schema must fail closed");
    }

    private static void PreflightRejectsIdentityMismatch()
    {
        WorldSaveIdentity other = new WorldSaveIdentity(987654321L, "OtherFarm_987654321", "Other", "Other Farm");
        WorldSavePreflightResult result = new WorldSaveEngine().PrepareRestore(CaptureDocument(), other);
        Assert(!result.Success && result.ErrorCode == WorldSaveErrorCode.IdentityMismatch, "different save identity must fail");
    }

    private static void PreflightRejectsInvalidLocationManifest()
    {
        WorldSaveDocument valid = CaptureDocument();
        var invalid = new WorldSaveDocument(valid.SchemaVersion, valid.Identity, valid.Metadata,
            Array.Empty<WorldSaveLocationDescriptor>(), valid.SaveGameXml, valid.FarmerXml,
            valid.SaveGameSha256, valid.FarmerSha256);
        WorldSavePreflightResult result = new WorldSaveEngine().PrepareRestore(invalid, Identity());
        Assert(!result.Success && result.ErrorCode == WorldSaveErrorCode.InvalidLocationManifest, "invalid location manifest must reject preflight");
    }

    private static void PreflightDetectsPayloadTamper()
    {
        WorldSaveDocument valid = CaptureDocument();
        byte[] changedSave = valid.SaveGameXml;
        changedSave[changedSave.Length - 2] ^= 1;
        var badSave = new WorldSaveDocument(valid.SchemaVersion, valid.Identity, valid.Metadata, valid.Locations, changedSave, valid.FarmerXml, valid.SaveGameSha256, valid.FarmerSha256);
        WorldSavePreflightResult saveResult = new WorldSaveEngine().PrepareRestore(badSave, Identity());
        byte[] changedFarmer = valid.FarmerXml;
        changedFarmer[changedFarmer.Length - 2] ^= 1;
        var badFarmer = new WorldSaveDocument(valid.SchemaVersion, valid.Identity, valid.Metadata, valid.Locations, valid.SaveGameXml, changedFarmer, valid.SaveGameSha256, valid.FarmerSha256);
        WorldSavePreflightResult farmerResult = new WorldSaveEngine().PrepareRestore(badFarmer, Identity());
        Assert(!saveResult.Success && saveResult.ErrorCode == WorldSaveErrorCode.SaveGameHashMismatch, "SaveGame tamper must fail");
        Assert(!farmerResult.Success && farmerResult.ErrorCode == WorldSaveErrorCode.FarmerHashMismatch, "Farmer tamper must fail");
    }

    private static void PreflightRejectsTamperBeforePlan()
    {
        WorldSaveDocument valid = CaptureDocument();
        byte[] changed = valid.SaveGameXml;
        changed[changed.Length - 2] ^= 1;
        var tampered = new WorldSaveDocument(valid.SchemaVersion, valid.Identity, valid.Metadata, valid.Locations, changed, valid.FarmerXml, valid.SaveGameSha256, valid.FarmerSha256);
        WorldSavePreflightResult result = new WorldSaveEngine().PrepareRestore(tampered, Identity());
        Assert(!result.Success && result.Plan == null, "invalid payload must not produce a load plan");
    }

    private static void CompleteRestoreAcceptsVersionChange()
    {
        byte[] capturedSave = System.Text.Encoding.UTF8.GetBytes(
            "<SaveGame><day>12</day><gameVersion>1.6.15.3</gameVersion><gameVersionLabel>old</gameVersionLabel></SaveGame>");
        byte[] capturedFarmer = System.Text.Encoding.UTF8.GetBytes(
            "<Farmer><name>Test</name><gameVersion>1.6.15.3</gameVersion><gameVersionLabel>old</gameVersionLabel></Farmer>");
        WorldSaveCaptureResult capture = new WorldSaveEngine().Capture(
            new Source(Raw(save: capturedSave, farmer: capturedFarmer)));
        Assert(capture.Success && capture.Document != null, "version provenance snapshot capture failed");

        byte[] liveSave = System.Text.Encoding.UTF8.GetBytes(
            "<SaveGame><day>12</day><gameVersion>1.6.15.4</gameVersion><gameVersionLabel>new</gameVersionLabel></SaveGame>");
        byte[] liveFarmer = System.Text.Encoding.UTF8.GetBytes(
            "<Farmer><name>Test</name><gameVersion>1.6.15.4</gameVersion><gameVersionLabel>new</gameVersionLabel></Farmer>");
        WorldSaveRestoreResult result = new WorldSaveEngine().CompleteRestore(
            PreparePlan(capture.Document), RuntimeState("1.6.15.4", saveGameXml: liveSave, farmerXml: liveFarmer));
        Assert(result.Success && result.Status == WorldSaveRestoreStatus.Restored,
            "game-version provenance fields may change without hiding other world-state differences");
    }

    private static void CompleteRestoreRejectsIdentityMismatch()
    {
        var other = new WorldSaveIdentity(9, "Wrong", "X", "Y");
        var state = new WorldSaveRuntimeState(other, Metadata(), Locations());
        WorldSaveRestoreResult result = new WorldSaveEngine().CompleteRestore(PreparePlan(), state);
        Assert(!result.Success && result.Status == WorldSaveRestoreStatus.PostLoadMismatch && result.ErrorCode == WorldSaveErrorCode.PostLoadIdentityMismatch, "post-load identity mismatch must fail");
    }

    private static void CompleteRestoreRejectsMetadataMismatch()
    {
        var state = new WorldSaveRuntimeState(Identity(), new WorldSaveMetadata(13, "summer", 3, "1.6.15.3"), Locations());
        WorldSaveRestoreResult result = new WorldSaveEngine().CompleteRestore(PreparePlan(), state);
        Assert(!result.Success && result.Status == WorldSaveRestoreStatus.PostLoadWorldStateMismatch && result.ErrorCode == WorldSaveErrorCode.PostLoadWorldStateMismatch, "post-load calendar mismatch must fail");
    }

    private static void CompleteRestoreRejectsLocationManifestMismatch()
    {
        var changedLocations = new[]
        {
            new WorldSaveLocationDescriptor("TestFarm", "StardewValley.Locations.Farm", "Maps/OtherFarm"),
        };
        var state = new WorldSaveRuntimeState(Identity(), Metadata(), changedLocations);
        WorldSaveRestoreResult result = new WorldSaveEngine().CompleteRestore(PreparePlan(), state);
        Assert(!result.Success && result.Status == WorldSaveRestoreStatus.PostLoadLocationMismatch
            && result.ErrorCode == WorldSaveErrorCode.PostLoadLocationManifestMismatch,
            "changed location map identity must fail post-load validation");
    }

    private static void CompleteRestoreAcceptsMapLoadedAfterCapture()
    {
        var capturedLocations = new[]
        {
            new WorldSaveLocationDescriptor("TestFarm", "StardewValley.Locations.Farm", "Maps/TestFarm"),
        };
        var raw = new WorldSaveRawSnapshot(Identity(), Metadata(), SaveXml, FarmerXml, true, capturedLocations);
        WorldSaveCaptureResult capture = new WorldSaveEngine().Capture(new Source(raw));
        Assert(capture.Success && capture.Document != null, "unloaded map snapshot should be valid");
        WorldSaveRestorePlan plan = PreparePlan(capture.Document);

        var loadedAfterRestore = new[]
        {
            new WorldSaveLocationDescriptor("TestFarm", "StardewValley.Locations.Farm",
                "Maps/TestFarm", true, "Maps/TestFarm", new string('c', 64)),
        };
        WorldSaveRuntimeState state = new WorldSaveRuntimeState(Identity(), Metadata(), loadedAfterRestore, SaveXml, FarmerXml);
        WorldSaveRestoreResult result = new WorldSaveEngine().CompleteRestore(plan, state);
        Assert(result.Success && result.Status == WorldSaveRestoreStatus.Restored,
            "a map that was unloaded at capture may be loaded during normal startup without a false mismatch");
    }

    private static void CompleteRestoreRejectsCapturedLoadedMapNowUnloaded()
    {
        var capturedLoaded = new[]
        {
            new WorldSaveLocationDescriptor("TestFarm", "StardewValley.Locations.Farm",
                "Maps/TestFarm", true, "Maps/TestFarm", new string('d', 64)),
        };
        var raw = new WorldSaveRawSnapshot(Identity(), Metadata(), SaveXml, FarmerXml, true, capturedLoaded);
        WorldSaveCaptureResult capture = new WorldSaveEngine().Capture(new Source(raw));
        Assert(capture.Success && capture.Document != null, "loaded map snapshot should be valid");
        WorldSaveRestorePlan plan = PreparePlan(capture.Document);

        var nowUnloaded = new[]
        {
            new WorldSaveLocationDescriptor("TestFarm", "StardewValley.Locations.Farm", "Maps/TestFarm"),
        };
        WorldSaveRuntimeState state = new WorldSaveRuntimeState(Identity(), Metadata(), nowUnloaded);
        WorldSaveRestoreResult result = new WorldSaveEngine().CompleteRestore(plan, state);
        Assert(!result.Success && result.Status == WorldSaveRestoreStatus.PostLoadLocationMismatch
            && result.ErrorCode == WorldSaveErrorCode.PostLoadLocationManifestMismatch,
            "a map fingerprinted at capture must remain available for content verification after restore");
    }

    private static void CompleteRestoreRejectsLoadedMapFingerprintMismatch()
    {
        WorldSaveDocument valid = CaptureDocument();
        var expected = new[]
        {
            new WorldSaveLocationDescriptor("TestFarm", "StardewValley.Locations.Farm",
                "Maps/TestFarm", true, "Maps/TestFarm", new string('a', 64)),
        };
        var changed = new[]
        {
            new WorldSaveLocationDescriptor("TestFarm", "StardewValley.Locations.Farm",
                "Maps/TestFarm", true, "Maps/TestFarm", new string('b', 64)),
        };
        var expectedRaw = new WorldSaveRawSnapshot(Identity(), Metadata(), SaveXml, FarmerXml, true, expected);
        WorldSaveCaptureResult capture = new WorldSaveEngine().Capture(new Source(expectedRaw));
        Assert(capture.Success && capture.Document != null, "loaded map test snapshot should be valid");
        WorldSaveRestorePlan plan = PreparePlan(capture.Document);
        var state = new WorldSaveRuntimeState(Identity(), Metadata(), changed);
        WorldSaveRestoreResult result = new WorldSaveEngine().CompleteRestore(plan, state);
        Assert(!result.Success && result.Status == WorldSaveRestoreStatus.PostLoadLocationMismatch
            && result.ErrorCode == WorldSaveErrorCode.PostLoadLocationManifestMismatch,
            "changed loaded map content fingerprint must fail post-load validation");
    }

    private static void CompleteRestoreRejectsTextureMetadataMismatch()
    {
        string structure = new string('a', 64);
        var capturedLocations = new[]
        {
            new WorldSaveLocationDescriptor("TestFarm", "StardewValley.Locations.Farm", "Maps/TestFarm",
                true, "Maps/TestFarm", CompositeMapFingerprint(structure, true, new string('b', 64))),
        };
        var raw = new WorldSaveRawSnapshot(Identity(), Metadata(), SaveXml, FarmerXml, true, capturedLocations);
        WorldSaveCaptureResult capture = new WorldSaveEngine().Capture(new Source(raw));
        Assert(capture.Success && capture.Document != null, "texture metadata snapshot capture failed");
        WorldSaveRestorePlan plan = PreparePlan(capture.Document);

        var restoredLocations = new[]
        {
            new WorldSaveLocationDescriptor("TestFarm", "StardewValley.Locations.Farm", "Maps/TestFarm",
                true, "Maps/TestFarm", CompositeMapFingerprint(structure, true, new string('c', 64))),
        };
        WorldSaveRestoreResult result = new WorldSaveEngine().CompleteRestore(plan,
            new WorldSaveRuntimeState(Identity(), Metadata(), restoredLocations, SaveXml, FarmerXml));
        Assert(!result.Success && result.Status == WorldSaveRestoreStatus.PostLoadLocationMismatch,
            "loaded texture metadata changes must fail when both texture caches are complete");
    }

    private static void CompleteRestoreAcceptsTextureCacheCoverageDifference()
    {
        string structure = new string('d', 64);
        var capturedLocations = new[]
        {
            new WorldSaveLocationDescriptor("TestFarm", "StardewValley.Locations.Farm", "Maps/TestFarm",
                true, "Maps/TestFarm", CompositeMapFingerprint(structure, true, new string('e', 64))),
        };
        var raw = new WorldSaveRawSnapshot(Identity(), Metadata(), SaveXml, FarmerXml, true, capturedLocations);
        WorldSaveCaptureResult capture = new WorldSaveEngine().Capture(new Source(raw));
        Assert(capture.Success && capture.Document != null, "partial texture snapshot capture failed");
        WorldSaveRestorePlan plan = PreparePlan(capture.Document);

        var restoredLocations = new[]
        {
            new WorldSaveLocationDescriptor("TestFarm", "StardewValley.Locations.Farm", "Maps/TestFarm",
                true, "Maps/TestFarm", CompositeMapFingerprint(structure, false, string.Empty)),
        };
        WorldSaveRestoreResult result = new WorldSaveEngine().CompleteRestore(plan,
            new WorldSaveRuntimeState(Identity(), Metadata(), restoredLocations, SaveXml, FarmerXml));
        Assert(result.Success && result.Message.Contains("texture metadata comparison was incomplete", StringComparison.Ordinal),
            "incomplete texture-cache coverage must be reported without forcing lazy loads or false mismatches");
    }

    private static void CompleteRestoreAcceptsLegacyMapFingerprintAgainstComposite()
    {
        string structure = new string('f', 64);
        var capturedLocations = new[]
        {
            new WorldSaveLocationDescriptor("TestFarm", "StardewValley.Locations.Farm", "Maps/TestFarm",
                true, "Maps/TestFarm", structure),
        };
        var raw = new WorldSaveRawSnapshot(Identity(), Metadata(), SaveXml, FarmerXml, true, capturedLocations);
        WorldSaveCaptureResult capture = new WorldSaveEngine().Capture(new Source(raw));
        Assert(capture.Success && capture.Document != null, "legacy map fingerprint snapshot capture failed");
        WorldSaveRestorePlan plan = PreparePlan(capture.Document);

        var restoredLocations = new[]
        {
            new WorldSaveLocationDescriptor("TestFarm", "StardewValley.Locations.Farm", "Maps/TestFarm",
                true, "Maps/TestFarm", CompositeMapFingerprint(structure, true, new string('1', 64))),
        };
        WorldSaveRestoreResult result = new WorldSaveEngine().CompleteRestore(plan,
            new WorldSaveRuntimeState(Identity(), Metadata(), restoredLocations, SaveXml, FarmerXml));
        Assert(result.Success, "legacy schema-v3 map hashes must compare by structural hash against new composite fingerprints");
    }

    private static void CompleteRestoreRejectsMalformedCompositeMapFingerprint()
    {
        var locations = new[]
        {
            new WorldSaveLocationDescriptor("TestFarm", "StardewValley.Locations.Farm", "Maps/TestFarm",
                true, "Maps/TestFarm", "WSMF2:not-a-hash:1:also-not-a-hash"),
        };
        WorldSaveRestoreResult result = new WorldSaveEngine().CompleteRestore(PreparePlan(),
            new WorldSaveRuntimeState(Identity(), Metadata(), locations, SaveXml, FarmerXml));
        Assert(!result.Success && result.Status == WorldSaveRestoreStatus.PostLoadLocationMismatch,
            "malformed composite map fingerprints must fail closed");
    }

    private static string CompositeMapFingerprint(string structure, bool textureComplete, string textureHash) =>
        "WSMF2:" + structure + ":" + (textureComplete ? "1" : "0") + ":" + textureHash;

    private static void CompleteRestoreRejectsSaveGameFieldMismatch()
    {
        byte[] changed = System.Text.Encoding.UTF8.GetBytes("<?xml version=\"1.0\"?><SaveGame><day>13</day></SaveGame>");
        WorldSaveRestoreResult result = new WorldSaveEngine().CompleteRestore(PreparePlan(),
            RuntimeState(saveGameXml: changed));
        Assert(!result.Success && result.Status == WorldSaveRestoreStatus.PostLoadSemanticMismatch
            && result.ErrorCode == WorldSaveErrorCode.PostLoadSemanticMismatch
            && result.Message.Contains("SaveGame.day", StringComparison.Ordinal),
            "changed live SaveGame field value must be reported by field name");
    }

    private static void RuntimeStatePayloadsAreDefensiveCopies()
    {
        byte[] saveInput = (byte[])SaveXml.Clone();
        byte[] farmerInput = (byte[])FarmerXml.Clone();
        WorldSaveRuntimeState state = RuntimeState(saveGameXml: saveInput, farmerXml: farmerInput);

        saveInput[0] = 0;
        farmerInput[0] = 0;
        byte[] exposedSave = state.SaveGameXml;
        byte[] exposedFarmer = state.FarmerXml;
        exposedSave[0] = 0;
        exposedFarmer[0] = 0;

        Assert(state.SaveGameXml[0] == SaveXml[0] && state.FarmerXml[0] == FarmerXml[0],
            "runtime semantic payloads must be immutable through both constructor inputs and public getters");
    }

    private static void CompleteRestoreDetectsMutationAmong84Fields()
    {
        var expected = new System.Text.StringBuilder("<SaveGame>");
        var actual = new System.Text.StringBuilder("<SaveGame>");
        for (int i = 0; i < 84; i++)
        {
            string field = "field" + i.ToString("D2");
            expected.Append('<').Append(field).Append(">value").Append(i).Append("</").Append(field).Append('>');
            actual.Append('<').Append(field).Append('>');
            actual.Append(i == 83 ? "changed" : "value" + i);
            actual.Append("</").Append(field).Append('>');
        }
        expected.Append("</SaveGame>");
        actual.Append("</SaveGame>");

        byte[] expectedXml = System.Text.Encoding.UTF8.GetBytes(expected.ToString());
        byte[] actualXml = System.Text.Encoding.UTF8.GetBytes(actual.ToString());
        WorldSaveCaptureResult capture = new WorldSaveEngine().Capture(new Source(Raw(save: expectedXml)));
        Assert(capture.Success && capture.Document != null, "84-field semantic test capture failed");
        WorldSaveRestoreResult result = new WorldSaveEngine().CompleteRestore(
            PreparePlan(capture.Document), RuntimeState(saveGameXml: actualXml));
        Assert(!result.Success && result.Status == WorldSaveRestoreStatus.PostLoadSemanticMismatch
            && result.Message.Contains("SaveGame.field83", StringComparison.Ordinal),
            "mutation in the last of 84 serialized fields must be detected");
    }

    private static void CompleteRestoreDetectsWhitespaceValueChange()
    {
        byte[] expected = System.Text.Encoding.UTF8.GetBytes("<SaveGame><name> </name></SaveGame>");
        WorldSaveCaptureResult capture = new WorldSaveEngine().Capture(new Source(Raw(save: expected)));
        Assert(capture.Success && capture.Document != null, "whitespace semantic test capture failed");
        byte[] actual = System.Text.Encoding.UTF8.GetBytes("<SaveGame><name></name></SaveGame>");
        WorldSaveRestoreResult result = new WorldSaveEngine().CompleteRestore(
            PreparePlan(capture.Document), RuntimeState(saveGameXml: actual));
        Assert(!result.Success && result.Status == WorldSaveRestoreStatus.PostLoadSemanticMismatch,
            "whitespace-only serialized string values must not be normalized away");
    }

    private static void CompleteRestoreRejectsSameVersionGameVersionMutation()
    {
        byte[] expected = System.Text.Encoding.UTF8.GetBytes("<SaveGame><gameVersion>1.6.15.3</gameVersion></SaveGame>");
        WorldSaveCaptureResult capture = new WorldSaveEngine().Capture(new Source(Raw(save: expected)));
        Assert(capture.Success && capture.Document != null, "same-version provenance test capture failed");
        byte[] actual = System.Text.Encoding.UTF8.GetBytes("<SaveGame><gameVersion>1.6.15.4</gameVersion></SaveGame>");
        WorldSaveRestoreResult result = new WorldSaveEngine().CompleteRestore(
            PreparePlan(capture.Document), RuntimeState(saveGameXml: actual));
        Assert(!result.Success && result.Status == WorldSaveRestoreStatus.PostLoadSemanticMismatch,
            "version provenance fields must remain strict when the runtime version is unchanged");
    }

    private static void CompleteRestoreRejectsFarmerFieldMismatch()
    {
        byte[] changed = System.Text.Encoding.UTF8.GetBytes("<?xml version=\"1.0\"?><Farmer><name>Changed</name></Farmer>");
        WorldSaveRestoreResult result = new WorldSaveEngine().CompleteRestore(PreparePlan(),
            RuntimeState(farmerXml: changed));
        Assert(!result.Success && result.Status == WorldSaveRestoreStatus.PostLoadSemanticMismatch
            && result.Message.Contains("Farmer.name", StringComparison.Ordinal),
            "changed live Farmer field value must be reported by field name");
    }

    private static void CompleteRestoreAcceptsTopLevelFieldOrderChange()
    {
        byte[] expected = System.Text.Encoding.UTF8.GetBytes("<SaveGame><day>12</day><season>summer</season></SaveGame>");
        WorldSaveCaptureResult capture = new WorldSaveEngine().Capture(new Source(Raw(save: expected)));
        Assert(capture.Success && capture.Document != null, "semantic test snapshot capture failed");
        byte[] actual = System.Text.Encoding.UTF8.GetBytes("<SaveGame><season>summer</season><day>12</day></SaveGame>");
        WorldSaveRestoreResult result = new WorldSaveEngine().CompleteRestore(PreparePlan(capture.Document),
            RuntimeState(saveGameXml: actual));
        Assert(result.Success, "XML field ordering alone must not produce a semantic mismatch");
    }

    private static void CompleteRestoreRejectsRepeatedFieldOrderChange()
    {
        byte[] expected = System.Text.Encoding.UTF8.GetBytes("<SaveGame><entry>first</entry><entry>second</entry></SaveGame>");
        WorldSaveCaptureResult capture = new WorldSaveEngine().Capture(new Source(Raw(save: expected)));
        Assert(capture.Success && capture.Document != null, "repeated-field test snapshot capture failed");
        byte[] actual = System.Text.Encoding.UTF8.GetBytes("<SaveGame><entry>second</entry><entry>first</entry></SaveGame>");
        WorldSaveRestoreResult result = new WorldSaveEngine().CompleteRestore(PreparePlan(capture.Document),
            RuntimeState(saveGameXml: actual));
        Assert(!result.Success && result.Status == WorldSaveRestoreStatus.PostLoadSemanticMismatch
            && result.Message.Contains("SaveGame.entry", StringComparison.Ordinal),
            "reordering repeated values inside one serialized field must be detected");
    }

    private static void CompleteRestoreRejectsInvalidLivePayload()
    {
        byte[] malformed = System.Text.Encoding.UTF8.GetBytes("<SaveGame><day>12</SaveGame>");
        WorldSaveRestoreResult result = new WorldSaveEngine().CompleteRestore(PreparePlan(),
            RuntimeState(saveGameXml: malformed));
        Assert(!result.Success && result.Status == WorldSaveRestoreStatus.PostLoadSemanticMismatch
            && result.Message.Contains("post-load SaveGame semantic payload is invalid", StringComparison.Ordinal),
            "malformed post-load payload must fail closed");

        WorldSaveRestoreResult missing = new WorldSaveEngine().CompleteRestore(PreparePlan(),
            RuntimeState(saveGameXml: Array.Empty<byte>()));
        Assert(!missing.Success && missing.Status == WorldSaveRestoreStatus.PostLoadSemanticMismatch,
            "missing post-load semantic payload must fail closed");
    }

    private static void CompleteRestoreReportsLoadFailure()
    {
        WorldSaveRestoreResult result = new WorldSaveEngine().CompleteRestore(PreparePlan(), null, "injected vanilla load failure");
        Assert(!result.Success && result.Status == WorldSaveRestoreStatus.LoadFailed && result.ErrorCode == WorldSaveErrorCode.RuntimeLoadFailed, "runtime load error should be reported");
    }

    private static void CompleteRestoreReportsMissingState()
    {
        WorldSaveRestoreResult result = new WorldSaveEngine().CompleteRestore(PreparePlan(), null);
        Assert(!result.Success && result.Status == WorldSaveRestoreStatus.PostLoadValidationFailed && result.ErrorCode == WorldSaveErrorCode.PostLoadIdentityUnavailable, "missing post-load state must fail");
    }

    private static void CompleteRestoreRejectsMissingPlan()
    {
        WorldSaveRestoreResult result = new WorldSaveEngine().CompleteRestore(null!, RuntimeState());
        Assert(!result.Success && result.Status == WorldSaveRestoreStatus.PreflightRejected && result.ErrorCode == WorldSaveErrorCode.InvalidIdentity, "missing plan must fail");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
