using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;

namespace StardewModDiagnostics;

/// <summary>
/// Bounded snapshots of loaded locations using read-only reflection.
/// Public state is preferred; failures are recorded, never allowed to affect gameplay.
/// </summary>
internal sealed class LocationStateRecorder
{
    private const int MaxSnapshots = 120;
    private const int MaxEntriesPerCollection = 60;
    private const int MaxLoadedLocations = 12;
    private const int MaxSnapshotChars = 14000;
    private const int MaxTotalSnapshotChars = 700000;
    private int snapshotChars;

    private readonly IModHelper helper;
    private readonly object gate = new();
    private readonly List<string> snapshots = new();
    private readonly Dictionary<string, HashSet<string>> previousSamples = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int?> previousCounts = new(StringComparer.OrdinalIgnoreCase);
    private long lastPeriodicTick = -1;

    public LocationStateRecorder(IModHelper helper) => this.helper = helper;

    public void Start()
    {
        this.helper.Events.GameLoop.SaveLoaded += this.OnSaveLoaded;
        this.helper.Events.GameLoop.ReturnedToTitle += this.OnReturnedToTitle;
        this.helper.Events.Player.Warped += this.OnWarped;
        this.helper.Events.World.LocationListChanged += this.OnLocationListChanged;
        this.helper.Events.World.ObjectListChanged += this.OnObjectListChanged;
        this.helper.Events.World.NpcListChanged += this.OnNpcListChanged;
        this.helper.Events.World.BuildingListChanged += this.OnBuildingListChanged;
        this.helper.Events.World.TerrainFeatureListChanged += this.OnTerrainChanged;
        this.helper.Events.World.ChestInventoryChanged += this.OnChestInventoryChanged;
        this.helper.Events.GameLoop.UpdateTicked += this.OnUpdateTicked;
    }

    public string[] GetSnapshot()
    {
        lock (this.gate) return this.snapshots.ToArray();
    }

    private void OnSaveLoaded(object? sender, SaveLoadedEventArgs e) => this.CaptureAll("SAVE_LOADED");
    private void OnReturnedToTitle(object? sender, ReturnedToTitleEventArgs e) => this.CaptureAll("RETURNED_TO_TITLE");
    private void OnWarped(object? sender, WarpedEventArgs e) => this.CaptureLocation(e.NewLocation, "PLAYER_WARP");
    private void OnLocationListChanged(object? sender, LocationListChangedEventArgs e)
    {
        foreach (var location in e.Added) this.CaptureLocation(location, "LOCATION_ADDED");
        foreach (var location in e.Removed) this.Add("LOCATION_REMOVED name=" + Safe(() => location?.NameOrUniqueName));
    }

    private void OnObjectListChanged(object? sender, ObjectListChangedEventArgs e)
    {
        int added = e.Added.Count(), removed = e.Removed.Count();
        this.Add("WORLD_CHANGE OBJECT location=" + Safe(() => e.Location?.NameOrUniqueName) + " added=" + added + " removed=" + removed);
        if (added + removed >= 8)
            this.CaptureLocation(e.Location, "ADAPTIVE_SUSPICIOUS_OBJECT_CHANGE added=" + added + " removed=" + removed);
    }

    private void OnNpcListChanged(object? sender, NpcListChangedEventArgs e)
    {
        int added = e.Added.Count(), removed = e.Removed.Count();
        this.Add("WORLD_CHANGE NPC location=" + Safe(() => e.Location?.NameOrUniqueName) + " added=" + added + " removed=" + removed);
        if (added + removed >= 6)
            this.CaptureLocation(e.Location, "ADAPTIVE_SUSPICIOUS_NPC_CHANGE added=" + added + " removed=" + removed);
    }

    private void OnBuildingListChanged(object? sender, BuildingListChangedEventArgs e)
    {
        int added = e.Added.Count(), removed = e.Removed.Count();
        this.Add("WORLD_CHANGE BUILDING location=" + Safe(() => e.Location?.NameOrUniqueName) + " added=" + added + " removed=" + removed);
        if (added + removed >= 3)
            this.CaptureLocation(e.Location, "ADAPTIVE_SUSPICIOUS_BUILDING_CHANGE added=" + added + " removed=" + removed);
    }

    private void OnTerrainChanged(object? sender, TerrainFeatureListChangedEventArgs e)
    {
        int added = SafeCount(e.Added), removed = SafeCount(e.Removed);
        this.Add("WORLD_CHANGE TERRAIN location=" + Safe(() => e.Location?.NameOrUniqueName) + " added=" + added + " removed=" + removed);
        if (added >= 0 && removed >= 0 && added + removed >= 12)
            this.CaptureLocation(e.Location, "ADAPTIVE_SUSPICIOUS_TERRAIN_CHANGE added=" + added + " removed=" + removed);
    }

    private void OnChestInventoryChanged(object? sender, ChestInventoryChangedEventArgs e)
    {
        int added = SafeCount(e.Added), removed = SafeCount(e.Removed), changed = SafeCount(e.QuantityChanged);
        string location = Safe(() => e.Location?.NameOrUniqueName);
        string tile = Position(e.Chest) ?? "unknown";
        this.Add("CHEST_INVENTORY_CHANGE location=" + location + " tile=" + tile
            + " added=" + added + " removed=" + removed + " quantityChanged=" + changed);
        if (added >= 0 && removed >= 0 && changed >= 0 && added + removed + changed >= 8)
            this.CaptureLocation(e.Location, "ADAPTIVE_CHEST_INVENTORY_CHANGE tile=" + tile
                + " added=" + added + " removed=" + removed + " quantityChanged=" + changed);
    }

    private static int SafeCount(IEnumerable? items)
    {
        if (items == null) return -1;
        try
        {
            if (items is ICollection collection) return collection.Count;
            int count = 0;
            foreach (object? ignored in items) count++;
            return count;
        }
        catch { return -1; }
    }

    private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        if (e.Ticks - this.lastPeriodicTick < 1800) return; // balanced background sample: every 30 seconds
        this.lastPeriodicTick = e.Ticks;
        if (Context.IsWorldReady) this.CaptureLocation(Game1.currentLocation, "PERIODIC_30S tick=" + e.Ticks);
    }

    private void CaptureAll(string reason)
    {
        try
        {
            if (!Context.IsWorldReady)
            {
                this.Add(reason + " worldReady=false");
                return;
            }

            int count = 0;
            foreach (var location in Game1.locations)
            {
                if (count++ >= MaxLoadedLocations) break;
                this.CaptureLocation(location, reason + "_LOADED_LOCATION");
            }
            this.CaptureLocation(Game1.currentLocation, reason + "_CURRENT");
        }
        catch (Exception ex) { this.Add(reason + " SNAPSHOT_FAILED " + ex.GetType().Name + ": " + ex.Message); }
    }

    private void CaptureLocation(object? location, string reason)
    {
        if (location == null) { this.Add(reason + " location=null"); return; }

        try
        {
            StringBuilder b = new();
            string name = Read(location, "NameOrUniqueName") ?? Read(location, "Name") ?? location.GetType().Name;
            b.Append(DateTime.UtcNow.ToString("O")).Append(" | LOCATION_SNAPSHOT | reason=").Append(reason)
                .Append(" | name=").Append(Clean(name))
                .Append(" | type=").Append(location.GetType().FullName);

            object? map = Get(location, "Map");
            object? layers = Get(map, "Layers");
            object? firstLayer = First(layers);
            string width = Read(firstLayer, "LayerWidth") ?? "unknown";
            string height = Read(firstLayer, "LayerHeight") ?? "unknown";
            b.Append(" | map=").Append(width).Append('x').Append(height);

            string[] collections = { "Objects", "characters", "terrainFeatures", "buildings", "resourceClumps", "largeTerrainFeatures", "furniture", "debris" };
            foreach (string collectionName in collections)
            {
                object? collection = Get(location, collectionName);
                List<string> entries = Enumerate(collection, MaxEntriesPerCollection);
                int? total = TryCount(collection);
                b.AppendLine().Append("  ").Append(collectionName).Append(" count=").Append(total?.ToString(CultureInfo.InvariantCulture) ?? "unknown")
                    .Append(" captured=").Append(entries.Count);
                foreach (string entry in entries) b.AppendLine().Append("    ").Append(entry);
                if (total.HasValue && total.Value > entries.Count) b.AppendLine().Append("    [truncated; sampled diff below is not a complete inventory]");
                this.RecordSampleDiff(name, collectionName, entries, total);
            }

            object? farmers = Get(location, "farmers");
            List<string> farmerEntries = Enumerate(farmers, 20);
            b.AppendLine().Append("  farmers captured=").Append(farmerEntries.Count);
            foreach (string entry in farmerEntries) b.AppendLine().Append("    ").Append(entry);

            this.Add(b.ToString());
        }
        catch (Exception ex)
        {
            this.Add(DateTime.UtcNow.ToString("O") + " | LOCATION_SNAPSHOT_FAILED | reason=" + reason + " | " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private void RecordSampleDiff(string location, string collection, List<string> entries, int? total)
    {
        string key = location + "|" + collection;
        HashSet<string> current = new(entries, StringComparer.Ordinal);
        lock (this.gate)
        {
            if (this.previousSamples.TryGetValue(key, out HashSet<string>? previous))
            {
                List<string> added = current.Except(previous, StringComparer.Ordinal).Take(12).ToList();
                List<string> removed = previous.Except(current, StringComparer.Ordinal).Take(12).ToList();
                int? oldCount = this.previousCounts.TryGetValue(key, out int? value) ? value : null;
                int? newCount = total;
                if (added.Count > 0 || removed.Count > 0 || (oldCount.HasValue && newCount.HasValue && oldCount.Value != newCount.Value))
                {
                    StringBuilder diff = new();
                    diff.Append(DateTime.UtcNow.ToString("O")).Append(" | SAMPLED_WORLD_DIFF | location=").Append(Clean(location))
                        .Append(" | collection=").Append(collection)
                        .Append(" | totalCount=").Append(oldCount?.ToString(CultureInfo.InvariantCulture) ?? "unknown").Append("->").Append(newCount?.ToString(CultureInfo.InvariantCulture) ?? "unknown")
                        .Append(" | sampleAdded=").Append(added.Count)
                        .Append(" | sampleRemoved=").Append(removed.Count)
                        .Append(" | coverage=").Append(!total.HasValue ? "UNKNOWN" : total.Value > entries.Count ? "PARTIAL" : "COMPLETE");
                    foreach (string item in added) diff.AppendLine().Append("  + ").Append(item);
                    foreach (string item in removed) diff.AppendLine().Append("  - ").Append(item);
                    this.Add(diff.ToString());
                }
            }
            this.previousSamples[key] = current;
            this.previousCounts[key] = total;
            while (this.previousSamples.Count > MaxLoadedLocations * 8)
            {
                string oldest = this.previousSamples.Keys.First();
                this.previousSamples.Remove(oldest);
                this.previousCounts.Remove(oldest);
            }
        }
    }

    private static List<string> Enumerate(object? collection, int limit, int depth = 0)
    {
        List<string> result = new();
        if (collection is not IEnumerable enumerable) return result;
        try
        {
            foreach (object? item in enumerable)
            {
                if (result.Count >= limit) break;
                object? value = item;
                object? key = null;
                if (item != null)
                {
                    Type t = item.GetType();
                    key = Get(item, "Key");
                    object? candidate = Get(item, "Value");
                    if (key != null && candidate != null) value = candidate;
                }
                string kind = value?.GetType().Name ?? "null";
                string name = Read(value, "Name") ?? Read(value, "DisplayName") ?? Read(value, "NameOrUniqueName")
                    ?? Read(value, "BuildingType") ?? Read(value, "TreeType") ?? "";
                string pos = Position(value) ?? Position(key) ?? "";
                string id = Read(value, "QualifiedItemId") ?? Read(value, "ParentSheetIndex") ?? Read(value, "Id") ?? "";
                string stack = Read(value, "Stack") ?? "";
                string keyText = key == null ? "" : " key=" + Clean(Convert.ToString(key, CultureInfo.InvariantCulture) ?? "");
                StringBuilder detail = new();
                detail.Append(kind).Append(name.Length > 0 ? " name=" + Clean(name) : "")
                    .Append(id.Length > 0 ? " id=" + Clean(id) : "")
                    .Append(pos).Append(stack.Length > 0 ? " stack=" + stack : "").Append(keyText);
                string[] stateFields = { "Quality", "BigCraftable", "MinutesUntilReady", "ReadyForHarvest", "GrowthStage", "DaysUntilMature", "FruitCount", "Health", "Owner", "IsWatered", "IsOn" };
                foreach (string field in stateFields)
                {
                    string? state = Read(value, field);
                    if (!string.IsNullOrEmpty(state)) detail.Append(" ").Append(field).Append("=").Append(Clean(state));
                }
                int? modDataCount = TryCount(Get(value, "modData"));
                if (modDataCount.HasValue && modDataCount.Value > 0) detail.Append(" modDataEntries=").Append(modDataCount.Value);
                object? contents = Get(value, "Items") ?? Get(value, "items");
                if (depth == 0 && contents is IEnumerable childItems)
                {
                    List<string> contained = Enumerate(childItems, 10, 1);
                    detail.Append(" contents=").Append(TryCount(contents)?.ToString(CultureInfo.InvariantCulture) ?? "unknown")
                        .Append(" [").Append(string.Join("; ", contained)).Append("]");
                    if (TryCount(contents) is int contentCount && contentCount > contained.Count) detail.Append(" [contents truncated]");
                }
                result.Add(detail.ToString());
            }
        }
        catch (Exception ex) { result.Add("[enumeration failed: " + ex.GetType().Name + ": " + Clean(ex.Message) + "]"); }
        return result;
    }

    private static string? Position(object? value)
    {
        object? tile = Get(value, "TileLocation") ?? Get(value, "Tile");
        if (tile != null)
        {
            string x = Read(tile, "X") ?? Read(tile, "x") ?? "";
            string y = Read(tile, "Y") ?? Read(tile, "y") ?? "";
            if (x.Length > 0 && y.Length > 0) return " tile=(" + x + "," + y + ")";
        }

        object? pos = Get(value, "Position");
        if (pos != null)
        {
            string x = Read(pos, "X") ?? "";
            string y = Read(pos, "Y") ?? "";
            if (float.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out float px)
                && float.TryParse(y, NumberStyles.Float, CultureInfo.InvariantCulture, out float py))
                return " pixel=(" + px.ToString("F0", CultureInfo.InvariantCulture) + "," + py.ToString("F0", CultureInfo.InvariantCulture)
                    + ") tile=(" + Math.Floor(px / 64d).ToString(CultureInfo.InvariantCulture) + "," + Math.Floor(py / 64d).ToString(CultureInfo.InvariantCulture) + ")";
        }
        return null;
    }

    private static object? First(object? value)
    {
        if (value is IEnumerable enumerable)
            foreach (object? item in enumerable) return item;
        return null;
    }

    private static int? TryCount(object? value)
    {
        if (value == null) return 0;
        object? count = Get(value, "Count");
        return count == null ? null : int.TryParse(Convert.ToString(count, CultureInfo.InvariantCulture), out int parsed) ? parsed : null;
    }

    private static object? Get(object? target, string name)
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

    private static string? Read(object? target, string name)
    {
        object? value = Get(target, name);
        if (value == null) return null;
        try { return Convert.ToString(value, CultureInfo.InvariantCulture); }
        catch { return null; }
    }

    private static string Safe(Func<string?> read)
    {
        try { return Clean(read() ?? "unknown"); }
        catch { return "unknown"; }
    }

    private static string Clean(string value)
        => value.Replace("\r", " ").Replace("\n", " ").Replace("|", "/");

    private void Add(string value)
    {
        lock (this.gate)
        {
            if (value.Length > MaxSnapshotChars)
                value = value.Substring(0, MaxSnapshotChars) + Environment.NewLine + "  [snapshot truncated by character limit]";
            while (this.snapshots.Count > 0 && (this.snapshots.Count >= MaxSnapshots || this.snapshotChars + value.Length > MaxTotalSnapshotChars))
            {
                this.snapshotChars -= this.snapshots[0].Length;
                this.snapshots.RemoveAt(0);
            }
            if (value.Length <= MaxTotalSnapshotChars)
            {
                this.snapshots.Add(value);
                this.snapshotChars += value.Length;
            }
        }
    }
}
