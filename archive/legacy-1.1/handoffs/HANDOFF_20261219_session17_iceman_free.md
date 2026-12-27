# HANDOFF — QuickSave Android 1.0 (Session 17, iceman-free)

Date: 2026-12-19 (Termux/Android)
Agent: iceman-free (current)
Working dir: /data/data/com.termux/files/home/QuickSave_Android_1.0

## 1) Project state / version
- Project: **QuickSave Android 1.0** (standalone new project). NOT QuickSave 1.6.x continuation.
- Manifest: `Name=QuickSave`, `UniqueID=DLX.QuickSave`, `Version=1.0.0`, `EntryDll=QuickSave.dll`, `MinimumApiVersion=4.3.0`.
- Build: PASS (0 warnings, 0 errors), net9.0. Log: `logs/build_20261219_session17_iceman_free.log`.
- Offline logic tests: PASS (30/30). Log: `logs/tests_20261219_session17_iceman_free.log`.
- PROJECT_COMPLETE: **NO** (Android runtime evidence missing; no device available).

## 2) What was studied this session (mandatory startup)
- Read `.state/PROJECT_STATUS.md`, latest handoffs: `handoffs/HANDOFF_20261219_session16b_iceman_free.md`, `handoffs/HANDOFF_20261219_session16_iceman_free.md`, `handoffs/HANDOFF_20261219_session15_iceman_free.md`.
- Read `docs/SOURCE_MATERIALS_INDEX.md`.
- Confirmed MASTER_RULES.md / MASTER_TASK.md / AGENT_HANDOFF_TEMPLATE.md / MODEL_CHAIN.md do not exist in workspace.
- Inspected real workspace state (`ls`, src/, docs/, tests/, logs/, handoffs/, release/, backup/, .state/). No git repo.
- Inventoried `/storage/emulated/0/Download/mods 2.0` (read-only). Reviewed `Quicksave Known Errors And Fix Guide Ru.txt` and `Quicksave Android Test Instruction.txt` as historical reference only (not instructions to continue old project). Originals not modified.
- Read actual source code: `src/ModEntry.cs`, `src/Core/SaveService.cs` (save/load/staging/restore/busy/monitor), `src/Core/SnapshotBuilder.cs`, `src/Core/SlotStore.cs`, `src/Core/FtmSidecarStore.cs`, `src/Core/BusyGuard.cs`, `src/Core/TypeAudit.cs`, tests.
- Decompile evidence (local `lib/StardewValley.dll` 1.6.15.24156 Android, ilspycmd): `SaveGame.Load` / `TryReadSaveFile` resolves normal load path under `Program.GetSavesFolder()` (`Saves/<name>/<name>`). `getSaveEnumerator` writes to `Game1.savesPath` (after first assigning `Program.GetSavesFolder()` then overwriting) — mixed evidence; session-15 preference for `Program.GetSavesFolder()` remains the correct choice for load staging. Also confirmed `getSaveEnumerator` does not write obsolete `mailbox`/`countdownToWedding`/`stats`/`junimoChest` fields (matches existing status note).

## 3) Actions performed (real work)
1. **Evidence-based code fix in `src/Core/SaveService.cs`:**
   - Problem (code evidence): `RestoreOriginalSaveName(ActiveLoad load, string reason)` captured the original name, attempted `Game1.SetSaveName(original)`, logged a warning on failure, then nulled `load.OriginalSaveName` in a `finally` block regardless of success. If restore failed (exception or mismatch), the method silently gave up, leaving the game save name pointed at the temp staging folder `QuickSaveAndroidLoadTemp`. That creates a real risk that a subsequent vanilla save would target the temp folder name.
   - Fix (minimal/defensive): added `pendingSaveNameRestore` + `nextSaveNameRestoreMs` fields; refactored into `TryRestoreSaveName(original, context)` returning bool (logs ERROR on failure, INFO on actual restore, silent when already correct); `RestoreOriginalSaveName` now clears state only on confirmed success and stores pending restore on failure; added `TryRestorePendingSaveName()` rate-limited (5s) retry called from `OnUpdateTicked()` when no active/pending load. This does not change load flow, staging paths, or FTM behavior.
2. **Build/test verification after fix:**
   - `dotnet build -c Release -v minimal` -> PASS (0 warnings, 0 errors). Log: `logs/build_20261219_session17_iceman_free.log`.
   - `dotnet run --project tests/QuickSave.Tests/QuickSave.Tests.csproj -c Release` -> PASS (30/30). Log: `logs/tests_20261219_session17_iceman_free.log`.
3. **Deliverables rebuilt (because code changed):**
   - Rebuilt `release/QuickSave_ANDROID_1.0.zip` (top-level `QuickSave/` folder; contains `QuickSave.dll`, `manifest.json`, `i18n/default.json`, `i18n/ru.json`).
   - Rebuilt `release/QuickSave_SOURCE_AND_TECHNICAL_REPORT_1.0.zip` (clean: src/, tests/ source, docs/, handoffs/, logs/, reports/, .state/, i18n/, manifest.json, QuickSave.csproj, run_quicksave_chain.sh, release checksums; excludes bin/obj/lib/backup/release zip payloads).
   - Updated SHA256 sidecar files in `release/`.
   - Copied both ZIPs to `/storage/emulated/0/Download/` (deliverable location). SHA256 verified match.
4. **Backup:** copied previous release ZIPs to `backup/session17_prev_release/` before overwrite. (Note: a small snapshot folder `backup/session17_pre_fix/` was created after the code edit; it is not a true pre-fix source backup.)

## 4) Files changed/created this session
- Modified: `src/Core/SaveService.cs` (defensive save-name restore retry; minimal).
- Modified: `.state/PROJECT_STATUS.md`.
- Created: `logs/build_20261219_session17_iceman_free.log`
- Created: `logs/tests_20261219_session17_iceman_free.log`
- Created: `handoffs/HANDOFF_20261219_session17_iceman_free.md` (this file)
- Created: `reports/SESSION17_ICEMAN_FREE_20261219.md`
- Rebuilt: `release/QuickSave_ANDROID_1.0.zip`, `release/QuickSave_ANDROID_1.0.zip.sha256`
- Rebuilt: `release/QuickSave_SOURCE_AND_TECHNICAL_REPORT_1.0.zip`, `release/QuickSave_SOURCE_AND_TECHNICAL_REPORT_1.0.zip.sha256`
- Copied deliverables to `/storage/emulated/0/Download/` (same names).

## 5) Problems fixed (with evidence)
- **Save-name restore silent failure risk (code-evidence defect):** before fix, `RestoreOriginalSaveName` nulled the original name in `finally` even on failure (`src/Core/SaveService.cs`, old code). After fix, restore is confirmed before clearing; failures are logged as ERROR and retried on update ticks (rate-limited 5s) while not loading. Build/tests PASS after fix.

## 6) Unresolved / not proven (blocks full completion)
1. **Real Android in-game test NOT DONE** — no manual save/load, slot isolation, FTM+SVE scenario, corruption/interruption recovery on device. Requires Android device with SMAPI 4.3+ and Stardew Valley 1.6.15.
2. **Name-based staged load runtime behavior** — evidence-based from decompile, NOT TESTED on real Android SMAPI.
3. **Save-name restore runtime behavior (including new retry path)** — code-evidence fix, NOT TESTED on device.
4. **Saves-root identity** — prefers `Program.GetSavesFolder()` (session 15) but NOT runtime-confirmed on device. Verify SMAPI log `Saves root resolved=...; Game1.savesPath=...; Program.GetSavesFolder()=...; same=...`.
5. **SMAPI Android button reflection entrypoint** (`QuickSave.Lib.Main.TrySave/TryLoad`) — static contract present, device runtime NOT TESTED.
6. **FTM sidecar runtime lifecycle** (A/B generations, interrupted B then load A, real FTM 1.26.1) — offline logic tests pass, device runtime NOT TESTED.
7. **SaveGraph audit completeness** — defensive/fail-closed for unknown polymorphic types; not proven complete for full 1.6.15/modded graph. Intentional tradeoff.
8. **SnapshotBuilder skips cleanupBeforeSave()/trinket unapply** — documented tradeoff; runtime effect NOT TESTED.

## 7) Exact stopping point
- Code fix applied, built, tests passed (30/30). Deliverables rebuilt and copied to Downloads with matching checksums. No further safe device-independent fixes identified. Project still blocked on Android runtime evidence.

## 8) Commands / results
- `dotnet build -c Release -v minimal` -> PASS (0 warnings, 0 errors). `logs/build_20261219_session17_iceman_free.log`.
- `dotnet run --project tests/QuickSave.Tests/QuickSave.Tests.csproj -c Release` -> PASS 30/30. `logs/tests_20261219_session17_iceman_free.log`.
- `sha256sum release/QuickSave_ANDROID_1.0.zip release/QuickSave_SOURCE_AND_TECHNICAL_REPORT_1.0.zip` -> see `release/*.sha256`.

## 9) Errors / limitations
- No Android device / SMAPI Android runtime / Stardew Valley 1.6.15 runtime available for in-game validation in this environment.
- Cannot claim in-game save/load works. Cannot claim full completion.
- The small `backup/session17_pre_fix/` snapshot was created after the code edit (not a true pre-fix backup); previous release zips were backed up to `backup/session17_prev_release/`.

## 10) Concrete next actions for next agent/cycle
1. Read this handoff and `.state/PROJECT_STATUS.md` first; do not redo work blindly.
2. On Android device with SMAPI 4.3+ and Stardew 1.6.15: install `release/QuickSave_ANDROID_1.0.zip` (unzip folder into Mods folder).
3. Run full runtime test checklist (`docs/ANDROID_RUNTIME_TEST_CHECKLIST.md`); capture SMAPI logs.
4. Verify: manual save, manual load, slot isolation, original save untouched except intended SMAPI behavior, FTM 1.26.1 sidecar A/B/interrupt recovery, corruption/interruption recovery.
5. Specifically confirm SMAPI log shows `Saves root resolved=...; Game1.savesPath=...; Program.GetSavesFolder()=...; same=...` and that the resolved root matches the actual saves location used by the game.
6. Confirm staged load works (`SaveGame.Load('QuickSaveAndroidLoadTemp'...) ... (originalSaveName='...')`) and original save name is restored after load.
7. Confirm vanilla save after quick load still targets the real save slot (not QuickSaveAndroidLoadTemp). This is especially important given session 17's save-name restore hardening.
8. If a real bug is found, fix minimally with evidence, rebuild, rerun offline tests, then retest on device.
9. Only after all required criteria have real evidence: set `PROJECT_COMPLETE: YES` in `.state/PROJECT_STATUS.md` and refresh final deliverable ZIPs.

## 11) Prohibitions for next agent
- Do NOT continue/rename old QuickSave 1.6.x as this project.
- Do NOT modify originals in `/storage/emulated/0/Download/mods 2.0`.
- Do NOT delete backups/user data. No destructive git commands.
- Do NOT claim Android runtime/in-game testing without actual logs/evidence.
- Do NOT set `PROJECT_COMPLETE: YES` without satisfying all completion criteria with evidence.
- Do NOT widen FTM operations beyond `_QuickSave_SaveData.save` whitelist and verified generation payloads.
- Do NOT remove load-staging safety guards (exact namespaced folder only, real-slot-name refusal, save-name restore).
- Do NOT revert the session 15 saves-root preference fix without device evidence showing it is wrong.
- Do NOT remove session 17 save-name restore retry without evidence it causes harm.

## 12) Project structure summary
- `src/` — 16 C# source files across `Api/`, `Core/`, `Lib/`
- `tests/QuickSave.Tests/` — 30 offline logic tests (all pass)
- `docs/` — architecture, transaction/recovery, runtime checklist, known limitations, save graph matrix, source index
- `release/` — `QuickSave_ANDROID_1.0.zip` (mod), `QuickSave_SOURCE_AND_TECHNICAL_REPORT_1.0.zip` (sources+docs+tests+logs+handoffs+reports+checksums)
- `.state/PROJECT_STATUS.md` — current project state
- `handoffs/` — session handoffs
- `logs/` — build and test logs
- `reports/` — session reports
- `backup/` — previous session backups
- `manifest.json` — SMAPI mod manifest
- `QuickSave.csproj` — build project (net9.0, Android 1.6.15.24156 refs)
