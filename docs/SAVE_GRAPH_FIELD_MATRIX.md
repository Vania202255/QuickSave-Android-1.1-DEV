> **Актуальный статус нового World Save Engine (28.12.2026):** этот исторический field matrix относится к старому `src/Core/SnapshotBuilder.cs` и не является единственным источником истины для автономного ядра `modules/WorldSave`. Для нового ядра точный runtime audit на Stardew Valley 1.6.15.3 / SMAPI 4.3.2.5 подтвердил 84/84 назначений non-NetFields полей и четыре явных legacy exclusions; CI #422 — 184/184 PASS. Текущий Map Manifest использует точный SaveGame location graph из Game1.locations плюс вложенные Building.indoors, совместимый composite fingerprint WSMF2 и metadata-only audit уже загруженных текстур. Подробности: `modules/WorldSave/README_RU.md` и `reports/WORLD_SAVE_ENGINE_STAGE2_20261228_RU.md`. Таблица ниже сохранена как исторический аудит прежнего SnapshotBuilder.

# Save Graph Field Matrix — Stardew Valley Android 1.6.15.3 (build 26177 target)

Sources of truth used for this matrix:

- The original 88-member field map was derived from the decompiled Stardew Valley 1.6.15.2 Android `SaveGame` serializer.
- Current `lib/` reference assemblies are documented in `lib/REFERENCE_DLLS_VERSION.txt` as Stardew Valley Android **1.6.15.3 build 26177** and SMAPI Android **4.3.2.5**.
- The 1.4.1 branch compiles against those exact 1.6.15.3 references; this confirms referenced members and method signatures compile, but does not by itself re-derive the complete XML serializer member count.
- `src/Core/SnapshotBuilder.cs`, `src/Core/DynamicLocationSnapshot.cs`, and `src/Core/TypeAudit.cs` are the current snapshot/audit implementation.

**Version caveat:** the 88-member count and original mapping remain based on the 1.6.15.2 decompilation until the 1.6.15.3 serializer is independently re-dumped. The current target assemblies are 1.6.15.3 build 26177; no claim is made that the 1.6.15.2 serializer count has been freshly revalidated. Reflection-based members (`FarmerTeam.allowChatCheats`, `FarmerTeam.hasDedicatedHost`, `TutorialManager`) fail the save closed if missing.

## 1. `<SaveGame>` members (88 serialized; 84 mapped, 4 legacy excluded)

| # | Member | Snapshot source in `SnapshotBuilder.cs` | Status |
|---:|---|---|---|
| 1 | `player` | `Game1.player` | mapped |
| 2 | `farmhands` | `Game1.netWorldState.Value.farmhandData.Values` | mapped |
| 3 | `locations` | `DynamicLocationSnapshot.BuildVanillaSaveLocations()` (all ordinary `Game1.locations`, excluding generated MineShaft/VolcanoDungeon caches) + exactly the current generated player floor from `BuildLiveLocations()` (reference-deduplicated) | mapped in 1.4.1 |
| 4 | `currentSeason` | `Game1.currentSeason` | mapped |
| 5 | `samBandName` | `Game1.samBandName` | mapped |
| 6 | `elliottBookName` | `Game1.elliottBookName` | mapped |
| 7 | `obsolete_mailbox` | — | legacy, excluded (`player.mailbox` is the live mailbox on `Farmer`) |
| 8 | `broadcastedMail` | `new HashSet<string>(team.broadcastedMail)` | mapped |
| 9 | `constructedBuildings` | `new HashSet<string>(team.constructedBuildings)` | mapped |
| 10 | `worldStateIDs` | `Game1.worldStateIDs` | mapped |
| 11 | `lostBooksFound` | `netWorldState.Value.LostBooksFound` | mapped |
| 12 | `goldenWalnuts` | `netWorldState.Value.GoldenWalnuts` | mapped |
| 13 | `goldenWalnutsFound` | `netWorldState.Value.GoldenWalnutsFound` | mapped |
| 14 | `miniShippingBinsObtained` | `netWorldState.Value.MiniShippingBinsObtained` | mapped |
| 15 | `mineShrineActivated` | `team.mineShrineActivated.Value` | mapped |
| 16 | `skullShrineActivated` | `team.skullShrineActivated.Value` | mapped |
| 17 | `goldenCoconutCracked` | `netWorldState.Value.GoldenCoconutCracked` | mapped |
| 18 | `parrotPlatformsUnlocked` | `netWorldState.Value.ParrotPlatformsUnlocked` | mapped |
| 19 | `farmPerfect` | `team.farmPerfect.Value` | mapped |
| 20 | `foundBuriedNuts` | `netWorldState.Value.FoundBuriedNuts.ToList()` | mapped |
| 21 | `checkedGarbage` | `netWorldState.Value.CheckedGarbage.ToList()` | mapped |
| 22 | `visitsUntilY1Guarantee` | `netWorldState.Value.VisitsUntilY1Guarantee` | mapped |
| 23 | `shuffleMineChests` | `netWorldState.Value.ShuffleMineChests` | mapped |
| 24 | `dayOfMonth` | `Game1.dayOfMonth` | mapped |
| 25 | `year` | `Game1.year` | mapped |
| 26 | `countdownToWedding` | — | legacy, excluded (current data: `weddingToday`, `weddingsToday`) |
| 27 | `dailyLuck` | `team.sharedDailyLuck.Value` | mapped |
| 28 | `uniqueIDForThisGame` | `Game1.uniqueIDForThisGame` | mapped |
| 29 | `weddingToday` | `Game1.weddingToday` | mapped |
| 30 | `isRaining` | `Game1.isRaining` | mapped |
| 31 | `isDebrisWeather` | `Game1.isDebrisWeather` | mapped |
| 32 | `isLightning` | `Game1.isLightning` | mapped |
| 33 | `isSnowing` | `Game1.isSnowing` | mapped |
| 34 | `shouldSpawnMonsters` | `Game1.spawnMonstersAtNight` | mapped |
| 35 | `hasApplied1_3_UpdateChanges` | `true` | mapped (constant) |
| 36 | `hasApplied1_4_UpdateChanges` | `true` | mapped (constant) |
| 37 | `weddingsToday` | `Game1.weddingsToday?.ToList() ?? new List<long>()` | mapped |
| 38 | `obsolete_stats` | — | legacy, excluded (live stats are on each `Farmer.stats`, including `player`) |
| 39 | `musicVolume` | `Game1.options.musicVolumeLevel` | mapped |
| 40 | `soundVolume` | `Game1.options.soundVolumeLevel` | mapped |
| 41 | `dishOfTheDay` | `Game1.dishOfTheDay` | mapped |
| 42 | `highestPlayerLimit` | `netWorldState.Value.HighestPlayerLimit` | mapped |
| 43 | `moveBuildingPermissionMode` | `(int)team.farmhandsCanMoveBuildings.Value` | mapped |
| 44 | `useLegacyRandom` | `team.useLegacyRandom.Value` | mapped |
| 45 | `allowChatCheats` | reflection: internal `FarmerTeam.allowChatCheats` NetBool value | mapped (fail-closed) |
| 46 | `hasDedicatedHost` | reflection: internal `FarmerTeam.hasDedicatedHost` NetBool value | mapped (fail-closed) |
| 47 | `locationWeather` | `SerializableDictionary<string, LocationWeather>.BuildFrom(netWorldState.Value.LocationWeather.FieldDict, ...)` | mapped |
| 48 | `builders` | `DictionarySaver<string, BuilderData>.ArrayFrom(netWorldState.Value.Builders.FieldDict, ...)` | mapped |
| 49 | `bannedUsers` | `Game1.bannedUsers` via `ToSaveableArray` | mapped |
| 50 | `bundleData` | `netWorldState.Value.BundleData` via `ToSaveableArray` | mapped |
| 51 | `limitedNutDrops` | `DictionarySaver<string, int>.ArrayFrom(team.limitedNutDrops.FieldDict, ...)` | mapped |
| 52 | `latestID` | `(long)Game1.Multiplayer.latestID` | mapped |
| 53 | `options` | `Game1.options` | mapped |
| 54 | `splitscreenOptions` | `Game1.splitscreenOptions` via `ToSaveableArray` | mapped |
| 55 | `CustomData` | `Game1.CustomData` | mapped |
| 56 | `mine_permanentMineChanges` | `MineShaft.permanentMineChanges` via `ToSaveableArray` | mapped |
| 57 | `mine_lowestLevelReached` | `netWorldState.Value.LowestMineLevel` | mapped |
| 58 | `weatherForTomorrow` | `Game1.weatherForTomorrow` | mapped |
| 59 | `whichFarm` | `Game1.GetFarmTypeID()` | mapped |
| 60 | `mine_lowestLevelReachedForOrder` | `netWorldState.Value.LowestMineLevelForOrder` | mapped |
| 61 | `skullCavesDifficulty` | `netWorldState.Value.SkullCavesDifficulty` | mapped |
| 62 | `minesDifficulty` | `netWorldState.Value.MinesDifficulty` | mapped |
| 63 | `currentGemBirdIndex` | `Game1.currentGemBirdIndex` | mapped |
| 64 | `junimoKartLeaderboards` | `team.junimoKartScores` | mapped |
| 65 | `specialOrders` | `team.specialOrders.ToList()` | mapped |
| 66 | `availableSpecialOrders` | `team.availableSpecialOrders.ToList()` | mapped |
| 67 | `completedSpecialOrders` | `team.completedSpecialOrders.ToList()` | mapped |
| 68 | `acceptedSpecialOrderTypes` | `team.acceptedSpecialOrderTypes.ToList()` | mapped |
| 69 | `returnedDonations` | `team.returnedDonations.ToList()` | mapped |
| 70 | `junimoChest` | — | legacy, excluded (live data is `team.globalInventories["JunimoChests"]`, serialized via `globalInventories`) |
| 71 | `shippingBin` | `farm.getShippingBin(Game1.player)` | mapped |
| 72 | `globalInventories` | `team.globalInventories.FieldDict`; entries with null/empty arrays filtered only from the snapshot copy | mapped (copy-only filter) |
| 73 | `collectedNutTracker` | `team.collectedNutTracker.ToList()` | mapped |
| 74 | `farmerFriendships` | `team.friendshipData.FieldDict`; null `NetRef`/`Friendship` entries abort the snapshot (fail-closed, no silent drops) | mapped (fail-closed) |
| 75 | `cellarAssignments` | `team.cellarAssignments.FieldDict` via `DictionarySaver<int, long>.ArrayFrom` | mapped |
| 76 | `timesFedRaccoons` | `netWorldState.Value.TimesFedRaccoons` | mapped |
| 77 | `treasureTotemsUsed` | `netWorldState.Value.TreasureTotemsUsed` | mapped |
| 78 | `perfectionWaivers` | `netWorldState.Value.PerfectionWaivers` | mapped |
| 79 | `seasonOfCurrentRaccoonBundle` | `netWorldState.Value.SeasonOfCurrentRacconBundle` (game's spelling preserved) | mapped |
| 80 | `raccoonBundles` | `netWorldState.Value.raccoonBundles.ToArray()` | mapped |
| 81 | `activatedGoldenParrot` | `netWorldState.Value.ActivatedGoldenParrot` | mapped |
| 82 | `daysPlayedWhenLastRaccoonBundleWasFinished` | `netWorldState.Value.DaysPlayedWhenLastRaccoonBundleWasFinished` | mapped |
| 83 | `lastAppliedSaveFix` | `100` | mapped (constant) |
| 84 | `gameVersion` | `Game1.version` | mapped |
| 85 | `tutorialData` | reflection: `TutorialManager.Instance.getCompletedTutorialsList()` | mapped (fail-closed) |
| 86 | `shopLocationsVisited` | reflection: `TutorialManager.shopLocationsVisited` | mapped (fail-closed) |
| 87 | `showTutorials` | reflection: `TutorialManager.showTheTutorials` | mapped (fail-closed) |
| 88 | `gameVersionLabel` | `Game1.versionLabel` | mapped |

Totals: 88 serialized members; 84 assigned from live state; 4 legacy members (`obsolete_mailbox`, `countdownToWedding`, `obsolete_stats`, `junimoChest`) excluded exactly as vanilla 1.6.15.2's own `getSaveEnumerator` leaves them unset. This matches the historical QS-08 finding ("84/84 fields, empty symmetric difference"). The legacy fields are covered by the T7 Android test (load of old manual saves must not overwrite modern state).

## 2. `<Farmer>` / `SaveGameInfo`

`SnapshotBuilder.Build` serializes `Game1.player` directly with `SaveSerializer.Serialize(writer, player)`, producing a `<Farmer>` root (the vanilla `SaveGameInfo` root — **not** `<SaveGameInfo>`; `GenerationFiles.InfoRootName` and the verifier enforce `Farmer`). `SaveGameInfo` is therefore field-for-field the game's own serialization of the current player object, including inventory, mailbox, stats, friendships, professions, health/energy, skills, buffs, and all other `Farmer` members known to the generated writer.

Temporarily modified live player fields (restored in `finally`, on the game thread, only during snapshot construction):

| Field | Set to | Restored |
|---|---|---|
| `player.saveTime` | `(int)(DateTime.UtcNow - 2012-06-22).TotalMinutes` | prior value |
| `player.gameVersion` | `Game1.version` | prior value |
| `player.gameVersionLabel` | `Game1.versionLabel` | prior value |

No other live game object is mutated by snapshot construction. In particular `GameLocation.cleanupBeforeSave()` is **not** called (it would remove live Junimos, WitchHut NPCs and tents); empty `globalInventories` entries are filtered only in the snapshot array, not in the live team. FTM `Object`s are extracted around serialization by `SaveGraphInspector`, not by `SnapshotBuilder`.

Root checks after serialization: data probe must be Ok with root `SaveGame`; info probe must be Ok with root `Farmer`. Optional `VerifySnapshotRoundTrip` deserializes both with `SaveSerializer.Deserialize<SaveGame>` / `<Farmer>` and checks `uniqueIDForThisGame`, `dayOfMonth`, `year`, non-null `player/locations/farmhands`, `farmer.Name == Game1.player.Name`, and non-empty probes.

Not verified at runtime: whether `SaveSerializer.Serialize` completes on a live 1.6.15.3 Android world graph containing all DLC/SVE/FTM/other-mod state, and whether `SaveGame.Load(<absolute path to active generation data>)` accepts the file name `<slot>_ManualQS` (no `.save` extension; vanilla save data files use `<slot>/<slot>`). T1–T17 are NOT TESTED.

## 3. Why the four legacy fields are excluded

The historical project's QS-08 finding (confirmed against 1.6.15.2 reference `SaveGame.getSaveEnumerator`) is that `obsolete_mailbox`, `countdownToWedding`, `obsolete_stats` and `junimoChest` are legacy placeholders not populated by the vanilla save initializer; current state lives in `player.mailbox`, `player.stats`, `weddingToday`/`weddingsToday` and `team.globalInventories["JunimoChests"]`. Writing stale values into them could overwrite modern state on load, so they are left as `null` and omitted by the serializer. T7 verifies the resulting save loads with mailbox, stats, Junimo chests and weddings intact.

## 4. Type-audit / preflight coverage (`SaveGraphInspector`)

**Current implementation note:** the type audit and FTM-object extraction enumerate every ordinary registered world location plus building interiors, and add only the player's current generated floor. They do not enumerate or serialize other cached/generated dungeon floors. `SnapshotBuilder` separately uses `BuildVanillaSaveLocations()` for the vanilla XML graph.

The generated XML serializer recognizes only a closed set of CLR types. A runtime object from another mod assembly in a serialized polymorphic slot would throw mid-serialization. `TypeAudit.cs` scans the slots below before any serialization and aborts (fail-closed, no commit) with `slot -> type [assembly]` findings. Trusted assemblies: `mscorlib`, `netstandard`, `System`, `StardewValley`, `StardewValley.GameData`, `MonoGame.Framework`, `xTile`, `BmFont`, `Lidgren.Network`, and `System.*`.

| Save-graph slot | Serialized through | Preflight | FTM objects |
|---|---|---|---|
| `serializedLocations[*].characters` | `GameLocation.characters` (NPC) | audited per location (including `building.indoors` recursively, cycle-safe `visited` set) | not extracted; an external NPC (e.g. `MummyFTM`) is a finding → abort |
| `serializedLocations[*].objects` | `GameLocation.objects` (`SerializableDictionary<Vector2, Object>`) | audited per location | **extracted** into memory if assembly name starts with `FarmTypeManager`; restored afterwards |
| `serializedLocations[*].terrainFeatures` | `GameLocation.terrainFeatures` | audited per location | no |
| `serializedLocations[*].resourceClumps` | `GameLocation.resourceClumps` | audited per location and indoors | no |
| `serializedLocations[*].furniture` | `GameLocation.furniture` | audited per location and indoors | no |
| `serializedLocations[*].buildings` | public field `GameLocation.buildings` | audited per location; `building.indoors.Value` recursed | no |
| `farm.getAllFarmAnimals()` | `Farm.animals` (`FarmAnimal`) | audited (`farmName.farmAnimals`) | no |
| `Game1.getAllFarmers()` → `Items` | `Farmer.Items` | audited per farmer | no |
| `player.team.globalInventories[*]` | `FarmerTeam.globalInventories` (`Item[]`) | audited for every key | no |
| `player.team.returnedDonations` | `FarmerTeam.returnedDonations` | audited | no |
| `player.team.specialOrders[*]`, `.availableSpecialOrders[*]` | `FarmerTeam.specialOrders` / `availableSpecialOrders` | each order, `donatedItems`, `rewards` | no |
| `farm.getShippingBin(player)` | `SaveGame.shippingBin` | audited | no |

Not explicitly audited (residual risk; see R-05): arbitrary `Item`-typed fields inside `Farmer`/`FarmerTeam` members other than the lists above (e.g., `Farmer.recoveredItem`, `FarmerTeam` fields not listed), `GameLocation` subclasses themselves (`location.GetType()`), `SpecialOrder` internal objective/reward fields beyond `donatedItems`/`rewards` item collections, and nested `Item` contents inside audited collections (a trusted `Object` holding an external-mod item in a nested field is not traversed). The audit checks the runtime type of objects in the listed collections only; it does not inspect every field of trusted types.

## 5. FTM object extraction and restoration

- `ExtractFtmObjects()`: for every location returned by `DynamicLocationSnapshot.BuildSerializedLocations()` (root locations + generated active mine/volcano levels; plus `building.indoors`), iterate `location.objects.Pairs`; where `IsFtmType(pair.Value)` (assembly name starts with `FarmTypeManager`), remove via `location.objects.Remove(tile)` and record `(location, tile, object)`.
- `RestoreFtmObjects(extraction)`: for each record, writes `location.objects[tile] = value` and verifies `TryGetValue(tile)` returns the same instance (`ReferenceEquals`); up to 3 attempts per object. If an object still cannot be restored, logs the tile/location and returns `false`. Any failure aborts the save before commit; `finally` in `SaveService` retries and logs.
- Order: restore happens **before** `SavedEvent` and before the file commit. If the save fails after extraction, the `finally` block restores all extracted objects and raises a late `SavedEvent` when `SavingEvent` ran but `SavedEvent` did not.

Coverage limitation: extraction covers only `GameLocation.objects` (all locations and building interiors). FTM runtime entities in `characters` (e.g. `FarmTypeManager.Monsters.MummyFTM`), `terrainFeatures` or other collections are not extracted; they fail the audit closed, which is the intended protection.
