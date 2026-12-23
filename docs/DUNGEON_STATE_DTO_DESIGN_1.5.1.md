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
- The current capture adapter is observational only; it does not mutate or restore maps/entities. Its data is rejected before snapshot commit until a transactional restore path exists.
- Exact map restoration requires a tested xTile tile-delta adapter. Until implemented and runtime-tested, the result must be explicitly partial.

## Read-only map compatibility preflight

A structural preflight now compares a saved floor DTO against a freshly captured runtime-floor DTO before any future apply operation. `DungeonStateCapture.CompareWithRuntime` builds only the lightweight map descriptor (no tile-cell or entity traversal) from the initialized runtime map and passes it to the pure compatibility checker. It checks exact floor identity (name/kind/level), map asset path and dimensions, layer identity/geometry/properties, and tilesheet identity/image source/dimensions/tile size/margins/spacing/properties/tile-index properties. Layer and tilesheet order does not matter. Missing, unexpected, duplicate, null, or changed structural entries are reported as explicit mismatches. The comparison is read-only and does not mutate either DTO. It currently compares map/layer/tilesheet structure and typed property metadata, but the runtime descriptor deliberately excludes tile cells; it can miss a same-size map whose tile layout changed under a different Content Patcher pack/config. A separate base-content map fingerprint and generated-floor state fingerprint are required. It is a guard primitive only; it is not yet wired into a restore transaction and does not itself make restore available.

## Implementation gates

A. Pure DTO schema + versioning + validation tests (no Stardew assemblies): schema CI has passed; payload hashes and per-floor hashes now cover entity records and map/tile data.
B. First-pass read-only game-thread capture adapter is implemented on the development branch. It records floor identity, allow-listed mine/volcano state (including mine ladder events, cooled-lava tiles, dirt tiles, volcano seed/layout, switches and dwarf gates), map/layer dimensions, tilesheet identity/dimensions/index properties, every tile cell (including empty-cell removals), static and animated tile frames/intervals/blend modes, map/tile properties, collection entries, item/entity allow-listed fields, nested inventory-like collections, and modData dictionaries. It uses reflection to avoid serializing live Stardew/xTile/Netcode objects.
C. Capture is not yet considered complete: xTile property values now retain Boolean/Int32/Single/String type metadata and preserve present-null string values; AnimatedTile frames now retain their own typed properties. The xTile transform markers (`@Flip`, `@Rotation`) are captured as tile properties, but their restore semantics still need runtime verification. Exhaustive type-specific item serialization, full monster/NPC net state and AI, all mod-specific payload contracts, and exact base-map fingerprint/delta-vs-base comparison remain unsupported or unverified. Typed property preservation is a hard prerequisite before any property-apply implementation.
D. No DTO apply adapter is implemented. The save path deliberately rejects generated-floor snapshots after capture/validation; this avoids creating a generation that QuickLoad cannot faithfully restore.
E. Next: implement a type registry and a tested xTile apply adapter, then capture rollback DTOs and add transactional apply/rollback + detailed comparison.
F. Android runtime tests on Stardew 1.6.15.3 / SMAPI 4.3.2.5 are still required, first one mine floor, then two floors, then Skull Cavern and Volcano.
G. Only after all gates pass, publish an install candidate. CI build/offline tests alone do not prove Android runtime restoration.

## Source evidence reviewed

- Decompiled Stardew 1.6 source: `MineShaft.initNetFields` attaches a `mapImageSource` change callback which accesses `base.Map.TileSheets[0]`; `GetMine(name)` constructs a fresh floor and calls `generateContents()`.
- Stardew location/map documentation: a location is saved state; its map is a content asset reloaded when the save is loaded or the map changes.
- SMAPI event docs: `SaveAddedLocations` means instances have been created but location save data has not yet been restored; `SaveLoadedLocations` is after that restore.

## Implementation update — 2026-12-23

- The generation container now has a distinct `DynamicLocations.json` path for schema-v2 DTO data and retains `DynamicLocations.xml` only as an explicit legacy format. The two formats are validated by separate code paths.
- Before a generation can be committed, the JSON DTO is checked against the generation's save unique ID, game version, exact mine/volcano floor names, and per-kind counts. The generation verifier repeats these checks after the stored sidecar's size and SHA-256 are verified.
- Offline coverage now includes a valid multi-floor JSON DTO generation and rejects a re-signed DTO whose save unique ID differs from the generation. A simple hash check alone is not treated as proof of the correct save identity.
- The restore pipeline no longer attempts to apply generated-floor data at `SaveAddedLocations`. It explicitly defers to `SaveLoadedLocations`, after vanilla has restored location data, so a future adapter won't have its changes overwritten by the remainder of the vanilla load.
- The xTile capture adapter now unwraps `xTile.ObjectModel.PropertyValue` to its native boxed CLR value before recording the type. Without this, the DTO would record the wrapper type rather than the supported native `System.String`/`Boolean`/`Int32`/`Single` types and reject real map properties. Offline tests use a minimal test double matching xTile's public type name and backing-field shape.
- These changes align the storage contract and load-stage seam; they **do not** implement the missing apply adapter. The capture path still rejects generated-floor snapshots and the restore path still fails closed. This branch is not ready for an Android install test involving generated dungeon floors.
