namespace QuickSave.Diagnostics;

public enum DiagnosticSeverity { Trace, Information, Warning, Error, Critical }

public enum DiagnosticPhase
{
    Runtime, Capture, EntityAudit, Serialization, Integrity,
    RestorePreflight, Restore, PostRestoreValidation, Transaction, Export
}

public enum DiagnosticOutcome
{
    Started, Succeeded, Skipped, Rejected, Partial, Failed, Unknown
}

public enum DiagnosticCoverage { NotApplicable, Complete, Partial, Unknown }

public enum DiagnosticRecordResult
{
    Accepted, RejectedNoSession, RejectedSessionActive,
    RejectedSessionCompleted, RejectedInvalid, RejectedTooLarge
}

/// <summary>
/// Runtime metadata only. Deliberately excludes save names, player names, file paths,
/// arbitrary key/value bags, game objects, and serialized payload contents.
/// </summary>
public sealed record DiagnosticSessionDescriptor(
    string GameVersion,
    string SmapiVersion,
    string ModVersion,
    string Platform,
    string Architecture);

public sealed record DiagnosticSessionInfo(
    string SessionId,
    System.DateTimeOffset StartedUtc,
    System.DateTimeOffset? CompletedUtc,
    string GameVersion,
    string SmapiVersion,
    string ModVersion,
    string Platform,
    string Architecture);

/// <summary>
/// A safe, value-only event supplied by an adapter. Payload evidence is digest/length
/// metadata only; there is intentionally no byte[], object, Exception, or message field.
/// </summary>
public sealed record DiagnosticEventInput(
    string ModuleId,
    DiagnosticPhase Phase,
    string Stage,
    string EventType,
    DiagnosticSeverity Severity,
    DiagnosticOutcome Outcome,
    string ReasonCode,
    string? OperationId = null,
    string? SubjectIdSha256 = null,
    string? RuntimeType = null,
    string? Collection = null,
    DiagnosticCoverage Coverage = DiagnosticCoverage.NotApplicable,
    int? ObservedCount = null,
    int? ExpectedCount = null,
    string? PayloadFormat = null,
    long? PayloadLength = null,
    string? PayloadSha256 = null,
    int? EntityIndex = null,
    int? EntityCount = null,
    long? DurationMilliseconds = null,
    string? ExceptionType = null,
    int? ExceptionHResult = null,
    string? ExceptionStackSha256 = null);

public sealed record DiagnosticEvent(
    string SessionId,
    long Sequence,
    System.DateTimeOffset TimestampUtc,
    string ModuleId,
    DiagnosticPhase Phase,
    string Stage,
    string EventType,
    DiagnosticSeverity Severity,
    DiagnosticOutcome Outcome,
    string ReasonCode,
    string? OperationId,
    string? SubjectIdSha256,
    string? RuntimeType,
    string? Collection,
    DiagnosticCoverage Coverage,
    int? ObservedCount,
    int? ExpectedCount,
    string? PayloadFormat,
    long? PayloadLength,
    string? PayloadSha256,
    int? EntityIndex,
    int? EntityCount,
    long? DurationMilliseconds,
    string? ExceptionType,
    int? ExceptionHResult,
    string? ExceptionStackSha256);

public sealed record DiagnosticStatistics(
    long AcceptedEvents,
    long DroppedEvents,
    long RejectedEvents,
    int BufferedEvents,
    int BufferedBytes,
    bool SessionActive);

public sealed record DiagnosticReport(
    int SchemaVersion,
    DiagnosticSessionInfo Session,
    DiagnosticStatistics Statistics,
    System.Collections.Generic.IReadOnlyList<DiagnosticEvent> Events);

public sealed record DiagnosticsEngineOptions
{
    public int MaximumEvents { get; init; } = 4096;
    public int MaximumBufferedBytes { get; init; } = 2 * 1024 * 1024;
    public int MaximumReportBytes { get; init; } = 4 * 1024 * 1024;
    public int MaximumTokenLength { get; init; } = 96;
    public int MaximumTypeNameLength { get; init; } = 256;
}
