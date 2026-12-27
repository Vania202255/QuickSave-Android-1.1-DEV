# Transaction Engine — design specification

**Date:** 2026-12-27  
**Module:** `modules/TransactionEngine`  
**Contract schema:** 1  
**Status:** autonomous orchestration core and physical POSIX storage backend implemented; Linux restart/process-kill CI passed; Android device acceptance remains deferred.

## 1. Goal

Provide a standalone, fail-closed transaction orchestrator for snapshot generations. A committed slot has exactly two loadable positions: `active` and `previous`. Staging is never loadable. Temporary `retired` storage may hold the former previous generation only during rotation and is deleted only after the new active has been verified and the journal sealed. Quarantine preserves damaged or untrusted evidence and is never a load source.

## 2. Non-goals and isolation

- No project reference to QuickSaveCore, World Save, FTM, Dungeon, Entity, Integrity, Diagnostics, Stardew Valley, or SMAPI.
- No module registration, lifecycle hooks, ModEntry, SaveService, or changes to the existing SlotStore.
- No changes to vanilla save, `saveWholeBackup`, or `emergencyBackup`.
- The orchestration core depends only on `ITransactionStore`; the separate `AndroidPrivateTransactionStore` implements that boundary without adding references from the orchestrator to Stardew, SMAPI or other QuickSave modules.

## 3. Storage boundary

`ITransactionStore` is the only dependency. A conforming backend must prove all of:

1. Atomic same-volume generation directory moves with no overwrite.
2. Durable payload writes.
3. Durable parent-directory metadata after create/rename/delete.
4. Exclusive per-slot writer locking across concurrent writers.
5. No-follow path resolution and safe relative path enforcement.

If any capability is false, commit/recovery refuses to mutate. The physical backend opens the private root and resolves all slot/area/payload paths relative to directory descriptors; each component uses `openat(O_NOFOLLOW)`. Generation moves use `renameat2(RENAME_NOREPLACE)`; payload/journal files use `FileStream.Flush(true)`; parent metadata uses `fsync(directoryFd)`; writer exclusion uses `flock`. The runtime probe checks all five capabilities before use. `StageCandidate` writes all payloads and the generation seal last. `WriteJournalDurable` writes a temporary journal, flushes it, atomically replaces the journal and syncs the slot directory. `Inspect` returns non-null opaque evidence for every existing generation directory, even if invalid/unreadable; null means the directory is definitely absent. If presence/identity cannot be established, the backend throws and the engine blocks.

## 4. Journal model

Journal schema 1 records slot, transaction ID, candidate evidence, original active/previous evidence, ordered steps, completed-step count, pending-step index, and monotonic revision.

Phases:
- `Preparing`: original active/previous identities captured; staging may be incomplete.
- `Committing`: candidate is sealed and verified; ordered mutation plan is durable.
- `RollingBack`: exact original layout is being restored.
- `Committed`: candidate active and expected previous are verified; only retired cleanup and journal removal remain.

Each mutation uses write-ahead intent:
1. Persist pending step index.
2. Apply move/quarantine/restore operation.
3. Inspect and verify resulting area identity.
4. Persist completed step count and clear pending index.

A crash after the filesystem mutation but before journal completion is resolved by comparing source/destination/quarantine identities; replay is idempotent.

## 5. Commit protocol

1. Validate slot, transaction ID, candidate paths, payload inventory and SHA-256 syntax; clone caller data before use.
2. Require storage capabilities and acquire exclusive slot lock.
3. Recover an existing journal first. An unreadable or quarantined journal blocks all new writers.
4. Quarantine orphan staging/retired data without promoting it.
5. Persist PREPARING journal with initial active/previous evidence.
6. Write staging payloads, seal last, verify candidate identity/hash/validity; ensure active/previous did not change.
7. Persist COMMITTING plan.
8. If previous is invalid, quarantine it. If active is invalid, quarantine it. If active is valid and previous is valid, move previous to retired, then active to previous. Promote staging to active.
9. Verify active candidate and expected previous. Persist COMMITTED.
10. Delete retired only after verification and COMMITTED journal. Remove journal last.

## 6. Rollback and recovery

- PREPARING recovery quarantines staging and verifies active/previous are unchanged.
- COMMITTING recovery continues idempotently when candidate staging is valid; if forward progress is impossible before the new active is committed, it persists ROLLING_BACK.
- Rollback quarantines candidate data, restores original active/previous identities (including invalid originals that were quarantined during the failed attempt), verifies the exact original layout, then removes the journal.
- A rollback that cannot finish leaves the journal and all remaining evidence intact; further writes are blocked.
- COMMITTED recovery verifies the committed layout and finishes retired cleanup/journal removal. It never rolls back a sealed commit.
- Unreadable/invalid journal is preserved in quarantine; active and previous are not guessed, promoted, or modified. A quarantined journal blocks automatic writes pending review.
- Orphan staging is quarantined, never promoted.

## 7. Invariants

- Staging is never loadable.
- No commit before staged verification.
- No active/previous mutation before COMMITTING journal is durable.
- Every mutation is write-ahead journaled and idempotently recoverable.
- Successful rotation yields candidate in active and the former valid active in previous.
- A failed pre-publication transaction restores exact original active/previous evidence.
- Unknown identities, duplicate active/previous IDs, ambiguous layout, missing evidence, or weak storage guarantees fail closed.
- Quarantine is not a generation source; retired is temporary and not loadable.
- No operation touches vanilla save or existing backup paths.

## 8. Test evidence and deferred validation

The isolated in-memory backend injects process interruption after each durable mutation boundary. The final suite has 15 tests covering first commit, rotation, damaged active/previous, PREPARING recovery, unreadable journal quarantine, orphan staging, rollback, idempotent recovery, mutation crash matrix, capability gate, lock contention, path validation, duplicate generation IDs, and restoration of invalid original evidence.

- Isolated CI: [run 52112133423](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52112133423), 15/15.
- Main CI: [run 52112133364](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52112133364), 169/169 offline; FTM 11/11; Dungeon policy 10/10; exact Game API probes and diff check passed.

Android storage adapter, scoped storage, parent directory fsync, same-volume directory rename, process death/power loss and R1-R12 remain BLOCKED. Linux CI is not Android acceptance.
