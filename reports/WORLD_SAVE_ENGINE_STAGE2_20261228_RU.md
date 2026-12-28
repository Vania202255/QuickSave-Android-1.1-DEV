# World Save Engine — Stage 2 technical report

**Дата:** 28 декабря 2026  
**Рабочая ветка:** `feat/dungeon-entity-stable-identity`  
**Проверенный commit:** `acd1316593312afd35c2ec6d7f0b08c7d9e3fdb3`  
**Runtime:** Stardew Valley 1.6.15.3 build 26177 / SMAPI 4.3.2.5

## Итог

Stage 2 перешёл от структурно корректного восстановления к проверке значений живого игрового мира после vanilla load. Ядро повторно сериализует фактический SaveGame/Farmer graph и сравнивает каждый прямой XML field с исходным снимком. CI #422 прошёл: 184 теста, 0 ошибок.

Полный Android round-trip пока не подтверждён. Для следующего этапа собран отдельный TEST_ONLY runtime probe.

## Реализовано

### 1. Post-load semantic comparison

- После загрузки мира адаптер заново читает live runtime graph.
- Создаёт актуальный vanilla SaveGame объект и сериализует SaveGame/Farmer XML.
- Сравнивает каждое прямое поле независимо.
- Учитывает XML root attributes, пропущенные поля, whitespace-only values и repeated entries.
- Не считает порядок top-level fields различием; сохраняет порядок повторяющихся элементов внутри поля.
- Исключает только gameVersion и gameVersionLabel при смене версии игры.
- Fail-closed при malformed/missing payload; диагностика содержит имена полей, не значения.

### 2. Android memory safety

- XML field hashing выполняется потоково; промежуточный ReadOuterXml string не создаётся.
- Внутренние неизменяемые payload arrays не копируются между документом и restore plan.
- Публичные getters по-прежнему возвращают defensive copies.
- Добавлен тест на защиту входных и выходных массивов.

### 3. Public game-member audit

- 84/84 non-NetFields assignment slots подтверждены на точном runtime.
- Четыре поля явно исключены как legacy/obsolete: countdownToWedding, junimoChest, obsolete_mailbox, obsolete_stats.
- Exact runtime decompilation включает SaveGame, Game1, xTile, MonoGame и SMAPI content managers.

### 4. Map Manifest и unloaded maps

- Map Manifest читает backing field GameLocation.map, mapPath и loadedMapPath напрямую.
- Lazy GameLocation.Map getter не вызывается.
- Map fingerprint вычисляется только для уже загруженного xTile.Map.
- Core поддерживает сценарий, когда карта была unloaded при capture и loaded после восстановления.
- TEST_ONLY probe сравнивает набор loaded maps до/после capture и live-state read; изменение набора считается ошибкой.

### 5. Texture metadata

Точный xTile XnaDisplayDevice хранит кэш m_tileSheetTextures (TileSheet → Texture2D). Адаптер читает его через reflection только при наличии реального display device.

Проверяется:
- наличие уже загруженной texture;
- IsDisposed;
- Width/Height против точных xTile tile-image bounds;
- ImageSource, sheet spacing и texture type.

Незагруженные ресурсы не загружаются. Texture2D.GetData не вызывается: MonoGame Android implementation использует GL.ReadPixels. SMAPI GameContentManager также не предоставляет IRawTextureData для vanilla game XNB.

Opaque fingerprint:
`WSMF2:<structural-sha256>:<texture-complete-flag>:<texture-sha256-or-empty>`.

Legacy 64-char schema-v3 hashes поддерживаются; structural hash алгоритм сохранён для обратной совместимости. Texture hash сравнивается только если обе стороны имеют полный кэш. Pixel-content identity vanilla XNB не подтверждается.

## Проверки

| Проверка | Результат |
|---|---:|
| Main CI #419 | SUCCESS |
| Offline tests | 184/184 |
| Public non-NetFields assignment coverage | 84/84 |
| Exact runtime decompilation #53 | SUCCESS |
| TEST_ONLY runtime probe package #16 | SUCCESS (build only) |

## TEST_ONLY Android runtime probe

Пакет: `WorldSaveRuntimeProbe_TEST_ONLY.zip`  
Команда: `worldsave_probe_capture`.

Проба:
1. Снимает loaded-map state.
2. Выполняет in-memory capture и preflight.
3. Повторно читает live runtime state.
4. Проверяет, что loaded-map state не изменился.
5. Запускает CompleteRestore как live semantic self-comparison.

Не пишет/не загружает save files, не применяет restore plan, не меняет vanilla save и не подписывается на lifecycle. Это self-comparison, не round-trip.

## Что остаётся

1. Запустить TEST_ONLY probe на Android и изучить SMAPI log, включая unloaded и nested locations.
2. Проверить mod-added location owners, которые могут находиться вне vanilla Game1.locations/Building.indoors graph.
3. Выполнить полный Android capture → vanilla load → live reserialization → semantic comparison на копии сохранения.
4. Проверить стабильность texture metadata через реальный restore.
5. Pixel identity vanilla XNB остаётся ограничением до обнаружения безопасного CPU-side источника.
6. FTM-owned objects остаются fail-closed до финального этапа интеграции с sidecars.

## Границы

Ядро остаётся автономным. Нет интеграции с QuickSaveCore, ModEntry, SaveService, другими ядрами или lifecycle. Не менялись main/protected branches; PR, merge и release не создавались.
