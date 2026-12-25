using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;

namespace StardewModDiagnostics;

/// <summary>
/// Read-only QuickSave-specific evidence collector. It observes the public QuickSave API,
/// reads QuickSave's own diagnostic logs and inventories generation metadata without copying
/// vanilla save XML, dynamic-world payloads, or FTM sidecar payloads.
/// </summary>
internal sealed class QuickSaveForensics
{
    private const string QuickSaveId = "DLX.QuickSave";
    private const long MaxLogBytes = 1024 * 1024;
    private const int MaxTreeEntries = 700;
    private const int MaxTreeDepth = 6;
    private const int MaxMetadataLines = 1600;
    private const int MaxDungeonCaptureEvents = 4000;
    private const int MaxDungeonCaptureEventChars = 1600;
    private const int MaxDungeonCaptureEventTotalChars = 1500000;

    private readonly IModHelper helper;
    private readonly IMonitor monitor;
    private readonly Action<string> record;
    private readonly Action<string> requestReport;
    private readonly List<Delegate> subscriptions = new();
    private readonly object dungeonCaptureGate = new();
    private readonly List<string> dungeonCaptureEvents = new();
    private int dungeonCaptureEventChars;
    private int droppedDungeonCaptureEvents;
    private object? api;
    private string apiStatus = "not checked";
    private string apiSubscriptionStatus = "not attempted";
    private DateTime? pendingReportEventUtc;
    private DateTime pendingReportDeadlineUtc;
    private DateTime nextReportCheckUtc;
    private string pendingReportReason = "";
    private string pendingReportOperation = "";
    private bool started;

    public QuickSaveForensics(IModHelper helper, IMonitor monitor, Action<string> record, Action<string> requestReport)
    {
        this.helper = helper;
        this.monitor = monitor;
        this.record = record;
        this.requestReport = requestReport;
    }

    public void Start()
    {
        if (this.started)
            return;

        this.started = true;
        this.AttachQuickSaveApi();
    }

    public void OnOneSecondUpdateTicked()
    {
        if (!this.pendingReportEventUtc.HasValue || DateTime.UtcNow < this.nextReportCheckUtc)
            return;

        bool terminal = this.HasTerminalQuickSaveLogEntry(this.pendingReportEventUtc.Value, this.pendingReportOperation);
        bool timedOut = DateTime.UtcNow >= this.pendingReportDeadlineUtc;
        if (terminal || timedOut)
        {
            string reason = this.pendingReportReason + (terminal ? "-terminal-log-observed" : "-terminal-log-not-observed-timeout");
            this.pendingReportEventUtc = null;
            this.pendingReportReason = "";
            this.pendingReportOperation = "";
            this.record("QUICKSAVE_FORENSIC_REPORT_TRIGGER: " + reason);
            this.requestReport(reason);
            return;
        }

        this.nextReportCheckUtc = DateTime.UtcNow.AddSeconds(2);
    }

    public string CaptureSection()
    {
        StringBuilder b = new();
        b.AppendLine("=== QUICKSAVE ANDROID FORENSIC EVIDENCE ===");
        try
        {
            IModInfo? mod = this.helper.ModRegistry.Get(QuickSaveId);
            b.AppendLine("QuickSave loaded: " + (mod != null));
            b.AppendLine("QuickSave manifest version: " + (mod?.Manifest.Version?.ToString() ?? "not available"));
            b.AppendLine("QuickSave API: " + this.apiStatus);
            b.AppendLine("QuickSave API event subscriptions: " + this.apiSubscriptionStatus);
            this.AppendDungeonCaptureTrace(b);
            b.AppendLine("Farm Type Manager loaded: " + this.helper.ModRegistry.IsLoaded("Esca.FarmTypeManager"));
            b.AppendLine("SMAPI: " + Constants.ApiVersion);
            b.AppendLine("Game assembly: " + (typeof(Game1).Assembly.GetName().Version?.ToString() ?? "unknown"));

            if (this.api != null)
            {
                b.AppendLine("QuickSave API IsSaving: " + ReadApiProperty("IsSaving"));
                b.AppendLine("QuickSave API IsLoading: " + ReadApiProperty("IsLoading"));
            }

            string? modDirectory = this.FindQuickSaveDirectory();
            b.AppendLine("QuickSave mod directory discovery: " + (modDirectory ?? "not found or inaccessible"));
            if (modDirectory != null)
                this.AppendQuickSaveConfig(b, Path.Combine(modDirectory, "config.json"));

            string? savesRoot = GetSavesRoot();
            b.AppendLine("Game saves root available: " + (savesRoot != null));
            var roots = new List<string>();
            if (modDirectory != null)
                roots.Add(Path.Combine(modDirectory, "QuickSaveData"));
            if (savesRoot != null)
                roots.Add(Path.Combine(savesRoot, "QuickSaveAndroidData"));

            var distinctRoots = roots.Select(Path.GetFullPath).Distinct(StringComparer.Ordinal).ToArray();
            foreach (string root in distinctRoots)
                this.AppendStorageRoot(b, root);

            this.AppendQuickSaveLogs(b, distinctRoots);
            this.AppendSmapiQuickSaveLines(b);
            b.AppendLine("Payload privacy: SaveGame XML, SaveGameInfo XML, DynamicLocations JSON, and FTM sidecar payload contents are not copied into this report. Only metadata, file names, sizes, timestamps, and QuickSave's own logs are included.");
            b.AppendLine("Collector mode: read-only; no save, generation, sidecar, configuration, or other-mod file is changed.");
        }
        catch (Exception ex)
        {
            b.AppendLine("QuickSave forensic collection failed but the main report continues: " + ex.GetType().Name + ": " + Clean(ex.Message));
        }

        return b.ToString();
    }

    private void AttachQuickSaveApi()
    {
        try
        {
            if (!this.helper.ModRegistry.IsLoaded(QuickSaveId))
            {
                this.apiStatus = "QuickSave is not loaded";
                this.apiSubscriptionStatus = "skipped";
                return;
            }

            this.api = this.helper.ModRegistry.GetApi(QuickSaveId);
            if (this.api == null)
            {
                this.apiStatus = "mod loaded, API unavailable";
                this.apiSubscriptionStatus = "API unavailable";
                return;
            }

            this.apiStatus = "available (" + this.api.GetType().FullName + ")";
            string[] eventNames = { "SavingEvent", "SavedEvent", "LoadingEvent", "LoadedEvent", "DungeonCaptureEvent" };
            string[] methodNames = { nameof(this.OnQuickSaveSaving), nameof(this.OnQuickSaveSaved), nameof(this.OnQuickSaveLoading), nameof(this.OnQuickSaveLoaded), nameof(this.OnDungeonCaptureEvent) };
            int attached = 0;
            List<string> failures = new();

            Type[] types = this.api.GetType().GetInterfaces().Concat(new[] { this.api.GetType() }).Distinct().ToArray();
            for (int i = 0; i < eventNames.Length; i++)
            {
                EventInfo? eventInfo = types.Select(t => t.GetEvent(eventNames[i], BindingFlags.Public | BindingFlags.Instance)).FirstOrDefault(e => e != null);
                if (eventInfo?.EventHandlerType == null)
                {
                    failures.Add(eventNames[i] + ": event not exposed by API proxy");
                    continue;
                }

                MethodInfo? method = this.GetType().GetMethod(methodNames[i], BindingFlags.Instance | BindingFlags.NonPublic);
                if (method == null)
                {
                    failures.Add(eventNames[i] + ": local handler missing");
                    continue;
                }

                Delegate? handler = Delegate.CreateDelegate(eventInfo.EventHandlerType, this, method, throwOnBindFailure: false);
                if (handler == null)
                {
                    failures.Add(eventNames[i] + ": delegate signature could not be bound");
                    continue;
                }

                try
                {
                    eventInfo.AddEventHandler(this.api, handler);
                    this.subscriptions.Add(handler);
                    attached++;
                }
                catch (Exception ex)
                {
                    failures.Add(eventNames[i] + ": " + ex.GetType().Name + ": " + Clean(ex.Message));
                }
            }

            this.apiSubscriptionStatus = attached + "/" + eventNames.Length + " attached" + (failures.Count > 0 ? "; " + string.Join(" | ", failures) : "");
            this.record("QUICKSAVE_API_ATTACH: " + this.apiSubscriptionStatus);
            this.monitor.Log("QuickSave forensic API subscription: " + this.apiSubscriptionStatus, LogLevel.Trace);
        }
        catch (Exception ex)
        {
            this.apiStatus = "API lookup failed: " + ex.GetType().Name + ": " + Clean(ex.Message);
            this.apiSubscriptionStatus = "failed";
            this.record("QUICKSAVE_API_ATTACH_FAILED: " + this.apiStatus);
        }
    }

    private void OnDungeonCaptureEvent(object? sender, object? args)
    {
        try
        {
            string[] names = { "CaptureId", "Sequence", "TimestampUtc", "Stage", "FloorName", "CollectionName",
                "RuntimeType", "StableKey", "Outcome", "Reason", "PayloadFormat", "PayloadLength",
                "PayloadSha256", "EntityIndex", "EntityCount" };
            string line = "DUNGEON_CAPTURE";
            foreach (string name in names)
                line += " | " + name + "=" + ReadEventProperty(args, name);
            if (line.Length > MaxDungeonCaptureEventChars)
                line = line.Substring(0, MaxDungeonCaptureEventChars) + "[truncated]";
            lock (this.dungeonCaptureGate)
            {
                while (this.dungeonCaptureEvents.Count > 0
                    && (this.dungeonCaptureEvents.Count >= MaxDungeonCaptureEvents
                        || this.dungeonCaptureEventChars + line.Length > MaxDungeonCaptureEventTotalChars))
                {
                    this.dungeonCaptureEventChars -= this.dungeonCaptureEvents[0].Length;
                    this.dungeonCaptureEvents.RemoveAt(0);
                    this.droppedDungeonCaptureEvents++;
                }
                this.dungeonCaptureEvents.Add(line);
                this.dungeonCaptureEventChars += line.Length;
            }
        }
        catch (Exception ex)
        {
            this.record("QUICKSAVE_DUNGEON_CAPTURE_EVENT_READ_FAILED: " + ex.GetType().Name + ": " + Clean(ex.Message));
        }
    }

    private static string ReadEventProperty(object? args, string name)
    {
        if (args == null) return "unavailable";
        try
        {
            PropertyInfo? property = args.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (property == null || property.GetIndexParameters().Length != 0) return "not-exposed";
            return Clean(Convert.ToString(property.GetValue(args), System.Globalization.CultureInfo.InvariantCulture) ?? "null");
        }
        catch (Exception ex) { return "read-failed:" + ex.GetType().Name; }
    }

    private void AppendDungeonCaptureTrace(StringBuilder b)
    {
        string[] events;
        int dropped;
        lock (this.dungeonCaptureGate)
        {
            events = this.dungeonCaptureEvents.ToArray();
            dropped = this.droppedDungeonCaptureEvents;
        }
        b.AppendLine();
        b.AppendLine("=== QUICKSAVE GENERATED-DUNGEON SNAPSHOT PIPELINE TRACE ===");
        b.AppendLine("Captured events: " + events.Length + "; dropped due to bounded buffer: " + dropped);
        b.AppendLine("Metadata only: event stages, current-floor identity, entity CLR types/stable keys, DTO/payload byte counts and SHA-256 hashes. Payload bodies and live game objects are not exported.");
        foreach (string line in events) b.AppendLine(line);
        if (events.Length == 0)
            b.AppendLine("No DungeonCaptureEvent telemetry received. Check QuickSave TEST_ONLY version and API subscription status.");
    }

    private void OnQuickSaveSaving(object? sender, object? args)
        => this.OnQuickSaveApiEvent("SavingEvent", scheduleReport: false);

    private void OnQuickSaveSaved(object? sender, object? args)
        => this.OnQuickSaveApiEvent("SavedEvent", scheduleReport: true);

    private void OnQuickSaveLoading(object? sender, object? args)
        => this.OnQuickSaveApiEvent("LoadingEvent", scheduleReport: false);

    private void OnQuickSaveLoaded(object? sender, object? args)
        => this.OnQuickSaveApiEvent("LoadedEvent", scheduleReport: true);

    private void OnQuickSaveApiEvent(string eventName, bool scheduleReport)
    {
        string state = "IsSaving=" + ReadApiProperty("IsSaving") + ", IsLoading=" + ReadApiProperty("IsLoading");
        this.record("QUICKSAVE_API_EVENT: " + eventName + " (" + state + ")");
        if (!scheduleReport)
            return;

        // SavedEvent fires just before QuickSave seals the generation. Wait for its own
        // terminal log marker so the report includes the commit/rollback result.
        this.pendingReportEventUtc = DateTime.UtcNow;
        this.pendingReportDeadlineUtc = DateTime.UtcNow.AddSeconds(60);
        this.nextReportCheckUtc = DateTime.UtcNow.AddSeconds(2);
        this.pendingReportReason = "quicksave-" + eventName.ToLowerInvariant();
        this.pendingReportOperation = eventName == "SavedEvent" ? "SAVE" : "LOAD";
        this.record("QUICKSAVE_FORENSIC_WAIT: operation=" + this.pendingReportOperation + "; timeoutSeconds=60");
    }

    private string ReadApiProperty(string name)
    {
        if (this.api == null)
            return "unavailable";

        try
        {
            Type[] types = this.api.GetType().GetInterfaces().Concat(new[] { this.api.GetType() }).Distinct().ToArray();
            foreach (Type type in types)
            {
                PropertyInfo? property = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
                if (property != null && property.GetIndexParameters().Length == 0)
                    return Convert.ToString(property.GetValue(this.api), System.Globalization.CultureInfo.InvariantCulture) ?? "null";
            }
        }
        catch (Exception ex)
        {
            return "read-failed:" + ex.GetType().Name;
        }

        return "not exposed";
    }

    private string? FindQuickSaveDirectory()
    {
        var candidates = new HashSet<string>(StringComparer.Ordinal);
        DirectoryInfo? current = new DirectoryInfo(this.helper.DirectoryPath);
        for (int level = 0; level < 4 && current != null; level++, current = current.Parent)
        {
            AddCandidate(candidates, current.FullName);
            try
            {
                foreach (string child in Directory.EnumerateDirectories(current.FullName).Take(512))
                    AddCandidate(candidates, child);
            }
            catch
            {
                // A parent may be inaccessible on Android scoped storage; keep searching nearer candidates.
            }
        }

        foreach (string directory in candidates)
        {
            string manifestPath = Path.Combine(directory, "manifest.json");
            if (!File.Exists(manifestPath))
                continue;

            try
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(manifestPath, Encoding.UTF8));
                if (doc.RootElement.TryGetProperty("UniqueID", out JsonElement id)
                    && string.Equals(id.GetString(), QuickSaveId, StringComparison.OrdinalIgnoreCase))
                    return Path.GetFullPath(directory);
            }
            catch
            {
                // Ignore unreadable or malformed manifests; do not infer a match from a folder name.
            }
        }

        return null;
    }

    private static void AddCandidate(HashSet<string> candidates, string path)
    {
        try { candidates.Add(Path.GetFullPath(path)); }
        catch { }
    }

    private static string? GetSavesRoot()
    {
        try
        {
            string? root = Program.GetSavesFolder();
            if (!string.IsNullOrWhiteSpace(root))
                return Path.GetFullPath(root);
        }
        catch { }

        try
        {
            if (!string.IsNullOrWhiteSpace(Game1.savesPath))
                return Path.GetFullPath(Game1.savesPath);
        }
        catch { }

        return null;
    }

    private void AppendQuickSaveConfig(StringBuilder b, string path)
    {
        b.AppendLine();
        b.AppendLine("--- QuickSave config (safe fields only) ---");
        b.AppendLine("Config exists: " + File.Exists(path));
        if (!File.Exists(path))
            return;

        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
            JsonElement root = doc.RootElement;
            AppendJsonBoolean(b, root, "EnableDiagnostics");
            AppendJsonBoolean(b, root, "VerifySnapshotRoundTrip");
            AppendJsonBoolean(b, root, "EnableFtmSidecarSnapshots");
            bool modsRootSet = root.TryGetProperty("ModsRootPath", out JsonElement modsRoot)
                && modsRoot.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(modsRoot.GetString());
            b.AppendLine("ModsRootPath configured: " + modsRootSet + " (path redacted)");
        }
        catch (Exception ex)
        {
            b.AppendLine("Config read failed: " + ex.GetType().Name + ": " + Clean(ex.Message));
        }
    }

    private static void AppendJsonBoolean(StringBuilder b, JsonElement root, string key)
    {
        if (root.TryGetProperty(key, out JsonElement value) && (value.ValueKind == JsonValueKind.True || value.ValueKind == JsonValueKind.False))
            b.AppendLine(key + ": " + value.GetBoolean());
        else
            b.AppendLine(key + ": not set / unknown");
    }

    private void AppendStorageRoot(StringBuilder b, string root)
    {
        b.AppendLine();
        b.AppendLine("--- QuickSave storage root ---");
        b.AppendLine("Path: " + root);
        b.AppendLine("Exists: " + Directory.Exists(root));
        if (!Directory.Exists(root))
            return;

        this.AppendDirectoryTree(b, root);
        foreach (string category in new[] { "active", "previous", "staging", "corrupt" })
        {
            string categoryPath = Path.Combine(root, category);
            if (!Directory.Exists(categoryPath))
                continue;

            foreach (string slotDirectory in SafeDirectories(categoryPath).Take(120))
                this.AppendGenerationSummary(b, root, category, slotDirectory);
        }

        string statePath = Path.Combine(root, "state");
        if (Directory.Exists(statePath))
        {
            foreach (string journal in SafeFiles(statePath).Where(p => p.EndsWith(".journal", StringComparison.OrdinalIgnoreCase)).Take(120))
                this.AppendSmallTextFile(b, root, journal, "TRANSACTION JOURNAL", 16 * 1024);
        }
    }

    private void AppendDirectoryTree(StringBuilder b, string root)
    {
        b.AppendLine("Storage file inventory (no payload contents):");
        int count = 0;
        try
        {
            var pending = new Stack<(string Directory, int Depth)>();
            pending.Push((root, 0));
            while (pending.Count > 0 && count < MaxTreeEntries)
            {
                (string directory, int depth) = pending.Pop();
                if (depth >= MaxTreeDepth)
                    continue;

                foreach (string file in SafeFiles(directory))
                {
                    if (count >= MaxTreeEntries)
                        break;
                    try
                    {
                        FileAttributes attributes = File.GetAttributes(file);
                        if ((attributes & FileAttributes.ReparsePoint) != 0)
                            continue;
                        string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                        var info = new FileInfo(file);
                        b.AppendLine("FILE | " + relative + " | bytes=" + info.Length + " | modifiedUtc=" + info.LastWriteTimeUtc.ToString("O"));
                        count++;
                    }
                    catch (Exception ex)
                    {
                        b.AppendLine("FILE | inaccessible | " + Clean(ex.GetType().Name + ": " + ex.Message));
                    }
                }

                foreach (string child in SafeDirectories(directory))
                {
                    try
                    {
                        if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0)
                            pending.Push((child, depth + 1));
                    }
                    catch { }
                }
            }

            if (count >= MaxTreeEntries)
                b.AppendLine("[file inventory truncated at " + MaxTreeEntries + " entries]");
        }
        catch (Exception ex)
        {
            b.AppendLine("File inventory failed: " + ex.GetType().Name + ": " + Clean(ex.Message));
        }
    }

    private void AppendGenerationSummary(StringBuilder b, string root, string category, string slotDirectory)
    {
        string slot = Path.GetFileName(slotDirectory);
        b.AppendLine();
        b.AppendLine("--- Generation metadata: " + category + "/" + slot + " ---");
        string metaPath = Path.Combine(slotDirectory, "QuickSave.meta");
        string readyPath = Path.Combine(slotDirectory, "READY");
        b.AppendLine("Meta exists: " + File.Exists(metaPath) + "; READY exists: " + File.Exists(readyPath));

        Dictionary<string, string> meta = ReadKeyValues(metaPath);
        Dictionary<string, string> ready = ReadKeyValues(readyPath);
        foreach (string key in new[] { "slot", "nonce", "txId", "createdUtc", "gameVersion", "gameVersionLabel", "timeOfDay", "locationName",
            "dynamicStateVersion", "dynamicSerializationMode", "dynamicMineCount", "dynamicVolcanoCount", "dynamicLocationsFile",
            "dynamicLocationsSize", "dynamicLocationsSha256", "snapshotValidationStatus", "ftmOwnerCount", "ftmCount",
            "ftmManifestSha256", "dataFile", "dataSize", "dataSha256", "infoFile", "infoSize", "infoSha256",
            "dungeonAuditVersion", "dungeonAuditCount" })
        {
            if (meta.TryGetValue(key, out string? value))
                b.AppendLine("META | " + key + "=" + Clean(value));
        }

        foreach (var item in meta.Where(p => p.Key.StartsWith("dynamicMine.", StringComparison.Ordinal)
            || p.Key.StartsWith("dynamicVolcano.", StringComparison.Ordinal)
            || p.Key.StartsWith("dungeonAudit.", StringComparison.Ordinal)
            || p.Key.StartsWith("ftmOwner.", StringComparison.Ordinal)).OrderBy(p => p.Key, StringComparer.Ordinal).Take(MaxMetadataLines))
            b.AppendLine("META | " + item.Key + "=" + Clean(item.Value));

        foreach (string key in new[] { "ready", "format", "slot", "nonce", "txId", "metaSha256", "dataSize", "infoSize",
            "ftmCount", "ftmManifestSha256", "dynamicLocationsSize", "dynamicLocationsSha256" })
        {
            if (ready.TryGetValue(key, out string? value))
                b.AppendLine("READY | " + key + "=" + Clean(value));
        }

        CheckExpectedFile(b, slotDirectory, meta, "dataFile", "dataSize");
        CheckExpectedFile(b, slotDirectory, meta, "infoFile", "infoSize");
        CheckExpectedFile(b, slotDirectory, meta, "dynamicLocationsFile", "dynamicLocationsSize");
        this.AppendDungeonDtoSummary(b, slotDirectory, meta);

        string ftmManifest = Path.Combine(slotDirectory, "ftm", "sidecars.kv");
        b.AppendLine("FTM sidecar manifest exists: " + File.Exists(ftmManifest));
        if (File.Exists(ftmManifest))
        {
            Dictionary<string, string> ftm = ReadKeyValues(ftmManifest);
            foreach (var item in ftm.OrderBy(p => p.Key, StringComparer.Ordinal).Take(1200))
            {
                string value = item.Key.EndsWith(".file", StringComparison.Ordinal)
                    && item.Value.EndsWith("_QuickSave_SaveData.save", StringComparison.Ordinal)
                    ? "<save-name-redacted>_QuickSave_SaveData.save"
                    : item.Value;
                b.AppendLine("FTM_META | " + item.Key + "=" + Clean(value));
            }

            int ftmCount = 0;
            if (ftm.TryGetValue("count", out string? countText))
                int.TryParse(countText, out ftmCount);
            for (int i = 0; i < Math.Min(Math.Max(ftmCount, 0), 512); i++)
            {
                string prefix = "m" + i.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".";
                if (!ftm.TryGetValue(prefix + "stored", out string? stored) || string.IsNullOrWhiteSpace(stored))
                    continue;
                if (stored.StartsWith("/", StringComparison.Ordinal) || stored.Contains("..", StringComparison.Ordinal)
                    || stored.IndexOf('\\') >= 0)
                {
                    b.AppendLine("FTM_PAYLOAD | index=" + i + " | unsafe stored path rejected");
                    continue;
                }

                try
                {
                    string payloadPath = Path.GetFullPath(Path.Combine(slotDirectory, stored.Replace('/', Path.DirectorySeparatorChar)));
                    string basePath = Path.GetFullPath(slotDirectory) + Path.DirectorySeparatorChar;
                    if (!payloadPath.StartsWith(basePath, StringComparison.Ordinal))
                    {
                        b.AppendLine("FTM_PAYLOAD | index=" + i + " | path escaped generation and was rejected");
                        continue;
                    }
                    var payload = new FileInfo(payloadPath);
                    string expected = ftm.TryGetValue(prefix + "size", out string? expectedText) ? expectedText : "unknown";
                    b.AppendLine("FTM_PAYLOAD | index=" + i + " | exists=" + payload.Exists + " | expectedBytes=" + expected
                        + " | actualBytes=" + (payload.Exists ? payload.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) : "missing")
                        + " | sizeMatches=" + (payload.Exists && expected == payload.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                }
                catch (Exception ex)
                {
                    b.AppendLine("FTM_PAYLOAD | index=" + i + " | check failed: " + ex.GetType().Name + ": " + Clean(ex.Message));
                }
            }
        }
    }

    private void AppendDungeonDtoSummary(StringBuilder b, string generationDirectory, Dictionary<string, string> meta)
    {
        if (!meta.TryGetValue("dynamicLocationsFile", out string? fileName) || string.IsNullOrWhiteSpace(fileName))
            return;

        b.AppendLine("DUNGEON_DTO | structural summary (payload bodies omitted)");
        if (!string.Equals(Path.GetFileName(fileName), fileName, StringComparison.Ordinal)
            || fileName == "." || fileName == ".." || fileName.IndexOfAny(new[] { '/', '\\', '\0' }) >= 0)
        {
            b.AppendLine("DUNGEON_DTO | unsafe file name rejected");
            return;
        }

        string path = Path.Combine(generationDirectory, fileName);
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                b.AppendLine("DUNGEON_DTO | file missing");
                return;
            }
            b.AppendLine("DUNGEON_DTO | fileBytes=" + info.Length);
            if (info.Length > 16L * 1024L * 1024L)
            {
                b.AppendLine("DUNGEON_DTO | parse skipped: file exceeds 16 MiB safety limit");
                return;
            }

            string actualHash;
            using (SHA256 sha = SHA256.Create())
            using (FileStream hashStream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                actualHash = BitConverter.ToString(sha.ComputeHash(hashStream)).Replace("-", string.Empty).ToLowerInvariant();
            string expectedHash = meta.TryGetValue("dynamicLocationsSha256", out string? expected) ? expected : "unknown";
            b.AppendLine("DUNGEON_DTO | expectedSha256=" + expectedHash + " | actualSha256=" + actualHash
                + " | hashMatches=" + string.Equals(expectedHash, actualHash, StringComparison.Ordinal));

            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using JsonDocument document = JsonDocument.Parse(stream);
            JsonElement root = document.RootElement;
            b.AppendLine("DUNGEON_DTO | schemaVersion=" + JsonInt(root, "schemaVersion", -1)
                + " | gameVersion=" + JsonText(root, "gameVersion")
                + " | capturedUtc=" + JsonText(root, "capturedUtc")
                + " | saveUniqueId=redacted");

            if (!root.TryGetProperty("floors", out JsonElement floors) || floors.ValueKind != JsonValueKind.Array)
            {
                b.AppendLine("DUNGEON_DTO | floors array missing or invalid");
                return;
            }

            b.AppendLine("DUNGEON_DTO | floorCount=" + floors.GetArrayLength());
            int floorIndex = 0;
            foreach (JsonElement floor in floors.EnumerateArray())
            {
                if (floorIndex >= 60)
                {
                    b.AppendLine("DUNGEON_DTO | floor details truncated at 60");
                    break;
                }

                string floorName = JsonText(floor, "name");
                b.AppendLine("DUNGEON_FLOOR | " + floorName
                    + " | kind=" + JsonText(floor, "kind")
                    + " | level=" + JsonInt(floor, "level", -1)
                    + " | map=" + JsonText(floor, "mapPath")
                    + " | mapSize=" + JsonInt(floor, "mapWidth", -1) + "x" + JsonInt(floor, "mapHeight", -1)
                    + " | floorSha256=" + JsonText(floor, "floorSha256"));

                AppendJsonArraySummary(b, floor, "layers", "LAYER", 40,
                    item => JsonText(item, "id") + " size=" + JsonInt(item, "width", -1) + "x" + JsonInt(item, "height", -1)
                        + " tile=" + JsonInt(item, "tileWidth", -1) + "x" + JsonInt(item, "tileHeight", -1)
                        + " visible=" + JsonBool(item, "visible"));
                AppendJsonArraySummary(b, floor, "tilesheets", "TILESHEET", 40,
                    item => JsonText(item, "id") + " image=" + JsonText(item, "imageSource")
                        + " sheet=" + JsonInt(item, "sheetWidth", -1) + "x" + JsonInt(item, "sheetHeight", -1)
                        + " tile=" + JsonInt(item, "tileWidth", -1) + "x" + JsonInt(item, "tileHeight", -1)
                        + " margin=" + JsonInt(item, "marginWidth", -1) + "x" + JsonInt(item, "marginHeight", -1)
                        + " spacing=" + JsonInt(item, "spacingWidth", -1) + "x" + JsonInt(item, "spacingHeight", -1));

                AppendJsonObjectProperties(b, floor, "scalars", "SCALAR", 100);
                AppendJsonObjectProperties(b, floor, "mapProperties", "MAP_PROPERTY", 100);

                if (floor.TryGetProperty("collections", out JsonElement collections) && collections.ValueKind == JsonValueKind.Array)
                {
                    b.AppendLine("DUNGEON_ENTITIES | count=" + collections.GetArrayLength());
                    int entityIndex = 0;
                    foreach (JsonElement entity in collections.EnumerateArray())
                    {
                        if (entityIndex >= 120)
                        {
                            b.AppendLine("DUNGEON_ENTITIES | details truncated at 120 per floor");
                            break;
                        }

                        string payload = JsonText(entity, "payload");
                        string payloadHash = JsonText(entity, "payloadSha256");
                        string actualPayloadHash = HashText(payload);
                        b.AppendLine("ENTITY | collection=" + JsonText(entity, "collection")
                            + " | type=" + JsonText(entity, "typeId")
                            + " | key=" + JsonText(entity, "key")
                            + " | tile=(" + JsonInt(entity, "tileX", -1) + "," + JsonInt(entity, "tileY", -1) + ")"
                            + " | pixel=(" + JsonFloat(entity, "positionX") + "," + JsonFloat(entity, "positionY") + ")"
                            + " | payloadFormat=" + JsonText(entity, "payloadFormat")
                            + " | payloadChars=" + payload.Length
                            + " | payloadHashMatches=" + string.Equals(payloadHash, actualPayloadHash, StringComparison.Ordinal));
                        entityIndex++;
                    }
                }
                else
                {
                    b.AppendLine("DUNGEON_ENTITIES | collection missing");
                }

                if (floor.TryGetProperty("tileDeltas", out JsonElement tileDeltas) && tileDeltas.ValueKind == JsonValueKind.Array)
                {
                    b.AppendLine("DUNGEON_TILE_DELTAS | count=" + tileDeltas.GetArrayLength());
                    int tileIndex = 0;
                    foreach (JsonElement tile in tileDeltas.EnumerateArray())
                    {
                        if (tileIndex >= 100)
                        {
                            b.AppendLine("DUNGEON_TILE_DELTAS | details truncated at 100 per floor");
                            break;
                        }

                        int frames = tile.TryGetProperty("frames", out JsonElement frameArray) && frameArray.ValueKind == JsonValueKind.Array
                            ? frameArray.GetArrayLength() : -1;
                        b.AppendLine("TILE_DELTA | layer=" + JsonText(tile, "layer")
                            + " | xy=(" + JsonInt(tile, "x", -1) + "," + JsonInt(tile, "y", -1) + ")"
                            + " | removed=" + JsonBool(tile, "removed")
                            + " | sheet=" + JsonText(tile, "tileSheetId")
                            + " | index=" + JsonInt(tile, "tileIndex", -1)
                            + " | type=" + JsonText(tile, "tileType")
                            + " | blend=" + JsonText(tile, "blendMode")
                            + " | frames=" + frames
                            + " | frameInterval=" + JsonLong(tile, "frameInterval", -1)
                            + " | properties=" + JsonPropertyCount(tile, "properties")
                            + " | propertyTypes=" + JsonPropertyCount(tile, "propertyTypes"));
                        tileIndex++;
                    }
                }
                else
                {
                    b.AppendLine("DUNGEON_TILE_DELTAS | array missing");
                }

                floorIndex++;
            }
        }
        catch (Exception ex)
        {
            b.AppendLine("DUNGEON_DTO | parse/summary failed: " + ex.GetType().Name + ": " + Clean(ex.Message));
        }
    }

    private static void AppendJsonArraySummary(StringBuilder b, JsonElement parent, string property, string label, int limit, Func<JsonElement, string> describe)
    {
        if (!parent.TryGetProperty(property, out JsonElement array) || array.ValueKind != JsonValueKind.Array)
        {
            b.AppendLine(label + " | array missing");
            return;
        }

        b.AppendLine(label + " | count=" + array.GetArrayLength());
        int count = 0;
        foreach (JsonElement item in array.EnumerateArray())
        {
            if (count++ >= limit)
            {
                b.AppendLine(label + " | details truncated at " + limit);
                break;
            }
            b.AppendLine(label + " | " + CleanBounded(describe(item), 500));
        }
    }

    private static void AppendJsonObjectProperties(StringBuilder b, JsonElement parent, string property, string label, int limit)
    {
        if (!parent.TryGetProperty(property, out JsonElement values) || values.ValueKind != JsonValueKind.Object)
            return;

        int count = 0;
        foreach (JsonProperty item in values.EnumerateObject())
        {
            if (count++ >= limit)
            {
                b.AppendLine(label + " | properties truncated at " + limit);
                break;
            }
            string value = item.Value.ValueKind == JsonValueKind.String ? item.Value.GetString() ?? "<null>" : item.Value.ToString();
            b.AppendLine(label + " | " + CleanBounded(item.Name, 180) + "=" + CleanBounded(value, 500));
        }
    }

    private static int JsonPropertyCount(JsonElement parent, string property)
        => parent.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.Object ? value.EnumerateObject().Count() : 0;

    private static string JsonText(JsonElement parent, string property)
        => parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(property, out JsonElement value)
            ? (value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : value.ToString())
            : "";

    private static int JsonInt(JsonElement parent, string property, int fallback)
        => parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(property, out JsonElement value) && value.TryGetInt32(out int result) ? result : fallback;

    private static long JsonLong(JsonElement parent, string property, long fallback)
        => parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(property, out JsonElement value) && value.TryGetInt64(out long result) ? result : fallback;

    private static bool JsonBool(JsonElement parent, string property)
        => parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(property, out JsonElement value)
            && (value.ValueKind == JsonValueKind.True || value.ValueKind == JsonValueKind.False) && value.GetBoolean();

    private static string JsonFloat(JsonElement parent, string property)
        => parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(property, out JsonElement value) && value.TryGetSingle(out float result)
            ? result.ToString("R", System.Globalization.CultureInfo.InvariantCulture) : "?";

    private static string HashText(string value)
    {
        using SHA256 sha = SHA256.Create();
        byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(value));
        return BitConverter.ToString(bytes).Replace("-", string.Empty).ToLowerInvariant();
    }

    private static void CheckExpectedFile(StringBuilder b, string generationDirectory, Dictionary<string, string> meta, string fileKey, string sizeKey)
    {
        if (!meta.TryGetValue(fileKey, out string? fileName) || string.IsNullOrWhiteSpace(fileName))
            return;

        string? expectedSize = meta.TryGetValue(sizeKey, out string? size) ? size : null;
        if (!string.Equals(Path.GetFileName(fileName), fileName, StringComparison.Ordinal)
            || fileName == "." || fileName == ".." || fileName.IndexOfAny(new[] { '/', '\\', '\0' }) >= 0)
        {
            b.AppendLine("PAYLOAD_STAMP | invalid metadata file name rejected: " + Clean(fileName));
            return;
        }

        string path = Path.Combine(generationDirectory, fileName);
        try
        {
            var info = new FileInfo(path);
            bool exists = info.Exists;
            string actualSize = exists ? info.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) : "missing";
            bool sizeMatches = exists && expectedSize != null && string.Equals(actualSize, expectedSize, StringComparison.Ordinal);
            b.AppendLine("PAYLOAD_STAMP | " + fileName + " | exists=" + exists + " | expectedBytes=" + (expectedSize ?? "unknown")
                + " | actualBytes=" + actualSize + " | sizeMatches=" + sizeMatches);
        }
        catch (Exception ex)
        {
            b.AppendLine("PAYLOAD_STAMP | " + fileName + " | check failed: " + ex.GetType().Name + ": " + Clean(ex.Message));
        }
    }

    private void AppendQuickSaveLogs(StringBuilder b, string[] roots)
    {
        b.AppendLine();
        b.AppendLine("=== QUICKSAVE INTERNAL LOGS ===");
        bool found = false;
        foreach (string root in roots)
        {
            foreach (string name in new[] { "QuickSave.log", "QuickSave.log.old" })
            {
                string path = Path.Combine(root, "logs", name);
                if (!File.Exists(path))
                    continue;
                found = true;
                b.AppendLine("--- " + path + " ---");
                this.AppendTailFile(b, path, MaxLogBytes);
            }
        }

        if (!found)
            b.AppendLine("QuickSave.log not found in discovered storage roots. Check storage discovery and QuickSave file logging status.");
    }

    private void AppendTailFile(StringBuilder b, string path, long maxBytes)
    {
        try
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            long start = Math.Max(0, stream.Length - maxBytes);
            stream.Seek(start, SeekOrigin.Begin);
            using StreamReader reader = new(stream, Encoding.UTF8, true, 4096, leaveOpen: false);
            string text = reader.ReadToEnd();
            if (start > 0)
                b.AppendLine("[older bytes omitted; retained last " + maxBytes + " bytes]");
            b.AppendLine(text);
        }
        catch (Exception ex)
        {
            b.AppendLine("Log read failed: " + ex.GetType().Name + ": " + Clean(ex.Message));
        }
    }

    private void AppendSmapiQuickSaveLines(StringBuilder b)
    {
        b.AppendLine();
        b.AppendLine("=== SMAPI LOG LINES ATTRIBUTED TO QUICKSAVE ===");
        string path = Path.Combine(Constants.LogDir, "SMAPI-latest.txt");
        if (!File.Exists(path))
        {
            b.AppendLine("SMAPI-latest.txt unavailable.");
            return;
        }

        try
        {
            Queue<string> lines = new();
            foreach (string line in ReadTailLines(path, 1024 * 1024))
            {
                if (line.IndexOf("QuickSave", StringComparison.OrdinalIgnoreCase) >= 0
                    || line.IndexOf("DLX.QuickSave", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    lines.Enqueue(line);
                    while (lines.Count > 1200) lines.Dequeue();
                }
            }

            if (lines.Count == 0)
                b.AppendLine("No SMAPI lines containing QuickSave were found.");
            foreach (string line in lines)
                b.AppendLine(line);
        }
        catch (Exception ex)
        {
            b.AppendLine("SMAPI QuickSave-line scan failed: " + ex.GetType().Name + ": " + Clean(ex.Message));
        }
    }

    private bool HasTerminalQuickSaveLogEntry(DateTime afterUtc, string operation)
    {
        string? modDirectory = this.FindQuickSaveDirectory();
        string? savesRoot = GetSavesRoot();
        var roots = new List<string>();
        if (modDirectory != null) roots.Add(Path.Combine(modDirectory, "QuickSaveData"));
        if (savesRoot != null) roots.Add(Path.Combine(savesRoot, "QuickSaveAndroidData"));

        string[] markers = operation == "SAVE"
            ? new[] { "SAVE OK", "SAVE FAILED" }
            : new[] { "LOAD OK", "LOAD PARTIAL", "LOAD FAILED", "load attempt finished" };
        foreach (string root in roots.Distinct(StringComparer.Ordinal))
        {
            string path = Path.Combine(root, "logs", "QuickSave.log");
            if (!File.Exists(path))
                continue;

            try
            {
                foreach (string line in ReadTailLines(path, 256 * 1024))
                {
                    bool marker = markers.Any(m => line.IndexOf(m, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (!marker)
                        continue;

                    if (line.Length >= 24
                        && DateTime.TryParse(line.Substring(0, 24), System.Globalization.CultureInfo.InvariantCulture,
                            System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out DateTime timestamp)
                        && timestamp >= afterUtc.AddSeconds(-3))
                        return true;
                }
            }
            catch
            {
                // A temporarily unavailable log delays the report until the bounded timeout.
            }
        }

        return false;
    }

    private static IEnumerable<string> ReadTailLines(string path, int maxBytes)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        long start = Math.Max(0, stream.Length - maxBytes);
        stream.Seek(start, SeekOrigin.Begin);
        using StreamReader reader = new(stream, Encoding.UTF8, true, 4096, leaveOpen: false);
        string text = reader.ReadToEnd();
        return text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
    }

    private void AppendSmallTextFile(StringBuilder b, string root, string path, string label, int maxBytes)
    {
        b.AppendLine();
        b.AppendLine("--- " + label + ": " + Path.GetRelativePath(root, path).Replace('\\', '/') + " ---");
        try
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            int bytesToRead = (int)Math.Min(stream.Length, maxBytes);
            byte[] bytes = new byte[bytesToRead];
            int read = stream.Read(bytes, 0, bytes.Length);
            b.AppendLine(Encoding.UTF8.GetString(bytes, 0, read));
            if (stream.Length > maxBytes)
                b.AppendLine("[truncated]");
        }
        catch (Exception ex)
        {
            b.AppendLine("Read failed: " + ex.GetType().Name + ": " + Clean(ex.Message));
        }
    }

    private static Dictionary<string, string> ReadKeyValues(string path)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!File.Exists(path))
            return values;

        try
        {
            foreach (string line in File.ReadLines(path).Take(MaxMetadataLines + 100))
            {
                int separator = line.IndexOf('=');
                if (separator <= 0)
                    continue;
                string key = line.Substring(0, separator).Trim();
                if (key.Length == 0 || key.Length > 160)
                    continue;
                values[key] = line.Substring(separator + 1).Trim();
            }
        }
        catch
        {
            // Return fields successfully read before the access failure.
        }

        return values;
    }

    private static IEnumerable<string> SafeDirectories(string path)
    {
        try { return Directory.EnumerateDirectories(path, "*", SearchOption.TopDirectoryOnly).ToArray(); }
        catch { return Array.Empty<string>(); }
    }

    private static IEnumerable<string> SafeFiles(string path)
    {
        try { return Directory.EnumerateFiles(path, "*", SearchOption.TopDirectoryOnly).ToArray(); }
        catch { return Array.Empty<string>(); }
    }

    private static string Clean(string value)
        => value.Replace("\r", " ").Replace("\n", " ").Replace("|", "/");

    private static string CleanBounded(string value, int maxLength)
    {
        string clean = Clean(value);
        return clean.Length <= maxLength ? clean : clean.Substring(0, maxLength) + "[truncated]";
    }

}