# Dungeon Engine — Stardew runtime adapter

This assembly is an autonomous Stage 4 adapter. It references only the pure Dungeon Engine
contracts and the exact Stardew Valley runtime assemblies. It does not reference QuickSaveCore,
World Save, FTM Integration, Entity Engine, SMAPI, ModEntry, SaveService, or the game lifecycle.

## Factory boundary

- DungeonFloorRuntimeFactory.CreateMapOnlyUnregistered creates exactly one saved current floor's deterministic base map.
- It intentionally omits entities, chests, objects, and saved map mutations; the returned result explicitly requires World Save map-state restore and Entity Engine entity restore.
- It does not register the result in Game1.locations, MineShaft.activeMines,
  VolcanoDungeon.activeLevels, or Game1._locationLookup.
- Registration is intentionally deferred until all restore stages complete in the separate final integration transaction.
- Both factory paths require exact map identity, dimensions, and a complete per-floor Random state.
- Any unknown runtime shape, missing asset, map mismatch, or Random implementation fails closed.

## MineShaft

The factory supplies the saved loadedMapNumber as forceLayout and preflights the exact
Maps\\Mines\\<number> asset before calling loadLevel. This bypasses the random map-layout
fallback, but the exact 1.6.15.3 loadLevel still has a high Skull Cavern branch (levels above
120) that reads Game1.random and player luck while deriving netIsTreasureRoom. The factory
scope snapshots and restores the same global Random instance/state. The resulting floor
scalar is provisional and must be restored by the independent World Save scalar-state stage.
The factory then calls chooseLevelType, restores the saved mineRandom state, and verifies
the read-back. It does not call populateLevel or findLadder.

## VolcanoDungeon

The exact Android 1.6.15.3 IL shows that GenerateLevel(Boolean) calls GenerateEntities
virtually on the master host. The vanilla GenerateEntities path can read Game1.random
through createStone and chest population. FactoryVolcanoDungeon suppresses entity creation
during the factory-only GenerateLevel call. ApplySetPieces is also guarded: map set-piece
tiles are reproduced with generationRandom, while chest/object creation is deferred. The
SpawnChest override consumes the same single generationRandom seed draw as vanilla but
skips PopulateChest, which can consume Game1.random. After map generation and saved
generationRandom restoration/read-back, CompleteFactoryGeneration lifts the temporary
guards so later vanilla calls retain their normal behavior. Entity/object collections are
restored by a later independent stage.

## Side-effect boundary

The factory scope restores current-location identity and music; MineShaft
permanentMineChanges (including all four MineInfo integer fields while preserving original
MineInfo object identity), LowestMineLevel and LowestMineLevelForOrder, mushroom-level
bookkeeping, Desert Festival depth, Calico Egg rating, and the existing bugLevelLoop cue;
it also restores Volcano set-piece scratch data. It snapshots Game1.random before factory
execution, restores and verifies the same Random instance/state afterward, and fails closed
if the global Random instance changes or its runtime layout is unsupported. The floor
snapshot never persists the global gameplay RNG.

The module is not packaged into the main mod and is not integrated into any save/load path.

## Android .NET 9 Random contract

The 2026-12-28 runtime-inspection workflow reassembled the exact Android
System.Private.CoreLib.dll and now fails closed unless Random._impl, Net5CompatSeedImpl._prng,
CompatPrng._seedArray/_inext/_inextp, and XoshiroImpl._s0.._s3 are present. The seeded
System.Random(int) constructor uses Net5CompatSeedImpl; parameterless System.Random uses
XoshiroImpl. The adapter supports both layouts and rejects ThreadSafeRandom/Random.Shared
and unknown runtime shapes. Offline .NET 9 sequence tests and the exact Android BCL layout
check pass; actual Android startup execution and an actual Android floor-instance
capture/factory preflight are still pending.

## Current-floor capture contract

`DungeonFloorSnapshotCapture.CaptureCurrentFloor` is a read-only, autonomous capture entry point. The caller must supply both the game current location and the farmer current-location name; mismatched or missing identities fail closed. Ordinary locations return no dungeon snapshot. Generated MineShaft and VolcanoDungeon locations capture only their exact floor identity, factory selector fields, base-map dimensions, and the complete local per-floor System.Random state. The method does not enumerate cached floors, register locations, mutate map/entity collections, or read/rewind Game1.random; only the later factory side-effect scope snapshots/restores the global stream. It does not claim to capture mutable map tiles or entity payloads; those remain separate contracts and full round-trip is still incomplete. Android R1-R12 remain unexecuted release gates.
