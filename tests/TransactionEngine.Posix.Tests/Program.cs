using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Runtime.InteropServices;
using QuickSave.Transaction;

if (args.Length == 3 && args[0] == "--crash-child")
{
    using var childStore = new AndroidPrivateTransactionStore(args[1]);
    int target = int.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture);
    var crashing = new BoundaryStore(childStore, target, crashProcess: true);
    _ = new TransactionEngine(crashing).Commit("farm_1", "tx3", Candidate("g3"));
    return; // a normal exit means the target boundary was not reached
}

string root = Path.Combine(Path.GetTempPath(), "quicksave-posix-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    TransactionCapabilities capabilities = PosixStorageCapabilityProbe.Probe(root);
    Console.WriteLine($"AtomicSameVolumeMoves={capabilities.AtomicSameVolumeMoves}");
    Console.WriteLine($"DurableFileWrites={capabilities.DurableFileWrites}");
    Console.WriteLine($"DurableDirectoryMetadata={capabilities.DurableDirectoryMetadata}");
    Console.WriteLine($"ExclusiveWriterLock={capabilities.ExclusiveWriterLock}");
    Console.WriteLine($"NoFollowPathResolution={capabilities.NoFollowPathResolution}");
    Check(capabilities.IsSufficient, "all required POSIX capabilities must be available");

    string inspectRoot = Path.Combine(root, "read-only-inspect");
    using (var inspectStore = new AndroidPrivateTransactionStore(inspectRoot))
    {
        TransactionStoreState missing = inspectStore.Inspect("missing_slot");
        Check(missing.Active is null && missing.Previous is null && missing.Staging is null &&
            missing.Retired is null && missing.Journal is null && !Directory.Exists(Path.Combine(inspectRoot, "missing_slot")),
            "Inspect on an absent slot must not create filesystem state");
        Console.WriteLine("PASS absent-slot inspection is read-only"); // No implicit slot creation.
    }

    string storeRoot = Path.Combine(root, "store");
    using (var store = new AndroidPrivateTransactionStore(storeRoot))
    {
        using (IDisposable? held = store.TryAcquireExclusiveLock("farm_1", "lock-holder"))
        {
            Check(held is not null, "first writer must acquire the slot lock");
            using var competingStore = new AndroidPrivateTransactionStore(storeRoot);
            IDisposable? competing = competingStore.TryAcquireExclusiveLock("farm_1", "lock-contender");
            Check(competing is null, "second writer must be rejected while the first lock is held");
        }

        var engine = new TransactionEngine(store);
        TransactionResult first = engine.Commit("farm_1", "tx1", Candidate("g1"));
        Check(first.Outcome == TransactionOutcome.Committed, "first physical commit: " + first.Error);

        TransactionResult second = engine.Commit("farm_1", "tx2", Candidate("g2"));
        Check(second.Outcome == TransactionOutcome.Committed, "second physical commit: " + second.Error);
        TransactionStoreState rotated = store.Inspect("farm_1");
        Check(rotated.Active?.GenerationId == "g2" && rotated.Previous?.GenerationId == "g1",
            "physical rotation must keep active=g2 and previous=g1");

        string damagedPayload = Path.Combine(storeRoot, "farm_1", "previous", "payload.bin");
        File.WriteAllText(damagedPayload, "tampered");
        TransactionResult third = engine.Commit("farm_1", "tx3", Candidate("g3"));
        Check(third.Outcome == TransactionOutcome.Committed, "commit after damaged previous: " + third.Error);
        TransactionStoreState final = store.Inspect("farm_1");
        Check(final.Active?.GenerationId == "g3" && final.Previous?.GenerationId == "g2",
            "damaged previous must be quarantined while valid active rotates");
        Check(final.Staging is null && final.Retired is null && final.Journal is null,
            "physical commit must leave no temporary generation or journal");
        Check(store.IsGenerationQuarantined("farm_1", "tx3", TransactionArea.Previous,
            "invalid-previous", "g1"), "damaged previous generation must remain in quarantine");
    }

    using (var reopened = new AndroidPrivateTransactionStore(storeRoot))
    {
        TransactionStoreState persisted = reopened.Inspect("farm_1");
        Check(persisted.Active?.GenerationId == "g3" && persisted.Previous?.GenerationId == "g2",
            "committed generations must survive store reconstruction");
    }

    int boundaries = CountPhysicalMutationBoundaries(Path.Combine(root, "boundary-count"));
    Check(boundaries >= 10, "physical transaction did not expose enough durable boundaries: " + boundaries);
    for (int boundary = 1; boundary <= boundaries; boundary++)
        RunRestartBoundary(Path.Combine(root, "restart-" + boundary), boundary);
    for (int boundary = 1; boundary <= boundaries; boundary++)
        RunProcessKillBoundary(Path.Combine(root, "process-kill-" + boundary), boundary);
    RunRetiredCleanupRestart(Path.Combine(root, "retired-partial"), boundaries, leaveEmptyDirectory: false);
    RunRetiredCleanupRestart(Path.Combine(root, "retired-empty"), boundaries, leaveEmptyDirectory: true);
    RunOrphanJournalTemporaryRecovery(Path.Combine(root, "orphan-journal-temp"));
    RunSymlinkPayloadQuarantine(Path.Combine(root, "symlink-payload"));
    RunFifoPayloadQuarantine(Path.Combine(root, "fifo-payload"));
    RunQuarantineRestoreDoesNotLeakDescriptors(Path.Combine(root, "quarantine-fd-leak"));
    // Symlink targets outside the store must remain untouched across quarantine.
    Console.WriteLine($"PASS physical restart matrix: {boundaries}/{boundaries}; OS process-kill matrix: {boundaries}/{boundaries}; retired cleanup and orphan journal recovery PASS");

    Console.WriteLine("PASS POSIX primitives, writer lock, physical commit, rotation, integrity rejection, quarantine, reopen and restart matrix");
}
catch (Exception ex)
{
    Console.Error.WriteLine("FAIL " + ex);
    Environment.ExitCode = 1;
}
finally
{
    try { Directory.Delete(root, recursive: true); } catch { }
}

static TransactionCandidate Candidate(string generationId)
{
    var files = new Dictionary<string, byte[]>(StringComparer.Ordinal)
    {
        ["payload.bin"] = Encoding.UTF8.GetBytes("payload-" + generationId),
        ["metadata/info.json"] = Encoding.UTF8.GetBytes("{\"generation\":\"" + generationId + "\"}")
    };
    string manifestHash = AndroidPrivateTransactionStore.ComputeManifestSha256(generationId, files);
    return new TransactionCandidate(generationId, manifestHash, files);
}

static void Check(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}


static int CountPhysicalMutationBoundaries(string storeRoot)
{
    using var store = new AndroidPrivateTransactionStore(storeRoot);
    var engine = new TransactionEngine(store);
    Check(engine.Commit("farm_1", "seed1", Candidate("g1")).Outcome == TransactionOutcome.Committed, "boundary seed g1");
    Check(engine.Commit("farm_1", "seed2", Candidate("g2")).Outcome == TransactionOutcome.Committed, "boundary seed g2");
    var counting = new BoundaryStore(store, interruptAt: null);
    TransactionResult result = new TransactionEngine(counting).Commit("farm_1", "tx3", Candidate("g3"));
    Check(result.Outcome == TransactionOutcome.Committed, "boundary counting commit: " + result.Error);
    return counting.MutationCount;
}

static void RunRestartBoundary(string storeRoot, int interruptAt)
{
    using (var store = new AndroidPrivateTransactionStore(storeRoot))
    {
        var engine = new TransactionEngine(store);
        Check(engine.Commit("farm_1", "seed1", Candidate("g1")).Outcome == TransactionOutcome.Committed, "restart seed g1");
        Check(engine.Commit("farm_1", "seed2", Candidate("g2")).Outcome == TransactionOutcome.Committed, "restart seed g2");
        var interrupting = new BoundaryStore(store, interruptAt);
        bool interrupted = false;
        try
        {
            _ = new TransactionEngine(interrupting).Commit("farm_1", "tx3", Candidate("g3"));
        }
        catch (OperationCanceledException)
        {
            interrupted = true;
        }
        Check(interrupted && interrupting.MutationCount == interruptAt,
            "expected interruption at durable boundary " + interruptAt);
    }

    using (var reopened = new AndroidPrivateTransactionStore(storeRoot))
    {
        var engine = new TransactionEngine(reopened);
        TransactionResult recovery = engine.Recover("farm_1", "restart-" + interruptAt);
        if (recovery.Outcome == TransactionOutcome.RecoveryRequired)
            recovery = engine.Recover("farm_1", "restart-retry-" + interruptAt);
        Check(recovery.Outcome is TransactionOutcome.Committed or TransactionOutcome.Recovered or
            TransactionOutcome.RolledBack or TransactionOutcome.Clean,
            "restart recovery failed at boundary " + interruptAt + ": " + recovery.Error);

        TransactionStoreState state = reopened.Inspect("farm_1");
        bool oldPair = state.Active?.GenerationId == "g2" && state.Previous?.GenerationId == "g1";
        bool newPair = state.Active?.GenerationId == "g3" && state.Previous?.GenerationId == "g2";
        Check(oldPair || newPair, "restart produced an ambiguous generation pair at boundary " + interruptAt);
        Check(state.Staging is null && state.Retired is null && state.Journal is null,
            "restart left pending transaction data at boundary " + interruptAt);
    }
}

static void RunRetiredCleanupRestart(string storeRoot, int totalBoundaries, bool leaveEmptyDirectory)
{
    int interruptAt = totalBoundaries - 2; // after COMMITTED journal is durable, before retired cleanup
    using (var store = new AndroidPrivateTransactionStore(storeRoot))
    {
        var engine = new TransactionEngine(store);
        Check(engine.Commit("farm_1", "seed1", Candidate("g1")).Outcome == TransactionOutcome.Committed, "retired seed g1");
        Check(engine.Commit("farm_1", "seed2", Candidate("g2")).Outcome == TransactionOutcome.Committed, "retired seed g2");
        var interrupting = new BoundaryStore(store, interruptAt);
        bool interrupted = false;
        try { _ = new TransactionEngine(interrupting).Commit("farm_1", "tx3", Candidate("g3")); }
        catch (OperationCanceledException) { interrupted = true; }
        Check(interrupted && interrupting.MutationCount == interruptAt, "retired cleanup interruption point");
    }

    string retiredPath = Path.Combine(storeRoot, "farm_1", "retired");
    Check(Directory.Exists(retiredPath), "retired directory must remain before cleanup recovery");
    if (leaveEmptyDirectory)
    {
        Directory.Delete(retiredPath, recursive: true);
        Directory.CreateDirectory(retiredPath);
    }
    else
    {
        File.Delete(Path.Combine(retiredPath, "payload.bin"));
    }

    using var reopened = new AndroidPrivateTransactionStore(storeRoot);
    TransactionResult recovery = new TransactionEngine(reopened).Recover("farm_1",
        leaveEmptyDirectory ? "empty-retired-retry" : "partial-retired-retry");
    Check(recovery.Outcome is TransactionOutcome.Committed or TransactionOutcome.Recovered or TransactionOutcome.Clean,
        "retired cleanup recovery: " + recovery.Error);
    TransactionStoreState state = reopened.Inspect("farm_1");
    Check(state.Active?.GenerationId == "g3" && state.Previous?.GenerationId == "g2" &&
        state.Retired is null && state.Journal is null && state.Staging is null,
        "retired cleanup must finish after partial or empty-directory interruption");
}

static void RunOrphanJournalTemporaryRecovery(string storeRoot)
{
    using var store = new AndroidPrivateTransactionStore(storeRoot);
    var engine = new TransactionEngine(store);
    Check(engine.Commit("farm_1", "seed1", Candidate("g1")).Outcome == TransactionOutcome.Committed, "journal temp seed g1");
    Check(engine.Commit("farm_1", "seed2", Candidate("g2")).Outcome == TransactionOutcome.Committed, "journal temp seed g2");
    string tempJournal = Path.Combine(storeRoot, "farm_1", ".journal-interrupted.tmp");
    File.WriteAllText(tempJournal, "{partial");
    TransactionResult recovery = engine.Recover("farm_1", "journal-temp-recovery");
    Check(recovery.Outcome == TransactionOutcome.RecoveryRequired,
        "orphan journal temp must be quarantined and block automatic writers");
    TransactionStoreState state = store.Inspect("farm_1");
    Check(state.Active?.GenerationId == "g2" && state.Previous?.GenerationId == "g1" &&
        state.HasQuarantinedJournal && !File.Exists(tempJournal),
        "orphan journal temp must be preserved in quarantine without changing generations");
}



static void RunSymlinkPayloadQuarantine(string storeRoot)
{
    string parent = Path.GetDirectoryName(storeRoot)!;
    Directory.CreateDirectory(parent);
    string sentinel = Path.Combine(parent, "outside-sentinel.txt");
    File.WriteAllText(sentinel, "must-not-be-read-or-modified");
    using var store = new AndroidPrivateTransactionStore(storeRoot);
    var engine = new TransactionEngine(store);
    Check(engine.Commit("farm_1", "seed1", Candidate("g1")).Outcome == TransactionOutcome.Committed,
        "symlink seed commit");

    string payload = Path.Combine(storeRoot, "farm_1", "active", "metadata", "info.json");
    File.Delete(payload);
    File.CreateSymbolicLink(payload, sentinel);

    TransactionResult next = engine.Commit("farm_1", "tx-symlink", Candidate("g2"));
    Check(next.Outcome == TransactionOutcome.Committed, "symlink generation must be quarantined, not followed: " + next.Error);
    Check(File.ReadAllText(sentinel) == "must-not-be-read-or-modified",
        "symlink target outside transaction root must remain unchanged");
    Check(File.Exists(payload) && new FileInfo(payload).LinkTarget is null,
        "new active payload must replace quarantined symlink generation");
    Check(store.IsGenerationQuarantined("farm_1", "tx-symlink", TransactionArea.Active,
        "invalid-active", "g1"), "generation containing a symlink must be preserved in quarantine");
    TransactionStoreState state = store.Inspect("farm_1");
    Check(state.Active?.GenerationId == "g2" && state.Previous is null,
        "symlink quarantine must not promote an untrusted generation to previous");
}

static void RunFifoPayloadQuarantine(string storeRoot)
{
    using var store = new AndroidPrivateTransactionStore(storeRoot);
    var engine = new TransactionEngine(store);
    Check(engine.Commit("farm_1", "seed1", Candidate("g1")).Outcome == TransactionOutcome.Committed,
        "FIFO seed commit");

    string payload = Path.Combine(storeRoot, "farm_1", "active", "payload.bin");
    File.Delete(payload);
    if (NativeTest.mkfifo(payload, 0x180) != 0)
        throw new IOException("Could not create FIFO regression fixture (errno=" +
            Marshal.GetLastPInvokeError().ToString(System.Globalization.CultureInfo.InvariantCulture) + ").");

    TransactionResult next = engine.Commit("farm_1", "tx-fifo", Candidate("g2"));
    Check(next.Outcome == TransactionOutcome.Committed,
        "FIFO generation must be quarantined without blocking: " + next.Error);
    Check(store.IsGenerationQuarantined("farm_1", "tx-fifo", TransactionArea.Active,
        "invalid-active", "g1"), "generation containing FIFO must be preserved in quarantine");
    TransactionStoreState state = store.Inspect("farm_1");
    Check(state.Active?.GenerationId == "g2" && state.Previous is null,
        "FIFO quarantine must not promote an untrusted generation to previous");
    Console.WriteLine("PASS FIFO payload rejected without blocking and quarantined");
}

static void RunQuarantineRestoreDoesNotLeakDescriptors(string storeRoot)
{
    using var store = new AndroidPrivateTransactionStore(storeRoot);
    var engine = new TransactionEngine(store);
    Check(engine.Commit("farm_1", "seed1", Candidate("g1")).Outcome == TransactionOutcome.Committed,
        "descriptor-leak seed commit");

    store.QuarantineGeneration("farm_1", TransactionArea.Active, "fd-cycle", "fd-cycle", "g1");
    int before = CountOpenFileDescriptors();
    const int cycles = 256;
    for (int i = 0; i < cycles; i++)
    {
        store.RestoreQuarantinedGeneration("farm_1", "fd-cycle", TransactionArea.Active,
            "fd-cycle", "g1");
        store.QuarantineGeneration("farm_1", TransactionArea.Active, "fd-cycle", "fd-cycle", "g1");
    }
    int after = CountOpenFileDescriptors();
    Check(after <= before + 1,
        "quarantine restore leaked file descriptors: before=" + before + ", after=" + after);
    Console.WriteLine("PASS quarantine restore closes occupied-area probe descriptors (" + cycles + " cycles)");
}

static int CountOpenFileDescriptors() =>
    Directory.EnumerateFileSystemEntries("/proc/self/fd").Count();

static void RunProcessKillBoundary(string storeRoot, int interruptAt)
{
    using (var store = new AndroidPrivateTransactionStore(storeRoot))
    {
        var engine = new TransactionEngine(store);
        Check(engine.Commit("farm_1", "seed1", Candidate("g1")).Outcome == TransactionOutcome.Committed, "process-kill seed g1");
        Check(engine.Commit("farm_1", "seed2", Candidate("g2")).Outcome == TransactionOutcome.Committed, "process-kill seed g2");
    }

    var start = new ProcessStartInfo("dotnet")
    {
        UseShellExecute = false,
        RedirectStandardOutput = true,
        RedirectStandardError = true
    };
    start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
    start.ArgumentList.Add("--crash-child");
    start.ArgumentList.Add(storeRoot);
    start.ArgumentList.Add(interruptAt.ToString(System.Globalization.CultureInfo.InvariantCulture));

    using Process child = Process.Start(start) ?? throw new InvalidOperationException("Could not start crash-test child process.");
    Task<string> stdout = child.StandardOutput.ReadToEndAsync();
    Task<string> stderr = child.StandardError.ReadToEndAsync();
    if (!child.WaitForExit(60000))
    {
        child.Kill(entireProcessTree: true);
        throw new TimeoutException("Crash-test child did not terminate at durable boundary " + interruptAt);
    }
    Task.WaitAll(stdout, stderr);
    Check(child.ExitCode != 0, "child process did not terminate at requested durable boundary " + interruptAt);

    using var reopened = new AndroidPrivateTransactionStore(storeRoot);
    TransactionResult recovery = new TransactionEngine(reopened).Recover("farm_1", "process-restart-" + interruptAt);
    if (recovery.Outcome == TransactionOutcome.RecoveryRequired)
        recovery = new TransactionEngine(reopened).Recover("farm_1", "process-restart-retry-" + interruptAt);
    Check(recovery.Outcome is TransactionOutcome.Committed or TransactionOutcome.Recovered or
        TransactionOutcome.RolledBack or TransactionOutcome.Clean,
        "process-kill recovery failed at boundary " + interruptAt + ": " + recovery.Error);

    TransactionStoreState state = reopened.Inspect("farm_1");
    bool oldPair = state.Active?.GenerationId == "g2" && state.Previous?.GenerationId == "g1";
    bool newPair = state.Active?.GenerationId == "g3" && state.Previous?.GenerationId == "g2";
    Check(oldPair || newPair, "process kill produced ambiguous generations at boundary " + interruptAt);
    Check(state.Staging is null && state.Retired is null && state.Journal is null,
        "process kill left pending transaction data at boundary " + interruptAt);
}

static class NativeTest
{
    [DllImport("libc", EntryPoint = "mkfifo", SetLastError = true)]
    internal static extern int mkfifo(string path, int mode);
}

sealed class BoundaryStore(ITransactionStore inner, int? interruptAt, bool crashProcess = false) : ITransactionStore
{
    public TransactionCapabilities Capabilities => inner.Capabilities;
    public int MutationCount { get; private set; }

    private void Hit()
    {
        MutationCount++;
        if (interruptAt == MutationCount)
        {
            if (crashProcess)
                Environment.FailFast("simulated OS process death after durable filesystem mutation");
            throw new OperationCanceledException("simulated process interruption after durable filesystem mutation");
        }
    }

    public IDisposable? TryAcquireExclusiveLock(string slot, string transactionId) =>
        inner.TryAcquireExclusiveLock(slot, transactionId);
    public TransactionStoreState Inspect(string slot) => inner.Inspect(slot);
    public void StageCandidate(string slot, string transactionId, TransactionCandidate candidate)
    {
        inner.StageCandidate(slot, transactionId, candidate);
        Hit();
    }
    public void WriteJournalDurable(TransactionJournal journal)
    {
        inner.WriteJournalDurable(journal);
        Hit();
    }
    public void DeleteJournalDurable(string slot, string transactionId)
    {
        inner.DeleteJournalDurable(slot, transactionId);
        Hit();
    }
    public void MoveGeneration(string slot, TransactionArea source, TransactionArea destination,
        string transactionId, string expectedGenerationId)
    {
        inner.MoveGeneration(slot, source, destination, transactionId, expectedGenerationId);
        Hit();
    }
    public void QuarantineGeneration(string slot, TransactionArea source, string transactionId,
        string reason, string expectedGenerationId)
    {
        inner.QuarantineGeneration(slot, source, transactionId, reason, expectedGenerationId);
        Hit();
    }
    public bool IsGenerationQuarantined(string slot, string transactionId, TransactionArea originalArea,
        string reason, string expectedGenerationId) =>
        inner.IsGenerationQuarantined(slot, transactionId, originalArea, reason, expectedGenerationId);
    public void RestoreQuarantinedGeneration(string slot, string transactionId, TransactionArea originalArea,
        string reason, string expectedGenerationId)
    {
        inner.RestoreQuarantinedGeneration(slot, transactionId, originalArea, reason, expectedGenerationId);
        Hit();
    }
    public void DeleteRetiredGeneration(string slot, string transactionId, string expectedGenerationId)
    {
        inner.DeleteRetiredGeneration(slot, transactionId, expectedGenerationId);
        Hit();
    }
    public void QuarantineUnreadableJournal(string slot, string recoveryId)
    {
        inner.QuarantineUnreadableJournal(slot, recoveryId);
        Hit();
    }
}



