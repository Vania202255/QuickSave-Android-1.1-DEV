# Центральное ядро и общие контракты QuickSave Android 1.5.1

Статус: Foundation завершён; автономное FTM Integration (этап 3) прошло Linux CI. World Save (этап 2) имеет отдельный policy project и отдельный Stardew runtime adapter; остаются public non-NetFields member coverage, semantic source-value equivalence и Android runtime acceptance. Stage 6 Integrity Engine реализован как отдельная чистая .NET 9 policy library и прошёл 22/22 изолированных теста в CI run 52110078023. Stage 7 Transaction Engine реализован как отдельное .NET 9 orchestration ядро с ITransactionStore boundary и прошёл 15/15 fault-injection тестов в CI run 52112133423; Android storage adapter пока отсутствует. Оба ядра не зарегистрированы и не интегрированы. Специализированные ядра не интегрируются друг с другом до заключительного этапа.

## Цель

Центральное ядро QuickSave координирует модули, их зависимости и lifecycle. Оно не сериализует игровые объекты, не генерирует этажи и не изменяет мир напрямую. Специализированные модули остаются владельцами своих доменов.

## Центральное ядро

Реализация находится в `src/Core/QuickSaveCoreContracts.cs`.

- `QuickSaveCore` — координатор состояния модулей, инициализации, lifecycle dispatch и shutdown.
- `QuickSaveModuleRegistry` — регистрация модулей, проверка контрактных версий, отсутствующих зависимостей и циклов, детерминированный topological order.
- `QuickSaveCoreContext` — узкий host context для передачи структурированных ошибок без зависимости от SMAPI/Stardew API.
- `IQuickSaveModule` — единая граница модуля: descriptor, initialize, lifecycle event, shutdown.
- `QuickSaveModuleDescriptor` — стабильный ID, отображаемое имя, версия контракта и явные зависимости.

## Семь специализированных модулей

Стабильные идентификаторы:

| ID | Ответственность |
| --- | --- |
| `world-save` | Обычное полноценное vanilla world save и совместимость локаций |
| `ftm-integration` | Владение и полнота Farm Type Manager sidecar |
| `dungeon` | Только один текущий процедурный этаж |
| `entity` | Идентичность, payload и фабрики сущностей |
| `integrity` | Schema, hash, coverage и preflight |
| `transaction` | Staging, commit, rollback, quarantine, active/previous |
| `diagnostics` | Пассивное наблюдение и отчётность |

Эти ID — контрактные имена, а не фиктивные регистрации: реальный модуль регистрируется только когда у него есть рабочая реализация и тесты. Для integrity и transaction автономные реализации уже существуют в modules/IntegrityEngine и modules/TransactionEngine; регистрация и связи с другими ядрами отложены до финальной интеграции. Transaction Engine пока требует физического storage adapter, который реализует ITransactionStore и докажет все заявленные durability capabilities.

## Контрактные правила

1. Все module IDs — lowercase kebab-case; IDs уникальны.
2. Contract version должна точно совпадать с поддерживаемой версией host.
3. Dependencies объявляются явно; отсутствующая зависимость и cycle блокируют инициализацию.
4. Порядок инициализации детерминирован: зависимости раньше потребителей; равнозначные узлы сортируются ordinal.
5. После начала инициализации registry запечатывается и не принимает новые модули.
6. Ошибки машинно классифицируются через `QuickSaveErrorCode`; текст сообщения не является control-flow API.
7. Ошибка инициализации останавливает запуск и выполняет shutdown уже успешно инициализированных модулей в обратном порядке.
8. Ошибка lifecycle одного модуля не мешает доставить событие остальным; итог возвращает первую структурированную ошибку, а reporter получает каждую.
9. Shutdown идёт в обратном порядке зависимостей.
10. Общие contracts не содержат SMAPI, Stardew Valley или файловых runtime объектов.

## Общие типы

- `QuickSaveOperationContext`: ID, вид операции, UTC-время старта, источник.
- `QuickSaveOperationState`: этапы от Created/Preflight до Completed/Rejected/Failed/RolledBack.
- `QuickSaveOperationResult`: success либо структурированная ошибка; успешный результат не может иметь error, неуспешный обязан иметь error.
- `QuickSaveError`: stable code, message, module ID, stage, retryable.

Это базовый envelope для следующих этапов; он не заменяет существующие специализированные результаты SaveService, SlotStore, FTM или Dungeon restore до отдельной миграции.

## Границы и безопасность

- Обычный мир продолжает использовать полноценный vanilla save path.
- Дополнительный dungeon snapshot включает только текущий generated floor.
- Vanilla save и резервные копии не модифицируются.
- Неизвестные/неполные данные обрабатываются fail-closed.
- Diagnostics остаётся пассивным наблюдателем.
- Ни один модуль не должен напрямую вызывать внутренние классы другого модуля; обмен — через общие контракты и узкие адаптеры.
- Stage 2 — World Save реализуется автономно в двух отдельных проектах: modules/WorldSave (pure policy engine) и modules/WorldSave.StardewAdapter (game API adapter). Capture использует vanilla SaveSerializer для SaveGame/Farmer, исключает generated MineShaft/Volcano floors, проверяет известные polymorphic slots fail-closed; load adapter валидирует staged save name/busy state и вызывает штатный SaveGame.Load, runtime-state reader предназначен для вызова host после SaveLoaded. World Save schema v3 manifest stores ordinary locations and nested Building.indoors identity, mapPath, loaded-map state/path and SHA-256 fingerprints of already-loaded xTile maps (map/layer/sheet metadata, properties, tiles, animated frames). It reads the GameLocation.map backing field only; no lazy map getter or cache mutation. Vanilla SaveGame.locations mirrors Game1.locations except generated floors; interiors are audited separately. Global inventories use the vanilla HasAny filter without mutating live FarmerTeam. CI run 51969788388 on commit fcdb788 — SUCCESS (174 passed, 0 failed); adapter build 0 warnings/0 errors; exact 1.6.15.3 IL field probe 84/84 with no missing/extra fields and source-context dumps. Full recursive graph coverage, automated semantic source-value equivalence, unloaded/texture-only map compatibility and Android round-trip remain pending. Vanilla SaveService path не изменялся.
- Stage 3 — FTM Integration реализован отдельно в `src/Core/FtmIntegrationEngine.cs`; ядро не зависит от QuickSaveCore, ModEntry, SaveService, SMAPI или Stardew runtime objects.
- FTM engine выполняет discovery installed owner manifests, разрешает active owners через FarmDataList, снимает sidecar baseline до SavingEvent и повторно разрешает FarmDataList после SavingEvent.
- Capture принимает только sidecar-файлы, переписанные в текущем событии; сравнивает точный набор active owners и отказывает при missing, stale/unchanged, duplicate, unexpected или unresolved owner coverage.
- Restore проверяет manifest и saved owner summary, выполняет active-owner preflight до live mutations, проверяет reparse-point paths, восстанавливает sidecars, quarantine stale files, делает live read-back size/SHA-256 verification и rollback при post-validation failure.
- FTM engine покрыт пятью новыми offline orchestration tests; CI run 51957857635 на source commit 1c6e38c — SUCCESS, 144 passed, 0 failed; 6 existing nullable warnings в DungeonMonsterNetFieldsCodec.cs, новых FTM warnings нет.
- Экспериментальный Lifecycle Bridge из commit a689d6d удалён из текущего source tree; ModEntry direct SaveService lifecycle callbacks восстановлены. До финальной интеграции не регистрировать FTM module в QuickSaveCore и не подключать его к ModEntry/SaveService.
- Existing SaveService FTM pipeline, vanilla save, `saveWholeBackup`, `emergencyBackup` и FTM/SMAPI event ordering не изменялись. Android runtime acceptance остаётся отдельным BLOCKED gate.

## Тестирование

`tests/QuickSave.Tests/QuickSaveCoreContractTests.cs` проверяет уникальность IDs, версии контрактов, dependency order, missing dependencies, cycles, rollback при неудачной инициализации, lifecycle error isolation, reverse shutdown и инварианты operation result.

`tests/QuickSave.Tests/FtmIntegrationEngineTests.cs` проверяет автономный FTM orchestration: свежие active sidecars и исключение inactive packs, fail-closed для missing/unresolved owners, повторное чтение FarmDataList после SavingEvent, read-only restore preflight при изменении owner set и точный rollback sidecar state.

Команда основного проекта остаётся `bash tools/build_and_test.sh`. Android runtime acceptance не заменяется offline tests или Linux CI.
