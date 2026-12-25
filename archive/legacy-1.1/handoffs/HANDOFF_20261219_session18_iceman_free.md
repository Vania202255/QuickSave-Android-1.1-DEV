# HANDOFF — QuickSave Android 1.0 (Session 18, iceman-free)

Date: 2026-12-19 (Termux/Android)
Agent: iceman-free (current)
Working dir: /data/data/com.termux/files/home/QuickSave_Android_1.0

## 1) Project state / version
- Project: **QuickSave Android 1.0** (standalone new project). NOT QuickSave 1.6.x continuation.
- Manifest: `Name=QuickSave`, `UniqueID=DLX.QuickSave`, `Version=1.0.0`, `EntryDll=QuickSave.dll`, `MinimumApiVersion=4.3.0`.
- Build: PASS (0 warnings, 0 errors), net9.0. Log: `logs/build_20261219_session18_iceman_free.log`.
- Offline logic tests: PASS (30/30). Log: `logs/tests_20261219_session18_iceman_free.log`.
- PROJECT_COMPLETE: **NO** (Android runtime evidence missing; no device/runtime available).

## 2) Mandatory startup performed
- Read `.state/PROJECT_STATUS.md`.
- Read latest handoffs: `HANDOFF_20261219_session17_iceman_free.md`, `HANDOFF_20261219_session16b_iceman_free.md`.
- Read `docs/SOURCE_MATERIALS_INDEX.md`, `docs/ANDROID_RUNTIME_TEST_CHECKLIST.md`.
- Confirmed MASTER_RULES.md / MASTER_TASK.md / AGENT_HANDOFF_TEMPLATE.md / MODEL_CHAIN.md do not exist in workspace.
- Inspected real workspace state (`ls`, src/, docs/, tests/, logs/, handoffs/, release/, backup/, .state/). No git repo (`git status` -> not a repo).
- Verified dotnet present (`dotnet 9.0.118`). Fresh build PASS; fresh tests PASS (30/30).
- Inventoried `/storage/emulated/0/Download/mods 2.0` (read-only). Read `Quicksave Known Errors And Fix Guide Ru.txt` (MummyFTM/FTM lifecycle sections) and used existing source index/checklist as reference. Originals not modified.
- Reviewed actual code: `src/Core/SaveService.cs`, `src/Core/TypeAudit.cs` (SaveGraphInspector), `src/Core/SlotStore.cs`, `src/Core/SnapshotBuilder.cs`, `src/Core/FtmSidecarStore.cs`, `src/ModEntry.cs`.

## 3) Real work performed (code fix)
**Evidence-based defensive fix in `src/Core/SaveService.cs` (save-name restore safety):**
- Problem (code evidence): session 17 added pending save-name restore retry, but `BeginPendingLoad()` still captured `Game1.GetSaveGameName(false)` as `load.OriginalSaveName` unconditionally. If a previous restore failed and left the game name stuck on the temp staging name (`QuickSaveAndroidLoadTemp`), a subsequent load could capture the temp name as the "original" and then `RestoreOriginalSaveName()` would restore to the temp name and clear `pendingSaveNameRestore`, losing the real original slot name. This could leave vanilla saves targeting the temp folder name.
- Fix (minimal): when starting a load, prefer the current game name when it is a real (non-temp) name; if current name is a known temp staging name, fall back to `pendingSaveNameRestore` (the real original) if present; never use a known temp name as restore target. Added `IsKnownTempLoadName()` helper (covers `QuickSaveAndroidLoadTemp` and legacy `__QuickSaveAndroid_LoadTemp__`). Added defensive guards in `RestoreOriginalSaveName()` and `TryRestorePendingSaveName()` to refuse/clear unsafe temp-name values. Clears stale pending value when current name is already real.
- No load/staging/FTM/slot-store behavior changed except this safety guard.

## 4) Files changed/created this session
- Modified: `src/Core/SaveService.cs` (defensive original-save-name capture/restore guard).
- Modified: `.state/PROJECT_STATUS.md`.
- Created: `logs/build_20261219_session18_iceman_free.log`
- Created: `logs/tests_20261219_session18_iceman_free.log`
- Created: `handoffs/HANDOFF_20261219_session18_iceman_free.md` (this file)
- Created: `reports/SESSION18_ICEMAN_FREE_20261219.md`
- Rebuilt: `release/QuickSave_ANDROID_1.0.zip`, `release/QuickSave_ANDROID_1.0.zip.sha256`
- Rebuilt: `release/QuickSave_SOURCE_AND_TECHNICAL_REPORT_1.0.zip`, `release/QuickSave_SOURCE_AND_TECHNICAL_REPORT_1.0.zip.sha256`
- Copied deliverables to `/storage/emulated/0/Download/` (same names; SHA256 match verified).
- Backup: `backup/session18_prev_release/` (previous release ZIPs/checksums before overwrite).

## 5) Problems fixed (with evidence)
- **Original save-name could be lost when a second load starts while name is stuck on temp staging name** (code-evidence defect). Before fix: `BeginPendingLoad()` captured current name blindly; could overwrite real pending original with temp name. After fix: temp names are never used as restore target; real pending original is preserved. Build/tests PASS.

## 6) Checks / results
- `dotnet build -c Release -v minimal` -> PASS (0 warnings, 0 errors). `logs/build_20261219_session18_iceman_free.log`.
- `dotnet run --project tests/QuickSave.Tests/QuickSave.Tests.csproj -c Release` -> PASS 30/30. `logs/tests_20261219_session18_iceman_free.log`.
- Mod ZIP structure verified (QuickSave/ top-level with dll/manifest/i18n).
- SHA256 checksums recorded in `release/*.sha256`; Downloads copies match workspace hashes.

## 7) Unresolved / not proven (blocks full completion)
1. **Real Android in-game test NOT DONE** — no manual save/load, slot isolation, FTM+SVE scenario, corruption/interruption recovery on device. Requires Android device with SMAPI 4.3+ and Stardew Valley 1.6.15.
2. **Name-based staged load runtime behavior** — evidence-based from decompile, NOT TESTED on real Android SMAPI.
3. **Save-name restore runtime behavior (session 17/18 hardening)** — code-evidence only, NOT TESTED on device.
4. **Saves-root identity** — prefers `Program.GetSavesFolder()` (session 15) but NOT runtime-confirmed on device. Verify SMAPI log `Saves root resolved=...; Game1.savesPath=...; Program.GetSavesFolder()=...; same=...`.
5. **SMAPI Android button reflection entrypoint** (`QuickSave.Lib.Main.TrySave/TryLoad`) — static contract present, device runtime NOT TESTED.
6. **FTM sidecar runtime lifecycle** (A/B generations, interrupted B then load A, real FTM 1.26.1) — offline logic tests pass, device runtime NOT TESTED.
7. **SaveGraph audit completeness** — defensive/fail-closed for unknown polymorphic types; not proven complete for full 1.6.15/modded graph. Intentional tradeoff.
8. **SnapshotBuilder skips cleanupBeforeSave()/trinket unapply** — documented tradeoff; runtime effect NOT TESTED.
9. **MummyFTM/FTM monster case** — architecture is fail-closed (type audit catches remaining mod types in characters) and raises SavingEvent/SavedEvent for FTM; but no real FTM 1.26.1 runtime proof on Android.

## 8) Exact stopping point
- Small defensive save-name fix applied, built, tests passed (30/30). Deliverables rebuilt and copied to Downloads with matching checksums. No further safe device-independent fixes identified. Project still blocked on Android runtime evidence.

## 9) Concrete next actions
1. Read this handoff and `.state/PROJECT_STATUS.md` first; do not redo work blindly.
2. On Android device with SMAPI 4.3+ and Stardew 1.6.15: install `release/QuickSave_ANDROID_1.0.zip`.
3. Run `docs/ANDROID_RUNTIME_TEST_CHECKLIST.md`; capture SMAPI logs.
4. Verify manual save, manual load, slot isolation, FTM 1.26.1 sidecar A/B/interrupt recovery, corruption/interruption recovery.
5. Confirm log shows `Saves root resolved=...; Game1.savesPath=...; Program.GetSavesFolder()=...; same=...` and that the resolved root matches actual saves location.
6. Confirm staged load works (`SaveGame.Load('QuickSaveAndroidLoadTemp'...) ... (originalSaveName='...')`) and original save name is restored after load.
7. Confirm vanilla save after quick load still targets the real save slot (not QuickSaveAndroidLoadTemp), including after a failed load attempt.
8. If a real bug is found, fix minimally with evidence, rebuild, rerun offline tests, then retest on device.
9. Only after all required criteria have real evidence: set `PROJECT_COMPLETE: YES` in `.state/PROJECT_STATUS.md` and refresh final deliverable ZIPs.

## 10) Prohibitions for next agent
- Do NOT continue/rename old QuickSave 1.6.x as this project.
- Do NOT modify originals in `/storage/emulated/0/Download/mods 2.0`.
- Do NOT delete backups/user data. No destructive git commands.
- Do NOT claim Android runtime/in-game testing without actual logs/evidence.
- Do NOT set `PROJECT_COMPLETE: YES` without satisfying all completion criteria with evidence.
- Do NOT widen FTM operations beyond `_QuickSave_SaveData.save` whitelist and verified generation payloads.
- Do NOT remove load-staging safety guards (exact namespaced folder only, real-slot-name refusal, save-name restore).
- Do NOT revert session 15 saves-root preference fix without device evidence showing it is wrong.
- Do NOT remove session 17/18 save-name restore/retry/temp-name guards without evidence they cause harm.
