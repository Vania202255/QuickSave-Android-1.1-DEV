# Transaction Engine

Standalone transactional snapshot rotation for QuickSave Android. This module depends only on .NET 9 BCL contracts and POSIX libc on supported Android/Linux runtimes. It is not registered with QuickSaveCore or the game lifecycle.

## Components

- `TransactionEngine.cs`: transaction orchestration, journal replay, rollback and finalization.
- `TransactionContracts.cs`: immutable contracts and store capability gates.
- `AndroidPrivateTransactionStore.cs`: physical app-private storage backend.
- `PosixStorageCapabilityProbe.cs`: non-destructive runtime capability check.

## Android/Linux storage model

The backend opens the private storage root once and resolves slot, area, quarantine, payload and journal paths relative to open directory descriptors. Each path component is opened with `openat(..., O_NOFOLLOW)`; payload files are opened with `O_NOFOLLOW`. Directory moves use `renameat2(RENAME_NOREPLACE)` between already-open parent descriptors. File content is flushed with `FileStream.Flush(true)`; parent directory metadata is flushed with `fsync(directoryFd)`. Per-slot writer exclusion uses `flock(LOCK_EX | LOCK_NB)`.

At construction, the capability probe verifies:
1. same-filesystem no-replace directory rename;
2. file `fsync`;
3. directory `fsync`;
4. independent exclusive `flock`;
5. `openat(O_NOFOLLOW)` rejection of a symbolic link.

If any capability is missing, `Capabilities.IsSufficient` is false and the transaction engine must not mutate storage. Runtime probing is required because libc symbol availability and filesystem behavior vary by Android API level and filesystem.

## Generation format

A generation directory contains payload files, `manifest.json`, and a final `READY` seal. The manifest stores the generation identity, canonical manifest SHA-256, and SHA-256 for every payload file. The canonical manifest hash is calculated by `AndroidPrivateTransactionStore.ComputeManifestSha256(generationId, files)`. `READY` is written last and contains the generation ID and manifest hash. A generation is valid only if the seal, canonical manifest hash, exact payload inventory and every payload hash verify.

Committed loadable areas are only `active` and `previous`. `staging` is unpublished. `retired` is temporary cleanup state. `quarantine` is never loadable.

## Recovery details

- Journal updates are written to a unique temporary file, flushed, atomically renamed over `journal.json`, and followed by a parent-directory fsync.
- Orphan `.journal-*.tmp` files are treated as ambiguous journal evidence and quarantined; writers remain blocked after journal quarantine.
- Generation moves are atomic no-replace operations.
- Damaged generations are moved into quarantine without rewriting their contents.
- Retired cleanup preserves `manifest.json` and `READY` until all payload files have been removed. The seal is unlinked and directory-synced before the manifest; an empty retired directory left by interruption is recognized and removed during committed recovery.
- The store rejects symbolic links and unsafe relative paths at every descriptor-relative traversal boundary. Inspecting a missing slot is read-only and does not create a directory.

## Test coverage

`tests/TransactionEngine.Tests` covers the isolated orchestration state machine. `tests/TransactionEngine.Posix.Tests` exercises the physical store on 64-bit Linux: capability checks, lock contention, first commit, rotation, payload tamper detection, quarantine, reopen persistence, interruption after every durable store mutation boundary, partial retired cleanup, empty retired cleanup, orphan journal-temp quarantine, symlink-payload quarantine (including verification that an outside sentinel target is not read or modified), and FIFO-payload rejection/quarantine without blocking. Directory enumeration fails closed when libc reports an error instead of normal end-of-directory.

The POSIX test runner uses the 64-bit Linux/Bionic `dirent` layout for descriptor-based directory enumeration. A 64-bit Android runtime is required. The Linux suite performs both restart-by-reopen fault injection and actual child-process termination (`Environment.FailFast`) after each durable store mutation boundary; these process-kill checks are still not Android power-loss acceptance.

## Acceptance boundary

Linux CI validates the implementation against Linux libc/filesystem behavior; it does not prove Android device power-loss semantics. Before production integration, run the physical backend and crash/restart matrix on Android 16 private app storage, confirm the runtime capability probe is fully true, and complete the Android R1–R12 checklist. Until then the module remains standalone and not production-integrated.
