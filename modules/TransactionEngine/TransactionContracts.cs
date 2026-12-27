namespace QuickSave.Transaction;

public static class TransactionContract
{
    public const string ModuleId = "transaction";
    public const int CurrentSchema = 1;
    public const int MaxSlotLength = 160;
    public const int MaxTransactionIdLength = 96;
    public const int MaxGenerationIdLength = 128;
    public const int MaxCandidateFiles = 4096;
    public const int MaxRelativePathLength = 512;
    public const int MaxSteps = 8;
}

public enum TransactionArea
{
    Active,
    Previous,
    Staging,
    Retired
}

public enum TransactionJournalPhase
{
    Preparing,
    Committing,
    RollingBack,
    Committed
}

public enum TransactionStepKind
{
    Move,
    Quarantine,
    RestoreQuarantine
}

public enum TransactionOutcome
{
    Committed,
    Rejected,
    RolledBack,
    RecoveryRequired,
    Busy,
    Clean,
    Recovered
}

public sealed record TransactionCapabilities(
    bool AtomicSameVolumeMoves,
    bool DurableFileWrites,
    bool DurableDirectoryMetadata,
    bool ExclusiveWriterLock,
    bool NoFollowPathResolution)
{
    public bool IsSufficient =>
        AtomicSameVolumeMoves &&
        DurableFileWrites &&
        DurableDirectoryMetadata &&
        ExclusiveWriterLock &&
        NoFollowPathResolution;
}

public sealed record GenerationEvidence(
    string GenerationId,
    string ManifestSha256,
    bool IsSealed,
    bool IsValid,
    string Error = "");

public sealed record TransactionCandidate(
    string GenerationId,
    string ManifestSha256,
    IReadOnlyDictionary<string, byte[]> Files);

public sealed record TransactionStep(
    int Sequence,
    TransactionStepKind Kind,
    TransactionArea Source,
    TransactionArea? Destination,
    string ExpectedGenerationId,
    string Reason);

public sealed record TransactionJournal(
    int SchemaVersion,
    string Slot,
    string TransactionId,
    TransactionJournalPhase Phase,
    GenerationEvidence? InitialActive,
    GenerationEvidence? InitialPrevious,
    GenerationEvidence Candidate,
    IReadOnlyList<TransactionStep> Steps,
    int CompletedStepCount,
    int? PendingStepIndex,
    long Revision);

public sealed record TransactionStoreState(
    GenerationEvidence? Active,
    GenerationEvidence? Previous,
    GenerationEvidence? Staging,
    GenerationEvidence? Retired,
    TransactionJournal? Journal,
    bool JournalUnreadable,
    bool HasQuarantinedJournal);

public sealed record TransactionResult(
    TransactionOutcome Outcome,
    bool Committed,
    string Error,
    IReadOnlyList<string> Findings);

/// <summary>
/// Storage boundary for the transaction kernel. Implementations must keep all areas on one
/// filesystem, write and flush payload/journal files, sync directory metadata, reject symlinks,
/// and provide an exclusive per-slot writer lock. StageCandidate must write the seal last.
/// </summary>
public interface ITransactionStore
{
    TransactionCapabilities Capabilities { get; }

    IDisposable? TryAcquireExclusiveLock(string slot, string transactionId);

    /// <summary>
    /// Returns evidence for every existing generation directory, including damaged/unreadable
    /// directories (IsValid=false). A null area value means that directory is definitely absent.
    /// If the backend cannot establish presence or identity safely, it must throw and block work.
    /// </summary>
    TransactionStoreState Inspect(string slot);

    void StageCandidate(string slot, string transactionId, TransactionCandidate candidate);

    void WriteJournalDurable(TransactionJournal journal);

    void DeleteJournalDurable(string slot, string transactionId);

    void MoveGeneration(
        string slot,
        TransactionArea source,
        TransactionArea destination,
        string transactionId,
        string expectedGenerationId);

    void QuarantineGeneration(
        string slot,
        TransactionArea source,
        string transactionId,
        string reason,
        string expectedGenerationId);

    bool IsGenerationQuarantined(
        string slot,
        string transactionId,
        TransactionArea originalArea,
        string reason,
        string expectedGenerationId);

    void RestoreQuarantinedGeneration(
        string slot,
        string transactionId,
        TransactionArea originalArea,
        string reason,
        string expectedGenerationId);

    void DeleteRetiredGeneration(string slot, string transactionId, string expectedGenerationId);

    void QuarantineUnreadableJournal(string slot, string recoveryId);
}
