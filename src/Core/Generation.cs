using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace QuickSave.Core;

/// <summary>Descriptive fields taken from the live game while a snapshot is built.</summary>
internal sealed class GenerationSummary
{
    public string SaveName { get; set; } = string.Empty;

    public string FarmName { get; set; } = string.Empty;

    public string PlayerName { get; set; } = string.Empty;

    public int Day { get; set; }

    public string Season { get; set; } = string.Empty;

    public int Year { get; set; }

    public string GameVersion { get; set; } = string.Empty;

    public string GameVersionLabel { get; set; } = string.Empty;

    public long UniqueId { get; set; }

    // Runtime state not represented by vanilla SaveGame XML (captured at the quick-save moment).
    public int TimeOfDay { get; set; }

    public string LocationName { get; set; } = string.Empty;

    public float PlayerX { get; set; }

    public float PlayerY { get; set; }

    public int FacingDirection { get; set; }

    public int DynamicMineCount { get; set; }

    public int DynamicVolcanoCount { get; set; }

    /// <summary>Serialization strategy used for generated dungeon locations.</summary>
    public string DynamicSerializationMode { get; set; } = "generated-location-sidecar-main-thread";

    public string[] DynamicMineNames { get; set; } = Array.Empty<string>();

    public string[] DynamicVolcanoNames { get; set; } = Array.Empty<string>();

    /// <summary>Read-only fingerprints for dungeon locations; diagnostic verification only.</summary>
    public string[] DungeonStateAudit { get; set; } = Array.Empty<string>();

    public int FtmOwnerCount { get; set; }

    public string[] FtmOwnerPaths { get; set; } = Array.Empty<string>();

    /// <summary>How much of the serialized world graph was actually verified before committing this generation.</summary>
    public string SnapshotValidationStatus { get; set; } = "NOT_REQUESTED";

    public XmlProbeResult DataProbe { get; set; }

    public XmlProbeResult InfoProbe { get; set; }
}

/// <summary>All bytes of one generation except the READY marker, which is written last.</summary>
internal sealed class GenerationBuild
{
    public SortedDictionary<string, byte[]> Files { get; } = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);

    public byte[] ReadyBytes { get; set; } = Array.Empty<byte>();

    public Dictionary<string, string> Meta { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

    public Dictionary<string, string> Ready { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);
}

internal static class GenerationFiles
{
    private static void AddDynamicNames(Dictionary<string, string> meta, string prefix, string[] names)
    {
        string[] normalized = names
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
        if (normalized.Length != names.Length)
        {
            throw new InvalidOperationException(prefix + " contains empty or duplicate location names");
        }
        for (int i = 0; i < normalized.Length; i++)
        {
            meta[prefix + "." + i.ToString(CultureInfo.InvariantCulture)] = normalized[i];
        }
    }

    public const string MetaFileName = "QuickSave.meta";
    public const string ReadyFileName = "READY";
    public const string InfoFileName = "SaveGameInfo";
    public const string DataRootName = "SaveGame";
    public const string InfoRootName = "Farmer";
    public const string DynamicLocationsFileName = "DynamicLocations.json";
    public const string LegacyDynamicLocationsFileName = "DynamicLocations.xml";
    public const string DynamicSerializationMode = "generated-location-dto-json-v2";
    public const string LegacyDynamicSerializationMode = "generated-location-sidecar-main-thread";

    private static void ValidateDungeonDto(byte[] bytes, GenerationSummary summary)
    {
        DungeonStateDocument document = DungeonStateDocument.Deserialize(bytes);
        if (document.SaveUniqueId != summary.UniqueId)
            throw new InvalidOperationException("generated dungeon DTO belongs to a different save identity");
        if (!string.Equals(document.GameVersion, summary.GameVersion, StringComparison.Ordinal))
            throw new InvalidOperationException("generated dungeon DTO game version does not match the generation");
        string[] expectedNames = (summary.DynamicMineNames ?? Array.Empty<string>())
            .Concat(summary.DynamicVolcanoNames ?? Array.Empty<string>())
            .OrderBy(name => name, StringComparer.Ordinal).ToArray();
        string[] actualNames = document.Floors.Select(floor => floor.Name)
            .OrderBy(name => name, StringComparer.Ordinal).ToArray();
        if (!expectedNames.SequenceEqual(actualNames, StringComparer.Ordinal))
            throw new InvalidOperationException("generated dungeon DTO floor names do not match generation metadata");
        int mineCount = document.Floors.Count(floor => floor.Kind == "mine");
        int volcanoCount = document.Floors.Count(floor => floor.Kind == "volcano");
        if (mineCount != summary.DynamicMineCount || volcanoCount != summary.DynamicVolcanoCount)
            throw new InvalidOperationException("generated dungeon DTO floor kinds do not match generation counts");
    }
    public static string DataFileName(string slot)
    {
        return slot + "_ManualQS";
    }

    public static GenerationBuild Build(
        string slot,
        string nonce,
        string txId,
        byte[] dataBytes,
        byte[] infoBytes,
        byte[] dynamicLocationsBytes,
        FtmSidecarSet ftmSet,
        GenerationSummary summary)
    {
        if (string.IsNullOrEmpty(slot) || slot.IndexOfAny(new[] { '/', '\\', '\0' }) >= 0)
        {
            throw new ArgumentException("invalid slot name");
        }

        if (!summary.DataProbe.Ok || summary.DataProbe.RootName != DataRootName)
        {
            throw new InvalidOperationException("save data XML did not pass the root probe");
        }

        if (!summary.InfoProbe.Ok || summary.InfoProbe.RootName != InfoRootName)
        {
            throw new InvalidOperationException("SaveGameInfo XML did not pass the root probe");
        }

        string dataFile = DataFileName(slot);
        FileStamp dataStamp = Hashing.StampBytes(dataBytes);
        FileStamp infoStamp = Hashing.StampBytes(infoBytes);
        bool hasDynamicLocations = dynamicLocationsBytes.Length > 0;
        string dynamicLocationsSha = hasDynamicLocations ? Hashing.Sha256Hex(dynamicLocationsBytes) : string.Empty;
        long dynamicLocationsSize = hasDynamicLocations ? dynamicLocationsBytes.LongLength : 0L;
        int dynamicLocationCount = summary.DynamicMineCount + summary.DynamicVolcanoCount;
        string dynamicLocationsFile = string.Empty;
        if (dynamicLocationCount < 0 || summary.DynamicMineCount < 0 || summary.DynamicVolcanoCount < 0)
            throw new InvalidOperationException("generated location counts cannot be negative");
        if (dynamicLocationCount == 0 && hasDynamicLocations)
            throw new InvalidOperationException("a generated-location sidecar was supplied but no generated floors were recorded");
        if (dynamicLocationCount > 0)
        {
            if (!hasDynamicLocations)
                throw new InvalidOperationException("generated locations were detected but their sidecar is empty");
            if (summary.DynamicSerializationMode == DynamicSerializationMode)
            {
                ValidateDungeonDto(dynamicLocationsBytes, summary);
                dynamicLocationsFile = DynamicLocationsFileName;
            }
            else if (summary.DynamicSerializationMode == LegacyDynamicSerializationMode)
            {
                XmlProbeResult dynamicProbe = XmlRootProbe.Probe(dynamicLocationsBytes);
                if (!dynamicProbe.Ok || dynamicProbe.RootName != DataRootName || dynamicProbe.ElementCount <= 1)
                    throw new InvalidOperationException("legacy generated-location sidecar failed XML validation: " + (dynamicProbe.Ok ? dynamicProbe.RootName : dynamicProbe.Error));
                dynamicLocationsFile = LegacyDynamicLocationsFileName;
            }
            else
                throw new InvalidOperationException("generated floors cannot be committed with unsupported serialization mode: " + summary.DynamicSerializationMode);
        }

        byte[] manifestBytes = FtmSidecarStore.BuildManifest(ftmSet);
        string ftmManifestSha = Hashing.Sha256Hex(manifestBytes);

        var meta = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["format"] = "2",
            ["kind"] = "generation",
            ["slot"] = slot,
            ["nonce"] = nonce,
            ["txId"] = txId,
            ["createdUtc"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
            ["saveName"] = summary.SaveName,
            ["farmName"] = summary.FarmName,
            ["playerName"] = summary.PlayerName,
            ["day"] = summary.Day.ToString(CultureInfo.InvariantCulture),
            ["season"] = summary.Season,
            ["year"] = summary.Year.ToString(CultureInfo.InvariantCulture),
            ["gameVersion"] = summary.GameVersion,
            ["gameVersionLabel"] = summary.GameVersionLabel,
            ["uniqueId"] = summary.UniqueId.ToString(CultureInfo.InvariantCulture),
            ["runtimeStateVersion"] = "1",
            ["timeOfDay"] = summary.TimeOfDay.ToString(CultureInfo.InvariantCulture),
            ["locationName"] = summary.LocationName,
            ["playerX"] = summary.PlayerX.ToString("R", CultureInfo.InvariantCulture),
            ["playerY"] = summary.PlayerY.ToString("R", CultureInfo.InvariantCulture),
            ["facingDirection"] = summary.FacingDirection.ToString(CultureInfo.InvariantCulture),
            ["dynamicStateVersion"] = "3",
            ["dynamicSerializationMode"] = summary.DynamicSerializationMode,
            ["dynamicMineCount"] = summary.DynamicMineCount.ToString(CultureInfo.InvariantCulture),
            ["dynamicVolcanoCount"] = summary.DynamicVolcanoCount.ToString(CultureInfo.InvariantCulture),
            ["dynamicLocationsFile"] = dynamicLocationsFile,
            ["dynamicLocationsSize"] = dynamicLocationsSize.ToString(CultureInfo.InvariantCulture),
            ["dynamicLocationsSha256"] = dynamicLocationsSha,
            ["snapshotValidationStatus"] = summary.SnapshotValidationStatus,
            ["ftmOwnerCount"] = summary.FtmOwnerCount.ToString(CultureInfo.InvariantCulture),
            ["dataFile"] = dataFile,
            ["dataSize"] = dataStamp.Size.ToString(CultureInfo.InvariantCulture),
            ["dataSha256"] = dataStamp.Sha256,
            ["dataRoot"] = summary.DataProbe.RootName,
            ["dataElements"] = summary.DataProbe.ElementCount.ToString(CultureInfo.InvariantCulture),
            ["infoFile"] = InfoFileName,
            ["infoSize"] = infoStamp.Size.ToString(CultureInfo.InvariantCulture),
            ["infoSha256"] = infoStamp.Sha256,
            ["infoRoot"] = summary.InfoProbe.RootName,
            ["infoElements"] = summary.InfoProbe.ElementCount.ToString(CultureInfo.InvariantCulture),
            ["ftmCount"] = ftmSet.Entries.Count.ToString(CultureInfo.InvariantCulture),
            ["ftmManifestSha256"] = ftmManifestSha,
        };

        if (summary.SnapshotValidationStatus != "NOT_REQUESTED"
            && summary.SnapshotValidationStatus != "FULL_WORLD_GRAPH_VERIFIED"
            && summary.SnapshotValidationStatus != "PARTIAL_XML_AND_FARMER_ONLY")
        {
            throw new InvalidOperationException("unknown snapshot validation status: " + summary.SnapshotValidationStatus);
        }

        if (summary.DynamicMineNames == null || summary.DynamicMineNames.Length != summary.DynamicMineCount
            || summary.DynamicVolcanoNames == null || summary.DynamicVolcanoNames.Length != summary.DynamicVolcanoCount)
        {
            throw new InvalidOperationException("dynamic location name lists do not match their counts");
        }
        AddDynamicNames(meta, "dynamicMine", summary.DynamicMineNames);
        AddDynamicNames(meta, "dynamicVolcano", summary.DynamicVolcanoNames);
        string[] dungeonAudit = summary.DungeonStateAudit ?? Array.Empty<string>();
        if (dungeonAudit.Length > 10000 || dungeonAudit.Any(string.IsNullOrWhiteSpace) || dungeonAudit.Distinct(StringComparer.Ordinal).Count() != dungeonAudit.Length)
        {
            throw new InvalidOperationException("dungeon audit records are invalid or exceed the supported limit");
        }
        meta["dungeonAuditVersion"] = "1";
        meta["dungeonAuditCount"] = dungeonAudit.Length.ToString(CultureInfo.InvariantCulture);
        for (int i = 0; i < dungeonAudit.Length; i++)
        {
            meta["dungeonAudit." + i.ToString(CultureInfo.InvariantCulture)] = dungeonAudit[i];
        }

        if (summary.FtmOwnerPaths == null || summary.FtmOwnerPaths.Length != summary.FtmOwnerCount)
        {
            throw new InvalidOperationException("FTM owner path list does not match the owner count");
        }
        for (int i = 0; i < summary.FtmOwnerPaths.Length; i++)
        {
            string ownerPath = summary.FtmOwnerPaths[i];
            if (string.IsNullOrWhiteSpace(ownerPath))
            {
                throw new InvalidOperationException("FTM owner path is empty at index " + i.ToString(CultureInfo.InvariantCulture));
            }
            meta["ftmOwner." + i.ToString(CultureInfo.InvariantCulture)] = ownerPath;
        }

        byte[] metaBytes = KeyValueFile.SerializeToBytes(meta);
        string metaSha = Hashing.Sha256Hex(metaBytes);

        var ready = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ready"] = "1",
            ["format"] = "2",
            ["slot"] = slot,
            ["nonce"] = nonce,
            ["txId"] = txId,
            ["metaSha256"] = metaSha,
            ["dataSha256"] = dataStamp.Sha256,
            ["dataSize"] = dataStamp.Size.ToString(CultureInfo.InvariantCulture),
            ["infoSha256"] = infoStamp.Sha256,
            ["infoSize"] = infoStamp.Size.ToString(CultureInfo.InvariantCulture),
            ["ftmManifestSha256"] = ftmManifestSha,
            ["ftmCount"] = ftmSet.Entries.Count.ToString(CultureInfo.InvariantCulture),
            ["dynamicLocationsSha256"] = dynamicLocationsSha,
            ["dynamicLocationsSize"] = dynamicLocationsSize.ToString(CultureInfo.InvariantCulture),
        };

        var build = new GenerationBuild
        {
            ReadyBytes = KeyValueFile.SerializeToBytes(ready),
            Meta = meta,
            Ready = ready,
        };
        // READY must be written last; it lives outside Files and is added by the store after checks.
        build.Files[dataFile] = dataBytes;
        build.Files[InfoFileName] = infoBytes;
        if (hasDynamicLocations)
            build.Files[dynamicLocationsFile] = dynamicLocationsBytes;
        for (int index = 0; index < ftmSet.Entries.Count; index++)
        {
            build.Files[FtmSidecarStore.StoredPathFor(index)] = ftmSet.Payloads[index];
        }

        build.Files[FtmSidecarStore.ManifestRelPath] = manifestBytes;
        build.Files[MetaFileName] = metaBytes;
        return build;
    }
}

internal sealed class GenerationVerifyResult
{
    public bool Exists { get; set; }

    public bool Ok { get; set; }

    public string Code { get; set; } = string.Empty;

    public string Error { get; set; } = string.Empty;

    public string Dir { get; set; } = string.Empty;

    public string Slot { get; set; } = string.Empty;

    public Dictionary<string, string>? Meta { get; set; }

    public Dictionary<string, string>? Ready { get; set; }

    public List<FtmManifestEntry> FtmEntries { get; set; } = new List<FtmManifestEntry>();

    public string Nonce => this.Meta != null ? KeyValueFile.Get(this.Meta, "nonce") : string.Empty;

    public string DataSha256 => this.Meta != null ? KeyValueFile.Get(this.Meta, "dataSha256") : string.Empty;

    public string DataPath => this.Meta != null ? Path.Combine(this.Dir, KeyValueFile.Get(this.Meta, "dataFile")) : string.Empty;

    public string DynamicLocationsPath
    {
        get
        {
            string file = this.Meta == null ? string.Empty : KeyValueFile.Get(this.Meta, "dynamicLocationsFile");
            if (file != GenerationFiles.DynamicLocationsFileName && file != GenerationFiles.LegacyDynamicLocationsFileName)
                return string.Empty;
            return Path.Combine(this.Dir, file);
        }
    }

    public string DisplayName
    {
        get
        {
            if (this.Meta == null)
            {
                return this.Slot;
            }

            string farm = KeyValueFile.Get(this.Meta, "farmName");
            string player = KeyValueFile.Get(this.Meta, "playerName");
            string day = KeyValueFile.Get(this.Meta, "day");
            string season = KeyValueFile.Get(this.Meta, "season");
            string year = KeyValueFile.Get(this.Meta, "year");
            return (farm.Length > 0 ? farm : this.Slot) + " (" + player + ", " + season + " " + day + ", Y" + year + ")";
        }
    }
}

/// <summary>
/// Read-only verification of a generation directory. A generation is accepted only when
/// READY and QuickSave.meta agree with each other, both XML files match their recorded
/// SHA-256/size, their roots are the expected Stardew Valley roots (<c>SaveGame</c> and
/// <c>Farmer</c>) and every stored FTM sidecar matches its hash.
/// </summary>
internal static class GenerationVerifier
{
    public static GenerationVerifyResult Verify(string dir, string slot)
    {
        var result = new GenerationVerifyResult { Dir = dir, Slot = slot };
        if (!Directory.Exists(dir))
        {
            result.Code = "missing";
            result.Error = "generation folder does not exist";
            return result;
        }

        result.Exists = true;

        string readyPath = Path.Combine(dir, GenerationFiles.ReadyFileName);
        string metaPath = Path.Combine(dir, GenerationFiles.MetaFileName);
        if (!File.Exists(readyPath))
        {
            return Fail(result, "incomplete", "READY marker is missing");
        }

        if (!File.Exists(metaPath))
        {
            return Fail(result, "incomplete", "QuickSave.meta is missing");
        }

        Dictionary<string, string> ready;
        Dictionary<string, string> meta;
        try
        {
            ready = KeyValueFile.ReadFile(readyPath);
            meta = KeyValueFile.ReadFile(metaPath);
        }
        catch (Exception ex)
        {
            return Fail(result, "meta-corrupt", "metadata is unreadable: " + ex.Message);
        }

        string readyFormat = KeyValueFile.Get(ready, "format");
        string metaFormat = KeyValueFile.Get(meta, "format");
        if (KeyValueFile.Get(ready, "ready") != "1" || (readyFormat != "1" && readyFormat != "2") || metaFormat != readyFormat || KeyValueFile.Get(meta, "kind") != "generation")
        {
            return Fail(result, "meta-corrupt", "unsupported metadata format");
        }

        // Format 1 is the legacy QuickSave 1.0 generation and remains loadable, but
        // cannot claim mid-day restore. Format 2 is written by 1.1 and requires the
        // complete runtime-state and FTM owner metadata below.
        bool format2 = readyFormat == "2";
        string ftmOwnerCountRaw = KeyValueFile.Get(meta, "ftmOwnerCount");
        if (format2 && ftmOwnerCountRaw.Length == 0)
        {
            return Fail(result, "ftm-owner-count-invalid", "format 2 generation is missing FTM owner metadata");
        }
        if (ftmOwnerCountRaw.Length > 0)
        {
            if (!int.TryParse(ftmOwnerCountRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int ftmOwnerCount) || ftmOwnerCount < 0)
            {
                return Fail(result, "ftm-owner-count-invalid", "FTM owner count metadata is invalid");
            }
            for (int i = 0; i < ftmOwnerCount; i++)
            {
                string ownerPath = KeyValueFile.Get(meta, "ftmOwner." + i.ToString(CultureInfo.InvariantCulture));
                bool unsafeOwnerPath = string.IsNullOrWhiteSpace(ownerPath)
                    || Path.IsPathRooted(ownerPath)
                    || ownerPath.StartsWith("/", StringComparison.Ordinal)
                    || ownerPath.StartsWith("\\", StringComparison.Ordinal)
                    || ownerPath.Contains(":", StringComparison.Ordinal);
                if (!unsafeOwnerPath && ownerPath != ".")
                {
                    string[] segments = ownerPath.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
                    unsafeOwnerPath = segments.Length == 0 || segments.Any(segment => segment == "." || segment == "..");
                }
                if (unsafeOwnerPath)
                {
                    return Fail(result, "ftm-owner-path-invalid", "FTM owner path metadata is missing or unsafe at index " + i.ToString(CultureInfo.InvariantCulture));
                }
            }
        }

        if (format2 && KeyValueFile.Get(meta, "runtimeStateVersion").Length == 0)
        {
            return Fail(result, "runtime-state-invalid", "format 2 generation is missing runtime-state metadata");
        }

        string dungeonAuditVersion = KeyValueFile.Get(meta, "dungeonAuditVersion");
        if (dungeonAuditVersion.Length > 0)
        {
            int auditCount = KeyValueFile.GetInt(meta, "dungeonAuditCount", -1);
            if (dungeonAuditVersion != "1" || auditCount < 0 || auditCount > 10000)
            {
                return Fail(result, "dungeon-audit-invalid", "dungeon audit metadata version or count is invalid");
            }
            for (int i = 0; i < auditCount; i++)
            {
                if (string.IsNullOrWhiteSpace(KeyValueFile.Get(meta, "dungeonAudit." + i.ToString(CultureInfo.InvariantCulture))))
                {
                    return Fail(result, "dungeon-audit-invalid", "dungeon audit metadata is incomplete at index " + i.ToString(CultureInfo.InvariantCulture));
                }
            }
        }

        if (KeyValueFile.Get(meta, "runtimeStateVersion").Length > 0)
        {
            if (KeyValueFile.Get(meta, "runtimeStateVersion") != "1" ||
                !int.TryParse(KeyValueFile.Get(meta, "timeOfDay"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int savedTime) || savedTime < 600 || savedTime > 2600 ||
                string.IsNullOrWhiteSpace(KeyValueFile.Get(meta, "locationName")) ||
                !float.TryParse(KeyValueFile.Get(meta, "playerX"), NumberStyles.Float, CultureInfo.InvariantCulture, out float savedX) || float.IsNaN(savedX) || float.IsInfinity(savedX) ||
                !float.TryParse(KeyValueFile.Get(meta, "playerY"), NumberStyles.Float, CultureInfo.InvariantCulture, out float savedY) || float.IsNaN(savedY) || float.IsInfinity(savedY) ||
                !int.TryParse(KeyValueFile.Get(meta, "facingDirection"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int savedFacing) || savedFacing < 0 || savedFacing > 3)
            {
                return Fail(result, "runtime-state-invalid", "runtime snapshot metadata is missing or invalid");
            }
        }

        string metaSha;
        try
        {
            metaSha = Hashing.Sha256Hex(File.ReadAllBytes(metaPath));
        }
        catch (Exception ex)
        {
            return Fail(result, "meta-corrupt", "QuickSave.meta cannot be read: " + ex.Message);
        }

        if (!Fixed(ready, "metaSha256", metaSha))
        {
            return Fail(result, "meta-corrupt", "QuickSave.meta does not match the READY marker");
        }

        if (KeyValueFile.Get(meta, "slot") != slot || KeyValueFile.Get(ready, "slot") != slot)
        {
            return Fail(result, "slot-mismatch", "generation belongs to another slot");
        }

        string nonce = KeyValueFile.Get(meta, "nonce");
        if (nonce.Length == 0 || KeyValueFile.Get(ready, "nonce") != nonce)
        {
            return Fail(result, "meta-corrupt", "generation nonce mismatch");
        }

        string dataFile = KeyValueFile.Get(meta, "dataFile");
        if (!string.Equals(dataFile, GenerationFiles.DataFileName(slot), StringComparison.Ordinal) || dataFile.IndexOf('/') >= 0 || dataFile.IndexOf('\\') >= 0)
        {
            return Fail(result, "meta-corrupt", "unexpected data file name");
        }

        if (KeyValueFile.Get(meta, "infoFile") != GenerationFiles.InfoFileName)
        {
            return Fail(result, "meta-corrupt", "unexpected SaveGameInfo name");
        }

        string dataPath = Path.Combine(dir, dataFile);
        string infoPath = Path.Combine(dir, GenerationFiles.InfoFileName);
        if (!File.Exists(dataPath) || !File.Exists(infoPath))
        {
            return Fail(result, "incomplete", "save data or SaveGameInfo is missing");
        }

        try
        {
            FileStamp dataStamp = Hashing.StampFile(dataPath);
            FileStamp infoStamp = Hashing.StampFile(infoPath);
            if (!StampMatches(meta, "data", dataStamp) || !StampMatches(ready, "data", dataStamp))
            {
                return Fail(result, "hash-mismatch", "save data size/SHA-256 does not match metadata");
            }

            if (!StampMatches(meta, "info", infoStamp) || !StampMatches(ready, "info", infoStamp))
            {
                return Fail(result, "hash-mismatch", "SaveGameInfo size/SHA-256 does not match metadata");
            }
        }
        catch (Exception ex)
        {
            return Fail(result, "io-error", "cannot read generation files: " + ex.Message);
        }

        string dynamicMode = KeyValueFile.Get(meta, "dynamicSerializationMode");
        int dynamicMineCount = KeyValueFile.GetInt(meta, "dynamicMineCount", 0);
        int dynamicVolcanoCount = KeyValueFile.GetInt(meta, "dynamicVolcanoCount", 0);
        if (dynamicMineCount < 0 || dynamicVolcanoCount < 0 || dynamicMineCount > 10000 || dynamicVolcanoCount > 10000)
        {
            return Fail(result, "dynamic-location-invalid", "dynamic location counts are invalid");
        }
        if (dynamicMineCount + dynamicVolcanoCount > 0)
        {
            string expectedFile = dynamicMode == GenerationFiles.DynamicSerializationMode
                ? GenerationFiles.DynamicLocationsFileName
                : dynamicMode == GenerationFiles.LegacyDynamicSerializationMode
                    ? GenerationFiles.LegacyDynamicLocationsFileName : string.Empty;
            if (expectedFile.Length == 0 || KeyValueFile.Get(meta, "dynamicLocationsFile") != expectedFile)
                return Fail(result, "dynamic-location-invalid", "generated-location sidecar mode or filename is unsupported");
            string dynamicPath = Path.Combine(dir, expectedFile);
            if (!File.Exists(dynamicPath))
                return Fail(result, "incomplete", "generated-location sidecar is missing");
            try
            {
                FileStamp dynamicStamp = Hashing.StampFile(dynamicPath);
                if (!StampMatches(meta, "dynamicLocations", dynamicStamp) || !StampMatches(ready, "dynamicLocations", dynamicStamp))
                    return Fail(result, "hash-mismatch", "generated-location sidecar size/SHA-256 does not match metadata");
                if (dynamicMode == GenerationFiles.DynamicSerializationMode)
                {
                    DungeonStateDocument document = DungeonStateDocument.Deserialize(File.ReadAllBytes(dynamicPath));
                    if (document.SaveUniqueId != KeyValueFile.GetLong(meta, "uniqueId", 0)
                        || !string.Equals(document.GameVersion, KeyValueFile.Get(meta, "gameVersion"), StringComparison.Ordinal))
                        return Fail(result, "dto-identity-mismatch", "generated dungeon DTO save identity or game version does not match generation metadata");
                    var expectedNames = new List<string>();
                    for (int i = 0; i < dynamicMineCount; i++)
                    {
                        string name = KeyValueFile.Get(meta, "dynamicMine." + i.ToString(CultureInfo.InvariantCulture));
                        if (string.IsNullOrWhiteSpace(name)) return Fail(result, "dynamic-location-invalid", "generated mine name metadata is incomplete");
                        expectedNames.Add(name);
                    }
                    for (int i = 0; i < dynamicVolcanoCount; i++)
                    {
                        string name = KeyValueFile.Get(meta, "dynamicVolcano." + i.ToString(CultureInfo.InvariantCulture));
                        if (string.IsNullOrWhiteSpace(name)) return Fail(result, "dynamic-location-invalid", "generated volcano name metadata is incomplete");
                        expectedNames.Add(name);
                    }
                    string[] actualNames = document.Floors.Select(floor => floor.Name).OrderBy(name => name, StringComparer.Ordinal).ToArray();
                    if (!expectedNames.OrderBy(name => name, StringComparer.Ordinal).SequenceEqual(actualNames, StringComparer.Ordinal)
                        || document.Floors.Count(floor => floor.Kind == "mine") != dynamicMineCount
                        || document.Floors.Count(floor => floor.Kind == "volcano") != dynamicVolcanoCount)
                        return Fail(result, "dto-floor-mismatch", "generated dungeon DTO floors do not match the generation floor manifest");
                }
                else
                {
                    XmlProbeResult dynamicProbe = XmlRootProbe.ProbeFile(dynamicPath);
                    if (!dynamicProbe.Ok || dynamicProbe.RootName != GenerationFiles.DataRootName || dynamicProbe.ElementCount <= 1)
                        return Fail(result, "xml-invalid", "legacy generated-location sidecar XML is invalid: " + (dynamicProbe.Ok ? dynamicProbe.RootName : dynamicProbe.Error));
                }
            }
            catch (Exception ex)
            {
                return Fail(result, "dynamic-sidecar-invalid", "cannot validate generated-location sidecar: " + ex.Message);
            }
        }
        else if (KeyValueFile.Get(meta, "dynamicLocationsFile").Length > 0 || KeyValueFile.Get(meta, "dynamicLocationsSize") != "0")
        {
            return Fail(result, "dynamic-location-invalid", "generation has a dungeon sidecar but no generated floors are recorded");
        }

        string ftmPath = FileOps.ResolveUnder(dir, FtmSidecarStore.ManifestRelPath);
        if (!File.Exists(ftmPath))
        {
            return Fail(result, "incomplete", "FTM sidecar manifest is missing");
        }

        string ftmSha;
        List<FtmManifestEntry> ftmEntries;
        try
        {
            byte[] ftmBytes = File.ReadAllBytes(ftmPath);
            ftmSha = Hashing.Sha256Hex(ftmBytes);
            ftmEntries = FtmSidecarStore.ParseManifest(ftmBytes);
        }
        catch (Exception ex)
        {
            return Fail(result, "ftm-invalid", "FTM sidecar manifest is unreadable: " + ex.Message);
        }

        if (!Fixed(meta, "ftmManifestSha256", ftmSha) || !Fixed(ready, "ftmManifestSha256", ftmSha))
        {
            return Fail(result, "ftm-invalid", "FTM sidecar manifest does not match metadata");
        }

        int expectedFtmCount = KeyValueFile.GetInt(meta, "ftmCount", -1);
        if (expectedFtmCount != ftmEntries.Count || KeyValueFile.GetInt(ready, "ftmCount", -1) != ftmEntries.Count)
        {
            return Fail(result, "ftm-invalid", "FTM sidecar count does not match metadata");
        }

        if (!FtmSidecarStore.VerifyStoredPayloads(dir, ftmEntries, out string ftmError))
        {
            return Fail(result, "ftm-invalid", ftmError);
        }

        XmlProbeResult dataProbe = XmlRootProbe.ProbeFile(dataPath);
        if (!dataProbe.Ok || dataProbe.RootName != GenerationFiles.DataRootName)
        {
            return Fail(result, "xml-invalid", "save data XML is invalid or has an unexpected root: " + (dataProbe.Ok ? dataProbe.RootName : dataProbe.Error));
        }

        XmlProbeResult infoProbe = XmlRootProbe.ProbeFile(infoPath);
        if (!infoProbe.Ok || infoProbe.RootName != GenerationFiles.InfoRootName)
        {
            return Fail(result, "xml-invalid", "SaveGameInfo XML is invalid or has an unexpected root: " + (infoProbe.Ok ? infoProbe.RootName : infoProbe.Error));
        }

        result.Meta = meta;
        result.Ready = ready;
        result.FtmEntries = ftmEntries;
        result.Ok = true;
        result.Code = "ok";
        result.Error = string.Empty;
        return result;
    }

    private static GenerationVerifyResult Fail(GenerationVerifyResult result, string code, string error)
    {
        result.Ok = false;
        result.Code = code;
        result.Error = error;
        return result;
    }

    private static bool Fixed(Dictionary<string, string> values, string key, string expected)
    {
        return string.Equals(KeyValueFile.Get(values, key), expected, StringComparison.Ordinal);
    }

    private static bool StampMatches(Dictionary<string, string> values, string prefix, FileStamp stamp)
    {
        return Fixed(values, prefix + "Sha256", stamp.Sha256) &&
               KeyValueFile.GetLong(values, prefix + "Size", -1) == stamp.Size;
    }
}
