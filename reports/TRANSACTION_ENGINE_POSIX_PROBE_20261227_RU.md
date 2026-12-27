# Transaction Engine — Android POSIX backend and process-restart validation (2026-12-27)

**Repository:** `Vania202255/QuickSave-Android-1.1-DEV`  
**Branch:** `feat/dungeon-entity-stable-identity`  
**Exact code/test checkpoint:** `bfa33b3361eec1435bf9da71384d2ed51a02de65`  
**Documentation update:** follows the verified code/test checkpoint.

## Implemented

- `modules/TransactionEngine/AndroidPrivateTransactionStore.cs` implements the physical `ITransactionStore` backend.
- `modules/TransactionEngine/PosixStorageCapabilityProbe.cs` performs a non-destructive runtime capability probe.
- `modules/TransactionEngine/README.md` documents the storage layout, manifest format, capability gates and acceptance boundary.
- `tests/TransactionEngine.Posix.Tests` exercises the physical backend, simulated restart boundaries and actual OS process termination.
- `.github/workflows/transaction-engine-posix-tests.yml` runs the physical POSIX suite independently.

## Storage guarantees

- Open the app-private root and resolve slot, generation, quarantine, journal and payload paths relative to directory descriptors.
- Traverse each directory component with `openat(O_DIRECTORY | O_NOFOLLOW)`; open payload files with `openat(O_NOFOLLOW)`.
- Use `renameat2(RENAME_NOREPLACE)` for same-volume generation and quarantine moves; destination overwrite is forbidden.
- Flush file contents with `FileStream.Flush(true)`; flush directory metadata with `fsync(directoryFd)`.
- Use `flock(LOCK_EX | LOCK_NB)` for independent per-slot writer exclusion.
- Store an exact payload SHA-256 inventory and canonical manifest SHA-256; write `READY` last.
- Write journal updates to a unique temporary file, flush, atomically replace `journal.json`, then fsync the slot directory.
- Detect and quarantine orphan `.journal-*.tmp` files; ambiguous journal evidence blocks further writers.
- Quarantine damaged generations without modifying their contents.
- Make retired cleanup restart-safe: keep manifest/seal until payload deletion is complete, durably unlink READY before manifest, and recognize an empty retired directory left by interruption.

The backend fails closed if any required capability is unavailable. Descriptor enumeration currently targets the 64-bit Linux/Bionic ABI.

## Exact-commit CI evidence

All listed runs are successful:

- POSIX physical-store and process-kill suite on exact checkpoint `bfa33b3361eec1435bf9da71384d2ed51a02de65`: [run 52120200677](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52120200677) — **SUCCESS**.
  - Probe output: `AtomicSameVolumeMoves=True`, `DurableFileWrites=True`, `DurableDirectoryMetadata=True`, `ExclusiveWriterLock=True`, `NoFollowPathResolution=True`.
  - Physical first commit, rotation, lock contention, payload tamper detection, quarantine and reopen persistence: **PASS**.
  - Restart/reopen fault-injection matrix: **15/15** durable store-mutation boundaries recovered.
  - Actual child-process termination matrix (`Environment.FailFast` after the durable store method returns): **15/15** boundaries recovered after opening a new store and replaying recovery.
  - Partial retired deletion, empty retired directory cleanup and orphan journal-temp quarantine: **PASS**.
- Existing isolated orchestration suite: [run 52119649975](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52119649975) — **SUCCESS**, 15/15.
- Main repository build/test workflow on exact checkpoint `bfa33b3361eec1435bf9da71384d2ed51a02de65`: [run 52120200711](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52120200711) — **SUCCESS**.

## Remaining Android acceptance boundary

The physical backend and process-kill suite ran on GitHub-hosted 64-bit Linux. They do not prove Android Bionic symbol availability on the user's device, Android private-storage permission behavior, filesystem power-loss ordering, or SMAPI lifecycle behavior.

Still required before production integration:
1. Run the capability probe and physical store on Android 16 private app storage; verify all five capabilities report true on the target device.
2. Run forced process-kill and device-restart/power-loss tests on Android at each durable mutation boundary.
3. Verify the target SMAPI Android app's real private-storage path, permissions and lifecycle.
4. Complete Android R1–R12 from `docs/ANDROID_RUNTIME_TEST_CHECKLIST.md`.

**Status:** autonomous Transaction Engine, physical POSIX backend, Linux restart recovery and Linux OS process-kill recovery are implemented and CI-tested. Android device acceptance remains **BLOCKED**; this is not production-ready and must not yet be integrated with other kernels.

No integration with QuickSaveCore, SaveService, ModEntry, other kernels or game lifecycle was performed. Vanilla save paths, `saveWholeBackup` and `emergencyBackup` were not changed. No main/protected branch, PR, tag or release was changed or created.
