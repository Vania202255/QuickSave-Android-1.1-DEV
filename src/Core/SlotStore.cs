using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace QuickSave.Core;

internal sealed class CommitResult
{
    public bool Ok { get; set; }

    public string Error { get; set; } = string.Empty;

    public string Action { get; set; } = string.Empty;

    public GenerationVerifyResult? Final { get; set; }

    public bool Committed { get; set; }
}

internal sealed class LoadSelection
{
    /// <summary>One of <c>active</c>, <c>previous</c>, <c>nosave</c>, <c>corrupt</c>.</summary>
    public string Kind { get; set; } = "nosave";

    public GenerationVerifyResult? Generation { get; set; }

    public string Error { get; set; } = string.Empty;
}

internal sealed class RecoveryResult
{
    public bool Ok { get; set; } = true;

    public bool Changed { get; set; }

    public string Summary { get; set; } = string.Empty;
}

/// <summary>
/// Crash-safe storage for manual quick saves below the resolved private QuickSaveData directory.
///
/// Layout:
///   active/&lt;slot&gt;/        committed generation used by the next quick load
///   previous/&lt;slot&gt;/      generation that was active before the last successful save
///   staging/&lt;slot&gt;/       generation being built (never loaded)
///   state/&lt;slot&gt;.journal  transaction journal (PREPARED / COMMITTING)
///   trash/                  rotated-out folders, deleted only after a commit is sealed
///   corrupt/&lt;slot&gt;-.../   damaged generations moved aside for inspection
///   quarantine/...          unknown sidecars, damaged journals, originals never deleted
///
/// Vanilla <c>Saves/&lt;slot&gt;</c> folders are never read or written by this class.
/// </summary>
internal sealed class SlotStore
{
    public const string StoreFolderName = "QuickSaveAndroid_1.1";
    public const string JournalFormat = "1";

    public SlotStore(string savesRoot, string? storageRoot = null)
    {
        if (string.IsNullOrWhiteSpace(savesRoot))
        {
            throw new ArgumentException("saves root is empty", nameof(savesRoot));
        }

        this.SavesRoot = Path.GetFullPath(savesRoot);
        this.Root = string.IsNullOrWhiteSpace(storageRoot)
            ? Path.Combine(this.SavesRoot, StoreFolderName)
            : Path.GetFullPath(storageRoot);
        this.ActiveRoot = Path.Combine(this.Root, "active");
        this.PreviousRoot = Path.Combine(this.Root, "previous");
        this.StagingRoot = Path.Combine(this.Root, "staging");
        this.StateRoot = Path.Combine(this.Root, "state");
        this.TrashRoot = Path.Combine(this.Root, "trash");
        this.QuarantineRoot = Path.Combine(this.Root, "quarantine");
        this.CorruptRoot = Path.Combine(this.Root, "corrupt");
        this.LogsRoot = Path.Combine(this.Root, "logs");
    }

    public string SavesRoot { get; }

    public string Root { get; }

    public string ActiveRoot { get; }

    public string PreviousRoot { get; }

    public string StagingRoot { get; }

    public string StateRoot { get; }

    public string TrashRoot { get; }

    public string QuarantineRoot { get; }

    public string CorruptRoot { get; }

    public string LogsRoot { get; }

    public string ModDataRoot => Path.Combine(this.Root, "ModData");

    public string WorldStateRoot => Path.Combine(this.Root, "WorldState");

    public string DiagnosticsRoot => Path.Combine(this.Root, "Diagnostics");

    public string TransactionsRoot => Path.Combine(this.Root, "Transactions");

    public static bool IsValidSlot(string slot)
    {
        if (string.IsNullOrEmpty(slot) || slot.Length > 160)
        {
            return false;
        }

        foreach (char c in slot)
        {
            bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-';
            if (!ok)
            {
                return false;
            }
        }

        return slot != "." && slot != "..";
    }

    public string ActiveDir(string slot) => Path.Combine(this.ActiveRoot, slot);

    public string PreviousDir(string slot) => Path.Combine(this.PreviousRoot, slot);

    public string StagingDir(string slot) => Path.Combine(this.StagingRoot, slot);

    public string JournalPath(string slot) => Path.Combine(this.StateRoot, slot + ".journal");

    public string Rel(string fullPath)
    {
        return Path.GetRelativePath(this.Root, fullPath).Replace('\\', '/');
    }

    public string Abs(string relativePath)
    {
        return FileOps.ResolveUnder(this.Root, relativePath);
    }

    /// <summary>Creates the store skeleton; safe to call repeatedly.</summary>
    public void EnsureLayout()
    {
        Directory.CreateDirectory(this.ActiveRoot);
        Directory.CreateDirectory(this.PreviousRoot);
        Directory.CreateDirectory(this.StagingRoot);
        Directory.CreateDirectory(this.StateRoot);
        Directory.CreateDirectory(this.TrashRoot);
        Directory.CreateDirectory(this.QuarantineRoot);
        Directory.CreateDirectory(this.CorruptRoot);
        Directory.CreateDirectory(this.ModDataRoot);
        Directory.CreateDirectory(this.WorldStateRoot);
        Directory.CreateDirectory(this.DiagnosticsRoot);
        Directory.CreateDirectory(this.TransactionsRoot);
    }

    /// <summary>Recovers interrupted transactions of every slot. Returns true when anything was changed.</summary>
    public bool RecoverAll(bool diagnostics)
    {
        bool changed = false;
        if (!Directory.Exists(this.Root))
        {
            return false;
        }

        var slots = new HashSet<string>(StringComparer.Ordinal);
        if (Directory.Exists(this.StateRoot))
        {
            foreach (string file in Directory.EnumerateFiles(this.StateRoot, "*.journal", SearchOption.TopDirectoryOnly))
            {
                string name = Path.GetFileName(file);
                string slot = name.Substring(0, Math.Max(0, name.Length - ".journal".Length));
                if (IsValidSlot(slot))
                {
                    slots.Add(slot);
                }
            }
        }

        foreach (string root in new[] { this.StagingRoot, this.ActiveRoot, this.PreviousRoot })
        {
            if (Directory.Exists(root))
            {
                foreach (string directory in Directory.EnumerateDirectories(root, "*", SearchOption.TopDirectoryOnly))
                {
                    string slot = Path.GetFileName(directory);
                    if (IsValidSlot(slot))
                    {
                        slots.Add(slot);
                    }
                }
            }
        }

        foreach (string slot in slots.OrderBy(s => s, StringComparer.Ordinal))
        {
            RecoveryResult result = this.RecoverSlot(slot, diagnostics);
            changed |= result.Changed;
            if (!result.Ok)
            {
                ModLog.Error("Recovery for slot '" + slot + "' did not finish: " + result.Summary);
            }
        }

        this.CleanupUnreferencedTrash();
        return changed;
    }

    /// <summary>Recovers one slot (rolls a COMMITTING transaction forward or back, drops PREPARED staging).</summary>
    public RecoveryResult RecoverSlot(string slot, bool diagnostics)
    {
        if (!IsValidSlot(slot))
        {
            return new RecoveryResult { Ok = false, Summary = "invalid slot name" };
        }

        string journalPath = this.JournalPath(slot);
        if (File.Exists(journalPath))
        {
            Dictionary<string, string> journal;
            try
            {
                journal = KeyValueFile.ReadFile(journalPath);
                this.ValidateJournal(journal, slot);
            }
            catch (Exception ex)
            {
                return this.RecoverUnreadableJournal(slot, journalPath, ex.Message, diagnostics);
            }

            string phase = KeyValueFile.Get(journal, "phase");
            if (phase == "PREPARED")
            {
                if (!this.CleanupPrepared(slot, journal, out string cleanupError))
                {
                    return new RecoveryResult { Ok = false, Changed = false, Summary = "PREPARED staging could not be removed: " + cleanupError };
                }

                ModLog.Info("Recovery: rolled back an uncommitted (PREPARED) transaction for slot '" + slot + "'.");
                this.CleanOrphans(slot);
                return new RecoveryResult { Ok = true, Changed = true, Summary = "rolled back PREPARED transaction" };
            }

            if (phase == "COMMITTING")
            {
                string failure;
                try
                {
                    this.RollForward(slot, journal);
                    ModLog.Info("Recovery: rolled an interrupted COMMITTING transaction forward for slot '" + slot + "'.");
                    return new RecoveryResult { Ok = true, Changed = true, Summary = "rolled forward COMMITTING transaction" };
                }
                catch (Exception ex)
                {
                    failure = ex.Message;
                }

                try
                {
                    if (this.Rollback(slot, journal, out string rollbackError))
                    {
                        ModLog.Info("Recovery: rolled an interrupted COMMITTING transaction back for slot '" + slot + "' (" + failure + ").");
                        return new RecoveryResult { Ok = true, Changed = true, Summary = "rolled back COMMITTING transaction" };
                    }

                    return new RecoveryResult { Ok = false, Changed = false, Summary = "roll-forward failed (" + failure + "); rollback did not complete: " + rollbackError };
                }
                catch (Exception ex)
                {
                    return new RecoveryResult { Ok = false, Changed = false, Summary = "roll-forward failed (" + failure + "); rollback failed: " + ex.Message };
                }
            }

            return this.RecoverUnreadableJournal(slot, journalPath, "unknown journal phase", diagnostics);
        }

        bool orphans = this.CleanOrphans(slot);
        return new RecoveryResult { Ok = true, Changed = orphans, Summary = orphans ? "removed orphan staging" : "clean" };
    }

    private void ValidateJournal(Dictionary<string, string> journal, string slot)
    {
        if (KeyValueFile.Get(journal, "format") != JournalFormat || KeyValueFile.Get(journal, "kind") != "transaction")
        {
            throw new FormatException("unsupported journal format");
        }

        if (KeyValueFile.Get(journal, "slot") != slot)
        {
            throw new FormatException("journal slot mismatch");
        }

        string phase = KeyValueFile.Get(journal, "phase");
        if (phase != "PREPARED" && phase != "COMMITTING")
        {
            throw new FormatException("unknown journal phase");
        }

        if (KeyValueFile.Require(journal, "nonce").Length == 0 || KeyValueFile.Require(journal, "stagingDir") != this.Rel(this.StagingDir(slot)))
        {
            throw new FormatException("journal staging path mismatch");
        }

        if (KeyValueFile.Get(journal, "activeDir") != this.Rel(this.ActiveDir(slot)) || KeyValueFile.Get(journal, "previousDir") != this.Rel(this.PreviousDir(slot)))
        {
            throw new FormatException("journal generation path mismatch");
        }

        if (phase == "COMMITTING")
        {
            string action = KeyValueFile.Require(journal, "action");
            if (action != "rotate" && action != "discard" && action != "none")
            {
                throw new FormatException("unknown journal action");
            }

            if (KeyValueFile.Require(journal, "newDataSha256").Length != 64)
            {
                throw new FormatException("invalid newDataSha256");
            }

            string oldValid = KeyValueFile.Require(journal, "oldValid");
            if (oldValid != "0" && oldValid != "1")
            {
                throw new FormatException("invalid oldValid flag");
            }

            string trashPrev = KeyValueFile.Get(journal, "trashPrevDir");
            this.ValidateOptionalStorePath(trashPrev, "trash/");

            string corrupt = KeyValueFile.Get(journal, "corruptDir");
            this.ValidateOptionalStorePath(corrupt, "corrupt/");
        }
    }

    private void ValidateOptionalStorePath(string relative, string requiredPrefix)
    {
        if (relative.Length == 0)
        {
            return;
        }

        if (!relative.StartsWith(requiredPrefix, StringComparison.Ordinal) || !FileOps.IsSafeRelativePath(relative, allowSeparators: true))
        {
            throw new FormatException("journal path is outside " + requiredPrefix);
        }

        _ = FileOps.ResolveUnder(this.Root, relative);
    }

    /// <summary>Writes a sealed generation through staging, journal and atomic folder rotation.</summary>
    public CommitResult Commit(string slot, GenerationBuild build, string txId, string nonce, bool diagnostics)
    {
        if (!IsValidSlot(slot))
        {
            return new CommitResult { Error = "invalid slot name" };
        }

        if (string.IsNullOrEmpty(nonce) || string.IsNullOrEmpty(txId))
        {
            return new CommitResult { Error = "missing transaction identifiers" };
        }

        try
        {
            this.EnsureLayout();
        }
        catch (Exception ex)
        {
            return new CommitResult { Error = "cannot create QuickSave store: " + ex.Message };
        }

        RecoveryResult recovery = this.RecoverSlot(slot, diagnostics);
        if (!recovery.Ok)
        {
            return new CommitResult { Error = "previous transaction is still pending recovery: " + recovery.Summary };
        }

        string staging = this.StagingDir(slot);
        string active = this.ActiveDir(slot);
        string previous = this.PreviousDir(slot);
        string journalPath = this.JournalPath(slot);

        try
        {
            if (Directory.Exists(staging))
            {
                this.DiscardDirectory(staging, nonce + "-orphan-staging");
            }

            var prepared = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["format"] = JournalFormat,
                ["kind"] = "transaction",
                ["slot"] = slot,
                ["txId"] = txId,
                ["nonce"] = nonce,
                ["phase"] = "PREPARED",
                ["stagingDir"] = this.Rel(staging),
                ["activeDir"] = this.Rel(active),
                ["previousDir"] = this.Rel(previous),
                ["createdUtc"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
            };
            KeyValueFile.WriteAtomic(journalPath, prepared);

            bool committingWritten = false;
            Dictionary<string, string>? committing = null;
            try
            {
                Directory.CreateDirectory(staging);
                foreach (var pair in build.Files)
                {
                    string target = FileOps.ResolveUnder(staging, pair.Key);
                    FileOps.WriteAllBytesDurable(target, pair.Value);
                }

                // READY is the commit marker of the staged folder and is always written last.
                FileOps.WriteAllBytesDurable(Path.Combine(staging, GenerationFiles.ReadyFileName), build.ReadyBytes);

                GenerationVerifyResult staged = GenerationVerifier.Verify(staging, slot);
                if (!staged.Ok || staged.Nonce != nonce)
                {
                    throw new IOException("staged generation failed verification: " + staged.Error);
                }

                GenerationVerifyResult activeState = GenerationVerifier.Verify(active, slot);
                bool activeExists = Directory.Exists(active);
                bool oldValid = activeExists && activeState.Ok;
                bool previousExists = Directory.Exists(previous);
                string action = !activeExists ? "none" : oldValid ? "rotate" : "discard";
                bool stashPrev = action == "rotate" && previousExists;
                string trashPrev = stashPrev ? this.Rel(this.UniqueDirectory(Path.Combine(this.TrashRoot, nonce + "-prev"))) : string.Empty;
                string corrupt = action == "discard"
                    ? this.Rel(this.UniqueDirectory(Path.Combine(this.CorruptRoot, slot + "-" + Timestamp() + "-" + nonce)))
                    : string.Empty;

                committing = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["format"] = JournalFormat,
                    ["kind"] = "transaction",
                    ["slot"] = slot,
                    ["txId"] = txId,
                    ["nonce"] = nonce,
                    ["phase"] = "COMMITTING",
                    ["stagingDir"] = this.Rel(staging),
                    ["activeDir"] = this.Rel(active),
                    ["previousDir"] = this.Rel(previous),
                    ["action"] = action,
                    ["oldValid"] = oldValid ? "1" : "0",
                    ["oldNonce"] = oldValid ? activeState.Nonce : string.Empty,
                    ["stashPrev"] = stashPrev ? "1" : "0",
                    ["trashPrevDir"] = trashPrev,
                    ["corruptDir"] = corrupt,
                    ["newDataSha256"] = KeyValueFile.Get(build.Meta, "dataSha256"),
                    ["newInfoSha256"] = KeyValueFile.Get(build.Meta, "infoSha256"),
                    ["newFtmManifestSha256"] = KeyValueFile.Get(build.Meta, "ftmManifestSha256"),
                    ["createdUtc"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
                };
                KeyValueFile.WriteAtomic(journalPath, committing);
                committingWritten = true;
                ModLog.Debug(diagnostics, "Commit plan for '" + slot + "': action=" + action + ", oldValid=" + oldValid + ", stashPrev=" + stashPrev + ", nonce=" + nonce);
            }
            catch (Exception ex)
            {
                if (!committingWritten)
                {
                    bool cleaned = this.CleanupPrepared(slot, prepared, out string cleanupError);
                    return new CommitResult
                    {
                        Error = "staging failed: " + ex.Message + (cleaned ? " (staging cleaned up)" : " (cleanup pending recovery: " + cleanupError + ")"),
                        Action = "failed-before-commit",
                    };
                }
            }

            if (!committingWritten || committing == null)
            {
                return new CommitResult { Error = "staging failed before the commit plan was written", Action = "failed-before-commit" };
            }

            // From here on the journal says COMMITTING: either finish or roll back deterministically.
            try
            {
                this.RollForward(slot, committing);
            }
            catch (Exception commitError)
            {
                bool rolledBack;
                string rollbackError;
                try
                {
                    rolledBack = this.Rollback(slot, committing, out rollbackError);
                }
                catch (Exception ex)
                {
                    rolledBack = false;
                    rollbackError = ex.Message;
                }

                if (rolledBack)
                {
                    return new CommitResult
                    {
                        Error = "commit failed and was rolled back: " + commitError.Message,
                        Action = "rolled-back",
                    };
                }

                return new CommitResult
                {
                    Error = "commit failed (" + commitError.Message + ") and rollback is pending recovery: " + rollbackError,
                    Action = "pending-recovery",
                };
            }

            GenerationVerifyResult final = GenerationVerifier.Verify(active, slot);
            if (!final.Ok || final.Nonce != nonce)
            {
                return new CommitResult
                {
                    Error = "committed generation failed post-commit verification: " + final.Error,
                    Action = KeyValueFile.Get(committing, "action"),
                    Final = final,
                    Committed = true,
                };
            }

            return new CommitResult
            {
                Ok = true,
                Action = KeyValueFile.Get(committing, "action"),
                Final = final,
                Committed = true,
            };
        }
        catch (Exception ex)
        {
            return new CommitResult { Error = "unexpected commit failure: " + ex.Message, Action = "failed" };
        }
    }

    /// <summary>Selects a generation for loading without mutating any generation folder.</summary>
    public LoadSelection SelectForLoad(string slot, bool diagnostics)
    {
        if (!IsValidSlot(slot))
        {
            return new LoadSelection { Kind = "corrupt", Error = "invalid slot name" };
        }

        RecoveryResult recovery = this.RecoverSlot(slot, diagnostics);
        if (!recovery.Ok)
        {
            ModLog.Error("Load selection: recovery for '" + slot + "' is incomplete: " + recovery.Summary);
        }

        GenerationVerifyResult active = GenerationVerifier.Verify(this.ActiveDir(slot), slot);
        if (active.Ok)
        {
            return new LoadSelection { Kind = "active", Generation = active };
        }

        GenerationVerifyResult previous = GenerationVerifier.Verify(this.PreviousDir(slot), slot);
        if (previous.Ok)
        {
            return new LoadSelection { Kind = "previous", Generation = previous };
        }

        if (!active.Exists && !previous.Exists)
        {
            return new LoadSelection { Kind = "nosave", Error = "no quick save exists for this slot" };
        }

        string error = "active: " + (active.Exists ? active.Code + " (" + active.Error + ")" : "missing") +
                       "; previous: " + (previous.Exists ? previous.Code + " (" + previous.Error + ")" : "missing");
        return new LoadSelection { Kind = "corrupt", Error = error };
    }

    /// <summary>Rolls a COMMITTING transaction forward. Idempotent and exception-safe to retry.</summary>
    private void RollForward(string slot, Dictionary<string, string> journal)
    {
        string staging = this.Abs(KeyValueFile.Require(journal, "stagingDir"));
        string active = this.Abs(KeyValueFile.Require(journal, "activeDir"));
        string previous = this.Abs(KeyValueFile.Require(journal, "previousDir"));
        string action = KeyValueFile.Require(journal, "action");
        string newNonce = KeyValueFile.Require(journal, "nonce");
        string newDataSha = KeyValueFile.Require(journal, "newDataSha256");
        string trashPrev = KeyValueFile.Get(journal, "trashPrevDir");
        string trashPrevFull = trashPrev.Length > 0 ? this.Abs(trashPrev) : string.Empty;
        string corrupt = KeyValueFile.Get(journal, "corruptDir");
        string corruptFull = corrupt.Length > 0 ? this.Abs(corrupt) : string.Empty;
        string journalPath = this.JournalPath(slot);

        GenerationVerifyResult activeNow = GenerationVerifier.Verify(active, slot);
        if (activeNow.Ok && activeNow.Nonce == newNonce && activeNow.DataSha256 == newDataSha)
        {
            this.FinishCommitted(journalPath, trashPrevFull);
            return;
        }

        GenerationVerifyResult staged = GenerationVerifier.Verify(staging, slot);
        if (!staged.Ok || staged.Nonce != newNonce || staged.DataSha256 != newDataSha)
        {
            throw new IOException("staging generation is not valid for roll-forward: " + (staged.Exists ? staged.Code + " " + staged.Error : "missing"));
        }

        if (action == "rotate")
        {
            if (KeyValueFile.Get(journal, "stashPrev") == "1")
            {
                // If trashPrevDir already exists, the previous generation was already rotated out
                // and any 'previous' folder now present is the old active moved in step 2.
                if (Directory.Exists(previous) && !Directory.Exists(trashPrevFull))
                {
                    FileOps.MoveDirectory(previous, trashPrevFull);
                }
            }

            if (Directory.Exists(active))
            {
                if (Directory.Exists(previous))
                {
                    throw new IOException("cannot rotate: previous generation folder already exists");
                }

                FileOps.MoveDirectory(active, previous);
            }
        }
        else if (action == "discard")
        {
            if (Directory.Exists(active))
            {
                if (corruptFull.Length == 0)
                {
                    throw new IOException("journal does not name a corrupt folder");
                }

                string destination = this.UniqueDirectory(corruptFull);
                FileOps.MoveDirectory(active, destination);
                ModLog.Warn("Damaged active generation was moved aside to " + this.Rel(destination));
            }
        }
        else if (action == "none")
        {
            if (Directory.Exists(active))
            {
                throw new IOException("active generation appeared unexpectedly");
            }
        }
        else
        {
            throw new IOException("unknown journal action");
        }

        if (Directory.Exists(active))
        {
            throw new IOException("active generation folder already exists before the new generation was moved in");
        }

        if (!Directory.Exists(staging))
        {
            throw new IOException("staging generation folder disappeared before the commit");
        }

        FileOps.MoveDirectory(staging, active);

        GenerationVerifyResult committed = GenerationVerifier.Verify(active, slot);
        if (!committed.Ok || committed.Nonce != newNonce || committed.DataSha256 != newDataSha)
        {
            throw new IOException("new generation failed verification after being moved into place: " + (committed.Exists ? committed.Code + " " + committed.Error : "missing"));
        }

        this.FinishCommitted(journalPath, trashPrevFull);
    }

    private void FinishCommitted(string journalPath, string trashPrevFull)
    {
        // The active generation is verified. Removing the journal seals the commit.
        File.Delete(journalPath);
        if (trashPrevFull.Length > 0)
        {
            FileOps.TryDeleteDirectory(trashPrevFull);
        }

        this.CleanupUnreferencedTrash();
    }

    /// <summary>Restores the pre-transaction state. Returns true only when a valid final state is confirmed.</summary>
    private bool Rollback(string slot, Dictionary<string, string> journal, out string error)
    {
        error = string.Empty;
        try
        {
            string staging = this.Abs(KeyValueFile.Require(journal, "stagingDir"));
            string active = this.Abs(KeyValueFile.Require(journal, "activeDir"));
            string previous = this.Abs(KeyValueFile.Require(journal, "previousDir"));
            string action = KeyValueFile.Require(journal, "action");
            bool oldValid = KeyValueFile.Get(journal, "oldValid") == "1";
            string newNonce = KeyValueFile.Require(journal, "nonce");
            string newDataSha = KeyValueFile.Require(journal, "newDataSha256");
            string trashPrev = KeyValueFile.Get(journal, "trashPrevDir");
            string trashPrevFull = trashPrev.Length > 0 ? this.Abs(trashPrev) : string.Empty;
            string corrupt = KeyValueFile.Get(journal, "corruptDir");
            string corruptFull = corrupt.Length > 0 ? this.Abs(corrupt) : string.Empty;
            string journalPath = this.JournalPath(slot);

            GenerationVerifyResult activeNow = GenerationVerifier.Verify(active, slot);
            if (activeNow.Ok && activeNow.Nonce == newNonce && activeNow.DataSha256 == newDataSha)
            {
                // A complete new generation is already in place: treat it as committed.
                this.FinishCommitted(journalPath, trashPrevFull);
                return true;
            }

            if (Directory.Exists(staging))
            {
                string aside = this.UniqueDirectory(Path.Combine(this.TrashRoot, newNonce + "-rollback-staging"));
                FileOps.MoveDirectory(staging, aside);
                FileOps.TryDeleteDirectory(aside);
                if (Directory.Exists(staging))
                {
                    error = "staging folder could not be removed";
                    return false;
                }
            }

            if (action == "rotate")
            {
                // The old active may have been partially moved to previous.
                if (Directory.Exists(active))
                {
                    GenerationVerifyResult check = GenerationVerifier.Verify(active, slot);
                    if (!check.Ok)
                    {
                        string destination = this.UniqueDirectory(corruptFull.Length > 0 ? corruptFull : Path.Combine(this.CorruptRoot, slot + "-" + Timestamp() + "-rollback"));
                        FileOps.MoveDirectory(active, destination);
                    }
                }

                if (!Directory.Exists(active) && Directory.Exists(previous))
                {
                    GenerationVerifyResult inPrevious = GenerationVerifier.Verify(previous, slot);
                    if (inPrevious.Ok)
                    {
                        FileOps.MoveDirectory(previous, active);
                    }
                }

                if (trashPrevFull.Length > 0 && Directory.Exists(trashPrevFull) && !Directory.Exists(previous))
                {
                    FileOps.MoveDirectory(trashPrevFull, previous);
                }
            }
            else
            {
                // action discard/none: previous was never touched; an invalid old active goes to corrupt.
                if (Directory.Exists(active))
                {
                    GenerationVerifyResult check = GenerationVerifier.Verify(active, slot);
                    if (!check.Ok)
                    {
                        string destination = this.UniqueDirectory(corruptFull.Length > 0 ? corruptFull : Path.Combine(this.CorruptRoot, slot + "-" + Timestamp() + "-rollback"));
                        FileOps.MoveDirectory(active, destination);
                    }
                }
            }

            if (oldValid)
            {
                GenerationVerifyResult final = GenerationVerifier.Verify(active, slot);
                if (!final.Ok)
                {
                    error = "no valid active generation after rollback: " + (final.Exists ? final.Code + " " + final.Error : "missing");
                    return false;
                }
            }
            else if (Directory.Exists(active))
            {
                GenerationVerifyResult final = GenerationVerifier.Verify(active, slot);
                error = final.Ok
                    ? "unexpected valid active generation after rollback of a transaction without a valid old generation"
                    : "invalid active generation could not be moved to corrupt";
                return false;
            }

            File.Delete(journalPath);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private bool CleanupPrepared(string slot, Dictionary<string, string> journal, out string error)
    {
        error = string.Empty;
        try
        {
            string staging = this.Abs(KeyValueFile.Require(journal, "stagingDir"));
            if (!string.Equals(staging, this.StagingDir(slot), StringComparison.Ordinal))
            {
                error = "journal staging path does not belong to this slot";
                return false;
            }

            string nonce = KeyValueFile.Get(journal, "nonce", "prepared");
            if (Directory.Exists(staging))
            {
                this.DiscardDirectory(staging, nonce + "-prepared");
            }

            if (Directory.Exists(staging))
            {
                error = "staging folder is still present";
                return false;
            }

            string journalPath = this.JournalPath(slot);
            if (File.Exists(journalPath))
            {
                File.Delete(journalPath);
            }

            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>Moves a leftover folder into trash and deletes it there; never touches active/previous.</summary>
    private void DiscardDirectory(string directory, string trashLabel)
    {
        string destination = this.UniqueDirectory(Path.Combine(this.TrashRoot, trashLabel));
        FileOps.MoveDirectory(directory, destination);
        FileOps.TryDeleteDirectory(destination);
    }

    private bool CleanOrphans(string slot)
    {
        bool changed = false;
        string staging = this.StagingDir(slot);
        if (Directory.Exists(staging))
        {
            try
            {
                this.DiscardDirectory(staging, slot + "-orphan-staging");
                changed = true;
                ModLog.Warn("Removed orphan staging folder for slot '" + slot + "'.");
            }
            catch (Exception ex)
            {
                ModLog.Warn("Could not remove orphan staging folder for slot '" + slot + "': " + ex.Message);
            }
        }

        this.CleanupUnreferencedTrash();
        return changed;
    }

    private void CleanupUnreferencedTrash()
    {
        if (!Directory.Exists(this.TrashRoot))
        {
            return;
        }

        var referenced = new HashSet<string>(StringComparer.Ordinal);
        if (Directory.Exists(this.StateRoot))
        {
            foreach (string journalPath in Directory.EnumerateFiles(this.StateRoot, "*.journal", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    Dictionary<string, string> journal = KeyValueFile.ReadFile(journalPath);
                    string trashPrev = KeyValueFile.Get(journal, "trashPrevDir");
                    if (trashPrev.Length > 0)
                    {
                        referenced.Add(trashPrev);
                    }
                }
                catch
                {
                    // unreadable journals are handled by RecoverSlot; keep trash until then
                    return;
                }
            }
        }

        foreach (string directory in Directory.EnumerateDirectories(this.TrashRoot, "*", SearchOption.TopDirectoryOnly))
        {
            string relative = this.Rel(directory);
            if (!referenced.Contains(relative))
            {
                FileOps.TryDeleteDirectory(directory);
            }
        }
    }

    /// <summary>
    /// A journal that cannot be parsed is preserved in quarantine. Recovery is conservative:
    /// staging is discarded, a valid previous generation is promoted only when active is
    /// missing or unusable, and a damaged active folder is moved to corrupt.
    /// </summary>
    private RecoveryResult RecoverUnreadableJournal(string slot, string journalPath, string reason, bool diagnostics)
    {
        bool changed = false;
        try
        {
            string quarantine = this.UniqueDirectory(Path.Combine(this.QuarantineRoot, "journal-" + Timestamp() + "-" + slot));
            Directory.CreateDirectory(quarantine);
            string preserved = Path.Combine(quarantine, Path.GetFileName(journalPath));
            File.Move(journalPath, preserved);
            changed = true;
            ModLog.Warn("Unreadable journal for slot '" + slot + "' was quarantined (" + reason + "): " + preserved);
        }
        catch (Exception ex)
        {
            return new RecoveryResult { Ok = false, Changed = changed, Summary = "journal is unreadable (" + reason + ") and could not be quarantined: " + ex.Message };
        }

        try
        {
            string staging = this.StagingDir(slot);
            if (Directory.Exists(staging))
            {
                this.DiscardDirectory(staging, slot + "-corrupt-journal-staging");
                changed = true;
            }

            string active = this.ActiveDir(slot);
            string previous = this.PreviousDir(slot);
            GenerationVerifyResult activeState = GenerationVerifier.Verify(active, slot);
            if (!activeState.Ok)
            {
                if (Directory.Exists(active))
                {
                    string destination = this.UniqueDirectory(Path.Combine(this.CorruptRoot, slot + "-" + Timestamp() + "-journal"));
                    FileOps.MoveDirectory(active, destination);
                    changed = true;
                }

                if (!Directory.Exists(active) && Directory.Exists(previous) && GenerationVerifier.Verify(previous, slot).Ok)
                {
                    FileOps.MoveDirectory(previous, active);
                    changed = true;
                    ModLog.Warn("Recovery: promoted the previous generation of slot '" + slot + "' after finding an unreadable journal.");
                }
            }
        }
        catch (Exception ex)
        {
            return new RecoveryResult { Ok = false, Changed = changed, Summary = "conservative recovery after unreadable journal failed: " + ex.Message };
        }

        this.CleanupUnreferencedTrash();
        return new RecoveryResult { Ok = true, Changed = changed, Summary = "quarantined unreadable journal and recovered conservatively" };
    }

    private string UniqueDirectory(string preferred)
    {
        if (!Directory.Exists(preferred) && !File.Exists(preferred))
        {
            return preferred;
        }

        for (int suffix = 1; suffix < 100000; suffix++)
        {
            string candidate = preferred + "-" + suffix.ToString(CultureInfo.InvariantCulture);
            if (!Directory.Exists(candidate) && !File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new IOException("cannot allocate a unique folder name below " + this.TrashRoot);
    }

    private static string Timestamp()
    {
        return DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
    }
}
