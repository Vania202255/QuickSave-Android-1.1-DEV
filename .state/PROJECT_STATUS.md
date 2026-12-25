# Текущее состояние QuickSave Android

- Версия: 1.5.1-dev.2.
- Рабочая ветка: feat/dungeon-entity-stable-identity.
- Состояние: активная разработка; PROJECT_COMPLETE: NO.
- Текущая ветка не является release-ready.
- Установочный ZIP для текущей линии не создавался.
- Рабочая структура и CI приведены в порядок; код QuickSave в организационных коммитах не менялся.

## Последняя подтверждённая проверка кода

Проверенный code/test commit: `6a49f68358251e9c87663095d9524bd82032ffd0`.
Workflow: QuickSave Android 1.5.1 DEV - build and tests.
Run: https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51728274394
Результат: **SUCCESS**.

- .NET SDK: 9.0.321.
- Build: 0 warnings, 0 errors.
- Offline tests: `PASSED=115`, `FAILED=0`.
- Game API probe завершился успешно.
- Linux пропустил Android-only проверки: private-storage FileOps, живой Debris/Chunk NetFields graph, Chest NetFields restore callback.
- Регрессионный тест FTM теперь воспроизводит архивную форму с тремя owners и 21/18 кандидатными sidecar-файлами; в поколение должны попадать ровно три sidecar текущего сохранения.
- Первый тестовый commit `0fd73fdf` остановился на ошибке экранирования JSON в тестовой фикстуре; исправление внесено в `6a49f683`. Производственный код QuickSave в этих двух коммитах не менялся.

После проверенного code/test commit выполнено только документирование результатов; `src/`, `tests/`, references и build configuration не менялись. Отчёт по сохранениям и архивам: `reports/ARCHIVE_FORENSICS_20261225_RU.md`.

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
