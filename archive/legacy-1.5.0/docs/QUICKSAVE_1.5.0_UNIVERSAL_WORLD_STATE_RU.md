# QuickSave 1.5.0 — Universal World-State Restore Architecture

Status: partial implementation on `quicksave-1.5.0-dungeon-state-replay`; CI compiles and runs offline tests, but Android runtime restoration is not yet proven.

Implemented in this branch:
- generated MineShaft and VolcanoDungeon instances from the live static registries are included in the SaveGame location graph;
- after vanilla loading, deserialized generated floors are reattached to their owning registries instead of creating replacement floors;
- snapshot creation fails closed if the live generated-floor name set differs from the serialized set;
- load accepts the new embedded-floor mode and retains legacy locations-only generations as partial;
- a passive per-floor fingerprint still checks entity collections after loading.

Not yet implemented/guaranteed:
- exact dynamic map tile layout and map deltas;
- transient debris item/physics restoration;
- arbitrary modded monster AI state and unknown third-party runtime types.

The branch's current CI run is source compilation plus offline logic tests only; it is not an Android game test.

Target: Stardew Valley Android 1.6.15.3 build 26177, SMAPI Android 4.3.2.5, .NET 9. No Harmony, no paid dependencies, no cloud runtime dependency.

## User acceptance contract

QuickSave must restore the world as it existed at the quick-save moment, not merely regenerate a similar map. The requested coverage includes:
- all items and containers, with qualified IDs, stack, quality, location, contents and modData;
- characters, monsters, farm animals, health and supported runtime state;
- crops, trees, terrain features, resource clumps, large terrain features and placed objects;
- dropped item debris and other supported transient ground state;
- all reachable vanilla, generated, modded and temporary locations;
- map mutations, tile properties, doors, ladders, switches and transitions;
- mod-owned state through explicit compatibility adapters.

A category is covered only when capture, restore and post-restore comparison all pass. Unknown third-party runtime types must be reported as unsupported, never silently omitted.

## Core design decision

Keep vanilla SaveGame XML as the authoritative base for the game's supported save graph. Add a versioned, per-generation QuickSave world-state sidecar for state which vanilla XML does not persist or which is not part of the normal serialized location list. Do not try to XML-serialize an isolated generated MineShaft/VolcanoDungeon graph without its map and tilesheet initialization context.

The load pipeline is:
1. Verify active generation, previous generation and every sidecar hash before touching live state.
2. Restore mod-owned sidecar files transactionally; keep the QuickSave loading lifecycle active through the owners' documented load callbacks.
3. Let vanilla SaveGame.Load initialize the base save, maps and tilesheets.
4. Resolve each saved location by stable identity. For generated locations, invoke the game's normal factory/loader to create the correct runtime location and map; do not assume the random generator will recreate the old contents.
5. Apply the saved location-state payload through type-specific restorers.
6. Run mod adapters after the owning mod has initialized its data, respecting documented event priorities.
7. Rebuild or reapply transient state such as item debris only through verified constructors and fields.
8. Compare the restored state against the canonical snapshot. Return LOAD EXACT only if every required category is covered and matches; otherwise LOAD PARTIAL with exact omissions and reasons.

## Source finding: why a seed-only fix is insufficient

The reviewed MineShaft source shows:
- a private per-instance `mineRandom = new Random()`;
- `generateContents()` calls `loadLevel(mineLevel)`, `chooseLevelType()`, `findLadder()`, then `populateLevel()`;
- `chooseLevelType()` creates a separate deterministic Random from `DaysPlayed`, `mineLevel` and `uniqueIDForThisGame`, but that method controls lighting/level-type choices and is not the same as the private generation RNG used by the full floor-population pipeline.

Therefore replaying the world seed or the `chooseLevelType` seed cannot guarantee the same rock, ore, ladder, chest, monster and loot coordinates. QuickSave must restore the captured final state after the normal floor factory has produced a valid map and tilesheet context. See the reviewed source: [MineShaft.generateContents / chooseLevelType](https://github.com/veywrn/StardewValley/blob/master/StardewValley/Locations/MineShaft.cs#L3035-L3240).

The game fundamentals documentation distinguishes map tile coordinates from world-pixel coordinates. The sidecar must record tile positions for placed objects/features and pixel positions for moving characters/debris; do not mix these coordinate systems: [Game fundamentals](https://stardewvalleywiki.com/Modding:Modder_Guide/Game_Fundamentals#Positions).

## Sidecar format

Use a versioned manifest plus one payload per location and one payload per adapter. Every file is included in the generation READY/hash manifest and is written into staging before the active/previous rotation.

Manifest fields:
- schemaVersion, gameVersion, SMAPI version, save unique ID and slot;
- capture timestamp and location identity (NameOrUniqueName, runtime type, map asset/path, dimensions, generated-floor identity);
- mod fingerprint (UniqueID + version + content-pack identity where available);
- per-category capture status, item count, payload path, byte length and SHA-256;
- adapter IDs and adapter schema versions;
- unsupported type list and explicit partial reasons.

Do not store arbitrary object graphs with unrestricted reflection serialization. Use typed DTOs for vanilla state and adapter-owned DTOs for mod state. Preserve Item.QualifiedItemId, stack, quality, modData and supported nested contents. Any item which cannot be recreated by ItemRegistry or its owning adapter is marked unsupported.

## Capture phases

- Capture a read-only preflight inventory of locations and runtime types before any mutation.
- Raise QuickSave SavingEvent so FTM can write its own QuickSave sidecar and temporarily remove managed spawns.
- Capture the base vanilla SaveGame/Farmer XML.
- Capture QuickSave-owned state not represented in vanilla XML, especially generated dungeon location payloads and transient debris.
- Capture the exact FTM sidecar bytes after its pre-save callback; never mix save slots or temporary staging names.
- Restore all temporarily extracted live FTM objects and raise SavedEvent even when capture fails.
- Commit only after all required payloads are complete, hashed and validated. On any failure, leave active/previous generations untouched.

## Restore ownership and ordering

- Vanilla SaveGame remains responsible for normal save graph objects.
- QuickSave sidecar restorers own only state proven absent from vanilla XML or dynamic locations omitted from it; avoid duplicate insertion.
- FTM owns its protected spawns and FTM sidecar. QuickSave coordinates its lifecycle and must not independently recreate the same FTM entities.
- Content Patcher owns content assets/maps/tokens. QuickSave must not serialize CP caches or force a global asset reload; it restores mutable world state after the normal content pipeline has initialized the map.
- Other mods are supported through explicit adapters. Detection alone is not compatibility.
- A missing adapter or changed mod fingerprint causes an explicit partial result when that mod owns captured state.

## Typed restoration domains

Implement and test these independently:
1. Item and object state: world objects, inventories, nested containers, held objects, qualified IDs, stack, quality, modData and location/tile.
2. Terrain state: HoeDirt/crops, trees, fruit trees, flooring, grass and other TerrainFeature subclasses.
3. Resource state: resource clumps, large terrain features, stones and custom resource entities.
4. Characters: monsters/NPCs/animals, runtime type, position, health, facing and supported state. Do not promise AI/pathfinding internals unless a specific type adapter proves them.
5. Transient state: dropped item debris and other non-XML state. Preserve item identity and visible position; preserve bounce/velocity internals only if the exact Android assembly exposes a safe supported representation.
6. Map state: changed tile indices, tile-sheet references, tile properties/actions, map dimensions, doors, ladders, switches and location-specific flags. Do not replace a map asset with an isolated serialized map; apply a validated delta over the map loaded by SMAPI/vanilla.
7. Dynamic locations: mines, Skull Cavern and Volcano floors. Save each generated floor's identity and mutable state; recreate the map using the game factory, then restore the saved payload. A generated floor count/name match is not proof of content match.
8. Mod state: adapters for FTM and future mods, each with explicit ownership, schema, lifecycle, validation and rollback contract.

## Transaction and safety

- Keep exactly active and previous sealed generations (plus namespaced staging/quarantine during a transaction).
- Validate all SHA-256 hashes, schema versions, path containment and payload lengths before restore.
- Never write to the vanilla save folder or replace the user's Mods directory.
- Build a restore plan before applying any changes. If preflight fails, abort before mutation.
- Apply restorers in deterministic order and record a rollback journal for every mutation. If a runtime mutation cannot be safely rolled back, do not start that mutation until the game state is known to be recoverable.
- Never delete unknown mod files; quarantine only exact files owned by the QuickSave transaction.
- Preserve the approved 1.1 baseline and protected historical branches.

## Compatibility model

Use SMAPI mod registry discovery and public mod APIs where available. For a mod without an API, an adapter may read/write only a documented, versioned file format with explicit ownership and hashes. Do not infer ownership from folder names alone. Do not claim universal compatibility merely because a mod was detected.

Initial adapter targets:
- Farm Type Manager 1.26.1: retain its QuickSave API event lifecycle and sidecar transaction; don't duplicate protected spawns.
- Content Patcher 2.8.1: no CP internal-state serializer; rely on SMAPI asset pipeline and validate the resulting map identity/delta.
- SVE 1.15.11 and Grandpa's Farm 1.15.8: map/location content is initialized by CP; FTM content packs remain FTM-owned sidecars.
- Custom items/clothing/characters: require item registry or owner adapter and exact runtime-type verification.

## Validation levels

- CAPTURED: payload written and hashed.
- BASE_XML_VERIFIED: vanilla XML roots and schema checks pass.
- SIDECAR_VERIFIED: every sidecar hash and schema passes.
- RESTORE_APPLIED: every required restorer reports success.
- WORLD_MATCH: canonical per-location and per-category snapshots match.
- LOAD EXACT: all required categories reached WORLD_MATCH and all required mod adapters passed.
- LOAD PARTIAL: at least one category is unsupported, missing or mismatched.
- LOAD FAILED: base load or transactional restore failed; rollback attempted and recorded.

Do not collapse these states into one boolean.

## Test strategy

### Offline tests
- canonical stable ordering and deterministic hashes;
- schema migrations and rejection of unknown major versions;
- path traversal, symlink, truncated payload, hash mismatch and duplicate identity rejection;
- missing/extra location and entity detection;
- rollback-journal replay and interrupted commit recovery;
- item DTO round-trip including qualified IDs, quality, stack, modData and nested containers;
- adapter lifecycle ordering and duplicate-ownership rejection.

### Android integration tests (required before release)
- copied save only; never first test against the sole live save;
- Farm, farmhouse, greenhouse, barns/coops and building interiors;
- regular Mines and multiple floors, Skull Cavern (including high floors), Volcano Dungeon and Caldera;
- SVE and Grandpa's Farm custom maps;
- objects/chests, crops/trees, clumps, dropped loot, monsters and NPCs;
- FTM three-owner sidecar round-trip and no duplicate spawns;
- save -> alter/move/remove/spawn -> load -> compare;
- repeat load twice to detect duplicate insertion and stale caches;
- force corrupted/missing sidecar and interrupted transaction; verify previous generation remains usable.

## Explicit non-guarantees until proven

- exact monster AI/pathfinding/timers for arbitrary third-party monster classes;
- arbitrary custom mod types without an adapter;
- arbitrary map-script side effects that are not represented in a map delta;
- exact transient debris physics (bounce/velocity) unless supported fields are safely captured;
- Android runtime success based only on CI or source inspection.

A feature is complete only after both offline tests and the relevant Android runtime round-trip pass.
