using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;

namespace StardewModDiagnostics;

public sealed class ModEntry : Mod
{
    private readonly object gate = new();
    private readonly Dictionary<string, long> events = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> timeline = new();
    private DateTime startedUtc;
    private DateTime lastFlushUtc;
    private long sampledTicks;
    private long slowSamples;
    private bool reportWritten;

    public override void Entry(IModHelper helper)
    {
        this.startedUtc = DateTime.UtcNow;
        this.Record("SMAPI mod Entry");
        helper.Events.GameLoop.GameLaunched += this.OnGameLaunched;
        helper.Events.GameLoop.SaveLoaded += this.OnSaveLoaded;
        helper.Events.GameLoop.Saving += this.OnSaving;
        helper.Events.GameLoop.Saved += this.OnSaved;
        helper.Events.GameLoop.ReturnedToTitle += this.OnReturnedToTitle;
        helper.Events.GameLoop.OneSecondUpdateTicked += this.OnOneSecondUpdateTicked;
        helper.Events.GameLoop.UpdateTicked += this.OnUpdateTicked;
        helper.Events.Player.Warped += this.OnWarped;
        helper.Events.Display.MenuChanged += this.OnMenuChanged;
        AppDomain.CurrentDomain.ProcessExit += this.OnProcessExit;
        this.Monitor.Log("Passive diagnostics recording started. No game or mod files will be changed.", LogLevel.Info);
    }

    private void OnGameLaunched(object? s, GameLaunchedEventArgs e) => this.Record("GameLaunched");
    private void OnSaveLoaded(object? s, SaveLoadedEventArgs e) => this.Record("SaveLoaded");
    private void OnSaving(object? s, SavingEventArgs e) => this.Record("Saving");
    private void OnSaved(object? s, SavedEventArgs e) { this.Record("Saved"); this.WriteReport("saved-event"); }
    private void OnReturnedToTitle(object? s, ReturnedToTitleEventArgs e) { this.Record("ReturnedToTitle"); this.WriteReport("returned-to-title"); }
    private void OnWarped(object? s, WarpedEventArgs e) => this.Record("Warped: " + (e.NewLocation?.NameOrUniqueName ?? "unknown"));
    private void OnMenuChanged(object? s, MenuChangedEventArgs e) => this.Record("MenuChanged: " + (e.NewMenu?.GetType().FullName ?? "none"));

    private void OnOneSecondUpdateTicked(object? s, OneSecondUpdateTickedEventArgs e)
    {
        this.Record("OneSecondUpdateTicked");
        this.SampleRuntime();
    }

    private void OnUpdateTicked(object? s, UpdateTickedEventArgs e)
    {
        if (e.IsMultipleOf(60)) this.Record("UpdateTicked/60");
    }

    private void SampleRuntime()
    {
        try
        {
            long start = DateTime.UtcNow.Ticks;
            _ = Context.IsWorldReady ? Game1.currentLocation?.NameOrUniqueName : "title-screen";
            long elapsed = DateTime.UtcNow.Ticks - start;
            lock (this.gate) { this.sampledTicks++; if (elapsed > TimeSpan.TicksPerMillisecond * 10) this.slowSamples++; }
        }
        catch (Exception ex) { this.Record("Runtime sample exception: " + ex.GetType().Name + ": " + ex.Message); }
    }

    private void Record(string item)
    {
        lock (this.gate)
        {
            this.events[item] = this.events.TryGetValue(item, out long count) ? count + 1 : 1;
            if (this.timeline.Count < 1200)
                this.timeline.Add(DateTime.UtcNow.ToString("O") + " | " + item);
        }
    }

    private void OnProcessExit(object? s, EventArgs e) => this.WriteReport("process-exit");

    private void WriteReport(string reason)
    {
        lock (this.gate)
        {
            if (this.reportWritten && reason == "process-exit") return;
            try
            {
                var b = new StringBuilder();
                b.AppendLine("STARDEW MOD DIAGNOSTICS");
                b.AppendLine("Report trigger: " + reason);
                b.AppendLine("Started UTC: " + this.startedUtc.ToString("O"));
                b.AppendLine("Generated UTC: " + DateTime.UtcNow.ToString("O"));
                b.AppendLine("Game: " + (typeof(Game1).Assembly.GetName().Version?.ToString() ?? "unknown"));
                b.AppendLine("SMAPI: " + Constants.ApiVersion);
                b.AppendLine("Platform: " + Environment.OSVersion);
                b.AppendLine("World ready: " + Context.IsWorldReady);
                if (Context.IsWorldReady)
                {
                    b.AppendLine("Location: " + (Game1.currentLocation?.NameOrUniqueName ?? "unknown"));
                    b.AppendLine("In-game date: " + Game1.Date);
                    b.AppendLine("Time: " + Game1.timeOfDay);
                }
                b.AppendLine();
                b.AppendLine("=== DETECTED MODS AND DECLARED DEPENDENCIES ===");
                foreach (var mod in this.Helper.ModRegistry.GetAll().OrderBy(p => p.Manifest.UniqueID, StringComparer.OrdinalIgnoreCase))
                {
                    var m = mod.Manifest;
                    b.AppendLine("MOD | " + m.UniqueID + " | " + m.Name + " | " + m.Version + " | " + m.Author);
                    foreach (var dep in m.Dependencies)
                        b.AppendLine("  DEP | " + dep.UniqueID + " | required=" + dep.IsRequired + " | minimum=" + dep.MinimumVersion);
                }
                b.AppendLine();
                b.AppendLine("=== OBSERVED EVENT COUNTS ===");
                foreach (var item in this.events.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
                    b.AppendLine(item.Key + " = " + item.Value);
                b.AppendLine("Runtime samples: " + this.sampledTicks);
                b.AppendLine("Samples over 10ms (sampling overhead only, NOT per-mod performance): " + this.slowSamples);
                b.AppendLine();
                b.AppendLine("=== EVENT TIMELINE (up to 1200 entries) ===");
                foreach (string line in this.timeline) b.AppendLine(line);
                b.AppendLine();
                b.AppendLine("=== SMAPI LOG: WARNINGS / ERRORS / MOD REFERENCES ===");
                string logPath = Path.Combine(Constants.LogDir, "SMAPI-latest.txt");
                b.AppendLine("Log path: " + logPath);
                if (File.Exists(logPath))
                {
                    int count = 0;
                    foreach (string line in File.ReadLines(logPath))
                    {
                        if (line.Contains("ERROR", StringComparison.OrdinalIgnoreCase)
                            || line.Contains("WARN", StringComparison.OrdinalIgnoreCase)
                            || line.Contains("Exception", StringComparison.OrdinalIgnoreCase)
                            || line.Contains("PatoShield", StringComparison.OrdinalIgnoreCase)
                            || line.Contains("Content Patcher", StringComparison.OrdinalIgnoreCase)
                            || line.Contains("Farm Type Manager", StringComparison.OrdinalIgnoreCase)
                            || line.Contains("Stardew Valley Expanded", StringComparison.OrdinalIgnoreCase))
                        {
                            b.AppendLine(line);
                            if (++count >= 500) { b.AppendLine("[truncated at 500 matching lines]"); break; }
                        }
                    }
                }
                else b.AppendLine("SMAPI-latest.txt unavailable to this mod.");
                b.AppendLine();
                b.AppendLine("=== INTERPRETATION LIMITS ===");
                b.AppendLine("This report records SMAPI-visible mod manifests, declared dependencies, game lifecycle events and matching log lines.");
                b.AppendLine("It cannot observe every private call between mods or prove which mod caused a symptom. Timing samples measure only this recorder's tiny sampling operation.");
                b.AppendLine("No files belonging to other mods or saves were changed.");
                string name = "StardewModDiagnostics_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt";
                string? saved = null;
                string[] dirs = { "/storage/emulated/0/Download", "/sdcard/Download", Path.Combine(this.Helper.DirectoryPath, "Reports") };
                foreach (string dir in dirs)
                {
                    try { Directory.CreateDirectory(dir); string path = Path.Combine(dir, name); File.WriteAllText(path, b.ToString(), new UTF8Encoding(false)); saved = path; break; }
                    catch (Exception ex) { this.Monitor.Log("Report destination unavailable (" + dir + "): " + ex.Message, LogLevel.Trace); }
                }
                if (saved != null)
                {
                    this.reportWritten = true;
                    this.lastFlushUtc = DateTime.UtcNow;
                    this.Monitor.Log("Diagnostic report written: " + saved, LogLevel.Info);
                }
                else this.Monitor.Log("Could not write report to Downloads or mod Reports folder.", LogLevel.Error);
            }
            catch (Exception ex) { this.Monitor.Log("Diagnostic report generation failed: " + ex, LogLevel.Error); }
        }
    }
}