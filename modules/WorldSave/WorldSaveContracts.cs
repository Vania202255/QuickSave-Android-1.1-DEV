using System;
using System.Collections.Generic;
using System.Linq;

namespace QuickSave.WorldSave;

public static class WorldSaveContract
{
    public const string ModuleId = "world-save";
    public const int CurrentVersion = 1;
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
    public WorldSaveRuntimeState(WorldSaveIdentity identity, WorldSaveMetadata metadata)
    {
        this.Identity = identity ?? throw new ArgumentNullException(nameof(identity));
        this.Metadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
    }

    public WorldSaveIdentity Identity { get; }
    public WorldSaveMetadata Metadata { get; }
}

public sealed class WorldSaveRawSnapshot
{
    private readonly byte[] saveGameXml;
    private readonly byte[] farmerXml;
    private readonly string[] unsupportedFindings;

    public WorldSaveRawSnapshot(WorldSaveIdentity identity, WorldSaveMetadata metadata, byte[] saveGameXml, byte[] farmerXml, bool coverageComplete, IEnumerable<string>? unsupportedFindings = null)
    {
        this.Identity = identity ?? throw new ArgumentNullException(nameof(identity));
        this.Metadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
        this.saveGameXml = saveGameXml == null ? Array.Empty<byte>() : (byte[])saveGameXml.Clone();
        this.farmerXml = farmerXml == null ? Array.Empty<byte>() : (byte[])farmerXml.Clone();
        this.CoverageComplete = coverageComplete;
        this.unsupportedFindings = unsupportedFindings == null
            ? Array.Empty<string>()
            : unsupportedFindings.Where(value => !string.IsNullOrWhiteSpace(value)).ToArray();
    }

    public WorldSaveIdentity Identity { get; }
    public WorldSaveMetadata Metadata { get; }
    public bool CoverageComplete { get; }
    public byte[] SaveGameXml => (byte[])this.saveGameXml.Clone();
    public byte[] FarmerXml => (byte[])this.farmerXml.Clone();
    public IReadOnlyList<string> UnsupportedFindings => Array.AsReadOnly((string[])this.unsupportedFindings.Clone());
}

public sealed class WorldSaveDocument
{
    private readonly byte[] saveGameXml;
    private readonly byte[] farmerXml;

    internal WorldSaveDocument(int schemaVersion, WorldSaveIdentity identity, WorldSaveMetadata metadata, byte[] saveGameXml, byte[] farmerXml, string saveGameSha256, string farmerSha256)
    {
        this.SchemaVersion = schemaVersion;
        this.Identity = identity ?? throw new ArgumentNullException(nameof(identity));
        this.Metadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
        this.saveGameXml = (byte[])saveGameXml.Clone();
        this.farmerXml = (byte[])farmerXml.Clone();
        this.SaveGameSha256 = saveGameSha256 ?? string.Empty;
        this.FarmerSha256 = farmerSha256 ?? string.Empty;
    }

    public int SchemaVersion { get; }
    public WorldSaveIdentity Identity { get; }
    public WorldSaveMetadata Metadata { get; }
    public byte[] SaveGameXml => (byte[])this.saveGameXml.Clone();
    public byte[] FarmerXml => (byte[])this.farmerXml.Clone();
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

    internal WorldSaveRestorePlan(WorldSaveDocument document)
    {
        this.Identity = document.Identity;
        this.Metadata = document.Metadata;
        this.saveGameXml = document.SaveGameXml;
        this.farmerXml = document.FarmerXml;
        this.SaveGameSha256 = document.SaveGameSha256;
        this.FarmerSha256 = document.FarmerSha256;
    }

    public WorldSaveIdentity Identity { get; }
    public WorldSaveMetadata Metadata { get; }
    public byte[] SaveGameXml => (byte[])this.saveGameXml.Clone();
    public byte[] FarmerXml => (byte[])this.farmerXml.Clone();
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

public interface IWorldSaveRestoreTarget
{
    void Load(WorldSaveRestorePlan plan);
    WorldSaveRuntimeState ReadCurrentState();
}
