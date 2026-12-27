using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using QuickSave.Core;

namespace QuickSave.Tests;

internal static class FtmIntegrationEngineTests
{
    private const string SaveName = "EngineFarm_1234567890";
    private const string SidecarName = SaveName + FtmSidecarStore.Suffix;

    private sealed class ManifestStub { public string UniqueID { get; set; } = string.Empty; }
    private sealed class PackStub { public ManifestStub? Manifest { get; set; } }
    private sealed class FarmDataStub { public PackStub? Pack { get; set; } }
    private sealed class RuntimeSource : IFtmRuntimeOwnerSource
    {
        public IEnumerable? Entries { get; set; }
        public bool Fail { get; set; }
        public RuntimeSource(IEnumerable? entries, bool fail = false) { this.Entries = entries; this.Fail = fail; }
        public IEnumerable? GetFarmDataList()
        {
            if (this.Fail) throw new InvalidOperationException("Injected FarmDataList failure.");
            return this.Entries;
        }
    }

    public static void Register(Action<string, Action> run)
    {
        run("FTM engine treats absent runtime and empty sidecars as a successful no-op", AbsentFtmIsNoOp);
        run("FTM engine rejects duplicate installed owner UniqueIDs", DuplicateOwnerUniqueIdsFailClosed);
        run("FTM engine rolls back when FarmDataList becomes unreadable after DayStarted", PostDayStartedResolutionFailureRollsBack);
        run("FTM engine captures only freshly written active owners and excludes inactive installed packs", CaptureFreshActiveOwners);
        run("FTM engine rejects missing active sidecars and unresolved runtime owners", CaptureFailsClosed);
        run("FTM engine re-resolves FarmDataList after SavingEvent", RuntimeOwnerSetMustRemainStable);
        run("FTM engine restore preflight rejects changed active owners before touching live files", RestorePreflightIsReadOnly);
        run("FTM engine rejects symlinked owner ancestors before reading sidecars", CaptureRejectsSymlinkedOwnerAncestor);
        run("FTM engine rejects symlinked live sidecar targets before mutation", RestoreRejectsSymlinkTargets);
        run("FTM engine restores complete sidecars and rolls back live state exactly", RestoreAndRollback);
        run("FTM engine captures and restores the three real FTM owners with archive-sized payloads", ThreeOwnerArchiveProfileRoundTrip);
        run("FTM rollback never overwrites unexpected files and retains failed steps for retry", RollbackPreservesUnexpectedFilesAndCanRetry);
    }

    private static string NewRoot(string name)
    {
        string path = Path.Combine(Path.GetTempPath(), "QuickSave-FtmEngine-" + name + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static string CreateModsTree(string root)
    {
        string mods = Path.Combine(root, "Mods");
        string ftm = Path.Combine(mods, "FarmTypeManager");
        string active = Path.Combine(mods, "Packs", "Active");
        string inactive = Path.Combine(mods, "Packs", "Inactive");
        foreach (string dir in new[] { ftm, active, inactive })
        {
            Directory.CreateDirectory(Path.Combine(dir, "data"));
        }
        File.WriteAllText(Path.Combine(ftm, "manifest.json"), "{\"UniqueID\":\"Esca.FarmTypeManager\"}");
        File.WriteAllText(Path.Combine(active, "manifest.json"), "{\"UniqueID\":\"tester.Active\",\"ContentPackFor\":{\"UniqueID\":\"Esca.FarmTypeManager\"}}");
        File.WriteAllText(Path.Combine(inactive, "manifest.json"), "{\"UniqueID\":\"tester.Inactive\",\"ContentPackFor\":{\"UniqueID\":\"Esca.FarmTypeManager\"}}");
        File.WriteAllText(Path.Combine(ftm, "data", SidecarName), "{\"old\":\"ftm\"}");
        File.WriteAllText(Path.Combine(active, "data", SidecarName), "{\"old\":\"active\"}");
        File.WriteAllText(Path.Combine(inactive, "data", SidecarName), "{\"stale\":true}");
        return mods;
    }

    private static RuntimeSource ActiveRuntime(bool includeActivePack = true)
    {
        var entries = new List<FarmDataStub>
        {
            new FarmDataStub { Pack = null },
        };
        if (includeActivePack)
        {
            entries.Add(new FarmDataStub
            {
                Pack = new PackStub { Manifest = new ManifestStub { UniqueID = "tester.Active" } }
            });
        }
        return new RuntimeSource(entries);
    }

    private static FtmIntegrationEngine NewEngine(RuntimeSource source) => new FtmIntegrationEngine(source);

    private static void RewriteAsFresh(string path, string content)
    {
        File.WriteAllText(path, content);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(2));
    }

    private static FtmCaptureResult Capture(FtmIntegrationEngine engine, string mods, bool rewriteActive)
    {
        FtmCaptureSession session = engine.BeginCapture(mods, SidecarName, true, true, false);
        if (!session.IsReady)
            return engine.CompleteCapture(session);

        if (rewriteActive)
        {
            RewriteAsFresh(Path.Combine(mods, "FarmTypeManager", "data", SidecarName), "{\"ftm\":\"new\"}");
            RewriteAsFresh(Path.Combine(mods, "Packs", "Active", "data", SidecarName), "{\"active\":\"new\"}");
        }
        return engine.CompleteCapture(session);
    }

    private static void AbsentFtmIsNoOp()
    {
        string root = NewRoot("absent-ftm");
        string mods = Path.Combine(root, "Mods");
        Directory.CreateDirectory(mods);
        var engine = NewEngine(new RuntimeSource(null));
        FtmCaptureSession session = engine.BeginCapture(mods, SidecarName, true, false, false);
        if (!session.IsReady) throw new Exception("absent FTM capture should be a no-op: " + session.Error);
        FtmCaptureResult capture = engine.CompleteCapture(session);
        if (!capture.IsComplete || capture.Sidecars == null || capture.Sidecars.Entries.Count != 0)
            throw new Exception("absent FTM capture should produce a complete empty sidecar set");

        string generation = Path.Combine(root, "generation");
        engine.WriteCapture(generation, capture);
        FtmRestoreResult restore = engine.PrepareRestore(
            generation, mods, Path.Combine(root, "quarantine"), SidecarName,
            Array.Empty<string>(), 0, true, false, false);
        if (!restore.IsComplete || restore.Transaction == null)
            throw new Exception("absent FTM restore preflight should be a successful empty transaction: " + restore.Reason);
        if (!engine.CompleteRestoreAfterDayStarted(restore))
            throw new Exception("absent FTM post-DayStarted validation should remain a successful no-op: " + restore.Reason);
    }

    private static void DuplicateOwnerUniqueIdsFailClosed()
    {
        string root = NewRoot("duplicate-owner-id");
        string mods = CreateModsTree(root);
        string duplicateManifest = Path.Combine(mods, "Packs", "Inactive", "manifest.json");
        File.WriteAllText(duplicateManifest,
            "{\"UniqueID\":\"tester.Active\",\"ContentPackFor\":{\"UniqueID\":\"Esca.FarmTypeManager\"}}");

        FtmCaptureSession session = NewEngine(ActiveRuntime()).BeginCapture(mods, SidecarName, true, true, false);
        if (session.IsReady || !session.Error.Contains("share UniqueID", StringComparison.Ordinal))
            throw new Exception("duplicate installed owner IDs must fail closed: " + session.Error);
    }

    private static void PostDayStartedResolutionFailureRollsBack()
    {
        string root = NewRoot("post-daystarted-resolution-failure");
        string mods = CreateModsTree(root);
        RuntimeSource source = ActiveRuntime();
        FtmIntegrationEngine engine = NewEngine(source);
        FtmCaptureSession session = engine.BeginCapture(mods, SidecarName, true, true, false);
        RewriteAsFresh(Path.Combine(mods, "FarmTypeManager", "data", SidecarName), "{\"ftm\":\"snapshot\"}");
        RewriteAsFresh(Path.Combine(mods, "Packs", "Active", "data", SidecarName), "{\"active\":\"snapshot\"}");
        FtmCaptureResult capture = engine.CompleteCapture(session);
        if (!capture.IsComplete || capture.Sidecars == null) throw new Exception("capture setup failed: " + capture.Reason);
        string generation = Path.Combine(root, "generation");
        engine.WriteCapture(generation, capture);

        string live = Path.Combine(mods, "FarmTypeManager", "data", SidecarName);
        File.WriteAllText(live, "{\"live\":\"before\"}");
        FtmRestoreResult restore = engine.PrepareRestore(
            generation, mods, Path.Combine(root, "quarantine"), SidecarName,
            capture.ActiveOwnerPaths, capture.ActiveOwnerPaths.Count, true, true, false);
        if (!restore.IsComplete || restore.Transaction == null)
            throw new Exception("restore preflight failed: " + restore.Reason);

        source.Fail = true;
        if (engine.CompleteRestoreAfterDayStarted(restore))
            throw new Exception("unreadable post-DayStarted FarmDataList must fail closed");
        if (restore.IsComplete || restore.Transaction != null)
            throw new Exception("failed post-DayStarted resolution must close the transaction");
        if (File.ReadAllText(live) != "{\"live\":\"before\"}")
            throw new Exception("post-DayStarted resolution failure did not rollback live sidecar bytes");
    }

    private static void CaptureFreshActiveOwners()
    {
        string root = NewRoot("capture");
        string mods = CreateModsTree(root);
        FtmIntegrationEngine engine = NewEngine(ActiveRuntime());
        FtmCaptureSession session = engine.BeginCapture(mods, SidecarName, true, true, false);
        if (!session.IsReady) throw new Exception("capture session rejected: " + session.Error);

        RewriteAsFresh(Path.Combine(mods, "FarmTypeManager", "data", SidecarName), "{\"ftm\":\"fresh\"}");
        RewriteAsFresh(Path.Combine(mods, "Packs", "Active", "data", SidecarName), "{\"active\":\"fresh\"}");

        FtmCaptureResult capture = engine.CompleteCapture(session);
        if (!capture.IsComplete) throw new Exception("capture rejected: " + capture.Reason);
        if (capture.Sidecars == null || capture.Sidecars.Entries.Count != 2)
            throw new Exception("expected exactly two freshly written active-owner sidecars");
        if (capture.ActiveOwnerPaths.Count != 2)
            throw new Exception("active FarmDataList owner count mismatch");
        if (capture.UnchangedOwners.Count != 1 || !capture.UnchangedOwners.Contains("Packs/Inactive"))
            throw new Exception("inactive installed owner was not identified as unchanged");

        string generation = Path.Combine(root, "generation");
        engine.WriteCapture(generation, capture);
        List<FtmManifestEntry> entries = FtmSidecarStore.ParseManifest(File.ReadAllBytes(Path.Combine(generation, FtmSidecarStore.ManifestRelPath)));
        if (entries.Count != 2)
            throw new Exception("generation manifest does not contain the two expected active-owner sidecars");
        if (!FtmSidecarStore.VerifyStoredPayloads(generation, entries, out string error))
            throw new Exception("generation sidecars failed verification: " + error);
    }

    private static void CaptureFailsClosed()
    {
        string root = NewRoot("capture-fail");
        string mods = CreateModsTree(root);
        FtmIntegrationEngine engine = NewEngine(ActiveRuntime());
        FtmCaptureSession session = engine.BeginCapture(mods, SidecarName, true, true, false);
        if (!session.IsReady) throw new Exception("setup capture session failed: " + session.Error);
        RewriteAsFresh(Path.Combine(mods, "FarmTypeManager", "data", SidecarName), "{\"ftm\":\"fresh\"}");
        FtmCaptureResult missing = engine.CompleteCapture(session);
        if (missing.IsComplete || !missing.Reason.Contains("missing=", StringComparison.Ordinal))
            throw new Exception("missing active pack sidecar must fail closed");

        FtmIntegrationEngine broken = NewEngine(new RuntimeSource(null, fail: true));
        FtmCaptureSession unresolved = broken.BeginCapture(mods, SidecarName, true, true, false);
        if (unresolved.IsReady || string.IsNullOrWhiteSpace(unresolved.Error))
            throw new Exception("unresolved FarmDataList must reject capture setup");
    }

    private static void RuntimeOwnerSetMustRemainStable()
    {
        string root = NewRoot("runtime-owner-change");
        string mods = CreateModsTree(root);
        RuntimeSource source = ActiveRuntime();
        FtmIntegrationEngine engine = NewEngine(source);
        FtmCaptureSession session = engine.BeginCapture(mods, SidecarName, true, true, false);
        if (!session.IsReady) throw new Exception("capture setup failed: " + session.Error);

        RewriteAsFresh(Path.Combine(mods, "FarmTypeManager", "data", SidecarName), "{\"ftm\":\"fresh\"}");
        RewriteAsFresh(Path.Combine(mods, "Packs", "Active", "data", SidecarName), "{\"active\":\"fresh\"}");
        source.Entries = new List<FarmDataStub> { new FarmDataStub { Pack = null } };

        FtmCaptureResult result = engine.CompleteCapture(session);
        if (result.IsComplete || !result.Reason.Contains("missing=", StringComparison.Ordinal))
            throw new Exception("FarmDataList changes during SavingEvent must fail closed");
    }

    private static void RestorePreflightIsReadOnly()
    {
        string root = NewRoot("restore-preflight");
        string mods = CreateModsTree(root);
        FtmIntegrationEngine captureEngine = NewEngine(ActiveRuntime());
        FtmCaptureSession session = captureEngine.BeginCapture(mods, SidecarName, true, true, false);
        RewriteAsFresh(Path.Combine(mods, "FarmTypeManager", "data", SidecarName), "{\"ftm\":\"snapshot\"}");
        RewriteAsFresh(Path.Combine(mods, "Packs", "Active", "data", SidecarName), "{\"active\":\"snapshot\"}");
        FtmCaptureResult capture = captureEngine.CompleteCapture(session);
        if (!capture.IsComplete || capture.Sidecars == null) throw new Exception("capture setup failed: " + capture.Reason);
        string generation = Path.Combine(root, "generation");
        captureEngine.WriteCapture(generation, capture);

        string live = Path.Combine(mods, "FarmTypeManager", "data", SidecarName);
        File.WriteAllText(live, "{\"live\":\"unchanged\"}");
        RuntimeSource changedRuntime = ActiveRuntime(includeActivePack: false);
        FtmIntegrationEngine restoreEngine = NewEngine(changedRuntime);
        FtmRestoreResult staged = restoreEngine.PrepareRestore(
            generation, mods, Path.Combine(root, "quarantine"), SidecarName,
            capture.ActiveOwnerPaths, capture.ActiveOwnerPaths.Count, true, true, false);
        if (!staged.IsComplete || staged.Transaction == null)
            throw new Exception("pre-load manifest preflight should stage restore without trusting stale FarmDataList: " + staged.Reason);
        if (File.ReadAllText(live) != "{\"ftm\":\"snapshot\"}")
            throw new Exception("staged restore did not write expected sidecar bytes");
        if (restoreEngine.CompleteRestoreAfterDayStarted(staged))
            throw new Exception("changed active owner set must reject after DayStarted");
        if (staged.IsComplete || staged.Transaction != null)
            throw new Exception("failed post-DayStarted validation must close and rollback transaction");
        if (File.ReadAllText(live) != "{\"live\":\"unchanged\"}")
            throw new Exception("post-DayStarted rejection did not restore the original live sidecar");
    }

    private static void CaptureRejectsSymlinkedOwnerAncestor()
    {
        string root = NewRoot("capture-symlink-owner-ancestor");
        string mods = CreateModsTree(root);
        string packs = Path.Combine(mods, "Packs");
        Directory.Delete(packs, recursive: true);

        string externalPacks = Path.Combine(root, "ExternalPacks");
        string active = Path.Combine(externalPacks, "Active");
        string inactive = Path.Combine(externalPacks, "Inactive");
        Directory.CreateDirectory(Path.Combine(active, "data"));
        Directory.CreateDirectory(Path.Combine(inactive, "data"));
        File.WriteAllText(Path.Combine(active, "manifest.json"),
            """{"UniqueID":"tester.Active","ContentPackFor":{"UniqueID":"Esca.FarmTypeManager"}}""");
        File.WriteAllText(Path.Combine(inactive, "manifest.json"),
            """{"UniqueID":"tester.Inactive","ContentPackFor":{"UniqueID":"Esca.FarmTypeManager"}}""");
        File.WriteAllText(Path.Combine(active, "data", SidecarName), """{"active":"outside"}""");
        Directory.CreateSymbolicLink(packs, externalPacks);

        FtmCaptureSession session = NewEngine(ActiveRuntime()).BeginCapture(mods, SidecarName, true, true, false);
        if (session.IsReady || string.IsNullOrWhiteSpace(session.Error))
            throw new Exception("capture must fail closed when an owner path crosses a symlinked ancestor");
        if (File.ReadAllText(Path.Combine(active, "data", SidecarName)) != """{"active":"outside"}""")
            throw new Exception("capture modified an external sidecar through a symlinked owner ancestor");
    }

    private static void RestoreRejectsSymlinkTargets()
    {
        string root = NewRoot("restore-symlink-target");
        string mods = CreateModsTree(root);
        FtmIntegrationEngine engine = NewEngine(ActiveRuntime());
        FtmCaptureSession session = engine.BeginCapture(mods, SidecarName, true, true, false);
        if (!session.IsReady) throw new Exception("capture setup failed: " + session.Error);
        RewriteAsFresh(Path.Combine(mods, "FarmTypeManager", "data", SidecarName), """{"ftm":"snapshot"}""");
        RewriteAsFresh(Path.Combine(mods, "Packs", "Active", "data", SidecarName), """{"active":"snapshot"}""");
        FtmCaptureResult capture = engine.CompleteCapture(session);
        if (!capture.IsComplete || capture.Sidecars == null) throw new Exception("capture setup failed: " + capture.Reason);
        string generation = Path.Combine(root, "generation");
        engine.WriteCapture(generation, capture);

        string live = Path.Combine(mods, "FarmTypeManager", "data", SidecarName);
        string external = Path.Combine(root, "outside.save");
        File.WriteAllText(external, """{"external":"unchanged"}""");
        File.Delete(live);
        File.CreateSymbolicLink(live, external);

        FtmRestoreResult restore = engine.PrepareRestore(
            generation, mods, Path.Combine(root, "quarantine"), SidecarName,
            capture.ActiveOwnerPaths, capture.ActiveOwnerPaths.Count, true, true, false);
        if (restore.IsComplete)
            throw new Exception("restore must reject a symlinked live sidecar target");
        if ((File.GetAttributes(live) & FileAttributes.ReparsePoint) == 0)
            throw new Exception("rejected restore changed or followed the original symlink");
        if (File.ReadAllText(external) != """{"external":"unchanged"}""")
            throw new Exception("rejected restore modified the symlink target outside the Mods tree");
    }

    private static string BuildJsonPayload(int byteLength, string marker)
    {
        const string prefix = "{\"data\":\"";
        const string suffix = "\"}";
        int padding = byteLength - System.Text.Encoding.UTF8.GetByteCount(prefix + marker + suffix);
        if (padding < 0) throw new ArgumentOutOfRangeException(nameof(byteLength));
        return prefix + marker + new string('x', padding) + suffix;
    }

    private static string CreateThreeOwnerModsTree(string root)
    {
        string mods = Path.Combine(root, "Mods");
        string ftm = Path.Combine(mods, "FarmTypeManager");
        string grandpas = Path.Combine(mods, "Grandpa's Farm", "[FTM] Grandpa's Farm");
        string sve = Path.Combine(mods, "Stardew Valley Expanded", "[FTM] Stardew Valley Expanded");
        string[] dataDirs = { Path.Combine(ftm, "data"), Path.Combine(grandpas, "data"), Path.Combine(sve, "data") };
        foreach (string dir in dataDirs) Directory.CreateDirectory(dir);

        File.WriteAllText(Path.Combine(ftm, "manifest.json"), "{\"UniqueID\":\"Esca.FarmTypeManager\"}");
        File.WriteAllText(Path.Combine(grandpas, "manifest.json"),
            "{\"UniqueID\":\"FlashShifter.GrandpasFarmFTM\",\"ContentPackFor\":{\"UniqueID\":\"Esca.FarmTypeManager\"}}");
        File.WriteAllText(Path.Combine(sve, "manifest.json"),
            "{\"UniqueID\":\"FlashShifter.SVE-FTM\",\"ContentPackFor\":{\"UniqueID\":\"Esca.FarmTypeManager\"}}");

        File.WriteAllText(Path.Combine(ftm, "data", SidecarName), BuildJsonPayload(115, "old-ftm"));
        File.WriteAllText(Path.Combine(grandpas, "data", SidecarName), BuildJsonPayload(6533, "old-grandpas"));
        File.WriteAllText(Path.Combine(sve, "data", SidecarName), BuildJsonPayload(645260, "old-sve"));
        return mods;
    }

    private static RuntimeSource ThreeOwnerRuntime()
    {
        return new RuntimeSource(new List<FarmDataStub>
        {
            new FarmDataStub { Pack = null },
            new FarmDataStub { Pack = new PackStub { Manifest = new ManifestStub { UniqueID = "FlashShifter.GrandpasFarmFTM" } } },
            new FarmDataStub { Pack = new PackStub { Manifest = new ManifestStub { UniqueID = "FlashShifter.SVE-FTM" } } },
        });
    }

    private static void ThreeOwnerArchiveProfileRoundTrip()
    {
        string root = NewRoot("three-owner-archive-profile");
        string mods = CreateThreeOwnerModsTree(root);
        FtmIntegrationEngine engine = NewEngine(ThreeOwnerRuntime());
        FtmCaptureSession session = engine.BeginCapture(mods, SidecarName, true, true, false);
        if (!session.IsReady) throw new Exception("three-owner capture setup failed: " + session.Error);
        if (session.ActiveOwnerPaths.Count != 3)
            throw new Exception("expected the FTM local owner plus Grandpa's Farm and SVE owners");

        string[] owners =
        {
            "FarmTypeManager",
            "Grandpa's Farm/[FTM] Grandpa's Farm",
            "Stardew Valley Expanded/[FTM] Stardew Valley Expanded",
        };
        int[] sizes = { 115, 6533, 645260 };
        string[] markers = { "captured-ftm", "captured-grandpas", "captured-sve" };
        for (int i = 0; i < owners.Length; i++)
        {
            string live = Path.Combine(mods, owners[i].Replace('/', Path.DirectorySeparatorChar), "data", SidecarName);
            RewriteAsFresh(live, BuildJsonPayload(sizes[i], markers[i]));
        }

        FtmCaptureResult capture = engine.CompleteCapture(session);
        if (!capture.IsComplete || capture.Sidecars == null)
            throw new Exception("three-owner capture rejected: " + capture.Reason);
        if (capture.Sidecars.Entries.Count != 3 || capture.ActiveOwnerPaths.Count != 3)
            throw new Exception("three-owner sidecar coverage was not exact");
        for (int i = 0; i < capture.Sidecars.Entries.Count; i++)
        {
            if (capture.Sidecars.Entries[i].Size != sizes[i])
                throw new Exception("archive-profile sidecar size mismatch for entry " + i);
        }

        string generation = Path.Combine(root, "generation");
        engine.WriteCapture(generation, capture);
        List<FtmManifestEntry> manifest = FtmSidecarStore.ParseManifest(
            File.ReadAllBytes(Path.Combine(generation, FtmSidecarStore.ManifestRelPath)));
        if (manifest.Count != 3)
            throw new Exception("three-owner generation manifest count mismatch: " + manifest.Count);
        if (!FtmSidecarStore.VerifyStoredPayloads(generation, manifest, out string error))
            throw new Exception("three-owner generation failed manifest/hash validation: " + error);

        string[] previousLive =
        {
            "{\"live\":\"before-ftm\"}",
            "{\"live\":\"before-grandpas\"}",
            "{\"live\":\"before-sve\"}",
        };
        for (int i = 0; i < owners.Length; i++)
        {
            string live = Path.Combine(mods, owners[i].Replace('/', Path.DirectorySeparatorChar), "data", SidecarName);
            File.WriteAllText(live, previousLive[i]);
        }

        FtmRestoreResult restore = engine.PrepareRestore(
            generation, mods, Path.Combine(root, "quarantine"), SidecarName,
            capture.ActiveOwnerPaths, 3, true, true, false);
        if (!restore.IsComplete || restore.Transaction == null)
            throw new Exception("three-owner restore failed: " + restore.Reason);
        if (!engine.CompleteRestoreAfterDayStarted(restore))
            throw new Exception("three-owner post-DayStarted validation failed: " + restore.Reason);

        for (int i = 0; i < owners.Length; i++)
        {
            string live = Path.Combine(mods, owners[i].Replace('/', Path.DirectorySeparatorChar), "data", SidecarName);
            string expected = BuildJsonPayload(sizes[i], markers[i]);
            if (File.ReadAllText(live) != expected)
                throw new Exception("three-owner restored payload mismatch for " + owners[i]);
        }

        if (!restore.Transaction.Rollback())
            throw new Exception("three-owner rollback did not complete");
        for (int i = 0; i < owners.Length; i++)
        {
            string live = Path.Combine(mods, owners[i].Replace('/', Path.DirectorySeparatorChar), "data", SidecarName);
            if (File.ReadAllText(live) != previousLive[i])
                throw new Exception("three-owner rollback did not restore exact prior bytes for " + owners[i]);
        }
    }

    private static void RollbackPreservesUnexpectedFilesAndCanRetry()
    {
        string root = NewRoot("rollback-conflict");
        string original = Path.Combine(root, "Mods", "FarmTypeManager", "data", SidecarName);
        string quarantined = Path.Combine(root, "quarantine", "ftm", "FarmTypeManager", "data", SidecarName);
        Directory.CreateDirectory(Path.GetDirectoryName(original)!);
        Directory.CreateDirectory(Path.GetDirectoryName(quarantined)!);
        File.WriteAllText(original, "{\"unexpected\":true}");
        File.WriteAllText(quarantined, "{\"stale\":true}");

        var transaction = new FtmRestoreTransaction();
        transaction.Quarantined.Add((original, quarantined));
        if (transaction.Rollback())
            throw new Exception("rollback must not claim success when an unexpected live file blocks restoration");
        if (File.ReadAllText(original) != "{\"unexpected\":true}"
            || File.ReadAllText(quarantined) != "{\"stale\":true}"
            || transaction.Quarantined.Count != 1)
            throw new Exception("rollback overwrote the unexpected file or discarded its retry record");

        File.Delete(original);
        if (!transaction.Rollback())
            throw new Exception("rollback retry did not restore the quarantined sidecar");
        if (File.ReadAllText(original) != "{\"stale\":true}" || File.Exists(quarantined)
            || transaction.Quarantined.Count != 0)
            throw new Exception("rollback retry did not finish the exact quarantine move");

        string blockedTarget = Path.Combine(root, "blocked-target");
        Directory.CreateDirectory(blockedTarget);
        var applied = new FtmRestoreTransaction();
        applied.Applied.Add((blockedTarget, System.Text.Encoding.UTF8.GetBytes("previous-bytes")));
        if (applied.Rollback() || applied.Applied.Count != 1)
            throw new Exception("failed applied-file rollback must retain its retry record");
        Directory.Delete(blockedTarget);
        if (!applied.Rollback() || File.ReadAllText(blockedTarget) != "previous-bytes")
            throw new Exception("applied-file rollback retry did not restore original bytes");
    }

    private static void RestoreAndRollback()
    {
        string root = NewRoot("restore-rollback");
        string mods = CreateModsTree(root);
        FtmIntegrationEngine engine = NewEngine(ActiveRuntime());
        FtmCaptureSession session = engine.BeginCapture(mods, SidecarName, true, true, false);
        RewriteAsFresh(Path.Combine(mods, "FarmTypeManager", "data", SidecarName), "{\"ftm\":\"snapshot\"}");
        RewriteAsFresh(Path.Combine(mods, "Packs", "Active", "data", SidecarName), "{\"active\":\"snapshot\"}");
        FtmCaptureResult capture = engine.CompleteCapture(session);
        if (!capture.IsComplete || capture.Sidecars == null) throw new Exception("capture setup failed: " + capture.Reason);
        string generation = Path.Combine(root, "generation");
        engine.WriteCapture(generation, capture);

        string ftmLive = Path.Combine(mods, "FarmTypeManager", "data", SidecarName);
        string activeLive = Path.Combine(mods, "Packs", "Active", "data", SidecarName);
        string inactiveLive = Path.Combine(mods, "Packs", "Inactive", "data", SidecarName);
        File.WriteAllText(ftmLive, "{\"ftm\":\"live\"}");
        File.WriteAllText(activeLive, "{\"active\":\"live\"}");
        File.WriteAllText(inactiveLive, "{\"inactive\":\"stale-live\"}");

        FtmRestoreResult restore = engine.PrepareRestore(
            generation, mods, Path.Combine(root, "quarantine"), SidecarName,
            capture.ActiveOwnerPaths, capture.ActiveOwnerPaths.Count, true, true, false);
        if (!restore.IsComplete || restore.Transaction == null)
            throw new Exception("restore failed: " + restore.Reason);
        if (!engine.CompleteRestoreAfterDayStarted(restore))
            throw new Exception("post-DayStarted owner validation failed: " + restore.Reason);
        if (File.ReadAllText(ftmLive) != "{\"ftm\":\"snapshot\"}"
            || File.ReadAllText(activeLive) != "{\"active\":\"snapshot\"}")
            throw new Exception("active FTM sidecars were not restored");
        if (File.Exists(inactiveLive))
            throw new Exception("inactive owner's stale sidecar was not quarantined");

        if (!restore.Transaction.Rollback())
            throw new Exception("FTM rollback reported failure");
        if (File.ReadAllText(ftmLive) != "{\"ftm\":\"live\"}"
            || File.ReadAllText(activeLive) != "{\"active\":\"live\"}"
            || File.ReadAllText(inactiveLive) != "{\"inactive\":\"stale-live\"}")
            throw new Exception("FTM rollback did not restore exact live state");
    }
}
