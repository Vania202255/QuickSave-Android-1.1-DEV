# World Save — Stardew runtime adapter

Status: separate compile-tested adapter; not wired into QuickSave runtime.

## Responsibilities

- Capture vanilla SaveGame and Farmer XML through Stardew Valley's SaveSerializer.
- Preserve the live player's saveTime/gameVersion/gameVersionLabel by restoring them in finally.
- Build SaveGame.locations from exact vanilla Game1.locations list, filtering only generated MineShaft/Volcano floors reserved for Dungeon Engine.
- Traverse nested Building.indoors locations separately for coverage and manifest; never append currentLocation or farm to SaveGame.locations.
- Capture sorted location/map manifest: NameOrUniqueName, runtime type, mapPath.Value, loaded-map state/path, and SHA-256 fingerprint of already-loaded xTile maps.
- Fingerprint map/layer/tile-sheet metadata, properties, all tile cells, tile types/sheets/index/blend, and animated frames/interval. Reads GameLocation.map backing field only; no lazy map load or cache mutation.
- Match vanilla global-inventory filtering with Inventory.HasAny and ToArray while leaving the live FarmerTeam dictionary unchanged.
- Fail closed on untrusted runtime types found in known polymorphic slots, including FTM-owned objects.
- Recursively audit NetFields.fields / NetField.Value and NetRef, NetList, NetDictionary and serialized dictionary entries with shared cycle detection, depth 64 and node limit 100,000. Missing NetFields storage, unknown assemblies and getter/enumerator failures reject capture.
- Explicitly inspect location animals and HoeDirt crops, farmhouse fridge, building chests, chest wallet inventories/last input item, storage furniture, farmer lost items/quest log, FarmerTeam collections, special-order objectives and NPC schedule-path reference.
- Expose a thin staged-name SaveGame.Load entrypoint and runtime state reader for the host after normal SaveLoaded.

## Boundaries

- References only QuickSave.WorldSave and exact Stardew Valley 1.6.15.3 game assemblies.
- No SMAPI, QuickSaveCore, ModEntry, SaveService, FTM engine, Dungeon engine or Transaction engine dependency.
- No event subscription, scheduling, file staging, transaction, rollback, or mutation of vanilla save files.
- Caller must prepare a staged save folder and invoke StartVanillaLoad on the game thread. The normal async lifecycle remains host-owned.

## Evidence

- CI [51972426394](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51972426394): 174 passed, 0 failed; adapter build 0 warnings/0 errors; exact 1.6.15.3 SaveGame assignment coverage 84/84; NetFields/dictionary wrapper shape probe passed.
- Exact Stardew 1.6.15.3 IL probe: 84 vanilla SaveGame assignments / 84 adapter assignments / 0 missing / 0 extra.
- Probe confirms Game1.locations source, Building.indoors NetRef<GameLocation> (not XmlIgnore), vanilla global inventory HasAny predicate, and snapshot-only filtering.
- Map fingerprint regression probe detects static tile index and animated frame interval changes.

## Known blockers

- Field assignment/source-context IL output is available for vanilla and adapter, but automated per-field semantic value equivalence is not yet proven.
- Recursive NetFields graph traversal and the known object-bearing serialized collections are implemented. Remaining: prove semantic source-value equivalence, finish any remaining public non-NetFields member audit and validate on Android.
- Fingerprint excludes raw texture pixel bytes; Content Patcher texture-only edits and maps unloaded at capture are not content-verified.
- FTM objects intentionally fail closed until final integration coordinates temporary extraction with FTM sidecar capture.
- No Android runtime round-trip has been performed.
