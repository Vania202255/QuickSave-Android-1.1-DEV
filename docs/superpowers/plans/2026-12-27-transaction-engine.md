# Transaction Engine implementation plan

**Status:** autonomous orchestration core implemented and isolated CI passed. Physical Android storage adapter and Android acceptance are deferred.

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
- [ ] Implement physical ITransactionStore adapter with Android-compatible durable directory sync.
- [ ] Run filesystem fault-injection tests on real Linux storage.
- [ ] Execute Android R1 storage durability and same-volume move tests on a disposable save/device.
- [ ] Integrate only during the final integration phase after all kernels are complete.
