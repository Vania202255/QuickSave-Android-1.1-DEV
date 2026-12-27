using System;
using System.Linq;
using QuickSave.WorldSave;
using QuickSave.WorldSave.StardewAdapter;
using StardewModdingAPI;

namespace QuickSave.WorldSave.RuntimeProbe;

public sealed class ModEntry : Mod
{
    public override void Entry(IModHelper helper)
    {
        helper.ConsoleCommands.Add(
            "worldsave_probe_capture",
            "Run an isolated in-memory World Save capture and preflight. Does not write or load save files.",
            this.RunCapture);
        this.Monitor.Log(
            "World Save Runtime Probe loaded. It has no lifecycle subscriptions and does not touch save files. Run worldsave_probe_capture only after loading a disposable test world.",
            LogLevel.Info);
    }

    private void RunCapture(string command, string[] args)
    {
        try
        {
            var source = new StardewWorldSaveSnapshotSource();
            WorldSaveRawSnapshot raw = source.Capture();
            byte[] saveGameXml = raw.SaveGameXml;
            byte[] farmerXml = raw.FarmerXml;

            this.Monitor.Log(
                "World Save raw capture: coverageComplete=" + raw.CoverageComplete
                + ", locations=" + raw.Locations.Count
                + ", loadedMapFingerprints=" + raw.Locations.Count(location => location.MapLoaded)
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

            this.Monitor.Log(
                "PASS: World Save in-memory capture and self-preflight succeeded. Schema="
                + capture.Document.SchemaVersion
                + ", locations=" + capture.Document.Locations.Count
                + ", SaveGameSHA256=" + capture.Document.SaveGameSha256
                + ", FarmerSHA256=" + capture.Document.FarmerSha256
                + ". No save files were written or loaded.",
                LogLevel.Info);
        }
        catch (Exception ex)
        {
            this.Monitor.Log("World Save runtime probe threw: " + ex, LogLevel.Error);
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
