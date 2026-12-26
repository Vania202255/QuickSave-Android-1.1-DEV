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

Последняя проверка: CI run 51958691567 на точном commit 333c466107fd13cd6d9e37ae6eee42c32a226c08 — SUCCESS; .NET 9 build 0 errors, 6 существующих nullable warnings в DungeonMonsterNetFieldsCodec.cs; offline tests 165 passed, 0 failed; Game API probe, package/tooling, whitespace check и TEST_ONLY packaging/upload прошли. Artifact ID 17915769815, digest sha256:f9d3d6a166dc00666318bf5f959d70f0de87f2d50aee92b5ee985923b02960c8. Это не Android runtime acceptance.
