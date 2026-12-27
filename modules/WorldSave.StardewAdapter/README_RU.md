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
- Explicitly inspect location animals and HoeDirt crops, farmhouse fridge/floor/wallPaper/cellar warps, building chests, chest wallet inventories/last input item, storage furniture, farmer stats/lost items/quest log, FarmerTeam leaderboard/status members, special-order objectives and NPC schedule-path reference.
- Verify `modDataForSerialization` on 11 vanilla owner types: it remains a non-ignored `ModDataDictionary` with string keys and values, backed by `NetStringDictionary<string, NetString>`.
- Audit the full public `SaveGame` instance-field surface: 84 fields are assigned by both vanilla and adapter; four non-assigned legacy fields are explicit exclusions (`countdownToWedding`, `junimoChest`, `obsolete_mailbox`, `obsolete_stats`). No public read/write properties are currently reported for `SaveGame`.
- Expose a thin staged-name SaveGame.Load entrypoint and runtime state reader for the host after normal SaveLoaded.

## Boundaries

- References only QuickSave.WorldSave and exact Stardew Valley 1.6.15.3 game assemblies.
- No SMAPI, QuickSaveCore, ModEntry, SaveService, FTM engine, Dungeon engine or Transaction engine dependency.
- No event subscription, scheduling, file staging, transaction, rollback, or mutation of vanilla save files.
- Caller must prepare a staged save folder and invoke StartVanillaLoad on the game thread. The normal async lifecycle remains host-owned.

## Evidence

- CI [52136791689](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52136791689): success; 32 World Save core tests passed; adapter build, Game API probe, Android assembly extractor and whitespace checks passed.
- Exact Stardew 1.6.15.3 IL probe: 84 vanilla SaveGame assignments / 84 adapter assignments / 0 missing / 0 extra; public field-surface probe reports 88 public instance fields, of which 84 are assigned and four are explicit vanilla exclusions.
- Additional exact-runtime IL coverage probe asserts the active audit method still visits Farmer.stats, FarmerTeam leaderboard/status/shop-stock members, GameLocation.objects, FarmHouse decoration/cellar warps, HoeDirt.crop, NPC.DirectionsToNewLocation, chest/storage inventories, MovieInvitation references and SpecialOrder objectives/rewards.
- Probe confirms Game1.locations source, Building.indoors NetRef<GameLocation> (not XmlIgnore), vanilla global inventory HasAny predicate, and snapshot-only filtering.
- Map fingerprint regression probe detects static tile index and animated frame interval changes. Restore validation tolerates maps becoming loaded after capture when no capture-time fingerprint existed; maps fingerprinted at capture must remain loaded and match.

## Known blockers

- Exact IL source provenance is checked for all 84 assignments, but automated per-field live runtime value equivalence is not yet proven.
- Recursive NetFields graph traversal and known object-bearing serialized collections are implemented. The 31-type public-member inventory still needs a complete reviewed allowlist/coverage closure. Remaining: prove semantic source-value equivalence for all 84 assignments and validate capture/load on Android.
- Fingerprint excludes raw texture pixel bytes; Content Patcher texture-only edits and maps unloaded at capture are not content-verified.
- FTM objects intentionally fail closed until final integration coordinates temporary extraction with FTM sidecar capture.
- No Android runtime round-trip has been performed.
