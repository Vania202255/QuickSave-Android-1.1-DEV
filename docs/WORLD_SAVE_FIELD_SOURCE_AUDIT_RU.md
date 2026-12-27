# World Save — source field audit (Stardew Valley 1.6.15.3)

Date: 2026-12-27  
Repository: \`Vania202255/QuickSave-Android-1.1-DEV\`  
Branch: \`feat/dungeon-entity-stable-identity\`

## Evidence

Exact game assembly: Stardew Valley 1.6.15.3.

- Vanilla \`SaveGame.getSaveEnumerator.MoveNext\`: 84 SaveGame field assignments.
- Adapter \`BuildSaveGame\` + \`CopyTutorialState\`: 84 assignments.
- Missing fields: 0.
- Extra fields: 0.
- CI [52140419467](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52140419467): SUCCESS; 171 offline tests passed, 0 failed; adapter build, Android assembly extractor, whitespace and Game API probe passed.

The exact-patch Game API probe now checks the RHS source anchors for all 84 vanilla/adapter assignments, including the three TutorialManager fields and the null-guarded weddingsToday copy. It verifies the capture method's temporary Farmer metadata writes are restored in a finally block, that StartVanillaLoad rejects empty/dot-only/traversal names and calls the exact vanilla SaveGame.Load(name, false, false) overload without file operations, and that the post-load state reader sources identity, metadata and location manifest from the live game. It also verifies the exact farmhandData.Values serialization source is audited. This is IL/source provenance evidence; it is not a live world-state value comparison.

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

The adapter recursively traverses this graph and `NetField.Value` with a shared reference-identity visited set, a depth limit of 64 and a 100,000-node limit. In addition, every reached Stardew-owned object is traversed through its public non-XmlIgnore fields and public writable/collection properties. NonSerialized and XmlIgnore fields are skipped. Unknown assemblies, missing private NetFields storage, getter/enumerator failures and limit overflow fail closed. The traversal is read-only.

The scan roots include `Game1.netWorldState.Value`, `FarmerTeam`, `Game1.options`, `Game1.splitscreenOptions`, `Game1.bannedUsers`, `Game1.CustomData`, `Game1.worldStateIDs`, `Game1.dishOfTheDay`, `Game1.weddingToday`, `MineShaft.permanentMineChanges`, all locations and the farm shipping bin. Farmer auditing includes both `Game1.getAllFarmers()` and the exact `NetWorldState.farmhandData.Values` sequence used by vanilla `SaveGame.farmhands`, so disconnected/offline farmhands are not omitted. Explicit serialized members outside the NetFields graph are also checked: `GameLocation.animals`, `HoeDirt.crop`, `FarmHouse.fridge`, `Building.buildingChests`, `Chest.lastInputItem`/`separateWalletItems`, `StorageFurniture.heldItems`/`lastInputItem`, Farmer lost items and quest log, FarmerTeam global inventories/grange display/luau ingredients/movie invitations/announced sleeping farmers/synchronized shop stock, `SpecialOrder.objectives`, and `NPC.DirectionsToNewLocation`. `GameLocation.NetFields` is XmlIgnore in the target runtime, so its serialized collections are audited explicitly.

## Remaining verification

- No automated semantic comparison of every runtime field value exists yet. The 84 exact IL source anchors and reviewed mapping rules still need a live game-state fixture.
- Recursive NetFields and generic public serialized-member traversal now cover the reachable Stardew-owned object graph. The 31-type public-member inventory remains as an exact-runtime regression inventory; a live fixture is still needed to verify the graph roots and values against actual game state.
- Location validation now tolerates a map that was unloaded at capture becoming loaded during normal startup. If a map was fingerprinted at capture, it must still be loaded and match its path and fingerprint after restore. Fingerprints cover xTile structure/properties/tiles/animated frames, not raw texture pixels; texture-only Content Patcher changes and maps unloaded at capture remain unverified.
- An isolated TEST-ONLY SMAPI runtime probe now exists. It performs manual in-memory capture and self-preflight only, with no lifecycle subscriptions or file writes. Latest package artifact ID `17988226060`; ZIP SHA-256 `f0f1d39c690ddf29eb714cab5f36870e170d0717ab20587ef662cc3e4d33143e4`. Android capture acceptance and host-driven vanilla SaveGame.Load round-trip remain unverified; Linux CI is not Android runtime acceptance.

Do not wire this adapter into QuickSaveCore, ModEntry, SaveService, or the game lifecycle before all independent cores are complete.
