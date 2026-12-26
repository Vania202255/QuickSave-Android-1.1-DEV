using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace QuickSave.Core;

/// <summary>
/// FTM subsystem coordinator. This class is deliberately independent of QuickSaveCore,
/// ModEntry, SaveService, SMAPI events and Stardew Valley runtime objects.
/// The host supplies only the observed FarmDataList source and calls the explicit
/// begin/complete boundaries around FTM's own QuickSave API events.
/// </summary>
internal sealed class FtmIntegrationEngine
{
    private readonly IFtmRuntimeOwnerSource runtimeOwnerSource;

    public FtmIntegrationEngine(IFtmRuntimeOwnerSource runtimeOwnerSource)
    {
        this.runtimeOwnerSource = runtimeOwnerSource ?? throw new ArgumentNullException(nameof(runtimeOwnerSource));
    }

    public FtmCaptureSession BeginCapture(
        string modsRoot,
        string expectedFileName,
        bool enabled,
        bool ftmRuntimeLoaded,
        bool diagnostics)
    {
        var session = new FtmCaptureSession
        {
            ModsRoot = modsRoot ?? string.Empty,
            ExpectedFileName = expectedFileName ?? string.Empty,
            Enabled = enabled,
            RuntimeLoaded = ftmRuntimeLoaded,
            Diagnostics = diagnostics,
        };

        try
        {
            if (string.IsNullOrWhiteSpace(modsRoot) || !Directory.Exists(modsRoot))
                throw new InvalidOperationException("Mods root is unavailable; FTM capture cannot establish owner coverage.");
            if (string.IsNullOrWhiteSpace(expectedFileName)
                || !FtmSidecarStore.IsValidSidecarFileName(expectedFileName))
                throw new InvalidDataException("Expected FTM current-save sidecar filename is invalid.");

            session.InstalledOwnerPaths.AddRange(FtmSidecarStore.FindFtmOwners(modsRoot, diagnostics));
            if (!enabled)
            {
                if (session.InstalledOwnerPaths.Count > 0 || ftmRuntimeLoaded)
                    throw new InvalidOperationException("FTM state is present while FTM sidecar snapshots are disabled.");
                session.IsReady = true;
                return session;
            }

            if (!ftmRuntimeLoaded)
            {
                if (session.InstalledOwnerPaths.Count > 0)
                    throw new InvalidOperationException("FTM owner manifests exist, but Farm Type Manager is not loaded.");
                session.IsReady = true;
                return session;
            }

            if (session.InstalledOwnerPaths.Count == 0)
                throw new InvalidOperationException("Farm Type Manager is loaded, but no FTM owner manifests were discovered.");

            FtmRuntimeOwnerResolution runtime = FtmRuntimeOwnerResolver.Resolve(
                modsRoot, session.InstalledOwnerPaths, this.runtimeOwnerSource, diagnostics);
            if (!runtime.IsResolved)
                throw new InvalidOperationException("FTM active owners could not be resolved: " + runtime.Error);
            if (runtime.ActiveOwnerPaths.Count == 0)
                throw new InvalidOperationException("FTM FarmDataList contains no active owners; refusing an unverifiable capture.");

            session.ActiveOwnerPaths.AddRange(runtime.ActiveOwnerPaths);
            session.Baseline = FtmSidecarStore.CaptureBaseline(
                modsRoot, session.InstalledOwnerPaths, expectedFileName, diagnostics);
            session.IsReady = true;
        }
        catch (Exception ex)
        {
            session.Error = ex.GetType().Name + ": " + ex.Message;
            session.IsReady = false;
        }

        return session;
    }

    public FtmCaptureResult CompleteCapture(FtmCaptureSession session)
    {
        if (session == null) throw new ArgumentNullException(nameof(session));
        var result = new FtmCaptureResult();
        if (!session.IsReady)
        {
            result.Reason = string.IsNullOrWhiteSpace(session.Error)
                ? "FTM capture session was not initialized."
                : session.Error;
            return result;
        }

        if (!session.Enabled || !session.RuntimeLoaded)
        {
            result.IsComplete = true;
            result.Sidecars = new FtmSidecarSet();
            return result;
        }

        try
        {
            FtmSidecarSet captured = FtmSidecarStore.CaptureLive(
                session.ModsRoot,
                session.InstalledOwnerPaths,
                session.ExpectedFileName,
                session.Baseline,
                session.Diagnostics);
            FtmRuntimeOwnerResolution runtime = FtmRuntimeOwnerResolver.Resolve(
                session.ModsRoot, session.InstalledOwnerPaths, this.runtimeOwnerSource, session.Diagnostics);
            if (!runtime.IsResolved)
                throw new InvalidOperationException("FTM active owners became unresolved after SavingEvent: " + runtime.Error);
            FtmRuntimeOwnerCoverageAssessment coverage =
                FtmRuntimeOwnerCoverage.Assess(runtime, captured.Entries.Select(entry => entry.Owner));
            result.Sidecars = captured;
            result.ActiveOwnerPaths.AddRange(runtime.ActiveOwnerPaths);
            result.MissingOwners.AddRange(captured.MissingOwners);
            result.UnchangedOwners.AddRange(captured.UnchangedOwners);
            result.IsComplete = coverage.IsComplete && captured.Entries.Count > 0;
            result.Reason = result.IsComplete
                ? string.Empty
                : coverage.IsComplete
                    ? "FTM runtime is loaded, but no fresh current-save sidecar was captured."
                    : coverage.Reason;
        }
        catch (Exception ex)
        {
            result.Reason = ex.GetType().Name + ": " + ex.Message;
        }

        return result;
    }

    public void WriteCapture(string generationDir, FtmCaptureResult capture)
    {
        if (capture == null) throw new ArgumentNullException(nameof(capture));
        if (!capture.IsComplete || capture.Sidecars == null)
            throw new InvalidOperationException("Incomplete FTM capture cannot be written: " + capture.Reason);
        FtmSidecarStore.WriteToGeneration(generationDir, capture.Sidecars, false);
    }

    public FtmRestoreResult PrepareRestore(
        string generationDir,
        string modsRoot,
        string quarantineDir,
        string expectedFileName,
        IReadOnlyList<string> savedOwnerPaths,
        int savedOwnerCount,
        bool enabled,
        bool ftmRuntimeLoaded,
        bool diagnostics)
    {
        var result = new FtmRestoreResult();
        FtmRestoreTransaction? transaction = null;
        try
        {
            if (savedOwnerPaths == null) throw new ArgumentNullException(nameof(savedOwnerPaths));
            if (savedOwnerCount < 0) throw new ArgumentOutOfRangeException(nameof(savedOwnerCount));
            if (string.IsNullOrWhiteSpace(expectedFileName)
                || !FtmSidecarStore.IsValidSidecarFileName(expectedFileName))
                throw new InvalidDataException("Expected FTM current-save sidecar filename is invalid.");

            List<string> currentOwners = string.IsNullOrWhiteSpace(modsRoot) || !Directory.Exists(modsRoot)
                ? new List<string>()
                : FtmSidecarStore.FindFtmOwners(modsRoot, diagnostics);

            string manifestPath = FileOps.ResolveUnder(generationDir, FtmSidecarStore.ManifestRelPath);
            List<FtmManifestEntry> entries = File.Exists(manifestPath)
                ? FtmSidecarStore.ParseManifest(File.ReadAllBytes(manifestPath))
                : new List<FtmManifestEntry>();
            List<FtmManifestEntry> currentSaveEntries = entries
                .Where(entry => string.Equals(entry.FileName, expectedFileName, StringComparison.Ordinal))
                .ToList();

            string[] manifestOwners = currentSaveEntries.Select(entry => entry.Owner)
                .OrderBy(owner => owner, StringComparer.Ordinal).ToArray();
            string[] summaryOwners = savedOwnerPaths.OrderBy(owner => owner, StringComparer.Ordinal).ToArray();
            if (manifestOwners.Distinct(StringComparer.Ordinal).Count() != manifestOwners.Length)
                throw new InvalidDataException("FTM manifest contains duplicate current-save owner entries.");
            if (!manifestOwners.SequenceEqual(summaryOwners, StringComparer.Ordinal)
                || summaryOwners.Length != savedOwnerCount)
                throw new InvalidDataException("FTM saved owner summary does not match the sidecar manifest owner set.");

            IReadOnlyList<string> activeOwners = Array.Empty<string>();
            bool activeOwnersResolved = !ftmRuntimeLoaded;
            if (ftmRuntimeLoaded)
            {
                if (string.IsNullOrWhiteSpace(modsRoot) || !Directory.Exists(modsRoot))
                    throw new InvalidOperationException("Mods root is unavailable while FTM runtime is loaded.");
                FtmRuntimeOwnerResolution runtime = FtmRuntimeOwnerResolver.Resolve(
                    modsRoot, currentOwners, this.runtimeOwnerSource, diagnostics);
                activeOwnersResolved = runtime.IsResolved;
                if (runtime.IsResolved)
                    activeOwners = runtime.ActiveOwnerPaths;
            }

            FtmStateAssessment preflight = FtmStateVerifier.Assess(
                enabled,
                !string.IsNullOrWhiteSpace(modsRoot) && Directory.Exists(modsRoot),
                summaryOwners,
                savedOwnerCount,
                currentSaveEntries.Count,
                currentOwners,
                currentSaveEntries.Count,
                0,
                ftmRuntimeLoaded,
                activeOwners,
                activeOwnersResolved,
                true);
            if (!preflight.IsComplete)
                throw new InvalidOperationException("FTM restore preflight rejected: " + preflight.Reason);

            ValidateRestoreTargets(modsRoot, currentOwners, currentSaveEntries);
            transaction = FtmSidecarStore.PrepareRestore(
                generationDir, modsRoot, quarantineDir, currentOwners, expectedFileName, diagnostics);
            VerifyRestoredLiveSidecars(modsRoot, currentSaveEntries);

            FtmStateAssessment postflight = FtmStateVerifier.Assess(
                enabled,
                !string.IsNullOrWhiteSpace(modsRoot) && Directory.Exists(modsRoot),
                summaryOwners,
                savedOwnerCount,
                transaction.ExpectedCount,
                currentOwners,
                transaction.RestoredCount,
                transaction.Skipped.Count,
                ftmRuntimeLoaded,
                activeOwners,
                activeOwnersResolved,
                true);
            if (!postflight.IsComplete)
            {
                bool rolledBack = transaction.Rollback();
                transaction = null;
                throw new InvalidOperationException("FTM restore post-validation rejected"
                    + (rolledBack ? "; live sidecars were rolled back. " : "; rollback was incomplete. ")
                    + postflight.Reason);
            }

            result.Transaction = transaction;
            result.IsComplete = true;
            result.RestoredCount = transaction.RestoredCount;
            result.ExpectedCount = transaction.ExpectedCount;
            return result;
        }
        catch (Exception ex)
        {
            if (transaction != null)
                transaction.Rollback();
            result.Reason = ex.GetType().Name + ": " + ex.Message;
            return result;
        }
    }

    private static void ValidateRestoreTargets(
        string modsRoot,
        IReadOnlyList<string> currentOwners,
        IReadOnlyList<FtmManifestEntry> savedEntries)
    {
        string root = Path.GetFullPath(modsRoot);
        foreach (string owner in currentOwners.Concat(savedEntries.Select(entry => entry.Owner)).Distinct(StringComparer.Ordinal))
        {
            if (!FtmSidecarStore.IsValidOwner(owner))
                throw new InvalidDataException("Unsafe FTM owner path during restore preflight: " + owner);
            string ownerDir = FtmSidecarStore.ResolveOwnerDir(root, owner);
            if (Directory.Exists(ownerDir)
                && (File.GetAttributes(ownerDir) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("FTM owner directory is a symlink/reparse point: " + owner);
            string dataDir = Path.Combine(ownerDir, "data");
            if (Directory.Exists(dataDir)
                && (File.GetAttributes(dataDir) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("FTM data directory is a symlink/reparse point: " + owner);
        }

        foreach (FtmManifestEntry entry in savedEntries)
        {
            string ownerDir = FtmSidecarStore.ResolveOwnerDir(root, entry.Owner);
            string target = Path.Combine(ownerDir, "data", entry.FileName);
            if (File.Exists(target)
                && (File.GetAttributes(target) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("FTM live sidecar is a symlink/reparse point: " + entry.Owner + "/" + entry.FileName);
        }
    }

    private static void VerifyRestoredLiveSidecars(
        string modsRoot,
        IReadOnlyList<FtmManifestEntry> expectedEntries)
    {
        foreach (FtmManifestEntry entry in expectedEntries)
        {
            string ownerDir = FtmSidecarStore.ResolveOwnerDir(modsRoot, entry.Owner);
            string target = Path.Combine(ownerDir, "data", entry.FileName);
            if (!File.Exists(target))
                throw new InvalidDataException("Restored FTM sidecar is missing: " + entry.Owner + "/" + entry.FileName);
            if ((File.GetAttributes(target) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Restored FTM sidecar became a symlink/reparse point: " + entry.Owner + "/" + entry.FileName);

            FileStamp stamp = Hashing.StampFile(target);
            if (stamp.Size != entry.Size || !string.Equals(stamp.Sha256, entry.Sha256, StringComparison.Ordinal))
                throw new InvalidDataException("Restored FTM sidecar failed live size/SHA-256 verification: " + entry.Owner + "/" + entry.FileName);
        }
    }
}

internal sealed class FtmCaptureSession
{
    internal string ModsRoot { get; set; } = string.Empty;
    internal string ExpectedFileName { get; set; } = string.Empty;
    internal bool Enabled { get; set; }
    internal bool RuntimeLoaded { get; set; }
    internal bool Diagnostics { get; set; }
    internal bool IsReady { get; set; }
    internal string Error { get; set; } = string.Empty;
    internal FtmSidecarBaseline? Baseline { get; set; }
    internal List<string> InstalledOwnerPaths { get; } = new List<string>();
    internal List<string> ActiveOwnerPaths { get; } = new List<string>();
}

internal sealed class FtmCaptureResult
{
    public bool IsComplete { get; internal set; }
    public string Reason { get; internal set; } = string.Empty;
    public FtmSidecarSet? Sidecars { get; internal set; }
    public List<string> ActiveOwnerPaths { get; } = new List<string>();
    public List<string> MissingOwners { get; } = new List<string>();
    public List<string> UnchangedOwners { get; } = new List<string>();
}

internal sealed class FtmRestoreResult
{
    public bool IsComplete { get; internal set; }
    public string Reason { get; internal set; } = string.Empty;
    public int ExpectedCount { get; internal set; }
    public int RestoredCount { get; internal set; }
    public FtmRestoreTransaction? Transaction { get; internal set; }
}
