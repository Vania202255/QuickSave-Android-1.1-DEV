# Передача разработчику — QuickSave Android 1.1 DEV

## Статус

Создана отдельная исходная рабочая копия QuickSave Android 1.1 DEV на основе последнего доступного исходного архива 1.0. Старый проект 1.0 не изменялся. Это SOURCE-ONLY prototype, не установочный мод.

`PROJECT_COMPLETE: NO`  
`BUILD_STATUS: NOT RUN`  
`ANDROID_RUNTIME: NOT TESTED`

## Что уже изменено

1. Runtime-state:
   - `src/Core/RuntimeSnapshotState.cs`;
   - metadata: `timeOfDay`, `locationName`, `playerX`, `playerY`, `facingDirection`;
   - ранняя попытка на `LoadStageChanged:Preloaded/Loaded`, повтор на `SaveLoaded`, повтор после `DayStarted`;
   - read-back проверки времени, локации, координат и направления;
   - старые поколения 1.0 читаются как legacy и должны давать `LOAD PARTIAL`.
2. FTM scanner:
   - корневой `manifest.json` больше не останавливает поиск вложенных FTM папок;
   - добавлен offline test для root content pack manifest + nested FarmTypeManager.
3. Load staging:
   - уникальное имя на каждую загрузку без underscore;
   - `.quicksave-owner` с owner/attempt/temp name;
   - удаление только при доказанном владении, прямом пути под Saves и ожидаемом наборе файлов;
   - старые фиксированные папки без marker не удаляются.
4. Offline tests:
   - уникальный temp root на каждый запуск;
   - не удаляется общий фиксированный Termux каталог;
   - артефакты неудачного прогона остаются для диагностики.
5. Workflow:
   - `run_quicksave_chain.sh` перенаправлен на 1.1 DEV;
   - активная цепочка — 8 выбранных пользователем моделей; `flint` исключён, `big-pickle` добавлен;
   - недоступные модели пропускаются, есть короткий preflight; скрипт не запускался.

## Главные следующие действия

1. Получить точные reference assemblies для Stardew Valley Android 1.6.15.3 Build 26177 и SMAPI Android 4.3.2.5. Не использовать старые 1.6.15.2 refs без проверки.
2. Запустить `bash tools/build_and_test.sh` после помещения refs в `lib/` или `SDV_REFS_PATH`.
3. Исправить compile/test ошибки, если будут. Не менять старый 1.0.
4. На disposable copy проверить сохранение и загрузку в разное время/локациях, проверить `LOAD OK` только после runtime-state read-back.
5. Проверить FTM 1.26.1: реальный sidecar path, owner list, count, A/B, stale, interrupted load, rollback.
6. Сравнить обычную загрузку и QuickLoad для SVE. Не исправлять SVE внутри QuickSave.
7. Проверить PatoShield 5 errors по полному raw SMAPI log; текущего excerpt недостаточно.
8. Только после этого создать install ZIP, source/technical ZIP и актуальные SHA-256.

## Ограничения

- В текущей среде нет `dotnet`; C# build и offline tests не запускались.
- Нет точных Android reference assemblies 1.6.15.3 / SMAPI 4.3.2.5 в контейнере.
- Не создавать/не устанавливать DLL из этого прототипа.
- Не запускать `run_quicksave_chain.sh` без прямой просьбы пользователя.
- Не изменять пользовательские сохранения, исходный QuickSave 1.0, исходники и архивы в `Download/mods 2.0`.
- Не считать `LoadStageChanged:Preloaded/Loaded` правильной точкой без проверки на SMAPI Android 4.3.2.5; это специализированная стадия.
- Не объявлять FTM/SVE совместимость PASS до Android runtime tests.
