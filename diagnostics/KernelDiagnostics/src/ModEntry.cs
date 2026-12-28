using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;

namespace KernelDiagnostics;

/// <summary>
/// Independent, passive SMAPI host-level trace collector. It never calls save/load APIs,
/// mutates the world, reads save payloads, or writes outside this mod's own directory.
/// </summary>
public sealed class ModEntry : Mod
{
    private readonly object gate = new object();
    private StreamWriter? writer;
    private string? sessionId;
    private long sequence;
    private long lastHeartbeatTick;
    private bool finished;
    private const long MaxLogBytes = 16L * 1024L * 1024L;

    public override void Entry(IModHelper helper)
    {
        helper.Events.GameLoop.GameLaunched += this.OnGameLaunched;
        helper.Events.GameLoop.SaveLoaded += this.OnSaveLoaded;
        helper.Events.GameLoop.Saving += this.OnSaving;
        helper.Events.GameLoop.Saved += this.OnSaved;
        helper.Events.GameLoop.DayStarted += this.OnDayStarted;
        helper.Events.GameLoop.UpdateTicked += this.OnUpdateTicked;
        helper.Events.GameLoop.ReturnedToTitle += this.OnReturnedToTitle;
        this.Monitor.Log(KernelInfo.DisplayName + " Diagnostics: passive collector registered; kernel=" + KernelInfo.Id, LogLevel.Info);
    }

    private void OnGameLaunched(object? sender, EventArgs e)
    {
        this.StartSession();
        this.WriteEvent("SMAPI", "GameLaunched", "OBSERVED", null);
    }

    private void OnSaveLoaded(object? sender, EventArgs e)
    {
        this.EnsureSession();
        this.WriteEvent("GAME", "SaveLoaded", "OBSERVED", this.GetWorldSnapshot());
    }

    private void OnSaving(object? sender, EventArgs e)
    {
        this.WriteEvent("GAME", "Saving", "OBSERVED", this.GetWorldSnapshot());
    }

    private void OnSaved(object? sender, EventArgs e)
    {
        this.WriteEvent("GAME", "Saved", "OBSERVED", this.GetWorldSnapshot());
    }

    private void OnDayStarted(object? sender, EventArgs e)
    {
        this.WriteEvent("GAME", "DayStarted", "OBSERVED", this.GetWorldSnapshot());
    }

    private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        if (!Context.IsWorldReady || !e.IsMultipleOf(600))
            return;

        this.EnsureSession();
        this.lastHeartbeatTick = e.Ticks;
        this.WriteEvent("GAME", "Heartbeat", "OBSERVED", this.GetWorldSnapshot());
    }

    private void OnReturnedToTitle(object? sender, EventArgs e)
    {
        this.WriteEvent("GAME", "ReturnedToTitle", "OBSERVED", this.GetWorldSnapshot());
        this.FinishSession("ReturnedToTitle");
    }

    private void StartSession()
    {
        lock (this.gate)
        {
            if (this.writer != null)
                return;

            try
            {
                string directory = Path.Combine(this.Helper.DirectoryPath, "logs");
                Directory.CreateDirectory(directory);
                this.sessionId = DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture)
                    + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
                string path = Path.Combine(directory, "session-" + this.sessionId + ".jsonl");
                this.writer = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(false));
                this.finished = false;
                this.sequence = 0;
                this.lastHeartbeatTick = 0;
                this.WriteEventLocked("DIAGNOSTICS", "SessionStarted", "OBSERVED", new Dictionary<string, object?>
                {
                    ["kernelId"] = KernelInfo.Id,
                    ["displayName"] = KernelInfo.DisplayName,
                    ["collectorScope"] = "SMAPI_HOST_EVENTS_ONLY",
                    ["gameAssemblyVersion"] = typeof(Game1).Assembly.GetName().Version?.ToString(),
                    ["smapiAssemblyVersion"] = typeof(Mod).Assembly.GetName().Version?.ToString(),
                    ["smapiAndroidApiVersion"] = Constants.ApiVersionForAndroid,
                    ["platform"] = Environment.OSVersion.Platform.ToString(),
                    ["utc"] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture)
                });
                this.Monitor.Log(KernelInfo.DisplayName + " Diagnostics session started: " + path, LogLevel.Info);
            }
            catch (Exception ex)
            {
                this.Monitor.Log(KernelInfo.DisplayName + " Diagnostics could not create its private log: " + ex.GetType().FullName + ": " + ex.Message, LogLevel.Error);
            }
        }
    }

    private void EnsureSession()
    {
        if (this.writer == null)
            this.StartSession();
    }

    private Dictionary<string, object?> GetWorldSnapshot()
    {
        var data = new Dictionary<string, object?>
        {
            ["worldReady"] = Context.IsWorldReady,
            ["gameMode"] = Safe(() => Game1.gameMode.ToString()),
            ["timeOfDay"] = Safe(() => Game1.timeOfDay.ToString(CultureInfo.InvariantCulture)),
            ["season"] = Safe(() => Game1.currentSeason),
            ["dayOfMonth"] = Safe(() => Game1.dayOfMonth.ToString(CultureInfo.InvariantCulture)),
            ["year"] = Safe(() => Game1.year.ToString(CultureInfo.InvariantCulture)),
            ["locationRuntimeType"] = Safe(() => Game1.currentLocation?.GetType().FullName),
            ["locationName"] = Safe(() => Game1.currentLocation?.NameOrUniqueName)
        };
        return data;
    }

    private static string? Safe(Func<string?> read)
    {
        try { return read(); }
        catch (Exception ex) { return "UNAVAILABLE:" + ex.GetType().Name; }
    }

    private void WriteEvent(string phase, string eventType, string outcome, object? details)
    {
        lock (this.gate)
            this.WriteEventLocked(phase, eventType, outcome, details);
    }

    private void WriteEventLocked(string phase, string eventType, string outcome, object? details)
    {
        if (this.writer == null || this.finished)
            return;

        var record = new Dictionary<string, object?>
        {
            ["schema"] = 1,
            ["sessionId"] = this.sessionId,
            ["sequence"] = ++this.sequence,
            ["utc"] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            ["kernelId"] = KernelInfo.Id,
            ["phase"] = phase,
            ["event"] = eventType,
            ["outcome"] = outcome,
            ["details"] = details
        };

        try
        {
            string line = JsonSerializer.Serialize(record);
            if (this.writer.BaseStream.Length + Encoding.UTF8.GetByteCount(line) + 1 > MaxLogBytes)
            {
                this.writer.WriteLine(JsonSerializer.Serialize(new Dictionary<string, object?>
                {
                    ["schema"] = 1, ["sessionId"] = this.sessionId, ["sequence"] = ++this.sequence,
                    ["utc"] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                    ["kernelId"] = KernelInfo.Id, ["phase"] = "DIAGNOSTICS",
                    ["event"] = "LogLimitReached", ["outcome"] = "TRUNCATED",
                    ["details"] = new { maxBytes = MaxLogBytes }
                }));
                this.writer.Flush();
                this.finished = true;
                this.writer.Dispose();
                this.writer = null;
                return;
            }
            this.writer.WriteLine(line);
            this.writer.Flush();
        }
        catch (Exception ex)
        {
            this.Monitor.Log("Diagnostics log write failed: " + ex.GetType().Name + ": " + ex.Message, LogLevel.Error);
        }
    }

    private void FinishSession(string reason)
    {
        lock (this.gate)
        {
            if (this.writer == null || this.finished)
                return;

            this.WriteEventLocked("DIAGNOSTICS", "SessionFinished", "OBSERVED", new Dictionary<string, object?>
            {
                ["reason"] = reason,
                ["lastHeartbeatTick"] = this.lastHeartbeatTick,
                ["eventCount"] = this.sequence
            });
            this.finished = true;
            this.writer.Dispose();
            this.writer = null;
        }
    }
}