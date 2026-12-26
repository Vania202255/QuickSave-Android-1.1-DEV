using System;
using System.Collections.Generic;
using System.IO;
using QuickSave.API;
using QuickSave.Core;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Menus;

namespace QuickSave;

/// <summary>SMAPI entry class for QuickSave Android 1.5.1 DTO development build (UniqueID DLX.QuickSave).</summary>
public sealed class ModEntry : Mod
{
    private ModConfig config = new ModConfig();
    private readonly QuickSaveApi api = new QuickSaveApi();
    private SaveService? service;
    private QuickSaveCore? core;
    private StorageResolution? storageResolution;
    private bool fileLoggingConfigured;

    public override void Entry(IModHelper helper)
    {
        try
        {
            this.config = helper.ReadConfig<ModConfig>() ?? new ModConfig();
        }
        catch (Exception ex)
        {
            this.config = new ModConfig();
            this.Monitor.Log("config.json could not be read; defaults are used: " + ex.Message, LogLevel.Warn);
        }

        // Console logging is available immediately; file logging starts at GameLaunched
        // once the game's saves folder is known.
        ModLog.Configure(null, this.WriteConsole);
        this.LogLocalRandomRuntimeCapability();

        this.service = new SaveService(
            this.config,
            this.api,
            this.GetSavesRoot,
            this.GetModsRoot,
            () => helper.ModRegistry.IsLoaded("Esca.FarmTypeManager"),
            this.GetModDirectory,
            this.Translate,
            this.ShowHud);
        Lib.Main.Initialize(this.service);
        this.InitializeCore();

        helper.ConsoleCommands.Add(
            "quicksave_manual",
            "Create a verified manual quick save of the current world. Usage: quicksave_manual",
            this.CommandSave);
        helper.ConsoleCommands.Add(
            "quickload_manual",
            "Load the last manual quick save of the current world. Usage: quickload_manual",
            this.CommandLoad);

        helper.Events.GameLoop.GameLaunched += this.OnGameLaunched;
        helper.Events.GameLoop.UpdateTicked += this.OnUpdateTicked;
        helper.Events.GameLoop.SaveLoaded += this.OnSaveLoaded;
        helper.Events.GameLoop.Saved += this.OnSaved;
        helper.Events.GameLoop.DayStarted += this.OnDayStarted;
        helper.Events.Specialized.LoadStageChanged += this.OnLoadStageChanged;
        helper.Events.GameLoop.ReturnedToTitle += this.OnReturnedToTitle;

        this.Monitor.Log("QuickSave Android 1.5.1-dev.8 build ready. Config: diagnostics=" + this.config.EnableDiagnostics.ToString() + ", verifySnapshotRoundTrip=" + this.config.VerifySnapshotRoundTrip.ToString() + ", ftmSidecarSnapshots=" + this.config.EnableFtmSidecarSnapshots.ToString() + ". Touch buttons: options tab (provided by SMAPI Android). Commands: quicksave_manual, quickload_manual.", LogLevel.Info);
    }

    private void InitializeCore()
    {
        try
        {
            var registry = new QuickSaveModuleRegistry();
            registry.Register(new SaveServiceLifecycleModule(
                () => this.service?.RecoverOnStartup(),
                () => this.service?.OnSaveLoaded(),
                () => this.service?.OnReturnedToTitle()));

            this.core = new QuickSaveCore(
                registry,
                new QuickSaveCoreContext((moduleId, error) =>
                    ModLog.Error("QuickSaveCore module '" + moduleId + "' reported "
                        + error.Code + " at " + (error.Stage ?? "unknown stage") + ": " + error.Message)));

            QuickSaveOperationResult result = this.core.Initialize();
            if (!result.Succeeded)
            {
                ModLog.Error("QuickSaveCore initialization failed: "
                    + (result.Error?.Code.ToString() ?? "unknown") + ": "
                    + (result.Error?.Message ?? "no details")
                    + ". Existing SaveService lifecycle callbacks will use the compatibility fallback.");
                this.core = null;
                return;
            }

            ModLog.Info("QuickSaveCore initialized. Registered modules: "
                + string.Join(",", this.core.ModuleOrder) + ".");
        }
        catch (Exception ex)
        {
            this.core = null;
            ModLog.Error("QuickSaveCore integration failed; preserving direct SaveService lifecycle callbacks: " + ex);
        }
    }

    private void DispatchLifecycleEvent(
        QuickSaveLifecycleEvent lifecycleEvent,
        Action compatibilityFallback,
        string eventName)
    {
        QuickSaveCore? activeCore = this.core;
        if (activeCore == null || activeCore.State != QuickSaveCoreState.Ready)
        {
            compatibilityFallback();
            return;
        }

        QuickSaveOperationResult result = activeCore.DispatchLifecycle(lifecycleEvent);
        if (!result.Succeeded)
        {
            QuickSaveError? error = result.Error;
            ModLog.Error("QuickSaveCore lifecycle dispatch failed for " + eventName + ": "
                + (error?.Code.ToString() ?? "unknown") + ": "
                + (error?.Message ?? "no details"));
        }
    }

    /// <summary>
    /// Probes the active runtime's local System.Random adapter using an isolated instance.
    /// This never reads, advances, or rewinds Game1.random or any floor RNG.
    /// </summary>
    private void LogLocalRandomRuntimeCapability()
    {
        try
        {
            var probe = new Random(0x5153);
            DungeonRandomStateDto state = DungeonRandomStateAdapter.Capture(probe);
            int expectedFirst = probe.Next();
            int expectedSecond = probe.Next();
            DungeonRandomStateAdapter.Restore(probe, state);
            int actualFirst = probe.Next();
            int actualSecond = probe.Next();
            if (expectedFirst != actualFirst || expectedSecond != actualSecond)
                throw new InvalidOperationException("isolated System.Random state round-trip mismatch");

            ModLog.Info("Local System.Random capability: algorithm=" + state.Algorithm
                + ", isolated round-trip=PASS, runtimeType=" + typeof(Random).AssemblyQualifiedName
                + ". Game1.random was not accessed.");
        }
        catch (Exception ex)
        {
            ModLog.Warn("Local System.Random capability UNKNOWN; floor RNG capture/restore must remain fail-closed: "
                + ex.GetType().Name + ": " + ex.Message);
        }
    }

    /// <summary>Exposes the compatibility API to Farm Type Manager and other mods.</summary>
    public override object GetApi()
    {
        return this.api;
    }

    private void OnGameLaunched(object? sender, GameLaunchedEventArgs e)
    {
        try
        {
            this.ConfigureFileLogging();
            this.LogCompatibilityDependencies();
            this.DispatchLifecycleEvent(
                QuickSaveLifecycleEvent.GameLaunched,
                () => this.service?.RecoverOnStartup(),
                "GameLaunched");
        }
        catch (Exception ex)
        {
            ModLog.Error("GameLaunched handling failed: " + ex);
        }
    }

    /// <summary>
    /// Logs the two external lifecycle/content dependencies used by the supported setup.
    /// This is observational only: QuickSave never invalidates Content Patcher assets or reloads packs.
    /// </summary>
    private void LogCompatibilityDependencies()
    {
        try
        {
            bool ftmLoaded = this.Helper.ModRegistry.IsLoaded("Esca.FarmTypeManager");
            bool contentPatcherLoaded = this.Helper.ModRegistry.IsLoaded("Pathoschild.ContentPatcher");
            ModLog.Info("Compatibility dependencies: FarmTypeManager loaded=" + ftmLoaded.ToString()
                + ", Content Patcher loaded=" + contentPatcherLoaded.ToString()
                + ". FTM sidecars are handled through the QuickSave API; Content Patcher map/token assets remain under SMAPI/Content Patcher control.");
            if (!ftmLoaded)
                ModLog.Warn("Farm Type Manager is not loaded; no FTM QuickSave lifecycle subscriber is expected.");
            if (!contentPatcherLoaded)
                ModLog.Warn("Content Patcher is not loaded; SVE/Grandpa's Farm Content Patcher assets cannot be confirmed for this session.");
        }
        catch (Exception ex)
        {
            ModLog.Warn("Compatibility dependency detection was unavailable: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        try
        {
            this.service?.OnUpdateTicked();
        }
        catch (Exception ex)
        {
            ModLog.Error("UpdateTicked handling failed: " + ex);
        }
    }

    private void OnLoadStageChanged(object? sender, LoadStageChangedEventArgs e)
    {
        try
        {
            // Preloaded/Loaded are low-level stages before the normal SaveLoaded/DayStarted
            // flow. Try as early as the restored world data permits; later handlers reapply
            // and verify because SMAPI warns these specialized stages can change by version.
            this.service?.OnLoadStageChanged(e.NewStage.ToString());
        }
        catch (Exception ex)
        {
            ModLog.Error("LoadStageChanged handling failed: " + ex);
        }
    }

    private void OnSaveLoaded(object? sender, SaveLoadedEventArgs e)
    {
        try
        {
            this.DispatchLifecycleEvent(
                QuickSaveLifecycleEvent.SaveLoaded,
                () => this.service?.OnSaveLoaded(),
                "SaveLoaded");
        }
        catch (Exception ex)
        {
            ModLog.Error("SaveLoaded handling failed: " + ex);
        }
    }

    private void OnSaved(object? sender, SavedEventArgs e)
    {
        try { this.service?.OnVanillaSaved(); }
        catch (Exception ex) { ModLog.Error("Vanilla Saved event handling failed: " + ex); }
    }

    private void OnDayStarted(object? sender, DayStartedEventArgs e)
    {
        try
        {
            this.service?.OnDayStarted();
        }
        catch (Exception ex)
        {
            ModLog.Error("DayStarted handling failed: " + ex);
        }
    }

    private void OnReturnedToTitle(object? sender, ReturnedToTitleEventArgs e)
    {
        try
        {
            this.DispatchLifecycleEvent(
                QuickSaveLifecycleEvent.ReturnedToTitle,
                () => this.service?.OnReturnedToTitle(),
                "ReturnedToTitle");
        }
        catch (Exception ex)
        {
            ModLog.Error("ReturnedToTitle handling failed: " + ex);
        }
    }

    private void CommandSave(string command, string[] args)
    {
        bool ok = false;
        try
        {
            ok = this.service != null && this.service.TryManualSave("console command " + command);
        }
        catch (Exception ex)
        {
            ModLog.Error("Command " + command + " threw: " + ex);
        }

        this.Monitor.Log("quicksave_manual: " + (ok ? "completed successfully." : "failed (see QuickSave log for details)."), ok ? LogLevel.Info : LogLevel.Error);
    }

    private void CommandLoad(string command, string[] args)
    {
        bool ok = false;
        try
        {
            ok = this.service != null && this.service.TryManualLoad("console command " + command);
        }
        catch (Exception ex)
        {
            ModLog.Error("Command " + command + " threw: " + ex);
        }

        this.Monitor.Log("quickload_manual: " + (ok ? "scheduled; the load starts on the next game tick." : "rejected (see QuickSave log for details)."), ok ? LogLevel.Info : LogLevel.Error);
    }

    private void ConfigureFileLogging()
    {
        if (this.fileLoggingConfigured)
        {
            return;
        }

        try
        {
            string savesRoot = this.GetSavesRoot();
            this.LogSavesRootIdentity(savesRoot);
            string storageRoot = this.GetStorageRoot();
            string logPath = Path.Combine(storageRoot, "logs", "QuickSave.log");
            ModLog.Configure(logPath, this.WriteConsole);
            this.fileLoggingConfigured = true;
            ModLog.Info("File logging enabled: " + logPath);
        }
        catch (Exception ex)
        {
            this.Monitor.Log("QuickSave file logging could not be enabled; logging to the SMAPI console only: " + ex.Message, LogLevel.Warn);
        }
    }

    private void WriteConsole(string message, int level)
    {
        LogLevel smapiLevel = level == 2 ? LogLevel.Error : level == 1 ? LogLevel.Warn : LogLevel.Info;
        try
        {
            this.Monitor.Log(message, smapiLevel);
        }
        catch
        {
            // ignore console sink failures
        }
    }

    private string Translate(string key, object? tokens)
    {
        try
        {
            var translation = tokens == null ? this.Helper.Translation.Get(key) : this.Helper.Translation.Get(key, tokens);
            return translation.ToString() ?? key;
        }
        catch (Exception ex)
        {
            ModLog.Warn("Translation key '" + key + "' failed: " + ex.Message);
            return key;
        }
    }

    private void ShowHud(string text, bool error)
    {
        try
        {
            Game1.addHUDMessage(new HUDMessage(text, 3500f));
        }
        catch (Exception ex)
        {
            ModLog.Warn("HUD message could not be shown: " + ex.Message);
        }
    }

    /// <summary>
    /// Uses the saves folder the running game actually uses; never creates or edits vanilla saves.
    /// Prefers Program.GetSavesFolder() because Android 1.6.15 SaveGame.Load resolves save names
    /// under that folder; Game1.savesPath is used as fallback. Both are logged for device diagnosis.
    /// </summary>
    private string GetSavesRoot()
    {
        string? root = null;
        try
        {
            root = Program.GetSavesFolder();
        }
        catch
        {
            root = null;
        }

        if (string.IsNullOrEmpty(root))
        {
            try
            {
                root = Game1.savesPath;
            }
            catch
            {
                root = null;
            }
        }

        if (string.IsNullOrEmpty(root))
        {
            throw new InvalidOperationException("the Stardew Valley saves folder is unavailable");
        }

        return root;
    }

    private void LogSavesRootIdentity(string resolvedRoot)
    {
        try
        {
            string? game1SavesPath = null;
            try { game1SavesPath = Game1.savesPath; } catch { game1SavesPath = null; }

            string? programSavesFolder = null;
            try { programSavesFolder = Program.GetSavesFolder(); } catch { programSavesFolder = null; }

            string game1 = game1SavesPath ?? "<null>";
            string program = programSavesFolder ?? "<null>";
            bool same = string.Equals(
                string.IsNullOrEmpty(game1SavesPath) ? null : Path.GetFullPath(game1SavesPath),
                string.IsNullOrEmpty(programSavesFolder) ? null : Path.GetFullPath(programSavesFolder),
                StringComparison.Ordinal);

            ModLog.Info("Saves root resolved='" + resolvedRoot + "'; Game1.savesPath='" + game1 + "'; Program.GetSavesFolder()='" + program + "'; same=" + same.ToString() + ".");
            if (!same)
            {
                ModLog.Warn("Game1.savesPath and Program.GetSavesFolder() differ; QuickSave prefers Program.GetSavesFolder() for load-staging compatibility, but verify on device that this matches the game's actual save location.");
            }
        }
        catch (Exception ex)
        {
            ModLog.Warn("Could not log saves root identity: " + ex.Message);
        }
    }

    private string GetModDirectory()
    {
        return Path.GetFullPath(this.Helper.DirectoryPath);
    }

    private string GetStorageRoot()
    {
        if (this.storageResolution == null)
        {
            this.storageResolution = StorageResolver.Resolve(this.GetModDirectory(), this.GetSavesRoot());
            ModLog.Info("QuickSave storage selected: '" + this.storageResolution.Root +
                "' (mode=" + (this.storageResolution.IsFallback ? "fallback" : "primary") + ").");
            if (this.storageResolution.IsFallback)
                ModLog.Warn("Primary QuickSave folder is not writable; using dedicated fallback storage. " + this.storageResolution.PrimaryError);
        }
        return this.storageResolution.Root;
    }

    /// <summary>Finds the Mods folder that contains this mod (or an explicit config override).</summary>
    private string? GetModsRoot()
    {
        if (!string.IsNullOrWhiteSpace(this.config.ModsRootPath))
        {
            string configured = this.config.ModsRootPath.Trim();
            if (Directory.Exists(configured))
            {
                return Path.GetFullPath(configured);
            }

            ModLog.Warn("ModsRootPath in config.json does not exist: " + configured + "; falling back to auto-detection.");
        }

        try
        {
            var candidates = new List<string>();
            var current = new DirectoryInfo(this.Helper.DirectoryPath);
            for (int level = 0; level < 8 && current != null; level++, current = current.Parent)
            {
                if (string.Equals(current.Name, "Mods", StringComparison.OrdinalIgnoreCase))
                    candidates.Add(current.FullName);
            }

            string? resolved = ModsRootResolver.Resolve(candidates, this.config.EnableDiagnostics);
            if (resolved != null)
                return resolved;

            // No ancestor literally named 'Mods': siblings of this mod still live in its parent folder.
            var modDirectory = new DirectoryInfo(this.Helper.DirectoryPath);
            if (modDirectory.Parent != null && Directory.Exists(modDirectory.Parent.FullName))
            {
                ModLog.Warn("No ancestor named 'Mods' was found for '" + this.Helper.DirectoryPath + "'; using the parent folder for Farm Type Manager discovery.");
                return modDirectory.Parent.FullName;
            }
        }
        catch (Exception ex)
        {
            ModLog.Warn("Could not determine the Mods folder: " + ex.Message);
        }

        return null;
    }
}
