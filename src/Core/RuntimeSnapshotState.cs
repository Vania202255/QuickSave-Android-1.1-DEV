using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Xna.Framework;
using StardewValley;

namespace QuickSave.Core;
internal sealed class RuntimeSnapshotState
{
    public int TimeOfDay { get; private set; }
    public string LocationName { get; private set; } = string.Empty;
    public float PlayerX { get; private set; }
    public float PlayerY { get; private set; }
    public int FacingDirection { get; private set; }
    public bool DynamicStateComplete { get; private set; } = true;
    public string DynamicStateError { get; private set; } = string.Empty;
    private List<DynamicLocationSummary> DynamicLocations { get; set; } = new List<DynamicLocationSummary>();
    private bool DynamicStateLegacy { get; set; }

    public static bool TryRead(Dictionary<string, string>? meta, out RuntimeSnapshotState? state, out bool legacy, out string error)
    {
        state = null; legacy = false; error = string.Empty;
        if (meta == null || !meta.TryGetValue("runtimeStateVersion", out string? version) || string.IsNullOrEmpty(version))
        { legacy = true; return false; }
        if (version != "1" ||
            !int.TryParse(KeyValueFile.Get(meta, "timeOfDay"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int time) || time < 600 || time > 2600 ||
            string.IsNullOrWhiteSpace(KeyValueFile.Get(meta, "locationName")) ||
            !float.TryParse(KeyValueFile.Get(meta, "playerX"), NumberStyles.Float, CultureInfo.InvariantCulture, out float x) || float.IsNaN(x) || float.IsInfinity(x) ||
            !float.TryParse(KeyValueFile.Get(meta, "playerY"), NumberStyles.Float, CultureInfo.InvariantCulture, out float y) || float.IsNaN(y) || float.IsInfinity(y) ||
            !int.TryParse(KeyValueFile.Get(meta, "facingDirection"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int facing) || facing < 0 || facing > 3)
        { error = "runtime snapshot metadata is invalid"; return false; }

        var dynamicLocations = new List<DynamicLocationSummary>();
        string dynamicVersion = KeyValueFile.Get(meta, "dynamicStateVersion");
        bool dynamicLegacy = string.IsNullOrEmpty(dynamicVersion);
        if (!dynamicLegacy)
        {
            if (dynamicVersion != "1" || !int.TryParse(KeyValueFile.Get(meta, "dynamicLocationCount"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int count) || count < 0 || count > 100)
            { error = "dynamic location snapshot metadata is invalid"; return false; }
            for (int i = 0; i < count; i++)
            {
                string p = "dynamicLocation." + i.ToString(CultureInfo.InvariantCulture) + ".";
                if (!int.TryParse(KeyValueFile.Get(meta, p + "level"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int level) ||
                    !int.TryParse(KeyValueFile.Get(meta, p + "layoutId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int layout) ||
                    !int.TryParse(KeyValueFile.Get(meta, p + "mapWidth"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int width) ||
                    !int.TryParse(KeyValueFile.Get(meta, p + "mapHeight"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int height) ||
                    !int.TryParse(KeyValueFile.Get(meta, p + "objects"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int objects) ||
                    !int.TryParse(KeyValueFile.Get(meta, p + "characters"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int characters) ||
                    !int.TryParse(KeyValueFile.Get(meta, p + "terrainFeatures"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int terrain) ||
                    !int.TryParse(KeyValueFile.Get(meta, p + "largeTerrainFeatures"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int largeTerrain) ||
                    !int.TryParse(KeyValueFile.Get(meta, p + "resourceClumps"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int clumps) ||
                    !int.TryParse(KeyValueFile.Get(meta, p + "debris"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int debris))
                { error = "dynamic location snapshot metadata is incomplete at index " + i.ToString(CultureInfo.InvariantCulture); return false; }
                string name = KeyValueFile.Get(meta, p + "name"), kind = KeyValueFile.Get(meta, p + "kind");
                if (string.IsNullOrWhiteSpace(name) || (kind != "MineShaft" && kind != "VolcanoDungeon") || width < 0 || height < 0 ||
                    objects < 0 || characters < 0 || terrain < 0 || largeTerrain < 0 || clumps < 0 || debris < 0)
                { error = "dynamic location snapshot metadata is invalid at index " + i.ToString(CultureInfo.InvariantCulture); return false; }
                dynamicLocations.Add(new DynamicLocationSummary { Name = name, Kind = kind, MapPath = KeyValueFile.Get(meta, p + "mapPath"),
                    Level = level, LayoutId = layout, MapWidth = width, MapHeight = height, ObjectCount = objects, CharacterCount = characters,
                    TerrainFeatureCount = terrain, LargeTerrainFeatureCount = largeTerrain, ResourceClumpCount = clumps, DebrisCount = debris });
            }
        }
        state = new RuntimeSnapshotState { TimeOfDay = time, LocationName = KeyValueFile.Get(meta, "locationName"), PlayerX = x,
            PlayerY = y, FacingDirection = facing, DynamicLocations = dynamicLocations, DynamicStateLegacy = dynamicLegacy };
        return true;
    }

    public bool Restore(out string error)
    {
        error = string.Empty; this.DynamicStateComplete = true; this.DynamicStateError = string.Empty;
        try
        {
            Farmer player = Game1.player ?? throw new InvalidOperationException("loaded farmer is unavailable");
            if (this.DynamicStateLegacy && DynamicLocationDiagnostics.IsDynamicName(this.LocationName))
            { this.DynamicStateComplete = false; this.DynamicStateError = "This generation predates dynamic-floor snapshots; the active generated floor cannot be verified."; }
            else if (!this.DynamicStateLegacy)
            {
                if (!DynamicLocationDiagnostics.TryRebindActiveCaches(this.DynamicLocations, out int reboundCount, out string rebindError))
                {
                    this.DynamicStateComplete = false;
                    this.DynamicStateError = rebindError;
                    ModLog.Warn("Generated-floor cache rebind was incomplete: " + rebindError);
                }
                else if (reboundCount > 0)
                {
                    ModLog.Info("Resolved " + reboundCount.ToString(CultureInfo.InvariantCulture) + " generated floor cache entr(y/ies) to deserialized snapshot instances.");
                }

                foreach (DynamicLocationSummary expected in this.DynamicLocations)
                {
                    GameLocation? active = DynamicLocationDiagnostics.FindActive(expected.Name);
                    if (active == null)
                    {
                        this.DynamicStateComplete = false;
                        if (this.DynamicStateError.Length == 0)
                            this.DynamicStateError = "Generated location was not rebound into the game's active cache: " + expected.Name;
                        continue;
                    }

                    DynamicLocationSummary actual = DynamicLocationDiagnostics.Capture(active);
                    if (!expected.MatchesRuntimeState(actual))
                    {
                        this.DynamicStateComplete = false;
                        if (this.DynamicStateError.Length == 0)
                            this.DynamicStateError = "Generated location state mismatch for " + expected.Name + "; saved [" + expected.Describe() + "], loaded [" + actual.Describe() + "]";
                    }
                }

                if (this.DynamicStateComplete && DynamicLocationDiagnostics.IsDynamicName(this.LocationName) &&
                    !this.DynamicLocations.Exists(location => string.Equals(location.Name, this.LocationName, StringComparison.OrdinalIgnoreCase)))
                {
                    this.DynamicStateComplete = false;
                    this.DynamicStateError = "The current generated floor is missing from the sealed snapshot: " + this.LocationName;
                }
            }

            // Never call Game1.getLocationFromName for a generated floor when its saved
            // instance is missing: GetMine/GetLevel may generate a new floor and hide data loss.
            GameLocation? location = DynamicLocationDiagnostics.IsDynamicName(this.LocationName)
                ? (DynamicLocationDiagnostics.FindActive(this.LocationName) ?? DynamicLocationDiagnostics.FindLoadedDynamic(this.LocationName))
                : Game1.getLocationFromName(this.LocationName);
            if (location == null)
                throw new InvalidOperationException(DynamicLocationDiagnostics.IsDynamicName(this.LocationName)
                    ? "saved generated floor instance is unavailable; refusing to generate a replacement: " + this.LocationName
                    : "saved location is not available after load: " + this.LocationName);
            Game1.currentLocation = location; player.currentLocation = location;
            if (location.map != null && Game1.mapDisplayDevice != null) location.map.LoadTileSheets(Game1.mapDisplayDevice);
            player.Position = new Vector2(this.PlayerX, this.PlayerY); player.faceDirection(this.FacingDirection); Game1.timeOfDay = this.TimeOfDay;
            if (Game1.timeOfDay != this.TimeOfDay) throw new InvalidOperationException("game clock did not retain the saved time");
            if (!string.Equals(Game1.currentLocation?.NameOrUniqueName, this.LocationName, StringComparison.Ordinal)) throw new InvalidOperationException("game did not retain the saved location");
            if (Math.Abs(player.Position.X - this.PlayerX) > 0.01f || Math.Abs(player.Position.Y - this.PlayerY) > 0.01f) throw new InvalidOperationException("player position did not match the snapshot");
            if (player.FacingDirection != this.FacingDirection) throw new InvalidOperationException("player facing direction did not match the snapshot");
            return true;
        }
        catch (Exception ex) { error = ex.GetType().Name + ": " + ex.Message; return false; }
    }

    public string Describe() => "time=" + this.TimeOfDay.ToString(CultureInfo.InvariantCulture) + ", location='" + this.LocationName + "'" +
        ", position=(" + this.PlayerX.ToString("0.##", CultureInfo.InvariantCulture) + ", " + this.PlayerY.ToString("0.##", CultureInfo.InvariantCulture) + ")" +
        ", facing=" + this.FacingDirection.ToString(CultureInfo.InvariantCulture);
}
