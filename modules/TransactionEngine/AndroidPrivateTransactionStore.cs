using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace QuickSave.Transaction;

/// <summary>
/// Descriptor-relative POSIX implementation for an app-private Android/Linux transaction root.
/// Every traversed directory and file is opened with O_NOFOLLOW; generation moves are performed
/// relative to already-open directory descriptors with renameat2(RENAME_NOREPLACE).
/// </summary>
public sealed class AndroidPrivateTransactionStore : ITransactionStore, IDisposable
{
    private const int ORdonly = 0;
    private const int OWronly = 1;
    private const int ORdwr = 2;
    private const int OCreat = 0x40;
    private const int OExcl = 0x80;
    private const int ODirectory = 0x10000;
    private const int ONofollow = 0x20000;
    private const int ONonblock = 0x800;
    private const int OCloexec = 0x80000;
    private const int AtRemovedir = 0x200;
    private const int LockExclusive = 2;
    private const int LockNonBlocking = 4;
    private const int LockUnlock = 8;
    private const uint RenameNoReplace = 1;
    private const int EAgain = 11;
    private const int EExist = 17;
    private const int ENoent = 2;
    private const int ENotdir = 20;
    private const int ELoop = 40;
    private const int ESpipe = 29;

    private readonly string rootPath;
    private readonly SafeFd root;
    private bool disposed;

    public AndroidPrivateTransactionStore(string privateRoot)
    {
        if (string.IsNullOrWhiteSpace(privateRoot))
            throw new ArgumentException("A private app-storage root is required.", nameof(privateRoot));

        this.rootPath = Path.GetFullPath(privateRoot);
        Directory.CreateDirectory(this.rootPath);
        FileAttributes attributes = File.GetAttributes(this.rootPath);
        if ((attributes & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Transaction root must not be a symbolic link or reparse point.");

        int fd = Native.open(this.rootPath, ORdonly | ODirectory | OCloexec | ONofollow);
        if (fd < 0)
            ThrowNative("open transaction root");
        this.root = new SafeFd(fd);

        // Capability probing is non-destructive and fails closed. The backend still uses the
        // tested descriptor-relative primitives for its actual operations.
        this.Capabilities = PosixStorageCapabilityProbe.Probe(this.rootPath);
    }

    public TransactionCapabilities Capabilities { get; }

    public static string ComputeManifestSha256(string generationId, IReadOnlyDictionary<string, byte[]> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        var hashes = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in files.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            ValidateRelativePath(pair.Key);
            if (pair.Key is "READY" or "manifest.json" || pair.Value is null)
                throw new ArgumentException("Candidate contains a reserved path or null payload.", nameof(files));
            hashes.Add(pair.Key, Sha256(pair.Value));
        }

        byte[] canonical = JsonSerializer.SerializeToUtf8Bytes(new ManifestPayload(generationId, hashes));
        return Sha256(canonical);
    }

    public IDisposable? TryAcquireExclusiveLock(string slot, string transactionId)
    {
        ValidateSlot(slot);
        ValidateId(transactionId, TransactionContract.MaxTransactionIdLength);
        using SafeFd slotFd = this.OpenSlot(slot, create: true);
        int fd = Native.openat(slotFd.Value, "writer.lock", ORdwr | OCreat | OCloexec | ONofollow, 0x180);
        if (fd < 0)
            ThrowNative("open per-slot writer lock");

        var lease = new SafeFd(fd);
        if (Native.flock(fd, LockExclusive | LockNonBlocking) == 0)
            return new LockLease(lease);

        int error = Marshal.GetLastPInvokeError();
        lease.Dispose();
        if (error is EAgain or 35)
            return null;
        throw NativeException("acquire per-slot writer lock", error);
    }

    public TransactionStoreState Inspect(string slot)
    {
        ValidateSlot(slot);
        using SafeFd? slotFd = this.TryOpenSlot(slot);
        if (slotFd is null)
            return new TransactionStoreState(null, null, null, null, null, false, false);
        GenerationEvidence? active = ReadGeneration(slotFd.Value, "active");
        GenerationEvidence? previous = ReadGeneration(slotFd.Value, "previous");
        GenerationEvidence? staging = ReadGeneration(slotFd.Value, "staging");
        GenerationEvidence? retired = ReadGeneration(slotFd.Value, "retired");

        TransactionJournal? journal = null;
        bool journalUnreadable = EnumerateNames(slotFd.Value)
            .Any(name => name.StartsWith(".journal-", StringComparison.Ordinal) && name.EndsWith(".tmp", StringComparison.Ordinal));
        byte[]? journalBytes;
        try
        {
            journalBytes = TryReadFileAt(slotFd.Value, "journal.json");
            if (journalBytes is not null)
            {
                journal = JsonSerializer.Deserialize<TransactionJournal>(journalBytes);
                if (journal is null)
                    journalUnreadable = true;
            }
        }
        catch
        {
            journalUnreadable = true;
        }

        bool quarantinedJournal = false;
        using SafeFd? quarantine = TryOpenDirectoryAt(slotFd.Value, "quarantine");
        if (quarantine is not null)
            quarantinedJournal = EnumerateNames(quarantine.Value).Any(name => name.StartsWith("journal-", StringComparison.Ordinal));

        return new TransactionStoreState(active, previous, staging, retired, journal,
            journalUnreadable, quarantinedJournal);
    }

    public void StageCandidate(string slot, string transactionId, TransactionCandidate candidate)
    {
        ValidateSlot(slot);
        ValidateId(transactionId, TransactionContract.MaxTransactionIdLength);
        ArgumentNullException.ThrowIfNull(candidate);
        ValidateId(candidate.GenerationId, TransactionContract.MaxGenerationIdLength);
        if (candidate.Files is null || candidate.Files.Count == 0 ||
            candidate.Files.Count > TransactionContract.MaxCandidateFiles)
            throw new InvalidOperationException("Candidate file inventory is empty or exceeds the contract limit.");

        string computedHash = ComputeManifestSha256(candidate.GenerationId, candidate.Files);
        if (!string.Equals(computedHash, candidate.ManifestSha256, StringComparison.Ordinal))
            throw new InvalidOperationException("Candidate manifest SHA-256 does not match the canonical payload inventory.");

        using SafeFd slotFd = this.OpenSlot(slot, create: true);
        using SafeFd staging = OpenDirectoryAt(slotFd.Value, "staging", create: true);
        if (EnumerateNames(staging.Value).Count != 0)
            throw new IOException("Staging directory is not empty.");

        var fileHashes = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in candidate.Files.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            ValidateRelativePath(pair.Key);
            if (pair.Key is "READY" or "manifest.json" || pair.Value is null)
                throw new InvalidOperationException("Candidate contains a reserved path or null payload.");
            WriteRelativeFile(staging.Value, pair.Key, pair.Value);
            fileHashes.Add(pair.Key, Sha256(pair.Value));
        }

        byte[] manifest = JsonSerializer.SerializeToUtf8Bytes(
            new ManifestEnvelope(candidate.GenerationId, candidate.ManifestSha256, fileHashes));
        WriteFileAt(staging.Value, "manifest.json", manifest);
        // The seal is deliberately the final file written into staging.
        WriteFileAt(staging.Value, "READY",
            Encoding.UTF8.GetBytes(candidate.GenerationId + "\n" + candidate.ManifestSha256 + "\n"));
        SyncDirectory(staging.Value);
        SyncDirectory(slotFd.Value);
    }

    public void WriteJournalDurable(TransactionJournal journal)
    {
        ArgumentNullException.ThrowIfNull(journal);
        ValidateSlot(journal.Slot);
        ValidateId(journal.TransactionId, TransactionContract.MaxTransactionIdLength);
        using SafeFd slotFd = this.OpenSlot(journal.Slot, create: true);
        string tempName = ".journal-" + Guid.NewGuid().ToString("N") + ".tmp";
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(journal);
        WriteFileAt(slotFd.Value, tempName, bytes);
        if (Native.renameat2(slotFd.Value, tempName, slotFd.Value, "journal.json", 0) != 0)
        {
            int error = Marshal.GetLastPInvokeError();
            TryUnlinkAt(slotFd.Value, tempName, 0);
            throw NativeException("atomically replace transaction journal", error);
        }
        SyncDirectory(slotFd.Value);
    }

    public void DeleteJournalDurable(string slot, string transactionId)
    {
        ValidateSlot(slot);
        ValidateId(transactionId, TransactionContract.MaxTransactionIdLength);
        using SafeFd slotFd = this.OpenSlot(slot, create: true);
        byte[]? bytes = TryReadFileAt(slotFd.Value, "journal.json");
        if (bytes is null)
            return;
        TransactionJournal? current = JsonSerializer.Deserialize<TransactionJournal>(bytes);
        if (current is null || current.TransactionId != transactionId)
            throw new IOException("Refusing to delete a journal owned by another transaction.");
        if (Native.unlinkat(slotFd.Value, "journal.json", 0) != 0)
            ThrowNative("delete transaction journal");
        SyncDirectory(slotFd.Value);
    }

    public void MoveGeneration(string slot, TransactionArea source, TransactionArea destination,
        string transactionId, string expectedGenerationId)
    {
        ValidateSlot(slot);
        ValidateId(transactionId, TransactionContract.MaxTransactionIdLength);
        ValidateId(expectedGenerationId, TransactionContract.MaxGenerationIdLength);
        using SafeFd slotFd = this.OpenSlot(slot, create: true);
        GenerationEvidence? evidence = ReadGeneration(slotFd.Value, AreaName(source));
        if (evidence is null || evidence.GenerationId != expectedGenerationId)
            throw new IOException("Generation move source identity does not match the journal.");
        using SafeFd? destinationDirectory = TryOpenDirectoryAt(slotFd.Value, AreaName(destination));
        if (destinationDirectory is not null)
            throw new IOException("Generation move destination already exists.");

        MoveNoReplace(slotFd.Value, AreaName(source), slotFd.Value, AreaName(destination));
        SyncDirectory(slotFd.Value);
    }

    public void QuarantineGeneration(string slot, TransactionArea source, string transactionId,
        string reason, string expectedGenerationId)
    {
        ValidateSlot(slot);
        ValidateId(transactionId, TransactionContract.MaxTransactionIdLength);
        ValidateId(expectedGenerationId, TransactionContract.MaxGenerationIdLength);
        ValidateQuarantineToken(reason);
        using SafeFd slotFd = this.OpenSlot(slot, create: true);
        GenerationEvidence? evidence = ReadGeneration(slotFd.Value, AreaName(source));
        if (evidence is null || evidence.GenerationId != expectedGenerationId)
            throw new IOException("Generation quarantine source identity does not match the journal.");
        using SafeFd quarantine = OpenDirectoryAt(slotFd.Value, "quarantine", create: true);
        string name = QuarantineName(transactionId, source, reason, expectedGenerationId);
        MoveNoReplace(slotFd.Value, AreaName(source), quarantine.Value, name);
        SyncDirectory(slotFd.Value);
        SyncDirectory(quarantine.Value);
    }

    public bool IsGenerationQuarantined(string slot, string transactionId, TransactionArea originalArea,
        string reason, string expectedGenerationId)
    {
        ValidateSlot(slot);
        ValidateId(transactionId, TransactionContract.MaxTransactionIdLength);
        ValidateId(expectedGenerationId, TransactionContract.MaxGenerationIdLength);
        ValidateQuarantineToken(reason);
        using SafeFd slotFd = this.OpenSlot(slot, create: true);
        using SafeFd? quarantine = TryOpenDirectoryAt(slotFd.Value, "quarantine");
        if (quarantine is null)
            return false;
        using SafeFd? item = TryOpenDirectoryAt(quarantine.Value, QuarantineName(transactionId, originalArea, reason, expectedGenerationId));
        return item is not null;
    }

    public void RestoreQuarantinedGeneration(string slot, string transactionId,
        TransactionArea originalArea, string reason, string expectedGenerationId)
    {
        ValidateSlot(slot);
        ValidateId(transactionId, TransactionContract.MaxTransactionIdLength);
        ValidateId(expectedGenerationId, TransactionContract.MaxGenerationIdLength);
        ValidateQuarantineToken(reason);
        using SafeFd slotFd = this.OpenSlot(slot, create: true);
        using SafeFd quarantine = OpenDirectoryAt(slotFd.Value, "quarantine", create: true);
        string name = QuarantineName(transactionId, originalArea, reason, expectedGenerationId);
        using SafeFd? source = TryOpenDirectoryAt(quarantine.Value, name);
        if (source is null)
            throw new IOException("Quarantined generation evidence is missing.");
        using SafeFd? occupiedArea = TryOpenDirectoryAt(slotFd.Value, AreaName(originalArea));
        if (occupiedArea is not null)
            throw new IOException("Cannot restore quarantine over an occupied generation area.");

        MoveNoReplace(quarantine.Value, name, slotFd.Value, AreaName(originalArea));
        SyncDirectory(quarantine.Value);
        SyncDirectory(slotFd.Value);
    }

    public void DeleteRetiredGeneration(string slot, string transactionId, string expectedGenerationId)
    {
        ValidateSlot(slot);
        ValidateId(transactionId, TransactionContract.MaxTransactionIdLength);
        ValidateId(expectedGenerationId, TransactionContract.MaxGenerationIdLength);
        using SafeFd slotFd = this.OpenSlot(slot, create: true);
        using SafeFd? retired = TryOpenDirectoryAt(slotFd.Value, "retired");
        if (retired is null)
            return;
        GenerationEvidence? evidence = ReadGenerationFromDirectory(retired.Value, "retired");
        bool emptyCleanupRemainder = evidence?.GenerationId == "empty-retired" &&
            EnumerateNames(retired.Value).Count == 0;
        if (evidence is null || (evidence.GenerationId != expectedGenerationId && !emptyCleanupRemainder))
            throw new IOException("Refusing to delete retired generation with an unexpected identity.");

        // Preserve manifest and seal until every payload has been removed. If the process dies
        // mid-cleanup, recovery can still identify the retired generation and safely resume.
        DeleteDirectoryContents(retired.Value, preserveGenerationSeal: true);
        if (Native.unlinkat(slotFd.Value, "retired", AtRemovedir) != 0)
            ThrowNative("remove retired generation directory");
        SyncDirectory(slotFd.Value);
    }

    public void QuarantineUnreadableJournal(string slot, string recoveryId)
    {
        ValidateSlot(slot);
        ValidateId(recoveryId, TransactionContract.MaxTransactionIdLength);
        using SafeFd slotFd = this.OpenSlot(slot, create: true);
        using SafeFd quarantine = OpenDirectoryAt(slotFd.Value, "quarantine", create: true);
        string[] names = EnumerateNames(slotFd.Value)
            .Where(name => name == "journal.json" ||
                name.StartsWith(".journal-", StringComparison.Ordinal) &&
                name.EndsWith(".tmp", StringComparison.Ordinal))
            .ToArray();
        if (names.Length == 0)
            throw new IOException("No unreadable journal or orphan journal temporary file exists to quarantine.");

        foreach (string sourceName in names)
        {
            string destinationName = "journal-" + recoveryId + "-" +
                Guid.NewGuid().ToString("N") + ".evidence";
            MoveNoReplace(slotFd.Value, sourceName, quarantine.Value, destinationName);
        }
        SyncDirectory(slotFd.Value);
        SyncDirectory(quarantine.Value);
    }

    public void Dispose()
    {
        if (this.disposed)
            return;
        this.disposed = true;
        this.root.Dispose();
    }

    // Read-only lookup: absence is data, not a reason to create an empty slot directory.
    private SafeFd? TryOpenSlot(string slot)
    {
        ThrowIfDisposed();
        ValidateSlot(slot);
        int fd = Native.openat(this.root.Value, slot, ORdonly | ODirectory | OCloexec | ONofollow);
        if (fd >= 0)
            return new SafeFd(fd);
        int error = Marshal.GetLastPInvokeError();
        if (error == ENoent)
            return null;
        throw NativeException("inspect slot directory without following links", error);
    }

    private SafeFd OpenSlot(string slot, bool create)
    {
        ThrowIfDisposed();
        ValidateSlot(slot);
        if (create)
        {
            if (Native.mkdirat(this.root.Value, slot, 0x1C0) != 0 &&
                Marshal.GetLastPInvokeError() != EExist)
                ThrowNative("create slot directory");
            SyncDirectory(this.root.Value);
        }
        int fd = Native.openat(this.root.Value, slot, ORdonly | ODirectory | OCloexec | ONofollow);
        if (fd < 0)
            ThrowNative("open slot directory");
        return new SafeFd(fd);
    }

    private static GenerationEvidence? ReadGeneration(int slotFd, string areaName)
    {
        using SafeFd? area = TryOpenDirectoryAt(slotFd, areaName);
        return area is null ? null : ReadGenerationFromDirectory(area.Value, areaName);
    }

    private static GenerationEvidence ReadGenerationFromDirectory(int areaFd, string areaName)
    {
        byte[]? manifestBytes = TryReadFileAt(areaFd, "manifest.json");
        if (manifestBytes is null)
        {
            if (EnumerateNames(areaFd).Count == 0)
                return new GenerationEvidence("empty-" + areaName, Sha256(Array.Empty<byte>()),
                    false, false, "empty directory remains after interrupted cleanup");
            return DamagedEvidence(areaName, Array.Empty<byte>(), "generation manifest is missing");
        }

        ManifestEnvelope? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<ManifestEnvelope>(manifestBytes);
        }
        catch (JsonException)
        {
            return DamagedEvidence(areaName, manifestBytes, "generation manifest is unreadable");
        }

        if (manifest is null || !ValidId(manifest.GenerationId, TransactionContract.MaxGenerationIdLength) ||
            !ValidSha256(manifest.ManifestSha256) || manifest.Files is null ||
            manifest.Files.Count == 0 || manifest.Files.Count > TransactionContract.MaxCandidateFiles)
            return DamagedEvidence(areaName, manifestBytes, "generation manifest header is invalid");

        bool inventoryValid = true;
        string error = string.Empty;
        var expected = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in manifest.Files)
        {
            if (!ValidRelativePath(pair.Key) || pair.Key is "READY" or "manifest.json" || !ValidSha256(pair.Value))
            {
                inventoryValid = false;
                error = "generation manifest contains an unsafe path or invalid hash";
                break;
            }
            expected[pair.Key] = pair.Value;
        }

        if (inventoryValid)
        {
            try
            {
                var actualFiles = new SortedSet<string>(StringComparer.Ordinal);
                CollectFiles(areaFd, string.Empty, actualFiles);
                actualFiles.Remove("manifest.json");
                actualFiles.Remove("READY");
                if (!actualFiles.SetEquals(expected.Keys))
                {
                    inventoryValid = false;
                    error = "generation payload inventory does not match its manifest";
                }
                else
                {
                    foreach (var pair in expected)
                    {
                        byte[] payload = ReadRelativeFile(areaFd, pair.Key);
                        if (!string.Equals(Sha256(payload), pair.Value, StringComparison.Ordinal))
                        {
                            inventoryValid = false;
                            error = "payload SHA-256 mismatch: " + pair.Key;
                            break;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                inventoryValid = false;
                error = "generation payload could not be verified: " + ex.Message;
            }
        }

        string canonicalHash = Sha256(JsonSerializer.SerializeToUtf8Bytes(
            new ManifestPayload(manifest.GenerationId, expected)));
        bool canonicalValid = string.Equals(canonicalHash, manifest.ManifestSha256, StringComparison.Ordinal);
        byte[]? ready = TryReadFileAt(areaFd, "READY");
        string expectedSeal = manifest.GenerationId + "\n" + manifest.ManifestSha256 + "\n";
        bool sealedGeneration = ready is not null &&
            string.Equals(Encoding.UTF8.GetString(ready), expectedSeal, StringComparison.Ordinal);
        bool valid = inventoryValid && canonicalValid && sealedGeneration;
        if (!canonicalValid) error = "canonical manifest SHA-256 mismatch";
        else if (!sealedGeneration) error = "generation seal is missing or invalid";

        return new GenerationEvidence(manifest.GenerationId, manifest.ManifestSha256,
            sealedGeneration, valid, error);
    }

    private static GenerationEvidence DamagedEvidence(string areaName, byte[] evidence, string error)
    {
        string suffix = Sha256(evidence)[..24];
        return new GenerationEvidence("damaged-" + areaName + "-" + suffix,
            Sha256(evidence), false, false, error);
    }

    private static void CollectFiles(int directoryFd, string prefix, SortedSet<string> files)
    {
        foreach (string name in EnumerateNames(directoryFd))
        {
            string relative = prefix.Length == 0 ? name : prefix + "/" + name;
            int childDir = Native.openat(directoryFd, name, ORdonly | ODirectory | OCloexec | ONofollow);
            if (childDir >= 0)
            {
                using var child = new SafeFd(childDir);
                CollectFiles(child.Value, relative, files);
                continue;
            }

            int error = Marshal.GetLastPInvokeError();
            if (error != ENotdir)
                throw NativeException("resolve generation entry without following links", error);
            int childFile = OpenPayloadFileAt(directoryFd, name);
            Native.close(childFile);
            files.Add(relative);
        }
    }

    private static void DeleteDirectoryContents(int directoryFd, bool preserveGenerationSeal = false)
    {
        string[] names = EnumerateNames(directoryFd).ToArray();
        foreach (string name in names)
        {
            if (preserveGenerationSeal && name is "READY" or "manifest.json")
                continue;
            DeleteEntryAt(directoryFd, name);
        }

        if (preserveGenerationSeal)
        {
            // READY is removed before manifest. A restart between these two unlinks still has
            // the manifest identity; a restart after both sees an empty, safely removable dir.
            foreach (string sealName in new[] { "READY", "manifest.json" })
            {
                if (!names.Contains(sealName, StringComparer.Ordinal))
                    continue;
                int sealFd = Native.openat(directoryFd, sealName, ORdonly | OCloexec | ONofollow);
                if (sealFd < 0)
                    ThrowNative("open retired generation seal for cleanup");
                Native.close(sealFd);
                if (Native.unlinkat(directoryFd, sealName, 0) != 0)
                    ThrowNative("remove retired generation seal");
                if (sealName == "READY")
                    SyncDirectory(directoryFd);
            }
        }
        SyncDirectory(directoryFd);
    }

    private static void DeleteEntryAt(int directoryFd, string name)
    {
        int childDir = Native.openat(directoryFd, name, ORdonly | ODirectory | OCloexec | ONofollow);
        if (childDir >= 0)
        {
            using var child = new SafeFd(childDir);
            DeleteDirectoryContents(child.Value);
            if (Native.unlinkat(directoryFd, name, AtRemovedir) != 0)
                ThrowNative("remove nested generation directory");
            return;
        }

        int error = Marshal.GetLastPInvokeError();
        if (error != ENotdir)
            throw NativeException("resolve retired entry without following links", error);
        int childFile = OpenPayloadFileAt(directoryFd, name);
        Native.close(childFile);
        if (Native.unlinkat(directoryFd, name, 0) != 0)
            ThrowNative("remove retired payload");
    }

    private static List<string> EnumerateNames(int directoryFd)
    {
        if (IntPtr.Size != 8)
            throw new PlatformNotSupportedException("Descriptor enumeration currently requires a 64-bit Android/Linux runtime.");
        int duplicate = Native.openat(directoryFd, ".", ORdonly | ODirectory | OCloexec | ONofollow);
        if (duplicate < 0)
            ThrowNative("duplicate directory descriptor for enumeration");
        IntPtr stream = Native.fdopendir(duplicate);
        if (stream == IntPtr.Zero)
        {
            int error = Marshal.GetLastPInvokeError();
            Native.close(duplicate);
            throw NativeException("open directory stream", error);
        }

        var names = new List<string>();
        try
        {
            while (true)
            {
                // readdir returns null both at end-of-directory and on error. Clear errno
                // before each call so an I/O/descriptor failure cannot look like a clean EOF.
                Marshal.SetLastPInvokeError(0);
                IntPtr entry = Native.readdir(stream);
                if (entry == IntPtr.Zero)
                {
                    int error = Marshal.GetLastPInvokeError();
                    if (error != 0)
                        throw NativeException("enumerate transaction directory", error);
                    break;
                }
                // On the supported 64-bit Linux/Bionic ABI, d_name begins after ino64_t,
                // off64_t, reclen and type (8 + 8 + 2 + 1 bytes).
                string? name = Marshal.PtrToStringUTF8(IntPtr.Add(entry, 19));
                if (!string.IsNullOrEmpty(name) && name is not "." and not "..")
                    names.Add(name);
            }
        }
        finally
        {
            Native.closedir(stream);
        }
        return names;
    }

    // O_NONBLOCK prevents a corrupted FIFO payload from hanging Inspect/Recover. lseek
    // distinguishes regular seekable files from FIFOs/sockets before FileStream can read them.
    private static int OpenPayloadFileAt(int directoryFd, string name)
    {
        int fd = Native.openat(directoryFd, name, ORdonly | OCloexec | ONofollow | ONonblock);
        if (fd < 0)
            ThrowNative("open payload without following links or blocking on special files");
        if (Native.lseek(fd, 0, 1) < 0)
        {
            int error = Marshal.GetLastPInvokeError();
            Native.close(fd);
            if (error == ESpipe)
                throw new IOException("Transaction payload is not a regular seekable file.");
            throw NativeException("validate seekable transaction payload", error);
        }
        return fd;
    }

    private static byte[]? TryReadFileAt(int directoryFd, string name)
    {
        int fd = Native.openat(directoryFd, name, ORdonly | OCloexec | ONofollow | ONonblock);
        if (fd < 0)
        {
            int error = Marshal.GetLastPInvokeError();
            if (error == ENoent)
                return null;
            throw NativeException("open file without following links or blocking on special files", error);
        }

        if (Native.lseek(fd, 0, 1) < 0)
        {
            int error = Marshal.GetLastPInvokeError();
            Native.close(fd);
            if (error == ESpipe)
                throw new IOException("Transaction payload is not a regular seekable file.");
            throw NativeException("validate seekable transaction payload", error);
        }

        using var handle = new SafeFileHandle((IntPtr)fd, ownsHandle: true);
        using var stream = new FileStream(handle, FileAccess.Read, 81920, isAsync: false);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    private static byte[] ReadRelativeFile(int directoryFd, string relativePath)
    {
        using var parent = OpenRelativeParent(directoryFd, relativePath, create: false, out string leaf);
        byte[]? bytes = TryReadFileAt(parent.Value, leaf);
        return bytes ?? throw new FileNotFoundException("Generation payload is missing.", relativePath);
    }

    private static void WriteRelativeFile(int directoryFd, string relativePath, byte[] bytes)
    {
        using var parent = OpenRelativeParent(directoryFd, relativePath, create: true, out string leaf);
        WriteFileAt(parent.Value, leaf, bytes);
    }

    private static void WriteFileAt(int directoryFd, string name, byte[] bytes)
    {
        int fd = Native.openat(directoryFd, name, OWronly | OCreat | OExcl | OCloexec | ONofollow, 0x180);
        if (fd < 0)
            ThrowNative("create file without following links");
        using (var handle = new SafeFileHandle((IntPtr)fd, ownsHandle: true))
        using (var stream = new FileStream(handle, FileAccess.Write, 81920, isAsync: false))
        {
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
        }
        SyncDirectory(directoryFd);
    }

    private static SafeFd OpenRelativeParent(int directoryFd, string relativePath, bool create, out string leaf)
    {
        ValidateRelativePath(relativePath);
        string[] segments = relativePath.Split('/');
        leaf = segments[^1];
        int duplicate = Native.openat(directoryFd, ".", ORdonly | ODirectory | OCloexec | ONofollow);
        if (duplicate < 0)
            ThrowNative("duplicate base directory descriptor");
        var current = new SafeFd(duplicate);

        for (int i = 0; i < segments.Length - 1; i++)
        {
            if (create)
            {
                if (Native.mkdirat(current.Value, segments[i], 0x1C0) == 0)
                    SyncDirectory(current.Value);
                else if (Marshal.GetLastPInvokeError() != EExist)
                {
                    current.Dispose();
                    ThrowNative("create nested payload directory");
                }
            }
            int next = Native.openat(current.Value, segments[i], ORdonly | ODirectory | OCloexec | ONofollow);
            if (next < 0)
            {
                current.Dispose();
                ThrowNative("open nested payload directory without following links");
            }
            current.Dispose();
            current = new SafeFd(next);
        }
        return current;
    }

    private static SafeFd OpenDirectoryAt(int parentFd, string name, bool create)
    {
        if (create)
        {
            if (Native.mkdirat(parentFd, name, 0x1C0) == 0)
                SyncDirectory(parentFd);
            else if (Marshal.GetLastPInvokeError() != EExist)
                ThrowNative("create transaction directory");
        }
        int fd = Native.openat(parentFd, name, ORdonly | ODirectory | OCloexec | ONofollow);
        if (fd < 0)
            ThrowNative("open transaction directory without following links");
        return new SafeFd(fd);
    }

    private static SafeFd? TryOpenDirectoryAt(int parentFd, string name)
    {
        int fd = Native.openat(parentFd, name, ORdonly | ODirectory | OCloexec | ONofollow);
        if (fd >= 0)
            return new SafeFd(fd);
        int error = Marshal.GetLastPInvokeError();
        if (error == ENoent)
            return null;
        throw NativeException("inspect transaction directory without following links", error);
    }

    private static void MoveNoReplace(int sourceParentFd, string sourceName, int destinationParentFd, string destinationName)
    {
        if (Native.renameat2(sourceParentFd, sourceName, destinationParentFd, destinationName, RenameNoReplace) != 0)
            ThrowNative("atomic no-replace directory move");
    }

    private static void SyncDirectory(int directoryFd)
    {
        if (Native.fsync(directoryFd) != 0)
            ThrowNative("fsync transaction directory metadata");
    }

    private static void TryUnlinkAt(int directoryFd, string name, int flags)
    {
        if (Native.unlinkat(directoryFd, name, flags) != 0 && Marshal.GetLastPInvokeError() != ENoent)
            ThrowNative("cleanup temporary transaction file");
    }

    private static string QuarantineName(string transactionId, TransactionArea area, string reason, string generationId) =>
        transactionId + "-" + AreaName(area) + "-" + reason + "-" + generationId;

    private static string AreaName(TransactionArea area) => area switch
    {
        TransactionArea.Active => "active",
        TransactionArea.Previous => "previous",
        TransactionArea.Staging => "staging",
        TransactionArea.Retired => "retired",
        _ => throw new ArgumentOutOfRangeException(nameof(area))
    };

    private static void ValidateSlot(string slot) => ValidateId(slot, TransactionContract.MaxSlotLength);
    private static void ValidateQuarantineToken(string value)
    {
        if (!ValidId(value, 96))
            throw new ArgumentException("Invalid quarantine reason.", nameof(value));
    }

    private static void ValidateId(string value, int maxLength)
    {
        if (!ValidId(value, maxLength))
            throw new ArgumentException("Invalid transaction storage identifier.");
    }

    private static bool ValidId(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maxLength || value is "." or "..")
            return false;
        return value.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '-' or '.');
    }

    private static void ValidateRelativePath(string path)
    {
        if (!ValidRelativePath(path))
            throw new ArgumentException("Unsafe relative transaction payload path.", nameof(path));
    }

    private static bool ValidRelativePath(string? path)
    {
        if (string.IsNullOrEmpty(path) || path.Length > TransactionContract.MaxRelativePathLength ||
            path[0] == '/' || path.Contains('\\') || path.Contains(':') || path.Contains('\0'))
            return false;
        return path.Split('/').All(part => part.Length > 0 && part is not "." and not "..");
    }

    private static bool ValidSha256(string? value) =>
        value is { Length: 64 } && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private void ThrowIfDisposed()
    {
        if (this.disposed)
            throw new ObjectDisposedException(nameof(AndroidPrivateTransactionStore));
    }

    private static void ThrowNative(string operation) =>
        throw NativeException(operation, Marshal.GetLastPInvokeError());

    private static IOException NativeException(string operation, int error) =>
        new(operation + " failed (errno=" + error.ToString(System.Globalization.CultureInfo.InvariantCulture) + ").");

    private sealed record ManifestPayload(string GenerationId, SortedDictionary<string, string> Files);
    private sealed record ManifestEnvelope(string GenerationId, string ManifestSha256, SortedDictionary<string, string> Files);

    private sealed class SafeFd(int value) : IDisposable
    {
        public int Value { get; } = value;
        private bool closed;
        public void Dispose()
        {
            if (this.closed) return;
            this.closed = true;
            Native.close(this.Value);
        }
    }

    private sealed class LockLease(SafeFd handle) : IDisposable
    {
        private SafeFd? handle = handle;
        public void Dispose()
        {
            SafeFd? current = Interlocked.Exchange(ref this.handle, null);
            if (current is null) return;
            Native.flock(current.Value, LockUnlock);
            current.Dispose();
        }
    }

    private static class Native
    {
        [DllImport("libc", EntryPoint = "open", SetLastError = true)]
        internal static extern int open(string path, int flags);
        [DllImport("libc", EntryPoint = "openat", SetLastError = true)]
        internal static extern int openat(int dirfd, string path, int flags);
        [DllImport("libc", EntryPoint = "openat", SetLastError = true)]
        internal static extern int openat(int dirfd, string path, int flags, int mode);
        [DllImport("libc", EntryPoint = "mkdirat", SetLastError = true)]
        internal static extern int mkdirat(int dirfd, string path, int mode);
        [DllImport("libc", EntryPoint = "renameat2", SetLastError = true)]
        internal static extern int renameat2(int olddirfd, string oldpath, int newdirfd, string newpath, uint flags);
        [DllImport("libc", EntryPoint = "unlinkat", SetLastError = true)]
        internal static extern int unlinkat(int dirfd, string path, int flags);
        [DllImport("libc", EntryPoint = "fsync", SetLastError = true)]
        internal static extern int fsync(int fd);
        [DllImport("libc", EntryPoint = "flock", SetLastError = true)]
        internal static extern int flock(int fd, int operation);
        [DllImport("libc", EntryPoint = "fdopendir", SetLastError = true)]
        internal static extern IntPtr fdopendir(int fd);
        [DllImport("libc", EntryPoint = "readdir", SetLastError = true)]
        internal static extern IntPtr readdir(IntPtr directory);
        [DllImport("libc", EntryPoint = "closedir", SetLastError = true)]
        internal static extern int closedir(IntPtr directory);
        [DllImport("libc", EntryPoint = "lseek", SetLastError = true)]
        internal static extern long lseek(int fd, long offset, int whence);
        [DllImport("libc", EntryPoint = "close", SetLastError = true)]
        internal static extern int close(int fd);
    }
}
