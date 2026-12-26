# World Save — автономное ядро v1

Статус: автономный контрактный движок и offline tests; Stardew runtime adapter и финальная интеграция ещё не выполнены.

## Граница модуля

- Только vanilla world snapshot: полный XML SaveGame и XML Farmer.
- FTM sidecars, текущий generated dungeon floor, транзакции файлов, диагностика и lifecycle принадлежат другим ядрам.
- Нет зависимостей от SMAPI, StardewValley, QuickSaveCore, SaveService, ModEntry и игрового цикла.
- Нет файловых операций: staging/commit/rollback принадлежат Transaction Engine.
- Не меняет vanilla save, saveWholeBackup или emergencyBackup.

## Контракт

IWorldSaveSnapshotSource поставляет два vanilla XML payloads, stable save identity, calendar metadata и явный coverage verdict. Неполный coverage, неизвестные типы, пустые payloads, неверные XML roots и невалидная identity отклоняются.

WorldSaveEngine.Capture проверяет XML как безопасный well-formed XML (DTD запрещён, resolver отключён), проверяет корни SaveGame/Farmer, вычисляет SHA-256 и создаёт immutable versioned document.

PrepareRestore до вызова runtime проверяет schema version, slot identity, оба SHA-256 и оба XML документа. Restore вызывает только переданный target после успешного preflight, затем сравнивает stable identity и день/сезон/год. Game version сохраняется как provenance, но не участвует в equality после load.

## Не реализовано в этой изолированной части

- Stardew 1.6.15.3 capture adapter, который связывает контракт с vanilla SaveSerializer/текущим SnapshotBuilder.
- Stardew load adapter, который использует штатный SaveGame.Load и соблюдает существующий deferred-load/event ordering.
- Runtime coverage proof на полном SaveGame graph и Android round-trip.
- Интеграция с QuickSaveCore и другими ядрами (запрещена до финального этапа).

Эти адаптеры будут разрабатываться и проверяться отдельно; текущий SaveService и существующий vanilla save/load path не изменяются.
