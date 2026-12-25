# QuickSave Android - 1.5.1 DEV

Активная ветка: feat/dungeon-entity-stable-identity
Версия исходников: 1.5.1-dev.2
Статус: активная разработка; текущая ветка не является готовым установочным выпуском.

## Сначала прочитать

1. AGENTS.md - правила работы, ограничения Git и критерии доказательств.
2. .state/PROJECT_STATUS.md - актуальный статус ветки и проверок.
3. docs/KNOWN_LIMITATIONS.md - ограничения и блокеры.
4. docs/ANDROID_RUNTIME_TEST_CHECKLIST.md - Android acceptance R1-R12.
5. docs/DOCUMENTATION_INDEX_RU.md - индекс документации.

## Быстрый старт разработчика

    dotnet --info
    bash tools/build_and_test.sh

Скрипт проверяет девять reference DLL и их SHA-256, собирает мод, запускает автономные тесты и Game API probe. Нужен .NET 9 SDK и точные Android references Stardew Valley 1.6.15.3 Build 26177 / SMAPI Android 4.3.2.5.

Основной GitHub Actions workflow: .github/workflows/quicksave-1.5.1-ci.yml. Он выполняет проверки, но не создаёт установочный ZIP.

## Ключевые инварианты

- Обычный мир сохраняется стандартным vanilla-путём Stardew Valley.
- Специальный DTO-путь относится только к текущему сгенерированному этажу шахты, Skull Cavern или Volcano Dungeon.
- Правило одного этажа не ограничивает всё сохранение одной локацией.
- Не менять vanilla save path и vanilla backups.
- FTM sidecar coverage должна соответствовать каждому обнаруженному FTM owner.
- Неподдерживаемые данные должны отклоняться безопасно, а не сохраняться частично.

## Статус проверки

Последняя подтверждённая source/CI проверка: commit 46021cc9c2403e8e8990ba719d95d2339e43a1ce; build и DTO validation прошли, PASSED=115, FAILED=0, 0 warnings / 0 errors. Последующие изменения включают документацию и структуру репозитория; для актуального HEAD требуется новый CI run.

Android runtime для текущей ветки не подтверждён. Сборка и offline tests не заменяют проверки на устройстве. Не устанавливать и не публиковать текущий исходник как готовый мод.

## Каталоги

- src/ - исходники.
- tests/ - автономные тесты и Game API probe.
- lib/ - проверяемые reference assemblies.
- docs/ - актуальная документация линии 1.5.1.
- logs/, reports/ - новые результаты текущей линии.
- handoffs/ - только актуальные handoff-записи, если они понадобятся.
- archive/ - исторические документы, логи, отчёты и старые workflow.
- reference/ - большие вспомогательные бинарные материалы, не нужные для обычной сборки.
