# Этап 5 — Entity Engine

## Реализовано

- `modules/Entity` — независимый проект .NET 9 без ссылок на Stardew, SMAPI и другие ядра.
- `EntityEngine` — точный whitelist runtime-типов, стабильные ключи в пределах scope, проверка версий и ссылок, ограниченное JSON-чтение, двухфазное создание и проверка графа. Ошибки создания и связывания освобождают созданные объекты в обратном порядке.
- `EntityCodec` — типизированный DTO без выбора CLR-типа из входных данных. `EntityModels` содержит явные фабрики нормализованных object/NPC/monster и проверку их связей.
- `EntityCollectionTransaction` проверяет ID, состав и порядок выбранной коллекции, проверяет результат и восстанавливает исходные ссылки и порядок при ошибке. Хост обязан сериализовать операции на потоке владельца.
- `NetFieldsGraphAudit` выполняет read-only обход разрешённых точных типов и проверяет пути и callbacks по переданному reviewed manifest. Неизвестные типы, callbacks, циклы и несовпадения отклоняются.

## Проверки

- Проверенный source commit `51a736cd2cc9528f26b644626153ad8f36db8d99`.
- [Entity CI](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51998819117) — SUCCESS, 18 passed, 0 failed.
- [Основной CI](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51998819037) — SUCCESS. Основная сборка — 0 ошибок, 6 существующих nullable warnings в `DungeonMonsterNetFieldsCodec.cs`. Изолированный проект использует warnings-as-errors.
- Команда `dotnet run --project tests/Entity.Tests/Entity.Tests.csproj --configuration Release`.
- Linux CI и синтетические графы не подтверждают Android runtime.

## Границы и незавершённая работа

Нормализованные модели не являются игровыми объектами. Реальные Stardew-фабрики, доказанные стабильные ID персонажей, runtime manifests полей и callbacks и проверка полноты игрового payload ещё требуются. Произвольная десериализация игровых типов запрещена. Адаптер должен доказывать полноту входного списка и соответствие точному runtime. Без этих доказательств Stage 5 не закрыт.

Ядро не подключено к Dungeon, World Save, FTM, QuickSaveCore, ModEntry, SaveService или lifecycle. Stage 4 остаётся незавершённым. Stage 6–9 не начинались. Android R1–R12 — BLOCKED.

Первые два основных CI запуска для Entity автоматически создали TEST_ONLY артефакты по прежнему workflow. После этого упаковка переведена на явный ручной запуск `package_test_only`; в проверенном запуске шаги упаковки и загрузки пропущены. Production release не создавался.
