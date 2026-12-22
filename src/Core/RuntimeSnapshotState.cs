using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Locations;

namespace QuickSave.Core;

/// <summary>
/// State deliberately not represented by the vanilla SaveGame/Farmer XML but required
/// to restore a manual save made during the day. The values are stored in QuickSave.meta,
/// whose SHA-256 is covered by the generation READY marker.
/// </summary>
internal sealed class RuntimeSnapshotState
{
    public int TimeOfDay { get; private set; }
    public string LocationName { get; private set; } = string.Empty;
    public float PlayerX { get; private set; }
    public float PlayerY { get; private set; }
    public int FacingDirection { get; private set; }

    public static bool TryRead(Dictionary<string, string>? meta, out RuntimeSnapshotState? state, out bool legacy, out string error)
    {
        state = null;
        legacy = false;
        error = string.Empty;
        if (meta == null || !meta.TryGetValue("runtimeStateVersion", out string? version) || string.IsNullOrEmpty(version))
        {
            legacy = true;
            return false;
        }

        if (version != "1" ||
            !int.TryParse(KeyValueFile.Get(meta, "timeOfDay"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int time) || time < 600 || time > 2600 ||
            string.IsNullOrWhiteSpace(KeyValueFile.Get(meta, "locationName")) ||
            !float.TryParse(KeyValueFile.Get(meta, "playerX"), NumberStyles.Float, CultureInfo.InvariantCulture, out float x) || float.IsNaN(x) || float.IsInfinity(x) ||
            !float.TryParse(KeyValueFile.Get(meta, "playerY"), NumberStyles.Float, CultureInfo.InvariantCulture, out float y) || float.IsNaN(y) || float.IsInfinity(y) ||
            !int.TryParse(KeyValueFile.Get(meta, "facingDirection"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int facing) || facing < 0 || facing > 3)
        {
            error = "runtime snapshot metadata is invalid";
            return false;
        }

        state = new RuntimeSnapshotState
        {
            TimeOfDay = time,
            LocationName = KeyValueFile.Get(meta, "locationName"),
            PlayerX = x,
            PlayerY = y,
            FacingDirection = facing,
        };
        return true;
    }

    /// <summary>Apply after vanilla SaveGame.Load has completed its bed/home placement.</summary>
    public bool Restore(out string error)
    {
        error = string.Empty;
        try
        {
            Farmer player = Game1.player ?? throw new InvalidOperationException("loaded farmer is unavailable");
            // Generated dungeon locations live in static caches and may also remain in
            // Game1's name lookup cache from the world being replaced. Resolve them through
            // their owning factories after QuickLoad clears the stale dungeon registries.
            GameLocation? location;
            if (MineShaft.IsGeneratedLevel(this.LocationName))
                location = MineShaft.GetMine(this.LocationName);
            else if (VolcanoDungeon.IsGeneratedLevel(this.LocationName))
                location = VolcanoDungeon.GetLevel(this.LocationName);
            else
                location = Game1.getLocationFromName(this.LocationName);

            if (location == null)
            {
                throw new InvalidOperationException("saved location is not available after load: " + this.LocationName);
            }

            // Vanilla load explicitly chooses the last bed/farmhouse. Replace that placement
            // with the location and world-pixel position captured by QuickSave.
            Game1.currentLocation = location;
            player.currentLocation = location;
            if (location.map != null && Game1.mapDisplayDevice != null)
            {
                location.map.LoadTileSheets(Game1.mapDisplayDevice);
            }
            player.Position = new Vector2(this.PlayerX, this.PlayerY);
            player.faceDirection(this.FacingDirection);
            Game1.timeOfDay = this.TimeOfDay;

            // Never report a successful runtime restore without checking the values back.
            if (Game1.timeOfDay != this.TimeOfDay)
            {
                throw new InvalidOperationException("game clock did not retain the saved time");
            }
            if (!string.Equals(Game1.currentLocation?.NameOrUniqueName, this.LocationName, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("game did not retain the saved location");
            }
            if (Math.Abs(player.Position.X - this.PlayerX) > 0.01f || Math.Abs(player.Position.Y - this.PlayerY) > 0.01f)
            {
                throw new InvalidOperationException("player position did not match the saved coordinates");
            }
            if (player.FacingDirection != this.FacingDirection)
            {
                throw new InvalidOperationException("player facing direction did not match the snapshot");
            }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.GetType().Name + ": " + ex.Message;
            return false;
        }
    }

    public string Describe()
    {
        return "time=" + this.TimeOfDay.ToString(CultureInfo.InvariantCulture) +
               ", location='" + this.LocationName + "'" +
               ", position=(" + this.PlayerX.ToString("0.##", CultureInfo.InvariantCulture) + "," + this.PlayerY.ToString("0.##", CultureInfo.InvariantCulture) + ")" +
               ", facing=" + this.FacingDirection.ToString(CultureInfo.InvariantCulture);
    }
}
