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

    private sealed class Target : IWorldSaveRestoreTarget
    {
        public int LoadCalls { get; private set; }
        public WorldSaveRuntimeState? StateAfterLoad { get; set; }
        public Exception? LoadError { get; set; }
        public Exception? StateError { get; set; }
        public void Load(WorldSaveRestorePlan plan)
        {
            this.LoadCalls++;
            if (this.LoadError != null) throw this.LoadError;
            if (plan.SaveGameXml.Length == 0 || plan.FarmerXml.Length == 0)
                throw new InvalidOperationException("empty restore plan");
        }
        public WorldSaveRuntimeState ReadCurrentState()
        {
            if (this.StateError != null) throw this.StateError;
            return this.StateAfterLoad!;
        }
    }

    public static void Register(Action<string, Action> run)
    {
        run("World Save capture creates a versioned vanilla document with SHA-256", CaptureCreatesDocument);
        run("World Save capture rejects incomplete graph coverage", CaptureRejectsIncompleteCoverage);
        run("World Save capture rejects an invalid save identity", CaptureRejectsInvalidIdentity);
        run("World Save capture rejects invalid date metadata", CaptureRejectsInvalidMetadata);
        run("World Save capture rejects empty SaveGame and Farmer payloads", CaptureRejectsEmptyPayloads);
        run("World Save capture rejects malformed XML and wrong roots", CaptureRejectsMalformedAndWrongRoots);
        run("World Save capture prohibits DTD and external entity declarations", CaptureRejectsDtd);
        run("World Save source exceptions are structured failures", CaptureHandlesSourceException);
        run("World Save raw snapshot owns defensive input copies", RawSnapshotCopiesInputs);
        run("World Save document returns defensive payload copies", DocumentCopiesPayloads);
        run("World Save restore preflight accepts a matching snapshot", PreflightAcceptsMatchingSnapshot);
        run("World Save restore preflight rejects unsupported schema", PreflightRejectsSchema);
        run("World Save restore preflight rejects identity mismatch", PreflightRejectsIdentityMismatch);
        run("World Save restore preflight detects both payload hashes", PreflightDetectsPayloadTamper);
        run("World Save restore does not call runtime before preflight succeeds", RestoreDoesNotCallTargetBeforePreflight);
        run("World Save restore validates identity and calendar state after load", RestoreValidatesPostLoadState);
        run("World Save restore rejects post-load identity mismatch", RestoreRejectsPostLoadIdentityMismatch);
        run("World Save restore rejects post-load calendar mismatch", RestoreRejectsPostLoadMetadataMismatch);
        run("World Save restore reports runtime load exceptions", RestoreReportsLoadFailure);
        run("World Save restore reports post-load state read failure", RestoreReportsStateReadFailure);
    }

    private static WorldSaveIdentity Identity() => new WorldSaveIdentity(123456789L, "TestFarm_123456789", "Test", "Test Farm");
    private static WorldSaveMetadata Metadata() => new WorldSaveMetadata(12, "summer", 3, "1.6.15.3");
    private static WorldSaveRuntimeState RuntimeState(string version = "1.6.15.3") =>
        new WorldSaveRuntimeState(Identity(), new WorldSaveMetadata(12, "summer", 3, version));

    private static WorldSaveRawSnapshot Raw(byte[]? save = null, byte[]? farmer = null, bool coverage = true, IEnumerable<string>? findings = null) =>
        new WorldSaveRawSnapshot(Identity(), Metadata(), save ?? SaveXml, farmer ?? FarmerXml, coverage, findings);

    private static WorldSaveDocument CaptureDocument()
    {
        WorldSaveCaptureResult result = new WorldSaveEngine().Capture(new Source(Raw()));
        if (!result.Success || result.Document == null)
            throw new InvalidOperationException("test setup failed: " + result.ErrorCode + " " + result.Message);
        return result.Document;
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
        var raw = new WorldSaveRawSnapshot(invalid, Metadata(), SaveXml, FarmerXml, true);
        WorldSaveCaptureResult result = new WorldSaveEngine().Capture(new Source(raw));
        Assert(!result.Success && result.ErrorCode == WorldSaveErrorCode.InvalidIdentity, "invalid identity must fail");
    }

    private static void CaptureRejectsInvalidMetadata()
    {
        var invalid = new WorldSaveMetadata(0, "", 0, "");
        var raw = new WorldSaveRawSnapshot(Identity(), invalid, SaveXml, FarmerXml, true);
        WorldSaveCaptureResult result = new WorldSaveEngine().Capture(new Source(raw));
        Assert(!result.Success && result.ErrorCode == WorldSaveErrorCode.InvalidMetadata, "invalid metadata must fail");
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
        var raw = new WorldSaveRawSnapshot(Identity(), Metadata(), save, farmer, true);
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
        var unsupported = new WorldSaveDocument(valid.SchemaVersion + 1, valid.Identity, valid.Metadata, valid.SaveGameXml, valid.FarmerXml, valid.SaveGameSha256, valid.FarmerSha256);
        WorldSavePreflightResult result = new WorldSaveEngine().PrepareRestore(unsupported, Identity());
        Assert(!result.Success && result.ErrorCode == WorldSaveErrorCode.UnsupportedSchemaVersion, "future schema must fail closed");
    }

    private static void PreflightRejectsIdentityMismatch()
    {
        WorldSaveIdentity other = new WorldSaveIdentity(987654321L, "OtherFarm_987654321", "Other", "Other Farm");
        WorldSavePreflightResult result = new WorldSaveEngine().PrepareRestore(CaptureDocument(), other);
        Assert(!result.Success && result.ErrorCode == WorldSaveErrorCode.IdentityMismatch, "different save identity must fail");
    }

    private static void PreflightDetectsPayloadTamper()
    {
        WorldSaveDocument valid = CaptureDocument();
        byte[] changedSave = valid.SaveGameXml;
        changedSave[changedSave.Length - 2] ^= 1;
        var badSave = new WorldSaveDocument(valid.SchemaVersion, valid.Identity, valid.Metadata, changedSave, valid.FarmerXml, valid.SaveGameSha256, valid.FarmerSha256);
        WorldSavePreflightResult saveResult = new WorldSaveEngine().PrepareRestore(badSave, Identity());
        byte[] changedFarmer = valid.FarmerXml;
        changedFarmer[changedFarmer.Length - 2] ^= 1;
        var badFarmer = new WorldSaveDocument(valid.SchemaVersion, valid.Identity, valid.Metadata, valid.SaveGameXml, changedFarmer, valid.SaveGameSha256, valid.FarmerSha256);
        WorldSavePreflightResult farmerResult = new WorldSaveEngine().PrepareRestore(badFarmer, Identity());
        Assert(!saveResult.Success && saveResult.ErrorCode == WorldSaveErrorCode.SaveGameHashMismatch, "SaveGame tamper must fail");
        Assert(!farmerResult.Success && farmerResult.ErrorCode == WorldSaveErrorCode.FarmerHashMismatch, "Farmer tamper must fail");
    }

    private static void RestoreDoesNotCallTargetBeforePreflight()
    {
        WorldSaveDocument valid = CaptureDocument();
        byte[] changed = valid.SaveGameXml;
        changed[changed.Length - 2] ^= 1;
        var tampered = new WorldSaveDocument(valid.SchemaVersion, valid.Identity, valid.Metadata, changed, valid.FarmerXml, valid.SaveGameSha256, valid.FarmerSha256);
        var target = new Target();
        WorldSaveRestoreResult result = new WorldSaveEngine().Restore(tampered, Identity(), target);
        Assert(!result.Success && result.Status == WorldSaveRestoreStatus.PreflightRejected && target.LoadCalls == 0, "invalid snapshot must be rejected before runtime load");
    }

    private static void RestoreValidatesPostLoadState()
    {
        var target = new Target { StateAfterLoad = RuntimeState("1.6.15.4") };
        WorldSaveRestoreResult result = new WorldSaveEngine().Restore(CaptureDocument(), Identity(), target);
        Assert(result.Success && result.Status == WorldSaveRestoreStatus.Restored && target.LoadCalls == 1, "matching world state should pass across game-version provenance change");
    }

    private static void RestoreRejectsPostLoadIdentityMismatch()
    {
        var other = new WorldSaveIdentity(9, "Wrong", "X", "Y");
        var target = new Target { StateAfterLoad = new WorldSaveRuntimeState(other, Metadata()) };
        WorldSaveRestoreResult result = new WorldSaveEngine().Restore(CaptureDocument(), Identity(), target);
        Assert(!result.Success && result.Status == WorldSaveRestoreStatus.PostLoadMismatch && result.ErrorCode == WorldSaveErrorCode.PostLoadIdentityMismatch, "post-load identity mismatch must fail");
    }

    private static void RestoreRejectsPostLoadMetadataMismatch()
    {
        var target = new Target { StateAfterLoad = new WorldSaveRuntimeState(Identity(), new WorldSaveMetadata(13, "summer", 3, "1.6.15.3")) };
        WorldSaveRestoreResult result = new WorldSaveEngine().Restore(CaptureDocument(), Identity(), target);
        Assert(!result.Success && result.Status == WorldSaveRestoreStatus.PostLoadWorldStateMismatch && result.ErrorCode == WorldSaveErrorCode.PostLoadWorldStateMismatch, "post-load calendar mismatch must fail");
    }

    private static void RestoreReportsLoadFailure()
    {
        var target = new Target { LoadError = new InvalidOperationException("injected") };
        WorldSaveRestoreResult result = new WorldSaveEngine().Restore(CaptureDocument(), Identity(), target);
        Assert(!result.Success && result.Status == WorldSaveRestoreStatus.LoadFailed && result.ErrorCode == WorldSaveErrorCode.RuntimeLoadFailed, "load exception should fail");
    }

    private static void RestoreReportsStateReadFailure()
    {
        var target = new Target { StateError = new InvalidOperationException("injected") };
        WorldSaveRestoreResult result = new WorldSaveEngine().Restore(CaptureDocument(), Identity(), target);
        Assert(!result.Success && result.Status == WorldSaveRestoreStatus.PostLoadValidationFailed && result.ErrorCode == WorldSaveErrorCode.PostLoadIdentityUnavailable, "state read exception should fail validation");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
