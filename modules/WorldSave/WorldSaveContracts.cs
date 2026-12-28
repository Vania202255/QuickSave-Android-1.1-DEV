using System;
using System.Collections.Generic;
using System.Linq;

namespace QuickSave.WorldSave;

public static class WorldSaveContract
{
    public const string ModuleId = "world-save";
    public const int CurrentVersion = 3;
    public const string SaveGameRoot = "SaveGame";
    public const string FarmerRoot = "Farmer";
}

public sealed class WorldSaveIdentity : IEquatable<WorldSaveIdentity>
{
    public WorldSaveIdentity(long saveUniqueId, string saveName, string playerName, string farmName)
    {
        this.SaveUniqueId = saveUniqueId;
        this.SaveName = saveName ?? string.Empty;
        this.PlayerName = playerName ?? string.Empty;
        this.FarmName = farmName ?? string.Empty;
    }

    public long SaveUniqueId { get; }
    public string SaveName { get; }
    public string PlayerName { get; }
    public string FarmName { get; }

    public bool IsValid => this.SaveUniqueId != 0
        && !string.IsNullOrWhiteSpace(this.SaveName)
        && !string.IsNullOrWhiteSpace(this.PlayerName)
        && !string.IsNullOrWhiteSpace(this.FarmName);

    public bool Equals(WorldSaveIdentity? other) => other != null
        && this.SaveUniqueId == other.SaveUniqueId
        && string.Equals(this.SaveName, other.SaveName, StringComparison.Ordinal)
        && string.Equals(this.PlayerName, other.PlayerName, StringComparison.Ordinal)
        && string.Equals(this.FarmName, other.FarmName, StringComparison.Ordinal);

    public override bool Equals(object? obj) => this.Equals(obj as WorldSaveIdentity);
    public override int GetHashCode() => HashCode.Combine(this.SaveUniqueId, this.SaveName, this.PlayerName, this.FarmName);
}


public sealed class WorldSaveLocationDescriptor : IEquatable<WorldSaveLocationDescriptor>
{
    public WorldSaveLocationDescriptor(string name, string runtimeType, string mapPath,
        bool mapLoaded = false, string? loadedMapPath = null, string? mapFingerprint = null)
    {
        this.Name = name ?? string.Empty;
        this.RuntimeType = runtimeType ?? string.Empty;
        this.MapPath = mapPath ?? string.Empty;
        this.MapLoaded = mapLoaded;
        this.LoadedMapPath = loadedMapPath ?? string.Empty;
        this.MapFingerprint = mapFingerprint ?? string.Empty;
    }
    public string Name { get; }
    public string RuntimeType { get; }
    public string MapPath { get; }
    public bool MapLoaded { get; }
    public string LoadedMapPath { get; }
    public string MapFingerprint { get; }
    public bool IsValid => !string.IsNullOrWhiteSpace(this.Name)
        && !string.IsNullOrWhiteSpace(this.RuntimeType)
        && !string.IsNullOrWhiteSpace(this.MapPath)
        && (this.MapLoaded
            ? !string.IsNullOrWhiteSpace(this.LoadedMapPath) && WorldSaveMapFingerprintCodec.IsValid(this.MapFingerprint)
            : string.IsNullOrEmpty(this.MapFingerprint));
    public bool Equals(WorldSaveLocationDescriptor? other) => other != null
        && string.Equals(this.Name, other.Name, StringComparison.Ordinal)
        && string.Equals(this.RuntimeType, other.RuntimeType, StringComparison.Ordinal)
        && string.Equals(this.MapPath, other.MapPath, StringComparison.Ordinal)
        && this.MapLoaded == other.MapLoaded
        && string.Equals(this.LoadedMapPath, other.LoadedMapPath, StringComparison.Ordinal)
        && string.Equals(this.MapFingerprint, other.MapFingerprint, StringComparison.Ordinal);
    public override bool Equals(object? obj) => this.Equals(obj as WorldSaveLocationDescriptor);
    public override int GetHashCode() => HashCode.Combine(this.Name, this.RuntimeType, this.MapPath,
        this.MapLoaded, this.LoadedMapPath, this.MapFingerprint);

}

internal readonly struct WorldSaveMapFingerprintParts
{
    public WorldSaveMapFingerprintParts(string structuralHash, bool isComposite, bool textureComplete, string textureHash)
    {
        this.StructuralHash = structuralHash;
        this.IsComposite = isComposite;
        this.TextureComplete = textureComplete;
        this.TextureHash = textureHash;
    }

    public string StructuralHash { get; }
    public bool IsComposite { get; }
    public bool TextureComplete { get; }
    public string TextureHash { get; }
}

internal static class WorldSaveMapFingerprintCodec
{
    private const string Prefix = "WSMF2:";

    public static bool IsValid(string value) => TryParse(value, out _);

    public static bool TryParse(string value, out WorldSaveMapFingerprintParts parts)
    {
        parts = default;
        if (IsSha256(value))
        {
            parts = new WorldSaveMapFingerprintParts(value, isComposite: false,
                textureComplete: false, textureHash: string.Empty);
            return true;
        }
        if (string.IsNullOrEmpty(value) || !value.StartsWith(Prefix, StringComparison.Ordinal))
            return false;

        string[] fields = value.Split(':');
        if (fields.Length != 4
            || !string.Equals(fields[0], "WSMF2", StringComparison.Ordinal)
            || !IsSha256(fields[1])
            || (fields[2] != "0" && fields[2] != "1"))
            return false;

        bool complete = fields[2] == "1";
        if (complete ? !IsSha256(fields[3]) : fields[3].Length != 0)
            return false;

        parts = new WorldSaveMapFingerprintParts(fields[1], isComposite: true,
            textureComplete: complete, textureHash: fields[3]);
        return true;
    }

    public static bool Matches(string expected, string actual)
    {
        if (!TryParse(expected, out WorldSaveMapFingerprintParts left)
            || !TryParse(actual, out WorldSaveMapFingerprintParts right)
            || !string.Equals(left.StructuralHash, right.StructuralHash, StringComparison.Ordinal))
            return false;

        return !(left.IsComposite && right.IsComposite && left.TextureComplete && right.TextureComplete)
            || string.Equals(left.TextureHash, right.TextureHash, StringComparison.Ordinal);
    }

    private static bool IsSha256(string value)
    {
        if (value == null || value.Length != 64)
            return false;
        foreach (char c in value)
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')))
                return false;
        return true;
    }
}

/// <summary>Captured world date and source game version; version is provenance, not slot identity.</summary>
public sealed class WorldSaveMetadata
{
    public WorldSaveMetadata(int dayOfMonth, string season, int year, string captureGameVersion)
    {
        this.DayOfMonth = dayOfMonth;
        this.Season = season ?? string.Empty;
        this.Year = year;
        this.CaptureGameVersion = captureGameVersion ?? string.Empty;
    }

    public int DayOfMonth { get; }
    public string Season { get; }
    public int Year { get; }
    public string CaptureGameVersion { get; }

    public bool IsValid => this.DayOfMonth >= 1 && this.DayOfMonth <= 28
        && !string.IsNullOrWhiteSpace(this.Season)
        && this.Year >= 1
        && !string.IsNullOrWhiteSpace(this.CaptureGameVersion);

    public bool MatchesRestoredWorld(WorldSaveMetadata? other) => other != null
        && this.DayOfMonth == other.DayOfMonth
        && string.Equals(this.Season, other.Season, StringComparison.Ordinal)
        && this.Year == other.Year;
}

public sealed class WorldSaveRuntimeState
{
    private readonly WorldSaveLocationDescriptor[] locations;
    private readonly byte[] saveGameXml;
    private readonly byte[] farmerXml;

    public WorldSaveRuntimeState(WorldSaveIdentity identity, WorldSaveMetadata metadata,
        IEnumerable<WorldSaveLocationDescriptor> locations, byte[]? saveGameXml = null, byte[]? farmerXml = null)
    {
        this.Identity = identity ?? throw new ArgumentNullException(nameof(identity));
        this.Metadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
        this.locations = locations == null ? Array.Empty<WorldSaveLocationDescriptor>() : locations.ToArray();
        this.saveGameXml = saveGameXml == null ? Array.Empty<byte>() : (byte[])saveGameXml.Clone();
        this.farmerXml = farmerXml == null ? Array.Empty<byte>() : (byte[])farmerXml.Clone();
    }

    public WorldSaveIdentity Identity { get; }
    public WorldSaveMetadata Metadata { get; }
    public IReadOnlyList<WorldSaveLocationDescriptor> Locations => Array.AsReadOnly((WorldSaveLocationDescriptor[])this.locations.Clone());

    /// <summary>
    /// Fresh vanilla-format payloads serialized from the live world after SaveGame.Load.
    /// These are compared field-by-field against the captured plan; they are not persisted.
    /// </summary>
    public byte[] SaveGameXml => (byte[])this.saveGameXml.Clone();
    public byte[] FarmerXml => (byte[])this.farmerXml.Clone();
    internal byte[] SaveGameXmlUnsafe => this.saveGameXml;
    internal byte[] FarmerXmlUnsafe => this.farmerXml;
}

public sealed class WorldSaveRawSnapshot
{
    private readonly byte[] saveGameXml;
    private readonly byte[] farmerXml;
    private readonly WorldSaveLocationDescriptor[] locations;
    private readonly string[] unsupportedFindings;
    public WorldSaveRawSnapshot(WorldSaveIdentity identity, WorldSaveMetadata metadata, byte[] saveGameXml, byte[] farmerXml, bool coverageComplete, IEnumerable<WorldSaveLocationDescriptor> locations, IEnumerable<string>? unsupportedFindings = null)
    {
        this.Identity = identity ?? throw new ArgumentNullException(nameof(identity));
        this.Metadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
        this.saveGameXml = saveGameXml == null ? Array.Empty<byte>() : (byte[])saveGameXml.Clone();
        this.farmerXml = farmerXml == null ? Array.Empty<byte>() : (byte[])farmerXml.Clone();
        this.locations = locations == null ? Array.Empty<WorldSaveLocationDescriptor>() : locations.ToArray();
        this.CoverageComplete = coverageComplete;
        this.unsupportedFindings = unsupportedFindings == null ? Array.Empty<string>() : unsupportedFindings.Where(value => !string.IsNullOrWhiteSpace(value)).ToArray();
    }
    public WorldSaveIdentity Identity { get; }
    public WorldSaveMetadata Metadata { get; }
    public bool CoverageComplete { get; }
    public byte[] SaveGameXml => (byte[])this.saveGameXml.Clone();
    public byte[] FarmerXml => (byte[])this.farmerXml.Clone();
    internal byte[] SaveGameXmlUnsafe => this.saveGameXml;
    internal byte[] FarmerXmlUnsafe => this.farmerXml;
    public IReadOnlyList<WorldSaveLocationDescriptor> Locations => Array.AsReadOnly((WorldSaveLocationDescriptor[])this.locations.Clone());
    public IReadOnlyList<string> UnsupportedFindings => Array.AsReadOnly((string[])this.unsupportedFindings.Clone());
}

public sealed class WorldSaveDocument
{
    private readonly byte[] saveGameXml;
    private readonly byte[] farmerXml;
    private readonly WorldSaveLocationDescriptor[] locations;
    internal WorldSaveDocument(int schemaVersion, WorldSaveIdentity identity, WorldSaveMetadata metadata, IEnumerable<WorldSaveLocationDescriptor> locations, byte[] saveGameXml, byte[] farmerXml, string saveGameSha256, string farmerSha256)
    {
        this.SchemaVersion = schemaVersion;
        this.Identity = identity ?? throw new ArgumentNullException(nameof(identity));
        this.Metadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
        this.locations = locations == null ? Array.Empty<WorldSaveLocationDescriptor>() : locations.ToArray();
        this.saveGameXml = (byte[])saveGameXml.Clone();
        this.farmerXml = (byte[])farmerXml.Clone();
        this.SaveGameSha256 = saveGameSha256 ?? string.Empty;
        this.FarmerSha256 = farmerSha256 ?? string.Empty;
    }
    public int SchemaVersion { get; }
    public WorldSaveIdentity Identity { get; }
    public WorldSaveMetadata Metadata { get; }
    public IReadOnlyList<WorldSaveLocationDescriptor> Locations => Array.AsReadOnly((WorldSaveLocationDescriptor[])this.locations.Clone());
    public byte[] SaveGameXml => (byte[])this.saveGameXml.Clone();
    public byte[] FarmerXml => (byte[])this.farmerXml.Clone();
    internal byte[] SaveGameXmlUnsafe => this.saveGameXml;
    internal byte[] FarmerXmlUnsafe => this.farmerXml;
    public long SaveGameLength => this.saveGameXml.LongLength;
    public long FarmerLength => this.farmerXml.LongLength;
    public string SaveGameSha256 { get; }
    public string FarmerSha256 { get; }
}

public enum WorldSaveErrorCode
{
    None = 0,
    InvalidIdentity,
    InvalidMetadata,
    IncompleteCoverage,
    EmptySaveGamePayload,
    EmptyFarmerPayload,
    InvalidSaveGameXml,
    InvalidFarmerXml,
    WrongSaveGameRoot,
    WrongFarmerRoot,
    UnsupportedSchemaVersion,
    IdentityMismatch,
    SaveGameHashMismatch,
    FarmerHashMismatch,
    RuntimeLoadFailed,
    PostLoadIdentityUnavailable,
    PostLoadIdentityMismatch,
    PostLoadWorldStateMismatch,
    AdapterFailure,
    InvalidLocationManifest,
    PostLoadLocationManifestMismatch,
    PostLoadSemanticMismatch,
}

public sealed class WorldSaveCaptureResult
{
    internal WorldSaveCaptureResult(WorldSaveDocument? document, WorldSaveErrorCode errorCode, string message)
    {
        this.Document = document;
        this.ErrorCode = errorCode;
        this.Message = message ?? string.Empty;
    }

    public bool Success => this.Document != null && this.ErrorCode == WorldSaveErrorCode.None;
    public WorldSaveDocument? Document { get; }
    public WorldSaveErrorCode ErrorCode { get; }
    public string Message { get; }
    internal static WorldSaveCaptureResult Succeeded(WorldSaveDocument document) => new WorldSaveCaptureResult(document, WorldSaveErrorCode.None, string.Empty);
    internal static WorldSaveCaptureResult Failed(WorldSaveErrorCode code, string message) => new WorldSaveCaptureResult(null, code, message);
}

public sealed class WorldSaveRestorePlan
{
    private readonly byte[] saveGameXml;
    private readonly byte[] farmerXml;
    private readonly WorldSaveLocationDescriptor[] locations;
    internal WorldSaveRestorePlan(WorldSaveDocument document)
    {
        this.Identity = document.Identity;
        this.Metadata = document.Metadata;
        this.locations = document.Locations.ToArray();
        // The document owns immutable backing arrays; the plan shares them internally
        // and still exposes defensive copies through its public properties.
        this.saveGameXml = document.SaveGameXmlUnsafe;
        this.farmerXml = document.FarmerXmlUnsafe;
        this.SaveGameSha256 = document.SaveGameSha256;
        this.FarmerSha256 = document.FarmerSha256;
    }
    public WorldSaveIdentity Identity { get; }
    public WorldSaveMetadata Metadata { get; }
    public IReadOnlyList<WorldSaveLocationDescriptor> Locations => Array.AsReadOnly((WorldSaveLocationDescriptor[])this.locations.Clone());
    public byte[] SaveGameXml => (byte[])this.saveGameXml.Clone();
    public byte[] FarmerXml => (byte[])this.farmerXml.Clone();
    internal byte[] SaveGameXmlUnsafe => this.saveGameXml;
    internal byte[] FarmerXmlUnsafe => this.farmerXml;
    public string SaveGameSha256 { get; }
    public string FarmerSha256 { get; }
}

public sealed class WorldSavePreflightResult
{
    internal WorldSavePreflightResult(WorldSaveRestorePlan? plan, WorldSaveErrorCode errorCode, string message)
    {
        this.Plan = plan;
        this.ErrorCode = errorCode;
        this.Message = message ?? string.Empty;
    }

    public bool Success => this.Plan != null && this.ErrorCode == WorldSaveErrorCode.None;
    public WorldSaveRestorePlan? Plan { get; }
    public WorldSaveErrorCode ErrorCode { get; }
    public string Message { get; }
}

public enum WorldSaveRestoreStatus
{
    PreflightRejected = 0,
    LoadFailed,
    PostLoadValidationFailed,
    PostLoadMismatch,
    PostLoadWorldStateMismatch,
    Restored,
    PostLoadLocationMismatch,
    PostLoadSemanticMismatch,
}

public sealed class WorldSaveRestoreResult
{
    internal WorldSaveRestoreResult(WorldSaveRestoreStatus status, WorldSaveErrorCode errorCode, string message)
    {
        this.Status = status;
        this.ErrorCode = errorCode;
        this.Message = message ?? string.Empty;
    }

    public WorldSaveRestoreStatus Status { get; }
    public WorldSaveErrorCode ErrorCode { get; }
    public string Message { get; }
    public bool Success => this.Status == WorldSaveRestoreStatus.Restored && this.ErrorCode == WorldSaveErrorCode.None;
}

public interface IWorldSaveSnapshotSource
{
    WorldSaveRawSnapshot Capture();
}

