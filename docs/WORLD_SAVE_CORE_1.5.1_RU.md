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

## Не считать завершённым

Stardew runtime capture/load adapters пока не реализованы. Контрактный движок и offline tests не доказывают, что SaveSerializer покрывает полный runtime graph или что Android SaveGame.Load round-trip работает. Финальная интеграция запрещена до реализации и тестирования всех ядер.

## Проверки

Первый CI на engine contracts: run 51958301743, commit 28565e6f35b384ae8a8b72d0f706979e8ce5caf6 — SUCCESS; build 0 errors, 6 существующих nullable warnings в DungeonMonsterNetFieldsCodec.cs; offline tests 164 passed, 0 failed; package/tooling/Game API probe и TEST_ONLY packaging прошли. Это не Android runtime acceptance.
