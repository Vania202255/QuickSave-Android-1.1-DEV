# Runtime field inventory for generated dungeon DTO (1.5.1)

This is a source-level inventory for Stardew 1.6.x decompiled classes. The development branch has a read-only first-pass DTO capture adapter for the fields explicitly listed below; it has not yet been runtime-verified on Android 1.6.15.3. The installed Android assemblies and the user's exact runtime remain authoritative.

## MineShaft

### Persistable state candidates (explicit allow-list only)

| Source member / NetField | DTO representation | Notes |
|---|---|---|
| `mineLevel` / `netMineLevel` | scalar `mineLevel` | Floor identity must agree with `UndergroundMine{level}`. |
| `mapImageSource` | scalar text | Never apply until factory-created `Map.TileSheets[0]` exists; this field caused the 1.5.0 XML crash. |
| `netStonesLeftOnThisLevel` | scalar integer | Controls remaining stone state. |
| `netTileBeneathLadder` | scalar vector | Tile coordinates, not pixels. |
| `netTileBeneathElevator` | scalar vector | Tile coordinates. |
| `netElevatorLightSpot` | scalar point | Tile coordinates. |
| `netIsSlimeArea`, `netIsMonsterArea`, `netIsTreasureRoom`, `netIsDinoArea`, `netIsQuarryArea` | scalar booleans | Level classification flags. |
| `netAmbientFog`, `netLighting`, `netFogColor`, `rainbowLights`, `isLightingDark`, `isFogUp` | scalar values | Current capture stores colors as invariant RGBA component tuples. |
| `elevatorShouldDing` | scalar boolean | Preserve only if runtime semantics remain valid. |
| `createLadderAtEvent`, `createLadderDownEvent` | explicit ladder event records | Must not replay blindly if the ladder already exists in tile deltas; define deduplication. |

### Generated/transient members not to copy as live objects

`mineRandom`, `mineLoader`, `mapContent`, `fogTime`, `fogAlpha`, `fogPos`, `ladderHasSpawned`, `isFallingDownShaft`, audio cue and sprite state are runtime machinery. Recreate or recompute them only through the game factory and normal location lifecycle. Do not serialize delegates, random generators, content managers, textures, or audio objects.

## VolcanoDungeon

| Source member / NetField | DTO representation | Notes |
|---|---|---|
| `level` | scalar integer | Must agree with `VolcanoDungeon{level}`. |
| `generationSeed`, `layoutIndex` | scalar integers | Identify generated layout; capture before any regeneration. |
| `cooledLavaTiles` | keyed tile-state collection | Preserve exact tile coordinates; map delta must also preserve the resulting visual/collision tiles. |
| `dwarfGates` | typed entity collection | Each gate needs its own DTO; don't copy NetRef/NetList instances. |
| `shortcutOutUnlocked`, `bridgeUnlocked` | scalar booleans | Private NetBool fields; capture/apply through a narrow adapter after map exists. |
| `possibleSwitchPositions`, `possibleGatePositions` | keyed point collections | Generated layout metadata; include only if needed to retain puzzle interactions. |
| `pixelMap`, `heightMap`, `waterTiles` | shape-preserving array payloads | Current capture records array rank, dimensions and flattened values; apply semantics still need runtime verification. |
| `startPosition`, `endPosition` | optional points | Recompute from generated layout only if the saved values are verified identical; otherwise capture explicitly. |

Do not persist `generationRandom`, `mapContent`, `mapBaseTilesheet`, `backLayer`, `buildingsLayer`, `frontLayer`, `alwaysFrontLayer`, `steamTimer`, sound counters, temporary sprites, or local rendering caches.

## Shared GameLocation state

The common floor adapter must inventory the actual location collections separately: objects (including container contents), terrain features, resource clumps, large terrain features, furniture, characters/monsters, debris, doors, interior doors, warps, and modData. Store stable coordinates and a per-type payload. Do not assume all collections are simple dictionaries or that key order is stable.

## Map capture/apply contract

- A map is content plus mutable runtime tile state. Do not serialize a whole xTile Map or TileSheet.
- Capture map identity (asset path), per-layer dimensions, tile dimensions, visibility and properties, tile-sheet IDs/dimensions/margins/spacing/properties/index-properties, and map properties. Layer tile dimensions and visibility are preserved; margin and spacing are required to reconstruct exact tile-image bounds. Zero margin/spacing is valid, negative values are rejected.
- Capture every layer cell with layer + tile coordinate + tilesheet ID + tile index + blend mode + tile properties, including explicit empty-cell removals.
- Animated tiles have a separate frame/timing DTO; capture records each frame's sheet/index/blend mode and the frame interval. xTile's runtime tile model does not expose TMX flip flags as a simple StaticTile field.
- Apply only after the vanilla factory has created and loaded the map. Resolve tilesheets by ID, not by list index.
- Restore non-map collections and map changes transactionally, then compare stable keys/counts and a deterministic map digest.

## Implementation status (updated 2026-12-25)

- DTO schema includes per-floor SHA-256, per-entity payload SHA-256, per-layer dimensions/properties, tilesheet dimensions/properties/index-properties, static and animated tile records, map properties, and entity payload records. Pure schema tests cover round-trip, tampering, bounds, animated frames and property preservation.
- A read-only capture adapter is wired into the snapshot path. It captures MineShaft scalar/ladder state, VolcanoDungeon seed/layout/lava/gates/arrays, map cells and properties, plus allow-listed entities and nested inventory/modData data.
- The 2026-12-23 GitHub Actions run for commit `8e01105281e9d490a0a0e0b4e412b19a55a0c26f` compiled the mod with 0 warnings / 0 errors and passed all 48 offline logic tests. This validates the DTO schema and existing pure logic only; it does not execute Stardew Valley or SMAPI.
- Source review found that xTile exposes tile-index properties through a non-enumerable accessor, while the actual entries are encoded in `TileSheet.Properties` as `@TileIndex@{index}@{name}`. The capture adapter now parses those entries explicitly and excludes them from ordinary sheet properties. A dedicated parser test covers valid, zero, negative, empty-name and ordinary-property cases. The fix is awaiting its own CI run.
- Dictionary-backed capture now enumerates Stardew Pairs views rather than the NetDictionary serialization-wrapper enumerator; InteriorDoor capture uses FieldDict to preserve the exact NetField target reference.
- Exact vanilla restore adapters now cover Warp destination/flags (stable source-tile identity) and InteriorDoor open state (unchanged retained-tile signature). Both are payload-gated and transactionally rolled back with the floor map.
- xTile map restore replaces changed cell instances. Since InteriorDoor retains its source Tile reference, restore rejects a floor before mutation if a saved tile delta intersects an InteriorDoor source coordinate.
- Prepared map restore now reuses a live tile object when it already matches the saved DTO; no-op cells are omitted from apply and rollback. The InteriorDoor guard therefore rejects only actual reference replacements at a retained door cell, not a matching no-op delta. Rollback snapshots include only prepared replacement cells.
- A guarded DTO restore/apply transaction is implemented: vanilla factory reconstruction, map/entity preflight, transactional xTile and entity apply, mine RNG and mutable mine/volcano state restoration, whole-floor post-restore verification, and rollback on failure. Collection membership changes and unsupported entity/scalar states remain fail-closed.
- Latest confirmed CI at `95c474e9a7fe014cc35c9517ae88130fefdaf04a`: mod build succeeded with 0 warnings / 0 errors and all 94 offline tests passed (0 failed). This does not execute Stardew Valley/SMAPI or validate Android runtime behavior.
- Android runtime capture and map/entity restoration remain unverified; this branch is deliberately not treated as release-ready.
- The old full-location XML writer/reader are removed. `SerializeSidecar` now persists the validated DTO bytes instead of throwing after capture. Capture is deliberately decoupled from restore coverage: the loader reconstructs each floor through the vanilla factory, preflights all map/entity/scalar differences, and applies only registered transactional adapters. Unsupported entity types, collection membership changes, or scalar differences still prevent dungeon apply and are reported as `LOAD PARTIAL`; they are never counted as a successful restore. This unblocks QuickSave generation creation, but full QuickLoad coverage still requires the missing per-type and collection adapters.
- The current branch is a migration development checkpoint, not an installable mod. Do not install it as a QuickSave replacement. The approved 1.1 baseline remains separate and unchanged.
