using System;
using System.IO;
using System.Linq;
using System.Reflection;
using StardewValley;
using QuickSave.WorldSave;
using xTile;

namespace QuickSave.WorldSave.StardewAdapter;

/// <summary>
/// Transactional map-only overlay primitive. It deliberately does not claim that the
/// complete floor can be restored; entities, NetFields, CLR and RNG still need a caller.
/// </summary>
public static class StardewWorldFloorMapRestoreAdapter
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;

    public static WorldFloorMapRestoreTransaction BeginMapOverlay(GameLocation location, WorldFloorSnapshot snapshot, string? expectedRuntimeManifestFingerprint = null)
    {
        if (location == null) throw new ArgumentNullException(nameof(location));
        if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
        snapshot.Validate();
        if (!string.IsNullOrWhiteSpace(expectedRuntimeManifestFingerprint)
            && !string.Equals(snapshot.RuntimeManifestFingerprint, expectedRuntimeManifestFingerprint, StringComparison.Ordinal))
            throw new InvalidDataException("Map overlay runtime mod/content manifest does not match the captured floor.");
        if (snapshot.MapPayload.Length == 0 || snapshot.AssetManifestPayload.Length == 0)
            throw new InvalidDataException("Map-only overlay requires a captured xTile payload and asset manifest; it does not assert full floor completeness.");
        if (!string.Equals(location.NameOrUniqueName, snapshot.LocationName, StringComparison.Ordinal))
            throw new InvalidDataException("Runtime location identity does not match the floor snapshot.");
        if (!string.Equals(location.GetType().FullName, snapshot.RuntimeType, StringComparison.Ordinal))
            throw new InvalidDataException("Runtime location type does not match the floor snapshot.");
        if (location.map == null)
            throw new InvalidOperationException("The target generated floor must already have a live map; this adapter never forces a map load.");
        string currentMapPath = location.mapPath?.Value ?? string.Empty;
        if (!string.Equals(currentMapPath, snapshot.MapPath, StringComparison.Ordinal))
            throw new InvalidDataException("Runtime map path does not match the floor snapshot.");

        FieldInfo loadedPathField = typeof(GameLocation).GetField("loadedMapPath", Flags)
            ?? throw new MissingFieldException(typeof(GameLocation).FullName, "loadedMapPath");
        FieldInfo dirtyField = typeof(GameLocation).GetField("_mapPathDirty", Flags)
            ?? throw new MissingFieldException(typeof(GameLocation).FullName, "_mapPathDirty");

        Map oldMap = location.map;
        object? oldLoadedPath = loadedPathField.GetValue(location);
        object? oldDirty = dirtyField.GetValue(location);
        Map restoredMap = StardewWorldFloorMapCodec.Decode(snapshot.MapPayload, snapshot.MapElapsedTime);
        bool tileSheetsLoadAttempted = false;
        try
        {
            tileSheetsLoadAttempted = true;
            restoredMap.LoadTileSheets(Game1.mapDisplayDevice);
            byte[] actualManifest = StardewWorldFloorMapCodec.CaptureAssetManifestForLoadedMap(restoredMap, snapshot.MapFingerprint);
            if (!actualManifest.SequenceEqual(snapshot.AssetManifestPayload))
                throw new InvalidDataException("Restored map asset manifest or texture pixel hashes do not match the snapshot.");

            location.map = restoredMap;
            loadedPathField.SetValue(location, currentMapPath);
            dirtyField.SetValue(location, false);
            return new WorldFloorMapRestoreTransaction(location, oldMap, restoredMap, loadedPathField, dirtyField,
                oldLoadedPath, oldDirty, Game1.mapDisplayDevice);
        }
        catch
        {
            location.map = oldMap;
            loadedPathField.SetValue(location, oldLoadedPath);
            dirtyField.SetValue(location, oldDirty);
            if (tileSheetsLoadAttempted)
            {
                try { restoredMap.DisposeTileSheets(Game1.mapDisplayDevice); }
                catch { /* Preserve the original restore exception. */ }
            }
            throw;
        }
    }
}

public sealed class WorldFloorMapRestoreTransaction : IDisposable
{
    private readonly GameLocation location;
    private readonly Map oldMap;
    private readonly Map restoredMap;
    private readonly FieldInfo loadedPathField;
    private readonly FieldInfo dirtyField;
    private readonly object? oldLoadedPath;
    private readonly object? oldDirty;
    private readonly xTile.Display.IDisplayDevice displayDevice;
    private bool completed;

    internal WorldFloorMapRestoreTransaction(GameLocation location, Map oldMap, Map restoredMap,
        FieldInfo loadedPathField, FieldInfo dirtyField, object? oldLoadedPath, object? oldDirty,
        xTile.Display.IDisplayDevice displayDevice)
    {
        this.location=location; this.oldMap=oldMap; this.restoredMap=restoredMap;
        this.loadedPathField=loadedPathField; this.dirtyField=dirtyField;
        this.oldLoadedPath=oldLoadedPath; this.oldDirty=oldDirty; this.displayDevice=displayDevice;
    }

    public void Commit()
    {
        if (this.completed) throw new InvalidOperationException("Map restore transaction is already completed.");
        this.completed=true;
        try { this.oldMap.DisposeTileSheets(this.displayDevice); }
        catch { /* The new map is committed; old texture cleanup is best-effort. */ }
    }

    public void Rollback()
    {
        if (this.completed) return;
        this.location.map=this.oldMap;
        this.loadedPathField.SetValue(this.location,this.oldLoadedPath);
        this.dirtyField.SetValue(this.location,this.oldDirty);
        this.completed=true;
        try { this.restoredMap.DisposeTileSheets(this.displayDevice); }
        catch { /* Preserve the caller's restore failure. */ }
    }

    public void Dispose() => this.Rollback();
}
