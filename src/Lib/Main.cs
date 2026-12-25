using System;

namespace QuickSave.Lib;

/// <summary>
/// Entry points called by SMAPI Android's built-in <c>ModQuickSaveOptionPage</c>
/// (it reflects <c>QuickSave.Lib.Main.TrySave()</c> and <c>TryLoad()</c> from
/// <c>QuickSave.dll</c> and inserts "Quick Save" / "Load Last Quick Save" buttons into
/// the options page). Both methods must be public static and return void.
/// </summary>
public static class Main
{
    private static Core.SaveService? service;

    internal static void Initialize(Core.SaveService saveService)
    {
        service = saveService;
    }

    /// <summary>
    /// Invoked by SMAPI Android's native "Save Backup" bridge. Unlike the legacy
    /// TrySave fallback, this returns the actual QuickSave result so the platform
    /// bridge doesn't report success when the snapshot was rejected or failed.
    /// This is a QuickSave snapshot route, not a native emergency-backup implementation.
    /// </summary>
    public static bool TrySaveManualBackup()
    {
        try
        {
            Core.SaveService? current = service;
            if (current == null)
            {
                Core.ModLog.Error("QuickSave manual backup bridge: service is not initialized.");
                return false;
            }

            return current.TryManualSave("SMAPI Android native Save Backup button");
        }
        catch (Exception ex)
        {
            Core.ModLog.Error("QuickSave manual backup bridge threw: " + ex);
            return false;
        }
    }

    /// <summary>Android game-worker-thread pause callback.</summary>
    public static bool TrySaveForAndroidPause()
    {
        try { return service?.TrySaveForAndroidPause() == true; }
        catch (Exception ex) { Core.ModLog.Error("Android pause backup bridge threw: " + ex); return false; }
    }

    /// <summary>Queried by SMAPI Android before displaying emergency recovery.</summary>
    public static bool HasValidEmergencyBackup()
    {
        try { return service?.HasValidEmergencyBackup() == true; }
        catch (Exception ex) { Core.ModLog.Warn("Emergency marker validation threw: " + ex.Message); return false; }
    }

    /// <summary>Dismisses the emergency prompt without deleting either generation.</summary>
    public static void DiscardEmergencyBackup()
    {
        try { service?.DiscardEmergencyBackup(); }
        catch (Exception ex) { Core.ModLog.Warn("Emergency marker discard threw: " + ex.Message); }
    }

    /// <summary>Queues staged emergency recovery from the Android title screen.</summary>
    public static bool TryLoadFromTitle()
    {
        try { return service?.TryLoadFromTitle() == true; }
        catch (Exception ex) { Core.ModLog.Error("Title emergency restore bridge threw: " + ex); return false; }
    }

    /// <summary>Invoked by the SMAPI Android touch button "Quick Save".</summary>
    public static void TrySave()
    {
        try
        {
            Core.SaveService? current = service;
            if (current == null)
            {
                Core.ModLog.Error("QuickSave button: service is not initialized.");
                return;
            }

            current.TryManualSave("SMAPI Android QuickSave button");
        }
        catch (Exception ex)
        {
            Core.ModLog.Error("QuickSave button TrySave threw: " + ex);
        }
    }

    /// <summary>Invoked by the SMAPI Android touch button "Load Last Quick Save".</summary>
    public static void TryLoad()
    {
        try
        {
            Core.SaveService? current = service;
            if (current == null)
            {
                Core.ModLog.Error("QuickLoad button: service is not initialized.");
                return;
            }

            current.TryManualLoad("SMAPI Android QuickLoad button");
        }
        catch (Exception ex)
        {
            Core.ModLog.Error("QuickLoad button TryLoad threw: " + ex);
        }
    }
}
