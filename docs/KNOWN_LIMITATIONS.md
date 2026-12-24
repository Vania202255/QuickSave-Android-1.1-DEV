# Known Limitations — QuickSave Android 1.5.1 development

Status: active development branch `feat/dungeon-entity-stable-identity`. PROJECT_COMPLETE: NO. Do not publish an install candidate yet.

## Blocking correctness gaps

- **Generated dungeon save remains deliberately fail-closed.** `DungeonStateCapture` can produce and validate a DTO, but `DynamicLocationSnapshot.SerializeSidecar` still throws whenever generated mine/volcano floors are present. This prevents committing a snapshot which has not passed the full restore-coverage gate.
- **Dungeon DTO restore is only partially implemented.** RestoreFromSidecar uses vanilla factories, preflights map/scalar/entity state, and transactionally applies supported map deltas, mine/volcano mutable state, mine RNG state, and narrow allow-listed entity payload deltas. Exact vanilla adapters now cover Warp destination/flags and InteriorDoor open state (with unchanged source/tile-reference checks and a pre-mutation guard against replacing a retained door tile), alongside existing object, HoeDirt, ResourceClump, Grass, Tree, BreakableContainer and DwarfGate handling. Unknown types, unsupported payload changes, collection-membership differences, or scalar differences are rejected before mutation. General entity creation/removal is not enabled in the live restore path.
- **Full dungeon payload coverage is incomplete.** Chests and nested item/inventory graphs, characters/monsters and their network/AI state, furniture, debris, FruitTree/GiantCrop, SVE/FTM-specific entities, some pending events, tile transform semantics, and a base-map fingerprint are not fully implemented or runtime-verified. Dictionary capture now enumerates Stardew Pairs views and preserves exact InteriorDoor field references; this improves inventory accuracy but does not itself make unsupported types restorable.
- **No Android runtime validation of this branch.** Latest CI at 95c474e9a7fe014cc35c9517ae88130fefdaf04a compiled with 0 warnings / 0 errors and passed 94 offline tests. This does not prove a live Stardew 1.6.15.3 / SMAPI Android 4.3.2.5 save/load round trip.
- **Factory rollback is bounded.** The factory transaction restores known game caches and RNG references, but cannot guarantee rollback of every arbitrary mod/world side effect triggered by factory generation.
- **Exact target reference assemblies are required.** The GitHub workflow builds against the checked-in reference set and runs offline logic tests; device-side behavior remains unproven.

## Implemented source-level safeguards

- Generated-floor DTOs use a versioned JSON sidecar contract, separate from the historical XML sidecar format. Generation build/verification checks DTO schema, save unique ID, game version, floor names and mine/volcano counts.
- Historical XML sidecars retain a separate legacy validation path; new JSON DTO sidecars are never parsed as XML.
- Dungeon DTO application is deferred from SMAPI `SaveAddedLocations` to `SaveLoadedLocations`. SMAPI documents the earlier stage as location instances added but saved location data not yet restored; applying at that earlier point would be overwritten by vanilla deserialization.
- Active/previous generation transaction, integrity checks, staging ownership, rollback, FTM sidecar manifest and quarantine logic remain in the current source branch.
- Unknown or incomplete restore data must remain fail-closed; do not convert a partial snapshot into a claimed full restore.

## Compatibility and environment limits

- FTM 1.26.1 sidecar lifecycle still requires real device tests with the user's FTM/SVE/Grandpa's Farm setup.
- Content Patcher map edits and third-party mod data can change the runtime map and object graph. Compatibility must be checked against the exact active content/mod set.
- Android 16 scoped-storage behavior and export to Downloads must be tested on the target phone; Termux visibility of `Android/data` is not proof that SMAPI's app-specific files are missing.
- Do not replace or reorganize the user's Mods folder. Each mod stays in its own subfolder.

## Release gates

1. Implement and test DTO restore for a single mine floor with a factory-created target map.
2. Add rollback DTO capture and prove rollback after an injected failure at each apply phase.
3. Verify exact tile map state, doors/ladders/switches, objects, terrain, debris, monsters, player location/position and relevant modData.
4. Extend to multiple mine floors, Skull Cavern and Volcano Dungeon.
5. Verify FTM/SVE/Grandpa's Farm and Content Patcher interactions on Android.
6. Verify vanilla save remains untouched and ordinary saving after QuickLoad still targets the original save.
7. Run the complete Android R1–R12 acceptance suite; publish only if all required cases pass or are explicitly documented as unsupported.
