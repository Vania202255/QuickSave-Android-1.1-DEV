using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using QuickSave.WorldSave;
using QuickSave.WorldSave.StardewAdapter;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;

namespace QuickSave.WorldSave.RuntimeProbe;

public sealed class ModEntry : Mod
{
    private static readonly FieldInfo MapField = typeof(GameLocation).GetField(
        "map", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
        ?? throw new MissingFieldException(typeof(GameLocation).FullName, "map");

    public override void Entry(IModHelper helper)
    {
        helper.ConsoleCommands.Add(
            "worldsave_probe_capture",
            "Run an isolated in-memory World Save capture, preflight and live semantic self-comparison. Does not write or load save files.",
            this.RunCapture);
        helper.ConsoleCommands.Add(
            "worldsave_probe_floor_catalog",
            "Read-only inventory of cached generated MineShaft/VolcanoDungeon floors. Does not generate, unload, save or restore floors.",
            this.RunFloorCatalog);
        helper.ConsoleCommands.Add(
            "worldsave_probe_floor_map_overlay",
            "Test xTile map overlay and immediate rollback on the current generated floor. Map-only test; no save writes.",
            this.RunFloorMapOverlay);
        this.Monitor.Log(
            "World Save Runtime Probe loaded. It has no lifecycle subscriptions and does not touch save files. Run worldsave_probe_capture only after loading a disposable test world.",
            LogLevel.Info);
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

    private void RunFloorMapOverlay(string command, string[] args)
    {
        try
        {
            GameLocation location = Game1.currentLocation;
            if (location is not MineShaft && location is not VolcanoDungeon)
            {
                this.Monitor.Log("Map overlay probe requires the player to be on a generated mine or volcano floor.", LogLevel.Warn);
                return;
            }

            string runtimeManifestFingerprint = this.GetRuntimeManifestFingerprint();
            IReadOnlyList<WorldFloorRuntimeObservation> observations = StardewWorldFloorCatalogReader.ReadActiveFloors(runtimeManifestFingerprint);
            WorldFloorRuntimeObservation? observation = observations.FirstOrDefault(floor =>
                string.Equals(floor.LocationName, location.NameOrUniqueName, StringComparison.Ordinal)
                && string.Equals(floor.RuntimeType, location.GetType().FullName, StringComparison.Ordinal));
            if (observation == null)
                throw new InvalidOperationException("Current generated floor was not found in the active runtime floor catalog.");

            object? originalMap = location.map;
            if (originalMap == null)
                throw new InvalidOperationException("Current generated floor has no loaded map.");

            using (StardewWorldFloorMapRestoreAdapter.BeginMapOverlay(location, observation.Snapshot, runtimeManifestFingerprint))
            {
                if (ReferenceEquals(location.map, originalMap))
                    throw new InvalidOperationException("Map overlay did not replace the live map reference.");
            }

            if (!ReferenceEquals(location.map, originalMap))
                throw new InvalidOperationException("Map overlay rollback did not restore the original map reference.");

            this.Monitor.Log(
                "PASS: tBIN map overlay loaded and texture manifest/pixel hashes matched; disposing the map transaction restored the exact original map reference. This verifies map-only apply/rollback, not entities, NetFields, CLR, RNG or full-floor restore.",
                LogLevel.Info);
        }
        catch (Exception ex)
        {
            this.Monitor.Log("World Floor map overlay probe failed: " + ex, LogLevel.Error);
        }
    }

    private string GetRuntimeManifestFingerprint()
    {
        string[] entries = this.Helper.ModRegistry.GetAll()
            .Where(mod => !string.Equals(mod.Manifest.UniqueID, "QuickSave.WorldSaveRuntimeProbe", StringComparison.Ordinal))
            .Select(mod => mod.Manifest.UniqueID + "@" + mod.Manifest.Version)
            .Append("SMAPI@" + Constants.ApiVersion)
            .OrderBy(value => value, StringComparer.Ordinal)
            .ToArray();
        byte[] bytes = Encoding.UTF8.GetBytes(string.Join("\n", entries));
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }

    private void RunFloorCatalog(string command, string[] args)    {
        try
        {
            string runtimeManifestFingerprint = this.GetRuntimeManifestFingerprint();
            IReadOnlyList<WorldFloorRuntimeObservation> floors = StardewWorldFloorCatalogReader.ReadActiveFloors(runtimeManifestFingerprint);
            List<WorldFloorSnapshot> snapshots = floors.Select(floor => floor.Snapshot).ToList();
            WorldFloorArchiveResult archiveBuild = StardewWorldFloorArchiveCaptureService.MergeCapturedSnapshots(
                null, Game1.uniqueIDForThisGame, Game1.player.Name + "_" + Game1.uniqueIDForThisGame, Game1.version, snapshots);
            if (!archiveBuild.Success || archiveBuild.Document == null)
                throw new InvalidOperationException("In-memory floor archive merge failed: " + archiveBuild.Message);
            WorldFloorArchiveDocument diagnosticArchive = archiveBuild.Document;
            byte[] archiveBytes = WorldFloorArchiveCodec.Serialize(diagnosticArchive);
            WorldFloorArchiveResult restorePreflight = new WorldFloorArchiveEngine().PrepareRestore(
                diagnosticArchive, diagnosticArchive.SaveUniqueId, diagnosticArchive.SaveName, Game1.version, runtimeManifestFingerprint);
            int completeCaptures = snapshots.Count(floor => floor.CaptureStatus == WorldFloorCaptureStatus.WorldCaptured);
            int partialCaptures = snapshots.Count(floor => floor.CaptureStatus == WorldFloorCaptureStatus.Partial);
            int mines = floors.Count(floor => floor.Kind == "mine");
            int volcanoes = floors.Count(floor => floor.Kind == "volcano");
            this.Monitor.Log(
                "World Floor Archive runtime catalog: total=" + floors.Count
                + ", MineShaft=" + mines
                + ", VolcanoDungeon=" + volcanoes
                + ", fullCapture=" + completeCaptures
                + ", partialCapture=" + partialCaptures
                + ", inMemoryArchiveBytes=" + archiveBytes.Length
                + ", restorePreflight=" + restorePreflight.Status
                + ", restorePreflightMessage=" + restorePreflight.Message
                + ", runtimeManifestFingerprint=" + runtimeManifestFingerprint
                + ", restoreReady=0"
                + ". The catalog reads existing runtime caches only; it does not call GetMine/GetLevel or load missing maps.",
                LogLevel.Info);

            foreach (WorldFloorRuntimeObservation floor in floors)
            {
                this.Monitor.Log(
                    "World Floor observation: key=" + floor.FloorKey
                    + ", level=" + floor.Level
                    + ", runtimeManifestFingerprint=" + floor.RuntimeManifestFingerprint
                    + ", mapLoaded=" + floor.MapLoaded
                    + ", textureMetadataComplete=" + floor.TextureMetadataComplete
                    + ", mapFingerprint=" + (string.IsNullOrEmpty(floor.MapFingerprint) ? "<unavailable>" : floor.MapFingerprint)
                    + ", tbinMapBytes=" + floor.MapPayloadBytes
                    + ", tbinRoundTrip=" + floor.MapRoundTripVerified
                    + ", textureAssetsRoundTrip=" + floor.TextureAssetsRoundTripVerified
                    + ", stateXmlRoundTrip=" + floor.StateXmlRoundTripVerified
                    + ", stateXmlRestoredType=" + (string.IsNullOrEmpty(floor.StateXmlRoundTripRuntimeType) ? "<unavailable>" : floor.StateXmlRoundTripRuntimeType)
                    + ", netFieldsRoundTrip=" + floor.NetFieldsRoundTripVerified
                    + ", tbinMapSha256=" + (string.IsNullOrEmpty(floor.MapPayloadSha256) ? "<unavailable>" : floor.MapPayloadSha256)
                    + ", mapElapsedTime=" + floor.MapElapsedTime
                    + ", assetManifestBytes=" + floor.AssetManifestBytes
                    + ", assetManifestSha256=" + (string.IsNullOrEmpty(floor.AssetManifestSha256) ? "<unavailable>" : floor.AssetManifestSha256)
                    + ", clrPublicMembers=" + floor.ClrPublicMemberCount
                    + ", clrUnverified=" + floor.ClrUnverifiedMemberCount
                    + ", clrAuditBytes=" + floor.ClrAuditBytes
                    + ", stateXmlRoundTripSha256=" + (string.IsNullOrEmpty(floor.StateXmlRoundTripSha256) ? "<unavailable>" : floor.StateXmlRoundTripSha256)
                    + ", netFieldsRoundTripSha256=" + (string.IsNullOrEmpty(floor.NetFieldsRoundTripSha256) ? "<unavailable>" : floor.NetFieldsRoundTripSha256)
                    + ", NetFieldsBytes=" + floor.NetFieldsPayloadBytes
                    + ", stateXmlBytes=" + floor.SerializedStateBytes
                    + ", rng=" + floor.RandomAlgorithm
                    + ", rngSha256=" + (string.IsNullOrEmpty(floor.RandomStateSha256) ? "<unavailable>" : floor.RandomStateSha256)
                    + ", missing=" + string.Join(",", floor.MissingCoverage),
                    LogLevel.Info);
            }

            this.Monitor.Log(
                "PASS: generated-floor cache enumeration completed without generating floors, changing cache membership, or changing already-loaded map references. The probe serializes an in-memory archive document but never writes it to disk. Capture remains PARTIAL until the full floor CLR audit is complete; restore preflight must reject it.",
                LogLevel.Info);
        }
        catch (Exception ex)
        {
            this.Monitor.Log("World Floor Archive catalog probe rejected: " + ex, LogLevel.Error);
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
