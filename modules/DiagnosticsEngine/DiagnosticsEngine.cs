using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;

namespace QuickSave.Diagnostics;

/// <summary>
/// Bounded, passive diagnostics buffer. It has no SMAPI/Stardew/QuickSaveCore references,
/// performs no I/O, invokes no callbacks, and never receives live game objects.
/// </summary>
public sealed class DiagnosticsEngine
{
    private const int ReportSchemaVersion = 1;

    private static readonly JsonSerializerOptions ReportJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        MaxDepth = 16
    };

    private readonly object gate = new();
    private readonly Queue<DiagnosticEvent> events = new();
    private readonly DiagnosticsEngineOptions options;
    private readonly Func<DateTimeOffset> utcNow;

    private DiagnosticSessionInfo? session;
    private long sequence;
    private long acceptedEvents;
    private long droppedEvents;
    private long rejectedEvents;
    private int bufferedBytes;

    public DiagnosticsEngine(
        DiagnosticsEngineOptions? options = null,
        Func<DateTimeOffset>? utcNow = null)
    {
        this.options = options ?? new DiagnosticsEngineOptions();
        this.ValidateOptions(this.options);
        this.utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    public DiagnosticRecordResult TryStartSession(DiagnosticSessionDescriptor descriptor)
    {
        if (descriptor is null)
            return this.Reject(DiagnosticRecordResult.RejectedInvalid);

        lock (this.gate)
        {
            if (this.session is not null && this.session.CompletedUtc is null)
                return DiagnosticRecordResult.RejectedSessionActive;

            if (!TryNormalizeToken(descriptor.GameVersion, this.options.MaximumTokenLength, out string gameVersion)
                || !TryNormalizeToken(descriptor.SmapiVersion, this.options.MaximumTokenLength, out string smapiVersion)
                || !TryNormalizeToken(descriptor.ModVersion, this.options.MaximumTokenLength, out string modVersion)
                || !TryNormalizeToken(descriptor.Platform, this.options.MaximumTokenLength, out string platform)
                || !TryNormalizeToken(descriptor.Architecture, this.options.MaximumTokenLength, out string architecture))
            {
                this.rejectedEvents++;
                return DiagnosticRecordResult.RejectedInvalid;
            }

            this.events.Clear();
            this.sequence = 0;
            this.acceptedEvents = 0;
            this.droppedEvents = 0;
            this.rejectedEvents = 0;
            this.bufferedBytes = 0;

            this.session = new DiagnosticSessionInfo(
                Guid.NewGuid().ToString("N"),
                this.UtcNow(),
                null,
                gameVersion,
                smapiVersion,
                modVersion,
                platform,
                architecture);

            return DiagnosticRecordResult.Accepted;
        }
    }

    /// <summary>
    /// Records one value-only event. Invalid or oversized records are rejected locally;
    /// no exception is allowed to escape into a save/load caller.
    /// </summary>
    public DiagnosticRecordResult TryRecord(DiagnosticEventInput input)
    {
        if (input is null)
            return this.Reject(DiagnosticRecordResult.RejectedInvalid);

        lock (this.gate)
        {
            if (this.session is null)
            {
                this.rejectedEvents++;
                return DiagnosticRecordResult.RejectedNoSession;
            }

            if (this.session.CompletedUtc is not null)
            {
                this.rejectedEvents++;
                return DiagnosticRecordResult.RejectedSessionCompleted;
            }

            if (!this.TryNormalizeInput(input, out NormalizedEvent normalized))
            {
                this.rejectedEvents++;
                return DiagnosticRecordResult.RejectedInvalid;
            }

            long nextSequence = this.sequence + 1;
            DiagnosticEvent item = new(
                this.session.SessionId,
                nextSequence,
                this.UtcNow(),
                normalized.ModuleId,
                input.Phase,
                normalized.Stage,
                normalized.EventType,
                input.Severity,
                input.Outcome,
                normalized.ReasonCode,
                normalized.OperationId,
                normalized.SubjectIdSha256,
                normalized.RuntimeType,
                normalized.Collection,
                input.Coverage,
                input.ObservedCount,
                input.ExpectedCount,
                normalized.PayloadFormat,
                input.PayloadLength,
                normalized.PayloadSha256,
                input.EntityIndex,
                input.EntityCount,
                input.DurationMilliseconds,
                normalized.ExceptionType,
                input.ExceptionHResult,
                normalized.ExceptionStackSha256);

            int itemBytes = EstimateUtf8Bytes(item);
            if (itemBytes > this.options.MaximumBufferedBytes)
            {
                this.rejectedEvents++;
                return DiagnosticRecordResult.RejectedTooLarge;
            }

            while (this.events.Count >= this.options.MaximumEvents
                || this.bufferedBytes + itemBytes > this.options.MaximumBufferedBytes)
            {
                if (this.events.Count == 0)
                {
                    this.rejectedEvents++;
                    return DiagnosticRecordResult.RejectedTooLarge;
                }

                DiagnosticEvent removed = this.events.Dequeue();
                this.bufferedBytes -= EstimateUtf8Bytes(removed);
                this.droppedEvents++;
            }

            this.sequence = nextSequence;
            this.events.Enqueue(item);
            this.bufferedBytes += itemBytes;
            this.acceptedEvents++;
            return DiagnosticRecordResult.Accepted;
        }
    }

    /// <summary>Marks the current session complete. Repeated completion is harmless.</summary>
    public bool TryCompleteSession()
    {
        lock (this.gate)
        {
            if (this.session is null)
                return false;

            if (this.session.CompletedUtc is null)
                this.session = this.session with { CompletedUtc = this.UtcNow() };

            return true;
        }
    }

    public bool TryGetSnapshot(out DiagnosticReport? report)
    {
        lock (this.gate)
        {
            if (this.session is null)
            {
                report = null;
                return false;
            }

            report = this.CreateReportSnapshot();
            return true;
        }
    }

    /// <summary>
    /// Serializes a bounded report to UTF-8 JSON bytes. The caller owns export timing and
    /// destination (for example, Downloads after game exit); this engine never writes files.
    /// </summary>
    public bool TryCreateReport(out byte[] reportBytes)
    {
        reportBytes = Array.Empty<byte>();
        DiagnosticReport? report;

        lock (this.gate)
        {
            if (this.session is null)
                return false;

            report = this.CreateReportSnapshot();
        }

        try
        {
            byte[] serialized = JsonSerializer.SerializeToUtf8Bytes(report, ReportJsonOptions);
            if (serialized.Length > this.options.MaximumReportBytes)
                return false;

            reportBytes = serialized;
            return true;
        }
        catch (Exception)
        {
            // Diagnostics must never turn a save/load operation into a failure.
            reportBytes = Array.Empty<byte>();
            return false;
        }
    }

    private DiagnosticReport CreateReportSnapshot()
    {
        DiagnosticSessionInfo current = this.session
            ?? throw new InvalidOperationException("A diagnostic session is required.");

        return new DiagnosticReport(
            ReportSchemaVersion,
            current,
            new DiagnosticStatistics(
                this.acceptedEvents,
                this.droppedEvents,
                this.rejectedEvents,
                this.events.Count,
                this.bufferedBytes,
                current.CompletedUtc is null),
            Array.AsReadOnly(this.events.ToArray()));
    }

    private bool TryNormalizeInput(DiagnosticEventInput input, out NormalizedEvent normalized)
    {
        normalized = default;

        if (!Enum.IsDefined(input.Phase)
            || !Enum.IsDefined(input.Severity)
            || !Enum.IsDefined(input.Outcome)
            || !Enum.IsDefined(input.Coverage))
            return false;

        if (!TryNormalizeToken(input.ModuleId, this.options.MaximumTokenLength, out string moduleId)
            || !TryNormalizeToken(input.Stage, this.options.MaximumTokenLength, out string stage)
            || !TryNormalizeToken(input.EventType, this.options.MaximumTokenLength, out string eventType)
            || !TryNormalizeToken(input.ReasonCode, this.options.MaximumTokenLength, out string reasonCode))
            return false;

        if (!TryOptionalOpaqueId(input.OperationId, out string? operationId)
            || !TryOptionalToken(input.Collection, this.options.MaximumTokenLength, out string? collection)
            || !TryOptionalToken(input.PayloadFormat, this.options.MaximumTokenLength, out string? payloadFormat)
            || !TryOptionalTypeName(input.RuntimeType, this.options.MaximumTypeNameLength, out string? runtimeType)
            || !TryOptionalTypeName(input.ExceptionType, this.options.MaximumTypeNameLength, out string? exceptionType)
            || !TryOptionalHash(input.SubjectIdSha256, out string? subjectHash)
            || !TryOptionalHash(input.PayloadSha256, out string? payloadHash)
            || !TryOptionalHash(input.ExceptionStackSha256, out string? stackHash))
            return false;

        bool hasPayloadMetadata = input.PayloadFormat is not null
            || input.PayloadLength.HasValue
            || input.PayloadSha256 is not null;
        if (hasPayloadMetadata
            && (payloadFormat is null || !input.PayloadLength.HasValue || payloadHash is null || input.PayloadLength.Value < 0))
            return false;

        if (input.ObservedCount.HasValue != input.ExpectedCount.HasValue
            || input.ObservedCount < 0
            || input.ExpectedCount < 0)
            return false;

        if (input.EntityIndex.HasValue != input.EntityCount.HasValue
            || input.EntityIndex < 0
            || input.EntityCount < 0
            || (input.EntityIndex.HasValue && input.EntityCount.HasValue && input.EntityIndex.Value >= input.EntityCount.Value))
            return false;

        if (input.DurationMilliseconds < 0)
            return false;

        if (input.ExceptionHResult.HasValue && exceptionType is null)
            return false;

        if (stackHash is not null && exceptionType is null)
            return false;

        normalized = new NormalizedEvent(
            moduleId,
            stage,
            eventType,
            reasonCode,
            operationId,
            subjectHash,
            runtimeType,
            collection,
            payloadFormat,
            payloadHash,
            exceptionType,
            stackHash);
        return true;
    }

    private DiagnosticRecordResult Reject(DiagnosticRecordResult result)
    {
        lock (this.gate)
            this.rejectedEvents++;
        return result;
    }

    private DateTimeOffset UtcNow()
    {
        try { return this.utcNow().ToUniversalTime(); }
        catch (Exception) { return DateTimeOffset.UtcNow; }
    }

    private void ValidateOptions(DiagnosticsEngineOptions value)
    {
        if (value.MaximumEvents < 1 || value.MaximumEvents > 100_000)
            throw new ArgumentOutOfRangeException(nameof(value.MaximumEvents));
        if (value.MaximumBufferedBytes < 1024 || value.MaximumBufferedBytes > 64 * 1024 * 1024)
            throw new ArgumentOutOfRangeException(nameof(value.MaximumBufferedBytes));
        if (value.MaximumReportBytes < value.MaximumBufferedBytes || value.MaximumReportBytes > 128 * 1024 * 1024)
            throw new ArgumentOutOfRangeException(nameof(value.MaximumReportBytes));
        if (value.MaximumTokenLength < 8 || value.MaximumTokenLength > 512)
            throw new ArgumentOutOfRangeException(nameof(value.MaximumTokenLength));
        if (value.MaximumTypeNameLength < 16 || value.MaximumTypeNameLength > 1024)
            throw new ArgumentOutOfRangeException(nameof(value.MaximumTypeNameLength));
    }

    private static bool TryNormalizeToken(string? value, int maximumLength, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        string candidate = value.Trim();
        if (candidate.Length == 0 || candidate.Length > maximumLength)
            return false;

        foreach (char c in candidate)
        {
            bool allowed = (c >= 'a' && c <= 'z')
                || (c >= 'A' && c <= 'Z')
                || (c >= '0' && c <= '9')
                || c == '.' || c == '_' || c == '-' || c == ':' || c == '+';

            if (!allowed)
                return false;
        }

        normalized = candidate;
        return true;
    }

    private static bool TryNormalizeTypeName(string? value, int maximumLength, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        string candidate = value.Trim();
        if (candidate.Length == 0 || candidate.Length > maximumLength)
            return false;

        foreach (char c in candidate)
        {
            bool allowed = (c >= 'a' && c <= 'z')
                || (c >= 'A' && c <= 'Z')
                || (c >= '0' && c <= '9')
                || c == '.' || c == '_' || c == '+' || c == (char)96
                || c == '[' || c == ']' || c == '<' || c == '>' || c == ','
                || c == '?' || c == '&' || c == '*';

            if (!allowed)
                return false;
        }

        normalized = candidate;
        return true;
    }

    private static bool TryOptionalOpaqueId(string? value, out string? normalized)
    {
        if (value is null)
        {
            normalized = null;
            return true;
        }

        if (value.Length == 32)
        {
            foreach (char c in value)
            {
                bool hex = (c >= '0' && c <= '9')
                    || (c >= 'a' && c <= 'f')
                    || (c >= 'A' && c <= 'F');
                if (!hex)
                {
                    normalized = null;
                    return false;
                }
            }

            normalized = value.ToLowerInvariant();
            return true;
        }

        normalized = null;
        return false;
    }

    private static bool TryOptionalToken(string? value, int maximumLength, out string? normalized)
    {
        if (value is null)
        {
            normalized = null;
            return true;
        }

        if (TryNormalizeToken(value, maximumLength, out string candidate))
        {
            normalized = candidate;
            return true;
        }

        normalized = null;
        return false;
    }

    private static bool TryOptionalTypeName(string? value, int maximumLength, out string? normalized)
    {
        if (value is null)
        {
            normalized = null;
            return true;
        }

        if (TryNormalizeTypeName(value, maximumLength, out string candidate))
        {
            normalized = candidate;
            return true;
        }

        normalized = null;
        return false;
    }

    private static bool TryOptionalHash(string? value, out string? normalized)
    {
        if (value is null)
        {
            normalized = null;
            return true;
        }

        if (IsSha256(value))
        {
            normalized = value.ToLowerInvariant();
            return true;
        }

        normalized = null;
        return false;
    }

    private static bool IsSha256(string value)
    {
        if (value.Length != 64)
            return false;

        foreach (char c in value)
        {
            bool hex = (c >= '0' && c <= '9')
                || (c >= 'a' && c <= 'f')
                || (c >= 'A' && c <= 'F');
            if (!hex)
                return false;
        }

        return true;
    }

    private static int EstimateUtf8Bytes(DiagnosticEvent item)
    {
        int size = 256;
        size += Encoding.UTF8.GetByteCount(item.SessionId);
        size += Encoding.UTF8.GetByteCount(item.ModuleId);
        size += Encoding.UTF8.GetByteCount(item.Stage);
        size += Encoding.UTF8.GetByteCount(item.EventType);
        size += Encoding.UTF8.GetByteCount(item.ReasonCode);
        size += OptionalBytes(item.OperationId);
        size += OptionalBytes(item.SubjectIdSha256);
        size += OptionalBytes(item.RuntimeType);
        size += OptionalBytes(item.Collection);
        size += OptionalBytes(item.PayloadFormat);
        size += OptionalBytes(item.PayloadSha256);
        size += OptionalBytes(item.ExceptionType);
        size += OptionalBytes(item.ExceptionStackSha256);
        return size;
    }

    private static int OptionalBytes(string? value)
        => value is null ? 0 : Encoding.UTF8.GetByteCount(value);

    private readonly record struct NormalizedEvent(
        string ModuleId,
        string Stage,
        string EventType,
        string ReasonCode,
        string? OperationId,
        string? SubjectIdSha256,
        string? RuntimeType,
        string? Collection,
        string? PayloadFormat,
        string? PayloadSha256,
        string? ExceptionType,
        string? ExceptionStackSha256);
}
