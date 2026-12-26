# World Save — автономное ядро QuickSave Android 1.5.1

Дата: 2026-12-26

## Статус этапа

Этап 2 IN PROGRESS: автономный policy engine и отдельный Stardew 1.6.15.3 adapter реализованы и проходят Linux CI. Capture/restore policy, vanilla SaveGame/Farmer capture, generated-floor exclusion, known-slot fail-closed audit, safe SaveGame.Load handoff, post-load state reader, location/map manifest schema v3 и рекурсивный NetFields graph audit готовы. NetFields traversal имеет cycle guard, depth 64 и node limit 100,000; unknown types, недоступные fields и ошибки чтения/перечисления fail-closed. Полное покрытие оставшихся public non-NetFields members, semantic source-value equivalence, texture-only/unloaded-map compatibility и Android round-trip остаются блокерами. Lifecycle bridge не является этим этапом и не расширяется.

## Архитектурная граница

Отдельный проект modules/WorldSave/QuickSave.WorldSave.csproj не ссылается на SMAPI, StardewValley, QuickSaveCore, SaveService или ModEntry. Модуль принимает/возвращает типизированные контракты через IWorldSaveSnapshotSource и WorldSaveRestorePlan.

Ядро отвечает за:
- versioned vanilla world document;
- stable save identity и calendar provenance;
- проверку полного coverage (fail-closed);
- XML root/well-formedness validation для SaveGame и Farmer с запретом DTD и внешнего resolver;
- SHA-256 и defensive-copy payloads;
- restore preflight до любых runtime действий;
- post-load identity и day/season/year validation.

Vanilla SaveGame.Load асинхронен и остаётся под управлением runtime host: World Save выдаёт проверенный plan и валидирует результат после штатного load lifecycle, но не вызывает игровые события самостоятельно.

FTM sidecars, dungeon payload, file transactions и diagnostics не входят в модуль.

## Location and map compatibility manifest

World Save document schema v3 carries a sorted manifest for every location in the serialized world graph: `NameOrUniqueName`, runtime type full name, `mapPath.Value`, whether the xTile map is already loaded, `loadedMapPath`, and a SHA-256 fingerprint when loaded. The SaveGame.locations list mirrors vanilla `Game1.locations` exactly except generated MineShaft/Volcano floors reserved for Dungeon Engine; nested building interiors are traversed separately through `Building.indoors` for coverage and manifest validation. Capture, restore preflight and post-load validation reject empty/duplicate identities, invalid paths, changed location sets/types, loaded-map state/path changes and loaded-map fingerprint changes.

The fingerprint reads `GameLocation.map` backing field only and never calls the lazy `Map` getter, requests an asset, forces a map load or mutates caches. It streams a canonical SHA-256 over map properties, tile-sheet ID/image source/size metadata, layer dimensions/display/tile-size/properties, every tile cell, tile type/sheet/index/blend/properties and animated frames/frame interval. This captures Content Patcher changes reflected in an already-loaded xTile map. It does not hash raw texture pixel bytes; texture-only changes and maps not loaded at capture remain outside content-fingerprint coverage. Layers over the safe cell limit fail closed.

## Stardew runtime adapters

Отдельный проект modules/WorldSave.StardewAdapter реализует:
- StardewWorldSaveSnapshotSource: vanilla SaveGame + Farmer XML через SaveSerializer; player.saveTime/gameVersion/gameVersionLabel временно обновляются и восстанавливаются в finally.
- WorldSaveRuntimeCoverageAudit: сканирует известные polymorphic slots обычных локаций, interiors, farmers, inventories, orders, containers и shipping bin; generated MineShaft/Volcano floor caches исключены. Дополнительно рекурсивно обходит NetFields.fields и NetField.Value, NetRef/NetList/NetDictionary и serialized dictionary key/value entries с cycle guard, max depth 64 и max 100,000 nodes. Неизвестные assembly types, включая FTM objects, недоступные NetFields fields и ошибки enumeration/getter fail closed.
- StardewWorldSaveLoadAdapter: проверяет safe staged save-name segment и loader busy state, затем вызывает штатный SaveGame.Load(stagedSaveName, false, false). Staging и выбор game-thread момента остаются у будущего host/Transaction Engine.
- StardewWorldSaveRuntimeStateReader: host может вызвать после штатного SaveLoaded, чтобы передать identity и calendar state в CompleteRestore.

Adapter project не ссылается на SMAPI, QuickSaveCore, ModEntry или SaveService; он компилируется отдельно против проверенных Stardew Valley Android 1.6.15.3 references. Никаких игровых событий он не подписывает и не планирует.

## Не считать завершённым

Точный Stardew 1.6.15.3 IL probe сравнивает field assignments из vanilla SaveGame.getSaveEnumerator.MoveNext с BuildSaveGame + CopyTutorialState адаптера: 84/84, missing=0, extra=0. Это доказывает coverage присваиваемых SaveGame полей, но не semantic equivalence каждого runtime value. Schema v3 включает location/map manifest. Recursive NetFields audit проверяет NetFields.fields, NetField.Value, NetRef, NetList, NetDictionary и KeyValuePair values; общий cycle guard, max depth 64, max nodes 100,000; unknown assembly, unreadable fields, getter/enumerator failure fail-closed. Explicit member coverage включает GameLocation.animals, HoeDirt.crop, FarmHouse.fridge, Building.buildingChests, Chest.lastInputItem/separateWalletItems, StorageFurniture.heldItems/lastInputItem, Farmer.itemsLostLastDeath/questLog, FarmerTeam global inventory/grange/luau/movie/sleeping/shop stock, SpecialOrder.objectives и NPC.DirectionsToNewLocation. Остаются automated source-value equivalence для 84 полей, final audit remaining non-NetFields serialized members, texture-only/unloaded-map compatibility и Android round-trip. FTM in-memory extraction пока не интегрировано; FTM objects в обычных локациях намеренно fail-closed. Android SaveGame.Load round-trip и R1–R12 остаются BLOCKED. Финальная интеграция запрещена до реализации и тестирования всех ядер.

## Проверки

Последняя проверка: CI run 51972426394 на exact code HEAD 6c396a4ce9985e5860905dddcada63026ce0c073 — SUCCESS; .NET 9 build 0 errors, 6 existing nullable warnings в DungeonMonsterNetFieldsCodec.cs; offline tests 174 passed, 0 failed; отдельная сборка modules/WorldSave.StardewAdapter — 0 warnings/0 errors. Exact Stardew 1.6.15.3 IL probe: vanilla=84, adapter=84, missing=0, extra=0; source-context IL emitted. NetFields probe подтвердил private fields collection, NetRef/NetList enumeration и NetLongDictionary<Inventory> → SerializableDictionary → KeyValuePair. CI также прошёл exact Game API probes и map fingerprint tests. TEST_ONLY artifact ID 17921681796, digest sha256:e16aee01c3801427597999ecc2379c7207d308e2aba2f2b306d1e63bedb759f8. Это TEST_ONLY, не Android runtime acceptance.
