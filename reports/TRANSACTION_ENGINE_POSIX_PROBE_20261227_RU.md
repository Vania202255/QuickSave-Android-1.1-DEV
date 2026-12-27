# Transaction Engine — Android POSIX backend and restart validation (2026-12-27)

**Repository:** `Vania202255/QuickSave-Android-1.1-DEV`  
**Branch:** `feat/dungeon-entity-stable-identity`  
**Current code/test checkpoint before this report:** `290521002e4a9656c7f6f15e19969f2b332ffe72`  
**Report/docs commit:** `6211bbc5f5c7dcda6bfa34b362f5a22fee81b4b5`

## Implemented

- `modules/TransactionEngine/AndroidPrivateTransactionStore.cs` implements the physical `ITransactionStore` backend.
- `modules/TransactionEngine/PosixStorageCapabilityProbe.cs` performs a non-destructive runtime probe.
- `modules/TransactionEngine/README.md` documents storage layout, manifest format, capability gates and acceptance limits.
- `tests/TransactionEngine.Posix.Tests` exercises the physical backend.
- `.github/workflows/transaction-engine-posix-tests.yml` runs the physical POSIX suite independently.

## Storage guarantees and implementation

- Open the private storage root and resolve slot, generation, quarantine, journal and payload paths relative to directory descriptors.
- Traverse every directory component with `openat(O_DIRECTORY | O_NOFOLLOW)`; open payload files with `openat(O_NOFOLLOW)`.
- Use `renameat2(RENAME_NOREPLACE)` for same-volume generation/quarantine moves; no destination overwrite.
- Flush payload and journal file contents with `FileStream.Flush(true)`; flush parent directory metadata with `fsync(directoryFd)`.
- Use `flock(LOCK_EX | LOCK_NB)` for independent per-slot writer exclusion.
- Store payload SHA-256 inventory in `manifest.json`; require a canonical manifest hash and write `READY` last.
- Write journal updates to a unique temp file, flush, atomically replace `journal.json`, then fsync the slot directory.
- Detect and quarantine orphan `.journal-*.tmp` files; keep writes blocked when journal evidence is ambiguous.
- Quarantine damaged generations without modifying their contents.
- Make retired cleanup restart-safe: preserve manifest and seal until payload removal is complete; durably unlink READY before manifest; recognize and remove an empty retired directory left by interruption.

The backend fails closed if any required capability is unavailable. Directory enumeration currently targets the 64-bit Linux/Bionic ABI.

## CI evidence

All listed runs are successful:

- POSIX physical-store suite on exact code/test checkpoint `290521002e4a9656c7f6f15e19969f2b332ffe72`: [run 52119713606](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52119713606) — **SUCCESS**.
  - Probe output: `AtomicSameVolumeMoves=True`, `DurableFileWrites=True`, `DurableDirectoryMetadata=True`, `ExclusiveWriterLock=True`, `NoFollowPathResolution=True`.
  - Physical first commit, rotation, lock contention, payload tamper detection, quarantine and reopen persistence: **PASS**.
  - Restart/recovery matrix: **15/15** durable store-mutation boundaries recovered.
  - Partial retired deletion, empty retired directory recovery and orphan journal-temp quarantine: **PASS**.
- Existing isolated orchestration suite: [run 52119649975](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52119649975) — **SUCCESS**, 15/15.
- Main repository build/test workflow on the same code/test checkpoint: [run 52119713554](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52119713554) — **SUCCESS**.

## Remaining acceptance boundary

The POSIX suite ran on GitHub-hosted Linux, not on an Android device. Restart tests inject interruption after durable store method boundaries and reopen the store; they are not forced OS process-kill or power-loss tests.

Still required before production integration:
1. Run the capability probe and physical store on Android 16 private app storage; verify all five capabilities report true on the target device.
2. Run actual process-kill and device-restart/power-loss tests at each durable mutation boundary.
3. Verify behavior under the target SMAPI Android app's real storage permissions and lifecycle.
4. Complete the Android R1–R12 acceptance checklist.

**Status:** autonomous Transaction Engine plus physical POSIX backend and Linux restart validation are implemented and CI-tested. Android device acceptance remains **BLOCKED**; do not call this production-ready or integrate it with other kernels yet.

No integration with QuickSaveCore, SaveService, ModEntry, other kernels or game lifecycle was performed. Vanilla save paths, `saveWholeBackup` and `emergencyBackup` were not changed. No main/protected branch, PR, tag or release was changed or created.
