# Текущее состояние QuickSave Android

- Версия: 1.5.1-dev.2.
- Рабочая ветка: feat/dungeon-entity-stable-identity.
- Состояние: активная разработка; PROJECT_COMPLETE: NO.
- Текущая ветка не является release-ready.
- Установочный ZIP для текущей линии не создавался.
- Рабочая структура и CI приведены в порядок; код QuickSave в организационных коммитах не менялся.

## Последняя подтверждённая проверка кода

Проверенный commit: 84012eb2ff27f18b729ef6dd5c084a0c845bfb09.
Workflow: QuickSave Android 1.5.1 DEV - build and tests.
Run: https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51726868952
Результат: SUCCESS.

- .NET SDK: 9.0.321.
- Build: 0 warnings, 0 errors.
- Offline tests: PASSED=115, FAILED=0.
- Game API probe завершился успешно.
- Linux пропустил Android-only проверки: private-storage FileOps, живой Debris/Chunk NetFields graph, Chest NetFields restore callback.
- Установочный ZIP и release artifact не создавались.

Текущий HEAD включает только последующие документационные изменения относительно проверенного commit 84012eb; исходники, тесты, references и сборочная конфигурация не менялись после этого CI run. Полный отчёт: reports/CI_20261225_0446_84012.md.

## Обязательные блокеры Android runtime

1. Android private-storage read/write/move/export.
2. Обычный мир: QuickSave/QuickLoad, затем штатный vanilla save и reload исходного слота.
3. Generated mine / Skull Cavern / Volcano: round-trip только одного текущего этажа.
4. Debris/Chunk пока не поддерживается; выбранный этаж с Debris должен отклоняться fail-closed.
5. Chest и Monster live restore на Android.
6. FTM 1.26.1 sidecar coverage для каждого активного owner, включая Grandpa's Farm и SVE.
7. Проверка vanilla save path, save identity и rollback на устройстве.

Критерии PASS/FAIL/BLOCKED: docs/ANDROID_RUNTIME_TEST_CHECKLIST.md. Подробные source gaps: docs/KNOWN_LIMITATIONS.md.

## Ключевые инварианты

- Обычный игровой мир сохраняется стандартным vanilla save path.
- One-floor scope касается только текущего сгенерированного MineShaft / Skull Cavern / VolcanoDungeon этажа, не всего мира.
- Vanilla save и его резервные копии не изменять.
- FTM sidecars должны покрывать всех обнаруженных owners.
- Неподдерживаемые состояния не сохранять частично и не выдавать за успех.

## Рабочие правила

См. AGENTS.md. Индекс текущей документации: docs/DOCUMENTATION_INDEX_RU.md. Карта веток: docs/BRANCH_MAP_RU.md.
