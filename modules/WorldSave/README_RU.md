# World Save — автономное ядро v1

Статус: автономный policy engine и offline tests; Stardew runtime adapters и финальная интеграция ещё не выполнены.

## Граница модуля

- Только vanilla world snapshot: полный XML SaveGame и XML Farmer.
- FTM sidecars, текущий generated dungeon floor, транзакции файлов, диагностика и lifecycle принадлежат другим ядрам.
- Нет зависимостей от SMAPI, StardewValley, QuickSaveCore, SaveService, ModEntry и игрового цикла.
- Нет файловых операций: staging/commit/rollback принадлежат Transaction Engine.
- Не меняет vanilla save, saveWholeBackup или emergencyBackup.

## Контракт

IWorldSaveSnapshotSource поставляет два vanilla XML payloads, stable save identity, calendar metadata и явный coverage verdict. Неполный coverage, неизвестные типы, пустые payloads, неверные XML roots и невалидная identity отклоняются.

WorldSaveEngine.Capture проверяет XML как безопасный well-formed XML (DTD запрещён, resolver отключён), проверяет корни SaveGame/Farmer, вычисляет SHA-256 и создаёт immutable versioned document.

PrepareRestore до любых runtime действий проверяет schema version, slot identity, оба SHA-256 и оба XML документа. Он возвращает immutable WorldSaveRestorePlan для Transaction Engine / runtime host. WorldSaveEngine не вызывает SaveGame.Load и не управляет SMAPI событиями: vanilla load асинхронен и запускается хостом в штатном порядке. После завершения vanilla load host передаёт runtime identity и calendar state в CompleteRestore. Game version хранится как provenance и не участвует в сравнении дня/сезона/года.

## Отдельный Stardew adapter

Проект modules/WorldSave.StardewAdapter ссылается только на WorldSave policy engine и Stardew 1.6.15.3 reference assemblies. Он реализует SaveGame/Farmer capture через vanilla SaveSerializer, фильтрует generated MineShaft/Volcano floors, проверяет известные polymorphic slots fail-closed, предоставляет safe SaveGame.Load handoff и runtime-state reader после SaveLoaded.

FTM objects пока fail-closed; их временное извлечение должно быть согласовано при финальной интеграции с FTM. Известный-slot audit ещё не является полным доказательством SaveGame serializer field coverage.

## Не реализовано

- Полное сравнение SaveGame field mapping с точным 1.6.15.3 serializer enumerator и coverage proof всех полей/коллекций.
- Android runtime capture/load round-trip.
- Интеграция с QuickSaveCore и другими ядрами (запрещена до финального этапа).

Текущий SaveService и существующий vanilla save/load path не изменяются.
