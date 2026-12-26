# World Save — автономное ядро QuickSave Android 1.5.1

Дата: 2026-12-26

## Статус этапа

Начата реализация этапа 2 — автономный world-save. Lifecycle bridge не является этим этапом и не расширяется. Существующий SaveService, vanilla save/load pipeline, saveWholeBackup и emergencyBackup не изменяются.

## Архитектурная граница

Отдельный проект modules/WorldSave/QuickSave.WorldSave.csproj не ссылается на SMAPI, StardewValley, QuickSaveCore, SaveService или ModEntry. Модуль принимает/возвращает типизированные контракты через IWorldSaveSnapshotSource и IWorldSaveRestoreTarget.

Ядро отвечает за:
- versioned vanilla world document;
- stable save identity и calendar provenance;
- проверку полного coverage (fail-closed);
- XML root/well-formedness validation для SaveGame и Farmer с запретом DTD и внешнего resolver;
- SHA-256 и defensive-copy payloads;
- restore preflight до вызова runtime adapter;
- post-load identity и day/season/year validation.

FTM sidecars, dungeon payload, file transactions и diagnostics не входят в модуль.

## Не считать завершённым

Stardew runtime capture/load adapters пока не реализованы. Отдельный контрактный движок и offline tests не доказывают, что SaveSerializer покрывает полный runtime graph или что Android SaveGame.Load round-trip работает. Финальная интеграция запрещена до реализации и тестирования всех ядер.

## Проверки

Результаты CI будут внесены после завершения workflow на точном commit. Android R1–R12 остаются отдельным обязательным acceptance gate.
