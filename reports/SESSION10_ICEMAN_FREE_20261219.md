# SESSION 10 (iceman-free) — 2026-12-19

## Startup (mandatory)
- Read `.state/PROJECT_STATUS.md`, latest handoffs (`HANDOFF_20261219_session9_verification.md`, `HANDOFF_20261219_session9_iceman_free.md`), `docs/SOURCE_MATERIALS_INDEX.md`, `docs/ARCHITECTURE.md`, `docs/TRANSACTION_AND_RECOVERY.md`.
- Confirmed MASTER_RULES.md / MASTER_TASK.md / AGENT_HANDOFF_TEMPLATE.md / MODEL_CHAIN.md do not exist in workspace root; followed user-provided rules.
- Inspected real workspace state, logs, release zips, source materials in `/storage/emulated/0/Download/mods 2.0` (read-only).
- No git repo.

## Source materials reviewed this session
- `/storage/emulated/0/Download/mods 2.0/Quicksave Known Errors And Fix Guide Ru.txt` (read sections 1-5: MummyFTM/XmlSerializer blocker, FTM lifecycle, FTM sidecar generation-binding blocker, semantics note start).
- `/storage/emulated/0/Download/mods 2.0/Quicksave Android Test Instruction.txt` (read sections 1-5: old-line warning, version/status confusion, known risks including mailbox/countdownToWedding/stats/junimoChest audit note).
- Confirmed backup checksum already verified in prior session (not re-copied). Originals untouched.

## Real issue found and fixed (evidence-based)
### Bug: staged load temp name polluted/broke save identity
- Session 9 fixed load to use name-based staging (`__QuickSaveAndroid_LoadTemp__`) because Android 1.6.15 `SaveGame.Load` expects a save name, not a full path. Confirmed by decompiled `SaveGame.Load`/`LoadAfterPermissionCheck`.
- New risk found by decompiling Android 1.6.15 `SaveGame.getLoadEnumerator` (ilspycmd): it calls `Game1.SetSaveName(Path.GetFileNameWithoutExtension(file).Split('_').FirstOrDefault())`.
- For `__QuickSaveAndroid_LoadTemp__`, split-by-`_` yields an empty first element, so the loader sets save name to empty string. This pollutes save identity during/after load.
- A non-empty but wrong temp name would also be bad because `ResolveSlot()` uses `Game1.GetSaveGameName()` and would compute a wrong QuickSave slot (`QuickSaveAndroidLoadTemp_<uniqueId>`), risking cross-slot confusion. Restoring original name is required.
- Evidence: `ilspycmd -t StardewValley.SaveGame lib/StardewValley.dll` shows `Game1.SetSaveName(...)` in `getLoadEnumerator` case 0; `ilspycmd -t StardewValley.Game1` shows `SetSaveName/GetSaveGameName` store/return `_currentSaveName`.

### Fix (minimal)
- `src/Core/SaveService.cs`:
  - Changed staged load temp name to `QuickSaveAndroidLoadTemp` (no underscores, non-empty, clearly namespaced).
  - Capture `Game1.GetSaveGameName(set_value:false)` before staging/load as `ActiveLoad.OriginalSaveName`.
  - Restore original save name on load completion, load failure, and stuck-busy cleanup (`RestoreOriginalSaveName`).
  - Cleanup accepts both current name and legacy `__QuickSaveAndroid_LoadTemp__` for stale-folder cleanup (exact-name guard preserved).
  - Added diagnostic logging of original save name.

## Not changed
- No changes to save/load transaction semantics, FTM sidecar capture/restore, slot store, snapshot builder, type audit, or manifest.
- No originals in `/storage/emulated/0/Download/mods 2.0` modified.

## Build/tests
- `dotnet build -c Release -v minimal` — PASS (0 warnings, 0 errors). Log: `logs/build_20261219_session10.log`.
- `dotnet run --project tests/QuickSave.Tests/QuickSave.Tests.csproj -c Release` — PASS (30/30). Log: `logs/tests_20261219_session10.log`.

## Artifacts refreshed
- `release/QuickSave_ANDROID_1.0.zip` rebuilt (new DLL). SHA256: `14f06920cbcc19441a5298b1fd283ee56b06e961040c056b60ac5f7b7cfe4acc`.
- `release/QuickSave_SOURCE_AND_TECHNICAL_REPORT_1.0.zip` rebuilt (includes this session handoff/report/logs). SHA256 recorded in `.sha256` file.
- Downloads copies refreshed: `/storage/emulated/0/Download/QuickSave_ANDROID_1.0.zip`, `/storage/emulated/0/Download/QuickSave_SOURCE_AND_TECHNICAL_REPORT_1.0.zip`.

## Remaining blockers (unchanged)
- Real Android in-game save/load not tested.
- Name-based staged load runtime not tested on device.
- FTM sidecar runtime lifecycle not tested on device.
- SMAPI Android button reflection runtime not tested.
- SaveGraph audit completeness not proven for all modded graphs (fail-closed by design).
- cleanupBeforeSave()/trinket unapply skipped by design (runtime effect unproven).
- PROJECT_COMPLETE remains NO.
