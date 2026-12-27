using System;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using QuickSave.Diagnostics;

var tests = new (string Name, Action Run)[]
{
    ("session starts and records value-only events", SessionAndRecord),
    ("record before session is rejected", RejectBeforeSession),
    ("second active session is rejected", RejectSecondActiveSession),
    ("completed session is idempotent and immutable", CompletedSession),
    ("event ring buffer evicts oldest and counts drops", RingBufferEviction),
    ("byte budget evicts oldest events", ByteBudget),
    ("oversized event is rejected", OversizedEvent),
    ("path and save-name tokens are rejected", RejectSensitiveTokens),
    ("payload evidence accepts digest and length only", DigestOnlyPayload),
    ("incomplete payload evidence is rejected", IncompletePayload),
    ("invalid digest is rejected", InvalidDigest),
    ("coverage counts and partial status are retained", CoverageEvidence),
    ("invalid entity range is rejected", InvalidEntityRange),
    ("report is valid JSON and excludes raw payload fields", JsonReport),
    ("active report is marked incomplete", ActiveReport),
    ("concurrent producers get unique ordered sequences", ConcurrentProducers),
    ("new session resets the bounded buffer", NewSessionResets),
    ("event input has no raw payload or exception object property", NoUnsafeInputProperties),
    ("invalid options are rejected", InvalidOptions)
};

int passed = 0;
foreach (var test in tests)
{
    try
    {
        test.Run();
        Console.WriteLine("PASS " + test.Name);
        passed++;
    }
    catch (Exception ex)
    {
        Console.WriteLine("FAIL " + test.Name + ": " + ex);
        Environment.ExitCode = 1;
    }
}

Console.WriteLine($"PASSED={passed}; FAILED={tests.Length - passed}");

static DiagnosticsEngine Engine(
    int maxEvents = 4096,
    int maxBytes = 2 * 1024 * 1024)
    => new(
        new DiagnosticsEngineOptions
        {
            MaximumEvents = maxEvents,
            MaximumBufferedBytes = maxBytes,
            MaximumReportBytes = Math.Max(maxBytes, 4 * 1024 * 1024)
        });

static DiagnosticSessionDescriptor Descriptor() =>
    new("1.6.15.3", "4.3.2.5", "1.5.1-dev.8", "Android", "arm64");

static DiagnosticEventInput Input(
    string module = "dungeon",
    string stage = "capture.entity-audit",
    string eventType = "entity-audit",
    DiagnosticOutcome outcome = DiagnosticOutcome.Succeeded,
    string reason = "NONE")
    => new(
        module,
        DiagnosticPhase.EntityAudit,
        stage,
        eventType,
        DiagnosticSeverity.Information,
        outcome,
        reason,
        OperationId: "0123456789abcdef0123456789abcdef",
        Coverage: DiagnosticCoverage.Complete,
        ObservedCount: 12,
        ExpectedCount: 12);

static void Start(DiagnosticsEngine engine)
    => Check(engine.TryStartSession(Descriptor()) == DiagnosticRecordResult.Accepted, "session start");

static void SessionAndRecord()
{
    var engine = Engine();
    Start(engine);
    Check(engine.TryRecord(Input()) == DiagnosticRecordResult.Accepted, "record");
    var report = Snapshot(engine);
    Check(report.Events.Count == 1, "one event");
    Check(report.Events[0].Sequence == 1, "first sequence");
    Check(report.Events[0].ModuleId == "dungeon", "module id");
    Check(report.Events[0].Coverage == DiagnosticCoverage.Complete, "coverage");
}

static void RejectBeforeSession()
{
    var engine = Engine();
    Check(engine.TryRecord(Input()) == DiagnosticRecordResult.RejectedNoSession, "no session");
    Check(!engine.TryCreateReport(out _), "no report without session");
}

static void RejectSecondActiveSession()
{
    var engine = Engine();
    Start(engine);
    Check(engine.TryStartSession(Descriptor()) == DiagnosticRecordResult.RejectedSessionActive, "active session must not be replaced");
}

static void CompletedSession()
{
    var engine = Engine();
    Start(engine);
    Check(engine.TryRecord(Input()) == DiagnosticRecordResult.Accepted, "record");
    Check(engine.TryCompleteSession(), "complete");
    Check(engine.TryCompleteSession(), "complete is idempotent");
    Check(engine.TryRecord(Input()) == DiagnosticRecordResult.RejectedSessionCompleted, "record after complete");
    var report = Snapshot(engine);
    Check(report.Session.CompletedUtc.HasValue, "completion timestamp");
    Check(report.Statistics.SessionActive == false, "inactive session");
}

static void RingBufferEviction()
{
    var engine = Engine(maxEvents: 2);
    Start(engine);
    Check(engine.TryRecord(Input(stage: "stage.one")) == DiagnosticRecordResult.Accepted, "one");
    Check(engine.TryRecord(Input(stage: "stage.two")) == DiagnosticRecordResult.Accepted, "two");
    Check(engine.TryRecord(Input(stage: "stage.three")) == DiagnosticRecordResult.Accepted, "three");
    var report = Snapshot(engine);
    Check(report.Events.Count == 2, "bounded event count");
    Check(report.Events[0].Stage == "stage.two" && report.Events[1].Stage == "stage.three", "oldest removed");
    Check(report.Statistics.DroppedEvents == 1, "drop counter");
    Check(report.Statistics.AcceptedEvents == 3, "accepted counter");
}

static void ByteBudget()
{
    var engine = Engine(maxEvents: 20, maxBytes: 1024);
    Start(engine);
    for (int i = 0; i < 10; i++)
        Check(engine.TryRecord(Input(stage: "byte.stage." + i)) == DiagnosticRecordResult.Accepted, "byte event " + i);
    var report = Snapshot(engine);
    Check(report.Statistics.BufferedBytes <= 1024, "byte cap");
    Check(report.Statistics.DroppedEvents > 0, "byte evictions counted");
}

static void OversizedEvent()
{
    var engine = Engine(maxEvents: 10, maxBytes: 1024);
    Start(engine);
    var input = Input(
        stage: new string('S', 90),
        eventType: new string('E', 90),
        reason: new string('R', 90)) with
    {
        RuntimeType = "T." + new string('A', 254),
        Collection = new string('C', 96),
        OperationId = "0123456789abcdef0123456789abcdef",
        SubjectIdSha256 = new string('a', 64),
        PayloadFormat = "binary",
        PayloadLength = 10,
        PayloadSha256 = new string('b', 64),
        ExceptionType = "System.Exception",
        ExceptionHResult = 1,
        ExceptionStackSha256 = new string('c', 64)
    };
    Check(engine.TryRecord(input) == DiagnosticRecordResult.RejectedTooLarge, "oversized record");
    var report = Snapshot(engine);
    Check(report.Events.Count == 0, "no oversized event retained");
}

static void RejectSensitiveTokens()
{
    var engine = Engine();
    Start(engine);
    var path = Input() with { ModuleId = "/storage/emulated/0/Android/data" };
    Check(engine.TryRecord(path) == DiagnosticRecordResult.RejectedInvalid, "path rejected");
    var saveName = Input() with { OperationId = "Иваньки summer 12" };
    Check(engine.TryRecord(saveName) == DiagnosticRecordResult.RejectedInvalid, "save name rejected");
    var report = Snapshot(engine);
    Check(report.Events.Count == 0, "sensitive values not retained");
}

static void DigestOnlyPayload()
{
    var engine = Engine();
    Start(engine);
    var input = Input() with
    {
        Phase = DiagnosticPhase.Serialization,
        Stage = "serialization.snapshot",
        EventType = "payload-written",
        PayloadFormat = "json",
        PayloadLength = 4096,
        PayloadSha256 = new string('a', 64)
    };
    Check(engine.TryRecord(input) == DiagnosticRecordResult.Accepted, "digest-only payload");
    var report = Snapshot(engine);
    Check(report.Events[0].PayloadLength == 4096, "payload length");
    Check(report.Events[0].PayloadSha256 == new string('a', 64), "payload hash");
}

static void IncompletePayload()
{
    var engine = Engine();
    Start(engine);
    var input = Input() with { PayloadFormat = "json", PayloadLength = 100 };
    Check(engine.TryRecord(input) == DiagnosticRecordResult.RejectedInvalid, "missing digest");
}

static void InvalidDigest()
{
    var engine = Engine();
    Start(engine);
    var input = Input() with
    {
        PayloadFormat = "json",
        PayloadLength = 100,
        PayloadSha256 = "not-a-hash"
    };
    Check(engine.TryRecord(input) == DiagnosticRecordResult.RejectedInvalid, "bad digest");
}

static void CoverageEvidence()
{
    var engine = Engine();
    Start(engine);
    var input = Input(outcome: DiagnosticOutcome.Partial, reason: "FTM_OWNER_MISSING") with
    {
        Coverage = DiagnosticCoverage.Partial,
        ObservedCount = 2,
        ExpectedCount = 3
    };
    Check(engine.TryRecord(input) == DiagnosticRecordResult.Accepted, "partial evidence");
    var report = Snapshot(engine);
    Check(report.Events[0].Outcome == DiagnosticOutcome.Partial, "partial outcome");
    Check(report.Events[0].ObservedCount == 2 && report.Events[0].ExpectedCount == 3, "coverage counts");
}

static void InvalidEntityRange()
{
    var engine = Engine();
    Start(engine);
    var input = Input() with { EntityIndex = 5, EntityCount = 5 };
    Check(engine.TryRecord(input) == DiagnosticRecordResult.RejectedInvalid, "index must be below count");
}

static void JsonReport()
{
    var engine = Engine();
    Start(engine);
    var input = Input() with
    {
        PayloadFormat = "binary",
        PayloadLength = 32,
        PayloadSha256 = new string('b', 64)
    };
    Check(engine.TryRecord(input) == DiagnosticRecordResult.Accepted, "record");
    Check(engine.TryCompleteSession(), "complete");
    Check(engine.TryCreateReport(out byte[] bytes), "report");
    using JsonDocument document = JsonDocument.Parse(bytes);
    JsonElement root = document.RootElement;
    Check(root.GetProperty("schemaVersion").GetInt32() == 1, "schema");
    Check(root.GetProperty("events").GetArrayLength() == 1, "event array");
    string json = System.Text.Encoding.UTF8.GetString(bytes);
    Check(!json.Contains("PayloadBytes", StringComparison.Ordinal), "no raw payload byte field");
    Check(!json.Contains("SaveGame.xml", StringComparison.Ordinal), "no save payload file name");
}

static void ActiveReport()
{
    var engine = Engine();
    Start(engine);
    Check(engine.TryRecord(Input()) == DiagnosticRecordResult.Accepted, "record");
    Check(engine.TryCreateReport(out byte[] bytes), "active report");
    using JsonDocument document = JsonDocument.Parse(bytes);
    Check(document.RootElement.GetProperty("session").GetProperty("completedUtc").ValueKind == JsonValueKind.Null,
        "active session remains explicitly incomplete");
}

static void ConcurrentProducers()
{
    var engine = Engine(maxEvents: 2000, maxBytes: 2 * 1024 * 1024);
    Start(engine);
    Parallel.For(0, 1000, i =>
    {
        var input = Input(stage: "parallel.stage", eventType: "parallel-event") with
        {
            OperationId = i.ToString("x32")
        };
        Check(engine.TryRecord(input) == DiagnosticRecordResult.Accepted, "concurrent record");
    });

    var report = Snapshot(engine);
    Check(report.Events.Count == 1000, "all concurrent events retained");
    long[] sequences = report.Events.Select(e => e.Sequence).OrderBy(x => x).ToArray();
    Check(sequences.Distinct().Count() == 1000, "unique sequence");
    Check(sequences[0] == 1 && sequences[^1] == 1000, "complete sequence range");
}

static void NewSessionResets()
{
    var engine = Engine();
    Start(engine);
    Check(engine.TryRecord(Input()) == DiagnosticRecordResult.Accepted, "first record");
    Check(engine.TryCompleteSession(), "complete first");
    Check(engine.TryStartSession(Descriptor()) == DiagnosticRecordResult.Accepted, "second session");
    var report = Snapshot(engine);
    Check(report.Events.Count == 0, "new session buffer empty");
    Check(report.Statistics.AcceptedEvents == 0, "new session counters reset");
    Check(report.Session.CompletedUtc is null, "new session active");
}

static void NoUnsafeInputProperties()
{
    string[] propertyNames = typeof(DiagnosticEventInput).GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Select(p => p.Name)
        .ToArray();
    Check(!propertyNames.Any(n => n.Contains("PayloadBytes", StringComparison.OrdinalIgnoreCase)), "no payload bytes property");
    Check(!propertyNames.Any(n => n.Equals("Payload", StringComparison.OrdinalIgnoreCase)), "no payload object property");
    Check(!propertyNames.Any(n => n.Equals("Exception", StringComparison.OrdinalIgnoreCase)), "no exception object property");
    Check(!propertyNames.Any(n => n.Equals("Message", StringComparison.OrdinalIgnoreCase)), "no arbitrary message property");
}

static void InvalidOptions()
{
    bool threw = false;
    try
    {
        _ = new DiagnosticsEngine(new DiagnosticsEngineOptions { MaximumEvents = 0 });
    }
    catch (ArgumentOutOfRangeException)
    {
        threw = true;
    }
    Check(threw, "invalid options must be rejected at construction");
}

static DiagnosticReport Snapshot(DiagnosticsEngine engine)
{
    if (!engine.TryGetSnapshot(out DiagnosticReport? report) || report is null)
        throw new InvalidOperationException("Snapshot unavailable.");
    return report;
}

static void Check(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}
