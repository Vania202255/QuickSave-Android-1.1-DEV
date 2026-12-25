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

CI run 51726868952 проверил commit 84012eb2ff27f18b729ef6dd5c084a0c845bfb09: build successful, 0 warnings, 0 errors, PASSED=115, FAILED=0. Game API probe completed successfully. Linux пропустил Android-only private-storage, Debris/Chunk live graph и Chest restore проверки. После этого commit изменялись только README и документация, не исходники или тесты.

Подробный отчёт: reports/CI_20261225_0446_84012.md. Android runtime для текущей ветки не подтверждён. Не устанавливать и не публиковать текущий исходник как готовый мод.
