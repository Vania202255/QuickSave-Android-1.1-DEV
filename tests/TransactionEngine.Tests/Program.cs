using QuickSave.Transaction;

var tests = new (string Name, Action Run)[]
{
    ("first commit creates only active", FirstCommit),
    ("rotation keeps exactly active and previous", RotateTwoGenerations),
    ("invalid active is quarantined and previous preserved", InvalidActive),
    ("invalid previous is quarantined", InvalidPrevious),
    ("preparing recovery quarantines staging without touching generations", PreparingRecovery),
    ("unreadable journal is quarantined and blocks writers", UnreadableJournal),
    ("orphan staging is quarantined and never promoted", OrphanStaging),
    ("commit failure rolls back exact original generations", FailureRollsBack),
    ("recovery is idempotent", RecoveryIdempotent),
    ("all mutation crash boundaries recover deterministically", CrashMatrix),
    ("insufficient storage durability is rejected before mutation", DurabilityGate),
    ("busy writer is rejected", BusyWriter),
    ("unsafe slot and candidate paths are rejected", UnsafeInput),
    ("duplicate active/previous identity is rejected", DuplicateGenerationIdentity),
    ("rollback preserves invalid original generations", RollbackRestoresInvalidEvidence)
};

int passed = 0;
foreach (var test in tests)
{
    try
    {
        test.Run();
        Console.WriteLine("PASS " + test.Name);
        passed++;
    }
    catch (Exception ex)
    {
        Console.WriteLine("FAIL " + test.Name + ": " + ex);
        Environment.ExitCode = 1;
    }
}
Console.WriteLine($"PASSED={passed}; FAILED={tests.Length - passed}");

static void FirstCommit()
{
    var store = new MemoryTransactionStore();
    var result = Engine(store).Commit("farm_1", "tx1", Candidate("g1"));
    Check(result.Outcome == TransactionOutcome.Committed && result.Committed, result.Error);
    var state = store.Inspect("farm_1");
    Check(Id(state.Active) == "g1" && state.Previous is null && state.Staging is null && state.Retired is null && state.Journal is null, "first commit layout");
}

static void RotateTwoGenerations()
{
    var store = WithTwoGenerations();
    var result = Engine(store).Commit("farm_1", "tx3", Candidate("g3"));
    Check(result.Outcome == TransactionOutcome.Committed, result.Error);
    var state = store.Inspect("farm_1");
    Check(Id(state.Active) == "g3", "active must be g3");
    Check(Id(state.Previous) == "g2", "previous must be g2");
    Check(state.Retired is null && state.Staging is null && state.Journal is null, "no extra live generation");
    Check(store.QuarantineCount == 0, "healthy superseded previous is retired, not quarantined");
}

static void InvalidActive()
{
    var store = WithTwoGenerations();
    store.Set("farm_1", TransactionArea.Active, Evidence("g2", valid: false));
    var result = Engine(store).Commit("farm_1", "tx3", Candidate("g3"));
    Check(result.Outcome == TransactionOutcome.Committed, result.Error);
    var state = store.Inspect("farm_1");
    Check(Id(state.Active) == "g3" && Id(state.Previous) == "g1", "previous valid generation must remain");
    Check(store.IsGenerationQuarantined("farm_1", "tx3", TransactionArea.Active, "invalid-active", "g2"), "damaged active preserved in quarantine");
}

static void InvalidPrevious()
{
    var store = WithTwoGenerations();
    store.Set("farm_1", TransactionArea.Previous, Evidence("g1", valid: false));
    var result = Engine(store).Commit("farm_1", "tx3", Candidate("g3"));
    Check(result.Outcome == TransactionOutcome.Committed, result.Error);
    var state = store.Inspect("farm_1");
    Check(Id(state.Active) == "g3" && Id(state.Previous) == "g2", "valid active rotates to previous");
    Check(store.IsGenerationQuarantined("farm_1", "tx3", TransactionArea.Previous, "invalid-previous", "g1"), "damaged previous preserved");
}

static void PreparingRecovery()
{
    var store = new MemoryTransactionStore();
    store.Set("farm_1", TransactionArea.Active, Evidence("g1"));
    store.Set("farm_1", TransactionArea.Previous, Evidence("g0"));
    store.Set("farm_1", TransactionArea.Staging, Evidence("candidate", valid: false));
    store.WriteJournalDurable(new TransactionJournal(
        1, "farm_1", "tx-prep", TransactionJournalPhase.Preparing,
        Evidence("g1"), Evidence("g0"), Evidence("candidate"), Array.Empty<TransactionStep>(), 0, null, 1));
    var result = Engine(store).Recover("farm_1", "recover1");
    Check(result.Outcome == TransactionOutcome.RolledBack, result.Error);
    var state = store.Inspect("farm_1");
    Check(Id(state.Active) == "g1" && Id(state.Previous) == "g0" && state.Staging is null && state.Journal is null, "PREPARING recovery");
    Check(store.IsGenerationQuarantined("farm_1", "tx-prep", TransactionArea.Staging, "orphan-staging", "candidate"), "staging quarantined");
}

static void UnreadableJournal()
{
    var store = WithTwoGenerations();
    store.SetUnreadableJournal("farm_1");
    var before = store.Inspect("farm_1");
    var result = Engine(store).Recover("farm_1", "recover-bad");
    var after = store.Inspect("farm_1");
    Check(result.Outcome == TransactionOutcome.RecoveryRequired, "must block");
    Check(after.HasQuarantinedJournal && Id(after.Active) == Id(before.Active) && Id(after.Previous) == Id(before.Previous), "journal quarantined; generations untouched");
    var refused = Engine(store).Commit("farm_1", "tx4", Candidate("g4"));
    Check(refused.Outcome == TransactionOutcome.RecoveryRequired, "quarantined journal blocks future writes");
}

static void OrphanStaging()
{
    var store = new MemoryTransactionStore();
    store.Set("farm_1", TransactionArea.Staging, Evidence("orphan", valid: false));
    var result = Engine(store).Recover("farm_1", "recover-orphan");
    var state = store.Inspect("farm_1");
    Check(result.Outcome == TransactionOutcome.Recovered && state.Staging is null, "orphan removed from staging");
    Check(store.IsGenerationQuarantined("farm_1", "recover-orphan", TransactionArea.Staging, "orphan-staging", "orphan"), "orphan preserved");
    Check(state.Active is null && state.Previous is null, "orphan never promoted");
}

static void FailureRollsBack()
{
    var store = WithTwoGenerations();
    store.ResetMutationCounter();
    store.FailAfterMutationNumber = 7;
    var result = Engine(store).Commit("farm_1", "tx3", Candidate("g3"));
    Check(result.Outcome == TransactionOutcome.RolledBack || result.Outcome == TransactionOutcome.RecoveryRequired, "failure must roll back or preserve a pending journal");
    store.FailAfterMutationNumber = null;
    if (result.Outcome == TransactionOutcome.RecoveryRequired)
    {
        var recovery = Engine(store).Recover("farm_1", "retry");
        Check(recovery.Outcome == TransactionOutcome.RolledBack, recovery.Error);
    }
    var state = store.Inspect("farm_1");
    Check(Id(state.Active) == "g2" && Id(state.Previous) == "g1", "rollback restores original active and previous");
    Check(state.Staging is null && state.Retired is null && state.Journal is null, "rollback cleanup");
}

static void RecoveryIdempotent()
{
    var store = WithTwoGenerations();
    store.ResetMutationCounter();
    store.CrashAfterMutationNumber = 6;
    try { _ = Engine(store).Commit("farm_1", "tx3", Candidate("g3")); }
    catch (OperationCanceledException) { }
    store.CrashAfterMutationNumber = null;
    var first = Engine(store).Recover("farm_1", "recover1");
    var second = Engine(store).Recover("farm_1", "recover2");
    Check(first.Outcome is TransactionOutcome.Committed or TransactionOutcome.Recovered or TransactionOutcome.Clean, first.Error);
    Check(second.Outcome == TransactionOutcome.Clean, second.Error);
    AssertStablePair(store, "g3", "g2");
}

static void CrashMatrix()
{
    int observed = 0;
    for (int crashPoint = 1; crashPoint <= 30; crashPoint++)
    {
        var store = WithTwoGenerations();
        store.ResetMutationCounter();
        store.CrashAfterMutationNumber = crashPoint;
        bool crashed = false;
        try { _ = Engine(store).Commit("farm_1", "tx3", Candidate("g3")); }
        catch (OperationCanceledException) { crashed = true; }
        store.CrashAfterMutationNumber = null;
        if (!crashed)
            break;
        observed++;
        var recovered = Engine(store).Recover("farm_1", "recover-" + crashPoint);
        if (recovered.Outcome == TransactionOutcome.RecoveryRequired)
            recovered = Engine(store).Recover("farm_1", "recover-retry-" + crashPoint);
        Check(recovered.Outcome is TransactionOutcome.Committed or TransactionOutcome.Recovered or TransactionOutcome.RolledBack or TransactionOutcome.Clean,
            "crash point " + crashPoint + ": " + recovered.Error);
        var state = store.Inspect("farm_1");
        Check(state.Journal is null && state.Staging is null && state.Retired is null, "crash point " + crashPoint + " left pending data");
        Check(Id(state.Active) == "g2" && Id(state.Previous) == "g1" ||
              Id(state.Active) == "g3" && Id(state.Previous) == "g2",
              "crash point " + crashPoint + " produced an invalid generation pair");
    }
    Check(observed >= 8, "crash matrix did not reach enough mutation boundaries: " + observed);
}

static void DurabilityGate()
{
    var store = new MemoryTransactionStore
    {
        Capabilities = new TransactionCapabilities(true, true, false, true, true)
    };
    var result = Engine(store).Commit("farm_1", "tx1", Candidate("g1"));
    Check(result.Outcome == TransactionOutcome.Rejected && store.MutationCount == 0, "weak storage rejected without mutation");
}

static void BusyWriter()
{
    var store = new MemoryTransactionStore();
    store.HoldLock("farm_1");
    var result = Engine(store).Commit("farm_1", "tx1", Candidate("g1"));
    Check(result.Outcome == TransactionOutcome.Busy && store.MutationCount == 0, "busy slot not mutated");
}

static void UnsafeInput()
{
    var store = new MemoryTransactionStore();
    Check(Engine(store).Commit("../farm", "tx1", Candidate("g1")).Outcome == TransactionOutcome.Rejected, "unsafe slot");
    var unsafeCandidate = Candidate("g1", "../escape");
    Check(Engine(store).Commit("farm_1", "tx1", unsafeCandidate).Outcome == TransactionOutcome.Rejected, "unsafe payload path");
    Check(store.MutationCount == 0, "invalid inputs must not mutate");
}

static void DuplicateGenerationIdentity()
{
    var store = WithTwoGenerations();
    var state = store.Inspect("farm_1");
    store.Set("farm_1", TransactionArea.Previous, state.Active);
    store.ResetMutationCounter();
    var result = Engine(store).Commit("farm_1", "tx3", Candidate("g3"));
    Check(result.Outcome == TransactionOutcome.RecoveryRequired && store.MutationCount == 0,
        "duplicate generation identity must block without mutation");
}

static void RollbackRestoresInvalidEvidence()
{
    var store = WithTwoGenerations();
    var invalidActive = Evidence("g2", valid: false);
    var invalidPrevious = Evidence("g1", valid: false);
    store.Set("farm_1", TransactionArea.Active, invalidActive);
    store.Set("farm_1", TransactionArea.Previous, invalidPrevious);
    store.ResetMutationCounter();
    store.FailAfterMutationNumber = 6;
    var result = Engine(store).Commit("farm_1", "tx3", Candidate("g3"));
    store.FailAfterMutationNumber = null;
    if (result.Outcome == TransactionOutcome.RecoveryRequired)
        result = Engine(store).Recover("farm_1", "rollback-invalid");
    Check(result.Outcome == TransactionOutcome.RolledBack, result.Error);
    var state = store.Inspect("farm_1");
    Check(Same(state.Active, invalidActive) && Same(state.Previous, invalidPrevious), "invalid original evidence restored exactly");
}

static void AssertStablePair(MemoryTransactionStore store, string active, string previous)
{
    var state = store.Inspect("farm_1");
    Check(Id(state.Active) == active && Id(state.Previous) == previous, "unexpected stable pair");
    Check(state.Staging is null && state.Retired is null && state.Journal is null, "unexpected pending state");
}

static MemoryTransactionStore WithTwoGenerations()
{
    var store = new MemoryTransactionStore();
    Check(Engine(store).Commit("farm_1", "tx1", Candidate("g1")).Outcome == TransactionOutcome.Committed, "seed g1");
    Check(Engine(store).Commit("farm_1", "tx2", Candidate("g2")).Outcome == TransactionOutcome.Committed, "seed g2");
    return store;
}

static TransactionEngine Engine(MemoryTransactionStore store) => new(store);

static TransactionCandidate Candidate(string id, string path = "payload.bin") =>
    new(id, Hash(id), new Dictionary<string, byte[]> { [path] = System.Text.Encoding.UTF8.GetBytes(id) });

static GenerationEvidence Evidence(string id, bool valid = true) => TestEvidence.Create(id, valid);

static string Hash(string value) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
static string Id(GenerationEvidence? evidence) => evidence?.GenerationId ?? string.Empty;
static bool Same(GenerationEvidence? a, GenerationEvidence? b) => a is null ? b is null : b is not null && a.GenerationId == b.GenerationId && a.ManifestSha256 == b.ManifestSha256 && a.IsSealed == b.IsSealed && a.IsValid == b.IsValid;
static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

sealed class MemoryTransactionStore : ITransactionStore
{
    private sealed class Slot
    {
        public GenerationEvidence? Active;
        public GenerationEvidence? Previous;
        public GenerationEvidence? Staging;
        public GenerationEvidence? Retired;
        public TransactionJournal? Journal;
        public bool JournalUnreadable;
        public bool HasQuarantinedJournal;
    }

    private readonly Dictionary<string, Slot> slots = new(StringComparer.Ordinal);
    private readonly HashSet<string> quarantine = new(StringComparer.Ordinal);
    private readonly HashSet<string> locks = new(StringComparer.Ordinal);
    private int mutations;

    public TransactionCapabilities Capabilities { get; set; } = new(true, true, true, true, true);
    public int? CrashAfterMutationNumber { get; set; }
    public int? FailAfterMutationNumber { get; set; }
    public int MutationCount => this.mutations;
    public int QuarantineCount => this.quarantine.Count;

    public IDisposable? TryAcquireExclusiveLock(string slot, string transactionId)
    {
        if (!this.locks.Add(slot))
            return null;
        return new LockLease(() => this.locks.Remove(slot));
    }

    public TransactionStoreState Inspect(string slot)
    {
        Slot s = this.Get(slot);
        return new TransactionStoreState(Clone(s.Active), Clone(s.Previous), Clone(s.Staging), Clone(s.Retired),
            s.Journal is null ? null : CloneJournal(s.Journal), s.JournalUnreadable, s.HasQuarantinedJournal);
    }

    public void StageCandidate(string slot, string transactionId, TransactionCandidate candidate)
    {
        Slot s = this.Get(slot);
        if (s.Staging is not null)
            throw new IOException("staging already exists");
        s.Staging = TestEvidence.Create(candidate.GenerationId);
        this.Tick();
    }

    public void WriteJournalDurable(TransactionJournal journal)
    {
        this.Get(journal.Slot).Journal = CloneJournal(journal);
        this.Get(journal.Slot).JournalUnreadable = false;
        this.Tick();
    }

    public void DeleteJournalDurable(string slot, string transactionId)
    {
        this.Get(slot).Journal = null;
        this.Tick();
    }

    public void MoveGeneration(string slot, TransactionArea source, TransactionArea destination, string transactionId, string expectedGenerationId)
    {
        Slot s = this.Get(slot);
        if (Get(s, source) is not { } item || item.GenerationId != expectedGenerationId || Get(s, destination) is not null)
            throw new IOException("move precondition failed");
        Set(s, destination, item);
        Set(s, source, null);
        this.Tick();
    }

    public void QuarantineGeneration(string slot, TransactionArea source, string transactionId, string reason, string expectedGenerationId)
    {
        Slot s = this.Get(slot);
        if (Get(s, source) is not { } item || item.GenerationId != expectedGenerationId)
            throw new IOException("quarantine precondition failed");
        string key = QKey(slot, transactionId, source, reason, expectedGenerationId);
        this.quarantine.Add(key);
        Set(s, source, null);
        this.Tick();
    }

    public bool IsGenerationQuarantined(string slot, string transactionId, TransactionArea originalArea, string reason, string expectedGenerationId) =>
        this.quarantine.Contains(QKey(slot, transactionId, originalArea, reason, expectedGenerationId));

    public void RestoreQuarantinedGeneration(string slot, string transactionId, TransactionArea originalArea, string reason, string expectedGenerationId)
    {
        Slot s = this.Get(slot);
        string key = QKey(slot, transactionId, originalArea, reason, expectedGenerationId);
        if (!this.quarantine.Contains(key) || Get(s, originalArea) is not null)
            throw new IOException("restore quarantine precondition failed");
        Set(s, originalArea, TestEvidence.Create(expectedGenerationId, valid: false));
        this.quarantine.Remove(key);
        this.Tick();
    }

    public void QuarantineUnreadableJournal(string slot, string recoveryId)
    {
        Slot s = this.Get(slot);
        s.Journal = null;
        s.JournalUnreadable = false;
        s.HasQuarantinedJournal = true;
        this.Tick();
    }

    public void DeleteRetiredGeneration(string slot, string transactionId, string expectedGenerationId)
    {
        Slot s = this.Get(slot);
        if (s.Retired is not null && s.Retired.GenerationId != expectedGenerationId)
            throw new IOException("retired identity mismatch");
        s.Retired = null;
        this.Tick();
    }

    public void Set(string slot, TransactionArea area, GenerationEvidence? value) => Set(this.Get(slot), area, Clone(value));
    public void SetUnreadableJournal(string slot) { this.Get(slot).JournalUnreadable = true; }
    public void HoldLock(string slot) => this.locks.Add(slot);
    public void ResetMutationCounter() => this.mutations = 0;

    private Slot Get(string slot)
    {
        if (!this.slots.TryGetValue(slot, out Slot? s))
            this.slots[slot] = s = new Slot();
        return s;
    }

    private void Tick()
    {
        this.mutations++;
        if (this.CrashAfterMutationNumber == this.mutations)
        {
            this.CrashAfterMutationNumber = null;
            throw new OperationCanceledException("simulated process interruption after durable mutation");
        }
        if (this.FailAfterMutationNumber == this.mutations)
        {
            this.FailAfterMutationNumber = null;
            throw new IOException("simulated I/O failure after durable mutation");
        }
    }

    private static GenerationEvidence? Get(Slot s, TransactionArea area) => area switch
    {
        TransactionArea.Active => s.Active,
        TransactionArea.Previous => s.Previous,
        TransactionArea.Staging => s.Staging,
        TransactionArea.Retired => s.Retired,
        _ => null
    };

    private static void Set(Slot s, TransactionArea area, GenerationEvidence? value)
    {
        switch (area)
        {
            case TransactionArea.Active: s.Active = value; break;
            case TransactionArea.Previous: s.Previous = value; break;
            case TransactionArea.Staging: s.Staging = value; break;
            case TransactionArea.Retired: s.Retired = value; break;
            default: throw new ArgumentOutOfRangeException(nameof(area));
        }
    }

    private static string QKey(string slot, string tx, TransactionArea area, string reason, string id) =>
        string.Join("|", slot, tx, area, reason, id);

    private static GenerationEvidence? Clone(GenerationEvidence? e) => e is null ? null : e with { };
    private static TransactionJournal CloneJournal(TransactionJournal j) => j with
    {
        InitialActive = Clone(j.InitialActive),
        InitialPrevious = Clone(j.InitialPrevious),
        Candidate = Clone(j.Candidate)!,
        Steps = j.Steps.ToArray()
    };

    private sealed class LockLease(Action release) : IDisposable
    {
        private Action? releaseAction = release;
        public void Dispose() => Interlocked.Exchange(ref this.releaseAction, null)?.Invoke();
    }
}

static class TestEvidence
{
    public static GenerationEvidence Create(string id, bool valid = true)
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(id);
        string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
        return new GenerationEvidence(id, hash, true, valid, valid ? string.Empty : "fixture damaged");
    }
}
