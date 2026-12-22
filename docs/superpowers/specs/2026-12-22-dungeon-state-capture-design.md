# QuickSave 1.4.6 — Dungeon State Capture Design

## Intent
Make mid-session saves in generated, the regular Mines, Skull Cavern (floors 1–120), and Volcano Dungeon verifiable at the location-state level, not only by XML root and dynamic location names. Detect missing or altered floors, placed objects, loot, monsters, and location state before a generation is committed.

## Goals
- Capture a deterministic, read-only fingerprint for each serialized location.
- Include generated MineShaft and VolcanoDungeon instances already discovered by DynamicLocationSnapshot, plus ordinary and modded Game1.locations.
- Fingerprint map identity and stable serialized entity state: objects/items, terrain features, resource clumps, large terrain features, characters/monsters, and furniture where present.
- Treat transient Debris separately: GameLocation.debris is XmlIgnore in the inspected game source, so it cannot be claimed as preserved by the vanilla XML round-trip. A dedicated safe sidecar capture/restore must be implemented and tested before dropped ground loot is included in the guarantee.
- Compare the live pre-serialization fingerprint with the deserialized round-trip world.
- Fail closed on a verified mismatch; never rotate active/previous generations on a failed snapshot.
- Log full exception stack traces and per-location mismatch details.
- Preserve FTM sidecar lifecycle and restore extracted FTM objects before SavedEvent.
- Remain Android/SMAPI 4.3.2.5 compatible, use no Harmony, and add no paid dependency.

## Non-goals
- Do not create a second independent copy of the dungeon world or manually respawn monsters/items.
- Do not mutate live locations, move the player, regenerate maps, or bypass XML round-trip validation.
- Do not promise arbitrary third-party runtime type support until type audit and round-trip prove it.
- Do not change vanilla saves, 1.1 baseline, 1.4.4 branch, or other Mods folders.

## Approaches
1. Duplicate the whole dungeon graph into a second save format — rejected because it duplicates vanilla serialization and creates a second restoration authority.
2. Trust vanilla XML without state-level comparison — rejected because it cannot detect lost entities after serialization.
3. Keep vanilla XML authoritative and add a deterministic read-only state manifest plus round-trip comparison — selected because it checks preservation without inventing a second world format.

## Architecture
DynamicLocationSnapshot remains responsible for enumerating generated MineShaft levels and VolcanoDungeon levels. A new LocationStateSnapshot captures a stable per-location manifest from live instances and from the deserialized SaveGame.locations. It records map identity and counts/fingerprints for supported entity collections. GenerationSummary and GenerationFiles persist the manifest/digest as integrity metadata. A mismatch aborts before generation commit; previous generations remain untouched. Save exceptions log Exception.ToString().

## Constraints
- Game target: Stardew Valley Android 1.6.15.3 build 26177.
- SMAPI target: Android 4.3.2.5.
- .NET target: 9.0.
- Keep each mod in its own folder; never replace the Mods directory.
- No Harmony, paid tools, external runtime services, or changes to main/1.1/1.4.4.
- CI/offline tests are not Android runtime proof; device tests remain required.

## Acceptance
- Unit tests prove stable ordering, empty/null collection handling, and mismatch detection.
- CI compiles against checked-in Android reference assemblies and all offline tests pass.
- Package contains only QuickSave/manifest.json, QuickSave.dll, QuickSave/i18n/* and build info.
- Android testing on a copied save confirms save/load in regular Mines, Skull Cavern floors 1–120, and Volcano Dungeon; reports same floor, player position, objects/loot, and monster state after load.