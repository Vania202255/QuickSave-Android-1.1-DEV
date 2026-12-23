# Runtime field inventory for generated dungeon DTO (1.5.1)

This is a source-level inventory for Stardew 1.6.x decompiled classes. It is a capture checklist, not a claim that the DTO runtime adapter already captures these fields. The installed Android assemblies and the user's exact 1.6.15.3 runtime remain the authority for compile/runtime verification.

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
| `netAmbientFog`, `netLighting`, `netFogColor`, `rainbowLights`, `isLightingDark`, `isFogUp` | scalar values | Color must be encoded as stable RGBA integers, not culture-sensitive text. |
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
| `pixelMap`, `heightMap`, `waterTiles` | packed arrays / bitset payloads | These affect lava/water traversal and map behavior; they aren't equivalent to tile visuals. |
| `startPosition`, `endPosition` | optional points | Recompute from generated layout only if the saved values are verified identical; otherwise capture explicitly. |

Do not persist `generationRandom`, `mapContent`, `mapBaseTilesheet`, `backLayer`, `buildingsLayer`, `frontLayer`, `alwaysFrontLayer`, `steamTimer`, sound counters, temporary sprites, or local rendering caches.

## Shared GameLocation state

The common floor adapter must inventory the actual location collections separately: objects (including container contents), terrain features, resource clumps, large terrain features, furniture, characters/monsters, debris, doors, interior doors, warps, and modData. Store stable coordinates and a per-type payload. Do not assume all collections are simple dictionaries or that key order is stable.

## Map capture/apply contract

- A map is content plus mutable runtime tile state. Do not serialize a whole xTile Map or TileSheet.
- Capture map identity (asset path), layers, tile-sheet IDs, sheet/tile dimensions, and map/layer/tile properties.
- For each mutable tile, record layer + tile coordinate + tilesheet ID + tile index + flip flags + tile properties. Record explicit removals.
- Animated tiles need a separate frame/timing DTO; a static tile record is not a faithful substitute.
- Apply only after the vanilla factory has created and loaded the map. Resolve tilesheets by ID, not by list index.
- Restore non-map collections and map changes transactionally, then compare stable keys/counts and a deterministic map digest.

## Implementation status (updated 2026-12-23)

- DTO schema, JSON round-trip, payload SHA-256 validation, and basic invalid-map validation exist; schema CI passes.
- The previous full-location XML sidecar writer and reader have been disabled. New snapshots containing generated floors now fail explicitly instead of writing an unsafe sidecar; old sidecars are rejected before restore.
- No MineShaft or VolcanoDungeon capture/apply adapter is wired to live events yet.
- No item/monster/dwarf-gate payload registry or xTile tile-delta adapter is complete.
- The current branch is a migration safety checkpoint, not an installable mod. Do not install it as a QuickSave replacement. The approved 1.1 baseline remains separate and unchanged.
