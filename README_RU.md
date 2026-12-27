# QuickSave Android — репозиторий разработки

Репозиторий содержит несколько исторических и рабочих линий. Проверяй выбранную ветку и commit SHA: прототип 1.1 не является текущей базой разработки.

## Навигация
- Правила: AGENTS.md
- Структура: docs/REPOSITORY_STRUCTURE_RU.md
- Карта: docs/REPOSITORY_MAP_RU.md
- Исходные материалы и исследования: docs/SOURCE_MATERIALS_INDEX_RU.md
- Каталог архивов и пользовательских данных: docs/ARTIFACT_CATALOG_RU.md
- Ограничения и сборка: docs/KNOWN_LIMITATIONS.md и docs/BUILD_AND_TEST_RU.md, если присутствуют.

## Назначение папок
- src/ — исходники QuickSave.
- modules/ — автономные ядра, если присутствуют.
- tests/ — offline tests и runtime probes.
- docs/ — спецификации, исследования и индексы.
- reports/ — отчёты текущей линии.
- artifacts/third-party/mods/ — архивы модов по названию и версии.
- artifacts/third-party/sve/ — части SVE.
- artifacts/third-party/gameloader/ — Android/GameLoader package parts.
- artifacts/historical/quicksave/ — старые тестовые ZIP по версии.
- reference/ — немодовые игровые/launcher материалы.
- source-materials/incoming/unclassified/ — ещё не исследованные исходники.
- archive/legacy-1.1/ — документация и модельная цепочка прототипа 1.1.

Название файла не подтверждает installability или совместимость. Android acceptance требует теста на устройстве.
