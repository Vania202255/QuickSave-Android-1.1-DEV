# Android Runtime Test Checklist (QuickSave Android 1.0)

Status: NOT EXECUTED in this environment (no Android device/SMAPI runtime). Use this on Android with SMAPI 4.3+ and Stardew Valley 1.6.15.

## Preconditions
- Install mod folder `QuickSave/` (manifest.json, QuickSave.dll, i18n/*) into SMAPI Mods.
- Confirm SMAPI log shows mod loaded: `DLX.QuickSave` / QuickSave Android 1.0.0.
- Use a disposable test save slot (or backed-up saves). Do NOT test on irreplaceable saves.
- Enable SMAPI console/log capture.

## 1. Basic manual save/load
- Load a farm, move to a known location/inventory state.
- Confirm SMAPI/QuickSave log includes saves-root identity line: `Saves root resolved=...; Game1.savesPath=...; Program.GetSavesFolder()=...; same=...`.
- Trigger save via SMAPI Android Quick Save button and/or `quicksave_manual`.
- PASS if HUD/log reports success and `Saves/QuickSaveAndroid/active/<slot>/` contains `data.xml`, `info.xml`, `meta.txt`, `manifest.sha256` (and FTM files only when applicable).
- Change state (move items/time/position as safe), trigger `quickload_manual`.
- PASS if world returns to the saved state after load completes and log shows `SaveGame.Load('QuickSaveAndroidLoadTemp'...) ... (originalSaveName='...')` followed by original save-name restore when needed.

## 2. Slot isolation
- Save in slot A, note marker state.
- Load slot B, perform different save.
- Load slot A again.
- PASS if slot A loads its own snapshot, not slot B.

## 3. Atomic/backup behavior (observable)
- After two successful saves, confirm `active/` and `previous/` exist for slot.
- PASS if previous remains loadable fallback (simulate by renaming/corrupting active only in a disposable test copy, not live original saves).

## 4. Failure safety
- Induce a safe failure (e.g., make store path unwritable in disposable environment if possible) or observe logs during any failure.
- PASS if no partial snapshot becomes trusted active generation; original vanilla saves untouched.
- If a load fails/cannot start, confirm log shows FTM sidecar rollback (when applicable) and original save name is restored or pending-restore retry is scheduled (no silent leak to `QuickSaveAndroidLoadTemp`).

## 5. FTM 1.26.1 / SVE compatibility (if installed)
- Install Farm Type Manager 1.26.1 (+ SVE scenario if used).
- Confirm SMAPI shows FTM API bound to DLX.QuickSave.
- During save, confirm logs show SavingEvent handlers count > 0 when FTM is present and FTM sidecars captured when expected.
- Save (A), change world state, save again (B), load A.
- PASS if FTM state matches A (not B) and no XmlSerializer/MummyFTM corruption occurs.
- If Mods folder cannot be auto-detected, set `ModsRootPath` in config and confirm logs no longer warn about unavailable Mods folder.

## 6. Interruption/corruption recovery (disposable test only)
- Force-interrupt during staging/commit only in disposable test setup.
- Restart/load mod; check logs for recovery action.
- PASS if store recovers to valid active/previous or fails closed without claiming success.
- Confirm stale `QuickSaveAndroidLoadTemp` / legacy `__QuickSaveAndroid_LoadTemp__` folders are cleaned on startup when present.

## Evidence to capture
- SMAPI log excerpts (save start/commit, load schedule/start/complete, recovery).
- Saves-root identity log line and confirmation whether `Game1.savesPath == Program.GetSavesFolder()`.
- Confirmation that post-load vanilla save targets the real slot (not `QuickSaveAndroidLoadTemp`), including after a failed load attempt.
- Store folder listing before/after.
- Screenshots/HUD messages.
- Exact mod versions (QuickSave, SMAPI, SV, FTM/SVE).
