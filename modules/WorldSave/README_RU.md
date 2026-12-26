# World Save — автономное ядро v1

Статус: автономный pure policy engine и отдельный Stardew 1.6.15.3 adapter реализованы; Linux CI проходит. Этап 2 остаётся IN PROGRESS до полного graph/source-value coverage и Android round-trip.

## Граница модуля

- Только vanilla world snapshot: полный XML SaveGame и XML Farmer.
- FTM sidecars, текущий generated dungeon floor, транзакции файлов, диагностика и lifecycle принадлежат другим ядрам.
- Нет зависимостей от SMAPI, QuickSaveCore, SaveService, ModEntry и игрового цикла в policy project.
- Нет файловых операций: staging/commit/rollback принадлежат Transaction Engine.
- Не меняет vanilla save, saveWholeBackup или emergencyBackup.

## Контракт

IWorldSaveSnapshotSource поставляет два vanilla XML payloads, stable save identity, calendar metadata и явный coverage verdict. Неполный coverage, неизвестные типы, пустые payloads, неверные XML roots и невалидная identity отклоняются.

WorldSaveEngine.Capture проверяет XML как безопасный well-formed XML (DTD запрещён, resolver отключён), проверяет корни SaveGame/Farmer, вычисляет SHA-256 и создаёт immutable versioned document.

PrepareRestore до любых runtime действий проверяет schema version, slot identity, оба SHA-256 и оба XML документа. Он возвращает immutable WorldSaveRestorePlan для Transaction Engine / runtime host. WorldSaveEngine не вызывает SaveGame.Load и не управляет SMAPI событиями: vanilla load асинхронен и запускается хостом в штатном порядке. После завершения vanilla load host передаёт runtime identity, calendar state и location/map manifest в CompleteRestore.

## Отдельный Stardew adapter

Проект modules/WorldSave.StardewAdapter ссылается только на WorldSave policy engine и Stardew 1.6.15.3 reference assemblies. Он реализует SaveGame/Farmer capture через vanilla SaveSerializer, exact Game1.locations list semantics с исключением generated MineShaft/Volcano floors, отдельный nested Building.indoors graph audit, vanilla-equivalent global-inventory HasAny filtering без live mutation, fail-closed checks известных polymorphic slots, safe SaveGame.Load handoff и runtime-state reader после SaveLoaded.

World Save document schema v3 включает sorted location/interior manifest: NameOrUniqueName, runtime type, mapPath.Value, MapLoaded, loadedMapPath и SHA-256 fingerprint уже загруженной xTile map. Fingerprint читает только GameLocation.map backing field; lazy Map getter не вызывается, maps не загружаются и caches не мутируются. Хэш покрывает map/layer/tile-sheet metadata, properties, tile cells, static/animated tile state. Texture pixel bytes не хэшируются; unloaded maps не получают content fingerprint.

FTM objects пока fail-closed; их временное извлечение должно быть согласовано при финальной интеграции с FTM. Неизвестные assembly types и неполные коллекции не пропускаются молча.

## Проверки и оставшиеся блокеры

- CI 51969788388: 174 passed, 0 failed; adapter build 0 warnings/0 errors; exact Stardew 1.6.15.3 SaveGame assignment coverage 84/84.
- Game API probe подтверждает global inventory HasAny predicate, Game1.locations source и nested Building.indoors traversal.
- Map fingerprint probe подтверждает детерминизм и обнаружение static tile index и animated frame interval changes.
- Нужны полное рекурсивное serialized object/collection coverage, automated semantic source-value equivalence for all 84 fields, texture-only/unloaded-map compatibility и Android capture/vanilla SaveGame.Load round-trip.
- Интеграция с QuickSaveCore и другими ядрами запрещена до финального этапа.

Текущий SaveService и существующий vanilla save/load path не изменяются.
