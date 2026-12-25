# QuickSave Android 1.0 — Architecture

Project: **QuickSave Android 1.0** (standalone mod; not a continuation of QuickSave 1.6.x / C5 / C7 / Stage 6).
Manifest: `UniqueID = DLX.QuickSave`, `EntryDll = QuickSave.dll`, `Version = 1.0.0`, `MinimumApiVersion = 4.3.0`.
Target framework: `net9.0`; reference assemblies: Stardew Valley 1.6.15.2 build 26086 (from `lib/`, see `lib/REFERENCE_DLL_SHA256SUMS.txt`).

> Status: source and offline logic are verified by build and 30 offline tests. **In-game Android runtime is NOT TESTED** (no Android game process / save folder in this environment). Compilation and offline tests do not prove in-game behavior.

## 1. Goals

- Manual quick save / quick load of the current single-player world on SMAPI Android.
- Emit and read **vanilla-format** Stardew Valley XML (`<SaveGame>` world + `<Farmer>` SaveGameInfo) so the game's own `SaveGame.Load` performs the load.
- Never touch vanilla `Saves/<slot>/` folders; keep all QuickSave data under `Saves/QuickSaveAndroid/`.
- Crash-safe, verified, transactional storage with previous-generation rotation and recovery.
- Fail closed before commit when the live save graph or event handlers are not safe to serialize.
- Bind Farm Type Manager (FTM) `_QuickSave_SaveData.save` sidecars to each generation.
- Working touch UI through the SMAPI Android built-in Options buttons (`ModQuickSaveOptionPage`), plus console commands and ru/en translations.

## 2. Module map

| File | Namespace | Responsibility |
|---|---|---|
| `src/ModEntry.cs` | `QuickSave` | SMAPI `Mod` entry point. Reads config, configures logging, registers `quicksave_manual` / `quickload_manual`, subscribes `GameLaunched`, `UpdateTicked`, `LoadStageChanged`, `SaveLoaded`, `DayStarted`, `ReturnedToTitle`, returns `QuickSaveApi` from `GetApi()`, forwards HUD/translation/saves-root/Mods-root. |
| `src/ModConfig.cs` | `QuickSave` | `EnableDiagnostics`, `VerifySnapshotRoundTrip`, `EnableFtmSidecarSnapshots`, `ModsRootPath`. |
| `src/Lib/Main.cs` | `QuickSave.Lib` | `public static class Main` with `public static void TrySave()` / `TryLoad()`. Reflection contract targeted by SMAPI Android `StardewModdingAPI.Mobile.ModQuickSaveOptionPage`. Stateless pass-through to `SaveService`. |
| `src/Api/IQuickSaveAPI.cs` | `QuickSave.API` | Compatibility API interface matching Farm Type Manager's `IQuickSaveAPI` (`IsSaving`, `IsLoading`, four lifecycle events and marker event-arg interfaces with nested delegates). |
| `src/Api/QuickSaveApi.cs` | `QuickSave.API` | Thread-safe event hub. Invokes every handler individually, collects failures in `EventRaiseResult`, exposes `IsSaving`/`IsLoading` and handler counts. |
| `src/Core/SaveService.cs` | `QuickSave.Core` | Orchestrates save and load flows, busy guard, deferred load, load watchdog, lifecycle events, HUD/translation calls, slot resolution. |
| `src/Core/SnapshotBuilder.cs` | `QuickSave.Core` | Builds the vanilla `SaveGame` snapshot from `DynamicLocationSnapshot.BuildSerializedLocations()` and serializes it plus `Game1.player` with `SaveSerializer`. Optional round-trip deserialization check. |
| `src/Core/TypeAudit.cs` | `QuickSave.Core` | Fail-closed type audit of known polymorphic save-graph slots, including active generated mine/volcano levels; temporary extraction/restoration of FTM `Object`s from `location.objects`. |
| `src/Core/DynamicLocationSnapshot.cs` | `QuickSave.Core` | Adds active generated mine and volcano instances to the save graph; reattaches deserialized instances to the game's static active registries during `Preloaded`. |
| `src/Core/FtmSidecarStore.cs` | `QuickSave.Core` | FTM owner discovery, exact-current-save sidecar capture, manifest + payload storage, hash-verified restore, quarantine, rollback. No game/SMAPI dependencies. |
| `src/Core/SlotStore.cs` | `QuickSave.Core` | Journal, staging, verification, commit/rotation, roll-forward/rollback, recovery, load selection. No game/SMAPI dependencies. |
| `src/Core/Generation.cs` | `QuickSave.Core` | Generation file format (`QuickSave.meta`, `READY`, data XML, `SaveGameInfo`, FTM manifest) and read-only verifier. No game/SMAPI dependencies. |
| `src/Core/KeyValueFile.cs` | `QuickSave.Core` | Line-based `key=percentEscape(value)` format; strict UTF-8, duplicate/format rejection; atomic durable writes. |
| `src/Core/FileOps.cs` | `QuickSave.Core` | Path containment/validation, symlink-aware checks, durable atomic writes (temp + `Flush(true)` + atomic move), directory move/delete helpers. |
| `src/Core/Hashing.cs` | `QuickSave.Core` | SHA-256 helpers (`StampFile`, `StampBytes`). |
| `src/Core/BusyGuard.cs` | `QuickSave.Core` | Single-holder re-entrancy guard with token + acquisition timestamp and stuck-token break. |
| `src/Core/XmlRootProbe.cs` | `QuickSave.Core` | Forward-only XML well-formedness/root probe (DTD prohibited, trailing content rejected, counted elements). |
| `src/Core/ModLog.cs` | `QuickSave.Core` | UTC-timestamped logging to SMAPI console and `Saves/QuickSaveAndroid/logs/QuickSave.log` (2 MB rotation to `.old`). |
| `manifest.json`, `i18n/default.json`, `i18n/ru.json` | — | SMAPI manifest and English/Russian translation keys. |
| `QuickSave.csproj` | — | Build project. References in `lib/` are compile-time only (`Private=false`); manifest and i18n are copied to output. |

## 3. Save flow (synchronous, on the game thread)

`SaveService.TryManualSave(source)`:

1. `BusyGuard.TryAcquire("save")`; if busy, HUD `notify.busy`, reject. A token older than 10 minutes may be broken with an error log.
2. `CheckGameReady(isSave: true)`: `Context.IsWorldReady`, `Game1.player != null`, `Game1.currentLocation != null`, `!Game1.exitToTitle`, `!Context.IsMultiplayer`, not `TitleMenu`, `Game1.gameMode == 3`, `Game1.currentLoader == null`, `!Game1.eventUp`, `!SaveGame.saveInProgress`, `!SaveGame.IsProcessing`. Denials show a typed translation key.
3. HUD `notify.saving`. Resolve the slot: `SaveGame.FilterFileName(Game1.GetSaveGameName(false)) + "_" + Game1.uniqueIDForThisGame` (fallbacks: farm name, player name, `"QuickSave"`). Validate `[A-Za-z0-9_-]{1,160}`.
4. Find FTM owners under the Mods root (when enabled).
5. `api.SetSaving(true)` (FTM `IsSaving` becomes true), raise `SavingEvent`. FTM writes its `_QuickSave_SaveData.save` sidecars and removes its tracked spawns from the live world. Any handler failure aborts.
6. `SaveGraphInspector.ExtractFtmObjects()` removes FTM-typed `Object`s from every `GameLocation.objects` (including building interiors) into a temporary list.
7. `SaveGraphInspector.Audit()` scans known polymorphic slots; any object whose assembly is not trusted is a finding and aborts the save with slot/type/assembly logged.
8. `SnapshotBuilder.Build()` builds `SaveGame` from live state and serializes `<SaveGame>` + `<Farmer>`. Root probes (and optional round-trip deserialization) run here. Live object graph is not replaced (only `player.saveTime/gameVersion/gameVersionLabel` are temporarily set and restored in `finally`).
9. Capture only the exact current farm + unique-ID sidecar (`<saveName>_<uniqueID>_QuickSave_SaveData.save`) under each FTM owner's `data/` into memory with SHA-256; temporary staging-name sidecars are ignored.
10. Restore extracted FTM objects into their exact location/tile and verify reference equality (up to 3 attempts per object). Failure aborts; `finally` retries restoration.
11. Raise `SavedEvent` (FTM recreates protected spawns and resets its saving flag), then `api.SetSaving(false)`. A handler failure aborts before commit.
12. `GenerationFiles.Build(...)` + `store.Commit(...)`: journal + staging + verification + atomic rotation. Generation metadata includes dynamic mine/volcano level counts. On success HUD `button.save.done` and a detailed `SAVE OK` log line (slot, action, nonce, both SHA-256 values, FTM count, duration).
13. `finally`: restore any still-extracted objects, raise a late `SavedEvent` if `SavingEvent` ran but `SavedEvent` did not, force `IsSaving=false`, release busy, log duration.

Important ordering note: `SavedEvent` runs **before** the file commit so the live world is restored before any new generation becomes active, and a handler failure cannot leave a committed generation that the world was not restored for. If the file commit then fails, the user sees save failure, no new generation is active and the live world remains intact (the previous active generation is preserved by the commit protocol). This differs from old 1.6.x where `SavedEvent` was post-commit; see `reports/KNOWN_LIMITATIONS_AND_RISKS.md`.

## 4. Load flow (deferred to next tick)

`SaveService.TryManualLoad(source)`:

1. Busy guard acquire, `CheckGameReady(isSave: false)`.
2. `store.SelectForLoad(slot)` runs recovery for the slot, verifies `active`, falls back to `previous` if active is unusable, returns `nosave` / `corrupt` otherwise. Selection does not mutate generation folders.
3. On success: set `loadPending`, release token only on failure; HUD `notify.loading`. It does **not** call `SaveGame.Load` inside the click because SMAPI Android's `ModQuickSaveOptionPage` calls `OnTapCloseButton()` (reflection) right after `TryLoad()` returns, and `UpdateTicked` is not raised while `gameMode == 6`.

On the next `UpdateTicked`, `BeginPendingLoad()`:

1. Re-check game readiness. Close any `Game1.activeClickableMenu` via `Game1.exitActiveMenu()` so menus do not interfere.
2. If FTM sidecar snapshots are enabled, `FtmSidecarStore.PrepareRestore(...)` hash-verifies every stored payload before touching live files, verifies the full generation manifest but restores only `<saveName>_<uniqueID>_QuickSave_SaveData.save` for the saved farm, and ignores legacy temporary staging-name entries. It quarantines unlisted live `*_QuickSave_SaveData.save` files for the union of saved owners and owners discovered in the current Mods tree, including newly installed packs absent from the selected generation. An empty or missing FTM manifest still quarantines current-owner sidecars so stale state cannot leak into the load. Files are moved to quarantine, never deleted; missing owners are skipped. Returns a rollback-capable transaction.
3. `api.SetLoading(true)`, raise `LoadingEvent`. Failure aborts and rolls back sidecars.
4. `SaveGame.CancelToTitle = false`; `SaveGame.Load(<generationDir>/<slot>_ManualQS, false, false)` using Android's namespaced staging folder.
5. At `LoadStageChanged:Preloaded`, `DynamicLocationSnapshot` moves deserialized generated mine/volcano levels from `Game1.locations` back into `MineShaft.activeMines` / `VolcanoDungeon.activeLevels`. QuickSave restores the original farm name before third-party `SaveLoaded` handlers, then logs whether SMAPI `Constants.CurrentSavePath` resolves to the original save folder. This prevents SVE's built-in JsonAssets `ItemMigrator` from receiving a null `CurrentSavePath` while the staged temp name is active.
6. `MonitorActiveLoad()` runs on each `UpdateTicked`:
   - observes loading state (`gameMode == 6` or `currentLoader != null`);
   - aborts on `Game1.exitToTitle` or a 120 s timeout;
   - aborts if `SaveGame.Load` returned but no loading state appeared within 8 s;
   - completes when `SawSaveLoaded && gameMode == 3 && currentLoader == null && Context.IsWorldReady && currentLocation != null`; fallback completion allows `SawDayStarted` or `SawLoadingState` under the same gameplay conditions once `SaveGame.Load` returned.
7. `CompleteActiveLoad`: `SetLoading(false)`, raise `LoadedEvent`, clear the FTM transaction without rollback, HUD `button.load.done` only when runtime, dynamic-location and FTM states are verified; otherwise `LOAD PARTIAL` with the exact missing state. Release busy.
8. `OnReturnedToTitle` cancels a pending load or fails an active load. `FailActiveLoad`: roll back FTM sidecars, `CancelToTitle=false`, `SetLoading(false)`, raise `LoadedEvent` (so handlers can reset), HUD `button.load.failed`, release busy.

`IsLoading` stays `true` through `SaveLoaded` and `DayStarted` while a load is active, so FTM can read its `_QuickSave` sidecar during `DayStarted` before `LoadedEvent` is raised.

## 5. Busy / concurrency model

- All operations run on the SMAPI game thread (`ModEntry` event callbacks / console commands / reflection calls). `BusyGuard` uses `Interlocked.CompareExchange` for the single-holder lock and a token comparison for release.
- `IsBusy = busy.IsBusy || loadPending || activeLoad != null`; a save or load request while a load is pending/active, or vice versa, is rejected with `notify.busy`.
- Stuck guard: only after 10 minutes the old token can be broken, with flags reset and an error logged. This is a last-resort recovery, not normal flow.
- `QuickSaveApi` event accessors and raise methods synchronize on an internal lock; `IsSaving`/`IsLoading` are `volatile`.

## 6. Android touch UI integration (static proof)

SMAPI Android 4.3.2.5 contains `StardewModdingAPI.Mobile.ModQuickSaveOptionPage` (decompiled reference at `/data/data/com.termux/files/usr/tmp/opencode/study/smapi_dec/StardewModdingAPI.Mobile/ModQuickSaveOptionPage.cs`):

- `Init` registers `RegisterOnModLoaded("QuickSave.dll", ...)`, sets `MainType = modAssembly.GetType("QuickSave.Lib.Main")`, and resolves `TrySave`/`TryLoad` by name with `AccessTools.Method`.
- `SetupOptionPage` inserts `OptionsButton("Quick Save")` at index 2 and `OptionsButton("Load Last Quick Save")` at index 3 when the mod is available.
- Click handlers invoke `TrySave`/`TryLoad` via reflection on `null` target, then call `OnTapCloseButton` on the tracked options page via reflection.

Our built DLL exposes exactly `QuickSave.Lib.Main.TrySave()` and `QuickSave.Lib.Main.TryLoad()` as public static methods returning `void` (verified with `ilspycmd -t`, log `logs/C1_A1_ilspy_api.log`), and the entry DLL is named `QuickSave.dll`. The methods never throw (try/catch around everything) and `TryLoad` only schedules; the load starts on the next tick, outside the closing options page.

Not verified: actual button rendering, scroll position, click delivery and menu closing on a device (T9, NOT TESTED).

## 7. Filesystem layout (all relative to the game's real saves folder; QuickSave prefers `Program.GetSavesFolder()` for load-staging compatibility and falls back to `Game1.savesPath`)

```
Saves/
  <vanilla slots>                      NEVER read/written by QuickSave
  QuickSaveAndroid/
    active/<slot>/                     committed generation used by the next quick load
      <slot>_ManualQS                  XML, root <SaveGame>
      SaveGameInfo                     XML, root <Farmer>
      QuickSave.meta                   key=value metadata + hashes
      READY                            sealed marker written last; carries meta/hash links
      ftm/sidecars.kv                  FTM sidecar manifest (key=value)
      ftm/files/<n>.bin                raw FTM sidecar payloads
    previous/<slot>/                   generation active before the last successful save
    staging/<slot>/                    in-progress generation (never loaded)
    state/<slot>.journal               PREPARED / COMMITTING transaction journal
    trash/<nonce>-prev-.../            rotated-out previous generation pending deletion
    corrupt/<slot>-<ts>-<nonce>/       damaged active moved aside for inspection
    quarantine/
      ftm-load-<tx>-<ts>/ftm/...       stale or damaged files moved aside, never deleted
      ...                              damaged journals, unknown leftovers
    logs/QuickSave.log                 file log (2 MB rotation to .old)
```

All writes go through temp file + `Flush(true)` + atomic move. Directory paths are validated against traversal and symlink escapes (`FileOps.ResolveUnder`).

## 8. Configuration, logging, translations

`config.json` (SMAPI-generated in the mod folder; all fields optional, invalid file falls back to defaults with a console warning):

| Field | Default | Meaning |
|---|---|---|
| `EnableDiagnostics` | `true` | Verbose debug lines for audits, FTM discovery and commit plans. |
| `VerifySnapshotRoundTrip` | `false` | After serializing, deserialize both XML files back and check identity/date/player/root probes. Costs one extra full parse + object graph. |
| `EnableFtmSidecarSnapshots` | `true` | Capture/restore FTM `*_QuickSave_SaveData.save` sidecars per generation. |
| `ModsRootPath` | `""` | Optional explicit Mods folder for FTM discovery; otherwise the nearest ancestor folder named `Mods` (up to 4 levels) or the mod's parent folder. |

Logging: `ModLog` writes UTC timestamped lines to the SMAPI console (Info/Warn/Error mapping) and, after `GameLaunched`, also to `QuickSave.log` with 2 MB rotation. Each save/load logs an attempt ID (`save-<utc>-<n>` / `load-<utc>-<n>`), transaction IDs, durations, selected generation, FTM counts, handler counts/failures, and SHA-256 values.

Translations: `i18n/default.json` (English fallback) and `i18n/ru.json` (Russian) define all HUD keys used by `Show(...)`. Missing keys fall back to the key name with a warning.

## 9. Deliberate differences from the historical QuickSave 1.6.x project

- New code base written from scratch; no old source files copied. Old archives were used only as historical reference for requirements and failure modes.
- Storage is `Saves/QuickSaveAndroid/` instead of `Saves/ManualSaves/`; generations are `active`/`previous` directories with `READY` and journal instead of `_old` file suffix conventions.
- Touch buttons come from SMAPI Android's built-in `ModQuickSaveOptionPage`; no reflection into private `OptionsPage` members from this mod.
- `SavedEvent` is raised before the file commit (see §3); object extraction is limited to FTM objects and the rest of the save graph is fail-closed audited (no manual deletion of unknown external NPCs).
- FTM sidecars are captured into each generation's `ftm/` folder and restored from the selected generation before `SaveGame.Load`, not left as a single shared file.
