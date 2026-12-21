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

    public int FtmOwnerCount { get; set; }

    public string[] FtmOwnerPaths { get; set; } = Array.Empty<string>();

    public List<DynamicLocationSummary> DynamicLocations { get; set; } = new List<DynamicLocationSummary>();

    public XmlProbeResult DataProbe { get; set; }

    public XmlProbeResult InfoProbe { get; set; }
}

/// <summary>Sealed diagnostic record for a generated mine or volcano floor.</summary>
internal sealed class DynamicLocationSummary
{
    public string Name { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string MapPath { get; set; } = string.Empty;
    public int Level { get; set; } = -1;
    public int LayoutId { get; set; } = -1;
    public int MapWidth { get; set; }
    public int MapHeight { get; set; }
    public int ObjectCount { get; set; }
    public int CharacterCount { get; set; }
    public int TerrainFeatureCount { get; set; }
    public int LargeTerrainFeatureCount { get; set; }
    public int ResourceClumpCount { get; set; }
    public int DebrisCount { get; set; }
    public bool MatchesSerializedGraph(DynamicLocationSummary other) => other != null
        && this.Name == other.Name && this.Kind == other.Kind
        && this.Level == other.Level && this.ObjectCount == other.ObjectCount && this.CharacterCount == other.CharacterCount
        && this.TerrainFeatureCount == other.TerrainFeatureCount && this.LargeTerrainFeatureCount == other.LargeTerrainFeatureCount
        && this.ResourceClumpCount == other.ResourceClumpCount;
    public bool MatchesRuntimeState(DynamicLocationSummary other) => this.MatchesSerializedGraph(other)
        && this.MapPath == other.MapPath && this.DebrisCount == other.DebrisCount
        && this.LayoutId == other.LayoutId && this.MapWidth == other.MapWidth && this.MapHeight == other.MapHeight;
    public string Describe() => this.Kind + " '" + this.Name + "' level=" + this.Level.ToString(CultureInfo.InvariantCulture)
        + " layout=" + this.LayoutId.ToString(CultureInfo.InvariantCulture) + " map='" + this.MapPath + "' size="
        + this.MapWidth.ToString(CultureInfo.InvariantCulture) + "x" + this.MapHeight.ToString(CultureInfo.InvariantCulture)
        + " objects=" + this.ObjectCount.ToString(CultureInfo.InvariantCulture) + " characters=" + this.CharacterCount.ToString(CultureInfo.InvariantCulture)
        + " terrain=" + this.TerrainFeatureCount.ToString(CultureInfo.InvariantCulture) + " largeTerrain=" + this.LargeTerrainFeatureCount.ToString(CultureInfo.InvariantCulture)
        + " clumps=" + this.ResourceClumpCount.ToString(CultureInfo.InvariantCulture) + " debris=" + this.DebrisCount.ToString(CultureInfo.InvariantCulture);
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
    public const string MetaFileName = "QuickSave.meta";
    public const string ReadyFileName = "READY";
    public const string InfoFileName = "SaveGameInfo";
    public const string DataRootName = "SaveGame";
    public const string InfoRootName = "Farmer";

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
            ["dynamicStateVersion"] = "1",
            ["dynamicLocationCount"] = summary.DynamicLocations.Count.ToString(CultureInfo.InvariantCulture),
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

        for (int i = 0; i < summary.DynamicLocations.Count; i++)
        {
            DynamicLocationSummary location = summary.DynamicLocations[i];
            if (location == null || string.IsNullOrWhiteSpace(location.Name)
                || (location.Kind != "MineShaft" && location.Kind != "VolcanoDungeon")
                || location.ObjectCount < 0 || location.CharacterCount < 0 || location.TerrainFeatureCount < 0
                || location.LargeTerrainFeatureCount < 0 || location.ResourceClumpCount < 0 || location.DebrisCount < 0
                || location.MapWidth < 0 || location.MapHeight < 0)
                throw new InvalidOperationException("dynamic location diagnostics are invalid at index " + i.ToString(CultureInfo.InvariantCulture));
            string prefix = "dynamicLocation." + i.ToString(CultureInfo.InvariantCulture) + ".";
            meta[prefix + "name"] = location.Name; meta[prefix + "kind"] = location.Kind;
            meta[prefix + "mapPath"] = location.MapPath ?? string.Empty;
            meta[prefix + "level"] = location.Level.ToString(CultureInfo.InvariantCulture);
            meta[prefix + "layoutId"] = location.LayoutId.ToString(CultureInfo.InvariantCulture);
            meta[prefix + "mapWidth"] = location.MapWidth.ToString(CultureInfo.InvariantCulture);
            meta[prefix + "mapHeight"] = location.MapHeight.ToString(CultureInfo.InvariantCulture);
            meta[prefix + "objects"] = location.ObjectCount.ToString(CultureInfo.InvariantCulture);
            meta[prefix + "characters"] = location.CharacterCount.ToString(CultureInfo.InvariantCulture);
            meta[prefix + "terrainFeatures"] = location.TerrainFeatureCount.ToString(CultureInfo.InvariantCulture);
            meta[prefix + "largeTerrainFeatures"] = location.LargeTerrainFeatureCount.ToString(CultureInfo.InvariantCulture);
            meta[prefix + "resourceClumps"] = location.ResourceClumpCount.ToString(CultureInfo.InvariantCulture);
            meta[prefix + "debris"] = location.DebrisCount.ToString(CultureInfo.InvariantCulture);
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

        string dynamicVersion = KeyValueFile.Get(meta, "dynamicStateVersion");
        if (dynamicVersion.Length > 0)
        {
            if (dynamicVersion != "1" || !int.TryParse(KeyValueFile.Get(meta, "dynamicLocationCount"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int dynamicCount) || dynamicCount < 0 || dynamicCount > 100)
                return Fail(result, "dynamic-state-invalid", "dynamic location snapshot metadata header is invalid");
            for (int i = 0; i < dynamicCount; i++)
            {
                string prefix = "dynamicLocation." + i.ToString(CultureInfo.InvariantCulture) + ".";
                string name = KeyValueFile.Get(meta, prefix + "name"), kind = KeyValueFile.Get(meta, prefix + "kind");
                bool valid = !string.IsNullOrWhiteSpace(name) && (kind == "MineShaft" || kind == "VolcanoDungeon")
                    && int.TryParse(KeyValueFile.Get(meta, prefix + "level"), NumberStyles.Integer, CultureInfo.InvariantCulture, out _)
                    && int.TryParse(KeyValueFile.Get(meta, prefix + "layoutId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out _)
                    && int.TryParse(KeyValueFile.Get(meta, prefix + "mapWidth"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int mapWidth) && mapWidth >= 0
                    && int.TryParse(KeyValueFile.Get(meta, prefix + "mapHeight"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int mapHeight) && mapHeight >= 0
                    && int.TryParse(KeyValueFile.Get(meta, prefix + "objects"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int objects) && objects >= 0
                    && int.TryParse(KeyValueFile.Get(meta, prefix + "characters"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int characters) && characters >= 0
                    && int.TryParse(KeyValueFile.Get(meta, prefix + "terrainFeatures"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int terrain) && terrain >= 0
                    && int.TryParse(KeyValueFile.Get(meta, prefix + "largeTerrainFeatures"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int largeTerrain) && largeTerrain >= 0
                    && int.TryParse(KeyValueFile.Get(meta, prefix + "resourceClumps"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int clumps) && clumps >= 0
                    && int.TryParse(KeyValueFile.Get(meta, prefix + "debris"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int debris) && debris >= 0;
                if (!valid) return Fail(result, "dynamic-state-invalid", "dynamic location metadata is invalid at index " + i.ToString(CultureInfo.InvariantCulture));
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
