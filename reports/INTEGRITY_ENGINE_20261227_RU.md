# Этап 6 — Integrity Engine

**Дата:** 2026-12-27  
**Репозиторий:** Vania202255/QuickSave-Android-1.1-DEV  
**Ветка:** feat/dungeon-entity-stable-identity  
**Source/test commit:** 6b9f728dacd3b73d49ba17ddfdceb5a4b98d00bd

## Результат

<badge>PASS — автономная реализация</badge>

Создан самостоятельный .NET 9 модуль в modules/IntegrityEngine. Он не имеет ProjectReference на другие QuickSave kernels, Stardew Valley, SMAPI или FTM. Модуль состоит из чистых evidence DTO, validators и read-only engine API.

- Изолированный CI: [run 52110078023](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52110078023) — SUCCESS, **22/22** теста.
- Основной CI: [run 52110078003](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52110078003) — SUCCESS; 169/169 offline tests, FTM 11/11, Dungeon policy 10/10, сборка 0 errors.
- В основном CI остаются 6 прежних CS8602 warnings в src/Core/DungeonMonsterNetFieldsCodec.cs; IntegrityEngine собирается отдельно с TreatWarningsAsErrors.
- git diff/whitespace check в основном CI пройден.
- Linux CI не выполняет Android-only проверки; они остаются BLOCKED.

## Использованные архивные и проектные данные

Основной свежий архивный источник — reports/ARCHIVE_FORENSICS_20261225_RU.md. Более нового самостоятельного архива в подключённом Dropbox-поиске не обнаружено; пользовательские сохранения и бинарные архивы в репозиторий не переносились и не изменялись.

Применены следующие проверенные факты:

1. Архивное сохранение записано на Stardew Valley 1.6.15.2, целевая runtime-среда — 1.6.15.3. Поэтому version policy задаёт явный диапазон source versions и точную target version; patch mismatch не считается автоматически допустимым.
2. SVE Custom_HighlandsCavern является обычной статической GameLocation. Она остаётся в обычном location manifest; отсутствие map fingerprint допустимо только когда map не загружена.
3. Сгенерированный MineShaft/VolcanoDungeon floor хранится отдельной current-floor identity. Generated floor, попавший в обычный location inventory, отклоняется.
4. В архивном пользовательском сценарии есть три активных FTM owner: FarmTypeManager, SVE и Grandpa's Farm. Content Patcher не классифицируется как FTM owner. Проверяется точное равенство installed/active/captured/restored owner IDs.

## Реализованные проверки

- **Schema/component inventory:** schema v1; точный required payload inventory; неизвестные компоненты отклоняются по явному allowlist из IntegrityPolicy.
- **Payload integrity:** фактический размер, объявленный размер, lowercase SHA-256 и constant-time hash comparison. Лимит 64 MiB на один payload и 256 MiB на все payloads вместе.
- **Entity coverage:** точное множество expected/captured stable IDs; unsupported IDs, дубликаты, пропуски и превышение общего лимита 100 000 отклоняются.
- **Location identity:** уникальность имени, runtime type и map path; для загруженной карты обязателен SHA-256 fingerprint; для незагруженной карты fingerprint должен отсутствовать. Generated mine/volcano floors запрещены в обычном списке и проверяются отдельным optional current-floor descriptor.
- **Mod ownership:** active owners должны иметь установленный manifest; captured sidecars должны точно совпадать с active owners; после восстановления active и restored sets должны точно совпасть с ожидаемыми.
- **Version compatibility:** explicit inclusive min/max range для source и точное target version для runtime; неизвестное правило, malformed version и out-of-range source приводят к отказу.
- **Restore preflight:** проверяет save identity, версии, locations, current floor, entity coverage и active mod owners. Restore plan создаётся только при нулевом числе findings.
- **Post-restore:** повторно сравнивает identity, runtime versions, locations, current floor, entity coverage, active owners и restored owner set.
- **Resource bounds:** ограничения размеров payload и aggregate entity IDs до дорогостоящей обработки.

Все validators чистые и наблюдательные. Они не открывают файлы, не изменяют мир, RNG, кэши, vanilla save, поколения или live sidecars.

## Изменённые файлы

- modules/IntegrityEngine/QuickSave.IntegrityEngine.csproj
- modules/IntegrityEngine/IntegrityEngine.cs
- tests/IntegrityEngine.Tests/QuickSave.IntegrityEngine.Tests.csproj
- tests/IntegrityEngine.Tests/Program.cs
- .github/workflows/integrity-engine-tests.yml
- docs/superpowers/specs/2026-12-27-integrity-engine-design.md
- docs/superpowers/plans/2026-12-27-integrity-engine.md
- reports/INTEGRITY_ENGINE_20261227_RU.md
- .state/PROJECT_STATUS.md
- docs/CORE_ARCHITECTURE_1.5.1_RU.md
- docs/DOCUMENTATION_INDEX_RU.md

## Границы и остаточные задачи

- Это автономное policy ядро, не сериализатор и не runtime adapter. Проекция реального игрового мира в evidence DTO и подключение валидаторов к другим kernels остаются задачами отдельного заключительного этапа интеграции.
- Модуль не зарегистрирован в QuickSaveCore и не связан с World Save, FTM, Dungeon, Entity, ModEntry, SaveService или игровым lifecycle.
- Android R1–R12, Android AOT/reflection, live capture/restore и post-load round-trip не выполнялись.
- Stage 4 Dungeon и Stage 5 Entity ещё не закрыты полностью. Stage 6 начат раньше их формального завершения по прямому запросу пользователя; архитектурная изоляция сохранена. До Stage 7 следует вернуться к незакрытым Stage 4/5.
- Vanilla save path, saveWholeBackup и emergencyBackup не изменялись.
- main и защищённые ветки не менялись. PR, merge, tag, release и installable ZIP не создавались.

## Самопроверка

Сверены границы проекта, чистота зависимостей, bounded inputs, fail-closed поведение, неизменность plan после preflight и точные CI evidence. Критических или важных дефектов в реализованном policy slice при самопроверке не обнаружено. Отдельного внешнего code-review subagent не запускал.
