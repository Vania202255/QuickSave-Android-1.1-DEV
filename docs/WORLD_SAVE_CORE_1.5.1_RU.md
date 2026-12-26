# World Save — автономное ядро QuickSave Android 1.5.1

Дата: 2026-12-26

## Статус этапа

Этап 2 начат: автономный world-save policy engine и offline tests реализованы. Stardew runtime adapters ещё не готовы; этап не считается завершённым. Lifecycle bridge не является этим этапом и не расширяется.

## Архитектурная граница

Отдельный проект modules/WorldSave/QuickSave.WorldSave.csproj не ссылается на SMAPI, StardewValley, QuickSaveCore, SaveService или ModEntry. Модуль принимает/возвращает типизированные контракты через IWorldSaveSnapshotSource и WorldSaveRestorePlan.

Ядро отвечает за:
- versioned vanilla world document;
- stable save identity и calendar provenance;
- проверку полного coverage (fail-closed);
- XML root/well-formedness validation для SaveGame и Farmer с запретом DTD и внешнего resolver;
- SHA-256 и defensive-copy payloads;
- restore preflight до любых runtime действий;
- post-load identity и day/season/year validation.

Vanilla SaveGame.Load асинхронен и остаётся под управлением runtime host: World Save выдаёт проверенный plan и валидирует результат после штатного load lifecycle, но не вызывает игровые события самостоятельно.

FTM sidecars, dungeon payload, file transactions и diagnostics не входят в модуль.

## Stardew runtime adapters

Отдельный проект modules/WorldSave.StardewAdapter реализует:
- StardewWorldSaveSnapshotSource: vanilla SaveGame + Farmer XML через SaveSerializer; player.saveTime/gameVersion/gameVersionLabel временно обновляются и восстанавливаются в finally.
- WorldSaveRuntimeCoverageAudit: сканирует известные polymorphic slots обычных локаций, interiors, farmers, inventories, orders, containers и shipping bin; generated MineShaft/Volcano floor caches исключены. Неизвестные assembly types, включая FTM objects, fail closed.
- StardewWorldSaveLoadAdapter: проверяет safe staged save-name segment и loader busy state, затем вызывает штатный SaveGame.Load(stagedSaveName, false, false). Staging и выбор game-thread момента остаются у будущего host/Transaction Engine.
- StardewWorldSaveRuntimeStateReader: host может вызвать после штатного SaveLoaded, чтобы передать identity и calendar state в CompleteRestore.

Adapter project не ссылается на SMAPI, QuickSaveCore, ModEntry или SaveService; он компилируется отдельно против проверенных Stardew Valley Android 1.6.15.3 references. Никаких игровых событий он не подписывает и не планирует.

## Не считать завершённым

Known-slot audit ещё не доказывает полную полноту всех SaveGame serializer fields. Нужно сравнить field mapping с точным 1.6.15.3 SaveGame serializer enumerator и проверить все сериализуемые коллекции/полиморфные поля. FTM in-memory extraction пока не интегрировано; наличие FTM objects в обычных локациях намеренно вызывает fail-closed. Android SaveGame.Load round-trip и R1–R12 остаются BLOCKED. Финальная интеграция запрещена до реализации и тестирования всех ядер.

## Проверки

Последняя проверка: CI run 51959906102 на exact HEAD c8b396536b23f5d95a5256d48dcf6db2f3dff04e — SUCCESS; .NET 9 build 0 errors, 6 existing nullable warnings в DungeonMonsterNetFieldsCodec.cs; offline tests 165 passed, 0 failed; отдельная сборка modules/WorldSave.StardewAdapter — 0 warnings/0 errors; Game API probe, package/tooling, whitespace check и TEST_ONLY packaging/upload прошли. Artifact ID 17916463475, digest sha256:8fc9a4f927f26492dc5de0f9afccd5d0c3462895fa07c6230258ad508270bf6d. Это не Android runtime acceptance.
