# Known Limitations (QuickSave Android 1.0)

Status: factual as of 2026-12-19 session 10. PROJECT_COMPLETE: NO.

## Runtime-unproven (blocking full completion)
- No real Android in-game save/load test performed (manual save/load, slot isolation, corruption/interruption recovery on device).
- Name-based staged load (`QuickSaveAndroidLoadTemp`) and post-load save-name restore are evidence-based from Android 1.6.15 decompile, but not runtime-tested on device.
- Saves-root identity is logged at startup (`Game1.savesPath` vs `Program.GetSavesFolder()`). Code now prefers `Program.GetSavesFolder()` for load-staging compatibility (session 15), but this is still not runtime-confirmed on device; verify the "same=" log line and that staged load is found by `SaveGame.Load`.
- FTM 1.26.1 sidecar capture/restore runtime lifecycle (A/B generations, interrupted B then load A) not tested on device.
- SMAPI Android QuickSave button reflection entrypoint (`QuickSave.Lib.Main.TrySave/TryLoad`) not runtime-tested on device.
- SVE + FTM in-game compatibility not proven by runtime evidence.

## Intentional safety tradeoffs
- SaveGraph type audit is fail-closed for unknown external/runtime types in polymorphic slots; it is defensive but not proven complete for every 1.6.15/modded graph.
- SnapshotBuilder skips `GameLocation.cleanupBeforeSave()` and trinket unapply to avoid mutating the live world during manual save; runtime side effects are unproven.
- FTM sidecar discovery/capture is limited to manifests declaring `UniqueID == FarmTypeManager` and files named `*_QuickSave_SaveData.save` under the mod's `data/` folder (depth <= 3). Unexpected layouts are not captured.
- Load staging cleans only exact namespaced temp folders (`QuickSaveAndroidLoadTemp`, legacy `__QuickSaveAndroid_LoadTemp__`) under the saves root.

## Environment limits
- No Android SMAPI/game runtime available in this Termux build environment for in-game validation.
- Offline tests cover store/transaction/FTM sidecar logic only (30 tests), not Android runtime behavior.
