# Transaction Engine — POSIX capability probe (2026-12-27)

**Branch:** `feat/dungeon-entity-stable-identity`  
**Exact source/test commit:** `934b253cda1ce92a1522cabca1a379bec8128820`  
**Module:** `modules/TransactionEngine`

## Added

- `PosixStorageCapabilityProbe`: a non-destructive runtime probe for:
  - same-filesystem directory rename with `renameat2(RENAME_NOREPLACE)`;
  - file `fsync`;
  - directory metadata `fsync`;
  - independent open-file-description `flock` exclusion;
  - `openat(O_NOFOLLOW)` rejection of a symbolic link.
- Independent smoke-test project: `tests/TransactionEngine.Posix.Tests`.
- Workflow: `.github/workflows/transaction-engine-posix-tests.yml`.

The probe creates a uniquely named temporary directory under the supplied private root, exercises the primitives, and removes its temporary data. It does not access Stardew Valley saves.

## CI evidence on the exact commit

- POSIX capability probe: [run 52118444699](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52118444699) — **SUCCESS**.
- Existing isolated Transaction Engine suite: [run 52118444756](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52118444756) — **SUCCESS**, 15/15.
- Main repository workflow: [run 52118444709](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52118444709) — running at report creation; do not infer its result.

The POSIX smoke test asserts that all five capability flags are true on the Linux CI filesystem. This is Linux evidence only.

## Remaining blockers — do not mark Stage 7 complete

This change is a capability probe, **not** an `ITransactionStore` implementation. It proves that required libc/kernel primitives can be called on the tested filesystem, but it does not yet route all transaction reads, writes, path resolution, journal operations, quarantine operations, and directory moves through a production Android backend.

Still required:
1. Implement the physical Android private-storage `ITransactionStore` using descriptor-relative no-follow path operations and durable journal/payload semantics.
2. Add real filesystem tests for first commit, rotation, damaged generations, quarantine, rollback and recovery.
3. Add process-termination tests at every durable mutation boundary against the physical backend.
4. Run the probe and the physical backend on Android 16 / the target SMAPI app-private storage.
5. Complete applicable Android R1–R12 acceptance checks. Linux CI is not Android acceptance.

No QuickSaveCore, SaveService, ModEntry, other kernel or game-lifecycle integration was performed. Vanilla save paths, `saveWholeBackup` and `emergencyBackup` were not changed. No main/protected branch, PR, tag or release was changed or created.
