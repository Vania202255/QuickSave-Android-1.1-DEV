# Generated dungeon state snapshot design (1.5.1)

Related full platform/save/mod compatibility review: [Android 16 + Stardew save graph audit](ANDROID16_SAVE_GRAPH_COMPATIBILITY_AUDIT_1.5.1_RU.md). DTO schema is now version 2 after nullable xTile properties and animated-frame property bags were added.

## Why the 1.5.0-test.2 sidecar failed

The sidecar still serializes complete `MineShaft` / `VolcanoDungeon` instances as a `SaveGame` XML graph. During XML deserialization, the default `MineShaft` constructor creates its temporary xTile content manager but does not generate/load its map. The generated XML reader restores the `mapImageSource` NetString; its field-change callback immediately dereferences `base.Map.TileSheets[0]`. The current log proves the resulting `NullReferenceException` originates in `MineShaft.initNetFields` before any state-transfer code runs.

Moving this XML read to SMAPI's `SaveAddedLocations` stage did not fix that constructor invariant. No more complete dungeon-location objects may be deserialized from XML.

## Target architecture

The durable format is a versioned, location-independent DTO document. It contains data, not live game objects:

- Header: schema version, game version, save unique ID, capture time, expected floor names and per-floor hashes.
- Floor identity: exact generated location name, kind (mine / volcano), numeric level, map asset path, map dimensions, layer names and tilesheet identities.
- Floor runtime fields: explicit allow-listed primitive/value fields for the subclass (mine level, ladder/elevator positions and flags, mine-area flags, fog/lighting flags, map image source as inert text, volcano state).
- Collections: one record per object, terrain feature, resource clump, large terrain feature, monster/NPC, furniture, door/interior door and debris entry. Each record carries stable collection key, runtime type ID, finite world/tile position, and a type-specific payload. Every payload is SHA-256 checked on DTO serialization/deserialization; changed bytes are rejected before restore. Item payloads must preserve qualified ID, stack, quality, modData and item-specific fields.
- Map delta: tile/layer coordinates, tile-sheet ID, tile index, flip/rotation, tile properties, map properties, and explicit removals. DTO validation rejects duplicate tilesheet IDs, invalid dimensions, duplicate tile coordinates, out-of-bounds deltas, and invalid tile indices. Tilesheets are referenced by identity; textures/maps are never serialized.
- Compatibility: mod ID/version and content asset identity for custom types/assets. Unknown types/assets are preserved as opaque records where possible and reported as unsupported rather than silently discarded.

## Restore sequence

1. Verify generation hashes and DTO schema before touching the live world.
2. Let vanilla/SMAPI load the save and create each generated floor with its own factory on the game thread (`MineShaft.GetMine`, `VolcanoDungeon.GetLevel`).
3. Capture a rollback DTO of the newly generated target floor.
4. Apply allow-listed scalar state only after the target map and tilesheets exist.
5. Restore collections in dependency order: map/tile deltas; terrain/resource features; objects and furniture; characters/monsters; doors/warps; debris last. Never call generation/population routines after applying saved collections.
6. Resolve item/entity payloads through a type registry and game content context. Reject a record if its runtime type or required asset cannot be resolved; keep the previous snapshot and rollback the target floor.
7. Verify floor names, collection counts, stable keys, positions, item identities/properties, monster health/state, door/ladder state, and map delta digest. Report exact partial failures.

## Important boundaries

- The vanilla save graph remains unchanged and does not contain generated floors.
- Do not serialize or deserialize a complete `MineShaft` or `VolcanoDungeon` instance.
- Do not blindly copy an entire `NetFields` graph between unrelated location instances.
- Do not restore by re-running random dungeon generation after saved state is applied.
- Do not report full success when any required record was skipped.
- Keep active/previous generations, integrity checks, staging, rollback, FTM sidecars and the user's existing Mods tree unchanged.
- The current branch has a transactional `RestoreFromSidecar` path for an allow-listed subset of floor state. It preflights supported deltas, applies them under rollback protection, and rejects unsupported or incomplete graphs before mutation; this is partial source-level support, not full entity coverage or Android runtime proof. See `KNOWN_LIMITATIONS.md` for the exact adapter inventory.
- Exact map restoration requires a tested xTile tile-delta adapter. Until implemented and runtime-tested, the result must be explicitly partial.

## Read-only map compatibility preflight

A structural compatibility helper compares a saved floor DTO against a freshly captured runtime-floor descriptor. `DungeonStateCapture.CompareWithRuntime` builds only the lightweight map descriptor (no tile-cell or entity traversal) from the initialized runtime map and passes it to the pure compatibility checker. It checks exact floor identity (name/kind/level), map asset path and dimensions, layer identity/geometry/properties, and tilesheet identity/image source/dimensions/tile size/margins/spacing/properties/tile-index properties. Layer and tilesheet order does not matter. Missing, unexpected, duplicate, null, or changed structural entries are reported as explicit mismatches. The helper is read-only and is not a complete base-map fingerprint: its descriptor deliberately excludes tile cells, so it can miss a same-size map whose tile layout changed under a different Content Patcher pack/config. The active restore path has its own supported-state preflight; this helper alone is not a restore guarantee. A separate base-content map fingerprint and generated-floor state fingerprint remain required.

## Current implementation status — 2026-12-25

- **DTO contract:** schema v2 is implemented. The generation stores a separate `DynamicLocations.json` sidecar; historical `DynamicLocations.xml` remains on an explicit legacy validation path. Save unique ID, game version, exact current floor identity, per-kind count, payload hashes and generation hashes are checked before commit and again during verification.
- **Capture scope:** only the one generated `MineShaft` or `VolcanoDungeon` floor the player is currently on is captured. Cached/other generated floors are excluded. Ordinary `GameLocation` entries remain in the normal vanilla SaveGame graph; the whole world is not reduced to one location.
- **Restore path:** `DynamicLocationSnapshot.RestoreFromSidecar` now exists. It resolves the saved floor by its persisted name after vanilla/SMAPI location creation, preflights supported state, applies allow-listed map/scalar/entity operations transactionally, and rolls back on failure. It does not deserialize complete `MineShaft` or `VolcanoDungeon` instances as XML.
- **Supported source adapters:** current allow-list covers selected map/tile deltas, mine/volcano mutable state, Warp membership/order and fields, InteriorDoor open state, and supported vanilla Object, HoeDirt, ResourceClump, Grass, Tree, BreakableContainer, Bush, DwarfGate, Chest and Monster payload paths. Furniture is exact unchanged pass-through only. The exact supported subset and guards are maintained in `KNOWN_LIMITATIONS.md`.
- **Fail-closed gaps:** Debris/Chunk remains unsupported because its CLR state and `toHover` reference graph are not fully restored. Non-monster NPC/Character/FarmAnimal, FruitTree, GiantCrop, changed Furniture, unsupported collection membership and unrecognized/mod-assembly payloads remain unsupported or unverified. Chest/Monster source paths do not count as Android runtime proof.
- **Mod boundary:** FTM sidecars remain separate from the generated-floor DTO and must cover every discovered active owner. SVE custom maps such as `Custom_HighlandsCavern` are ordinary locations, not generated mine/volcano floors; they stay on the vanilla world-save path.
- **Validation:** the current source/test commit passed Linux CI (build 0 warnings/errors; 115 offline tests passed). Android R1–R12 acceptance has not been executed. No current 1.5.1 installable ZIP or release has been created.

## Source evidence reviewed

- Decompiled Stardew 1.6 source: `MineShaft.initNetFields` attaches a `mapImageSource` change callback which accesses `base.Map.TileSheets[0]`; `GetMine(name)` constructs a fresh floor and calls `generateContents()`.
- Stardew location/map documentation: a location is saved state; its map is a content asset reloaded when the save is loaded or the map changes.
- SMAPI event docs: `SaveAddedLocations` means instances have been created but location save data has not yet been restored; `SaveLoadedLocations` is after that restore.

## Implementation update — 2026-12-25

- Current generation storage uses the versioned JSON DTO sidecar; legacy XML remains isolated to the legacy reader and is not used for new generated-floor snapshots.
- The generated-floor restore path is no longer a future placeholder: `RestoreFromSidecar` performs target-floor selection, preflight and transactional application of the supported allow-list, with rollback on apply failure.
- The load path defers floor restoration until `SaveLoadedLocations`, after vanilla has created and restored the location graph. The selected target comes from persisted `RuntimeState.LocationName`, not a stale `Game1.currentLocation` reference.
- A selected floor containing unsupported Debris/Chunk or another unsupported entity graph must still fail closed. Do not weaken the save-time coverage gate or report partial state as full success.
- SVE `Custom_HighlandsCavern` and other custom Content Patcher locations remain ordinary world locations. FTM managed spawn state is handled by its per-owner sidecars, not by classifying those locations as generated floors.
- The implementation remains partial and is not Android-runtime validated. See `KNOWN_LIMITATIONS.md` and `ANDROID_RUNTIME_TEST_CHECKLIST.md` before any installable test build.
