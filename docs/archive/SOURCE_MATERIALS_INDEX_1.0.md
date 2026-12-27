# SOURCE_MATERIALS_INDEX

Scope: `/storage/emulated/0/Download/mods 2.0` (READ-ONLY). No files modified.

## Inventory (verified 2026-12-19, session 6)

| File | Size (bytes) | Notes | Studied |
|---|---:|---|---|
| `OpenCode_Полный_справочник_и_инструкция.txt` | 32,454 | OpenCode reference/instruction (not QuickSave code). | NOT STUDIED (not needed for mod code) |
| `QUICKSAVE_1.6.4_AGENT_START_HERE.md` | 44,726 | Old 1.6.4-line start/handoff doc. Contains instructions to continue old 1.6.x/C5-C7 line — treated as historical reference only, NOT followed. | PARTIAL (first ~160 lines in earlier session; recognized as old-line instruction) |
| `QuickSave-26194-1-5-0-1780295038.zip` | 70,971 | Original QuickSave 1.5.0 mod package (reference only). Contents: `QuickSave/manifest.json` (625B), `QuickSave/i18n/default.json` (114B), `QuickSave/i18n/zh.json` (115B), `QuickSave/QuickSave.dll` (116,736B), `QuickSave/QuickSave.pdb` (42,216B). Total 5 files. | INSPECTED (zip listing only; no extraction; no binaries executed) |
| `QuickSave_PROJECT_BACKUP_20261219.zip` | 277,792,359 | Large historical backup/archive of old 1.6.x work. Top-level observed entries include `BACKUP_CONTENTS.txt`, `SHA256SUMS.txt`, `MOD_VERSION_1.6.3/*`, `MOD_VERSION_1.6.0/*`, `WORKING_SOURCE_1.6.3_API_AND_AUDITOR/*`, refs/build logs/source backups (`QuickSave_SOURCE_BACKUP_*.tar.gz`) and nested materials. Uncompressed total reported by zip listing: 304,658,530 bytes, 107 files. | PARTIAL (listing head/tail inspected; not fully extracted due to size/old-line nature) |
| `QuickSave_PROJECT_BACKUP_20261219.zip.sha256` | 104 | SHA256 for backup zip. Expected: `25f23bf7e6bd3a328d583d4c1e3f7661bbee5a539dd14e7e5b8268c671318177  QuickSave_PROJECT_BACKUP_20261219.zip`. | VERIFIED (sha256sum matched on 2026-12-19) |
| `Quicksave Android Test Instruction.txt` | 29,564 | Old-project test/handoff instruction; includes known states/risks and old-line process guidance. | PARTIAL (first ~120 lines reviewed this session + earlier partial reads) |
| `Quicksave Known Errors And Fix Guide Ru.txt` | 36,271 | Old-project known errors/risk guide (MummyFTM XmlSerializer, FTM sidecar generation binding, preflight gaps, etc.). Used as technical risk reference only. | PARTIAL (first ~120 lines reviewed this session + earlier partial reads) |

## Verification evidence (this session)
- `sha256sum /storage/emulated/0/Download/mods\ 2.0/QuickSave_PROJECT_BACKUP_20261219.zip` => `25f23bf7e6bd3a328d583d4c1e3f7661bbee5a539dd14e7e5b8268c671318177` (MATCHES `.sha256` file).
- `unzip -l` used for `QuickSave-26194-1-5-0-1780295038.zip` and top/bottom listing for `QuickSave_PROJECT_BACKUP_20261219.zip`.

## Workspace materials studied (cumulative, factual)
- Code: all files under `src/` (16 .cs files), `tests/QuickSave.Tests/Program.cs`, `manifest.json`, `QuickSave.csproj`, i18n JSONs.
- Docs: `docs/ARCHITECTURE.md`, `docs/TRANSACTION_AND_RECOVERY.md`, `docs/SAVE_GRAPH_FIELD_MATRIX.md`, `docs/SOURCE_OVERVIEW.txt`, `docs/SOURCE_MATERIALS_INDEX.md`.
- State/handoffs: `.state/PROJECT_STATUS.md`, all handoffs in `handoffs/` (latest reviewed: `HANDOFF_20261219_cycle3_agent4_session5.md`).
- Logs/reports reviewed: prior session logs; this session confirmed build/tests with `logs/build_20261219_session6.log` and `logs/tests_20261219_session6.log`.
- Reference decompilation evidence (prior sessions): ilspycmd against local `lib/StardewValley.dll` (1.6.15.24156 Android) for SaveGame/Farmer/GameLocation/SaveSerializer fields.

## Key facts extracted from old references (NOT treated as current truth)
- Old 1.6.x blocker: external MummyFTM (FTM 1.26.1) can break XmlSerializer when present in save graph.
- Old 1.6.x blocker/risk: FTM sidecar `_QuickSave_SaveData.save` not bound to manual-save generation.
- Old 1.6.x risk: incomplete preflight coverage for polymorphic save graph slots.
- Old 1.6.x API contract: UniqueID `DLX.QuickSave`, reflection entrypoints `QuickSave.Lib.Main.TrySave()/TryLoad()`, API events for FTM lifecycle.
- Current 1.0 project addresses these by different architecture: snapshot builder + fail-closed type audit + FTM object extraction/restore + Saving/Saved/Loading/Loaded events + per-generation FTM sidecar capture/restore + transactional slot store.

## Not studied / not verified
- Full contents of `QuickSave_PROJECT_BACKUP_20261219.zip` (not fully extracted; only checksum + partial listing).
- Full text of all old guides beyond partial sections.
- No Android runtime behavior (no device run, no SMAPI Android logcat/runtime evidence).
- No in-game FTM 1.26.1/SVE compatibility proof.
- No real interruption/corruption recovery proof on Android filesystem.
