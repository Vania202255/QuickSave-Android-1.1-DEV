# Known Limitations (QuickSave Android 1.4.1-test.1)

Status: source/build work in branch `quicksave-1.4.1-runtime-state-fix`; Android runtime validation still pending. PROJECT_COMPLETE: NO.

## Runtime-unproven (blocking full completion)
- No real Android in-game save/load test performed (manual save/load, slot isolation, corruption/interruption recovery on device).
- Name-based staged load (`QuickSaveAndroidLoadTemp`), early original-save-name restore at `LoadStageChanged:Preloaded`, and SMAPI `Constants.CurrentSavePath` recovery before SVE `SaveLoaded` are source/build-verified but not runtime-tested on device.
- Saves-root identity is logged at startup (`Game1.savesPath` vs `Program.GetSavesFolder()`). Code now prefers `Program.GetSavesFolder()` for load-staging compatibility (session 15), but this is still not runtime-confirmed on device; verify the "same=" log line and that staged load is found by `SaveGame.Load`.
- FTM 1.26.1 sidecar capture/restore runtime lifecycle (A/B generations, interrupted B then load A) not tested on device.
- SMAPI Android QuickSave button reflection entrypoint (`QuickSave.Lib.Main.TrySave/TryLoad`) not runtime-tested on device.
- SVE `ItemMigrator` null-path cause is explained by the temporary save name and SMAPI `CurrentSavePath` lookup; the 1.4.1 early-restore mitigation is not yet proven on device.
- Dynamic mine / Skull Cavern / volcano level serialization and reattachment are implemented and compile against the exact 1.6.15.3 Android references, but the actual map/object/monster state round-trip is not yet runtime-proven.

## Intentional safety tradeoffs
- SaveGraph type audit is fail-closed for unknown external/runtime types in polymorphic slots; it is defensive but not proven complete for every 1.6.15/modded graph.
- SnapshotBuilder skips `GameLocation.cleanupBeforeSave()` and trinket unapply to avoid mutating the live world during manual save; runtime side effects are unproven.
- FTM sidecar discovery/capture is limited to manifests declaring `UniqueID == FarmTypeManager` and the exact current-farm + unique-ID filename `<saveName>_<uniqueID>_QuickSave_SaveData.save` under the owner's `data/` folder. Temporary staging-name sidecars and unexpected layouts are not captured. On restore, legacy temporary entries are verified but ignored; only the exact saved-farm sidecar is restored, and other live sidecars are quarantined.
- Load staging cleans only exact namespaced temp folders (`QuickSaveAndroidLoadTemp`, legacy `__QuickSaveAndroid_LoadTemp__`) under the saves root.

## Environment limits
- No Android SMAPI/game runtime available in this Termux build environment for in-game validation.
- Offline tests cover storage/transaction/FTM sidecar filtering and generation metadata; they do not run Stardew Valley or prove Android runtime behavior.
