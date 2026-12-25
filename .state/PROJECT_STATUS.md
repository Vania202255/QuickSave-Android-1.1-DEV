# Текущее состояние QuickSave Android

- Версия: 1.5.1-dev.2.
- Рабочая ветка: feat/dungeon-entity-stable-identity.
- Состояние: активная разработка; PROJECT_COMPLETE: NO.
- Текущая ветка не является release-ready.
- Установочный ZIP для текущей линии не создавался.
- Рабочая структура и CI приведены в порядок; код QuickSave в организационных коммитах не менялся.

## Последняя подтверждённая проверка кода и инструментов

Текущий HEAD активной ветки: `0ab24fd5a70f67027b426078044d0a177c5efbd0`.
Защищённые ветки не менялись.

### Source/test CI

Последний source/test commit: `7998e1bd5d069f422e07e2850ebe8eea045c01d2`.
Run: https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51731820432
Результат: **SUCCESS**.

- .NET SDK 9.0.321.
- Build: 0 warnings, 0 errors.
- Offline tests: `PASSED=116`, `FAILED=0` (добавлен тест CLR Debris/Chunk codec).
- Game API probe завершился успешно.
- Probe проверяет NetFields фактических вложенных Chunk из `Debris.chunks`, а не отдельного искусственного Chunk.
- Linux пропускает Android-only live graph/callback, NetFields read/write и Chest restore callback проверки.

### Реальная runtime DLL

Workflow: `.github/workflows/inspect-stardew-runtime.yml`.
Первый run: https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51731255263 — **SUCCESS**.
- Реальный `part_000` извлечён; проверены ожидаемые размер и CRC32.
- Декомпилированы точные `Debris.cs`, `Chunk.cs` и IL-код из Stardew Valley Android 1.6.15.3 Build 26177.
- Runtime DLL SHA-256: `498a7f316c6cec8f0f89e8b91e99b810849614f03ea9c536f3e58b82a9a7c8a8`.
- Artifact: `stardew-runtime-debris-chunk-inspection`.

Повторный workflow run `51731971283` расширен на Netcode primitives (`NetObjectShrinkList`, `NetFarmerRef`, `NetRefBase`, `NetFieldBase`, `NetFields`) и ещё выполняется.

### Debris implementation progress

- Добавлен `src/Core/DungeonDebrisClrStateCodec.cs`: отдельный версионированный DTO для CLR-полей Debris и каждого Chunk, JSON validation, точное совпадение количества Chunk и guarded `toHover` reference resolution.
- Codec проверен offline тестами, но пока не интегрирован в `DungeonStateCapture` и production restore.
- NetFields codec, membership transaction для `GameLocation.debris` и production `toHover` resolver ещё не реализованы. Debris остаётся fail-closed.

Отчёты: `reports/DEBRIS_RUNTIME_AUDIT_20261225_RU.md` и `reports/ARCHIVE_FORENSICS_20261225_RU.md`.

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
