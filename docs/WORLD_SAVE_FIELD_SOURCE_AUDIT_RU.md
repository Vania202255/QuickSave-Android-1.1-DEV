# World Save — source field audit (Stardew Valley 1.6.15.3)

Date: 2026-12-26  
Repository: \`Vania202255/QuickSave-Android-1.1-DEV\`  
Branch: \`feat/dungeon-entity-stable-identity\`

## Evidence

Exact game assembly: Stardew Valley 1.6.15.3.

- Vanilla \`SaveGame.getSaveEnumerator.MoveNext\`: 84 SaveGame field assignments.
- Adapter \`BuildSaveGame\` + \`CopyTutorialState\`: 84 assignments.
- Missing fields: 0.
- Extra fields: 0.
- CI [51972426394](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51972426394): SUCCESS; 174 offline tests passed, 0 failed; adapter build 0 warnings, 0 errors; exact 1.6.15.3 NetFields/dictionary wrapper probe passed.

The Game API probe emits instruction windows for each vanilla and adapter assignment. This is exact-patch IL evidence; it is not a live world-state value comparison.

## Reviewed source rules

### Direct state mapping

The adapter mirrors vanilla sources for player/farmhands, season/date/year, weather flags, team order lists, shipping bin, farm type, Junimo Kart scores, mine state, world-state counters, options, custom data, weather, bundles, raccoon state, permission flags and tutorial manager state.

The adapter uses the same field types observed in the exact assembly, including:
- \`SaveGame.locations\`: \`List<GameLocation>\`
- \`SaveGame.farmhands\`: \`List<Farmer>\`
- \`SaveGame.broadcastedMail\`: \`HashSet<string>\`
- \`SaveGame.weddingsToday\`: \`List<long>\`
- \`SaveGame.raccoonBundles\`: \`bool[]\`
- \`SaveGame.globalInventories\`: \`SaveablePair<string, Item[]>[]\`
- \`SaveGame.farmerFriendships\`: \`SaveablePair<FarmerPair, Friendship>[]\`

### Intentional and fail-closed differences

1. **locations** — vanilla creates SaveGame.locations from Game1.locations. The adapter preserves that exact source list but excludes generated MineShaft/Volcano floors reserved for Dungeon Engine. It does not append currentLocation or farm. Nested Building.indoors locations are separately traversed for coverage and the location/map manifest; Building.indoors is NetRef<GameLocation> and is not XmlIgnore.
2. **globalInventories** — vanilla first removes entries where Inventory.HasAny() is false, then converts remaining inventories to Item arrays. Adapter applies the same HasAny predicate to a temporary dictionary, preserving the original dictionary comparer and order; it does not mutate live FarmerTeam state. Null NetRefs/Inventory values fail closed.
3. **weddingsToday** — vanilla copies Game1.weddingsToday to a List<long>. Adapter copies the same source and rejects null rather than silently substituting an empty list.
4. **farmerFriendships** — vanilla unwraps NetRef<Friendship>.Value. Adapter does the same through a temporary dictionary and rejects null entries rather than dropping friendship records.
5. **lastAppliedSaveFix** — exact vanilla IL writes constant 100; adapter writes 100.
6. **hasApplied1_3_UpdateChanges / hasApplied1_4_UpdateChanges** — exact vanilla IL writes true; adapter writes true.
7. **tutorialData / showTutorials / shopLocationsVisited** — adapter reads the same TutorialManager instance, completed-tutorial list and manager fields; reflection failures reject capture.

## Recursive NetFields and runtime member coverage

The exact 1.6.15.3 probe confirms:
- `NetFields.fields` is an enumerable private collection of `INetSerializable`.
- `NetRef<Inventory>` and `NetList<MovieInvitation>` enumerate their contained values.
- `NetLongDictionary<Inventory>` enumerates `SerializableDictionary<long,Inventory>`, which in turn enumerates `KeyValuePair<long,Inventory>`.

The adapter recursively traverses this graph and `NetField.Value` with a shared reference-identity visited set, a depth limit of 64 and a 100,000-node limit. Unknown assemblies, missing private NetFields storage, getter/enumerator failures and limit overflow fail closed. The traversal is read-only.

Explicit serialized members outside the NetFields graph are also checked: `GameLocation.animals`, `HoeDirt.crop`, `FarmHouse.fridge`, `Building.buildingChests`, `Chest.lastInputItem`/`separateWalletItems`, `StorageFurniture.heldItems`/`lastInputItem`, Farmer lost items and quest log, FarmerTeam global inventories/grange display/luau ingredients/movie invitations/announced sleeping farmers/synchronized shop stock, `SpecialOrder.objectives`, and `NPC.DirectionsToNewLocation`. `GameLocation.NetFields` is XmlIgnore in the target runtime, so its serialized collections are audited explicitly.

## Remaining verification

- No automated semantic comparison of every runtime field value exists yet. Assignment/source-context evidence and manual mapping review are not a substitute for a live fixture.
- Recursive NetFields and known object-bearing collection coverage is implemented. Remaining work is to finish the public non-NetFields serialized member audit and prove semantic source-value equivalence with live fixtures.
- xTile map fingerprint validates already-loaded map structure/properties/tiles and animated frame state. It does not hash raw texture pixels; texture-only Content Patcher changes and maps unloaded at capture are not content-verified.
- Android capture and host-driven vanilla SaveGame.Load round-trip remain blocked pending device acceptance.

Do not wire this adapter into QuickSaveCore, ModEntry, SaveService, or the game lifecycle before all independent cores are complete.
