# Transaction, Verification and Recovery Design

Implementation: `src/Core/SlotStore.cs`, `src/Core/Generation.cs`, `src/Core/KeyValueFile.cs`, `src/Core/FileOps.cs`, `src/Core/XmlRootProbe.cs`, `src/Core/FtmSidecarStore.cs`.
Offline coverage: 30 tests in `tests/QuickSave.Tests/Program.cs`, all PASS on 2026-12-19 (`reports/OFFLINE_TEST_RESULTS.md`). Android device runtime: NOT TESTED.

## 1. Storage layout

All QuickSave data lives under `<game saves folder>/QuickSaveAndroid/`. Vanilla `Saves/<slot>/` folders are never read, written, renamed or deleted by any code path in this mod.

```
QuickSaveAndroid/
  active/<slot>/                      committed generation (next quick load)
    <slot>_ManualQS                   save data XML, root <SaveGame>
    SaveGameInfo                      farmer XML, root <Farmer>
    QuickSave.meta                    key=value metadata + SHA-256/sizes
    READY                             seal marker, written last
    ftm/sidecars.kv                   FTM sidecar manifest (always present)
    ftm/files/<n>.bin                 FTM sidecar payload bytes (n = 0,1,2...)
  previous/<slot>/                    generation that was active before the last successful save
  staging/<slot>/                     in-progress generation; never loaded
  state/<slot>.journal                transaction journal (PREPARED or COMMITTING)
  trash/<label>/                      folders moved aside for deletion / rollback
  corrupt/<slot>-<ts>-<nonce>/        damaged active moved aside for inspection
  quarantine/
    ftm-load-<txid>-<ts>/ftm/<owner>/data/...   stale FTM sidecars moved aside on load
    journal-<ts>-<slot>/               unreadable journal files
  logs/QuickSave.log                  file log
```

`slot = SaveGame.FilterFileName(Game1.GetSaveGameName(false)) + "_" + Game1.uniqueIDForThisGame`, with fallbacks farm name, player name, `"QuickSave"`; validated `[A-Za-z0-9_-]{1,160}` (so a slot name can never be `.`/`..` or contain separators). `[slot]` is escaped as `%5B...%5D`? No — the literal folder/file name is **not** bracketed; the notation `<slot>` is a placeholder, e.g. `active/Farm_1234567890/Farm_1234567890_ManualQS`.

All paths derived from journal/manifest values are checked with `FileOps.ResolveUnder` (must remain under the store root) and relative path validation; journals must name the expected `staging/<slot>`, `active/<slot>`, `previous/<slot>`, `trash/...`, `corrupt/...` locations. Symbolic links are not followed when reading files from the store (`FileOps` checks reparse points); symlinked sidecar files are skipped during capture.

## 2. File formats

### 2.1 Key-value text (`KeyValueFile`)

- UTF-8 without BOM, strict decoding (invalid UTF-8 rejected).
- One `key=value` per line, terminated by `\n`; a trailing `\r` is stripped.
- Keys: ASCII letters, digits, `.`, `_`, `-` (case-sensitive, must be non-empty). Duplicate keys rejected.
- Values: `Uri.EscapeDataString(value)`, so newlines, `=`, `%`, non-ASCII, spaces and path separators survive round-trips.
- Writes go through `FileOps.WriteAllBytesDurable`: write to a same-directory temp file, `Flush(flushToDisk: true)`, atomic `File.Move(temp, target, overwrite: true)`.

### 2.2 Generation files (`GenerationFiles` / `GenerationVerifier`)

`QuickSave.meta` keys: `format=1`, `kind=generation`, `slot`, `nonce` (GUID N), `txId`, `createdUtc`, `saveName`, `farmName`, `playerName`, `day`, `season`, `year`, `gameVersion`, `gameVersionLabel`, `uniqueId`, `dataFile=<slot>_ManualQS`, `dataSize`, `dataSha256`, `dataRoot=SaveGame`, `dataElements`, `infoFile=SaveGameInfo`, `infoSize`, `infoSha256`, `infoRoot=Farmer`, `infoElements`, `ftmCount`, `ftmManifestSha256`.

`READY` keys: `ready=1`, `format=1`, `slot`, `nonce`, `txId`, `metaSha256` (SHA-256 of the exact meta file bytes), `dataSha256`, `dataSize`, `infoSha256`, `infoSize`, `ftmManifestSha256`, `ftmCount`. `READY` is always written last in staging and carries the seal.

`ftm/sidecars.kv` keys: `format=1`, `kind=ftm-sidecars`, `count=<n>`, and for each entry `e<i>.owner`, `e<i>.fileName`, `e<i>.stored` (`ftm/files/<i>.bin`), `e<i>.size`, `e<i>.sha256`. `count` is capped at 512; owner must be `.` or a safe relative path that stays under the Mods root; file name must match `[A-Za-z0-9._-]+_QuickSave_SaveData.save` without separators; stored path must be exactly `ftm/files/<i>.bin`.

### 2.3 Verification (`GenerationVerifier.Verify(dir, slot)`)

Read-only. Returns `Code = "ok"` or one of the failure codes, in this order:

| Code | Condition (first failure returned) |
|---|---|
| `missing` | generation folder does not exist (`Exists=false`) |
| `incomplete` | `READY` or `QuickSave.meta` missing; or data/`SaveGameInfo` missing; or `ftm/sidecars.kv` missing |
| `meta-corrupt` | metadata unreadable/not UTF-8/bad KV; `ready != 1`; format/kind mismatch; `READY.metaSha256 != SHA-256(meta bytes)`; `meta.slot` or `READY.slot` != expected slot; nonce empty or `meta.nonce != READY.nonce`; unexpected `dataFile` (must equal `<slot>_ManualQS`) or `infoFile` |
| `slot-mismatch` | generation metadata names another slot |
| `hash-mismatch` | data or info size/SHA-256 differs from either `meta` or `READY` |
| `io-error` | file read failed while hashing |
| `ftm-invalid` | manifest unreadable/unsafe; manifest SHA mismatch vs meta/READY; `ftmCount` mismatch vs manifest/meta/READY; stored payload missing/size mismatch/SHA-256 mismatch/unsafe stored path |
| `xml-invalid` | data XML not well-formed / root != `SaveGame`, or info XML not well-formed / root != `Farmer` |

XML probing (`XmlRootProbe.ProbeFile`) uses `XmlReader` with DTD prohibited, `IgnoreWhitespace`, checks a single root element, no trailing non-whitespace content, and counts elements; it does not load the DOM. `GenerationFiles.Build` refuses to build a generation whose probes are not Ok with roots `SaveGame` / `Farmer`.

## 3. Commit protocol (`SlotStore.Commit`)

Inputs: slot, `GenerationBuild` (verified XML bytes, meta bytes, READY bytes, FTM payloads + manifest), `txId`, `nonce`, diagnostics flag. Result: `Ok`, `Action` (`none` / `rotate` / `discard` / `failed-before-commit` / `rolled-back` / `pending-recovery` / `failed`), `Final`, `Committed`.

1. Validate slot, non-empty nonce/txId. `EnsureLayout()` creates the store folders.
2. `RecoverSlot(slot)` — any unfinished transaction is recovered first; if recovery does not finish, the commit is refused.
3. Remove an orphan `staging/<slot>` through trash (`DiscardDirectory`).
4. Write journal `state/<slot>.journal` with `phase=PREPARED` (paths `stagingDir`, `activeDir`, `previousDir` relative to store root).
5. Create `staging/<slot>` and write all files durably, **READY last**.
6. Verify the staged folder with `GenerationVerifier.Verify` (must be `ok` and nonce must match).
7. Inspect current `active`:
   - `active` missing → `action = none`, `oldValid = 0`.
   - `active` valid → `action = rotate`, `oldValid = 1`; if `previous` exists, `stashPrev = 1` with `trashPrevDir = trash/<nonce>-prev-...`.
   - `active` exists but invalid → `action = discard`, `oldValid = 0`, `corruptDir = corrupt/<slot>-<ts>-<nonce>` (the damaged active is moved aside for inspection, never silently deleted).
8. Atomically rewrite the journal as `phase=COMMITTING` with the plan (`action`, `oldValid`, `oldNonce`, `stashPrev`, `trashPrevDir`, `corruptDir`, `newDataSha256`, `newInfoSha256`, `newFtmManifestSha256`). This write is the commit decision point.
9. If staging or the commit-plan write fails before the COMMITTING journal exists: `CleanupPrepared` removes staging via trash and deletes the PREPARED journal; return `failed-before-commit` (no active/previous changes).
10. Roll forward (`RollForward`):
    - If `active` already verifies as the new generation (nonce + data SHA) → `FinishCommitted` (delete journal, delete referenced trash, cleanup unreferenced trash), return OK. Makes roll-forward idempotent.
    - Otherwise staged folder must verify as the new generation.
    - `rotate`: if `stashPrev` and `previous` exists and `trashPrevDir` does not exist yet → move `previous` to `trashPrevDir`; then if `active` exists, require `previous` absent and move `active` → `previous`.
    - `discard`: if `active` exists → move `active` to `corruptDir`.
    - `none`: require `active` absent.
    - Require `active` absent and `staging` present; move `staging` → `active` (atomic directory rename on the same filesystem).
    - Verify the new `active` (must be ok, nonce and data SHA match).
    - `FinishCommitted`: delete the journal (this seals the commit), delete `trashPrevDir` if present, delete unreferenced trash.
11. If `RollForward` throws after the COMMITTING journal was written → `Rollback`:
    - If `active` already is the verified new generation → finish as committed.
    - Remove `staging` via trash.
    - `rotate`: if `active` exists but is invalid → move to corrupt; if `active` missing and `previous` verifies valid → move `previous` → `active`; if `trashPrevDir` exists and `previous` missing → move `trashPrevDir` → `previous`.
    - `discard`/`none`: if `active` exists and is invalid → move to corrupt. (`previous` is untouched.)
    - If `oldValid` was true → final `active` must verify ok, else rollback reports failure. If `oldValid` was false → final `active` must not exist; if a valid active exists the rollback reports failure (conservative).
    - Delete journal on success → return `rolled-back`.
    - If rollback fails → return `pending-recovery`; the COMMITTING journal stays and the next `RecoverSlot` / startup `RecoverAll` retries.
12. Post-commit: verify `active` again and return `Ok`, `Action`, `Final`, `Committed=true`; if the final verification unexpectedly fails, `Committed=true` and `Ok=false` with `Final` populated.

Crash safety argument: every state change of `active`/`previous` happens after the COMMITTING journal is durable and is a same-filesystem directory rename; `READY` + `QuickSave.meta` + `GenerationVerifier` let every recovery step decide deterministically whether the new generation is fully in place (finish) or not (restore the previous state). A crash at any point leaves a state recoverable by `RollForward` or `Rollback`; the only non-idempotent-looking moves are ordered so that their completion can be inferred from directory existence (documented in code comments).

## 4. Recovery (`RecoverSlot`, `RecoverAll`)

`RecoverOnStartup` (`GameLaunched`) calls `SlotStore.RecoverAll`, which enumerates slots from `state/*.journal`, `staging/*`, `active/*`, `previous/*` (valid slot names only), calls `RecoverSlot` for each, then `CleanupUnreferencedTrash()`. `RecoverSlot` is also called at the start of every `Commit` and `SelectForLoad`.

| State found | Recovery action |
|---|---|
| Valid journal, `phase=PREPARED` | Roll back the uncommitted transaction: staging (must be exactly `staging/<slot>`) is moved to trash and deleted; delete journal; remove orphan staging. Active/previous untouched. |
| Valid journal, `phase=COMMITTING` | Try `RollForward` (see §3 step 10). If it throws, try `Rollback`. If rollback succeeds, journal deleted and slot is at the old state. If rollback also fails, `RecoveryResult.Ok=false` (journal kept for a later retry; commit refused; load selection still reports the best available generation). |
| Journal unreadable / invalid / unknown phase | `RecoverUnreadableJournal`: journal file is moved to `quarantine/journal-<ts>-<slot>/<slot>.journal` (never deleted); staging is discarded; if `active` is invalid it is moved to `corrupt/`; if `active` is then missing and `previous` verifies valid it is promoted to `active`; unreferenced trash cleaned. |
| No journal, `staging/<slot>` exists | Orphan staging moved to trash and deleted (never loaded, never promoted). |
| No journal, no staging | Clean. |

`CleanupUnreferencedTrash` deletes only `trash/*` directories not named by any readable journal's `trashPrevDir`; if any journal is unreadable it returns without deleting anything. `quarantine/`, `corrupt/`, `active/`, `previous/` contents are never deleted by cleanup.

## 5. Load selection (`SlotStore.SelectForLoad`)

Runs `RecoverSlot` (logging an error if incomplete), then verifies `active`; returns `Kind=active` if ok. Else verifies `previous`; returns `Kind=previous` if ok. Else if neither folder exists → `nosave`; otherwise → `corrupt` with both failure codes/details. Selection does not move, repair or delete generation folders. `SaveService` loads the `DataPath` (`<generationDir>/<slot>_ManualQS`) of the selected generation; if `previous` was selected, the damaged `active` folder stays in place for inspection.

## 6. FTM sidecar transaction (`FtmSidecarStore`)

See `docs/FTM_SIDECAR_DESIGN.md` for discovery/capture details.

`PrepareRestore(generationDir, modsRoot, quarantineDir, diagnostics)`:

1. If no `ftm/sidecars.kv` exists in the generation, returns an empty transaction. Otherwise parses the manifest (unsafe entries throw).
2. `VerifyStoredPayloads`: every stored payload must exist under `ftm/files/<i>.bin`, match its recorded size/SHA-256, and have the expected stored-relative path — all checked **before any live file is touched**.
3. For each entry: resolve owner under Mods root (`FileOps.ResolveUnder`); if the owner folder no longer exists, skip with a warning (counted in `Skipped`). Create `<owner>/data` if needed; verify target stays inside `data/`.
4. Apply: read any existing target bytes as `Previous`; write the snapshot bytes durably (`WriteAllBytesDurable`); record `(target, previous)` in the transaction. On any exception the transaction rolls back and rethrows.
5. Quarantine stale sidecars: for each affected owner `data/` folder, every live `*_QuickSave_SaveData.save` file that is not one of the restored targets (and has a safe name) is **moved** (never deleted) to `<quarantineDir>/ftm/<owner-or-_root>/data/<name>` (unique suffix if needed) and recorded in the transaction.
6. Returns `FtmRestoreTransaction` with `RestoredCount`, `Quarantined`, `Skipped`, and `Rollback()`.

On load failure, `SaveService.FailActiveLoad` calls `tx.Rollback()` which restores previous bytes (or deletes files that did not exist before) in reverse order and moves quarantined files back to their original locations, logging any failure. On success, the restored sidecars stay in place for FTM to read at `DayStarted`; `Load` clears the transaction reference.

## 7. What is and is not proven

Proven offline (see `reports/OFFLINE_TEST_RESULTS.md`): every commit/recovery branch listed above is exercised with a real filesystem under the app's temp directory using the exact shipped `SlotStore`/`Generation`/`FtmSidecarStore` sources; first commit, rotation, discard-to-corrupt, roll-forward from each intermediate state, rollback from each intermediate state, prepared/orphan/unreadable journal recovery, load selection, FTM discovery/capture/restore/rollback/quarantine/tamper refusal/manifest validation, and startup multi-slot recovery all PASS.

Not proven (NOT TESTED): behavior on the Android device filesystem (rename semantics, fsync guarantees, app kill during commit, low storage / permission errors), behavior when the game process is killed mid-`SaveGame.Load`, and whether FTM's actual files match the discovered suffix pattern. See `docs/ANDROID_RUNTIME_TEST_PROTOCOL.md` T5/T6/T10/T12–T17.
