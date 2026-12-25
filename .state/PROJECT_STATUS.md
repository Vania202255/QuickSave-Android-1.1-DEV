# Текущее состояние QuickSave Android

- Версия: 1.5.1-dev.2.
- Рабочая ветка: feat/dungeon-entity-stable-identity.
- Состояние: активная разработка; PROJECT_COMPLETE: NO.
- Текущая ветка не является release-ready.
- Установочный ZIP для текущей линии не создавался.
- Рабочая структура и CI приведены в порядок; код QuickSave в организационных коммитах не менялся.

## Последняя подтверждённая проверка кода и инструментов

Текущий HEAD активной ветки: `387a35587b4b80b69b41d3b4ca65cab157514ca0`.
Защищённые ветки не менялись.

### Source/test CI

Source/test commit с исправлением Game API probe: `1cb4a992c1f3081fef25207db6248152ff2ef29b`.
Run: https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51731154305
Результат: **SUCCESS**.

- .NET SDK 9.0.321.
- Build: 0 warnings, 0 errors.
- Offline tests: `PASSED=115`, `FAILED=0`.
- Game API probe завершился успешно.
- Probe теперь проверяет NetFields именно двух фактических вложенных Chunk из `Debris.chunks`, а не отдельного искусственно созданного Chunk.
- Linux по-прежнему пропускает Android-only live graph/callback и Chest restore callback проверки.

### Реальная runtime DLL

Добавлен отдельный workflow: `.github/workflows/inspect-stardew-runtime.yml`.
Run: https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51731255263
Результат: **SUCCESS**.

- Реальный `part_000` извлечён в CI; проверены ожидаемые размер и CRC32.
- Декомпилированы точные `Debris.cs`, `Chunk.cs` и IL-код из Stardew Valley Android 1.6.15.3 Build 26177.
- Runtime DLL SHA-256: `498a7f316c6cec8f0f89e8b91e99b810849614f03ea9c536f3e58b82a9a7c8a8`.
- Artifact: `stardew-runtime-debris-chunk-inspection`, доступен до 2027-01-01.

Точный inventory NetFields/CLR и план безопасного Debris restore: `reports/DEBRIS_RUNTIME_AUDIT_20261225_RU.md`. Общий архивный отчёт: `reports/ARCHIVE_FORENSICS_20261225_RU.md`.

### Текущее ограничение

Реальный runtime assembly теперь извлечён и изучен, но Android-only live graph/callback и NetFields read/write round-trip ещё не выполнены. Производственный Debris adapter, транзакция membership для `GameLocation.debris` и `toHover` rebinding пока не реализованы; Debris остаётся fail-closed. Успешный offline CI не является Android proof.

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
