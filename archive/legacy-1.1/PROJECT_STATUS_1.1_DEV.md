# PROJECT STATUS — QuickSave Android 1.1 DEV

PROJECT_COMPLETE: NO
REFERENCE_DLLS: PASS (9/9)
REFERENCE_SHA256: PASS (9/9)
LOCAL_DOTNET_BUILD: BLOCKED (SDK absent; container DNS unavailable)
REMOTE_CI: PREPARED_NOT_STARTED (private GitHub repository required)
C_SHARP_COMPILE: NOT RUN
OFFLINE_TESTS: NOT RUN
ANDROID_RUNTIME_STATUS: NOT TESTED
PACKAGE_STATUS: SOURCE_ONLY / NOT_INSTALLABLE

## Base
- Source: latest available QuickSave Android 1.0 source/technical archive (session 25 baseline).
- Working copy: QuickSave_Android_1.1_DEV.
- Existing QuickSave Android 1.0 source/archive and `Saves/QuickSaveAndroid` data root remain unchanged.
- New storage root is `Saves/QuickSaveAndroid_1.1`; no automatic 1.0 generation migration is implemented.
- New generations use format 2 (1.0 verifier rejects them); 1.1 can read legacy format 1 as partial.
- Target device: Stardew Valley Android 1.6.15.3 Build 26177; SMAPI Android 4.3.2.5.
- Nine Android reference DLLs and their SHA-256 hashes are now present in `lib/` and verified.

## Implemented in this prototype
- RuntimeSnapshotState captures time, current location, player world coordinates, facing direction.
- Runtime metadata is included in signed QuickSave.meta.
- Load staging uses per-attempt GUID names and `.quicksave-owner`; unowned folders are never deleted.
- Offline tests use a private `Directory.CreateTempSubdirectory` per run, not a fixed Termux path.
- Restore is attempted first at specialized LoadStageChanged:Preloaded/Loaded, then again at SaveLoaded and after DayStarted handlers.
- Legacy v1.0 generations remain verifiable if manually copied into the 1.1 store; they are reported as partial because runtime state is absent. No automatic migration is implemented.
- New format-2 generations require runtime-state and FTM owner metadata; format-1 legacy remains readable.
- FTM scanner no longer stops at a misplaced root Mods manifest; owner count and relative owner paths are stored and checked against current owners/restored sidecars. Incomplete FTM state yields LOAD PARTIAL.
- GitHub Actions build workflow is prepared to compile and run offline tests on a hosted .NET 9 runner.

## Unresolved
- C# compilation and offline tests have not yet run on the current 1.1 source with the newly supplied references.
- FTM 1.26.1: actual sidecar capture/restore still needs Android confirmation.
- SVE ItemMigrator path1 null error: external SVE/Android issue; compare ordinary save loading.
- NPC scheduling and other mod-specific state after time restoration require device testing.
- 5 PatoShield errors are not present in the pasted excerpt; raw error messages are still needed.

## Safety constraints
- Do not overwrite or delete the original QuickSave_Android_1.0 folder, release ZIPs, backups, or source materials.
- Do not install this source prototype; no compiled DLL exists.
- Do not claim completion until compilation, offline tests, and Android runtime tests pass.
