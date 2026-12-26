# Центральное ядро и общие контракты QuickSave Android 1.5.1

Статус: реализация этапа 1 (архитектурный фундамент). Это не утверждение, что все семь специализированных ядер уже реализованы или подключены к игровому runtime.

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

Эти ID — контрактные имена, а не фиктивные регистрации: реальный модуль регистрируется только когда у него есть рабочая реализация и тесты.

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
- На этом этапе новые контракты не подключены к SaveService и SMAPI event handlers: это намеренно отложено до миграции конкретных модулей, чтобы не менять действующее поведение сохранения/загрузки.

## Тестирование

`tests/QuickSave.Tests/QuickSaveCoreContractTests.cs` проверяет уникальность IDs, версии контрактов, dependency order, missing dependencies, cycles, rollback при неудачной инициализации, lifecycle error isolation, reverse shutdown и инварианты operation result.

Команда основного проекта остаётся `bash tools/build_and_test.sh`. Android runtime acceptance не заменяется offline tests или Linux CI.
