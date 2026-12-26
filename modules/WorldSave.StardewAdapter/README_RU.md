# World Save — Stardew runtime adapter

Status: separate compile-tested adapter; not wired into QuickSave runtime.

## Responsibilities

- Capture the vanilla SaveGame and Farmer XML through Stardew Valley's SaveSerializer.
- Preserve the live player's saveTime/gameVersion/gameVersionLabel by restoring them in finally.
- Serialize ordinary Game1.locations and building interiors; exclude generated MineShaft and Volcano floor caches so Dungeon Engine can own exactly the current generated floor.
- Fail closed on untrusted runtime types found in known polymorphic slots, including FTM-owned objects.
- Expose a thin staged-name SaveGame.Load entrypoint and a runtime state reader for the host after normal SaveLoaded.

## Boundaries

- References only QuickSave.WorldSave and exact Stardew Valley 1.6.15.3 game assemblies.
- No SMAPI, QuickSaveCore, ModEntry, SaveService, FTM engine, Dungeon engine or Transaction engine dependency.
- No event subscription, scheduling, file staging, transaction, rollback, or mutation of vanilla save files.
- Caller must prepare a staged save folder and invoke StartVanillaLoad on the game thread. The normal async lifecycle remains host-owned.

## Known blockers

- Exact 1.6.15.3 IL probe compares the vanilla getSaveEnumerator state machine's SaveGame field writes with BuildSaveGame + CopyTutorialState: 84 vanilla / 84 adapter / 0 missing / 0 extra. This proves assigned-field coverage, not value equivalence or full runtime graph coverage.
- Capture and post-load state reader expose a sorted location/map identity manifest: NameOrUniqueName, runtime type full name, mapPath.Value. It does not force maps to load; it validates asset path identity, not tile content.
- The runtime type audit covers known polymorphic slots; complete coverage of every serialized collection and map/location compatibility is still pending.
- FTM objects intentionally fail closed until final integration coordinates temporary extraction with FTM sidecar capture.
- No Android runtime round-trip has been performed.
