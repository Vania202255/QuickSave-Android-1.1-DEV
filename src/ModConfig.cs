namespace QuickSave;

/// <summary>User settings stored by SMAPI in <c>config.json</c> next to the mod DLL.</summary>
public sealed class ModConfig
{
    /// <summary>Log detailed diagnostics (type audit per location, event subscribers, sidecar targets, transaction steps).</summary>
    public bool EnableDiagnostics { get; set; } = true;

    /// <summary>
    /// Deserialize every freshly written snapshot in memory before it is committed.
    /// Strong extra check, but it costs a second full XML parse plus a full object graph
    /// on the game thread, so it is off by default.
    /// </summary>
    public bool VerifySnapshotRoundTrip { get; set; } = false;

    /// <summary>
    /// Snapshot and restore Farm Type Manager's <c>*_QuickSave_SaveData.save</c> sidecar
    /// files together with the world so a quick save reproduces FTM's state too.
    /// </summary>
    public bool EnableFtmSidecarSnapshots { get; set; } = true;

    /// <summary>
    /// Optional override for the Mods folder that is scanned for Farm Type Manager
    /// sidecar locations. Leave empty to auto-detect the Mods folder that contains this mod.
    /// </summary>
    public string ModsRootPath { get; set; } = string.Empty;
}
