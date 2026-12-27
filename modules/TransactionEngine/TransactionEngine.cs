namespace QuickSave.Transaction;

/// <summary>
/// Coordinates a single-slot transaction over exactly two committed locations: active and
/// previous. Staging and retired are temporary transaction-owned locations; quarantine is
/// forensic storage and is never considered loadable.
/// </summary>
public sealed class TransactionEngine
{
    private const string InvalidActiveReason = "invalid-active";
    private const string InvalidPreviousReason = "invalid-previous";
    private const string CandidateRollbackReason = "candidate-rollback";
    private const string OrphanStagingReason = "orphan-staging";
    private const string OrphanRetiredReason = "orphan-retired";

    private readonly ITransactionStore store;

    public TransactionEngine(ITransactionStore store)
    {
        this.store = store ?? throw new ArgumentNullException(nameof(store));
    }

    public TransactionResult Commit(string slot, string transactionId, TransactionCandidate candidate)
    {
        if (!ValidateSlot(slot) || !ValidateId(transactionId, TransactionContract.MaxTransactionIdLength))
            return Result(TransactionOutcome.Rejected, false, "invalid slot or transaction identifier");
        if (!this.store.Capabilities.IsSufficient)
            return Result(TransactionOutcome.Rejected, false, "storage backend does not prove atomic same-volume moves, durable file and directory writes, exclusive locking, and no-follow path resolution");
        if (candidate is null)
            return Result(TransactionOutcome.Rejected, false, "candidate is missing");
        TransactionCandidate stableCandidate;
        try { stableCandidate = Clone(candidate); }
        catch (Exception ex) { return Result(TransactionOutcome.Rejected, false, "candidate could not be copied safely: " + ex.Message); }
        if (!ValidateCandidate(stableCandidate, out string candidateError))
            return Result(TransactionOutcome.Rejected, false, candidateError);

        using IDisposable? lease = this.store.TryAcquireExclusiveLock(slot, transactionId);
        if (lease is null)
            return Result(TransactionOutcome.Busy, false, "another writer owns this slot");

        TransactionResult recovery;
        try
        {
            recovery = this.RecoverCore(slot, "pre-" + transactionId);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Result(TransactionOutcome.RecoveryRequired, false, "pre-commit recovery failed: " + ex.Message);
        }

        if (recovery.Outcome == TransactionOutcome.RecoveryRequired || recovery.Outcome == TransactionOutcome.Busy)
            return Result(TransactionOutcome.RecoveryRequired, false, "slot is not safe for a new transaction: " + recovery.Error);

        TransactionStoreState initial;
        try
        {
            initial = this.store.Inspect(slot);
            if (initial.JournalUnreadable || initial.Journal is not null || initial.HasQuarantinedJournal)
                return Result(TransactionOutcome.RecoveryRequired, false, "journal state requires manual review");
            if (initial.Staging is not null)
            {
                this.QuarantineExpected(slot, transactionId, TransactionArea.Staging, OrphanStagingReason, initial.Staging);
                initial = this.store.Inspect(slot);
            }
            if (initial.Retired is not null)
            {
                this.QuarantineExpected(slot, transactionId, TransactionArea.Retired, OrphanRetiredReason, initial.Retired);
                initial = this.store.Inspect(slot);
            }
            if (initial.Staging is not null || initial.Retired is not null)
                return Result(TransactionOutcome.RecoveryRequired, false, "orphan transaction data could not be quarantined");
            if (initial.Active is not null && initial.Previous is not null &&
                initial.Active.GenerationId == initial.Previous.GenerationId)
                return Result(TransactionOutcome.RecoveryRequired, false, "active and previous contain a duplicate generation identity");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Result(TransactionOutcome.RecoveryRequired, false, "cannot inspect or isolate stale transaction data: " + ex.Message);
        }

        var expectedCandidate = new GenerationEvidence(stableCandidate.GenerationId, stableCandidate.ManifestSha256, true, true);
        var preparing = new TransactionJournal(
            TransactionContract.CurrentSchema,
            slot,
            transactionId,
            TransactionJournalPhase.Preparing,
            Clone(initial.Active),
            Clone(initial.Previous),
            expectedCandidate,
            Array.Empty<TransactionStep>(),
            0,
            null,
            0);

        try
        {
            this.Persist(preparing);
            this.store.StageCandidate(slot, transactionId, stableCandidate);
            TransactionStoreState stagedState = this.store.Inspect(slot);
            if (!Matches(stagedState.Staging, expectedCandidate, requireValid: true))
                throw new InvalidOperationException("staged generation is missing, unsealed, invalid, or does not match the requested identity");
            if (!SameEvidence(stagedState.Active, initial.Active) || !SameEvidence(stagedState.Previous, initial.Previous))
                throw new InvalidOperationException("active or previous changed while staging; refusing to commit");

            IReadOnlyList<TransactionStep> steps = BuildCommitSteps(initial, expectedCandidate);
            var committing = preparing with
            {
                Phase = TransactionJournalPhase.Committing,
                Steps = steps,
                CompletedStepCount = 0,
                PendingStepIndex = null
            };
            this.Persist(committing);

            try
            {
                committing = this.ApplySteps(committing);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception commitError)
            {
                TransactionStoreState afterFailure = this.store.Inspect(slot);
                if (this.IsCommittedState(afterFailure, committing))
                {
                    return this.FinalizeCommitted(committing);
                }

                TransactionResult rollback = this.BeginOrResumeRollback(committing);
                if (rollback.Outcome == TransactionOutcome.RolledBack)
                    return Result(TransactionOutcome.RolledBack, false, "commit failed and the original generations were restored: " + commitError.Message);
                return Result(TransactionOutcome.RecoveryRequired, false, "commit failed (" + commitError.Message + "); rollback remains pending: " + rollback.Error);
            }

            return this.FinalizeCommitted(committing);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            TransactionStoreState state;
            try { state = this.store.Inspect(slot); }
            catch { return Result(TransactionOutcome.RecoveryRequired, false, "transaction failed and storage state cannot be inspected: " + ex.Message); }

            if (state.Journal is not null && state.Journal.Phase == TransactionJournalPhase.Preparing)
            {
                try
                {
                    TransactionResult cleanup = this.CleanupPreparing(state.Journal);
                    if (cleanup.Outcome == TransactionOutcome.RolledBack)
                        return Result(TransactionOutcome.Rejected, false, "candidate staging failed before commit: " + ex.Message);
                    return Result(TransactionOutcome.RecoveryRequired, false, "candidate staging failed; cleanup is pending: " + cleanup.Error);
                }
                catch (Exception cleanupError)
                {
                    return Result(TransactionOutcome.RecoveryRequired, false, "candidate staging failed (" + ex.Message + "); cleanup failed: " + cleanupError.Message);
                }
            }

            return Result(TransactionOutcome.RecoveryRequired, false, "transaction failed after journal state changed; recovery is required: " + ex.Message);
        }
    }

    public TransactionResult Recover(string slot, string recoveryId)
    {
        if (!ValidateSlot(slot) || !ValidateId(recoveryId, TransactionContract.MaxTransactionIdLength))
            return Result(TransactionOutcome.Rejected, false, "invalid slot or recovery identifier");
        if (!this.store.Capabilities.IsSufficient)
            return Result(TransactionOutcome.Rejected, false, "storage backend lacks required durability and locking guarantees");

        using IDisposable? lease = this.store.TryAcquireExclusiveLock(slot, recoveryId);
        if (lease is null)
            return Result(TransactionOutcome.Busy, false, "another writer owns this slot");

        try
        {
            return this.RecoverCore(slot, recoveryId);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Result(TransactionOutcome.RecoveryRequired, false, "recovery stopped without discarding evidence: " + ex.Message);
        }
    }

    private TransactionResult RecoverCore(string slot, string recoveryId)
    {
        TransactionStoreState state = this.store.Inspect(slot);
        if (state.JournalUnreadable)
        {
            this.store.QuarantineUnreadableJournal(slot, recoveryId);
            return Result(TransactionOutcome.RecoveryRequired, false, "unreadable journal was preserved in quarantine; active and previous were not changed");
        }
        if (state.HasQuarantinedJournal)
            return Result(TransactionOutcome.RecoveryRequired, false, "a quarantined journal exists; automatic writes are blocked pending review");

        if (state.Journal is null)
        {
            bool changed = false;
            if (state.Staging is not null)
            {
                this.QuarantineExpected(slot, recoveryId, TransactionArea.Staging, OrphanStagingReason, state.Staging);
                changed = true;
            }
            if (state.Retired is not null)
            {
                this.QuarantineExpected(slot, recoveryId, TransactionArea.Retired, OrphanRetiredReason, state.Retired);
                changed = true;
            }
            TransactionStoreState after = this.store.Inspect(slot);
            if (after.Staging is not null || after.Retired is not null)
                return Result(TransactionOutcome.RecoveryRequired, false, "orphan transaction data remains after quarantine");
            return Result(changed ? TransactionOutcome.Recovered : TransactionOutcome.Clean, false, changed ? "orphan staging/retired data quarantined" : "no pending transaction");
        }

        TransactionJournal journal = state.Journal;
        if (!ValidateJournal(journal, slot, out string journalError))
        {
            this.store.QuarantineUnreadableJournal(slot, recoveryId);
            return Result(TransactionOutcome.RecoveryRequired, false, "invalid journal quarantined; active and previous were not changed: " + journalError);
        }

        return journal.Phase switch
        {
            TransactionJournalPhase.Preparing => this.CleanupPreparing(journal),
            TransactionJournalPhase.Committing => this.ResumeCommit(journal),
            TransactionJournalPhase.RollingBack => this.ResumeRollback(journal),
            TransactionJournalPhase.Committed => this.ResumeFinalization(journal),
            _ => Result(TransactionOutcome.RecoveryRequired, false, "unknown transaction journal phase")
        };
    }

    private TransactionResult CleanupPreparing(TransactionJournal journal)
    {
        TransactionStoreState state = this.store.Inspect(journal.Slot);
        if (!SameEvidence(state.Active, journal.InitialActive) || !SameEvidence(state.Previous, journal.InitialPrevious))
            return Result(TransactionOutcome.RecoveryRequired, false, "PREPARING journal found unexpected active/previous mutation; evidence retained");
        if (state.Staging is not null)
            this.QuarantineExpected(journal.Slot, journal.TransactionId, TransactionArea.Staging, OrphanStagingReason, state.Staging);
        TransactionStoreState after = this.store.Inspect(journal.Slot);
        if (after.Staging is not null || !SameEvidence(after.Active, journal.InitialActive) || !SameEvidence(after.Previous, journal.InitialPrevious))
            return Result(TransactionOutcome.RecoveryRequired, false, "PREPARING cleanup did not restore the original layout");
        this.store.DeleteJournalDurable(journal.Slot, journal.TransactionId);
        return Result(TransactionOutcome.RolledBack, false, "uncommitted staging quarantined; active/previous unchanged");
    }

    private TransactionResult ResumeCommit(TransactionJournal journal)
    {
        TransactionStoreState state = this.store.Inspect(journal.Slot);
        if (this.IsCommittedState(state, journal))
            return this.FinalizeCommitted(journal);

        if (!Matches(state.Staging, journal.Candidate, requireValid: true))
            return this.BeginOrResumeRollback(journal);

        try
        {
            TransactionJournal completed = this.ApplySteps(journal);
            return this.FinalizeCommitted(completed);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            TransactionResult rollback = this.BeginOrResumeRollback(journal);
            return rollback.Outcome == TransactionOutcome.RolledBack
                ? Result(TransactionOutcome.Recovered, false, "interrupted commit rolled back after recovery could not finish: " + ex.Message)
                : Result(TransactionOutcome.RecoveryRequired, false, "roll-forward failed (" + ex.Message + "); rollback pending: " + rollback.Error);
        }
    }

    private TransactionJournal ApplySteps(TransactionJournal journal)
    {
        for (int index = journal.CompletedStepCount; index < journal.Steps.Count; index++)
        {
            TransactionStep step = journal.Steps[index];
            journal = this.Persist(journal with { PendingStepIndex = index });
            this.ApplyStepIdempotently(journal.Slot, journal.TransactionId, step);
            this.VerifyStepApplied(journal.Slot, journal.TransactionId, step);
            journal = this.Persist(journal with
            {
                CompletedStepCount = index + 1,
                PendingStepIndex = null
            });
        }
        return journal;
    }

    private void ApplyStepIdempotently(string slot, string transactionId, TransactionStep step)
    {
        TransactionStoreState state = this.store.Inspect(slot);
        GenerationEvidence? source = GetArea(state, step.Source);
        if (step.Kind == TransactionStepKind.Move)
        {
            if (step.Destination is null)
                throw new InvalidOperationException("move step has no destination");
            GenerationEvidence? destination = GetArea(state, step.Destination.Value);
            if (Matches(destination, step.ExpectedGenerationId) && source is null)
                return;
            if (!Matches(source, step.ExpectedGenerationId) || destination is not null)
                throw new InvalidOperationException("move step source/destination does not match journal intent");
            this.store.MoveGeneration(slot, step.Source, step.Destination.Value, transactionId, step.ExpectedGenerationId);
            return;
        }

        if (step.Kind == TransactionStepKind.Quarantine)
        {
            if (source is null && this.store.IsGenerationQuarantined(slot, transactionId, step.Source, step.Reason, step.ExpectedGenerationId))
                return;
            if (!Matches(source, step.ExpectedGenerationId))
                throw new InvalidOperationException("quarantine step source does not match journal intent");
            this.store.QuarantineGeneration(slot, step.Source, transactionId, step.Reason, step.ExpectedGenerationId);
            return;
        }

        if (step.Kind == TransactionStepKind.RestoreQuarantine)
        {
            if (Matches(source, step.ExpectedGenerationId))
                return;
            if (source is not null || !this.store.IsGenerationQuarantined(slot, transactionId, step.Source, step.Reason, step.ExpectedGenerationId))
                throw new InvalidOperationException("restore-quarantine evidence is missing or destination is occupied");
            this.store.RestoreQuarantinedGeneration(slot, transactionId, step.Source, step.Reason, step.ExpectedGenerationId);
            return;
        }

        throw new InvalidOperationException("unknown transaction step kind");
    }

    private void VerifyStepApplied(string slot, string transactionId, TransactionStep step)
    {
        TransactionStoreState state = this.store.Inspect(slot);
        GenerationEvidence? source = GetArea(state, step.Source);
        if (step.Kind == TransactionStepKind.Move)
        {
            if (step.Destination is null || source is not null || !Matches(GetArea(state, step.Destination.Value), step.ExpectedGenerationId))
                throw new IOException("atomic move did not produce the expected layout");
        }
        else if (step.Kind == TransactionStepKind.Quarantine)
        {
            if (source is not null || !this.store.IsGenerationQuarantined(slot, transactionId, step.Source, step.Reason, step.ExpectedGenerationId))
                throw new IOException("quarantine operation did not preserve the expected generation");
        }
        else if (step.Kind == TransactionStepKind.RestoreQuarantine)
        {
            if (!Matches(source, step.ExpectedGenerationId) || this.store.IsGenerationQuarantined(slot, transactionId, step.Source, step.Reason, step.ExpectedGenerationId))
                throw new IOException("quarantine restoration did not return the expected generation");
        }
    }

    private TransactionResult ResumeFinalization(TransactionJournal journal)
    {
        TransactionStoreState state = this.store.Inspect(journal.Slot);
        if (!this.IsCommittedState(state, journal))
            return Result(TransactionOutcome.RecoveryRequired, false, "COMMITTED journal does not match the verified active/previous layout");
        return this.FinalizeCommitted(journal);
    }

    private TransactionResult FinalizeCommitted(TransactionJournal journal)
    {
        TransactionStoreState state = this.store.Inspect(journal.Slot);
        if (!this.IsCommittedState(state, journal))
            return Result(TransactionOutcome.RecoveryRequired, false, "candidate is not verified in active or previous does not match the commit plan");

        TransactionJournal sealedJournal = journal.Phase == TransactionJournalPhase.Committed
            ? journal
            : this.Persist(journal with { Phase = TransactionJournalPhase.Committed, PendingStepIndex = null, CompletedStepCount = journal.Steps.Count });

        state = this.store.Inspect(sealedJournal.Slot);
        if (state.Retired is not null)
        {
            GenerationEvidence? expectedRetired = sealedJournal.InitialPrevious;
            bool exactValidRetired = Matches(state.Retired, expectedRetired, requireValid: true);
            bool sameRetiredIdentity = expectedRetired is not null &&
                state.Retired.GenerationId == expectedRetired.GenerationId &&
                state.Retired.ManifestSha256 == expectedRetired.ManifestSha256;
            bool emptyCleanupRemainder = expectedRetired is not null &&
                state.Retired.GenerationId == "empty-retired";
            if (!exactValidRetired && !sameRetiredIdentity && !emptyCleanupRemainder)
                return Result(TransactionOutcome.RecoveryRequired, true, "retired generation does not match the recorded previous identity; journal retained");
            // COMMITTED is durable and active/previous are verified. Retired cleanup is
            // idempotent; allow resuming a partially deleted retired directory by its sealed
            // manifest identity, or removing the empty directory left after seal unlink.
            this.store.DeleteRetiredGeneration(sealedJournal.Slot, sealedJournal.TransactionId, expectedRetired?.GenerationId ?? state.Retired.GenerationId);
        }

        state = this.store.Inspect(sealedJournal.Slot);
        if (state.Retired is not null || !this.IsCommittedState(state, sealedJournal))
            return Result(TransactionOutcome.RecoveryRequired, true, "commit is sealed but cleanup verification is pending");
        this.store.DeleteJournalDurable(sealedJournal.Slot, sealedJournal.TransactionId);
        return Result(TransactionOutcome.Committed, true, "new active generation verified; previous generation preserved; transaction journal sealed and removed");
    }

    private TransactionResult BeginOrResumeRollback(TransactionJournal journal)
    {
        try
        {
            if (journal.Phase != TransactionJournalPhase.RollingBack)
            {
                IReadOnlyList<TransactionStep> rollbackSteps = BuildRollbackSteps(this.store.Inspect(journal.Slot), journal);
                journal = this.Persist(journal with
                {
                    Phase = TransactionJournalPhase.RollingBack,
                    Steps = rollbackSteps,
                    CompletedStepCount = 0,
                    PendingStepIndex = null
                });
            }

            return this.ResumeRollback(journal);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Result(TransactionOutcome.RecoveryRequired, false, "cannot prepare rollback without ambiguity: " + ex.Message);
        }
    }

    private TransactionResult ResumeRollback(TransactionJournal journal)
    {
        try
        {
            journal = this.ApplySteps(journal);
            TransactionStoreState state = this.store.Inspect(journal.Slot);
            if (!SameEvidence(state.Active, journal.InitialActive) ||
                !SameEvidence(state.Previous, journal.InitialPrevious) ||
                state.Staging is not null ||
                state.Retired is not null)
                return Result(TransactionOutcome.RecoveryRequired, false, "rollback steps completed but original generation layout is not exact");

            this.store.DeleteJournalDurable(journal.Slot, journal.TransactionId);
            return Result(TransactionOutcome.RolledBack, false, "original active/previous layout restored and verified");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Result(TransactionOutcome.RecoveryRequired, false, "rollback remains pending: " + ex.Message);
        }
    }

    private static IReadOnlyList<TransactionStep> BuildCommitSteps(TransactionStoreState initial, GenerationEvidence candidate)
    {
        var steps = new List<TransactionStep>();
        int sequence = 0;
        if (initial.Previous is not null && !IsUsable(initial.Previous))
            steps.Add(QuarantineStep(sequence++, TransactionArea.Previous, InvalidPreviousReason, initial.Previous.GenerationId));

        if (initial.Active is not null && !IsUsable(initial.Active))
            steps.Add(QuarantineStep(sequence++, TransactionArea.Active, InvalidActiveReason, initial.Active.GenerationId));
        else if (IsUsable(initial.Active))
        {
            if (IsUsable(initial.Previous))
                steps.Add(MoveStep(sequence++, TransactionArea.Previous, TransactionArea.Retired, initial.Previous!.GenerationId));
            steps.Add(MoveStep(sequence++, TransactionArea.Active, TransactionArea.Previous, initial.Active!.GenerationId));
        }

        steps.Add(MoveStep(sequence, TransactionArea.Staging, TransactionArea.Active, candidate.GenerationId));
        return steps;
    }

    private IReadOnlyList<TransactionStep> BuildRollbackSteps(TransactionStoreState state, TransactionJournal journal)
    {
        var steps = new List<TransactionStep>();
        int sequence = 0;

        // First vacate any candidate location. These operations are persisted before they run,
        // so a restart can recognize an already-quarantined candidate and continue safely.
        if (Matches(state.Active, journal.Candidate.GenerationId))
            steps.Add(QuarantineStep(sequence++, TransactionArea.Active, CandidateRollbackReason, journal.Candidate.GenerationId));
        if (Matches(state.Staging, journal.Candidate.GenerationId))
            steps.Add(QuarantineStep(sequence++, TransactionArea.Staging, CandidateRollbackReason, journal.Candidate.GenerationId));

        GenerationEvidence? oldActive = journal.InitialActive;
        if (oldActive is not null && !SameEvidence(state.Active, oldActive))
        {
            if (IsUsable(oldActive) && Matches(state.Previous, oldActive.GenerationId))
                steps.Add(MoveStep(sequence++, TransactionArea.Previous, TransactionArea.Active, oldActive.GenerationId));
            else if (!IsUsable(oldActive) && state.Active is null &&
                     this.store.IsGenerationQuarantined(journal.Slot, journal.TransactionId, TransactionArea.Active, InvalidActiveReason, oldActive.GenerationId))
                steps.Add(RestoreStep(sequence++, TransactionArea.Active, InvalidActiveReason, oldActive.GenerationId));
            else if (!IsUsable(oldActive) && Matches(state.Active, journal.Candidate.GenerationId) &&
                     this.store.IsGenerationQuarantined(journal.Slot, journal.TransactionId, TransactionArea.Active, InvalidActiveReason, oldActive.GenerationId))
                steps.Add(RestoreStep(sequence++, TransactionArea.Active, InvalidActiveReason, oldActive.GenerationId));
            else
                throw new InvalidOperationException("original active generation cannot be located unambiguously");
        }

        GenerationEvidence? oldPrevious = journal.InitialPrevious;
        if (oldPrevious is not null && !SameEvidence(state.Previous, oldPrevious))
        {
            if (IsUsable(oldPrevious) && Matches(state.Retired, oldPrevious.GenerationId))
                steps.Add(MoveStep(sequence++, TransactionArea.Retired, TransactionArea.Previous, oldPrevious.GenerationId));
            else if (!IsUsable(oldPrevious) &&
                     (state.Previous is null || oldActive is not null && IsUsable(oldActive) && Matches(state.Previous, oldActive.GenerationId)) &&
                     this.store.IsGenerationQuarantined(journal.Slot, journal.TransactionId, TransactionArea.Previous, InvalidPreviousReason, oldPrevious.GenerationId))
                steps.Add(RestoreStep(sequence++, TransactionArea.Previous, InvalidPreviousReason, oldPrevious.GenerationId));
            else
                throw new InvalidOperationException("original previous generation cannot be located unambiguously");
        }

        if (oldActive is null && state.Active is not null && !Matches(state.Active, journal.Candidate.GenerationId))
            throw new InvalidOperationException("unexpected active generation during rollback");
        if (oldPrevious is null && state.Previous is not null &&
            !(oldActive is not null && IsUsable(oldActive) && Matches(state.Previous, oldActive.GenerationId)))
            throw new InvalidOperationException("unexpected previous generation during rollback");
        if (state.Retired is not null &&
            !Matches(state.Retired, oldPrevious?.GenerationId))
            throw new InvalidOperationException("unexpected generation occupies retired area during rollback");

        return steps;
    }

    private static TransactionStep MoveStep(int sequence, TransactionArea source, TransactionArea destination, string id) =>
        new(sequence, TransactionStepKind.Move, source, destination, id, string.Empty);

    private static TransactionStep QuarantineStep(int sequence, TransactionArea source, string reason, string id) =>
        new(sequence, TransactionStepKind.Quarantine, source, null, id, reason);

    private static TransactionStep RestoreStep(int sequence, TransactionArea destination, string reason, string id) =>
        new(sequence, TransactionStepKind.RestoreQuarantine, destination, null, id, reason);

    private bool IsCommittedState(TransactionStoreState state, TransactionJournal journal)
    {
        if (!Matches(state.Active, journal.Candidate, requireValid: true))
            return false;

        GenerationEvidence? expectedPrevious = IsUsable(journal.InitialActive)
            ? journal.InitialActive
            : IsUsable(journal.InitialPrevious) ? journal.InitialPrevious : null;
        if (!SameEvidence(state.Previous, expectedPrevious) || state.Staging is not null)
            return false;

        if (state.Retired is not null)
        {
            bool exactRetired = IsUsable(journal.InitialPrevious) &&
                SameEvidence(state.Retired, journal.InitialPrevious);
            bool resumableCommittedCleanup = journal.Phase == TransactionJournalPhase.Committed &&
                journal.InitialPrevious is not null &&
                (state.Retired.GenerationId == journal.InitialPrevious.GenerationId &&
                 state.Retired.ManifestSha256 == journal.InitialPrevious.ManifestSha256 ||
                 state.Retired.GenerationId == "empty-retired");
            if (!exactRetired && !resumableCommittedCleanup)
                return false;
        }
        return true;
    }

    private void QuarantineExpected(string slot, string transactionId, TransactionArea area, string reason, GenerationEvidence expected)
    {
        TransactionStoreState state = this.store.Inspect(slot);
        GenerationEvidence? current = GetArea(state, area);
        if (current is null)
        {
            if (this.store.IsGenerationQuarantined(slot, transactionId, area, reason, expected.GenerationId))
                return;
            throw new InvalidOperationException("generation disappeared before quarantine");
        }
        if (!SameEvidence(current, expected))
            throw new InvalidOperationException("generation changed before quarantine");
        this.store.QuarantineGeneration(slot, area, transactionId, reason, expected.GenerationId);
    }

    private TransactionJournal Persist(TransactionJournal journal)
    {
        TransactionJournal next = journal with
        {
            Steps = journal.Steps.ToArray(),
            InitialActive = Clone(journal.InitialActive),
            InitialPrevious = Clone(journal.InitialPrevious),
            Candidate = Clone(journal.Candidate)!,
            Revision = checked(journal.Revision + 1)
        };
        this.store.WriteJournalDurable(next);
        return next;
    }

    private static bool ValidateJournal(TransactionJournal journal, string slot, out string error)
    {
        error = string.Empty;
        if (journal.SchemaVersion != TransactionContract.CurrentSchema || journal.Slot != slot ||
            !ValidateSlot(journal.Slot) || !ValidateId(journal.TransactionId, TransactionContract.MaxTransactionIdLength) ||
            journal.Revision < 1 || !Enum.IsDefined(journal.Phase) || journal.Steps is null || journal.Steps.Count > TransactionContract.MaxSteps ||
            journal.CompletedStepCount < 0 || journal.CompletedStepCount > journal.Steps.Count)
        {
            error = "journal header, schema, revision, or step count is invalid";
            return false;
        }
        if (!IsValidEvidence(journal.Candidate, requireUsable: true) ||
            journal.InitialActive?.GenerationId == journal.Candidate.GenerationId ||
            journal.InitialPrevious?.GenerationId == journal.Candidate.GenerationId)
        {
            error = "candidate evidence is invalid or reuses an existing generation identity";
            return false;
        }
        if (journal.Phase == TransactionJournalPhase.Preparing && journal.Steps.Count != 0 ||
            journal.Phase == TransactionJournalPhase.Committed &&
                (journal.CompletedStepCount != journal.Steps.Count || journal.PendingStepIndex is not null))
        {
            error = "journal phase and step progress are inconsistent";
            return false;
        }
        if (journal.InitialActive is not null && !IsValidEvidence(journal.InitialActive, requireUsable: false) ||
            journal.InitialPrevious is not null && !IsValidEvidence(journal.InitialPrevious, requireUsable: false))
        {
            error = "initial generation evidence is invalid";
            return false;
        }
        if (journal.PendingStepIndex is int pending &&
            (pending != journal.CompletedStepCount || pending < 0 || pending >= journal.Steps.Count))
        {
            error = "pending step index is invalid";
            return false;
        }
        if (journal.PendingStepIndex is null && journal.CompletedStepCount < journal.Steps.Count &&
            journal.Phase == TransactionJournalPhase.RollingBack && journal.Revision < 1)
        {
            error = "rollback journal revision is invalid";
            return false;
        }
        for (int i = 0; i < journal.Steps.Count; i++)
        {
            TransactionStep step = journal.Steps[i];
            bool allowedMove = step.Source == TransactionArea.Previous && step.Destination == TransactionArea.Retired ||
                step.Source == TransactionArea.Active && step.Destination == TransactionArea.Previous ||
                step.Source == TransactionArea.Staging && step.Destination == TransactionArea.Active ||
                step.Source == TransactionArea.Previous && step.Destination == TransactionArea.Active ||
                step.Source == TransactionArea.Retired && step.Destination == TransactionArea.Previous;
            bool allowedRestore = step.Source is TransactionArea.Active or TransactionArea.Previous;
            if (step.Sequence != i || !Enum.IsDefined(step.Kind) || !Enum.IsDefined(step.Source) ||
                step.Destination is TransactionArea destination && !Enum.IsDefined(destination) ||
                !ValidateId(step.ExpectedGenerationId, TransactionContract.MaxGenerationIdLength) ||
                step.Kind == TransactionStepKind.Move && !allowedMove ||
                step.Kind != TransactionStepKind.Move && step.Destination is not null ||
                step.Kind == TransactionStepKind.Quarantine && string.IsNullOrWhiteSpace(step.Reason) ||
                step.Kind == TransactionStepKind.RestoreQuarantine && (!allowedRestore || string.IsNullOrWhiteSpace(step.Reason)) ||
                journal.Phase == TransactionJournalPhase.Committing && step.Kind == TransactionStepKind.RestoreQuarantine ||
                journal.Phase == TransactionJournalPhase.RollingBack && step.Kind == TransactionStepKind.Move &&
                    !(step.Source == TransactionArea.Previous && step.Destination == TransactionArea.Active ||
                      step.Source == TransactionArea.Retired && step.Destination == TransactionArea.Previous))
            {
                error = "journal step is malformed or outside the allowed transaction transition graph";
                return false;
            }
        }
        return true;
    }

    private static bool ValidateCandidate(TransactionCandidate? candidate, out string error)
    {
        error = string.Empty;
        if (candidate is null || !ValidateId(candidate.GenerationId, TransactionContract.MaxGenerationIdLength) ||
            !IsSha256(candidate.ManifestSha256) || candidate.Files is null ||
            candidate.Files.Count == 0 || candidate.Files.Count > TransactionContract.MaxCandidateFiles)
        {
            error = "candidate identity, manifest hash, or file inventory is invalid";
            return false;
        }

        var paths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pair in candidate.Files)
        {
            if (!ValidateRelativePath(pair.Key) || pair.Key == "READY" || pair.Value is null || !paths.Add(pair.Key))
            {
                error = "candidate contains an unsafe path, null payload, or duplicate path";
                return false;
            }
        }
        return true;
    }

    private static bool ValidateRelativePath(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Length > TransactionContract.MaxRelativePathLength ||
            path[0] == '/' || path.Contains('\\') || path.Contains(':') || path.Contains('\0'))
            return false;
        string[] segments = path.Split('/');
        return segments.All(segment => segment.Length > 0 && segment != "." && segment != "..");
    }

    private static bool ValidateSlot(string slot) =>
        ValidateId(slot, TransactionContract.MaxSlotLength);

    private static bool ValidateId(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maxLength || value is "." or "..")
            return false;
        foreach (char c in value)
        {
            if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
                  (c >= '0' && c <= '9') || c is '_' or '-' or '.'))
                return false;
        }
        return true;
    }

    private static bool IsSha256(string? value)
    {
        if (value is null || value.Length != 64)
            return false;
        foreach (char c in value)
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')))
                return false;
        return true;
    }

    private static bool IsValidEvidence(GenerationEvidence? evidence, bool requireUsable)
    {
        if (evidence is null || !ValidateId(evidence.GenerationId, TransactionContract.MaxGenerationIdLength) ||
            !IsSha256(evidence.ManifestSha256))
            return false;
        return !requireUsable || IsUsable(evidence);
    }

    private static bool IsUsable(GenerationEvidence? evidence) =>
        evidence is { IsSealed: true, IsValid: true };

    private static bool Matches(GenerationEvidence? actual, string? expectedId) =>
        actual is not null && expectedId is not null && actual.GenerationId == expectedId;

    private static bool Matches(GenerationEvidence? actual, GenerationEvidence? expected, bool requireValid = false)
    {
        if (expected is null)
            return actual is null;
        return actual is not null && actual.GenerationId == expected.GenerationId &&
               actual.ManifestSha256 == expected.ManifestSha256 &&
               actual.IsSealed == expected.IsSealed &&
               actual.IsValid == expected.IsValid &&
               (!requireValid || IsUsable(actual));
    }

    private static bool SameEvidence(GenerationEvidence? left, GenerationEvidence? right) =>
        Matches(left, right);

    private static GenerationEvidence? GetArea(TransactionStoreState state, TransactionArea area) => area switch
    {
        TransactionArea.Active => state.Active,
        TransactionArea.Previous => state.Previous,
        TransactionArea.Staging => state.Staging,
        TransactionArea.Retired => state.Retired,
        _ => throw new ArgumentOutOfRangeException(nameof(area))
    };

    private static GenerationEvidence? Clone(GenerationEvidence? value) =>
        value is null ? null : value with { };

    private static TransactionCandidate Clone(TransactionCandidate candidate) =>
        new(candidate.GenerationId, candidate.ManifestSha256,
            candidate.Files.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.Ordinal));

    private static TransactionResult Result(TransactionOutcome outcome, bool committed, string error) =>
        new(outcome, committed, error, string.IsNullOrEmpty(error) ? Array.Empty<string>() : new[] { error });
}
