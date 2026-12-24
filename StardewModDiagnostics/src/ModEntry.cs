using System;
using System.Collections;
using System.Reflection;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;

namespace StardewModDiagnostics;

public sealed class ModEntry : Mod
{
    private const int MaxTimelineEntries = 6000;
    private const int MaxAssetDetails = 1800;
    private const int MaxLogLines = 1200;
    private readonly object gate = new();
    private readonly Dictionary<string, long> counters = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> timeline = new();
    private readonly Dictionary<string, long> assetRequests = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> assetReady = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Queue<long>> assetPending = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> assetDetails = new();
    private readonly List<string> locationDetails = new();
    private readonly List<string> worldChangeDetails = new();
    private readonly DateTime startedUtc = DateTime.UtcNow;
    private LocationStateRecorder? locationRecorder;
    private QuickSaveForensics? quickSaveForensics;
    private bool pendingAdaptiveReport;
    private DateTime lastAdaptiveReportUtc = DateTime.MinValue;

    public override void Entry(IModHelper helper)
    {
        this.Record("SMAPI mod Entry");
        this.quickSaveForensics = new QuickSaveForensics(this.Helper, this.Monitor, this.Record, this.WriteReport);
        new FailureTraceRecorder(this.Helper, this.Monitor, this.quickSaveForensics.CaptureSection).Start();
        this.locationRecorder = new LocationStateRecorder(this.Helper);
        this.locationRecorder.Start();
        helper.Events.GameLoop.GameLaunched += this.OnGameLaunched;
        helper.ConsoleCommands.Add("stardewdiag_report", "Write a full Stardew Mod Diagnostics report including QuickSave evidence.", this.CommandReport);
        helper.Events.GameLoop.SaveLoaded += this.OnSaveLoaded;
        helper.Events.GameLoop.Saving += this.OnSaving;
        helper.Events.GameLoop.Saved += this.OnSaved;
        helper.Events.GameLoop.ReturnedToTitle += this.OnReturnedToTitle;
        helper.Events.GameLoop.OneSecondUpdateTicked += this.OnOneSecondUpdateTicked;
        helper.Events.GameLoop.TimeChanged += this.OnTimeChanged;
        helper.Events.GameLoop.UpdateTicked += this.OnUpdateTicked;
        helper.Events.Player.Warped += this.OnWarped;
        helper.Events.Player.InventoryChanged += this.OnInventoryChanged;
        helper.Events.Display.MenuChanged += this.OnMenuChanged;
        helper.Events.Content.AssetRequested += this.OnAssetRequested;
        helper.Events.Content.AssetReady += this.OnAssetReady;
        helper.Events.Content.AssetsInvalidated += this.OnAssetsInvalidated;
        helper.Events.World.LocationListChanged += this.OnLocationListChanged;
        helper.Events.World.NpcListChanged += this.OnNpcListChanged;
        helper.Events.World.ObjectListChanged += this.OnObjectListChanged;
        helper.Events.World.BuildingListChanged += this.OnBuildingListChanged;
        helper.Events.World.TerrainFeatureListChanged += this.OnTerrainFeatureListChanged;
        helper.Events.World.DebrisListChanged += this.OnDebrisListChanged;
        helper.Events.World.FurnitureListChanged += this.OnFurnitureListChanged;
        helper.Events.World.LargeTerrainFeatureListChanged += this.OnLargeTerrainFeatureListChanged;
        helper.Events.World.ChestInventoryChanged += this.OnChestInventoryChanged;
        helper.Events.Multiplayer.ModMessageReceived += this.OnModMessageReceived;
        helper.Events.Specialized.LoadStageChanged += this.OnLoadStageChanged;
        AppDomain.CurrentDomain.ProcessExit += this.OnProcessExit;
        this.Monitor.Log("Stardew Mod Diagnostics 1.4.0-alpha.1 started. QuickSave forensic integration is read-only.", LogLevel.Info);
    }

    private void OnGameLaunched(object? s, GameLaunchedEventArgs e)
    {
        this.Record("GameLaunched");
        this.quickSaveForensics?.Start();
    }

    private void CommandReport(string command, string[] args)
    {
        this.WriteReport("manual-console-command");
        this.Monitor.Log("A full diagnostic report was requested.", LogLevel.Info);
    }
    private void OnSaveLoaded(object? s, SaveLoadedEventArgs e) => this.Record("SaveLoaded");
    private void OnSaving(object? s, SavingEventArgs e) => this.Record("Saving");
    private void OnSaved(object? s, SavedEventArgs e) { this.Record("Saved"); this.WriteReport("saved-event"); }
    private void OnReturnedToTitle(object? s, ReturnedToTitleEventArgs e) { this.Record("ReturnedToTitle"); this.WriteReport("returned-to-title"); }
    private void OnTimeChanged(object? s, TimeChangedEventArgs e) => this.Record("TimeChanged: " + e.OldTime + " -> " + e.NewTime);

    private void OnWarped(object? s, WarpedEventArgs e)
    {
        string oldName = e.OldLocation?.NameOrUniqueName ?? "none";
        string newName = e.NewLocation?.NameOrUniqueName ?? "unknown";
        this.Record("Warped: " + oldName + " -> " + newName);
        lock (this.gate) this.AddBounded(this.locationDetails, DateTime.UtcNow.ToString("O") + " | PLAYER_WARP | " + oldName + " -> " + newName);
    }

    private void OnMenuChanged(object? s, MenuChangedEventArgs e)
        => this.Record("MenuChanged: " + (e.OldMenu?.GetType().FullName ?? "none") + " -> " + (e.NewMenu?.GetType().FullName ?? "none"));

    private void OnLoadStageChanged(object? s, LoadStageChangedEventArgs e)
        => this.Record("LoadStageChanged: " + e.OldStage + " -> " + e.NewStage);

    private void OnOneSecondUpdateTicked(object? s, OneSecondUpdateTickedEventArgs e)
    {
        string location = Context.IsWorldReady ? (Game1.currentLocation?.NameOrUniqueName ?? "unknown") : "title-screen";
        string clock = Context.IsWorldReady ? Game1.timeOfDay.ToString() : "n/a";
        this.Record("Runtime heartbeat: location=" + location + "; time=" + clock + "; tick=" + e.Ticks);
        bool writeAdaptive = false;
        lock (this.gate)
        {
            if (this.pendingAdaptiveReport && DateTime.UtcNow - this.lastAdaptiveReportUtc >= TimeSpan.FromSeconds(60))
            {
                this.pendingAdaptiveReport = false;
                this.lastAdaptiveReportUtc = DateTime.UtcNow;
                writeAdaptive = true;
            }
        }
        if (writeAdaptive)
            this.WriteReport("adaptive-suspicious-change");
        this.quickSaveForensics?.OnOneSecondUpdateTicked();
    }

    private void OnUpdateTicked(object? s, UpdateTickedEventArgs e)
    {
        if (e.IsMultipleOf(600))
            this.Record("Update checkpoint: tick=" + e.Ticks + "; worldReady=" + Context.IsWorldReady);
    }

    private void OnAssetRequested(object? s, AssetRequestedEventArgs e)
    {
        string name = e.Name.ToString();
        lock (this.gate)
        {
            this.assetRequests[name] = this.assetRequests.TryGetValue(name, out long count) ? count + 1 : 1;
            if (!this.assetPending.TryGetValue(name, out Queue<long>? starts))
            {
                starts = new Queue<long>();
                this.assetPending[name] = starts;
            }
            starts.Enqueue(Stopwatch.GetTimestamp());
            // Bound repeated requests for the same asset; oldest unmatched entries are discarded.
            while (starts.Count > 8) starts.Dequeue();
            this.Increment("AssetRequested");
            if (this.assetDetails.Count < MaxAssetDetails)
                this.assetDetails.Add(DateTime.UtcNow.ToString("O") + " | REQUEST | " + name);
        }
    }

    private void OnAssetReady(object? s, AssetReadyEventArgs e)
    {
        string name = e.Name.ToString();
        long now = Stopwatch.GetTimestamp();
        string duration = "unknown";
        lock (this.gate)
        {
            this.assetReady[name] = this.assetReady.TryGetValue(name, out long count) ? count + 1 : 1;
            this.Increment("AssetReady");
            if (this.assetPending.TryGetValue(name, out Queue<long>? starts) && starts.Count > 0)
            {
                long started = starts.Dequeue();
                double ms = (now - started) * 1000d / Stopwatch.Frequency;
                duration = ms.ToString("F2") + "ms";
                if (starts.Count == 0) this.assetPending.Remove(name);
                if (ms >= 100) this.Increment("AssetReadyOver100ms");
            }
            else
            {
                this.Increment("AssetReadyWithoutObservedRequest");
                duration = "no-matching-request-observed";
            }
            if (this.assetDetails.Count < MaxAssetDetails)
                this.assetDetails.Add(DateTime.UtcNow.ToString("O") + " | READY | " + name + " | request-to-ready=" + duration);
        }
    }

    private void OnAssetsInvalidated(object? s, AssetsInvalidatedEventArgs e)
    {
        foreach (var name in e.Names) this.Record("AssetInvalidated: " + name);
    }

    private void OnLocationListChanged(object? s, LocationListChangedEventArgs e)
    {
        foreach (var location in e.Added)
        {
            string name = location?.NameOrUniqueName ?? "unknown";
            this.Record("LocationAdded: " + name);
            lock (this.gate) this.AddBounded(this.locationDetails, DateTime.UtcNow.ToString("O") + " | LOCATION_ADDED | " + name);
        }
        foreach (var location in e.Removed)
        {
            string name = location?.NameOrUniqueName ?? "unknown";
            this.Record("LocationRemoved: " + name);
            lock (this.gate) this.AddBounded(this.locationDetails, DateTime.UtcNow.ToString("O") + " | LOCATION_REMOVED | " + name);
        }
    }

    private void OnNpcListChanged(object? s, NpcListChangedEventArgs e)
        => this.RecordWorldChange("NPC", e.Location?.NameOrUniqueName, e.Added, e.Removed, e.IsCurrentLocation);
    private void OnObjectListChanged(object? s, ObjectListChangedEventArgs e)
        => this.RecordWorldChange("OBJECT", e.Location?.NameOrUniqueName, e.Added, e.Removed, e.IsCurrentLocation);
    private void OnBuildingListChanged(object? s, BuildingListChangedEventArgs e)
        => this.RecordWorldChange("BUILDING", e.Location?.NameOrUniqueName, e.Added, e.Removed, e.IsCurrentLocation);
    private void OnTerrainFeatureListChanged(object? s, TerrainFeatureListChangedEventArgs e)
        => this.RecordWorldChange("TERRAIN_FEATURE", e.Location?.NameOrUniqueName, e.Added, e.Removed, e.IsCurrentLocation);
    private void OnDebrisListChanged(object? s, DebrisListChangedEventArgs e)
        => this.RecordWorldChange("DEBRIS", e.Location?.NameOrUniqueName, e.Added, e.Removed, e.IsCurrentLocation);
    private void OnFurnitureListChanged(object? s, FurnitureListChangedEventArgs e)
        => this.RecordWorldChange("FURNITURE", e.Location?.NameOrUniqueName, e.Added, e.Removed, e.IsCurrentLocation);
    private void OnLargeTerrainFeatureListChanged(object? s, LargeTerrainFeatureListChangedEventArgs e)
        => this.RecordWorldChange("LARGE_TERRAIN_FEATURE", e.Location?.NameOrUniqueName, e.Added, e.Removed, e.IsCurrentLocation);

    private void OnChestInventoryChanged(object? s, ChestInventoryChangedEventArgs e)
    {
        int added = SafeCount(e.Added), removed = SafeCount(e.Removed), changed = SafeCount(e.QuantityChanged);
        string location = e.Location?.NameOrUniqueName ?? "unknown";
        string tile = ReadMember(e.Chest, "TileLocation") ?? ReadMember(e.Chest, "Tile") ?? "unknown";
        string message = "ChestInventoryChanged: location=" + location + "; tile=" + tile
            + "; added=" + added + "; removed=" + removed + "; quantityChanged=" + changed;
        this.Record(message);
        lock (this.gate)
        {
            this.AddBounded(this.worldChangeDetails, DateTime.UtcNow.ToString("O") + " | CHEST_INVENTORY_DELTA | " + message
                + " | ADDED [" + string.Join("; ", DescribeItems(e.Added, 12)) + "]"
                + " | REMOVED [" + string.Join("; ", DescribeItems(e.Removed, 12)) + "]"
                + " | QUANTITY_CHANGED [" + string.Join("; ", DescribeItems(e.QuantityChanged, 12)) + "]");
        }
        if (added >= 0 && removed >= 0 && changed >= 0 && added + removed + changed >= 8)
            this.MarkAdaptiveSuspicion("large chest inventory change in " + location + " tile=" + tile
                + " added=" + added + " removed=" + removed + " quantityChanged=" + changed);
    }

    private void OnInventoryChanged(object? s, InventoryChangedEventArgs e)
    {
        int added = SafeCount(e.Added), removed = SafeCount(e.Removed), changed = SafeCount(e.QuantityChanged);
        this.Record("InventoryChanged: added=" + added + "; removed=" + removed + "; quantityChanged=" + changed);
        lock (this.gate)
        {
            this.AddBounded(this.worldChangeDetails, DateTime.UtcNow.ToString("O") + " | INVENTORY_DELTA | added=" + DescribeItems(e.Added, 12) + " | removed=" + DescribeItems(e.Removed, 12) + " | quantityChanged=" + DescribeItems(e.QuantityChanged, 12));
        }
        if (removed >= 8)
            this.MarkAdaptiveSuspicion("large inventory removal count=" + removed);
    }

    private void OnModMessageReceived(object? s, ModMessageReceivedEventArgs e)
        => this.Record("ModMessageReceived: from=" + e.FromModID + "; type=" + e.Type);

    private void RecordWorldChange(string kind, string? location, IEnumerable addedItems, IEnumerable removedItems, bool current)
    {
        List<string> addedDetails = DescribeItems(addedItems, 20);
        List<string> removedDetails = DescribeItems(removedItems, 20);
        int added = SafeCount(addedItems), removed = SafeCount(removedItems);
        int total = added < 0 || removed < 0 ? -1 : added + removed;
        string message = kind + " changed in " + (location ?? "unknown") + ": added=" + added + "; removed=" + removed + "; current=" + current;
        this.Record(message);
        lock (this.gate)
            this.AddBounded(this.worldChangeDetails, DateTime.UtcNow.ToString("O") + " | " + message + " | ADDED [" + string.Join("; ", addedDetails) + "] | REMOVED [" + string.Join("; ", removedDetails) + "]");

        // Conservative thresholds flag unusual bursts for a richer report.
        // They are indicators only; large mod-driven spawns can be legitimate.
        bool suspicious = (kind == "OBJECT" && total >= 8)
            || (kind == "NPC" && total >= 6)
            || (kind == "BUILDING" && total >= 3)
            || (kind == "TERRAIN_FEATURE" && total >= 12)
            || (kind == "DEBRIS" && total >= 20)
            || (kind == "FURNITURE" && total >= 8)
            || (kind == "LARGE_TERRAIN_FEATURE" && total >= 8);
        if (suspicious)
            this.MarkAdaptiveSuspicion(kind + " burst in " + (location ?? "unknown") + " added=" + added + " removed=" + removed);
    }

    private static int SafeCount(IEnumerable items)
    {
        try
        {
            if (items is ICollection collection) return collection.Count;
            int count = 0;
            foreach (object? ignored in items) count++;
            return count;
        }
        catch { return -1; }
    }

    private static List<string> DescribeItems(IEnumerable items, int limit)
    {
        List<string> result = new();
        try
        {
            foreach (object? item in items)
            {
                if (result.Count >= limit) break;
                if (item == null) { result.Add("null"); continue; }
                object? value = item;
                object? key = GetMember(item, "Key");
                object? candidate = GetMember(item, "Value");
                string quantityChange = "";
                object? changedItem = GetMember(item, "Item");
                string? oldSize = ReadMember(item, "OldSize");
                string? newSize = ReadMember(item, "NewSize");
                if (changedItem != null && oldSize != null && newSize != null)
                {
                    value = changedItem;
                    quantityChange = " quantity=" + oldSize + "->" + newSize;
                }
                else if (key != null && candidate != null) value = candidate;
                string type = value?.GetType().Name ?? "null";
                string name = ReadMember(value, "Name") ?? ReadMember(value, "DisplayName") ?? ReadMember(value, "NameOrUniqueName") ?? "";
                string id = ReadMember(value, "QualifiedItemId") ?? ReadMember(value, "ParentSheetIndex") ?? ReadMember(value, "Id") ?? "";
                string tile = ReadMember(value, "TileLocation") ?? (key == null ? "" : Convert.ToString(key, System.Globalization.CultureInfo.InvariantCulture) ?? "");
                string stack = ReadMember(value, "Stack") ?? "";
                string quality = ReadMember(value, "Quality") ?? "";
                result.Add(type + (name.Length > 0 ? " name=" + CleanValue(name) : "")
                    + (id.Length > 0 ? " id=" + CleanValue(id) : "")
                    + (tile.Length > 0 ? " tile/key=" + CleanValue(tile) : "")
                    + (stack.Length > 0 ? " stack=" + stack : "")
                    + (quality.Length > 0 ? " quality=" + quality : "")
                    + quantityChange);
            }
        }
        catch (Exception ex) { result.Add("[detail-read-failed " + ex.GetType().Name + "]"); }
        return result;
    }

    private static object? GetMember(object? target, string name)
    {
        if (target == null) return null;
        try
        {
            Type type = target.GetType();
            PropertyInfo? property = type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
            if (property != null && property.GetIndexParameters().Length == 0) return property.GetValue(target);
            FieldInfo? field = type.GetField(name, BindingFlags.Instance | BindingFlags.Public);
            return field?.GetValue(target);
        }
        catch { return null; }
    }

    private static string? ReadMember(object? target, string name)
    {
        object? value = GetMember(target, name);
        if (value == null) return null;
        try { return Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture); }
        catch { return null; }
    }

    private static string CleanValue(string value)
        => value.Replace("\r", " ").Replace("\n", " ").Replace("|", "/");

    private void MarkAdaptiveSuspicion(string detail)
    {
        this.Record("ADAPTIVE_SUSPICION: " + detail);
        lock (this.gate)
            this.pendingAdaptiveReport = true;
    }

    private void Increment(string key)
        => this.counters[key] = this.counters.TryGetValue(key, out long count) ? count + 1 : 1;

    private void Record(string item)
    {
        lock (this.gate)
        {
            string counterKey = item;
            int separator = item.IndexOf(':');
            if (separator <= 0) separator = item.IndexOf(' ');
            if (separator > 0) counterKey = item.Substring(0, separator);
            this.Increment(counterKey);
            if (this.timeline.Count >= MaxTimelineEntries)
                this.timeline.RemoveAt(0);
            this.timeline.Add(DateTime.UtcNow.ToString("O") + " | " + item);
        }
    }

    private void AddBounded(List<string> list, string item)
    {
        if (list.Count >= MaxTimelineEntries)
            list.RemoveAt(0);
        list.Add(item);
    }

    private void OnProcessExit(object? s, EventArgs e) => this.WriteReport("process-exit");

    private void WriteReport(string reason)
    {
        StringBuilder b = new();
        Dictionary<string, long> counterSnapshot;
        List<string> timelineSnapshot, assetSnapshot, locationSnapshot, worldSnapshot;
        Dictionary<string, long> requestSnapshot, readySnapshot;
        int pendingRequestCount;
        lock (this.gate)
        {
            counterSnapshot = new Dictionary<string, long>(this.counters, StringComparer.OrdinalIgnoreCase);
            timelineSnapshot = new List<string>(this.timeline);
            assetSnapshot = new List<string>(this.assetDetails);
            locationSnapshot = new List<string>(this.locationDetails);
            worldSnapshot = new List<string>(this.worldChangeDetails);
            requestSnapshot = new Dictionary<string, long>(this.assetRequests, StringComparer.OrdinalIgnoreCase);
            readySnapshot = new Dictionary<string, long>(this.assetReady, StringComparer.OrdinalIgnoreCase);
            pendingRequestCount = this.assetPending.Sum(p => p.Value.Count);
        }

        try
        {
            b.AppendLine("STARDEW MOD DIAGNOSTICS 1.4.0 — QUICKSAVE FORENSICS");
            b.AppendLine("Collection mode: balanced/adaptive SMAPI capture plus QuickSave API lifecycle, internal logs, config, generation metadata, storage inventory, FTM sidecar manifest and dungeon DTO evidence.");
            b.AppendLine("Adaptive thresholds are heuristics, not proof of a mod fault; legitimate mass spawns may trigger them.");
            b.AppendLine("Report trigger: " + reason);
            b.AppendLine("Started UTC: " + this.startedUtc.ToString("O"));
            b.AppendLine("Generated UTC: " + DateTime.UtcNow.ToString("O"));
            b.AppendLine("Game assembly: " + (typeof(Game1).Assembly.GetName().Version?.ToString() ?? "unknown"));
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
            b.AppendLine(this.quickSaveForensics?.CaptureSection() ?? "QuickSave forensic collector unavailable.");
            b.AppendLine();
            b.AppendLine("=== EVENT COUNTS ===");
            foreach (var item in counterSnapshot.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
                b.AppendLine(item.Key + " = " + item.Value);

            b.AppendLine();
            b.AppendLine("=== ASSET REQUEST / READY COUNTS ===");
            b.AppendLine("Unique requested asset names: " + requestSnapshot.Count);
            b.AppendLine("Unique ready asset names: " + readySnapshot.Count);
            foreach (var item in requestSnapshot.OrderByDescending(p => p.Value).Take(250))
                b.AppendLine("REQUESTS | " + item.Value + " | " + item.Key);
            foreach (var item in readySnapshot.OrderByDescending(p => p.Value).Take(250))
                b.AppendLine("READY | " + item.Value + " | " + item.Key);

            b.AppendLine();
            b.AppendLine("=== ASSET PIPELINE DETAILS (bounded) ===");
            b.AppendLine("Unmatched outstanding request queues: " + pendingRequestCount);
            foreach (string line in assetSnapshot) b.AppendLine(line);
            b.AppendLine();
            b.AppendLine("=== LOCATION LOAD / TRANSITION DETAILS ===");
            foreach (string line in locationSnapshot) b.AppendLine(line);
            b.AppendLine();
            b.AppendLine("=== WORLD CONTENT CHANGES ===");
            foreach (string line in worldSnapshot) b.AppendLine(line);
            b.AppendLine();
            b.AppendLine("=== LOCATION STATE SNAPSHOTS (bounded, read-only) ===");
            b.AppendLine("Captures loaded/current location state at load and warp; background sample every 30 seconds; larger world-change bursts trigger an extra snapshot. Snapshot storage is bounded by count and character budget.");
            if (this.locationRecorder != null)
                foreach (string line in this.locationRecorder.GetSnapshot()) b.AppendLine(line);
            b.AppendLine();
            b.AppendLine("=== EVENT TIMELINE (bounded) ===");
            foreach (string line in timelineSnapshot) b.AppendLine(line);

            b.AppendLine();
            b.AppendLine("=== SMAPI LOG: WARNINGS / ERRORS / EXCEPTIONS / MOD REFERENCES ===");
            string logPath = Path.Combine(Constants.LogDir, "SMAPI-latest.txt");
            b.AppendLine("Log path: " + logPath);
            if (File.Exists(logPath))
            {
                try
                {
                int count = 0;
                foreach (string line in File.ReadLines(logPath))
                {
                    if (line.Contains("ERROR", StringComparison.OrdinalIgnoreCase)
                        || line.Contains("WARN", StringComparison.OrdinalIgnoreCase)
                        || line.Contains("Exception", StringComparison.OrdinalIgnoreCase)
                        || line.Contains("Content Patcher", StringComparison.OrdinalIgnoreCase)
                        || line.Contains("Farm Type Manager", StringComparison.OrdinalIgnoreCase)
                        || line.Contains("Stardew Valley Expanded", StringComparison.OrdinalIgnoreCase)
                        || line.Contains("Grandpa", StringComparison.OrdinalIgnoreCase))
                    {
                        b.AppendLine(line);
                        if (++count >= MaxLogLines) { b.AppendLine("[truncated at " + MaxLogLines + " matching lines]"); break; }
                    }
                }
                }
                catch (Exception ex) { b.AppendLine("SMAPI log read failed; report generation continued: " + ex.GetType().Name + ": " + ex.Message); }
            }
            else b.AppendLine("SMAPI-latest.txt unavailable to this mod.");

            b.AppendLine();
            b.AppendLine("=== INTERPRETATION LIMITS ===");
            b.AppendLine("AssetRequested means requested by the content pipeline; AssetReady means the pipeline reported the asset ready. Request-to-ready timing is approximate and is not a per-mod timing measurement.");
            b.AppendLine("Warped records the transition after it happened. LocationListChanged records locations added or removed. These events do not expose every internal map-generation step.");
            b.AppendLine("World change events report counts of observed NPC/object/building/terrain/debris/furniture changes, not a complete world snapshot.");
            b.AppendLine("ModMessageReceived records SMAPI mod messages only. It does not expose private method calls, arbitrary API calls, Harmony patches, or every interaction between mods.");
            b.AppendLine("No Harmony patches, game-state edits, save writes, or changes to other mods are performed by this diagnostic mod.");
            b.AppendLine("Timing and event capture are bounded to reduce overhead; detailed lists may be capped.");

            string name = "StardewModDiagnostics_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".txt";
            string[] dirs = { "/storage/emulated/0/Download", "/sdcard/Download", Path.Combine(this.Helper.DirectoryPath, "Reports") };
            string? saved = null;
            foreach (string dir in dirs)
            {
                try
                {
                    Directory.CreateDirectory(dir);
                    string path = Path.Combine(dir, name);
                    File.WriteAllText(path, b.ToString(), new UTF8Encoding(false));
                    saved = path;
                    break;
                }
                catch (Exception ex) { this.Monitor.Log("Report destination unavailable (" + dir + "): " + ex.Message, LogLevel.Trace); }
            }

            if (saved != null) this.Monitor.Log("Diagnostic report written: " + saved, LogLevel.Info);
            else this.Monitor.Log("Could not write report to Downloads or mod Reports folder.", LogLevel.Error);
        }
        catch (Exception ex) { this.Monitor.Log("Diagnostic report generation failed: " + ex, LogLevel.Error); }
    }
}
