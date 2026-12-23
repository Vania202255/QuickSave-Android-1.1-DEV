# Known Limitations — QuickSave Android 1.5.1 development

Status: active development branch `quicksave-1.5.1-dungeon-state-dto`. PROJECT_COMPLETE: NO. Do not publish an install candidate yet.

## Blocking correctness gaps

- **Generated dungeon capture is observational only.** `DungeonStateCapture` records a DTO, but `DynamicLocationSnapshot.SerializeSidecar` intentionally throws whenever generated mine/volcano floors are present. This is fail-closed: it prevents committing a snapshot which QuickLoad cannot faithfully restore.
- **Dungeon DTO apply/rollback is not implemented.** `RestoreFromSidecar` validates schema, save ID, game version and floor identity, then refuses to apply. No generated-floor map/entity restoration is currently available.
- **Full dungeon payload coverage is incomplete.** Item serialization, inventory graphs, monster/NPC net state and AI, all mod-specific payload contracts, tile transform semantics, and a base-map fingerprint are not fully implemented or runtime-verified.
- **No Android runtime validation of this branch.** CI/offline tests do not prove a live Stardew 1.6.15.3 / SMAPI Android 4.3.2.5 save/load round trip.
- **Exact target reference assemblies are required.** The GitHub workflow currently builds against the checked-in reference set and runs offline logic tests; device-side behavior remains unproven.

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
