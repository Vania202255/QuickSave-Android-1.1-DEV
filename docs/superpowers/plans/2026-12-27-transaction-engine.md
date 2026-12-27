# Transaction Engine implementation plan

**Status:** autonomous orchestration core and physical POSIX backend implemented; Linux physical/restart/process-kill CI passed. Android device acceptance remains deferred.

## Task 1 — Contracts and storage boundary
- [x] Create standalone .NET 9 project with no references to other QuickSave modules.
- [x] Define active/previous/staging/retired areas and journal phases.
- [x] Define capability-gated ITransactionStore contract.
- [x] Require durable file writes, directory metadata sync, atomic same-volume moves, exclusive lock and no-follow paths.
- [x] Treat null evidence as definitely absent; existing damaged/unreadable areas must return opaque invalid evidence or fail inspection.

## Task 2 — Commit, rollback and recovery
- [x] PREPARING journal and sealed staging verification.
- [x] Ordered mutation intents/completions with monotonic journal revision.
- [x] Idempotent move/quarantine/restore operations.
- [x] Two loadable committed locations: active and previous.
- [x] Retire previous only during rotation; remove retired only after COMMITTED verification.
- [x] Rollback restores exact original active/previous identities, including invalid originals.
- [x] Unreadable journal quarantine and writer lockout.
- [x] Recovery resumes or rolls back without guessing or promoting orphan staging.

## Task 3 — Fault-injection tests
- [x] First commit and generation rotation.
- [x] Damaged active/previous quarantine.
- [x] PREPARING cleanup, orphan staging, unreadable journal.
- [x] Commit failure and exact rollback.
- [x] Idempotent recovery.
- [x] Crash injection at each durable mutation boundary.
- [x] Weak capability rejection, lock contention, path traversal and duplicate generation identity.
- [x] 15/15 tests in isolated CI run 52112133423.

## Task 4 — Review and documentation
- [x] Review existing src/Core/SlotStore and historical transaction tests without copying or modifying them.
- [x] Research AndroidX AtomicFile's sync/rename and no-lock guarantees with Firecrawl.
- [x] Cross-check .NET Flush(true) documentation with Context7; version caveat recorded.
- [x] Record Stage 7 status, limitations, evidence and next steps.
- [x] Implement descriptor-relative physical `AndroidPrivateTransactionStore` with `openat(O_NOFOLLOW)`, `renameat2(RENAME_NOREPLACE)`, file/directory fsync and per-slot flock.
- [x] Run physical filesystem tests on 64-bit Linux: commit, rotation, lock contention, tamper/quarantine, reopen and all five capability probes.
- [x] Run restart/reopen fault-injection matrix at all 15 durable store-mutation boundaries.
- [x] Run actual child-process termination matrix at all 15 durable store-mutation boundaries; recover after opening a new store instance.
- [x] Verify partial retired cleanup, empty retired-directory recovery and orphan journal-temp quarantine.
- [ ] Execute Android 16 R1 private-storage durability and same-volume move tests on a disposable device/save; run Android process-kill/power-loss tests and complete R1-R12.
- [ ] Integrate only during the final integration phase after all kernels are complete.
