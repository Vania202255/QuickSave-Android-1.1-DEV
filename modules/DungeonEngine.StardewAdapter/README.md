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
Maps\\Mines\\<number> asset before calling loadLevel. This bypasses the vanilla fallback
branch that may consult Game1.random. It then calls chooseLevelType, restores the saved
mineRandom state, and verifies the read-back.

## VolcanoDungeon

The exact Android 1.6.15.3 IL shows that GenerateLevel(Boolean) calls GenerateEntities
virtually on the master host. The vanilla GenerateEntities path can read Game1.random
through createStone and chest population. FactoryVolcanoDungeon overrides that virtual
method and suppresses only the factory-time call while GenerateLevel builds the saved map
from generationSeed and layoutIndex. ApplySetPieces also calls SpawnChest virtually; the
factory override consumes exactly the same one generationRandom seed draw as vanilla but
skips PopulateChest, which can consume Game1.random. Both suppressions are lifted immediately
after map generation.
The saved generationRandom state is restored and verified; entity/object collections are
restored by a later independent stage.

## Side-effect boundary

The factory scope restores current-location identity, music, mine mushroom-level bookkeeping,
the Desert Festival depth tracker, Calico Egg rating, and Volcano set-piece scratch data.
It never reads, replaces, advances, or rewinds Game1.random.

The module is not packaged into the main mod and is not integrated into any save/load path.

## Android .NET 9 Random contract

The 2026-12-27 runtime extraction reassembled Android System.Private.CoreLib.dll
(SHA-256 7597d5031c9176511fd79589216cdd355fbb01b1a5c6eceecc10056e37662912).
Its System.Random(int) constructor selects Net5CompatSeedImpl with the CompatPrng
subtractive state; parameterless System.Random selects XoshiroImpl with four mutable
64-bit words. The adapter supports both layouts and rejects ThreadSafeRandom/Random.Shared
and any unknown runtime type instead of serializing the global gameplay RNG.

## Current-floor capture contract

`DungeonFloorSnapshotCapture.CaptureCurrentFloor` is a read-only, autonomous capture entry point. The caller must supply both the game current location and the farmer current-location name; mismatched or missing identities fail closed. Ordinary locations return no dungeon snapshot. Generated MineShaft and VolcanoDungeon locations capture only their exact floor identity, factory selector fields, base-map dimensions, and the complete local per-floor System.Random state. The method does not enumerate cached floors, register locations, mutate map/entity collections, or read/rewind Game1.random. It does not claim to capture mutable map tiles or entity payloads; those remain separate contracts and full round-trip is still incomplete.
