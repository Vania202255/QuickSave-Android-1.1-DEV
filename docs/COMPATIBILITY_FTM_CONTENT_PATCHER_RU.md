# QuickSave compatibility notes: Farm Type Manager and Content Patcher

Status: source review completed; runtime validation on Android is still required.

## Farm Type Manager (FTM)

Official FTM v1.26.1 source reviewed (release targets Stardew Valley 1.6.15):
- [QuickSave API contract](https://github.com/Esca-MMC/FarmTypeManager/blob/1.26.1/FarmTypeManager/Events/Compatibility/QuickSave/EnableQuickSave.cs)
- [FTM Saving event](https://github.com/Esca-MMC/FarmTypeManager/blob/1.26.1/FarmTypeManager/Events/Saving.cs)
- [FTM Saved event](https://github.com/Esca-MMC/FarmTypeManager/blob/1.26.1/FarmTypeManager/Events/Saved.cs)
- [FTM DayStarted handler](https://github.com/Esca-MMC/FarmTypeManager/blob/1.26.1/FarmTypeManager/Events/DayStarted.cs)

### Confirmed behavior

1. FTM obtains `DLX.QuickSave` through SMAPI's mod registry during `GameLaunched`.
2. FTM subscribes to QuickSave's `SavingEvent` and `SavedEvent`.
3. While `IsSaving` or `IsLoading` is true, FTM adds the `_QuickSave` suffix to its own save-data filename.
4. `SavingEvent` calls FTM's pre-save routine. It clears transient spawn/monster tracking, processes protected-spawn expiration, writes sidecars for the entries in its active `FarmDataList`, and removes managed objects from the live world for the vanilla XML snapshot.
5. `SavedEvent` calls FTM's post-save routine and respawns protected objects.
6. On load, FTM selects the QuickSave sidecar through `IsLoading`; its `DayStarted` handler loads data and restores protected spawns. It intentionally avoids the normal 6:00 AM timed-spawn pass during QuickLoad.
7. FTM runs `DayStarted` at low event priority so Content Patcher token updates and other earlier handlers can complete first.
8. QuickSave's post-DayStarted monitor runs after the low-priority FTM handler and performs a second read-only dungeon audit, so the comparison sees FTM-managed spawns after FTM has reloaded its `_QuickSave` data.

### QuickSave requirements

- Raise the FTM save event before extracting/serializing the vanilla world.
- Treat installed FTM manifests as candidate owners, not as proof that every content pack is active for this farm. Capture only exact current-save `*_QuickSave_SaveData.save` files freshly written during `SavingEvent`; the captured owner set is the active `FarmDataList` set. A missing or unchanged sidecar for an active owner makes the save fail closed.
- Do not mix stale files from previous staging names or another save slot.
- Restore the sidecar bytes before starting the vanilla load and keep `IsLoading` true through SMAPI's load stages and `DayStarted`.
- When FTM is loaded and sidecar snapshots are enabled, abort the save if the Mods root or FTM owner manifests cannot be discovered, if FTM is not actually loaded despite FTM manifests being present, or if no `SavingEvent` subscriber is registered.
- On load, keep the installed-manifest set for stale-file quarantine, but verify completeness against the active runtime owner set after FTM's low-priority `DayStarted` handler has reloaded `FarmDataList` (after Content Patcher token updates). The version-aware resolver reads `FarmTypeManager.ModEntry+Utility.FarmDataList` and maps each `FarmData.Pack.Manifest.UniqueID` to its installed manifest path; `Pack == null` maps to the FTM mod's own manifest folder. If the runtime shape, manifest mapping, or active owner set cannot be resolved, report partial rather than guessing.
- Do not claim FTM completeness when FTM is not loaded, active-owner resolution fails, expected sidecars are absent/incomplete, or restored bytes fail hash verification.
- FTM sidecars describe FTM-managed protected spawns and related trackers. They are not a complete serialization of every monster's live AI, health, or every world object.
- FTM-assembly entities are excluded from the independent dungeon DTO/fingerprint because FTM removes and restores them through its own `_QuickSave` sidecar. The dungeon audit is repeated after FTM's low-priority `DayStarted` handler; FTM completeness is still assessed separately from the dungeon DTO.

The current QuickSave implementation parses only the root `UniqueID` and direct `ContentPackFor.UniqueID` fields from each manifest (not arbitrary dependency fields), captures only the exact expected sidecar filename, stores bytes with size/SHA-256 metadata, and verifies restoration. The active-owner resolver is read-only reflection against FTM 1.26.1; any unrecognized runtime shape fails closed. All installed candidate folders remain eligible for safe stale-sidecar quarantine, while only active owners participate in the completeness comparison. Offline regression coverage now models the user's three-owner layout (FarmTypeManager, SVE [FTM], and Grandpa's Farm [FTM]), stores all three sidecars in one generation, restores them together, and verifies rollback. It also confirms that an unrelated mod mentioning FTM in `Dependencies` and a Content Patcher pack are not classified as FTM owners. Offline regression tests cover the distinction between installed-but-inactive packs and newly active unsaved packs. This fixture is not a substitute for the Android in-game test.

## Content Patcher

Official source reviewed:
- [Content Patcher source](https://github.com/Pathoschild/StardewMods/tree/develop/ContentPatcher)
- [Content Patcher author guide](https://github.com/Pathoschild/StardewMods/blob/develop/ContentPatcher/docs/author-guide.md)
- [SMAPI content asset API](https://github.com/Pathoschild/SMAPI/tree/develop/src/SMAPI/Events)

### Confirmed behavior and integration boundary

Content Patcher applies content-pack changes to game assets (including maps, data, images, and custom locations) through SMAPI's content pipeline. It is not an FTM-style mid-day sidecar owner and should not be treated as one by QuickSave.

QuickSave logs whether `Pathoschild.ContentPatcher` and `Esca.FarmTypeManager` are loaded at `GameLaunched`. The live FTM runtime status is also checked at save/load time: a save with enabled FTM snapshots is refused if FTM is loaded but its owner manifests or Mods root cannot be resolved; a load with owner manifests but no loaded FTM runtime is reported partial. This prevents a sidecar-only restore from being mislabeled as full FTM compatibility. QuickSave must not attempt to serialize Content Patcher's internal token/cache state, invalidate its assets, or force a global Content Patcher reload during snapshot creation. The game and SMAPI content pipeline remain responsible for loading and propagating edited map assets. QuickSave should preserve the vanilla location graph and avoid constructing generated MineShaft/VolcanoDungeon objects outside the normal map initialization lifecycle.

FTM's low-priority `DayStarted` ordering is intentional: Content Patcher and other mods can update tokens before FTM reloads spawn data. QuickSave must preserve this event order.

## Required Android test matrix

1. Regular Mines: save/load on the same floor; verify player tile, ladders, objects, stones, monsters, and map state.
2. Skull Cavern: test floors 1, 10, 50, 100, and 120; verify the internal generated-level name and the actual floor are consistent.
3. Volcano Dungeon: test ordinary floors and Caldera; verify map tilesheets and doors/switches after load.
4. FTM: verify every active `FarmDataList` owner produces its own expected sidecar, and that sidecar count, size, and SHA-256 match after restore; also verify installed-but-inactive packs do not force a partial result.
5. Content Patcher: run with the user's installed SVE/Grandpa's Farm content packs; verify no manual asset reload or map reinitialization is performed by QuickSave.
6. Debris: separately verify dropped items on the ground. Vanilla `GameLocation.debris` is not part of the normal XML save graph, so a successful vanilla XML round-trip alone does not prove debris persistence.

## Verification labels

- `FULL_WORLD_GRAPH_VERIFIED`: the isolated world-graph round-trip completed and the captured manifest matched.
- `PARTIAL_XML_AND_FARMER_ONLY`: generated dungeon world-graph deserialization was intentionally skipped because the vanilla map/tilesheet initialization context is unavailable. This is not proof that the dungeon world graph round-trips.
- Android runtime status must be reported separately from offline build/test status.
