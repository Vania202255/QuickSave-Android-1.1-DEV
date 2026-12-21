using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;

namespace QuickSaveAnalyzer;

public sealed class ModEntry : Mod
{
    private readonly object sync = new object();
    private SessionReport? session;
    private string journalPath = "";
    private bool finalized;

    public override void Entry(IModHelper helper)
    {
        this.journalPath = Path.Combine(this.Helper.DirectoryPath, "active-session.json");
        this.TryRecoverInterruptedSession();
        this.Helper.Events.GameLoop.GameLaunched += this.OnGameLaunched;
        this.Helper.Events.GameLoop.SaveLoaded += this.OnSaveLoaded;
        this.Helper.Events.GameLoop.DayStarted += this.OnDayStarted;
        this.Helper.Events.GameLoop.Saving += this.OnSaving;
        this.Helper.Events.GameLoop.Saved += this.OnSaved;
        this.Helper.Events.GameLoop.ReturnedToTitle += this.OnReturnedToTitle;
        AppDomain.CurrentDomain.ProcessExit += this.OnProcessExit;
        AppDomain.CurrentDomain.UnhandledException += this.OnUnhandledException;
        this.Monitor.Log("QuickSave Analyzer loaded. Report is written when returning to title; graceful shutdown is best-effort.", LogLevel.Info);
    }

    private void OnGameLaunched(object? sender, GameLaunchedEventArgs e)
    {
        lock (this.sync)
        {
            this.session = new SessionReport
            {
                SessionId = Guid.NewGuid().ToString("N"),
                StartedUtc = DateTime.UtcNow,
                GameVersion = "Unknown (not exposed by the referenced SMAPI API)",
                SmapiVersion = Constants.ApiVersion.ToString(),
                Platform = Constants.TargetPlatform.ToString()
            };
            this.finalized = false;
            this.PersistJournal();
        }
        this.Monitor.Log("Analyzer session started.", LogLevel.Trace);
    }

    private void OnSaveLoaded(object? sender, SaveLoadedEventArgs e) => this.Record("SaveLoaded");
    private void OnDayStarted(object? sender, DayStartedEventArgs e) => this.Record("DayStarted");
    private void OnSaving(object? sender, SavingEventArgs e) => this.Record("Saving");
    private void OnSaved(object? sender, SavedEventArgs e) => this.Record("Saved");

    private void OnProcessExit(object? sender, EventArgs e)
    {
        this.FinalizeReport("process-exit", false);
    }

    private void OnUnhandledException(object? sender, UnhandledExceptionEventArgs e)
    {
        lock (this.sync)
        {
            if (this.session == null || this.finalized) return;
            this.session.Exceptions.Add(Convert.ToString(e.ExceptionObject, CultureInfo.InvariantCulture) ?? "Unknown unhandled exception");
            this.session.Events.Add(new EventRecord { Name = "UnhandledException", AtUtc = DateTime.UtcNow });
            this.PersistJournal();
        }
    }

    private void OnReturnedToTitle(object? sender, ReturnedToTitleEventArgs e)
    {
        this.Record("ReturnedToTitle");
        this.FinalizeReport("returned-to-title", false);
    }


    private void Record(string eventName)
    {
        lock (this.sync)
        {
            if (this.session == null || this.finalized) return;
            this.session.Events.Add(new EventRecord { Name = eventName, AtUtc = DateTime.UtcNow });
            this.PersistJournal();
        }
    }

    private void TryRecoverInterruptedSession()
    {
        try
        {
            if (!File.Exists(this.journalPath)) return;
            SessionReport? previous = JsonSerializer.Deserialize<SessionReport>(File.ReadAllText(this.journalPath, Encoding.UTF8));
            if (previous == null) return;
            previous.Events.Add(new EventRecord { Name = "RecoveredOnNextLaunch", AtUtc = DateTime.UtcNow });
            string report = this.BuildTextReport(previous, "process-ended-without-finalization", true);
            string? path = this.WriteReport(report);
            this.Monitor.Log(path == null ? "Interrupted session found, but report writing failed." : "Recovered interrupted-session report: " + path, path == null ? LogLevel.Warn : LogLevel.Info);
            File.Delete(this.journalPath);
        }
        catch (Exception ex) { this.Monitor.Log("Could not recover previous analyzer session: " + ex.Message, LogLevel.Warn); }
    }

    private void FinalizeReport(string reason, bool interrupted)
    {
        SessionReport? snapshot;
        lock (this.sync)
        {
            if (this.session == null || this.finalized) return;
            this.finalized = true;
            this.session.Events.Add(new EventRecord { Name = "ReportFinalized", AtUtc = DateTime.UtcNow });
            snapshot = this.session;
        }

        try
        {
            string report = this.BuildTextReport(snapshot, reason, interrupted);
            string? path = this.WriteReport(report);
            if (path == null)
            {
                this.Monitor.Log("Analyzer could not write to Android Downloads or its own Reports folder.", LogLevel.Warn);
                return;
            }
            this.Monitor.Log("Diagnostic report created: " + path, LogLevel.Info);
            try { if (File.Exists(this.journalPath)) File.Delete(this.journalPath); } catch { }
        }
        catch (Exception ex) { this.Monitor.Log("Report generation failed: " + ex, LogLevel.Error); }
    }

    private string BuildTextReport(SessionReport report, string reason, bool interrupted)
    {
        var sb = new StringBuilder();
        sb.AppendLine("QUICKSAVE ANALYZER — SESSION REPORT");
        sb.AppendLine("==================================");
        sb.AppendLine("Session: " + report.SessionId);
        sb.AppendLine("Started (UTC): " + report.StartedUtc.ToString("O", CultureInfo.InvariantCulture));
        sb.AppendLine("Report created (UTC): " + DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        sb.AppendLine("Finalization: " + reason);
        sb.AppendLine("Interrupted/unclean: " + interrupted.ToString());
        sb.AppendLine("Game: " + report.GameVersion);
        sb.AppendLine("SMAPI: " + report.SmapiVersion);
        sb.AppendLine("Platform: " + report.Platform);
        sb.AppendLine();
        sb.AppendLine("EVENT COUNTS");
        foreach (var group in report.Events.GroupBy(x => x.Name).OrderBy(x => x.Key, StringComparer.Ordinal))
            sb.AppendLine(group.Key + ": " + group.Count().ToString(CultureInfo.InvariantCulture));
        sb.AppendLine();
        sb.AppendLine("EVENT TIMELINE");
        foreach (EventRecord item in report.Events)
            sb.AppendLine(item.AtUtc.ToString("O", CultureInfo.InvariantCulture) + " | " + item.Name);
        sb.AppendLine();
        sb.AppendLine("UNHANDLED EXCEPTIONS");
        if (report.Exceptions.Count == 0) sb.AppendLine("None captured by the analyzer.");
        foreach (string exception in report.Exceptions) sb.AppendLine(exception);
        sb.AppendLine();
        sb.AppendLine("SMAPI LOG SUMMARY");
        sb.AppendLine(this.ReadSmapiLogSummary());
        sb.AppendLine();
        sb.AppendLine("LIMITATIONS");
        sb.AppendLine("- This MVP records analyzer lifecycle events; it does not inspect or modify save files.");
        sb.AppendLine("- Android may kill the process without calling Dispose; an unfinished session is recovered on the next launch.");
        sb.AppendLine("- Public Downloads writing depends on Android storage permissions. If denied, report is written to this mod's Reports folder.");
        return sb.ToString();
    }

    private string ReadSmapiLogSummary()
    {
        var candidates = new List<string>
        {
            Path.Combine(Constants.LogDir, "SMAPI-latest.txt"),
            Path.Combine(Environment.CurrentDirectory, "ErrorLogs", "SMAPI-latest.txt"),
            Path.Combine(Environment.CurrentDirectory, "SMAPI-latest.txt"),
            Path.Combine(this.Helper.DirectoryPath, "..", "..", "ErrorLogs", "SMAPI-latest.txt")
        };

        try
        {
            string savesRoot = Program.GetSavesFolder();
            candidates.Add(Path.Combine(savesRoot, "QuickSaveAndroid_1.1", "logs", "QuickSave.log"));
        }
        catch (Exception ex)
        {
            this.Monitor.Log("Could not resolve the QuickSave log path: " + ex.Message, LogLevel.Trace);
        }

        var summaries = new List<string>();
        foreach (string candidate in candidates.Distinct(StringComparer.Ordinal))
        {
            try
            {
                string full = Path.GetFullPath(candidate);
                if (!File.Exists(full)) continue;
                string[] relevant = File.ReadAllLines(full)
                    .Where(line => line.IndexOf("ERROR", StringComparison.OrdinalIgnoreCase) >= 0
                        || line.IndexOf("WARN", StringComparison.OrdinalIgnoreCase) >= 0
                        || line.IndexOf("Exception", StringComparison.OrdinalIgnoreCase) >= 0)
                    .TakeLast(120).ToArray();
                summaries.Add("Source: " + full + Environment.NewLine
                    + "Matching lines: " + relevant.Length.ToString(CultureInfo.InvariantCulture)
                    + Environment.NewLine + string.Join(Environment.NewLine, relevant));
            }
            catch (Exception ex)
            {
                summaries.Add("Could not read " + candidate + ": " + ex.Message);
            }
        }

        return summaries.Count == 0
            ? "Neither SMAPI-latest.txt nor the QuickSave log was found in the checked locations. Lifecycle events are still reported."
            : string.Join(Environment.NewLine + Environment.NewLine, summaries);
    }

    private string? WriteReport(string report)
    {
        string fileName = "QuickSaveAnalyzer_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".txt";
        string[] destinations =
        {
            "/storage/emulated/0/Download",
            "/sdcard/Download",
            Path.Combine(this.Helper.DirectoryPath, "Reports")
        };
        foreach (string directory in destinations)
        {
            try
            {
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, fileName);
                File.WriteAllText(path, report, new UTF8Encoding(false));
                return path;
            }
            catch (Exception ex) { this.Monitor.Log("Report destination unavailable (" + directory + "): " + ex.Message, LogLevel.Trace); }
        }
        return null;
    }

    private void PersistJournal()
    {
        try
        {
            string? directory = Path.GetDirectoryName(this.journalPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            string temp = this.journalPath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this.session), new UTF8Encoding(false));
            if (File.Exists(this.journalPath)) File.Delete(this.journalPath);
            File.Move(temp, this.journalPath);
        }
        catch (Exception ex) { this.Monitor.Log("Could not persist analyzer journal: " + ex.Message, LogLevel.Trace); }
    }

    private sealed class SessionReport
    {
        public string SessionId { get; set; } = "";
        public DateTime StartedUtc { get; set; }
        public string GameVersion { get; set; } = "";
        public string SmapiVersion { get; set; } = "";
        public string Platform { get; set; } = "";
        public List<EventRecord> Events { get; set; } = new List<EventRecord>();
        public List<string> Exceptions { get; set; } = new List<string>();
    }

    private sealed class EventRecord
    {
        public string Name { get; set; } = "";
        public DateTime AtUtc { get; set; }
    }
}
