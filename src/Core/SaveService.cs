using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using QuickSave.API;
using StardewModdingAPI;
using StardewValley;

namespace QuickSave.Core;

/// <summary>
/// Orchestrates manual quick save and quick load on the game thread.
///
/// Save: validate state -> SavingEvent (FTM writes its sidecar) -> extract FTM objects ->
/// type audit -> build + serialize vanilla XML -> capture FTM sidecar bytes -> restore
/// extracted objects -> SavedEvent -> sealed file transaction.
///
/// Load: select + verify a generation -> deferred to the next UpdateTicked (SMAPI's
/// Android button closes the options menu after TryLoad returns) -> restore FTM sidecars ->
/// LoadingEvent -> SaveGame.Load -> wait for SaveLoaded/UpdateTicked -> LoadedEvent.
/// </summary>
internal sealed class SaveService
{
    private const int LoadTimeoutSeconds = 120;
    private const int LoadStartGraceMs = 8000;
    private static readonly TimeSpan StuckBusyAge = TimeSpan.FromMinutes(10);

    private readonly ModConfig config;
    private readonly QuickSaveApi api;
    private readonly Func<string> savesRootProvider;
    private readonly Func<string?> modsRootProvider;
    private readonly Func<bool> ftmLoadedProvider;
    private readonly Func<string> modDirectoryProvider;
    private readonly Func<string, object?, string> translate;
    private readonly Action<string, bool> hud;
    private readonly BusyGuard busy = new BusyGuard();
    private StorageResolution? storageResolution;

    private long attempts;

    // Deferred load: TryLoad validated and reserved the busy token; the real load starts on the next tick.
    private bool loadPending;
    private LoadSelection? pendingSelection;
    private string pendingSlot = string.Empty;
    private string pendingToken = string.Empty;
    private string pendingSource = string.Empty;
    private string pendingAttempt = string.Empty;
    private bool pendingTitleLoad;
    private string pendingTitleSaveName = string.Empty;
    private string lastPauseSaveSignature = string.Empty;
    private long lastPauseSaveAtMs;

    private ActiveLoad? activeLoad;
    private bool recoveryNotifyPending;
    // If restoring the original save name fails after a staged load, keep retrying so a
    // later vanilla save cannot be written under the temporary load folder name.
    private string? pendingSaveNameRestore;
    private long nextSaveNameRestoreMs;

    public SaveService(
        ModConfig config,
        QuickSaveApi api,
        Func<string> savesRootProvider,
        Func<string?> modsRootProvider,
        Func<bool> ftmLoadedProvider,
        Func<string> modDirectoryProvider,
        Func<string, object?, string> translate,
        Action<string, bool> hud)
    {
        this.config = config;
        this.api = api;
        this.savesRootProvider = savesRootProvider;
        this.modsRootProvider = modsRootProvider;
        this.ftmLoadedProvider = ftmLoadedProvider;
        this.modDirectoryProvider = modDirectoryProvider;
        this.translate = translate;
        this.hud = hud;
    }

    public bool IsBusy => this.busy.IsBusy || this.loadPending || this.activeLoad != null;

    public bool IsLoadActive => this.loadPending || this.activeLoad != null;

    private bool IsFtmRuntimeLoaded()
    {
        try
        {
            return this.ftmLoadedProvider();
        }
        catch (Exception ex)
        {
            ModLog.Warn("Could not verify whether Farm Type Manager is loaded: " + ex.GetType().Name + ": " + ex.Message);
            return false;
        }
    }

    private bool Diagnostics => this.config.EnableDiagnostics;

    // ------------------------------------------------------------------
    // Startup recovery
    // ------------------------------------------------------------------

    public void RecoverOnStartup()
    {
        try
        {
            SlotStore store = this.GetStore();
            bool changed = store.RecoverAll(this.Diagnostics);
            this.CleanupStaleLoadStaging();
            ModLog.Info("Startup recovery completed (changed=" + changed.ToString() + ").");
            if (changed)
            {
                this.recoveryNotifyPending = true;
            }
        }
        catch (Exception ex)
        {
            ModLog.Error("Startup recovery failed: " + ex);
        }
    }

    // ------------------------------------------------------------------
    // Save
    // ------------------------------------------------------------------

    public bool TryManualSave(string source, bool preserveEmergencyMarker = false)
    {
        string attempt = this.NextAttempt("save");
        if (!this.TryReserveBusy("save", out string token))
        {
            this.Show("notify.busy", true);
            return false;
        }

        var watch = System.Diagnostics.Stopwatch.StartNew();
        bool savingFlag = false;
        bool savedEventRaised = false;
        FtmExtraction? extraction = null;
        FtmSidecarBaseline? ftmBaseline = null;
        string expectedFtmSidecarName = string.Empty;
        string[] ftmActiveOwners = Array.Empty<string>();
        try
        {
            ModLog.Info("[" + attempt + "] save requested (source=" + source + ")");
            if (!this.CheckGameReady(isSave: true, out string denyKey))
            {
                ModLog.Info("[" + attempt + "] save denied: " + denyKey);
                this.Show(denyKey, true);
                return false;
            }

            this.Show("notify.saving", false);
            SlotStore store = this.GetStore();
            string slot = this.ResolveSlot();
            string? modsRoot = this.modsRootProvider();
            List<string> ftmOwners = !string.IsNullOrWhiteSpace(modsRoot)
                ? FtmSidecarStore.FindFtmOwners(modsRoot, this.Diagnostics)
                : new List<string>();
            bool ftmRuntimeLoaded = this.IsFtmRuntimeLoaded();
            string currentSaveNameForFtm = Game1.GetSaveGameName(set_value: false) ?? string.Empty;
            expectedFtmSidecarName = currentSaveNameForFtm + "_" + Game1.uniqueIDForThisGame.ToString(CultureInfo.InvariantCulture) + FtmSidecarStore.Suffix;
            if (this.config.EnableFtmSidecarSnapshots && ftmRuntimeLoaded && !string.IsNullOrWhiteSpace(modsRoot) && ftmOwners.Count > 0)
            {
                ftmBaseline = FtmSidecarStore.CaptureBaseline(modsRoot, ftmOwners, expectedFtmSidecarName, this.Diagnostics);
            }
            if (this.config.EnableFtmSidecarSnapshots && ftmRuntimeLoaded && string.IsNullOrWhiteSpace(modsRoot))
                throw new SaveAbortedException("Farm Type Manager is loaded, but the Mods root is unavailable; refusing to create a generation without its sidecars.");
            if (this.config.EnableFtmSidecarSnapshots && ftmRuntimeLoaded && ftmOwners.Count == 0)
                throw new SaveAbortedException("Farm Type Manager is loaded, but no FTM owner manifests were discovered; refusing to create an unverifiable sidecar snapshot.");
            if (this.config.EnableFtmSidecarSnapshots && ftmOwners.Count > 0 && !ftmRuntimeLoaded)
                throw new SaveAbortedException("FTM manifests were found, but Farm Type Manager is not loaded; refusing to create a generation without its QuickSave lifecycle.");
            if (this.config.EnableFtmSidecarSnapshots)
            {
                ModLog.Debug(this.Diagnostics, "[" + attempt + "] slot=" + slot + ", modsRoot=" + (modsRoot ?? "<unavailable>") + ", FTM owners=[" + string.Join(", ", ftmOwners) + "], ftmLoaded=" + ftmRuntimeLoaded.ToString(CultureInfo.InvariantCulture) + ".");
                if (string.IsNullOrWhiteSpace(modsRoot))
                {
                    ModLog.Warn("[" + attempt + "] FTM sidecar snapshots are enabled but the Mods folder is unavailable; FTM QuickSave sidecar files cannot be captured/restored for this save. Configure ModsRootPath or verify mod folder layout.");
                }
            }
            else if (ftmOwners.Count > 0)
            {
                ModLog.Warn("[" + attempt + "] FTM owners were detected, but FTM sidecar snapshots are disabled; this generation will not contain FTM sidecar state.");
            }

            ModLog.Debug(this.Diagnostics, "[" + attempt + "] API subscribers: " + this.api.DescribeHandlers());

            // 1. Saving lifecycle: Farm Type Manager writes its _QuickSave sidecar and
            //    removes tracked spawns/objects from the live world here.
            this.api.SetSaving(true);
            savingFlag = true;
            EventRaiseResult savingRaise = this.api.RaiseSaving();
            ModLog.Info("[" + attempt + "] SavingEvent raised (handlers=" + savingRaise.HandlerCount.ToString(CultureInfo.InvariantCulture) + ", failures=" + savingRaise.Failures.Count.ToString(CultureInfo.InvariantCulture) + ").");
            if (savingRaise.AnyFailed)
            {
                throw new SaveAbortedException("SavingEvent handler failed: " + savingRaise.FailureSummary);
            }
            if (this.config.EnableFtmSidecarSnapshots && ftmOwners.Count > 0 && savingRaise.HandlerCount == 0)
            {
                throw new SaveAbortedException("FTM owners are installed, but no QuickSave SavingEvent subscriber was registered; refusing to save an FTM-incomplete generation.");
            }

            // 2. Temporarily pull Farm Type Manager objects out of location.objects so the
            //    vanilla serializer never sees a FarmTypeManager type.
            extraction = SaveGraphInspector.ExtractFtmObjects();
            ModLog.Info("[" + attempt + "] temporarily extracted " + extraction.Objects.Count.ToString(CultureInfo.InvariantCulture) + " Farm Type Manager object(s).");

            // 3. Fail-closed preflight audit of the remaining polymorphic slots.
            TypeAuditResult audit = SaveGraphInspector.Audit(this.Diagnostics);
            if (!audit.Ok)
            {
                string detail = string.Join("; ", audit.Findings.Take(8).Select(f => f.Slot + " -> " + f.TypeName + " [" + f.Assembly + "]"));
                throw new SaveAbortedException("unsupported mod types in the save graph (" + audit.Findings.Count.ToString(CultureInfo.InvariantCulture) + "): " + detail);
            }

            // 4. Build and serialize the vanilla save snapshot.
            SnapshotPayload payload = SnapshotBuilder.Build(this.config.VerifySnapshotRoundTrip, this.Diagnostics, this.api);
            ModLog.Info("[" + attempt + "] snapshot serialized: data=" + payload.DataBytes.LongLength.ToString(CultureInfo.InvariantCulture) + " bytes (" + Hashing.Sha256Hex(payload.DataBytes) + "), info=" + payload.InfoBytes.LongLength.ToString(CultureInfo.InvariantCulture) + " bytes (" + Hashing.Sha256Hex(payload.InfoBytes) + "), dynamicMineLevels=" + payload.Summary.DynamicMineCount.ToString(CultureInfo.InvariantCulture) + " names=[" + string.Join(",", payload.Summary.DynamicMineNames) + "], dynamicVolcanoLevels=" + payload.Summary.DynamicVolcanoCount.ToString(CultureInfo.InvariantCulture) + " names=[" + string.Join(",", payload.Summary.DynamicVolcanoNames) + "].");

            // 5. Capture the FTM sidecar files FTM just wrote for this quick save.
            var ftmSet = new FtmSidecarSet();
            if (this.config.EnableFtmSidecarSnapshots && modsRoot != null && ftmOwners.Count > 0)
            {
                ftmSet = FtmSidecarStore.CaptureLive(modsRoot, ftmOwners, expectedFtmSidecarName, ftmBaseline, this.Diagnostics);
                ftmActiveOwners = ftmSet.Entries
                    .Select(entry => entry.Owner)
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(owner => owner, StringComparer.Ordinal)
                    .ToArray();
                if (ftmRuntimeLoaded)
                {
                    FtmRuntimeOwnerResolution runtimeOwners =
                        FtmRuntimeOwnerResolver.Resolve(modsRoot, ftmOwners, this.Diagnostics);
                    FtmRuntimeOwnerCoverageAssessment coverage =
                        FtmRuntimeOwnerCoverage.Assess(runtimeOwners, ftmActiveOwners);
                    ModLog.Info("[" + attempt + "] FTM save-time runtime owner coverage: resolved="
                        + runtimeOwners.IsResolved.ToString(CultureInfo.InvariantCulture)
                        + ", runtimeOwners=[" + string.Join(",", runtimeOwners.ActiveOwnerPaths) + "]"
                        + ", freshSidecars=[" + string.Join(",", ftmActiveOwners) + "]"
                        + ", complete=" + coverage.IsComplete.ToString(CultureInfo.InvariantCulture)
                        + (coverage.Reason.Length == 0 ? "." : ", reason=" + coverage.Reason));
                    if (!coverage.IsComplete)
                        throw new SaveAbortedException("FTM runtime owner/sidecar coverage is incomplete: " + coverage.Reason);
                }
                ModLog.Info("[" + attempt + "] FTM active-owner sidecar writes: discoveredManifests=" + ftmOwners.Count.ToString(CultureInfo.InvariantCulture)
                    + ", freshlyWrittenOwners=" + ftmActiveOwners.Length.ToString(CultureInfo.InvariantCulture)
                    + " [" + string.Join(",", ftmActiveOwners) + "]"
                    + ", unchangedOrInactive=[" + string.Join(",", ftmSet.UnchangedOwners) + "]"
                    + ", missing=[" + string.Join(",", ftmSet.MissingOwners) + "].");
                if (ftmRuntimeLoaded && ftmActiveOwners.Length == 0)
                    throw new SaveAbortedException("Farm Type Manager is loaded, but no current-save sidecar was freshly written during SavingEvent; refusing to commit an unverifiable FTM snapshot.");
            }

            if (modsRoot != null)
            {
                ModLog.Info("[" + attempt + "] FTM sidecars captured for snapshot: activeOwners=" + ftmActiveOwners.Length.ToString(CultureInfo.InvariantCulture)
                    + ", files=" + ftmSet.Entries.Count.ToString(CultureInfo.InvariantCulture)
                    + ", unchangedOrInactiveCandidates=" + ftmSet.UnchangedOwners.Count.ToString(CultureInfo.InvariantCulture)
                    + ", missingCandidates=" + ftmSet.MissingOwners.Count.ToString(CultureInfo.InvariantCulture) + ".");
            }

            // 6. Put the extracted FTM objects back before SavedEvent runs, and verify each one.
            bool restored = SaveGraphInspector.RestoreFtmObjects(extraction, out string restoreError);
            if (!restored)
            {
                throw new SaveAbortedException("could not restore extracted Farm Type Manager objects: " + restoreError);
            }

            extraction = null; // everything is back in the live world

            // 7. Saved lifecycle: FTM resets its GameIsSaving flag and restores protected spawns
            //    from the sidecar it keeps in memory.
            EventRaiseResult savedRaise = this.api.RaiseSaved();
            savedEventRaised = true;
            ModLog.Info("[" + attempt + "] SavedEvent raised (handlers=" + savedRaise.HandlerCount.ToString(CultureInfo.InvariantCulture) + ", failures=" + savedRaise.Failures.Count.ToString(CultureInfo.InvariantCulture) + ").");
            this.api.SetSaving(false);
            savingFlag = false;
            if (savedRaise.AnyFailed)
            {
                throw new SaveAbortedException("SavedEvent handler failed: " + savedRaise.FailureSummary);
            }

            // 8. Seal the generation through the crash-safe store.
            string txId = this.NextTxId("save");
            string nonce = Guid.NewGuid().ToString("N");
            payload.Summary.FtmOwnerCount = ftmActiveOwners.Length;
            payload.Summary.FtmOwnerPaths = ftmActiveOwners;
            GenerationBuild build = GenerationFiles.Build(slot, nonce, txId, payload.DataBytes, payload.InfoBytes, payload.DynamicLocationsBytes, ftmSet, payload.Summary);
            ModLog.Info("[" + attempt + "] committing generation to slot '" + slot + "' (tx=" + txId + ", nonce=" + nonce + ").");
            CommitResult commit = store.Commit(slot, build, txId, nonce, this.Diagnostics);
            if (!commit.Ok)
            {
                throw new SaveAbortedException("commit failed: " + commit.Error);
            }

            if (!preserveEmergencyMarker)
            {
                try { EmergencyBackupMarker.Clear(store); }
                catch (Exception markerError) { ModLog.Warn("Could not clear previous Android emergency marker after a new QuickSave: " + markerError.Message); }
            }

            string saveName = payload.Summary.SaveName.Length > 0 ? payload.Summary.SaveName : slot;
            ModLog.Info("[" + attempt + "] SAVE OK slot='" + slot + "' action=" + commit.Action + " nonce=" + nonce + " dataSha256=" + Hashing.Sha256Hex(payload.DataBytes) + " infoSha256=" + Hashing.Sha256Hex(payload.InfoBytes) + " ftmManifestCandidates=" + ftmOwners.Count.ToString(CultureInfo.InvariantCulture) + " ftmActiveOwners=" + ftmActiveOwners.Length.ToString(CultureInfo.InvariantCulture) + " ftmFiles=" + ftmSet.Entries.Count.ToString(CultureInfo.InvariantCulture) + " durationMs=" + watch.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture));
            this.Show("button.save.done", false, new { save = saveName });
            if (this.recoveryNotifyPending)
            {
                this.recoveryNotifyPending = false;
                this.Show("notify.recovered", false);
            }

            return true;
        }
        catch (Exception ex)
        {
            string reason = ShortReason(ex);
            ModLog.Error("[" + attempt + "] SAVE FAILED: " + reason + " | " + ex.ToString());
            this.Show("button.save.failed", true, new { reason });
            return false;
        }
        finally
        {
            // If anything threw after objects were extracted, put them back (best effort, verified).
            if (extraction != null)
            {
                try
                {
                    if (!SaveGraphInspector.RestoreFtmObjects(extraction, out string error))
                    {
                        ModLog.Error("[" + attempt + "] cleanup could not restore all extracted objects: " + error);
                    }
                }
                catch (Exception ex)
                {
                    ModLog.Error("[" + attempt + "] cleanup of extracted objects threw: " + ex.Message);
                }
            }

            // If SavingEvent ran but SavedEvent did not, still notify subscribers so FTM's
            // GameIsSaving flag is reset and its protected spawns are re-added to the world.
            if (savingFlag && !savedEventRaised)
            {
                try
                {
                    EventRaiseResult late = this.api.RaiseSaved();
                    ModLog.Warn("[" + attempt + "] SavedEvent raised during failure cleanup (handlers=" + late.HandlerCount.ToString(CultureInfo.InvariantCulture) + ", failures=" + late.Failures.Count.ToString(CultureInfo.InvariantCulture) + ").");
                    if (late.AnyFailed)
                    {
                        ModLog.Error("[" + attempt + "] failure cleanup SavedEvent handlers failed: " + late.FailureSummary);
                    }
                }
                catch (Exception ex)
                {
                    ModLog.Error("[" + attempt + "] failure cleanup SavedEvent threw: " + ex.Message);
                }
                finally
                {
                    this.api.SetSaving(false);
                    savingFlag = false;
                }
            }
            else if (savingFlag)
            {
                // Defensive: ensure IsSaving is never left stuck true on any unexpected path.
                this.api.SetSaving(false);
                savingFlag = false;
            }

            this.api.SetSaving(false);
            this.busy.Release(token);

            ModLog.Info("[" + attempt + "] save attempt finished in " + watch.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture) + " ms.");
        }
    }


    // Android pause callback runs synchronously on MonoGame's game worker thread.
    public bool TrySaveForAndroidPause()
    {
        try
        {
            if (!this.CanSaveForAndroidPause(out string signature)) return false;
            long now = Environment.TickCount64;
            if (string.Equals(signature, this.lastPauseSaveSignature, StringComparison.Ordinal) && now - this.lastPauseSaveAtMs < 10000)
                return false;

            string slot = this.ResolveSlot();
            if (!this.TryManualSave("SMAPI Android worker-thread pause backup", preserveEmergencyMarker: true))
                return false;

            SlotStore store = this.GetStore();
            LoadSelection selection = store.SelectForLoad(slot, this.Diagnostics);
            if (selection.Kind != "active" || selection.Generation == null)
            {
                ModLog.Error("Android pause backup committed but active generation failed re-verification; no marker written.");
                return false;
            }

            Dictionary<string, string> meta = selection.Generation.Meta ?? new Dictionary<string, string>();
            string saveName = KeyValueFile.Get(meta, "saveName");
            if (string.IsNullOrWhiteSpace(saveName)
                || !ulong.TryParse(KeyValueFile.Get(meta, "uniqueId"), NumberStyles.None, CultureInfo.InvariantCulture, out ulong uniqueId)
                || uniqueId == 0)
                return false;

            var marker = new EmergencyBackupMarkerData
            {
                Slot = slot, Nonce = selection.Generation.Nonce, SaveName = saveName, UniqueId = uniqueId,
                CreatedUtcTicks = DateTime.UtcNow.Ticks, Day = Game1.dayOfMonth, Season = Game1.currentSeason ?? string.Empty,
                Year = Game1.year, TimeOfDay = Game1.timeOfDay, LocationName = Game1.currentLocation?.NameOrUniqueName ?? string.Empty,
            };
            EmergencyBackupMarker.Write(store, marker);
            this.lastPauseSaveSignature = signature;
            this.lastPauseSaveAtMs = Environment.TickCount64;
            ModLog.Info("ANDROID_PAUSE_BACKUP_READY slot='" + slot + "' nonce=" + marker.Nonce + ".");
            return true;
        }
        catch (Exception ex)
        {
            ModLog.Warn("Android pause backup failed safely: " + ex);
            return false;
        }
    }

    public bool HasValidEmergencyBackup()
    {
        try { return this.TryGetValidEmergencyBackup(out _, out _, out _); }
        catch (Exception ex) { ModLog.Warn("Emergency backup validation failed: " + ex.Message); return false; }
    }

    public void DiscardEmergencyBackup()
    {
        try { EmergencyBackupMarker.Clear(this.GetStore()); }
        catch (Exception ex) { ModLog.Warn("Could not discard emergency marker: " + ex.Message); }
    }

    public bool TryLoadFromTitle()
    {
        string attempt = this.NextAttempt("title-recovery");
        if (Context.IsWorldReady || Game1.gameMode == 3 || Game1.currentLoader != null || Game1.exitToTitle)
            return false;
        if (!this.TryReserveBusy("title-recovery", out string token)) return false;

        bool handedOff = false;
        try
        {
            if (!this.TryGetValidEmergencyBackup(out EmergencyBackupMarkerData? marker, out LoadSelection? selection, out string reason)
                || marker == null || selection == null)
            {
                ModLog.Warn("[" + attempt + "] emergency recovery unavailable: " + reason);
                return false;
            }

            this.loadPending = true;
            this.pendingSelection = selection;
            this.pendingSlot = marker.Slot;
            this.pendingToken = token;
            this.pendingSource = "SMAPI Android title-screen emergency recovery";
            this.pendingAttempt = attempt;
            this.pendingTitleLoad = true;
            this.pendingTitleSaveName = marker.SaveName;
            handedOff = true;
            ModLog.Info("[" + attempt + "] title recovery queued for slot='" + marker.Slot + "' nonce=" + marker.Nonce + ".");
            return true;
        }
        catch (Exception ex)
        {
            ModLog.Error("[" + attempt + "] title recovery request failed: " + ex);
            return false;
        }
        finally
        {
            if (!handedOff) this.busy.Release(token);
        }
    }

    public void OnVanillaSaved()
    {
        try
        {
            EmergencyBackupMarker.Clear(this.GetStore());
            this.lastPauseSaveSignature = string.Empty;
            this.lastPauseSaveAtMs = 0;
            ModLog.Info("Android emergency marker cleared after vanilla Saved event.");
        }
        catch (Exception ex) { ModLog.Warn("Could not clear emergency marker after vanilla save: " + ex.Message); }
    }

    private bool CanSaveForAndroidPause(out string signature)
    {
        signature = string.Empty;
        if (!Context.IsWorldReady || !Context.IsMainPlayer || Context.IsMultiplayer
            || Context.HasRemotePlayers || Context.IsSplitScreen || Game1.player == null || Game1.currentLocation == null
            || Game1.exitToTitle || Game1.gameMode != 3 || Game1.currentLoader != null
            || SaveGame.saveInProgress || SaveGame.IsProcessing || Game1.isFestival() || Game1.eventUp
            || Game1.CurrentEvent != null || Game1.farmEvent != null || Game1.isWarping || Game1.newDay
            || Game1.player.isInBed.Value)
            return false;
        if (Game1.options != null && !Game1.options.autoSave) return false;
        if (Game1.activeClickableMenu != null
            && Game1.activeClickableMenu is not StardewValley.Menus.GameMenu
            && Game1.activeClickableMenu is not StardewValley.Menus.OptionsPage)
            return false;

        signature = Game1.uniqueIDForThisGame.ToString(CultureInfo.InvariantCulture) + ":"
            + Game1.year.ToString(CultureInfo.InvariantCulture) + ":" + Game1.currentSeason + ":"
            + Game1.dayOfMonth.ToString(CultureInfo.InvariantCulture) + ":" + Game1.timeOfDay.ToString(CultureInfo.InvariantCulture) + ":"
            + Game1.currentLocation.NameOrUniqueName + ":" + Game1.player.TilePoint.X.ToString(CultureInfo.InvariantCulture)
            + "," + Game1.player.TilePoint.Y.ToString(CultureInfo.InvariantCulture);
        return true;
    }

    private bool TryGetValidEmergencyBackup(out EmergencyBackupMarkerData? marker, out LoadSelection? selection, out string reason)
    {
        marker = null; selection = null; reason = string.Empty;
        SlotStore store = this.GetStore();
        if (!EmergencyBackupMarker.TryRead(store, out EmergencyBackupMarkerData? candidate, out reason) || candidate == null)
            return false;

        GenerationVerifyResult active = GenerationVerifier.Verify(store.ActiveDir(candidate.Slot), candidate.Slot);
        GenerationVerifyResult previous = GenerationVerifier.Verify(store.PreviousDir(candidate.Slot), candidate.Slot);
        GenerationVerifyResult? match = active.Ok && active.Nonce == candidate.Nonce ? active
            : previous.Ok && previous.Nonce == candidate.Nonce ? previous : null;
        string kind = ReferenceEquals(match, active) && match != null ? "active" : "previous";
        if (match == null)
        {
            reason = "marker nonce doesn't match a verified active or previous generation";
            EmergencyBackupMarker.Clear(store);
            return false;
        }

        Dictionary<string, string> meta = match.Meta ?? new Dictionary<string, string>();
        if (KeyValueFile.Get(meta, "saveName") != candidate.SaveName
            || KeyValueFile.Get(meta, "uniqueId") != candidate.UniqueId.ToString(CultureInfo.InvariantCulture))
        {
            reason = "marker identity doesn't match generation metadata";
            EmergencyBackupMarker.Clear(store);
            return false;
        }

        string folder = SaveGame.FilterFileName(candidate.SaveName) + "_" + candidate.UniqueId.ToString(CultureInfo.InvariantCulture);
        if (string.IsNullOrWhiteSpace(folder) || folder.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || Path.GetFileName(folder) != folder)
        {
            reason = "marker resolves to an unsafe vanilla save folder";
            EmergencyBackupMarker.Clear(store);
            return false;
        }
        string vanillaFile = Path.Combine(Path.GetFullPath(this.savesRootProvider()), folder, folder);
        if (!File.Exists(vanillaFile))
        {
            reason = "original vanilla save file is missing";
            EmergencyBackupMarker.Clear(store);
            return false;
        }
        DateTime markerTime = new DateTime(candidate.CreatedUtcTicks, DateTimeKind.Utc);
        if (File.GetLastWriteTimeUtc(vanillaFile) > markerTime.AddSeconds(2))
        {
            reason = "regular vanilla save is newer than emergency snapshot";
            EmergencyBackupMarker.Clear(store);
            return false;
        }

        marker = candidate;
        selection = new LoadSelection { Kind = kind, Generation = match };
        reason = "verified";
        return true;
    }

    // ------------------------------------------------------------------
    // Load
    // ------------------------------------------------------------------

    public bool TryManualLoad(string source)
    {
        string attempt = this.NextAttempt("load");
        if (!this.TryReserveBusy("load", out string token))
        {
            this.Show("notify.busy", true);
            return false;
        }

        bool handedOff = false;
        try
        {
            ModLog.Info("[" + attempt + "] load requested (source=" + source + ")");
            if (!this.CheckGameReady(isSave: false, out string denyKey))
            {
                ModLog.Info("[" + attempt + "] load denied: " + denyKey);
                this.Show(denyKey, true);
                return false;
            }

            SlotStore store = this.GetStore();
            string slot = this.ResolveSlot();
            LoadSelection selection = store.SelectForLoad(slot, this.Diagnostics);
            if (selection.Kind == "nosave" || selection.Generation == null)
            {
                ModLog.Warn("[" + attempt + "] load unavailable for slot '" + slot + "': " + selection.Error);
                this.Show(selection.Kind == "nosave" ? "button.load.nosave" : "button.load.corrupt", true);
                return false;
            }

            if (selection.Kind != "active" && selection.Kind != "previous")
            {
                ModLog.Error("[" + attempt + "] load refused: active and previous generations are unusable for slot '" + slot + "': " + selection.Error);
                this.Show("button.load.corrupt", true);
                return false;
            }

            GenerationVerifyResult generation = selection.Generation;
            ModLog.Info("[" + attempt + "] selected " + selection.Kind + " generation for slot '" + slot + "' (" + generation.DisplayName + ", nonce=" + generation.Nonce + ", dir=" + generation.Dir + ").");

            // Do not call SaveGame.Load from inside the options-button click: SMAPI Android
            // closes the options page right after TryLoad returns. Start on the next tick.
            this.loadPending = true;
            this.pendingSelection = selection;
            this.pendingSlot = slot;
            this.pendingToken = token;
            this.pendingSource = source;
            this.pendingAttempt = attempt;
            handedOff = true;
            this.Show("notify.loading", false);
            ModLog.Info("[" + attempt + "] load scheduled for the next UpdateTicked.");
            return true;
        }
        catch (Exception ex)
        {
            string reason = ShortReason(ex);
            ModLog.Error("[" + attempt + "] LOAD REQUEST FAILED: " + reason + " | " + ex);
            this.Show("button.load.failed", true, new { reason });
            return false;
        }
        finally
        {
            if (!handedOff)
            {
                this.busy.Release(token);
            }
        }
    }

    /// <summary>Starts a scheduled load; called at the beginning of UpdateTicked.</summary>
    private void BeginPendingLoad()
    {
        if (!this.loadPending)
        {
            return;
        }

        LoadSelection? selection = this.pendingSelection;
        string slot = this.pendingSlot;
        string token = this.pendingToken;
        string attempt = this.pendingAttempt;
        string source = this.pendingSource;
        bool fromTitle = this.pendingTitleLoad;
        string titleSaveName = this.pendingTitleSaveName;
        this.loadPending = false;
        this.pendingSelection = null;
        this.pendingSlot = string.Empty;
        this.pendingToken = string.Empty;
        this.pendingAttempt = string.Empty;
        this.pendingSource = string.Empty;
        this.pendingTitleLoad = false;
        this.pendingTitleSaveName = string.Empty;

        if (fromTitle)
        {
            if (!this.TryGetValidEmergencyBackup(out EmergencyBackupMarkerData? freshMarker, out LoadSelection? freshSelection, out string freshReason)
                || freshMarker == null || freshSelection?.Generation == null
                || !string.Equals(freshMarker.SaveName, titleSaveName, StringComparison.Ordinal)
                || !string.Equals(freshSelection.Generation.Nonce, selection?.Generation?.Nonce, StringComparison.Ordinal))
            {
                ModLog.Error("[" + attempt + "] title emergency marker failed revalidation before staging: " + freshReason);
                this.busy.Release(token);
                return;
            }
            selection = freshSelection;
        }

        if (selection?.Generation == null || (selection.Kind != "active" && selection.Kind != "previous"))
        {
            ModLog.Error("[" + attempt + "] scheduled load lost its generation selection.");
            this.Show("button.load.corrupt", true);
            this.busy.Release(token);
            return;
        }

        string txId = this.NextTxId("load");
        var load = new ActiveLoad
        {
            Attempt = attempt,
            Slot = slot,
            TxId = txId,
            Token = token,
            Selection = selection,
            Source = source,
            FromTitle = fromTitle,
            OriginalSaveName = fromTitle ? titleSaveName : null,
            StartMs = Environment.TickCount64,
        };
        if (RuntimeSnapshotState.TryRead(selection.Generation.Meta, out RuntimeSnapshotState? runtimeState, out bool legacyState, out string runtimeStateError))
        {
            load.RuntimeState = runtimeState;
        }
        else if (legacyState)
        {
            load.RuntimeStateLegacy = true;
        }
        else
        {
            load.RuntimeStateError = runtimeStateError;
        }
        this.activeLoad = load;

        try
        {
            // Re-check state after the one-tick handoff. Title recovery is allowed only
            // while no world is loaded; ordinary QuickLoad still requires a live world.
            if (fromTitle)
            {
                if (Context.IsWorldReady || Game1.gameMode == 3 || Game1.currentLoader != null || Game1.exitToTitle)
                    throw new LoadAbortedException("title screen changed before emergency recovery started");
            }
            else if (!this.CheckGameReady(isSave: false, out string denyKey))
                throw new LoadAbortedException("game state changed before load started: " + denyKey);

            // Keep the title menu alive for native Continue recovery.
            if (!fromTitle && Game1.activeClickableMenu != null)
            {
                ModLog.Debug(this.Diagnostics, "[" + attempt + "] closing the active menu before loading.");
                Game1.exitActiveMenu();
            }

            Dictionary<string, string> generationMeta = selection.Generation.Meta ?? new Dictionary<string, string>();
            string dynamicSerializationMode = KeyValueFile.Get(generationMeta, "dynamicSerializationMode");
            int generationMineCount = KeyValueFile.GetInt(generationMeta, "dynamicMineCount", 0);
            int generationVolcanoCount = KeyValueFile.GetInt(generationMeta, "dynamicVolcanoCount", 0);
            bool runtimeTargetsGeneratedDungeon = load.RuntimeState != null
                && DynamicLocationSnapshot.IsGeneratedLocationName(load.RuntimeState.LocationName);
            bool sidecarGeneratedLocations = string.Equals(dynamicSerializationMode, DynamicLocationSnapshot.SerializationMode, StringComparison.Ordinal);
            bool legacyLocationsOnly = string.Equals(dynamicSerializationMode, "vanilla-locations-only", StringComparison.Ordinal);
            bool hasDynamicLocations = generationMineCount > 0 || generationVolcanoCount > 0 || runtimeTargetsGeneratedDungeon;
            if (hasDynamicLocations && !sidecarGeneratedLocations && !legacyLocationsOnly)
            {
                throw new LoadAbortedException("unsafe legacy generation embeds dynamic dungeon objects in the vanilla XML; this build refuses it because Stardew deserializes that graph on a worker thread. Create a new QuickSave with the sidecar build. The original save is unchanged.");
            }
            if (sidecarGeneratedLocations && generationMineCount + generationVolcanoCount > 0
                && !File.Exists(selection.Generation.DynamicLocationsPath))
            {
                throw new LoadAbortedException("generated-location sidecar is missing; refusing to load an incomplete snapshot");
            }
            if (legacyLocationsOnly && hasDynamicLocations)
            {
                ModLog.Warn("[" + attempt + "] legacy locations-only generation has no generated-floor sidecar; floors may be regenerated and this load cannot be exact.");
            }

            // 1. Restore FTM sidecars into the live Mods folders before LoadingEvent so
            //    FTM (and any other subscriber) sees the snapshotted sidecar state.
            string? modsRoot = this.modsRootProvider();
            List<string> currentFtmOwnerPaths = string.IsNullOrWhiteSpace(modsRoot) ? new List<string>() : FtmSidecarStore.FindFtmOwners(modsRoot, this.Diagnostics);
            bool modsRootAvailable = !string.IsNullOrWhiteSpace(modsRoot) && Directory.Exists(modsRoot);
            int savedFtmOwnerCount = KeyValueFile.GetInt(generationMeta, "ftmOwnerCount", -1);
            int expectedFtmSidecarCount = KeyValueFile.GetInt(generationMeta, "ftmCount", 0);
            var savedFtmOwnerPaths = new List<string>();
            if (savedFtmOwnerCount >= 0)
            {
                for (int i = 0; i < savedFtmOwnerCount; i++)
                {
                    savedFtmOwnerPaths.Add(KeyValueFile.Get(generationMeta, "ftmOwner." + i.ToString(CultureInfo.InvariantCulture)));
                }
            }

            string savedFarmName = KeyValueFile.Get(generationMeta, "saveName");
            string savedUniqueId = KeyValueFile.Get(generationMeta, "uniqueId");
            string expectedCurrentFtmFileName = savedFarmName + "_" + savedUniqueId + FtmSidecarStore.Suffix;

            FtmRestoreTransaction? ftm = null;
            if (this.config.EnableFtmSidecarSnapshots)
            {
                string quarantine = Path.Combine(this.GetStore().QuarantineRoot, "ftm-load-" + txId + "-" + Timestamp());
                ftm = FtmSidecarStore.PrepareRestore(selection.Generation.Dir, modsRoot ?? string.Empty, quarantine, currentFtmOwnerPaths, expectedCurrentFtmFileName, this.Diagnostics);
                load.Ftm = ftm;
            }

            int expectedCurrentFtmSidecarCount = ftm?.ExpectedCount ?? expectedFtmSidecarCount;
            FtmStateAssessment ftmAssessment = FtmStateVerifier.Assess(
                enabled: this.config.EnableFtmSidecarSnapshots,
                modsRootAvailable: modsRootAvailable,
                savedOwnerPaths: savedFtmOwnerPaths,
                savedOwnerCount: savedFtmOwnerCount,
                expectedSidecarCount: expectedCurrentFtmSidecarCount,
                currentOwnerPaths: currentFtmOwnerPaths,
                restoredSidecarCount: ftm?.RestoredCount ?? 0,
                skippedSidecarCount: ftm?.Skipped.Count ?? 0,
                ftmRuntimeLoaded: this.IsFtmRuntimeLoaded(),
                activeOwnersResolved: !this.IsFtmRuntimeLoaded(),
                compareOwnerPaths: false
            );
            load.FtmStateComplete = ftmAssessment.IsComplete;
            load.FtmStateError = ftmAssessment.Reason;

            ModLog.Info("[" + attempt + "] FTM sidecars prepared for load: enabled=" + this.config.EnableFtmSidecarSnapshots
                + ", ownersAtLoad=" + currentFtmOwnerPaths.Count.ToString(CultureInfo.InvariantCulture) + " [" + string.Join(",", currentFtmOwnerPaths) + "]"
                + ", ftmLoaded=" + this.IsFtmRuntimeLoaded().ToString(CultureInfo.InvariantCulture)
                + ", ownersAtSave=" + savedFtmOwnerCount.ToString(CultureInfo.InvariantCulture) + " [" + string.Join(",", savedFtmOwnerPaths) + "]"
                + ", manifestEntries=" + expectedFtmSidecarCount.ToString(CultureInfo.InvariantCulture)
                + ", expectedCurrentSave=" + expectedCurrentFtmSidecarCount.ToString(CultureInfo.InvariantCulture)
                + ", restored=" + (ftm?.RestoredCount ?? 0).ToString(CultureInfo.InvariantCulture)
                + ", ignoredLegacy=" + (ftm?.IgnoredLegacyCount ?? 0).ToString(CultureInfo.InvariantCulture)
                + ", quarantinedStale=" + (ftm?.Quarantined.Count ?? 0).ToString(CultureInfo.InvariantCulture)
                + ", skipped=" + (ftm?.Skipped.Count ?? 0).ToString(CultureInfo.InvariantCulture) + ".");
            if (!load.FtmStateComplete)
            {
                ModLog.Warn("[" + attempt + "] FTM state is incomplete; QuickLoad will report LOAD PARTIAL: " + load.FtmStateError);
            }

            // 2. Loading lifecycle: IsLoading stays true through SaveLoaded + DayStarted
            //    (FTM reads its _QuickSave sidecar in DayStarted) until CompleteLoad().
            this.api.SetLoading(true);
            load.LoadingFlagSet = true;
            EventRaiseResult loadingRaise = this.api.RaiseLoading();
            load.LoadingEventRaised = true;
            ModLog.Info("[" + attempt + "] LoadingEvent raised (handlers=" + loadingRaise.HandlerCount.ToString(CultureInfo.InvariantCulture) + ", failures=" + loadingRaise.Failures.Count.ToString(CultureInfo.InvariantCulture) + ").");
            if (loadingRaise.AnyFailed)
            {
                throw new LoadAbortedException("LoadingEvent handler failed: " + loadingRaise.FailureSummary);
            }

            SaveGame.CancelToTitle = false;

            // Android 1.6.15 SaveGame.Load expects a save NAME (folder name under Saves root),
            // not a full path. It resolves to Saves/<name>/<name> and Saves/<name>/SaveGameInfo.
            // Stage our generation into a clearly-namespaced temporary save folder, load by name,
            // then clean it up after the load completes/fails. This never touches the real vanilla slot.
            //
            // IMPORTANT: SaveGame.Load sets Game1 save name from the filename (first '_' segment).
            // The temp name must not start with '_' and must not look like a real slot. We also
            // capture and restore the original save name so vanilla save identity is not polluted.
            string tempLoadName = LoadStagingOwnership.CreateName();
            string savesRoot = this.savesRootProvider();
            string tempLoadDir = Path.Combine(savesRoot, tempLoadName);
            string capturedOriginal = Game1.GetSaveGameName(set_value: false) ?? string.Empty;
            string? pendingOriginal = this.pendingSaveNameRestore;
            if (fromTitle)
            {
                if (string.IsNullOrWhiteSpace(load.OriginalSaveName) || IsKnownTempLoadName(load.OriginalSaveName))
                    throw new LoadAbortedException("title recovery has no trusted original save name");
                this.pendingSaveNameRestore = null;
                ModLog.Info("[" + attempt + "] title recovery will restore original save name '" + load.OriginalSaveName + "'.");
            }
            else if (!IsKnownTempLoadName(capturedOriginal))
            {
                // Current name is a real slot name; this is the authoritative value to restore.
                load.OriginalSaveName = capturedOriginal;
                // If a stale pending value exists but the game already has a real name, clear the stale pending value.
                if (!string.IsNullOrWhiteSpace(pendingOriginal) && !string.Equals(pendingOriginal, capturedOriginal, StringComparison.Ordinal))
                {
                    ModLog.Warn("[" + attempt + "] clearing stale pending save-name restore ('" + pendingOriginal + "') because current save name is already real ('" + capturedOriginal + "').");
                }
                this.pendingSaveNameRestore = null;
            }
            else if (!string.IsNullOrWhiteSpace(pendingOriginal) && !IsKnownTempLoadName(pendingOriginal))
            {
                // Current name is stuck on temp staging, but we have the real original from a previous failed restore.
                load.OriginalSaveName = pendingOriginal;
                this.pendingSaveNameRestore = null; // re-established by RestoreOriginalSaveName if this attempt fails
                ModLog.Warn("[" + attempt + "] current save name is temp staging ('" + capturedOriginal + "'); using pending original '" + pendingOriginal + "' for post-load restore.");
            }
            else
            {
                // Current name is a temp staging name and we have no known-good original.
                // Leave null; we cannot safely guess the real slot name.
                load.OriginalSaveName = null;
                ModLog.Warn("[" + attempt + "] current save name is a temp staging name ('" + capturedOriginal + "') and no known-good original is pending; refusing to guess restore target.");
            }
            this.PrepareLoadStaging(tempLoadDir, tempLoadName, selection.Generation, attempt);
            load.TempLoadDir = tempLoadDir;
            load.TempLoadName = tempLoadName;

            // Do not mutate the live world until the selected generation has been staged and
            // verified successfully. A filesystem/staging failure above must leave the current
            // generated mine/volcano instances intact.
            string targetFloorName = load.RuntimeState?.LocationName ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(targetFloorName)
                && DynamicLocationSnapshot.IsGeneratedLocationName(targetFloorName))
            {
                DynamicLocationSnapshot.ClearGeneratedCachesForLoad(targetFloorName);
            }
            else if (generationMineCount + generationVolcanoCount > 0)
            {
                throw new LoadAbortedException("generated-floor snapshot has no trusted current-floor identity; refusing to clear any dungeon cache");
            }

            if (fromTitle)
            {
                // Consume only after generation, FTM sidecars and staging are prepared.
                // A crash before this point leaves the prompt available; a crash during
                // the actual loader cannot create an automatic title-screen crash loop.
                EmergencyBackupMarker.Clear(this.GetStore());
                ModLog.Info("[" + attempt + "] title emergency marker consumed immediately before SaveGame.Load.");
            }

            ModLog.Info("[" + attempt + "] calling SaveGame.Load('" + tempLoadName + "', emergency=false, backup=false) via staged folder '" + tempLoadDir + "' (originalSaveName='" + (load.OriginalSaveName ?? string.Empty) + "').");
            SaveGame.Load(tempLoadName, false, false);
            load.CallReturned = true;
            load.ReturnedMs = Environment.TickCount64;
            ModLog.Info("[" + attempt + "] SaveGame.Load returned: gameMode=" + Game1.gameMode.ToString(CultureInfo.InvariantCulture) + ", currentLoader=" + (Game1.currentLoader != null ? "set" : "null") + ".");
        }
        catch (Exception ex)
        {
            string reason = ShortReason(ex);
            ModLog.Error("[" + attempt + "] load could not start: " + reason + (ex is LoadAbortedException ? string.Empty : " | " + ex));
            this.FailActiveLoad(load, "could not start load: " + reason);
        }
    }

    /// <summary>Watchdog for an active load; called from UpdateTicked.</summary>
    private void MonitorActiveLoad()
    {
        ActiveLoad? load = this.activeLoad;
        if (load == null)
        {
            return;
        }

        string attempt = load.Attempt;
        try
        {
            long now = Environment.TickCount64;
            bool loader = Game1.currentLoader != null;
            int gameMode = Game1.gameMode;

            // Observe the vanilla loader's last yielded progress value without advancing it.
            // This helps distinguish XML deserialization, world initialization, and location loading.
            if (loader)
            {
                try
                {
                    int progress = Game1.currentLoader!.Current;
                    if (!load.LastLoaderProgress.HasValue || load.LastLoaderProgress.Value != progress)
                    {
                        load.LastLoaderProgress = progress;
                        load.LastLoaderProgressMs = now;
                        ModLog.Info("[" + attempt + "] vanilla loader progress changed: " + progress.ToString(CultureInfo.InvariantCulture)
                            + " (gameMode=" + gameMode.ToString(CultureInfo.InvariantCulture) + ").");
                    }
                }
                catch (Exception ex)
                {
                    ModLog.Debug(this.Diagnostics, "[" + attempt + "] vanilla loader progress is not readable yet: " + ex.GetType().Name);
                }
            }

            if (gameMode == 6 || loader)
            {
                if (!load.SawLoadingState)
                {
                    load.SawLoadingState = true;
                    ModLog.Info("[" + attempt + "] loading state observed: gameMode=" + gameMode.ToString(CultureInfo.InvariantCulture) + ", currentLoader=" + (loader ? "set" : "null"));
                }
            }

            if (Game1.exitToTitle)
            {
                this.FailActiveLoad(load, "the game is exiting to the title screen during the load");
                return;
            }

            if (now - load.StartMs > LoadTimeoutSeconds * 1000L)
            {
                this.FailActiveLoad(load, "load timed out after " + LoadTimeoutSeconds.ToString(CultureInfo.InvariantCulture) + " seconds");
                return;
            }

            // If SaveGame.Load returned but neither a loader nor load mode appeared within
            // the grace window, something (for example a denied permission prompt) stopped it.
            if (load.CallReturned && !load.SawLoadingState && !load.SawSaveLoaded && now - load.ReturnedMs > LoadStartGraceMs)
            {
                this.FailActiveLoad(load, "SaveGame.Load did not enter loading mode (gameMode=" + gameMode.ToString(CultureInfo.InvariantCulture) + ")");
                return;
            }

            if (load.SawDayStarted && gameMode == 3 && !loader && Context.IsWorldReady && Game1.currentLocation != null && !load.RuntimeStateFinalized)
            {
                // Reapply after every DayStarted subscriber has run. This prevents a mod's
                // day-start initialization from leaving the player at the vanilla bed/6 AM.
                this.ApplyRuntimeSnapshotState(load, "after DayStarted");
                // FTM reloads FarmDataList in its low-priority DayStarted handler,
                // after Content Patcher token updates. Compare against active packs, not all installed manifests.
                try
                {
                    this.AssessFtmRuntimeOwnersAfterDayStarted(load);
                }
                catch (Exception ftmAuditEx)
                {
                    load.FtmStateComplete = false;
                    load.FtmStateError = "post-DayStarted FTM owner audit failed: " + ShortReason(ftmAuditEx);
                    ModLog.Warn("[" + attempt + "] " + load.FtmStateError);
                }

                // Re-audit generated floors only after all DayStarted handlers ran.
                try
                {
                    this.AssessDynamicLocationState(load, DynamicLocationSnapshot.CaptureCurrentGeneratedLocations(load.RuntimeState?.LocationName ?? string.Empty));
                }
                catch (Exception auditEx)
                {
                    load.DynamicStateVerified = false;
                    load.DynamicStateComplete = false;
                    load.DynamicStateError = "post-DayStarted dungeon audit failed: " + ShortReason(auditEx);
                    ModLog.Warn("[" + attempt + "] " + load.DynamicStateError);
                }
                load.RuntimeStateFinalized = true;
            }

            // Some platform builds may omit DayStarted for a load. Give it a short grace
            // period; if it still hasn't fired, the SaveLoaded restore is the only available
            // point and the load is marked partial/unconfirmed rather than silently OK.
            if (load.SawSaveLoaded && !load.SawDayStarted && !load.RuntimeStateFinalized && now - load.SaveLoadedMs > 1000)
            {
                load.RuntimeStateFinalized = true;
                ModLog.Warn("[" + attempt + "] DayStarted was not observed after SaveLoaded; no post-DayStarted runtime-state reapply was possible.");
            }

            if (load.SawSaveLoaded && load.RuntimeStateFinalized && gameMode == 3 && !loader && Context.IsWorldReady && Game1.currentLocation != null)
            {
                this.CompleteActiveLoad(load);
                return;
            }
        }
        catch (Exception ex)
        {
            ModLog.Error("[" + attempt + "] load monitor failed: " + ex);
            this.FailActiveLoad(load, "load monitor error: " + ShortReason(ex));
        }
    }

    private void RestoreSaveNameBeforeModHandlers(ActiveLoad load)
    {
        string? original = load.OriginalSaveName;
        if (string.IsNullOrWhiteSpace(original))
        {
            ModLog.Warn("[" + load.Attempt + "] no original save name is available before SaveLoaded handlers; SMAPI CurrentSavePath may remain unavailable for mods that read save-local data.");
            return;
        }

        if (!this.TryRestoreSaveName(original, "[" + load.Attempt + "] before SaveLoaded compatibility handlers"))
        {
            ModLog.Warn("[" + load.Attempt + "] could not restore the original save name before SaveLoaded handlers.");
            return;
        }

        string? currentSavePath = Constants.CurrentSavePath;
        if (!string.IsNullOrWhiteSpace(currentSavePath) && Directory.Exists(currentSavePath))
        {
            ModLog.Info("[" + load.Attempt + "] SMAPI CurrentSavePath is available before SaveLoaded handlers: '" + currentSavePath + "'.");
        }
        else
        {
            ModLog.Warn("[" + load.Attempt + "] SMAPI CurrentSavePath is still unavailable before SaveLoaded handlers (saveName='" + original + "', uniqueId=" + Game1.uniqueIDForThisGame.ToString(CultureInfo.InvariantCulture) + "). Mods reading save-local paths may fail.");
        }

        this.LogCompatibilityState(load, "PreloadedAfterSaveNameRestore");
    }

    private void LogCompatibilityState(ActiveLoad load, string stage)
    {
        try
        {
            string saveName;
            try { saveName = Game1.GetSaveGameName(set_value: false) ?? "<null>"; }
            catch (Exception ex) { saveName = "<error:" + ex.GetType().Name + ">"; }

            string savePath;
            try { savePath = Constants.CurrentSavePath ?? "<null>"; }
            catch (Exception ex) { savePath = "<error:" + ex.GetType().Name + ">"; }

            bool savePathExists = false;
            try { savePathExists = !string.IsNullOrWhiteSpace(savePath) && !savePath.StartsWith("<", StringComparison.Ordinal) && Directory.Exists(savePath); }
            catch { savePathExists = false; }

            string location;
            try { location = Game1.currentLocation?.NameOrUniqueName ?? "<null>"; }
            catch (Exception ex) { location = "<error:" + ex.GetType().Name + ">"; }

            ModLog.Info("[" + load.Attempt + "] COMPAT_TRACE stage=" + stage
                + " saveName='" + saveName + "'"
                + " uniqueId=" + Game1.uniqueIDForThisGame.ToString(CultureInfo.InvariantCulture)
                + " currentSavePath='" + savePath + "'"
                + " currentSavePathExists=" + savePathExists.ToString(CultureInfo.InvariantCulture)
                + " gameMode=" + Game1.gameMode.ToString(CultureInfo.InvariantCulture)
                + " worldReady=" + Context.IsWorldReady.ToString(CultureInfo.InvariantCulture)
                + " currentLoader=" + (Game1.currentLoader != null ? "set" : "null")
                + " location='" + location + "'"
                + " isLoading=" + this.api.IsLoading.ToString(CultureInfo.InvariantCulture) + ".");
        }
        catch (Exception ex)
        {
            // Diagnostic tracing must never change normal save/load behavior.
            ModLog.Warn("[" + load.Attempt + "] COMPAT_TRACE failed at " + stage + ": " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private void AssessDynamicLocationState(ActiveLoad load, DynamicLocationRestoreResult restored)
    {
        Dictionary<string, string> meta = load.Selection.Generation?.Meta ?? new Dictionary<string, string>();
        string version = KeyValueFile.Get(meta, "dynamicStateVersion");
        if (version != "1" && version != "2" && version != "3")
        {
            load.DynamicStateVerified = true;
            load.DynamicStateComplete = false;
            load.DynamicStateError = "this generation predates dynamic mine/volcano snapshots; create a new quick save to capture generated floors";
            ModLog.Warn("[" + load.Attempt + "] dynamic location snapshot is unavailable in this generation; restored runtime location may be regenerated. " + restored.Describe());
            return;
        }

        int expectedMines = KeyValueFile.GetInt(meta, "dynamicMineCount", -1);
        int expectedVolcano = KeyValueFile.GetInt(meta, "dynamicVolcanoCount", -1);
        bool countsMatch = expectedMines >= 0 && expectedVolcano >= 0
            && expectedMines == restored.MineCount
            && expectedVolcano == restored.VolcanoCount;

        bool namesMatch = true;
        if (version == "2" || version == "3")
        {
            string[]? expectedMineNames = ReadDynamicNames(meta, "dynamicMine", expectedMines);
            string[]? expectedVolcanoNames = ReadDynamicNames(meta, "dynamicVolcano", expectedVolcano);
            if (expectedMineNames != null && expectedVolcanoNames != null)
            {
                namesMatch = expectedMineNames.OrderBy(name => name, StringComparer.Ordinal).SequenceEqual(restored.MineNames.OrderBy(name => name, StringComparer.Ordinal), StringComparer.Ordinal)
                    && expectedVolcanoNames.OrderBy(name => name, StringComparer.Ordinal).SequenceEqual(restored.VolcanoNames.OrderBy(name => name, StringComparer.Ordinal), StringComparer.Ordinal);

                if (namesMatch && load.RuntimeState != null && DynamicLocationSnapshot.IsGeneratedLocationName(load.RuntimeState.LocationName))
                {
                    namesMatch = expectedMineNames.Contains(load.RuntimeState.LocationName, StringComparer.Ordinal)
                        || expectedVolcanoNames.Contains(load.RuntimeState.LocationName, StringComparer.Ordinal);
                }
            }
            else
            {
                namesMatch = false;
            }
        }

        // Counts and generated names are not proof that the same floor contents survived.
        // Compare the passive pre-save fingerprint against the loaded world. This is read-only:
        // it never regenerates a floor, moves an entity, or changes the loaded world.
        bool auditVerified = false;
        string auditError = string.Empty;
        string auditVersion = KeyValueFile.Get(meta, "dungeonAuditVersion");
        int auditCount = KeyValueFile.GetInt(meta, "dungeonAuditCount", -1);
        if (auditVersion == "1" && auditCount >= 0 && auditCount <= 10000)
        {
            var auditRecords = new List<string>(auditCount);
            for (int i = 0; i < auditCount; i++)
            {
                string record = KeyValueFile.Get(meta, "dungeonAudit." + i.ToString(CultureInfo.InvariantCulture));
                if (string.IsNullOrWhiteSpace(record))
                {
                    auditError = "dungeon audit metadata is incomplete at index " + i.ToString(CultureInfo.InvariantCulture);
                    break;
                }
                auditRecords.Add(record);
            }

            if (auditRecords.Count == auditCount)
            {
                try
                {
                    List<DungeonLocationState> actualAudit = DungeonLocationState.Capture(DynamicLocationSnapshot.BuildLiveLocations());
                    auditVerified = DungeonLocationState.VerifyAuditRecords(auditRecords, actualAudit, out auditError);
                }
                catch (Exception ex)
                {
                    auditError = "dungeon audit could not safely inspect the loaded world: " + ex.GetType().Name + ": " + ex.Message;
                }
            }
        }
        else
        {
            auditError = "generation has no supported dungeon content fingerprint; create a new quick save";
        }

        if (version == "3" && !load.DynamicSidecarRestored)
            namesMatch = false;

        load.DynamicStateVerified = expectedMines >= 0 && expectedVolcano >= 0 && namesMatch && (version != "3" || load.DynamicSidecarRestored);
        // The current audit intentionally does not yet fingerprint every map tile,
        // tile action/switch property, or full monster AI state. A matching partial
        // fingerprint is useful evidence, but must never be promoted to exact restore.
        bool auditCoverageComplete = auditVerified && auditCount == 0;
        load.DynamicStateComplete = countsMatch && namesMatch && auditCoverageComplete && load.DynamicSidecarRestored;

        if (load.DynamicStateComplete)
        {
            load.DynamicStateError = string.Empty;
            ModLog.Info("[" + load.Attempt + "] dynamic location state restored: expectedMineLevels=" + expectedMines.ToString(CultureInfo.InvariantCulture)
                + ", expectedVolcanoLevels=" + expectedVolcano.ToString(CultureInfo.InvariantCulture)
                + (version == "2" || version == "3" ? ", exactNames=verified" : ", exactNames=legacy-count-only") + ", dungeonFingerprint=verified; " + restored.Describe());
        }
        else
        {
            load.DynamicStateError = "dynamic location verification mismatch (dungeonFingerprint=" + (auditVerified ? "verified" : "failed: " + auditError) + "; auditCoverage=" + (auditCoverageComplete ? "complete" : "partial: map tiles, tile actions/switches and full monster AI are not yet fingerprinted") + "; expected mines=" + expectedMines.ToString(CultureInfo.InvariantCulture)
                + ", restored=" + restored.MineCount.ToString(CultureInfo.InvariantCulture)
                + "; expected volcano=" + expectedVolcano.ToString(CultureInfo.InvariantCulture)
                + ", restored=" + restored.VolcanoCount.ToString(CultureInfo.InvariantCulture)
                + "; exactNamesMatch=" + namesMatch.ToString(CultureInfo.InvariantCulture) + ")";
            ModLog.Warn("[" + load.Attempt + "] " + load.DynamicStateError + "; " + restored.Describe());
        }
    }

    private static string[]? ReadDynamicNames(Dictionary<string, string> meta, string prefix, int count)
    {
        if (count < 0 || count > 10000)
        {
            return null;
        }

        var names = new List<string>(count);
        for (int i = 0; i < count; i++)
        {
            string name = KeyValueFile.Get(meta, prefix + "." + i.ToString(CultureInfo.InvariantCulture));
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }
            names.Add(name);
        }

        return names.Distinct(StringComparer.Ordinal).Count() == names.Count ? names.ToArray() : null;
    }

    private void ApplyRuntimeSnapshotState(ActiveLoad load, string stage)
    {
        if (load.RuntimeState == null)
        {
            if (load.RuntimeStateLegacy)
            {
                ModLog.Warn("[" + load.Attempt + "] legacy generation has no mid-day runtime state; vanilla load can only restore the saved world graph, not the original clock/location/position.");
            }
            else if (!string.IsNullOrEmpty(load.RuntimeStateError))
            {
                ModLog.Warn("[" + load.Attempt + "] runtime snapshot metadata unavailable: " + load.RuntimeStateError);
            }
            return;
        }

        if (load.RuntimeState.Restore(out string error))
        {
            load.RuntimeStateRestored = true;
            load.RuntimeStateError = string.Empty;
            ModLog.Info("[" + load.Attempt + "] mid-day runtime state restored (" + stage + "): " + load.RuntimeState.Describe());
        }
        else
        {
            load.RuntimeStateRestored = false;
            load.RuntimeStateError = error;
            ModLog.Warn("[" + load.Attempt + "] mid-day runtime state restore failed (" + stage + "): " + error);
        }
    }

    private void CompleteActiveLoad(ActiveLoad load)
    {
        if (!ReferenceEquals(this.activeLoad, load))
        {
            return;
        }

        this.activeLoad = null;
        long duration = Environment.TickCount64 - load.StartMs;
        try
        {
            // LoadedEvent is raised after IsLoading has returned to false.
            this.api.SetLoading(false);
            load.LoadingFlagSet = false;
            EventRaiseResult loadedRaise = this.api.RaiseLoaded();
            bool runtimeStateComplete = load.RuntimeState != null && load.RuntimeStateRestored && load.RuntimeStateFinalized && load.SawDayStarted;
            bool dynamicStateComplete = load.DynamicStateVerified && load.DynamicStateComplete;
            bool quickLoadComplete = runtimeStateComplete && load.FtmStateComplete && dynamicStateComplete;
            string loadStatus = quickLoadComplete ? "LOAD OK" : "LOAD PARTIAL";
            ModLog.Info("[" + load.Attempt + "] " + loadStatus + " slot='" + load.Slot + "' generation=" + load.Selection.Kind + " nonce=" + (load.Selection.Generation?.Nonce ?? "?") + " runtimeState=" + (runtimeStateComplete ? "restored" : (load.RuntimeStateLegacy ? "legacy-missing" : "not-restored")) + " dynamicState=" + (dynamicStateComplete ? "complete" : "partial") + " ftmState=" + (load.FtmStateComplete ? "complete" : "partial") + " durationMs=" + duration.ToString(CultureInfo.InvariantCulture) + " LoadedEvent(handlers=" + loadedRaise.HandlerCount.ToString(CultureInfo.InvariantCulture) + ", failures=" + loadedRaise.Failures.Count.ToString(CultureInfo.InvariantCulture) + ").");
            string name = load.Selection.Generation != null ? KeyValueFile.Get(load.Selection.Generation.Meta ?? new Dictionary<string, string>(), "saveName", load.Selection.Generation.DisplayName) : load.Slot;
            if (!quickLoadComplete)
            {
                var partialReasons = new List<string>();
                if (!runtimeStateComplete)
                {
                    partialReasons.Add(load.RuntimeStateLegacy ? "This quick save was created by an older version and has no mid-day state." : (load.RuntimeStateError.Length > 0 ? load.RuntimeStateError : "The mid-day state could not be verified."));
                }
                if (!dynamicStateComplete)
                {
                    partialReasons.Add(load.DynamicStateError.Length > 0 ? load.DynamicStateError : "Generated mine/volcano location state could not be verified.");
                }
                if (!load.FtmStateComplete)
                {
                    partialReasons.Add(load.FtmStateError.Length > 0 ? load.FtmStateError : "FTM state could not be verified.");
                }
                this.Show("button.load.partial", true, new { reason = string.Join("; ", partialReasons) });
            }
            else
            {
                this.Show("button.load.done", false, new { save = name.Length > 0 ? name : load.Slot });
            }
            if (loadedRaise.AnyFailed)
            {
                ModLog.Warn("[" + load.Attempt + "] LoadedEvent handlers failed after the load completed: " + loadedRaise.FailureSummary);
            }

        }
        catch (Exception ex)
        {
            ModLog.Error("[" + load.Attempt + "] completion handling failed: " + ex);
        }
        finally
        {
            this.RestoreOriginalSaveName(load, "load completed");
            this.CleanupLoadStaging(load, "load completed");
            load.Ftm = null; // the restored sidecars stay in place on success
            this.busy.Release(load.Token);
            ModLog.Info("[" + load.Attempt + "] load attempt finished.");
        }
    }

    private void FailActiveLoad(ActiveLoad load, string reason)
    {
        if (!ReferenceEquals(this.activeLoad, load))
        {
            return;
        }

        this.activeLoad = null;
        long duration = Environment.TickCount64 - load.StartMs;
        try
        {
            long now = Environment.TickCount64;
            string lastLoaderProgress = load.LastLoaderProgress.HasValue
                ? load.LastLoaderProgress.Value.ToString(CultureInfo.InvariantCulture)
                : "<unavailable>";
            string loaderProgressAge = load.LastLoaderProgressMs > 0
                ? Math.Max(0, now - load.LastLoaderProgressMs).ToString(CultureInfo.InvariantCulture)
                : "<unavailable>";
            ModLog.Error("[" + load.Attempt + "] LOAD FAILED slot='" + load.Slot + "' generation=" + load.Selection.Kind + ": " + reason
                + " (gameMode=" + Game1.gameMode.ToString(CultureInfo.InvariantCulture)
                + ", worldReady=" + Context.IsWorldReady.ToString()
                + ", currentLoader=" + (Game1.currentLoader != null ? "set" : "null")
                + ", lastLoaderProgress=" + lastLoaderProgress
                + ", lastLoaderProgressAgeMs=" + loaderProgressAge + ")");

            // Roll back the FTM sidecars to their pre-load bytes (best effort).
            if (load.Ftm != null)
            {
                bool rolledBack = load.Ftm.Rollback();
                ModLog.Warn("[" + load.Attempt + "] FTM sidecar restore rolled back: " + rolledBack.ToString());
                load.Ftm = null;
            }

            SaveGame.CancelToTitle = false;
            this.api.SetLoading(false);
            load.LoadingFlagSet = false;
            EventRaiseResult loadedRaise = this.api.RaiseLoaded();
            ModLog.Info("[" + load.Attempt + "] LoadedEvent raised after failure (handlers=" + loadedRaise.HandlerCount.ToString(CultureInfo.InvariantCulture) + ", failures=" + loadedRaise.Failures.Count.ToString(CultureInfo.InvariantCulture) + ").");
            if (loadedRaise.AnyFailed)
            {
                ModLog.Warn("[" + load.Attempt + "] LoadedEvent cleanup handlers failed: " + loadedRaise.FailureSummary);
            }

            this.Show("button.load.failed", true, new { reason = ShortReason(reason.Length > 160 ? reason.Substring(0, 160) : reason) });
        }
        catch (Exception ex)
        {
            ModLog.Error("[" + load.Attempt + "] failure handling threw: " + ex);
        }
        finally
        {
            this.RestoreOriginalSaveName(load, "load failed");
            this.CleanupLoadStaging(load, "load failed");
            this.busy.Release(load.Token);
            ModLog.Info("[" + load.Attempt + "] load attempt finished in " + duration.ToString(CultureInfo.InvariantCulture) + " ms.");
        }
    }

    // ------------------------------------------------------------------
    // Game / SMAPI events forwarded by ModEntry
    // ------------------------------------------------------------------

    public void OnUpdateTicked()
    {
        if (this.loadPending)
        {
            this.BeginPendingLoad();
        }

        if (this.activeLoad != null)
        {
            this.MonitorActiveLoad();
        }

        if (this.pendingSaveNameRestore != null)
        {
            this.TryRestorePendingSaveName();
        }
    }

    public void OnLoadStageChanged(string newStage)
    {
        ActiveLoad? load = this.activeLoad;
        if (load == null)
            return;

        if (!string.Equals(newStage, "SaveAddedLocations", StringComparison.Ordinal)
            && !string.Equals(newStage, "SaveLoadedLocations", StringComparison.Ordinal)
            && !string.Equals(newStage, "Preloaded", StringComparison.Ordinal)
            && !string.Equals(newStage, "Loaded", StringComparison.Ordinal))
            return;

        this.LogCompatibilityState(load, "LoadStageChanged:" + newStage);
        ModLog.Info("[" + load.Attempt + "] LoadStageChanged observed stage=" + newStage + ".");

        if (string.Equals(newStage, "SaveAddedLocations", StringComparison.Ordinal))
        {
            // SMAPI documents this stage as location instances added but their saved
            // location data not yet restored. Applying a DTO here would be overwritten
            // by the following vanilla location-deserialization stage.
            ModLog.Info("[" + load.Attempt + "] generated-floor DTO apply deferred: SaveAddedLocations precedes location-data restoration.");
            return;
        }

        if (string.Equals(newStage, "SaveLoadedLocations", StringComparison.Ordinal))
        {
            Dictionary<string, string> meta = load.Selection.Generation?.Meta ?? new Dictionary<string, string>();
            int mineCount = KeyValueFile.GetInt(meta, "dynamicMineCount", 0);
            int volcanoCount = KeyValueFile.GetInt(meta, "dynamicVolcanoCount", 0);
            string mode = KeyValueFile.Get(meta, "dynamicSerializationMode");
            if (mineCount + volcanoCount == 0)
            {
                load.DynamicSidecarRestored = true;
                ModLog.Info("[" + load.Attempt + "] no generated dungeon sidecar is required for this generation.");
            }
            else if (!string.Equals(mode, DynamicLocationSnapshot.SerializationMode, StringComparison.Ordinal))
            {
                load.DynamicSidecarRestored = false;
                load.DynamicStateError = "this generation has no supported generated-location DTO sidecar";
                ModLog.Warn("[" + load.Attempt + "] " + load.DynamicStateError);
            }
            else
            {
                try
                {
                    DynamicLocationRestoreResult restored = DynamicLocationSnapshot.RestoreFromSidecar(load.Selection.Generation!.DynamicLocationsPath, load.RuntimeState?.LocationName ?? string.Empty);
                    load.DynamicSidecarRestored = true;
                    ModLog.Info("[" + load.Attempt + "] generated-location DTO applied after location-data restoration: " + restored.Describe() + ".");
                }
                catch (Exception ex)
                {
                    load.DynamicSidecarRestored = false;
                    load.DynamicStateError = "generated-location DTO restore failed: " + ex.GetType().Name + ": " + ex.Message;
                    ModLog.Error("[" + load.Attempt + "] " + load.DynamicStateError + " | " + ex);
                    // Continue vanilla loading for a usable world, but report LOAD PARTIAL.
                }
            }
            this.AssessDynamicLocationState(load, DynamicLocationSnapshot.CaptureCurrentGeneratedLocations(load.RuntimeState?.LocationName ?? string.Empty));
            return;
        }

        if (string.Equals(newStage, "Preloaded", StringComparison.Ordinal))
        {
            this.RestoreSaveNameBeforeModHandlers(load);
            this.ApplyRuntimeSnapshotState(load, "LoadStageChanged:Preloaded");
            return;
        }

        this.ApplyRuntimeSnapshotState(load, "LoadStageChanged:" + newStage);
    }

    public void OnSaveLoaded()
    {
        ActiveLoad? load = this.activeLoad;
        if (load != null)
        {
            load.SawSaveLoaded = true;
            load.SaveLoadedMs = Environment.TickCount64;
            this.LogCompatibilityState(load, "SaveLoaded");
            ModLog.Info("[" + load.Attempt + "] SaveLoaded observed (gameMode=" + Game1.gameMode.ToString(CultureInfo.InvariantCulture) + ", worldReady=" + Context.IsWorldReady.ToString() + ").");
            // SMAPI documents SaveLoaded immediately before DayStarted, while everything
            // is already initialized by DayStarted. Reapply here for mods which read state
            // in DayStarted; the earlier Preloaded/Loaded attempts are intended to precede
            // as much world initialization as possible.
            this.ApplyRuntimeSnapshotState(load, "SaveLoaded");
            return;
        }

        if (this.recoveryNotifyPending)
        {
            this.recoveryNotifyPending = false;
            this.Show("notify.recovered", false);
        }
    }

    private void AssessFtmRuntimeOwnersAfterDayStarted(ActiveLoad load)
    {
        if (!this.config.EnableFtmSidecarSnapshots)
            return;

        string? modsRoot = this.modsRootProvider();
        bool modsRootAvailable = !string.IsNullOrWhiteSpace(modsRoot) && Directory.Exists(modsRoot);
        List<string> discoveredOwners = modsRootAvailable
            ? FtmSidecarStore.FindFtmOwners(modsRoot!, this.Diagnostics)
            : new List<string>();
        bool ftmRuntimeLoaded = this.IsFtmRuntimeLoaded();
        FtmRuntimeOwnerResolution resolution = ftmRuntimeLoaded && modsRootAvailable
            ? FtmRuntimeOwnerResolver.Resolve(modsRoot!, discoveredOwners, this.Diagnostics)
            : new FtmRuntimeOwnerResolution { IsResolved = !ftmRuntimeLoaded };

        Dictionary<string, string> meta = load.Selection.Generation?.Meta ?? new Dictionary<string, string>();
        int savedOwnerCount = KeyValueFile.GetInt(meta, "ftmOwnerCount", -1);
        int expectedSidecarCount = load.Ftm?.ExpectedCount ?? KeyValueFile.GetInt(meta, "ftmCount", 0);
        var savedOwnerPaths = new List<string>();
        if (savedOwnerCount >= 0)
        {
            for (int i = 0; i < savedOwnerCount; i++)
                savedOwnerPaths.Add(KeyValueFile.Get(meta, "ftmOwner." + i.ToString(CultureInfo.InvariantCulture)));
        }

        FtmStateAssessment assessment = FtmStateVerifier.Assess(
            enabled: this.config.EnableFtmSidecarSnapshots,
            modsRootAvailable: modsRootAvailable,
            savedOwnerPaths: savedOwnerPaths,
            savedOwnerCount: savedOwnerCount,
            expectedSidecarCount: expectedSidecarCount,
            currentOwnerPaths: discoveredOwners,
            restoredSidecarCount: load.Ftm?.RestoredCount ?? 0,
            skippedSidecarCount: load.Ftm?.Skipped.Count ?? 0,
            ftmRuntimeLoaded: ftmRuntimeLoaded,
            currentActiveOwnerPaths: resolution.ActiveOwnerPaths,
            activeOwnersResolved: resolution.IsResolved,
            compareOwnerPaths: true);

        load.FtmStateComplete = assessment.IsComplete;
        load.FtmStateError = assessment.Reason;
        ModLog.Info("[" + load.Attempt + "] post-DayStarted FTM owner audit: resolved="
            + resolution.IsResolved.ToString(CultureInfo.InvariantCulture)
            + ", activeOwners=[" + string.Join(",", resolution.ActiveOwnerPaths) + "]"
            + ", installedCandidates=[" + string.Join(",", discoveredOwners) + "]"
            + ", complete=" + assessment.IsComplete.ToString(CultureInfo.InvariantCulture)
            + (assessment.Reason.Length == 0 ? "." : ", reason=" + assessment.Reason));
    }

    public void OnDayStarted()
    {
        ActiveLoad? load = this.activeLoad;
        if (load != null)
        {
            load.SawDayStarted = true;
            this.LogCompatibilityState(load, "DayStarted");
            ModLog.Info("[" + load.Attempt + "] DayStarted observed while IsLoading=" + this.api.IsLoading.ToString() + " (gameMode=" + Game1.gameMode.ToString(CultureInfo.InvariantCulture) + ").");
        }
    }

    public void OnReturnedToTitle()
    {
        if (this.loadPending)
        {
            string attempt = this.pendingAttempt;
            string token = this.pendingToken;
            this.loadPending = false;
            this.pendingSelection = null;
            this.pendingSlot = string.Empty;
            this.pendingToken = string.Empty;
            this.pendingAttempt = string.Empty;
            this.pendingSource = string.Empty;
            this.pendingTitleLoad = false;
            this.pendingTitleSaveName = string.Empty;
            ModLog.Warn("[" + attempt + "] scheduled load cancelled: game returned to title before it started.");
            this.busy.Release(token);
        }

        ActiveLoad? load = this.activeLoad;
        if (load != null)
        {
            this.FailActiveLoad(load, "the game returned to the title screen before the load completed");
        }
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private bool CheckGameReady(bool isSave, out string denyKey)
    {
        denyKey = string.Empty;
        if (!Context.IsWorldReady || Game1.player == null || Game1.currentLocation == null || Game1.exitToTitle)
        {
            denyKey = "notify.notready";
            return false;
        }

        if (Context.IsMultiplayer)
        {
            denyKey = "notify.multiplayer";
            return false;
        }

        if (Game1.activeClickableMenu is StardewValley.Menus.TitleMenu)
        {
            denyKey = "notify.notready";
            return false;
        }

        if (Game1.gameMode != 3 || Game1.currentLoader != null)
        {
            denyKey = "notify.playerbusy";
            return false;
        }

        if (Game1.eventUp)
        {
            denyKey = "notify.event";
            return false;
        }

        if (SaveGame.saveInProgress || SaveGame.IsProcessing)
        {
            denyKey = "notify.playerbusy";
            return false;
        }

        return true;
    }

    private bool TryReserveBusy(string operation, out string token)
    {
        if (this.busy.TryAcquire(operation, out token))
        {
            return true;
        }

        // A stuck token (for example after a swallowed fatal exception) may be cleared once
        // it is older than StuckBusyAge. Until then a second operation is rejected.
        if (this.busy.TryBreakStuck(StuckBusyAge, out string previous))
        {
            ModLog.Error("QuickSave busy lock '" + previous + "' was held for over " + StuckBusyAge.TotalMinutes.ToString(CultureInfo.InvariantCulture) + " minutes and has been cleared.");

            // Best-effort cleanup for a stuck in-flight load so we do not leave FTM sidecars
            // swapped or the QuickSave API in a loading state.
            ActiveLoad? stuckLoad = this.activeLoad;
            this.activeLoad = null;
            this.loadPending = false;
            this.pendingSelection = null;
            this.pendingSlot = string.Empty;
            this.pendingToken = string.Empty;
            this.pendingAttempt = string.Empty;
            this.pendingSource = string.Empty;
            this.pendingTitleLoad = false;
            this.pendingTitleSaveName = string.Empty;

            if (stuckLoad != null)
            {
                this.RestoreOriginalSaveName(stuckLoad, "stuck busy cleanup");
                this.CleanupLoadStaging(stuckLoad, "stuck busy cleanup");
            }

            if (stuckLoad?.Ftm != null)
            {
                try
                {
                    bool rolledBack = stuckLoad.Ftm.Rollback();
                    ModLog.Warn("Stuck load FTM sidecar rollback: " + rolledBack.ToString());
                }
                catch (Exception ex)
                {
                    ModLog.Error("Stuck load FTM sidecar rollback failed: " + ex.Message);
                }

                stuckLoad.Ftm = null;
            }

            if (stuckLoad?.LoadingEventRaised == true)
            {
                try
                {
                    this.api.SetLoading(false);
                    EventRaiseResult loadedRaise = this.api.RaiseLoaded();
                    ModLog.Warn("Raised LoadedEvent after stuck load cleanup (handlers=" + loadedRaise.HandlerCount.ToString(CultureInfo.InvariantCulture) + ", failures=" + loadedRaise.Failures.Count.ToString(CultureInfo.InvariantCulture) + ").");
                }
                catch (Exception ex)
                {
                    ModLog.Error("Stuck load LoadedEvent cleanup failed: " + ex.Message);
                }
            }

            this.api.SetSaving(false);
            this.api.SetLoading(false);
            return this.busy.TryAcquire(operation, out token);
        }

        ModLog.Warn("QuickSave is busy (" + this.busy.CurrentOperation + "); rejected " + operation + " request.");
        token = string.Empty;
        return false;
    }

    private SlotStore GetStore()
    {
        string savesRoot = this.savesRootProvider();
        if (this.storageResolution == null)
        {
            this.storageResolution = StorageResolver.Resolve(this.modDirectoryProvider(), savesRoot);
            ModLog.Info("QuickSave storage root selected: '" + this.storageResolution.Root +
                "' (mode=" + (this.storageResolution.IsFallback ? "fallback" : "primary") + ").");
            if (this.storageResolution.IsFallback)
                ModLog.Warn("Primary QuickSave storage is unavailable; using fallback. " + this.storageResolution.PrimaryError);
        }
        return new SlotStore(savesRoot, this.storageResolution.Root);
    }

    private string ResolveSlot()
    {
        ulong uniqueId = Game1.uniqueIDForThisGame;
        string filtered = string.Empty;
        try
        {
            filtered = SaveGame.FilterFileName(Game1.GetSaveGameName(set_value: false) ?? string.Empty);
        }
        catch (Exception ex)
        {
            ModLog.Warn("Could not read the current save name: " + ex.Message);
        }

        if (filtered.Length == 0 && Game1.player != null)
        {
            filtered = SaveGame.FilterFileName(Game1.player.farmName?.Value ?? string.Empty);
        }

        if (filtered.Length == 0 && Game1.player != null)
        {
            filtered = SaveGame.FilterFileName(Game1.player.Name ?? string.Empty);
        }

        if (filtered.Length == 0)
        {
            filtered = "QuickSave";
        }

        string slot = filtered + "_" + uniqueId.ToString(CultureInfo.InvariantCulture);

        // Internal storage slot names must be ASCII-safe.
        // Preserve normal names; use the stable save ID as fallback for
        // Cyrillic or other unsupported characters.
        if (!SlotStore.IsValidSlot(slot))
        {
            slot = "QuickSave_" + uniqueId.ToString(CultureInfo.InvariantCulture);
        }

        if (!SlotStore.IsValidSlot(slot))
        {
            throw new InvalidOperationException("computed fallback slot name is not usable: '" + slot + "'");
        }

        return slot;
    }

    private string NextAttempt(string kind)
    {
        long number = System.Threading.Interlocked.Increment(ref this.attempts);
        return kind + "-" + DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmssfff'Z'", CultureInfo.InvariantCulture) + "-" + number.ToString(CultureInfo.InvariantCulture);
    }

    private string NextTxId(string kind)
    {
        return kind + "-" + Guid.NewGuid().ToString("N").Substring(0, 16);
    }

    private void Show(string key, bool error, object? tokens = null)
    {
        try
        {
            string text = this.translate(key, tokens);
            this.hud(text, error);
            ModLog.Info("notify [" + key + "]: " + text);
        }
        catch (Exception ex)
        {
            ModLog.Warn("Could not show notification '" + key + "': " + ex.Message);
        }
    }

    private static string ShortReason(Exception ex)
    {
        string message = ex.Message ?? string.Empty;
        message = message.Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (message.Length > 180)
        {
            message = message.Substring(0, 177) + "...";
        }

        return ex is SaveAbortedException or LoadAbortedException ? message : (message.Length > 0 ? message : ex.GetType().Name);
    }

    private static string ShortReason(string message)
    {
        message = (message ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
        return message.Length > 180 ? message.Substring(0, 177) + "..." : message;
    }

    private static string Timestamp()
    {
        return DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
    }

    private static bool IsKnownTempLoadName(string? name)
    {
        return LoadStagingOwnership.IsKnownTempName(name);
    }

    /// <summary>
    /// Prepares a temporary save folder under the Saves root that matches the structure
    /// Android 1.6.15 <c>SaveGame.Load(name)</c> expects: <c>Saves/&lt;name&gt;/&lt;name&gt;</c>
    /// (main SaveGame XML) and <c>Saves/&lt;name&gt;/SaveGameInfo</c>.
    /// The folder is namespaced and is never a real vanilla slot. It is cleaned up after load.
    /// </summary>
    private void PrepareLoadStaging(string tempLoadDir, string tempLoadName, GenerationVerifyResult generation, string attempt)
    {
        if (string.IsNullOrWhiteSpace(tempLoadName) || tempLoadName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new LoadAbortedException("internal load staging name is invalid");
        }

        string savesRoot = Path.GetFullPath(this.savesRootProvider());
        string fullTempDir = Path.GetFullPath(tempLoadDir);
        string savesRootWithSep = savesRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!fullTempDir.StartsWith(savesRootWithSep, StringComparison.Ordinal) && !string.Equals(fullTempDir, savesRoot, StringComparison.Ordinal))
        {
            throw new LoadAbortedException("internal load staging path escaped the saves root");
        }

        // Safety: never touch a folder that looks like a real vanilla save slot for this game.
        string currentSlot = this.ResolveSlotSafe();
        if (string.Equals(tempLoadName, currentSlot, StringComparison.Ordinal))
        {
            throw new LoadAbortedException("refusing to stage load into the real vanilla save slot");
        }

        // Every load gets a unique directory. Never delete a pre-existing path here;
        // a collision or unowned folder is a hard refusal, not a cleanup opportunity.
        if (Directory.Exists(fullTempDir) || File.Exists(fullTempDir))
        {
            throw new LoadAbortedException("unique load staging path already exists; refusing to overwrite it");
        }

        Directory.CreateDirectory(fullTempDir);
        try
        {
            LoadStagingOwnership.WriteMarker(fullTempDir, tempLoadName, attempt);
            string sourceData = generation.DataPath;
            string sourceInfo = Path.Combine(generation.Dir, GenerationFiles.InfoFileName);
            if (!File.Exists(sourceData))
            {
                throw new FileNotFoundException("generation data file is missing", sourceData);
            }

            if (!File.Exists(sourceInfo))
            {
                throw new FileNotFoundException("generation SaveGameInfo is missing", sourceInfo);
            }

            File.Copy(sourceData, Path.Combine(fullTempDir, tempLoadName), overwrite: false);
            File.Copy(sourceInfo, Path.Combine(fullTempDir, GenerationFiles.InfoFileName), overwrite: false);
            ModLog.Debug(this.Diagnostics, "[" + attempt + "] load staging prepared: " + fullTempDir);
        }
        catch
        {
            // Cleanup is allowed only if the ownership marker still proves this exact attempt.
            this.DeleteLoadStagingDir(fullTempDir, attempt, "failed staging preparation", expectedOwnerAttempt: attempt);
            throw;
        }
    }

    private void CleanupLoadStaging(ActiveLoad load, string reason)
    {
        string? dir = load.TempLoadDir;
        if (string.IsNullOrWhiteSpace(dir))
        {
            return;
        }

        try
        {
            this.DeleteLoadStagingDir(dir, load.Attempt, reason, expectedOwnerAttempt: load.Attempt);
        }
        catch (Exception ex)
        {
            ModLog.Warn("[" + load.Attempt + "] could not clean load staging '" + dir + "': " + ex.Message);
        }
        finally
        {
            load.TempLoadDir = null;
            load.TempLoadName = null;
        }
    }

    private void CleanupStaleLoadStaging()
    {
        try
        {
            string savesRoot = Path.GetFullPath(this.savesRootProvider());
            foreach (string dir in Directory.EnumerateDirectories(savesRoot, "*", SearchOption.TopDirectoryOnly))
            {
                string name = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (LoadStagingOwnership.IsGeneratedName(name))
                {
                    this.DeleteLoadStagingDir(dir, "startup", "stale owned temp load folder", expectedOwnerAttempt: null);
                }
            }

            // Legacy fixed-name staging folders have no verifiable ownership marker.
            // Leave them untouched; they are not used by the unique-name loader anymore.
            foreach (string legacyName in new[] { "QuickSaveAndroidLoadTemp", "__QuickSaveAndroid_LoadTemp__" })
            {
                string legacyPath = Path.Combine(savesRoot, legacyName);
                if (Directory.Exists(legacyPath))
                {
                    ModLog.Warn("Legacy load staging folder has no verifiable ownership marker and was left untouched: " + legacyPath);
                }
            }
        }
        catch (Exception ex)
        {
            ModLog.Warn("Stale load staging cleanup failed: " + ex.Message);
        }
    }

    private void DeleteLoadStagingDir(string dir, string attempt, string reason, string? expectedOwnerAttempt)
    {
        string full = Path.GetFullPath(dir);
        string savesRoot = Path.GetFullPath(this.savesRootProvider());
        if (!LoadStagingOwnership.TryDelete(full, savesRoot, expectedOwnerAttempt, out string error))
        {
            ModLog.Warn("[" + attempt + "] refusing to clean load staging '" + full + "': " + error);
            return;
        }

        ModLog.Debug(this.Diagnostics, "[" + attempt + "] owned load staging cleaned up (" + reason + "): " + full);
    }

    private void RestoreOriginalSaveName(ActiveLoad load, string reason)
    {
        string? original = load.OriginalSaveName;
        if (string.IsNullOrWhiteSpace(original))
        {
            return;
        }

        if (IsKnownTempLoadName(original))
        {
            ModLog.Error("[" + load.Attempt + "] refusing to restore temp staging name '" + original + "' as original save name (" + reason + ").");
            load.OriginalSaveName = null;
            // Keep any existing pending real original; do not overwrite it with a temp name.
            return;
        }

        if (this.TryRestoreSaveName(original, "[" + load.Attempt + "] after " + reason))
        {
            load.OriginalSaveName = null;
            this.pendingSaveNameRestore = null;
        }
        else
        {
            // Keep for retry; never leave a silent temp-name leak.
            this.pendingSaveNameRestore = original;
            load.OriginalSaveName = null;
        }
    }

    /// <summary>
    /// Restores the original vanilla save name after a staged quick load. Returns true when
    /// the name is already correct or was restored successfully. On failure returns false and
    /// the caller should keep retrying so a normal vanilla save does not target the temp folder.
    /// </summary>
    private bool TryRestoreSaveName(string original, string context)
    {
        if (string.IsNullOrWhiteSpace(original))
        {
            return true;
        }

        try
        {
            string current = Game1.GetSaveGameName(set_value: false) ?? string.Empty;
            if (string.Equals(current, original, StringComparison.Ordinal))
            {
                return true;
            }

            Game1.SetSaveName(original);
            string after = Game1.GetSaveGameName(set_value: false) ?? string.Empty;
            if (string.Equals(after, original, StringComparison.Ordinal))
            {
                ModLog.Info(context + ": restored original save name ('" + current + "' -> '" + original + "').");
                return true;
            }

            ModLog.Error(context + ": save name restore did not stick (current='" + current + "', after='" + after + "', expected='" + original + "').");
            return false;
        }
        catch (Exception ex)
        {
            ModLog.Error(context + ": could not restore original save name '" + original + "': " + ex.Message);
            return false;
        }
    }

    private void TryRestorePendingSaveName()
    {
        string? original = this.pendingSaveNameRestore;
        if (string.IsNullOrWhiteSpace(original) || this.activeLoad != null || this.loadPending)
        {
            return;
        }

        if (IsKnownTempLoadName(original))
        {
            ModLog.Error("pending save-name restore contains temp staging name '" + original + "'; clearing unsafe pending value.");
            this.pendingSaveNameRestore = null;
            this.nextSaveNameRestoreMs = 0;
            return;
        }

        long now = Environment.TickCount64;
        if (now < this.nextSaveNameRestoreMs)
        {
            return;
        }

        this.nextSaveNameRestoreMs = now + 5000;
        if (this.TryRestoreSaveName(original, "pending save-name restore"))
        {
            this.pendingSaveNameRestore = null;
            this.nextSaveNameRestoreMs = 0;
        }
    }

    private string ResolveSlotSafe()
    {
        try
        {
            return this.ResolveSlot();
        }
        catch
        {
            return string.Empty;
        }
    }

    private sealed class ActiveLoad
    {
        public string Attempt = string.Empty;

        public string Slot = string.Empty;

        public string TxId = string.Empty;

        public string Token = string.Empty;

        public string Source = string.Empty;

        public bool FromTitle;

        public LoadSelection Selection = new LoadSelection();

        public long StartMs;

        public long ReturnedMs;

        public long SaveLoadedMs;

        public int? LastLoaderProgress;

        public long LastLoaderProgressMs;

        public bool CallReturned;

        public bool SawLoadingState;

        public bool SawSaveLoaded;

        public bool SawDayStarted;

        public RuntimeSnapshotState? RuntimeState;

        public bool RuntimeStateLegacy;

        public bool RuntimeStateRestored;

        public bool RuntimeStateFinalized;

        public string RuntimeStateError = string.Empty;

        public bool DynamicSidecarRestored;

        public bool DynamicStateVerified;

        public bool DynamicStateComplete;

        public string DynamicStateError = string.Empty;

        public bool FtmStateComplete = true;

        public string FtmStateError = string.Empty;

        public bool LoadingFlagSet;

        public bool LoadingEventRaised;

        public FtmRestoreTransaction? Ftm;

        public string? TempLoadDir;

        public string? TempLoadName;

        public string? OriginalSaveName;
    }
}

internal sealed class SaveAbortedException : Exception
{
    public SaveAbortedException(string message)
        : base(message)
    {
    }
}

internal sealed class LoadAbortedException : Exception
{
    public LoadAbortedException(string message)
        : base(message)
    {
    }
}
