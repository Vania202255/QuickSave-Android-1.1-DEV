# Этап 5 — Entity Engine

## Статус

Автономная реализация и проверки поддержанного подмножества завершены. Полная готовность для произвольного игрового мира не подтверждена. Неподдерживаемые состояния отклоняются до изменения живых сущностей.

Проверенный source commit `56c338ec1c0865109ff6b2558b59fc5a3cba35b1` в ветке `feat/dungeon-entity-stable-identity`.

## Архитектура

- `modules/Entity` — самостоятельная библиотека .NET 9. `EntityEngine` проверяет точный тип, версию, ID, ссылки и полноту графа. DTO выбираются кодеком из регистрации, без загрузки CLR-типов по входным данным.
- `PersistentEntityIds` выделяет монотонные scoped ID. Курсор сохраняется вместе со снимком, ID не зависят от позиции в коллекции. Декоратор кодека связывает созданный объект с ID до проверки. После удаления ID не переиспользуется.
- `EntitySession` сериализует курсор и граф с проверкой схемы, повторных ключей, лимитов и ссылок. Создание выполняется отдельно от живого мира, затем связываются ссылки и повторно проверяется снимок.
- `EntityCollectionSession` сохраняет порядок выбранной коллекции и граф зависимостей. `EntityCollectionTransaction` проверяет состав и порядок, при частичном отказе восстанавливает исходные ссылки. При отказе rollback исключение сохраняет владение staged-объектами для восстановления.
- `modules/Entity.StardewAdapter` — отдельный адаптер точных типов `StardewValley.Object`, `NPC`, `Monster`. Пинятся структура NetFields, callbacks, IL и набор CLR-полей. Типизированные скаляры, modData и связь `heldObject` восстанавливаются на новых экземплярах. Полное сравнение состояния отклоняет невоспроизводимые поля.
- Используются фиксированные конструкторы без параметров и узкий доступ к проверенным полям. Обычные игровые сеттеры могут обращаться к Game1, поэтому они не используются для проекции. Ссылки heldObject проверяются и связываются отдельно, включая циклы. Никакой произвольной десериализации игровых типов.

## Проверки

- [Entity CI](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52010673915) — SUCCESS, 24/24 теста ядра, 19/19 игровых API probes, ошибок 0.
- [Основной CI](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52010673906) — SUCCESS, .NET SDK 9.0.321, 169/169 offline, FTM 11/11, Dungeon policy 10/10, проверка пробелов пройдена. Сборка — 0 ошибок, 6 существующих CS8602 в `src/Core/DungeonMonsterNetFieldsCodec.cs`.
- Покрыты ID и курсор, циклы и внешние ссылки, повреждённые DTO, неизвестные типы и callbacks, поля NetFields/CLR, modData, порядок и rollback коллекций. Игровые тесты используют реальные типы из API Stardew 1.6.15.3 на Linux с искусственно созданными экземплярами.
- Команды изолированных проверок `dotnet run --project tests/Entity.Tests/Entity.Tests.csproj --configuration Release` и `dotnet run --project tests/Entity.StardewProbe/Entity.StardewProbe.csproj --configuration Release`.

## Изменённые файлы

- `modules/Entity/` — `Entity.csproj`, `EntityCodec.cs`, `EntityCollectionSession.cs`, `EntityCollectionTransaction.cs`, `EntityContracts.cs`, `EntityEngine.cs`, `EntityFieldCoverage.cs`, `EntityModels.cs`, `NetFieldsGraphAudit.cs`, `PersistentEntityIds.cs`.
- `modules/Entity.StardewAdapter/` — `QuickSave.Entity.StardewAdapter.csproj`, `StardewClrFields.cs`, `StardewEntityCodecs.cs`, `StardewEntityStateAudit.cs`, `StardewModData.cs`, `StardewRawFields.cs`, `StardewScalarFields.cs`.
- `tests/Entity.Tests/` — `CollectionAndCoverageTests.cs`, `CollectionSessionTests.cs`, `Entity.Tests.csproj`, `NetFieldsAuditTests.cs`, `PersistentIdentityTests.cs`, `Program.cs`, `StandardEntityTests.cs`.
- `tests/Entity.StardewProbe/` — `Entity.StardewProbe.csproj`, `Program.cs`.
- `.github/workflows/entity-engine-tests.yml`, `.github/workflows/quicksave-1.5.1-ci.yml`, `.state/PROJECT_STATUS.md`, `reports/ENTITY_ENGINE_20261226_RU.md`.

## Ограничения и следующий шаг

- Подклассы NPC/монстров/предметов, в том числе модовые, не зарегистрированы. Непустые неподдерживаемые NetRef, игровые коллекции, графические ресурсы и расписания отклоняются. Полнота реальных игровых состояний не доказана.
- Для новых типов требуется отдельная проверка безопасного конструктора, полей, callbacks, ссылок и round-trip на точном runtime. Не разрешается автоматически принимать неизвестные типы.
- Работа с IL и приватными полями зависит от версии runtime. Поддержка Android AOT/reflection, отсутствие влияния на глобальный RNG и кэши в живой игре не проверены. Android R1–R12 — BLOCKED.
- Ядро и адаптер не подключены к Dungeon, World Save, FTM, QuickSaveCore, ModEntry, SaveService или lifecycle. Stage 4 остаётся незавершённым. Stage 6–9 не начинались.
- Следующий шаг — получить реальные обезличенные fixtures поддерживаемых игровых типов и проверить безопасные фабрики, ссылки и коллекции на целевом Android runtime. Интеграцию выполнять только после отдельного разрешения на финальный этап.
- Автоматическая упаковка TEST_ONLY отключена. Production release, PR и merge не создавались.
