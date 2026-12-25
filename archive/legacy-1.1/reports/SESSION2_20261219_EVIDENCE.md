# Session 2 evidence (2026-12-19, continuation)

## Scope
- Read mandatory state: `.state/PROJECT_STATUS.md`, both existing handoffs, docs, logs.
- Read source materials (read-only): `Quicksave Known Errors And Fix Guide Ru.txt` (sections 1-7 inspected), `Quicksave Android Test Instruction.txt`, `QUICKSAVE_1.6.4_AGENT_START_HERE.md` (header), zip listing of `QuickSave-26194-1-5-0-1780295038.zip`.
- Decompiled `StardewValley.SaveGame` from `lib/StardewValley.dll` (Android 1.6.15.24156 reference) with `ilspycmd` for evidence.

## Evidence checks

### SaveGame field mapping (Android 1.6.15.24156)
- Decompiled `SaveGame.getSaveEnumerator()` includes: `weddingsToday`, `globalInventories`, `tutorialData/showTutorials/shopLocationsVisited`, `farmerFriendships`, `allowChatCheats/hasDedicatedHost`, etc., matching `src/Core/SnapshotBuilder.cs`.
- `SaveGame` contains `obsolete_mailbox` (`[XmlArray("mailbox")]`), `obsolete_stats` (`[XmlElement("stats")]`), `countdownToWedding`, `junimoChest` as fields; vanilla save enumerator does NOT set them. Load path reads them as legacy/migration fallback. The old 1.6.x audit item about missing mailbox/countdownToWedding/stats/junimoChest is **not applicable** to this 1.6.15 save enumerator mapping. Evidence: decompiled SaveGame lines around 1639/1991/2030/2052/2054/2128.
- SnapshotBuilder intentionally does not call `location.cleanupBeforeSave()` and does not unapply trinket effects (documented tradeoff; avoids mutating live world during manual quicksave). Risk remains: not identical to vanilla end-of-day save side effects.

### FTM / MummyFTM risk handling (static)
- `SaveService` raises `SavingEvent` before snapshot so FTM can write sidecar and remove tracked objects; extracts FTM objects from `location.objects` before serialization; runs fail-closed `TypeAudit`; captures FTM sidecars into generation; restores extracted objects; raises `SavedEvent`; then commits transaction. This matches the guide's direction (no MummyFTM type replacement/deletion).
- `FtmSidecarStore` captures only `*_QuickSave_SaveData.save` files for detected FTM owners, stores them inside generation (`ftm/`), restores them before load, quarantines stale/missing sidecars, and rolls back on load failure. This addresses generation-binding risk on the QuickSave side (static/code evidence only; no Android runtime proof).

### Code changes made (minimal)
- `src/Core/SaveService.cs`: block quick load during `Game1.eventUp` (same as save) to avoid loading during events/cutscenes.
- `src/Core/SaveService.cs`: harden stuck-busy recovery to roll back stuck active-load FTM sidecars and raise `LoadedEvent` best-effort before clearing stuck state.

## Build/test evidence
- `logs/build_20261219_session2.log` — `dotnet build -c Release -v minimal` PASS, 0 warnings, 0 errors.
- `logs/tests_20261219_session2.log` — offline logic tests PASS, 30/30.

## Not tested (blocked)
- Android runtime save/load, SMAPI button flow, real FTM 1.26.1 sidecar lifecycle, corruption/interruption on device, SVE/FTM compatibility in-game.
