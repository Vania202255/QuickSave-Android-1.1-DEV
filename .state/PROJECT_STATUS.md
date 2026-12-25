# Текущее состояние QuickSave Android

- Версия: 1.5.1-dev.2.
- Рабочая ветка: feat/dungeon-entity-stable-identity.
- Состояние: активная разработка; PROJECT_COMPLETE: NO.
- Текущая ветка не является release-ready.
- Установочный ZIP для текущей линии не создавался.
- Рабочая структура и CI приведены в порядок; код QuickSave в организационных коммитах не менялся.

## Последняя подтверждённая проверка кода и инструментов

Проверенный source/test commit: `6a49f68358251e9c87663095d9524bd82032ffd0`.
Последний tooling/CI commit: `f0c9235d04c81b0002d9bccfce9ebba20f0da31b`.
Workflow: QuickSave Android 1.5.1 DEV - build and tests.
Run: https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51729813060
Результат: **SUCCESS**.

- .NET SDK: 9.0.321.
- Build: 0 warnings, 0 errors.
- Offline tests: `PASSED=115`, `FAILED=0`.
- Game API probe завершился успешно.
- Python helper `tools/extract_android_runtime_assembly.py`: `py_compile` прошёл; встроенный self-test прошёл (локальные ZIP-заголовки, DEFLATE, размер и CRC32 на синтетическом архиве).
- `git diff --check` прошёл.
- Linux пропустил Android-only проверки: private-storage FileOps, live Debris/Chunk NetFields graph, Chest NetFields restore callback.
- FTM regression test воспроизводит три owners с 21/18 кандидатными sidecar-файлами и оставляет ровно три точных файла текущего сохранения.

Реальный `part_000` пока не извлекался в этой среде: helper готов и проверен на синтетическом ZIP, но проверка CRC настоящей DLL произойдёт при запуске на локальной копии архива. После source/test commit `6a49f683` менялись только tooling/workflow и документация; production QuickSave source не менялся.

Отчёт: `reports/ARCHIVE_FORENSICS_20261225_RU.md`.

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
