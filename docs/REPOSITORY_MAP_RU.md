# Карта репозитория

## Быстрый вход
- AGENTS.md — правила.
- README_RU.md — описание.
- docs/REPOSITORY_STRUCTURE_RU.md — структура папок.
- docs/SOURCE_MATERIALS_INDEX_RU.md — моды, немодовые материалы, даты и версии.
- docs/ARTIFACT_CATALOG_RU.md — архивы и данные.
- docs/BUILD_AND_TEST_RU.md — сборка и проверки.

## Код
src/ — исходники; modules/ — автономные ядра, если есть; tests/ — тесты/probes; lib/ — compile-time references; i18n/ — локализация; tools/ — инструменты; .github/workflows/ — CI.

## Документы и evidence
docs/ — спецификации и исследования; reports/ — отчёты; logs/ — воспроизводимые логи; handoffs/ — передачи; .state/ — статус, если присутствует.

## Архивы и сторонние материалы
archive/legacy-1.1/ — исторический прототип; artifacts/historical/quicksave/<version>/ — старые сборки; artifacts/third-party/mods/<Mod>/<Version>/ — моды; artifacts/third-party/sve/ — SVE; artifacts/third-party/gameloader/ — Android package; artifacts/research/dungeon/ — research kit; reference/ — немодовые архивы; source-materials/incoming/unclassified/ — неразобранные источники.

Не объединять специализированные ядра до отдельного финального этапа интеграции.
