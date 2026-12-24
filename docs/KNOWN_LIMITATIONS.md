# Known Limitations — QuickSave Android 1.5.1 development

Status: active development branch `feat/dungeon-entity-stable-identity`. PROJECT_COMPLETE: NO. Do not publish an install candidate yet.

## Blocking correctness gaps

- **Dungeon snapshot scope is one floor only.** QuickSave now captures exactly `Game1.currentLocation` when it is a generated MineShaft or VolcanoDungeon. Other active/cached mine and volcano floors are excluded from the DTO and dungeon audit. A sidecar with zero or multiple floors, or a floor name that differs from the player's current floor, is rejected. QuickLoad invalidates only the selected saved floor's cache entry; other active floor instances are retained. This is a source-level scope guarantee, not yet an Android runtime proof.
- **Single-floor DTO restore is only partially implemented.** RestoreFromSidecar recreates only the floor named by the one-floor sidecar, preflights map/scalar/entity state, and transactionally applies supported map deltas, mine/volcano mutable state, mine RNG state, and narrow allow-listed entity payload deltas. Exact vanilla adapters cover Warp destination/flags and transactional Warp collection membership/order, InteriorDoor open state (with unchanged source/tile-reference checks and a pre-mutation guard against replacing a retained door tile), alongside existing object, HoeDirt, ResourceClump, Grass, Tree, BreakableContainer, Bush and DwarfGate handling. Unknown types, unsupported payload changes, non-Warp collection-membership differences, or scalar differences are rejected before mutation. Entity creation/removal is enabled only for exact vanilla Warp entries; other collection mutations remain disabled.
- **Full dungeon payload coverage is incomplete.** Chests and nested item/inventory graphs, characters/monsters and their network/AI state, furniture, debris, FruitTree/GiantCrop, SVE/FTM-specific entities, some pending events, tile transform semantics, and a base-map fingerprint are not fully implemented or runtime-verified. Dictionary capture now enumerates Stardew Pairs views and preserves exact InteriorDoor field references; this improves inventory accuracy but does not itself make unsupported types restorable.
- **No Android runtime validation of this branch.** CI run [51683296110](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51683296110) succeeded on code commit `18654df160591e2572c7ae3e60e2716e13af6dfd`: build succeeded, 100 offline tests passed, 0 failed. This validates compilation of the Warp collection adapter and pure planner/payload tests; it does not execute the live `NetObjectList<Warp>` mutation path. This proves source compilation and pure logic tests only, not a live Stardew 1.6.15.3 / SMAPI Android 4.3.2.5 QuickSave → QuickLoad round trip. The user's Android 16 storage access issue remains a device-test blocker.
- **Factory rollback is bounded.** The factory transaction restores known game caches and RNG references, but cannot guarantee rollback of every arbitrary mod/world side effect triggered by factory generation.
- **Exact target reference assemblies are required.** The GitHub workflow builds against the checked-in reference set and runs offline logic tests; device-side behavior remains unproven.

## Implemented source-level safeguards

- Generated-floor DTOs use a versioned JSON sidecar contract, separate from the historical XML sidecar format. Generation build/verification checks DTO schema, save unique ID, game version, floor names and mine/volcano counts.
- Historical XML sidecars retain a separate legacy validation path; new JSON DTO sidecars are never parsed as XML.
- Dungeon DTO application is deferred from SMAPI `SaveAddedLocations` to `SaveLoadedLocations`. The saved floor is selected by the persisted `RuntimeState.LocationName`, not `Game1.currentLocation`: Stardew's load enumerator doesn't assign the new `Game1.currentLocation` until later than the `SaveLoadedLocations` stage. The post-load audit resolves exactly one target instance by its saved name from `Game1.locations`/the matching active cache, and ignores a stale pre-load `currentLocation` reference.
- Active/previous generation transaction, integrity checks, staging ownership, rollback, FTM sidecar manifest and quarantine logic remain in the current source branch.
- Unknown or incomplete restore data must remain fail-closed; do not convert a partial snapshot into a claimed full restore.

## Compatibility and environment limits

- FTM 1.26.1 sidecar lifecycle still requires real device tests with the user's FTM/SVE/Grandpa's Farm setup.
- Content Patcher map edits and third-party mod data can change the runtime map and object graph. Compatibility must be checked against the exact active content/mod set.
- Android 16 scoped-storage behavior and export to Downloads must be tested on the target phone; Termux visibility of `Android/data` is not proof that SMAPI's app-specific files are missing.
- Do not replace or reorganize the user's Mods folder. Each mod stays in its own subfolder.

## Release gates

1. Complete safe restore for exactly one current floor at a time (mine, Skull Cavern, or volcano), with no mutation of other cached floors.
2. Add rollback DTO capture and prove rollback after an injected failure at each apply phase.
3. Verify exact tile map state, doors/ladders/switches, objects, terrain, debris, monsters, player location/position and relevant modData for the selected floor.
4. Test switching floors between snapshots: each generation must contain only its own current-floor DTO and QuickLoad must target only that floor.
5. Verify FTM/SVE/Grandpa's Farm and Content Patcher interactions on Android.
6. Verify vanilla save remains untouched and ordinary saving after QuickLoad still targets the original save.
7. Run the complete Android R1–R12 acceptance suite; publish only if all required cases pass or are explicitly documented as unsupported.
