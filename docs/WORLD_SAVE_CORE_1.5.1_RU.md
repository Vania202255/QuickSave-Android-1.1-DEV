# World Save — автономное ядро QuickSave Android 1.5.1

Дата: 2026-12-26

## Статус этапа

Этап 2 IN PROGRESS: автономный policy engine и отдельный Stardew 1.6.15.3 adapter реализованы и проходят Linux CI. Capture/restore policy, vanilla SaveGame/Farmer capture, generated-floor exclusion, known-slot fail-closed audit, safe SaveGame.Load handoff, post-load state reader и location/map manifest schema v3 готовы. Android round-trip и полное serialized graph coverage остаются блокерами. Lifecycle bridge не является этим этапом и не расширяется.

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
- WorldSaveRuntimeCoverageAudit: сканирует известные polymorphic slots обычных локаций, interiors, farmers, inventories, orders, containers и shipping bin; generated MineShaft/Volcano floor caches исключены. Неизвестные assembly types, включая FTM objects, fail closed.
- StardewWorldSaveLoadAdapter: проверяет safe staged save-name segment и loader busy state, затем вызывает штатный SaveGame.Load(stagedSaveName, false, false). Staging и выбор game-thread момента остаются у будущего host/Transaction Engine.
- StardewWorldSaveRuntimeStateReader: host может вызвать после штатного SaveLoaded, чтобы передать identity и calendar state в CompleteRestore.

Adapter project не ссылается на SMAPI, QuickSaveCore, ModEntry или SaveService; он компилируется отдельно против проверенных Stardew Valley Android 1.6.15.3 references. Никаких игровых событий он не подписывает и не планирует.

## Не считать завершённым

Точный Stardew 1.6.15.3 IL probe теперь сравнивает field assignments из vanilla SaveGame.getSaveEnumerator.MoveNext с BuildSaveGame + CopyTutorialState адаптера: 84/84, missing=0, extra=0. Это доказывает покрытие присваиваемых SaveGame полей, но не эквивалентность каждого значения и не полную runtime graph coverage. Документ World Save поднят до schema v2 для location/map manifest; существующие enum numeric codes сохранены. Нужно расширить аудит всех сериализуемых коллекций/полиморфных полей, проверить источники значений и map/location compatibility. FTM in-memory extraction пока не интегрировано; наличие FTM objects в обычных локациях намеренно вызывает fail-closed. Android SaveGame.Load round-trip и R1–R12 остаются BLOCKED. Финальная интеграция запрещена до реализации и тестирования всех ядер.

## Проверки

Последняя проверка: CI run 51969788388 на exact HEAD fcdb7880d27b9a2e952e71e5924bfb8e119df3d0 — SUCCESS; .NET 9 build 0 errors, 6 existing nullable warnings в DungeonMonsterNetFieldsCodec.cs; offline tests 174 passed, 0 failed; отдельная сборка modules/WorldSave.StardewAdapter — 0 warnings/0 errors. Exact Stardew 1.6.15.3 IL probe: vanilla=84, adapter=84, missing=0, extra=0; field source contexts emitted for vanilla, adapter and tutorial assignments. Probe confirms exact Game1.locations list semantics, nested Building.indoors graph, and vanilla global-inventory HasAny filtering without live mutation. Map fingerprint static/animated checks passed. Artifact ID 17919829649, digest sha256:382029c7d2a37e8c15554f22a02ec060886259fcefa336ec26b36e5bd0e34397. Это TEST_ONLY, не Android runtime acceptance.
