using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using QuickSave.WorldSave;
using QuickSave.WorldSave.StardewAdapter;
using StardewModdingAPI;
using StardewValley;

namespace QuickSave.WorldSave.RuntimeProbe;

public sealed class ModEntry : Mod
{
    private static readonly FieldInfo MapField = typeof(GameLocation).GetField(
        "map", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
        ?? throw new MissingFieldException(typeof(GameLocation).FullName, "map");

    public override void Entry(IModHelper helper)
    {
        helper.Events.GameLoop.SaveLoaded += this.OnSaveLoaded;
        this.Monitor.Log(
            "World Save Runtime Probe loaded. It will automatically run one passive in-memory diagnostic after each world finishes loading. It does not write or load save files.",
            LogLevel.Info);
    }

    private void OnSaveLoaded(object? sender, StardewModdingAPI.Events.SaveLoadedEventArgs e)
    {
        this.Monitor.Log(
            "SaveLoaded received; starting the isolated World Save diagnostic automatically.",
            LogLevel.Info);
        this.RunCapture("worldsave_probe_auto", Array.Empty<string>());
    }

    private void RunCapture(string command, string[] args)
    {
        try
        {
            var source = new StardewWorldSaveSnapshotSource();
            (string beforeMapStates, int beforeLoadedMaps, int beforeLocations, int beforeTopLevelLocations) = ReadMapLoadState();
            WorldSaveRawSnapshot raw = source.Capture();
            (string afterCaptureMapStates, int afterCaptureLoadedMaps, int afterCaptureLocations, int afterCaptureTopLevelLocations) = ReadMapLoadState();

            bool captureDidNotLoadMaps = string.Equals(beforeMapStates, afterCaptureMapStates, StringComparison.Ordinal);
            if (!captureDidNotLoadMaps)
            {
                this.Monitor.Log(
                    "FAIL: map loaded-state changed during snapshot capture; before=" + beforeLoadedMaps
                    + "/" + beforeLocations + " (top-level=" + beforeTopLevelLocations + "), after="
                    + afterCaptureLoadedMaps + "/" + afterCaptureLocations + " (top-level=" + afterCaptureTopLevelLocations + ")",
                    LogLevel.Error);
                return;
            }

            byte[] saveGameXml = raw.SaveGameXml;
            byte[] farmerXml = raw.FarmerXml;
            int loadedMapFingerprints = raw.Locations.Count(location => location.MapLoaded);
            int completeTextureMetadataMaps = raw.Locations.Count(location =>
                location.MapLoaded
                && location.MapFingerprint.StartsWith("WSMF2:", StringComparison.Ordinal)
                && location.MapFingerprint.Split(':').Length == 4
                && location.MapFingerprint.Split(':')[2] == "1");

            int nestedLocationCount = Math.Max(0, beforeLocations - beforeTopLevelLocations);
            this.Monitor.Log(
                "World Save raw capture: coverageComplete=" + raw.CoverageComplete
                + ", locations=" + raw.Locations.Count
                + ", serializedLocationGraph=" + beforeLocations
                + ", topLevelLocations=" + beforeTopLevelLocations
                + ", nestedBuildingInteriors=" + nestedLocationCount
                + ", loadedMapFingerprints=" + loadedMapFingerprints
                + ", completeTextureMetadataMaps=" + completeTextureMetadataMaps
                + ", incompleteTextureMetadataMaps=" + (loadedMapFingerprints - completeTextureMetadataMaps)
                + ", mapLoadStateStable=true"
                + ", SaveGameBytes=" + saveGameXml.Length
                + ", FarmerBytes=" + farmerXml.Length
                + ", unsupportedFindings=" + raw.UnsupportedFindings.Count,
                raw.CoverageComplete ? LogLevel.Info : LogLevel.Warn);

            foreach (string finding in raw.UnsupportedFindings.Take(40))
                this.Monitor.Log("World Save unsupported: " + finding, LogLevel.Warn);
            if (raw.UnsupportedFindings.Count > 40)
                this.Monitor.Log("World Save unsupported: " + (raw.UnsupportedFindings.Count - 40) + " additional findings omitted.", LogLevel.Warn);

            var engine = new WorldSaveEngine();
            WorldSaveCaptureResult capture = engine.Capture(new FixedSnapshotSource(raw));
            if (!capture.Success || capture.Document == null)
            {
                this.Monitor.Log(
                    "World Save capture rejected: " + capture.ErrorCode + " — " + capture.Message,
                    LogLevel.Error);
                return;
            }

            WorldSavePreflightResult preflight = engine.PrepareRestore(capture.Document, raw.Identity);
            if (!preflight.Success || preflight.Plan == null)
            {
                this.Monitor.Log(
                    "World Save self-preflight rejected: " + preflight.ErrorCode + " — " + preflight.Message,
                    LogLevel.Error);
                return;
            }

            WorldSaveRuntimeState currentState = StardewWorldSaveRuntimeStateReader.ReadCurrent();
            (string afterReadMapStates, int afterReadLoadedMaps, int afterReadLocations, int afterReadTopLevelLocations) = ReadMapLoadState();
            bool readDidNotLoadMaps = string.Equals(beforeMapStates, afterReadMapStates, StringComparison.Ordinal);
            if (!readDidNotLoadMaps)
            {
                this.Monitor.Log(
                    "FAIL: live-state comparison changed map loaded-state; before=" + beforeLoadedMaps
                    + "/" + beforeLocations + " (top-level=" + beforeTopLevelLocations + "), after="
                    + afterReadLoadedMaps + "/" + afterReadLocations + " (top-level=" + afterReadTopLevelLocations + ")",
                    LogLevel.Error);
                return;
            }

            WorldSaveRestoreResult selfCompare = engine.CompleteRestore(preflight.Plan, currentState);
            if (!selfCompare.Success)
            {
                this.Monitor.Log(
                    "World Save live semantic self-comparison rejected: " + selfCompare.ErrorCode + " — " + selfCompare.Message,
                    LogLevel.Error);
                return;
            }

            this.Monitor.Log(
                "PASS: World Save in-memory capture, preflight and live semantic self-comparison succeeded. Schema="
                + capture.Document.SchemaVersion
                + ", locations=" + capture.Document.Locations.Count
                + ", SaveGameSHA256=" + capture.Document.SaveGameSha256
                + ", FarmerSHA256=" + capture.Document.FarmerSha256
                + ", mapLoadStateStable=true"
                + (string.IsNullOrEmpty(selfCompare.Message) ? string.Empty : ", validationNote=" + selfCompare.Message)
                + ". No save files were written or loaded and no restore was applied.",
                LogLevel.Info);
        }
        catch (Exception ex)
        {
            this.Monitor.Log("World Save runtime probe threw: " + ex, LogLevel.Error);
        }
    }

    private static (string Signature, int LoadedMaps, int LocationCount, int TopLevelLocationCount) ReadMapLoadState()
    {
        var locations = new List<GameLocation>();
        var visited = new HashSet<GameLocation>(ReferenceEqualityComparer.Instance);
        foreach (GameLocation location in Game1.locations)
            AddSerializedLocation(location, locations, visited);

        var states = locations
            .Select(location => (Name: location.NameOrUniqueName ?? string.Empty, Loaded: MapField.GetValue(location) != null))
            .OrderBy(item => item.Name, StringComparer.Ordinal)
            .ToArray();
        string signature = string.Join("\n", states.Select(item => item.Name + "=" + (item.Loaded ? "1" : "0")));
        return (signature, states.Count(item => item.Loaded), states.Length, Game1.locations.Count);
    }

    private static void AddSerializedLocation(GameLocation location, List<GameLocation> result, HashSet<GameLocation> visited)
    {
        if (location == null || !visited.Add(location))
            return;
        result.Add(location);
        if (location.buildings == null)
            return;
        foreach (var building in location.buildings)
        {
            GameLocation? indoors = building.indoors?.Value;
            if (indoors != null)
                AddSerializedLocation(indoors, result, visited);
        }
    }

    private sealed class FixedSnapshotSource : IWorldSaveSnapshotSource
    {
        private readonly WorldSaveRawSnapshot snapshot;

        public FixedSnapshotSource(WorldSaveRawSnapshot snapshot)
        {
            this.snapshot = snapshot;
        }

        public WorldSaveRawSnapshot Capture() => this.snapshot;
    }
}
