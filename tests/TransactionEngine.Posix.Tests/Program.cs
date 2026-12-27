using System.Security.Cryptography;
using System.Text;
using QuickSave.Transaction;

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

    Console.WriteLine("PASS POSIX primitives, writer lock, physical commit, rotation, integrity rejection, quarantine and reopen");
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
