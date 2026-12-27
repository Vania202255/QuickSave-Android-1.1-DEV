using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace QuickSave.Core;

/// <summary>One Farm Type Manager sidecar file captured at quick-save time.</summary>
internal sealed class FtmManifestEntry
{
    /// <summary>Mod directory relative to the Mods root (forward slashes), or "." for the root itself.</summary>
    public string Owner { get; set; } = ".";

    /// <summary>File name inside <c>&lt;owner&gt;/data</c>; always ends with <c>_QuickSave_SaveData.save</c>.</summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>Storage path relative to the generation directory (always <c>ftm/files/&lt;n&gt;.bin</c>).</summary>
    public string Stored { get; set; } = string.Empty;

    public long Size { get; set; }

    public string Sha256 { get; set; } = string.Empty;
}

internal sealed class FtmSidecarBaselineEntry
{
    public bool Exists { get; }
    public long LastWriteUtcTicks { get; }
    public long Size { get; }
    public string Sha256 { get; }

    public FtmSidecarBaselineEntry(bool exists, long lastWriteUtcTicks, long size, string sha256)
    {
        this.Exists = exists;
        this.LastWriteUtcTicks = lastWriteUtcTicks;
        this.Size = size;
        this.Sha256 = sha256 ?? string.Empty;
    }
}

internal sealed class FtmSidecarBaseline
{
    public Dictionary<string, FtmSidecarBaselineEntry> Entries { get; } =
        new Dictionary<string, FtmSidecarBaselineEntry>(StringComparer.Ordinal);
}

internal sealed class FtmSidecarSet
{
    public List<FtmManifestEntry> Entries { get; } = new List<FtmManifestEntry>();

    /// <summary>Raw bytes for each entry, parallel to <see cref="Entries"/>.</summary>
    public List<byte[]> Payloads { get; } = new List<byte[]>();

    public List<string> MissingOwners { get; } = new List<string>();

    public List<string> UnchangedOwners { get; } = new List<string>();

    public bool IsEmpty => this.Entries.Count == 0;

    public void Add(string owner, string fileName, byte[] bytes)
    {
        this.Entries.Add(new FtmManifestEntry
        {
            Owner = owner,
            FileName = fileName,
            Stored = FtmSidecarStore.StoredPathFor(this.Entries.Count),
            Size = bytes.LongLength,
            Sha256 = Hashing.Sha256Hex(bytes),
        });
        this.Payloads.Add(bytes);
    }
}

/// <summary>
/// Captures, stores and restores Farm Type Manager's <c>*_QuickSave_SaveData.save</c>
/// sidecar files. FTM only writes those files while the QuickSave API reports
/// <c>IsSaving</c>/<c>IsLoading</c>; they contain FTM's own mid-day state (protected
/// spawns, expiry trackers) that cannot live inside the vanilla save XML.
/// </summary>
internal static class FtmSidecarStore
{
    public const string OwnerRoot = ".";
    public const string Suffix = "_QuickSave_SaveData.save";
    public const string ManifestRelPath = "ftm/sidecars.kv";
    public const string FilesRelDir = "ftm/files";
    public const string FtmUniqueId = "Esca.FarmTypeManager";
    private const int MaxScanDepth = 3;
    private const int MaxManifestEntries = 512;

    /// <summary>
    /// Finds Farm Type Manager's own folder and its content pack folders below
    /// <paramref name="modsRoot"/>. Returns owners relative to the Mods root in a stable order.
    /// </summary>
    public static List<string> FindFtmOwners(string modsRoot, bool diagnostics)
    {
        var owners = new List<string>();
        if (string.IsNullOrWhiteSpace(modsRoot) || !Directory.Exists(modsRoot))
        {
            return owners;
        }

        string fullRoot = Path.GetFullPath(modsRoot);
        ScanForFtm(fullRoot, fullRoot, 0, owners, diagnostics);
        owners.Sort(StringComparer.Ordinal);
        return owners;
    }

    private static void ScanForFtm(string modsRoot, string directory, int depth, List<string> owners, bool diagnostics)
    {
        string manifestPath = Path.Combine(directory, "manifest.json");
        if (File.Exists(manifestPath))
        {
            string? owner = ClassifyModDirectory(modsRoot, directory, manifestPath, diagnostics);
            if (owner != null)
            {
                owners.Add(owner);
                ModLog.Debug(diagnostics, "FTM owner detected: " + owner + " (manifest=" + manifestPath + ")");
                if (owner == OwnerRoot)
                {
                    ModLog.Warn("An FTM or FTM content-pack manifest is located directly in the Mods root. SMAPI requires each mod/content pack in its own subfolder; continuing the root scan to find nested FTM folders.");
                }
            }

            // A normal nested manifest marks a mod root; don't descend into its private folders.
            // The Mods root is different: a misplaced manifest there must not hide correctly
            // nested mods such as Mods/FarmTypeManager from the FTM sidecar scanner.
            if (!string.Equals(Path.GetFullPath(directory), Path.GetFullPath(modsRoot), StringComparison.Ordinal))
            {
                return;
            }
        }

        if (depth >= MaxScanDepth)
        {
            return;
        }

        try
        {
            foreach (string child in Directory.EnumerateDirectories(directory))
            {
                string name = Path.GetFileName(child);
                if (name.Length == 0 || name[0] == '.' || string.Equals(name, "QuickSaveAndroid", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                ScanForFtm(modsRoot, child, depth + 1, owners, diagnostics);
            }
        }
        catch (Exception ex)
        {
            ModLog.Warn("FTM scan could not enumerate '" + directory + "': " + ex.Message);
        }
    }

    // SMAPI content-pack manifests may contain trailing commas. Keep the same
    // manifest parsing contract for discovery and runtime owner resolution.
    internal static JsonDocument ReadManifest(string manifestPath)
    {
        return JsonDocument.Parse(
            File.ReadAllText(manifestPath, Encoding.UTF8),
            new JsonDocumentOptions { AllowTrailingCommas = true });
    }

    private static string? ClassifyModDirectory(string modsRoot, string directory, string manifestPath, bool diagnostics)
    {
        try
        {
            using JsonDocument manifest = ReadManifest(manifestPath);
            JsonElement root = manifest.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                ModLog.Debug(diagnostics, "FTM manifest ignored (root is not a JSON object): " + manifestPath);
                return null;
            }

            // Only the manifest's own UniqueID and its direct ContentPackFor target
            // identify an FTM owner. A dependency or arbitrary nested JSON property
            // mentioning Esca.FarmTypeManager must never make an unrelated mod an owner.
            bool isFtmItself =
                root.TryGetProperty("UniqueID", out JsonElement uniqueId)
                && uniqueId.ValueKind == JsonValueKind.String
                && string.Equals(uniqueId.GetString(), FtmUniqueId, StringComparison.OrdinalIgnoreCase);

            bool isFtmContentPack = false;
            if (root.TryGetProperty("ContentPackFor", out JsonElement contentPackFor)
                && contentPackFor.ValueKind == JsonValueKind.Object
                && contentPackFor.TryGetProperty("UniqueID", out JsonElement parentUniqueId)
                && parentUniqueId.ValueKind == JsonValueKind.String)
            {
                isFtmContentPack = string.Equals(parentUniqueId.GetString(), FtmUniqueId, StringComparison.OrdinalIgnoreCase);
            }

            if (!isFtmItself && !isFtmContentPack)
            {
                string uniqueIdValue = root.TryGetProperty("UniqueID", out JsonElement ownId) && ownId.ValueKind == JsonValueKind.String
                    ? ownId.GetString() ?? "<empty>"
                    : "<missing-or-invalid>";
                string contentPackTarget = root.TryGetProperty("ContentPackFor", out JsonElement packFor)
                    && packFor.ValueKind == JsonValueKind.Object
                    && packFor.TryGetProperty("UniqueID", out JsonElement packId)
                    && packId.ValueKind == JsonValueKind.String
                    ? packId.GetString() ?? "<empty>"
                    : "<missing-or-invalid>";
                ModLog.Debug(diagnostics, "FTM manifest ignored (not an FTM owner): " + manifestPath
                    + " [UniqueID=" + uniqueIdValue + ", ContentPackFor.UniqueID=" + contentPackTarget + "]");
                return null;
            }

            string relative = Path.GetRelativePath(modsRoot, directory);
            if (relative == ".")
                return OwnerRoot;

            string manifestRelative = relative.Replace('\\', '/');
            if (!FileOps.IsSafeRelativePath(manifestRelative, allowSeparators: true))
                return null;

            return manifestRelative;
        }
        catch (Exception ex)
        {
            // A malformed or unreadable manifest cannot establish ownership. Keep the
            // scan fail-closed, but preserve the exact failure in diagnostics so an
            // inaccessible root is not indistinguishable from a valid non-owner tree.
            ModLog.Debug(diagnostics, "FTM manifest could not be classified: " + manifestPath
                + " (" + ex.GetType().Name + ": " + ex.Message + ")");
            return null;
        }
    }

    public static string StoredPathFor(int index)
    {
        return FilesRelDir + "/" + index.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".bin";
    }

    /// <summary>
    /// Reads every live <c>*_QuickSave_SaveData.save</c> file from each owner's <c>data</c> folder.
    /// </summary>
    /// <summary>
    /// Records the exact current-save sidecar state before FTM's SavingEvent. FTM's
    /// documented QuickSave handler rewrites each active FarmData sidecar via
    /// File.WriteAllText; a later timestamp/hash comparison distinguishes a fresh
    /// active-owner write from a stale file left by an inactive content pack.
    /// </summary>
    public static FtmSidecarBaseline CaptureBaseline(string modsRoot, IEnumerable<string> owners, string expectedFileName, bool diagnostics)
    {
        if (string.IsNullOrWhiteSpace(modsRoot))
            throw new InvalidOperationException("the Mods root is unavailable for FTM sidecar baseline capture");
        if (!IsValidSidecarFileName(expectedFileName))
            throw new InvalidOperationException("the expected current-save FTM sidecar filename is invalid");

        var baseline = new FtmSidecarBaseline();
        foreach (string owner in owners.Distinct(StringComparer.Ordinal).OrderBy(o => o, StringComparer.Ordinal))
        {
            string file = Path.Combine(ResolveOwnerDir(modsRoot, owner), "data", expectedFileName);
            if (!File.Exists(file))
            {
                baseline.Entries.Add(owner, new FtmSidecarBaselineEntry(false, 0, 0, string.Empty));
                ModLog.Debug(diagnostics, "FTM sidecar baseline: owner='" + owner + "' current-save file is absent.");
                continue;
            }

            FileAttributes attributes = File.GetAttributes(file);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("FTM current-save sidecar is a symlink/reparse point: " + file);

            byte[] bytes = File.ReadAllBytes(file);
            baseline.Entries.Add(owner, new FtmSidecarBaselineEntry(
                true,
                File.GetLastWriteTimeUtc(file).Ticks,
                bytes.LongLength,
                Hashing.Sha256Hex(bytes)));
            ModLog.Debug(diagnostics, "FTM sidecar baseline: owner='" + owner + "' exists=true size="
                + bytes.LongLength.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + " lastWriteUtcTicks=" + File.GetLastWriteTimeUtc(file).Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".");
        }

        return baseline;
    }

    public static FtmSidecarSet CaptureLive(string modsRoot, IEnumerable<string> owners, string expectedFileName, bool diagnostics)
    {
        return CaptureLive(modsRoot, owners, expectedFileName, null, diagnostics);
    }

    /// <summary>
    /// Captures only sidecars that FTM actually rewrote during the current SavingEvent.
    /// A sidecar unchanged from the pre-event baseline is treated as an inactive/stale
    /// owner file, not as proof that the active FarmData entry was captured.
    /// </summary>
    public static FtmSidecarSet CaptureLive(
        string modsRoot,
        IEnumerable<string> owners,
        string expectedFileName,
        FtmSidecarBaseline? baseline,
        bool diagnostics)
    {
        var set = new FtmSidecarSet();
        if (string.IsNullOrWhiteSpace(modsRoot))
            return set;
        if (!IsValidSidecarFileName(expectedFileName))
            throw new InvalidOperationException("the expected current-save FTM sidecar filename is invalid");

        foreach (string owner in owners.Distinct(StringComparer.Ordinal).OrderBy(o => o, StringComparer.Ordinal))
        {
            FtmSidecarBaselineEntry? before = null;
            if (baseline != null && !baseline.Entries.TryGetValue(owner, out before))
                throw new InvalidOperationException("FTM sidecar baseline is missing owner '" + owner + "'.");

            string ownerDir = ResolveOwnerDir(modsRoot, owner);
            string dataDir = Path.Combine(ownerDir, "data");
            if (!Directory.Exists(dataDir))
            {
                set.MissingOwners.Add(owner);
                ModLog.Debug(diagnostics, "FTM sidecar data folder is missing for owner '" + owner + "': " + dataDir);
                continue;
            }

            string file = Path.Combine(dataDir, expectedFileName);
            if (!File.Exists(file))
            {
                set.MissingOwners.Add(owner);
                ModLog.Debug(diagnostics, "FTM current-save sidecar was not written for owner '" + owner + "': " + file);
                continue;
            }

            FileAttributes attributes = File.GetAttributes(file);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("FTM current-save sidecar is a symlink/reparse point: " + file);

            byte[] bytes = File.ReadAllBytes(file);
            long lastWriteTicks = File.GetLastWriteTimeUtc(file).Ticks;
            string sha256 = Hashing.Sha256Hex(bytes);

            if (baseline != null && before != null && before.Exists
                && before.LastWriteUtcTicks == lastWriteTicks
                && before.Size == bytes.LongLength
                && string.Equals(before.Sha256, sha256, StringComparison.Ordinal))
            {
                set.UnchangedOwners.Add(owner);
                ModLog.Debug(diagnostics, "FTM sidecar unchanged during SavingEvent; treated as inactive/stale owner: " + owner);
                continue;
            }

            if (baseline != null)
            {
                if (bytes.Length == 0)
                    throw new InvalidDataException("FTM wrote an empty current-save sidecar for owner '" + owner + "'.");
                try
                {
                    using JsonDocument document = JsonDocument.Parse(Encoding.UTF8.GetString(bytes));
                    if (document.RootElement.ValueKind != JsonValueKind.Object)
                        throw new InvalidDataException("FTM current-save sidecar root is not a JSON object for owner '" + owner + "'.");
                }
                catch (JsonException ex)
                {
                    throw new InvalidDataException("FTM wrote malformed JSON for owner '" + owner + "'.", ex);
                }
            }

            set.Add(owner, expectedFileName, bytes);
            ModLog.Debug(diagnostics, "FTM sidecar captured as freshly written: " + owner + " data/" + expectedFileName
                + " (" + bytes.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + " bytes).");
        }

        return set;
    }

    public static byte[] BuildManifest(FtmSidecarSet set)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["format"] = "1",
            ["kind"] = "ftm-sidecars",
            ["count"] = set.Entries.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        for (int index = 0; index < set.Entries.Count; index++)
        {
            FtmManifestEntry entry = set.Entries[index];
            string prefix = "m" + index.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".";
            values[prefix + "owner"] = entry.Owner;
            values[prefix + "file"] = entry.FileName;
            values[prefix + "stored"] = entry.Stored;
            values[prefix + "size"] = entry.Size.ToString(System.Globalization.CultureInfo.InvariantCulture);
            values[prefix + "sha256"] = entry.Sha256;
        }

        return KeyValueFile.SerializeToBytes(values);
    }

    /// <summary>Writes the sidecar payloads and manifest below a generation directory.</summary>
    public static void WriteToGeneration(string generationDir, FtmSidecarSet set, bool diagnostics)
    {
        if (set.Entries.Count != set.Payloads.Count)
        {
            throw new InvalidOperationException("FTM sidecar set is inconsistent");
        }

        // Always write a manifest (even when empty) so READY can seal the exact sidecar set.
        for (int index = 0; index < set.Entries.Count; index++)
        {
            FtmManifestEntry entry = set.Entries[index];
            string expectedStored = StoredPathFor(index);
            if (!string.Equals(entry.Stored, expectedStored, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("unexpected FTM stored path");
            }

            string target = FileOps.ResolveUnder(generationDir, expectedStored);
            FileOps.WriteAllBytesDurable(target, set.Payloads[index]);
        }

        byte[] manifest = BuildManifest(set);
        FileOps.WriteAllBytesDurable(FileOps.ResolveUnder(generationDir, ManifestRelPath), manifest);
        ModLog.Debug(diagnostics, "FTM sidecar manifest written: " + set.Entries.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + " file(s)");
    }

    public static List<FtmManifestEntry> ParseManifest(byte[] manifestBytes)
    {
        Dictionary<string, string> values = KeyValueFile.Parse(manifestBytes);
        if (KeyValueFile.Get(values, "format") != "1" || KeyValueFile.Get(values, "kind") != "ftm-sidecars")
        {
            throw new FormatException("unsupported FTM sidecar manifest");
        }

        int count = KeyValueFile.GetInt(values, "count", -1);
        if (count < 0 || count > MaxManifestEntries)
        {
            throw new FormatException("invalid FTM sidecar count");
        }

        var entries = new List<FtmManifestEntry>(count);
        for (int index = 0; index < count; index++)
        {
            string prefix = "m" + index.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".";
            var entry = new FtmManifestEntry
            {
                Owner = KeyValueFile.Require(values, prefix + "owner"),
                FileName = KeyValueFile.Require(values, prefix + "file"),
                Stored = KeyValueFile.Require(values, prefix + "stored"),
                Size = KeyValueFile.GetLong(values, prefix + "size", -1),
                Sha256 = KeyValueFile.Require(values, prefix + "sha256"),
            };
            if (!IsValidOwner(entry.Owner))
            {
                throw new FormatException("invalid FTM sidecar owner");
            }

            if (!IsValidSidecarFileName(entry.FileName))
            {
                throw new FormatException("invalid FTM sidecar file name");
            }

            if (!string.Equals(entry.Stored, StoredPathFor(index), StringComparison.Ordinal))
            {
                throw new FormatException("invalid FTM sidecar storage path");
            }

            if (entry.Size < 0 || entry.Sha256.Length != 64)
            {
                throw new FormatException("invalid FTM sidecar stamp");
            }

            entries.Add(entry);
        }

        return entries;
    }

    /// <summary>Verifies payload files of a sidecar manifest inside a generation directory.</summary>
    public static bool VerifyStoredPayloads(string generationDir, List<FtmManifestEntry> entries, out string error)
    {
        foreach (FtmManifestEntry entry in entries)
        {
            string path;
            try
            {
                path = FileOps.ResolveUnder(generationDir, entry.Stored);
            }
            catch (Exception ex)
            {
                error = "unsafe stored sidecar path: " + ex.Message;
                return false;
            }

            if (!File.Exists(path))
            {
                error = "stored sidecar payload is missing: " + entry.Stored;
                return false;
            }

            FileStamp stamp = Hashing.StampFile(path);
            if (stamp.Size != entry.Size || !string.Equals(stamp.Sha256, entry.Sha256, StringComparison.Ordinal))
            {
                error = "stored sidecar payload is damaged: " + entry.Stored;
                return false;
            }
        }

        error = string.Empty;
        return true;
    }

    public static bool IsValidSidecarFileName(string name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 240)
        {
            return false;
        }

        if (name.IndexOf('/') >= 0 || name.IndexOf('\\') >= 0 || name.IndexOf('\0') >= 0 || name == "." || name == "..")
        {
            return false;
        }

        return name.EndsWith(Suffix, StringComparison.Ordinal) && name.Length > Suffix.Length;
    }

    public static bool IsValidOwner(string owner)
    {
        if (owner == OwnerRoot)
        {
            return true;
        }

        return FileOps.IsSafeRelativePath(owner, allowSeparators: true);
    }

    public static string ResolveOwnerDir(string modsRoot, string owner)
    {
        string root = Path.GetFullPath(modsRoot);
        string resolved = owner == OwnerRoot
            ? root
            : FileOps.ResolveUnder(root, owner);
        EnsureNoReparsePointComponents(root, resolved);
        return resolved;
    }

    private static void EnsureNoReparsePointComponents(string root, string target)
    {
        string fullRoot = Path.GetFullPath(root);
        string fullTarget = Path.GetFullPath(target);
        if (!FileOps.IsWithin(fullRoot, fullTarget))
            throw new InvalidDataException("FTM owner path escapes the Mods root.");

        string current = fullRoot;
        if (TryGetExistingAttributes(current, out FileAttributes rootAttributes)
            && (rootAttributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("FTM Mods root is a symlink/reparse point: " + current);

        string relative = Path.GetRelativePath(fullRoot, fullTarget);
        if (relative == ".")
            return;

        string[] parts = relative.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
            StringSplitOptions.RemoveEmptyEntries);
        foreach (string part in parts)
        {
            current = Path.Combine(current, part);
            if (!TryGetExistingAttributes(current, out FileAttributes attributes))
                continue;
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("FTM owner path contains a symlink/reparse point: " + current);
            if ((attributes & FileAttributes.Directory) == 0)
                throw new InvalidDataException("FTM owner path component is not a directory: " + current);
        }
    }

    /// <summary>
    /// Restores a generation's sidecar set into the live FTM folders. Every stored payload
    /// is hash-verified before any live file is touched. Existing live sidecar files that
    /// are not part of the snapshot are moved to quarantine (never deleted). The returned
    /// transaction can roll the live folder back to its previous bytes.
    /// </summary>
    public static FtmRestoreTransaction PrepareRestore(
        string generationDir,
        string modsRoot,
        string quarantineDir,
        IReadOnlyList<string> currentOwnerPaths,
        string expectedFileName,
        bool diagnostics)
    {
        if (currentOwnerPaths == null)
            throw new ArgumentNullException(nameof(currentOwnerPaths));

        var transaction = new FtmRestoreTransaction();
        string manifestPath = FileOps.ResolveUnder(generationDir, ManifestRelPath);
        List<FtmManifestEntry> entries = new List<FtmManifestEntry>();
        if (File.Exists(manifestPath))
        {
            entries = ParseManifest(File.ReadAllBytes(manifestPath));
            if (!VerifyStoredPayloads(generationDir, entries, out string verifyError))
                throw new InvalidOperationException(verifyError);
        }

        List<FtmManifestEntry> currentSaveEntries;
        if (IsValidSidecarFileName(expectedFileName))
        {
            currentSaveEntries = entries
                .Where(entry => string.Equals(entry.FileName, expectedFileName, StringComparison.Ordinal))
                .ToList();
            transaction.IgnoredLegacyCount = entries.Count - currentSaveEntries.Count;
        }
        else
        {
            currentSaveEntries = new List<FtmManifestEntry>();
            transaction.IgnoredLegacyCount = entries.Count;
            if (entries.Count > 0)
                ModLog.Warn("FTM sidecar restore skipped: generation has no valid current-save sidecar filename; no staged sidecars were restored.");
        }
        transaction.ExpectedCount = currentSaveEntries.Count;

        if (transaction.IgnoredLegacyCount > 0)
        {
            ModLog.Warn("FTM generation contains " + transaction.IgnoredLegacyCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + " sidecar(s) for temporary or unrelated save names; they will not be restored.");
        }

        foreach (string owner in currentOwnerPaths)
        {
            if (!IsValidOwner(owner))
                throw new InvalidOperationException("current FTM owner path is unsafe: " + owner);
        }

        if (string.IsNullOrWhiteSpace(modsRoot) || !Directory.Exists(modsRoot))
        {
            if (currentSaveEntries.Count == 0)
                return transaction;
            throw new InvalidOperationException("Mods folder is unavailable; cannot restore FTM sidecars");
        }

        modsRoot = Path.GetFullPath(modsRoot);
        var planned = new List<(FtmManifestEntry Entry, string DataDir, string Target, byte[] Bytes)>();
        foreach (FtmManifestEntry entry in currentSaveEntries)
        {
            string ownerDir = ResolveOwnerDir(modsRoot, entry.Owner);
            if (!Directory.Exists(ownerDir))
            {
                transaction.Skipped.Add(entry.Owner + " data/" + entry.FileName + " (owner folder missing)");
                ModLog.Warn("FTM sidecar skipped, owner folder is missing: " + entry.Owner);
                continue;
            }

            string dataDir = Path.Combine(ownerDir, "data");
            if (!Directory.Exists(dataDir))
                Directory.CreateDirectory(dataDir);

            string target = Path.GetFullPath(Path.Combine(dataDir, entry.FileName));
            if (!FileOps.IsWithin(dataDir, target))
                throw new InvalidOperationException("FTM sidecar target escapes its data folder");

            string storedPath = FileOps.ResolveUnder(generationDir, entry.Stored);
            byte[] bytes = File.ReadAllBytes(storedPath);
            planned.Add((entry, dataDir, target, bytes));
        }

        // Quarantine stale sidecars for the union of saved owners and currently installed
        // owners. A newly installed FTM pack may have a live sidecar even though it wasn't
        // present in the selected generation; leaving it in data/ would let FTM load state
        // from the wrong generation after QuickSave has already reported the owner mismatch.
        IEnumerable<string> ownerPaths = entries.Select(entry => entry.Owner)
            .Concat(currentOwnerPaths)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(owner => owner, StringComparer.Ordinal);

        try
        {
            foreach (var item in planned)
            {
                FileAttributes previousAttributes = 0;
                bool previousExists = TryGetExistingAttributes(item.Target, out previousAttributes);
                if (previousExists && (previousAttributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("FTM live sidecar target is a symlink/reparse point: " + item.Target);
                if (previousExists && (previousAttributes & FileAttributes.Directory) != 0)
                    throw new InvalidDataException("FTM live sidecar target is a directory: " + item.Target);

                byte[]? previous = previousExists ? File.ReadAllBytes(item.Target) : null;
                FileOps.WriteAllBytesDurable(item.Target, item.Bytes);
                transaction.Applied.Add((item.Target, previous));
                ModLog.Debug(diagnostics, "FTM sidecar restored: " + item.Entry.Owner + " data/" + item.Entry.FileName);
            }

            foreach (string owner in ownerPaths)
            {
                string ownerDir = ResolveOwnerDir(modsRoot, owner);
                string dataDir = Path.Combine(ownerDir, "data");
                if (!Directory.Exists(dataDir))
                    continue;

                foreach (string live in Directory.GetFiles(dataDir, "*" + Suffix, SearchOption.TopDirectoryOnly))
                {
                    string full = Path.GetFullPath(live);
                    if (planned.Any(item => string.Equals(item.Target, full, StringComparison.Ordinal)))
                        continue;
                    if (!IsValidSidecarFileName(Path.GetFileName(full)))
                        continue;

                    string ownerRelative = Path.GetRelativePath(modsRoot, ownerDir).Replace('\\', '/');
                    if (ownerRelative == ".")
                        ownerRelative = "_root";

                    string quarantineTarget = Path.Combine(quarantineDir, "ftm", ownerRelative, "data", Path.GetFileName(full));
                    Directory.CreateDirectory(Path.GetDirectoryName(quarantineTarget)!);
                    string unique = UniquePath(quarantineTarget);
                    File.Move(full, unique);
                    transaction.Quarantined.Add((full, unique));
                    ModLog.Debug(diagnostics, "FTM stale sidecar quarantined: " + ownerRelative + " data/" + Path.GetFileName(full));
                }
            }
        }
        catch (Exception ex)
        {
            if (!transaction.Rollback())
                throw new FtmRestoreRollbackException(ex, transaction);
            throw;
        }

        return transaction;
    }

    private static bool TryGetExistingAttributes(string path, out FileAttributes attributes)
    {
        try
        {
            attributes = File.GetAttributes(path);
            return true;
        }
        catch (FileNotFoundException)
        {
            attributes = 0;
            return false;
        }
        catch (DirectoryNotFoundException)
        {
            attributes = 0;
            return false;
        }
    }

    private static string UniquePath(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            return path;
        }

        for (int i = 1; i < 10000; i++)
        {
            string candidate = path + "." + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!File.Exists(candidate) && !Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new IOException("cannot allocate a unique quarantine path");
    }
}

internal sealed class FtmRestoreRollbackException : IOException
{
    public FtmRestoreTransaction Transaction { get; }

    public FtmRestoreRollbackException(Exception cause, FtmRestoreTransaction transaction)
        : base("FTM restore failed and rollback is incomplete; retry state has been preserved. " + cause.Message, cause)
    {
        this.Transaction = transaction ?? throw new ArgumentNullException(nameof(transaction));
    }
}

internal sealed class FtmRestoreTransaction
{
    public List<(string Target, byte[]? Previous)> Applied { get; } = new List<(string, byte[]?)>();

    public List<(string Original, string Quarantined)> Quarantined { get; } = new List<(string, string)>();

    public List<string> Skipped { get; } = new List<string>();

    public int ExpectedCount { get; set; }

    public int IgnoredLegacyCount { get; set; }

    public int RestoredCount => this.Applied.Count;

    /// <summary>
    /// Returns the live FTM folders to their exact pre-restore state. Successful steps
    /// are removed; failed steps remain available for a later retry. Unexpected files
    /// are never overwritten during quarantine restoration.
    /// </summary>
    public bool Rollback()
    {
        for (int index = this.Applied.Count - 1; index >= 0; index--)
        {
            var item = this.Applied[index];
            try
            {
                bool exists = TryGetAttributes(item.Target, out FileAttributes attributes);
                RejectSpecialTarget(item.Target, exists, attributes);

                if (item.Previous == null)
                {
                    if (exists)
                        File.Delete(item.Target);
                    if (TryGetAttributes(item.Target, out _))
                        throw new IOException("FTM rollback target still exists after deletion.");
                }
                else
                {
                    FileOps.WriteAllBytesDurable(item.Target, item.Previous);
                    if (!TryGetAttributes(item.Target, out FileAttributes restoredAttributes))
                        throw new IOException("FTM rollback target is missing after rewrite.");
                    RejectSpecialTarget(item.Target, true, restoredAttributes);
                    byte[] actual = File.ReadAllBytes(item.Target);
                    if (!actual.AsSpan().SequenceEqual(item.Previous))
                        throw new InvalidDataException("FTM rollback read-back differs from the original sidecar bytes.");
                }

                this.Applied.RemoveAt(index);
            }
            catch (Exception ex)
            {
                ModLog.Error("FTM sidecar rollback failed for '" + item.Target + "': " + ex.Message);
            }
        }

        for (int index = this.Quarantined.Count - 1; index >= 0; index--)
        {
            var item = this.Quarantined[index];
            try
            {
                if (!TryGetAttributes(item.Quarantined, out FileAttributes quarantinedAttributes))
                    throw new FileNotFoundException("Quarantined FTM sidecar is missing; recovery state is retained.", item.Quarantined);
                RejectSpecialTarget(item.Quarantined, true, quarantinedAttributes);

                if (TryGetAttributes(item.Original, out _))
                    throw new IOException("FTM rollback refused to overwrite an unexpected live sidecar: " + item.Original);

                string? parent = Path.GetDirectoryName(item.Original);
                if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent))
                    throw new DirectoryNotFoundException("Original FTM sidecar directory is unavailable: " + parent);

                FileStamp before = Hashing.StampFile(item.Quarantined);
                File.Move(item.Quarantined, item.Original);
                if (!TryGetAttributes(item.Original, out FileAttributes restoredAttributes))
                    throw new IOException("Quarantined FTM sidecar did not reappear at its original path.");
                RejectSpecialTarget(item.Original, true, restoredAttributes);
                FileStamp after = Hashing.StampFile(item.Original);
                if (before.Size != after.Size || !string.Equals(before.Sha256, after.Sha256, StringComparison.Ordinal))
                    throw new InvalidDataException("Quarantined FTM sidecar changed during rollback move.");
                if (TryGetAttributes(item.Quarantined, out _))
                    throw new IOException("Quarantine source still exists after rollback move.");

                this.Quarantined.RemoveAt(index);
            }
            catch (Exception ex)
            {
                ModLog.Error("FTM quarantined sidecar could not be moved back: " + ex.Message);
            }
        }

        return this.Applied.Count == 0 && this.Quarantined.Count == 0;
    }

    private static bool TryGetAttributes(string path, out FileAttributes attributes)
    {
        try
        {
            attributes = File.GetAttributes(path);
            return true;
        }
        catch (FileNotFoundException)
        {
            attributes = 0;
            return false;
        }
        catch (DirectoryNotFoundException)
        {
            attributes = 0;
            return false;
        }
    }

    private static void RejectSpecialTarget(string path, bool exists, FileAttributes attributes)
    {
        if (!exists)
            return;
        if ((attributes & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("FTM rollback refused a symlink/reparse-point target: " + path);
        if ((attributes & FileAttributes.Directory) != 0)
            throw new InvalidDataException("FTM rollback target is a directory: " + path);
    }
}
