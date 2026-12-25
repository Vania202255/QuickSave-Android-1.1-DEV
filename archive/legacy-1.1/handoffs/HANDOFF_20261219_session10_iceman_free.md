# HANDOFF — QuickSave Android 1.0 (Session 10, iceman-free)

Date: 2026-12-19 (Termux/Android)
Agent: iceman-free (current)
Working dir: /data/data/com.termux/files/home/QuickSave_Android_1.0

## 1) Project state / version
- Project: **QuickSave Android 1.0** (standalone new project). NOT QuickSave 1.6.x continuation.
- Manifest: `Name=QuickSave`, `UniqueID=DLX.QuickSave`, `Version=1.0.0`, `EntryDll=QuickSave.dll`, `MinimumApiVersion=4.3.0`.
- Source: `src/` (16 C# files). Tests: `tests/QuickSave.Tests/`. Build target: net9.0, Android 1.6.15.24156 refs in `lib/`.
- PROJECT_COMPLETE: **NO** (Android runtime evidence missing; completion criteria not fully satisfied).

## 2) What was studied this session (mandatory startup)
- Read `.state/PROJECT_STATUS.md`.
- Read latest handoffs: `handoffs/HANDOFF_20261219_session9_verification.md` and `handoffs/HANDOFF_20261219_session9_iceman_free.md`.
- Read `docs/SOURCE_MATERIALS_INDEX.md`, `docs/ARCHITECTURE.md`, `docs/TRANSACTION_AND_RECOVERY.md`.
- Confirmed required MASTER_* files (MASTER_RULES.md, MASTER_TASK.md, AGENT_HANDOFF_TEMPLATE.md, MODEL_CHAIN.md) do **not** exist in workspace root; followed user-provided rules as normative.
- Inspected real workspace state (`ls`, release/, logs/, reports/, handoffs/), no git repo.
- Inspected source materials folder `/storage/emulated/0/Download/mods 2.0` (read-only): QuickSave 1.5.0 zip, QuickSave project backup zip+sha256, known errors/fix guide, test instruction, start-here/handoff docs, OpenCode reference. Originals not modified.
- Read old reference guides (read-only): `Quicksave Known Errors And Fix Guide Ru.txt` (sections 1-5) and `Quicksave Android Test Instruction.txt` (sections 1-5). Treated as historical risk reference only; did not follow old 1.6.x continuation instructions.
- Decompiled Android 1.6.15 `StardewValley.SaveGame` and `StardewValley.Game1` via `ilspycmd` for load/save-name evidence.

## 3) Actions performed (real work)
1. **Found/fixed real bug (evidence-based): staged load temp name polluted save identity.**
   - Session 9 correctly switched load to name-based staging because Android 1.6.15 `SaveGame.Load` expects a save name, not a full path.
   - Decompiled `SaveGame.getLoadEnumerator` (Android 1.6.15) shows: `Game1.SetSaveName(Path.GetFileNameWithoutExtension(file).Split('_').FirstOrDefault())` early in load.
   - The session-9 temp name `__QuickSaveAndroid_LoadTemp__` splits by `_` to an empty first segment, so the loader sets the game's save name to empty string. This pollutes save identity.
   - A wrong non-empty temp name would also be dangerous: `ResolveSlot()` uses `Game1.GetSaveGameName(set_value:false)` and would compute the wrong QuickSave slot if the name were not restored.
   - Fix in `src/Core/SaveService.cs` (minimal):
     - Use safe temp name `QuickSaveAndroidLoadTemp` (no underscores, namespaced, not a real slot).
     - Capture original save name before staging/load (`ActiveLoad.OriginalSaveName = Game1.GetSaveGameName(set_value:false)`).
     - Restore original save name on load completion, load failure, and stuck-busy cleanup (`RestoreOriginalSaveName()`).
     - Stale cleanup deletes both current `QuickSaveAndroidLoadTemp` and legacy `__QuickSaveAndroid_LoadTemp__` (exact-name guards preserved).
     - Added diagnostic log showing original save name at load start.
2. Rebuilt and verified build/tests after fix.
3. Rebuilt mod ZIP and source/report ZIP; refreshed Downloads copies.

## 4) Files changed/created this session
- Modified: `src/Core/SaveService.cs` (load staging name + save-name capture/restore + legacy cleanup).
- Updated: `.state/PROJECT_STATUS.md`.
- Created: `reports/SESSION10_ICEMAN_FREE_20261219.md`.
- Created: `logs/build_20261219_session10.log`.
- Created: `logs/tests_20261219_session10.log`.
- Created: `handoffs/HANDOFF_20261219_session10_iceman_free.md` (this file).
- Rebuilt: `release/QuickSave_ANDROID_1.0.zip`, `release/QuickSave_ANDROID_1.0.zip.sha256`.
- Rebuilt: `release/QuickSave_SOURCE_AND_TECHNICAL_REPORT_1.0.zip`, `release/QuickSave_SOURCE_AND_TECHNICAL_REPORT_1.0.zip.sha256`.
- Refreshed deliverable copies in `/storage/emulated/0/Download/` (same names).
- Not changed: originals in `/storage/emulated/0/Download/mods 2.0`.

## 5) Problems fixed (with evidence)
- **Save-name pollution from staged load temp name** (confirmed by decompile + code inspection): fixed by safe temp name and explicit restore. Build/tests PASS. Runtime NOT TESTED on device.
- Previously fixed (sessions 8-9, still present): Android load path contract mismatch (name not full path), LoadEvent sender null, stuck-busy FTM rollback, save-failure IsSaving cleanup, eventUp/load block, largeTerrainFeatures/equipment audit.

## 6) Unresolved / not proven (blocks full completion)
1. **Real Android in-game test NOT DONE** — no manual save/load, slot isolation, FTM+SVE scenario, corruption/interruption recovery on device. Requires Android device with SMAPI 4.3+ and Stardew Valley 1.6.15.
2. **Name-based staged load runtime behavior** — evidence-based fix from decompile, but NOT TESTED on real Android SMAPI.
3. **Save-name restore runtime behavior** — evidence-based; needs device confirmation (check SMAPI log and vanilla save folder behavior after quick load).
4. **SMAPI Android button reflection entrypoint** (`QuickSave.Lib.Main.TrySave/TryLoad`) — static contract present, device runtime NOT TESTED.
5. **FTM sidecar runtime lifecycle** (A/B generations, interrupted B then load A, real FTM 1.26.1) — offline logic tests pass, device runtime NOT TESTED.
6. **SaveGraph audit completeness** — defensive/fail-closed for unknown polymorphic types; not proven complete for full 1.6.15/modded graph. Intentional tradeoff.
7. **SnapshotBuilder skips cleanupBeforeSave()/trinket unapply** — documented tradeoff to avoid mutating live world; runtime effect NOT TESTED.
8. **Saves-root identity** — staging uses `savesRootProvider()` (Game1.savesPath/Program.GetSavesFolder()); SaveGame.Load uses Program.GetSavesFolder() internally. Expected same, but NOT device-confirmed.

## 7) Exact stopping point
- Code fix applied for save-name pollution; build/tests pass; mod ZIP and source/report ZIP rebuilt. No further safe development possible without Android device/runtime evidence.

## 8) Commands / results
- `dotnet build -c Release -v minimal` → PASS (0 warnings, 0 errors). `logs/build_20261219_session10.log`
- `dotnet run --project tests/QuickSave.Tests/QuickSave.Tests.csproj -c Release` → PASS (30/30). `logs/tests_20261219_session10.log`
- Mod ZIP SHA256: `14f06920cbcc19441a5298b1fd283ee56b06e961040c056b60ac5f7b7cfe4acc` (`release/QuickSave_ANDROID_1.0.zip.sha256`)

## 9) Errors / limitations
- No Android device / SMAPI Android runtime / Stardew Valley 1.6.15 runtime available for in-game validation in this environment.
- Cannot claim in-game save/load works. Cannot claim full completion.

## 10) Concrete next actions for next agent/cycle
1. Read this handoff and `.state/PROJECT_STATUS.md` first; do not redo work blindly.
2. On Android device with SMAPI 4.3+ and Stardew 1.6.15: install `release/QuickSave_ANDROID_1.0.zip` (unzip folder into Mods).
3. Run `docs/ANDROID_RUNTIME_TEST_CHECKLIST.md` fully; capture SMAPI logs.
4. Verify: manual save, manual load, slot isolation, original save untouched except intended SMAPI behavior, FTM 1.26.1 sidecar A/B/interrupt recovery, corruption/interruption recovery.
5. Specifically confirm staged load works (SMAPI log shows `calling SaveGame.Load('QuickSaveAndroidLoadTemp'...) ... (originalSaveName='...')`) and original save name is restored after load.
6. Confirm vanilla save after quick load still targets the real save slot (not QuickSaveAndroidLoadTemp).
7. If a real bug is found, fix minimally with evidence, rebuild, rerun offline tests, then retest on device.
8. Only after all required criteria have real evidence: set `PROJECT_COMPLETE: YES` in `.state/PROJECT_STATUS.md` and refresh final deliverable ZIPs.

## 11) Prohibitions for next agent
- Do NOT continue/rename old QuickSave 1.6.x as this project.
- Do NOT modify originals in `/storage/emulated/0/Download/mods 2.0`.
- Do NOT delete backups/user data. No destructive git commands.
- Do NOT claim Android runtime/in-game testing without actual logs/evidence.
- Do NOT set `PROJECT_COMPLETE: YES` without satisfying all completion criteria with evidence.
- Do NOT widen FTM operations beyond `_QuickSave_SaveData.save` whitelist and verified generation payloads.
- Do NOT remove load-staging safety guards (exact namespaced folder only, real-slot-name refusal, save-name restore).
