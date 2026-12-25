using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;

namespace StardewModDiagnostics;

/// <summary>
/// Focused, passive forensic trace for load failures. It does not patch game code,
/// write save data, or inspect/modify other mods' private state.
/// </summary>
internal sealed class FailureTraceRecorder
{
    private const int MaxTrace = 1500;
    private const int ErrorContextRadius = 30;
    private const int MaxTailLines = 2000;
    private const int MaxSourceLines = 8000;

    private readonly IModHelper helper;
    private readonly IMonitor monitor;
    private readonly Func<string>? quickSaveEvidence;
    private readonly object gate = new();
    private readonly List<string> trace = new();
    private bool written;
    private readonly DateTime startedUtc = DateTime.UtcNow;

    public FailureTraceRecorder(IModHelper helper, IMonitor monitor, Func<string>? quickSaveEvidence = null)
    {
        this.helper = helper;
        this.monitor = monitor;
        this.quickSaveEvidence = quickSaveEvidence;
    }

    public void Start()
    {
        this.Add("RECORDER_START");
        this.helper.Events.GameLoop.GameLaunched += this.OnGameLaunched;
        this.helper.Events.GameLoop.SaveLoaded += this.OnSaveLoaded;
        this.helper.Events.GameLoop.Saving += this.OnSaving;
        this.helper.Events.GameLoop.Saved += this.OnSaved;
        this.helper.Events.GameLoop.ReturnedToTitle += this.OnReturnedToTitle;
        this.helper.Events.GameLoop.UpdateTicked += this.OnUpdateTicked;
        this.helper.Events.Player.Warped += this.OnWarped;
        this.helper.Events.Display.MenuChanged += this.OnMenuChanged;
        this.helper.Events.Specialized.LoadStageChanged += this.OnLoadStageChanged;
        AppDomain.CurrentDomain.ProcessExit += this.OnProcessExit;
    }

    private void OnGameLaunched(object? sender, GameLaunchedEventArgs e) => this.Add("GAME_LAUNCHED");
    private void OnSaveLoaded(object? sender, SaveLoadedEventArgs e) => this.Add("SAVE_LOADED");
    private void OnSaving(object? sender, SavingEventArgs e) => this.Add("SAVING_BEGIN");
    private void OnSaved(object? sender, SavedEventArgs e)
    {
        this.Add("SAVED_COMPLETE");
        // A save checkpoint is not terminal: keep recording so a later failure
        // in the same session can produce its own forensic report.
        this.Write("saved-checkpoint", terminal: false);
    }

    private void OnReturnedToTitle(object? sender, ReturnedToTitleEventArgs e)
    {
        this.Add("RETURNED_TO_TITLE");
        this.Write("returned-to-title", terminal: true);
    }

    private void OnLoadStageChanged(object? sender, LoadStageChangedEventArgs e)
        => this.Add("LOAD_STAGE " + e.OldStage + " -> " + e.NewStage);

    private void OnWarped(object? sender, WarpedEventArgs e)
        => this.Add("PLAYER_WARP " + (e.OldLocation?.NameOrUniqueName ?? "none") + " -> " + (e.NewLocation?.NameOrUniqueName ?? "unknown"));

    private void OnMenuChanged(object? sender, MenuChangedEventArgs e)
        => this.Add("MENU " + (e.OldMenu?.GetType().FullName ?? "none") + " -> " + (e.NewMenu?.GetType().FullName ?? "none"));

    private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        // A one-second sample is enough to reconstruct whether the world was ready
        // before/after load without logging every frame.
        if (e.Ticks % 60 == 0)
            this.Add("TICK_SAMPLE tick=" + e.Ticks);
    }

    private void OnProcessExit(object? sender, EventArgs e) => this.Write("process-exit", terminal: true);

    private void Add(string message)
    {
        string line = DateTime.UtcNow.ToString("O") + " | " + message + " | " + this.GetGameState();
        lock (this.gate)
        {
            if (this.trace.Count >= MaxTrace)
                this.trace.RemoveAt(0);
            this.trace.Add(line);
        }
    }

    private static string Clean(string value)
        => value.Replace("\r", " ").Replace("\n", " ").Replace("|", "/");

    private string GetGameState()
    {
        try
        {
            string location = Context.IsWorldReady
                ? (Game1.currentLocation?.NameOrUniqueName ?? "unknown")
                : "not-ready";
            string time = Context.IsWorldReady ? Game1.timeOfDay.ToString() : "n/a";
            string date = Context.IsWorldReady ? Game1.Date.ToString() : "n/a";
            return "worldReady=" + Context.IsWorldReady
                + "; location=" + Clean(location)
                + "; date=" + Clean(date)
                + "; time=" + time;
        }
        catch (Exception ex)
        {
            return "state-read-failed=" + Clean(ex.GetType().Name + ": " + ex.Message);
        }
    }

    private void Write(string reason, bool terminal)
    {
        lock (this.gate)
        {
            if (this.written)
                return;
            if (terminal)
                this.written = true;
        }

        try
        {
            List<string> snapshot;
            lock (this.gate) snapshot = new List<string>(this.trace);

            StringBuilder output = new();
            output.AppendLine("STARDEW MOD DIAGNOSTICS 1.4.0 — ADAPTIVE FAILURE TRACE");
            output.AppendLine("Trigger: " + reason);
            output.AppendLine("Started UTC: " + this.startedUtc.ToString("O"));
            output.AppendLine("Generated UTC: " + DateTime.UtcNow.ToString("O"));
            output.AppendLine("Game: " + typeof(Game1).Assembly.GetName().Version);
            output.AppendLine("SMAPI: " + Constants.ApiVersion);
            output.AppendLine("OS: " + Environment.OSVersion);
            output.AppendLine("Current state: " + this.GetGameState());
            output.AppendLine();
            output.AppendLine("=== HIGH-RESOLUTION EVENT TRACE ===");
            foreach (string line in snapshot) output.AppendLine(line);

            output.AppendLine();
            output.AppendLine("=== SMAPI ERROR/WARNING CONTEXT WINDOWS ===");
            string logPath = Path.Combine(Constants.LogDir, "SMAPI-latest.txt");
            output.AppendLine("Source: " + logPath);
            if (File.Exists(logPath))
            {
                try
                {
                Queue<string> recentLines = new();
                int totalSourceLines = 0;
                foreach (string sourceLine in File.ReadLines(logPath))
                {
                    totalSourceLines++;
                    recentLines.Enqueue(sourceLine);
                    if (recentLines.Count > MaxSourceLines) recentLines.Dequeue();
                }
                string[] lines = recentLines.ToArray();
                output.AppendLine("Total source lines: " + totalSourceLines);
                output.AppendLine("Recent lines retained for analysis: " + lines.Length);
                HashSet<int> selected = new();
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    bool important = line.IndexOf("ERROR", StringComparison.OrdinalIgnoreCase) >= 0
                        || line.IndexOf("WARN", StringComparison.OrdinalIgnoreCase) >= 0
                        || line.IndexOf("Exception", StringComparison.OrdinalIgnoreCase) >= 0
                        || line.IndexOf("FATAL", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!important) continue;
                    int start = Math.Max(0, i - ErrorContextRadius);
                    int end = Math.Min(lines.Length - 1, i + ErrorContextRadius);
                    for (int j = start; j <= end; j++) selected.Add(j);
                }

                if (selected.Count == 0)
                    output.AppendLine("No ERROR/WARN/Exception markers found in the accessible SMAPI log.");

                int previous = -2;
                foreach (int index in selected.OrderBy(x => x))
                {
                    if (index > previous + 1) output.AppendLine("----- context gap -----");
                    output.AppendLine("L" + (index + 1) + " | " + lines[index]);
                    previous = index;
                }

                output.AppendLine();
                output.AppendLine("=== COMPLETE RECENT SMAPI LOG TAIL (UNFILTERED) ===");
                int tailStart = Math.Max(0, lines.Length - MaxTailLines);
                output.AppendLine("Showing lines " + (tailStart + 1) + "-" + lines.Length + " of " + lines.Length);
                for (int i = tailStart; i < lines.Length; i++)
                    output.AppendLine("L" + (i + 1) + " | " + lines[i]);
                }
                catch (Exception ex)
                {
                    output.AppendLine("SMAPI log read failed; report generation continued: " + ex.GetType().Name + ": " + ex.Message);
                }
            }
            else
            {
                output.AppendLine("SMAPI-latest.txt could not be read by this mod.");
            }

            output.AppendLine();
            output.AppendLine(this.quickSaveEvidence?.Invoke() ?? "QuickSave forensic evidence collector unavailable.");

            output.AppendLine();
            output.AppendLine("=== LIMITS ===");
            output.AppendLine("This recorder observes public SMAPI events and the accessible SMAPI-latest.txt log. It cannot see arbitrary private calls, hidden Harmony activity, or identify a mod as the cause unless the source log explicitly attributes the failure.");
            output.AppendLine("The trace is passive. It does not patch methods, alter game state, write save data, or change other mods.");

            string filename = "StardewModDiagnostics_Forensic_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".txt";
            string[] destinations =
            {
                "/storage/emulated/0/Download",
                "/sdcard/Download",
                Path.Combine(this.helper.DirectoryPath, "Reports")
            };

            foreach (string directory in destinations)
            {
                try
                {
                    Directory.CreateDirectory(directory);
                    string path = Path.Combine(directory, filename);
                    File.WriteAllText(path, output.ToString(), new UTF8Encoding(false));
                    this.monitor.Log("Forensic diagnostic report written: " + path, LogLevel.Info);
                    return;
                }
                catch (Exception ex)
                {
                    this.monitor.Log("Forensic report destination unavailable: " + directory + " (" + ex.Message + ")", LogLevel.Trace);
                }
            }

            this.monitor.Log("Could not write forensic diagnostic report to any destination.", LogLevel.Error);
        }
        catch (Exception ex)
        {
            this.monitor.Log("Forensic report generation failed: " + ex, LogLevel.Error);
        }
    }
}
