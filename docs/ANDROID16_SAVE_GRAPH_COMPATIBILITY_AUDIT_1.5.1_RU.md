# Android 16, SMAPI Android и модель сохранений Stardew Valley — аудит для QuickSave 1.5.1

Дата исследования: 2026-12-23  
Рабочая ветка: `quicksave-1.5.1-dungeon-state-dto`  
Статус: исследовательский аудит; runtime-проверка на устройстве обязательна.

## 1. Краткие выводы

1. Отсутствие `/storage/emulated/0/Android/data/abc.smapi.gameloader` в Termux не доказывает удаление данных. Начиная с Android 11 scoped storage запрещает обычным сторонним приложениям читать/писать чужие app-specific каталоги `Android/data`; даже `MANAGE_EXTERNAL_STORAGE` не открывает каталоги других приложений в `Android/data`. Документация Termux отдельно предупреждает, что с Android 11 shell не может свободно предоставлять доступ к общему хранилищу. Диагностика должна различать `missing`, `permission denied`, `not mounted`, `wrong package/root` и `path unavailable`.
2. Мод QuickSave исполняется внутри процесса SMAPI и должен работать с путями, которые предоставляет сама игра/SMAPI, а не угадывать путь через Termux. Проверен исходный код именно SMAPI Android 4.3.2.5 на commit `6a34bbe`: `ExternalFilesDir = Application.Context.GetExternalFilesDir(null).AbsolutePath`, `DataPath = ExternalFilesDir`, `SavesPath = DataPath/Saves`. Это прямое подтверждение, что SMAPI использует app-specific external files текущего package, а не общий каталог vanilla-пакета.
3. На Android 16 не следует отправлять критические операции сохранения в фоновые `JobScheduler/WorkManager` задачи. Android 16 изменяет квоты фоновых jobs; транзакция QuickSave должна завершаться в активном игровом процессе, синхронно с save lifecycle, с durable staging/journal и восстановлением после аварийного завершения.
4. Stardew сохраняет XML-граф SaveGame и SaveGameInfo, но карта локации — отдельный ресурс: локация хранит сущности/состояние, а map asset загружается из Content/SMAPI pipeline. Content Patcher может изменять карты и данные при загрузке/обновлении ассетов. Поэтому «сохранить объект GameLocation целиком» не равно безопасно сохранить/восстановить карту.
5. MineShaft и VolcanoDungeon — генерируемые runtime-локации. У MineShaft callback изменения `mapImageSource` обращается к `base.Map.TileSheets[0]`; до инициализации карты это опасно. Это соответствует ранее полученному Android runtime stack trace. Их нельзя round-trip сериализовать как обычный XML-граф.
6. FTM имеет отдельный save lifecycle и per-save sidecar. Совместимость QuickSave API — не опция, а часть корректного снимка FTM: FTM временно удаляет управляемые сущности из мира и записывает их описание в `_QuickSave_SaveData.save`, затем восстанавливает защищённые spawn-объекты после сохранения.
7. В текущем Dungeon DTO есть доказанные пробелы: null-значения xTile PropertyValue теряются; свойства кадров AnimatedTile не захватываются; allow-list сущностей не включает `modData`; runtime compatibility preflight сравнивает структуру, но не содержимое ячеек карты. До закрытия этих пунктов восстановление нельзя объявлять полным.

## 2. Android 16 и хранилище

### 2.1 Scoped storage и Android/data

- Scoped storage применяется для приложений, нацеленных на API 30+, начиная с Android 11.
- Приложение имеет доступ к своим app-specific файлам без широкого storage permission.
- Другие приложения не имеют общего доступа к app-specific external directories других приложений.
- `MANAGE_EXTERNAL_STORAGE` не даёт доступа к чужим каталогам `Android/data`.
- SAF tree picker также ограничен системными правилами; он не является универсальным обходом Android/data.
- Termux использует отдельный app sandbox. `termux-setup-storage` создаёт доступ к общему хранилищу в рамках разрешённых API, но не отменяет запреты Android/data.

Источники:
- Android scoped storage: https://source.android.com/docs/core/storage/scoped
- Android all-files access limitations: https://developer.android.com/training/data-storage/manage-all-files
- Termux Android 11 storage note: https://github.com/termux/termux-tools/blob/master/doc/termux.1.md.in

### 2.2 Как QuickSave должен определять пути

- Не хардкодить пакет `com.chucklefish.stardewvalley`: это путь стандартной Android-установки Stardew, а SMAPI Launcher может использовать отдельный package ID и app-specific root.
- Не выводить состояние папки по результату `Directory.Exists` из Termux или файлового менеджера.
- В самом моде получать корень из SMAPI/Game API и проверять его через последовательные операции: получить путь, проверить родителя, создать тестовый файл в собственном QuickSave namespace, записать/flush/read/hash/delete, проверить ошибки.
- Не создавать заново `Mods` или `Saves`, если путь недоступен. Сначала установить, почему путь недоступен; не создавать пустой параллельный профиль.
- Snapshot storage держать рядом с данными текущего SMAPI-профиля, но отдельно от vanilla save slot и отдельно от `Mods`. Не перезаписывать папку Mods.
- App-specific external files удаляются при удалении приложения. Поэтому рабочие поколения в app sandbox не заменяют независимый экспорт/backup на пользовательское хранилище.

В точном исходнике SMAPI Android 4.3.2.5:
- `ExternalFilesDir = Application.Context.GetExternalFilesDir(null).AbsolutePath`
- `DataPath = EarlyConstants.ExternalFilesDir`
- `SavesPath = Path.Combine(Constants.DataPath, "Saves")`
- Android `Program.Main` explicitly sets `modsPath = Path.Combine(EarlyConstants.ExternalFilesDir, "Mods")`
- `RawApiVersion = 4.3.2`, `AndroidFixBugVersionCode = 5`.

Источники точного релизного commit: https://github.com/NRTnarathip/SMAPI-Android/blob/6a34bbe/src/SMAPI/Constants.cs и https://github.com/NRTnarathip/SMAPI-Android/blob/6a34bbe/src/SMAPI/Program.cs

Следствие: для пользователя с package `abc.smapi.gameloader` путь `.../Android/data/abc.smapi.gameloader/files/Saves` соответствует архитектуре SMAPI 4.3.2.5. Путь vanilla `com.chucklefish.stardewvalley` из обычной инструкции Stardew нельзя подставлять вместо SMAPI package.

### 2.3 Вывод диагностического отчёта в Downloads

- Нельзя считать прямую запись в `/storage/emulated/0/Download` гарантированной.
- Для произвольных пользовательских файлов Android рекомендует SAF; для файлов, публикуемых в Downloads, существует `MediaStore.Downloads` (Android 10+).
- Для безопасной публикации длинного отчёта применим паттерн `IS_PENDING=1` → запись → `IS_PENDING=0`; незаконченный файл не должен показываться пользователю.
- У обычного SMAPI-мода нет автоматически гарантированного SAF Activity/URI launcher bridge. Поэтому реализация экспорта в Downloads должна быть отдельным Android host integration с проверкой реальной доступности API, либо отчёт остаётся в app-specific Diagnostics до подтверждённого экспорта. Нельзя сообщать «отчёт сохранён в Downloads», если он записан только в app sandbox.

Источники:
- App-specific files и удаление при uninstall: https://developer.android.com/training/data-storage/app-specific
- MediaStore/IS_PENDING: https://developer.android.com/training/data-storage/shared/media
- MediaStore Downloads: https://developer.android.com/reference/android/provider/MediaStore.Downloads

### 2.4 Android 16 фоновые операции и жизненный цикл

Android 16 (API 36) изменяет runtime quota для JobScheduler; фоновые jobs, в том числе запущенные из foreground service, учитывают соответствующие квоты. Это не меняет синхронную работу файлового API внутри активного игрового процесса, но делает плохой идеей перенос критической части snapshot transaction в фоновые jobs.

Правила QuickSave:
- Не откладывать фиксацию snapshot в JobScheduler/WorkManager.
- Не зависеть от того, что процесс будет жить после сворачивания игры.
- Весь критический участок: capture → staging → flush → verify → journal/commit должен быть закончен до возврата из save operation.
- Для длинной диагностики можно использовать ограниченную очередь/порционную работу, но она не должна блокировать целостность снимка и не должна быть единственным источником отчёта.
- Любая ошибка записи/flush/переименования должна оставлять валидные active/previous поколения и восстанавливаемый журнал.

Источник: https://developer.android.com/develop/background-work/services/fgs/changes

## 3. Как устроено сохранение Stardew Valley

### 3.1 Vanilla SaveGame

- Сохранение состоит как минимум из основного XML-файла фермы и `SaveGameInfo`; оба файла нужны для загрузки.
- Сохранение привязано к версии игры; старый game build не должен загружать более новый save.
- В исследованном декомпилированном 1.6 source `SaveGame.getSaveEnumerator()` формирует `SaveGame`, добавляет `Game1.locations`, вызывает `cleanupBeforeSave()` для локаций и сохраняет глобальные поля: player, day/year, weather, world state, mail, orders, mine progression, `MineShaft.permanentMineChanges`, currentFloor и другие значения.
- Это означает: QuickSave должен сохранять исходные vanilla SaveGame bytes и дополнять только те runtime-данные, которые vanilla save не сохраняет корректно/полностью. Не надо дублировать без необходимости всю глобальную модель игры.

Источники:
- Save format: https://stardewvalleywiki.com/Saves
- Исследованный 1.6 decompiled source fork: https://github.com/veywrn/StardewValley/blob/master/StardewValley/SaveGame.cs

### 3.2 Save lifecycle SMAPI

Семантика событий:
- `Saving` — до записи save; подходящее место для подготовки mod save data.
- `Saved` — после записи.
- `SaveLoaded` — после чтения save и day-start initialization, до `DayStarted`.
- `DayStarted` — мир уже инициализирован; обработчики могут обновить данные/сущности на начало дня.
- `DayEnding` вызывается до начала подготовки следующего дня и до `Saving`.

Источники:
- https://stardewvalleywiki.com/Modding:Modder_Guide/APIs/Events
- https://stardewvalleywiki.com/Modding:Modder_Guide/APIs/Data

QuickSave должен сохранять порядок чужих событий и не запускать искусственный DayStarted/Content Patcher reload. Любые lifecycle subscribers должны быть вызваны с корректными IsSaving/IsLoading флагами; сбои подписчиков должны делать snapshot fail-closed.

## 4. Локация, карта и Content Patcher — разные слои

### 4.1 Location vs Map

- Location — runtime-объект и часть save graph: objects, furniture, crops, trees, NPCs, monsters, debris и т. п.
- Map — asset с tile layout, layers, tilesheets, map/tile properties. Он загружается заново из Content pipeline при загрузке save/изменении карты.
- В Stardew 1.6 новые custom locations определяются через `Data/Locations` и могут иметь `CreateOnLoad`.
- Переименование/удаление custom location может потерять её сохранённое содержимое. Отсутствующая локация при restore — не повод удалить snapshot.

Источники:
- https://stardewvalleywiki.com/Modding:Location_data
- https://github.com/Pathoschild/StardewMods/blob/develop/ContentPatcher/docs/author-guide/custom-locations.md

### 4.2 Content Patcher

- Content Patcher меняет data/map/image assets через SMAPI content pipeline.
- Патчи могут быть условными и обновляться по DayStart, LocationChange, TimeChange.
- Поэтому карта с тем же именем/размером может иметь другой tile layout, tilesheet или свойства после обновления CP pack, config, token, mod version или load order.
- Сравнение только `MapPath`, dimensions и tilesheet metadata недостаточно для точной совместимости.
- QuickSave не должен сохранять внутренний CP cache/token state и не должен делать глобальную перезагрузку Content Patcher при snapshot/restore.
- Нужен fingerprint фактически полученного base map asset/контекста патчей и раздельный fingerprint runtime generated map.

Источники:
- https://contentpatcher.com/guide/
- https://github.com/Pathoschild/StardewMods/blob/develop/ContentPatcher/docs/author-guide.md
- https://stardewvalleywiki.com/Modding:Content_Patcher

## 5. Генерируемые подземелья

### 5.1 MineShaft

Изученный 1.6 source показывает:
- `MineShaft.initNetFields()` подписывает `mapImageSource.fieldChangeEvent`; callback обращается к `base.Map.TileSheets[0]` и загружает tilesheet.
- `mapImageSource` является NetString, а Map — отдельный lazy-loaded объект; событие до загрузки карты опасно.
- `loadLevel(level)` выбирает/загружает map asset, задаёт `mapImageSource`, создаёт случайные зоны/объекты; используется отдельный instance `mineRandom`.
- Следовательно, новый MineShaft instance нельзя просто наполнить сохранённым XML-графом до готовности карты. Сначала vanilla должен создать floor и полностью инициализировать map/tilesheets; только потом допустимы валидированные DTO apply операции.
- Повторная генерация не гарантирует исходный runtime floor: часть генерации использует instance Random. Нельзя предполагать, что повторное создание floor даст тот же набор камней, монстров, лестниц, тайлов и случайных комнат.

Источник: https://github.com/veywrn/StardewValley/blob/master/StardewValley/Locations/MineShaft.cs

### 5.2 VolcanoDungeon

Изученный source показывает:
- `VolcanoDungeon` использует `Maps/Mines/VolcanoTemplate`.
- `GetLevel(name)` создаёт новый объект и вызывает `GenerateContents()` на master, либо reload map на client.
- Состояния lava, switches/gates, bridge/shortcut и generation seed/layout относятся к разным runtime полям и коллекциям.
- Нельзя считать, что копирование одной карты или только позиции игрока восстановит этаж.

Источник: https://github.com/veywrn/StardewValley/blob/master/StardewValley/Locations/VolcanoDungeon.cs

### 5.3 Следствие для DTO

- Никакого XML/JSON десериализования `MineShaft`, `VolcanoDungeon`, `GameLocation`, xTile Map, Netcode NetField или NetCollection как объектного графа.
- DTO остаётся чистой моделью данных.
- Restore должен найти/создать vanilla floor через штатный game path, дождаться готового Map, сверить base map + tilesheets + layer geometry, затем восстановить значения через живые Layer/TileSheet и публичные xTile APIs.
- Для тайлов нужен полный state: null/occupied, static/animated, sheet ID, tile index, blend, interval, frames, tile properties, frame properties, transform (`@Flip`, `@Rotation`), типизированные свойства с null.
- Перед изменением сохранить rollback DTO/refs, после apply перечитать и проверить; при любой ошибке откатить весь этаж и сообщить ошибки rollback отдельно.

## 6. Сущности и данные мира

Исследованный `GameLocation` source показывает, что список важных структур шире, чем обычные `objects`:
- `objects/netObjects`
- `terrainFeatures`
- `resourceClumps`
- `largeTerrainFeatures`
- `characters` (NPC, монстры, питомцы и другие)
- `debris`
- `furniture`
- `doors`, `interiorDoors`, `warps`
- `modData`
- runtime-only данные: временные спрайты, projectiles, critters, lights, animations и др.

Источник: https://github.com/veywrn/StardewValley/blob/master/StardewValley/GameLocation.cs

Не все runtime-only структуры являются частью постоянного save state; DTO должен явно классифицировать каждую как persisted, derived/rebuilt, transient или unsupported, а не обещать восстановить всё без разбора.

### 6.1 modData и предметы

- `modData` — string→string dictionary, синхронизируемый и сохраняемый в save. В Stardew 1.6 он есть у Item, Character, GameLocation, TerrainFeature, Building и других объектов; 1.6 добавил поля ещё нескольким типам.
- Предметы нужно идентифицировать через `QualifiedItemId`, а не только `ParentSheetIndex`: последний не является глобально уникальным для разных типов.
- Item payload должен сохранять stack, quality, item type/qualified ID, вложенное содержимое, attachments, modData и типоспецифичные свойства.
- Если мод, зарегистрировавший item ID/тип, отсутствует, QuickSave не должен создавать подмену vanilla предметом; нужен explicit partial result и сохранение исходного payload в snapshot.

Источники:
- https://stardewvalleywiki.com/Modding:Common_data_field_types
- https://stardewvalleywiki.com/Modding:Items
- https://stardewvalleywiki.com/Modding:Migrate_to_Stardew_Valley_1.6

## 7. Моды и их собственные механизмы сохранения

### 7.1 Farm Type Manager 1.26.1

Из официального FTM source подтверждено:
- FTM хранит per-save JSON sidecar отдельно от vanilla XML: `data/{SaveFolderName}_SaveData.save`.
- В QuickSave lifecycle использует `{SaveFolderName}_QuickSave_SaveData.save`.
- `SavingEvent` запускает `BeforeMidDaySave`: очищает timed spawn/monster tracking, обрабатывает expiry, записывает JSON sidecar и удаляет часть FTM-managed entities из live world перед vanilla serialization.
- `SavedEvent` завершает процесс и восстанавливает защищённые spawn-объекты.
- `DayStarted` с низким приоритетом загружает правильный sidecar, восстанавливает protected spawns и создаёт timed spawn list.
- Sidecar хранит MapName, tile, type, ID, expiration, spawn time, item/monster configuration, PersistentHP и другие данные. Это не полная копия всех свойств живого монстра/AI.
- FTM поддерживает custom Monster classes и внешние item/content pack зависимости; отсутствующий мод может сделать объект невосстановимым.

Источники:
- https://github.com/Esca-MMC/FarmTypeManager/blob/master/FarmTypeManager/Events/Compatibility/QuickSave/EnableQuickSave.cs
- https://github.com/Esca-MMC/FarmTypeManager/blob/master/FarmTypeManager/Events/Saving.cs
- https://github.com/Esca-MMC/FarmTypeManager/blob/master/FarmTypeManager/Events/Saved.cs
- https://github.com/Esca-MMC/FarmTypeManager/blob/master/FarmTypeManager/Events/DayStarted.cs
- https://github.com/Esca-MMC/FarmTypeManager/blob/master/FarmTypeManager/Classes/SavedObject.cs

QuickSave 1.5.1 уже реализует QuickSave API и exact-owner sidecar capture. При дальнейшем изменении нельзя ломать последовательность: API Saving → FTM sidecar write/extraction → vanilla snapshot → restore live FTM objects → API Saved → commit. Для load: restore exact sidecars → IsLoading=true → Loading event → vanilla load → SaveLoaded/DayStarted → завершить lifecycle и снять IsLoading. Runtime Android test остаётся обязательным.

### 7.2 SVE и Grandpa's Farm

- SVE добавляет множество локаций (публичное описание указывает 58) и поддерживает отдельные конфигурации farm maps/content packs.
- Grandpa's Farm и другие SVE maps используют Content Patcher и могут менять расположение объектов/проходов/warps по config.
- SVE/Grandpa's Farm FTM content packs могут иметь отдельные FTM sidecar owners. Их нельзя объединять в один sidecar и нельзя пропускать при сканировании.
- Нужно сравнивать mod manifest UniqueID/version, content pack identity, active config fingerprint, location names и map asset fingerprint. Изменение config/pack/version — compatibility mismatch, а не повод silently apply old tile coordinates.

Источники:
- https://www.nexusmods.com/stardewvalley/mods/3753
- https://stardewvalleyexpanded.wiki.gg/wiki/Configuration_Options
- https://github.com/Esca-MMC/FarmTypeManager

### 7.3 Item/clothing mods и Fashion Sense

- Fashion Sense поддерживает аксессуары, причёски, hats, shirts, pants, shoes и сохранённые outfits.
- Изученный Fashion Sense source подписывается на `SaveLoaded` и хранит часть выбора/цветов/идентификаторов внешности в `Game1.player.modData`; некоторые служебные ключи могут существовать со значением null.
- Это подтверждает, что для одежды важно сохранить не только предметы инвентаря, но и player.modData, а также точные item IDs/appearance IDs. Нельзя нормализовать null в пустую строку или удалять ключ.
- Моды предметов могут хранить дополнительные данные в item.modData и собственных save files/API. Одного vanilla item ID/stack недостаточно для произвольного modded item.
- Для каждого известного мода нужен адаптер/API, если его state не полностью находится в vanilla SaveGame/modData. Нельзя копировать весь каталог Mods в snapshot: это захватит конфиги, кэши, DLL и посторонние данные.
- Неизвестные сторонние sidecars классифицировать как unsupported/needs adapter, а не объявлять их сохранёнными автоматически.

Источники: https://github.com/Floogen/FashionSense/blob/07bbe541823b0ba86398d2da9996187d4204727e/FashionSense/FashionSense.cs и https://www.curseforge.com/stardewvalley/mods/fashion-sense

Источники:
- https://www.curseforge.com/stardewvalley/mods/fashion-sense
- https://stardewvalleywiki.com/Modding:Modder_Guide/APIs/Data
- https://stardewvalleywiki.com/Modding:Items

### 7.4 SpaceCore и пользовательские типы сохранения

- SpaceCore регистрирует custom types и патчит `SaveSerializer.GetSerializer`, `SaveGame.Load`, `SaveGame` save/load enumerators; он строит XML serializers с `SpaceCore.ModTypes`.
- Текущий QuickSave `TypeAudit` доверяет только vanilla/game/framework assemblies и fail-closed отклоняет внешний assembly type, включая типы SpaceCore, даже если SpaceCore зарегистрировал свой serializer. Это безопасное поведение, но не полная совместимость с SpaceCore.
- Не добавлять `SpaceCore` в общий список trusted assemblies. Нужен отдельный адаптер, который подтверждает, что конкретный runtime type зарегистрирован в текущем SaveSerializer и корректно round-trip тестируется на target Android build.

Источники: https://github.com/spacechase0/StardewValleyMods/blob/c1f7c3f8d8ce6e4d79425ab97ac011008883553d/framework/SpaceCore/Patches/SaveGamePatcher.cs и https://github.com/spacechase0/StardewValleyMods/blob/c1f7c3f8d8ce6e4d79425ab97ac011008883553d/framework/SpaceCore/Framework/SerializerManager.cs

## 8. Повторная проверка текущего QuickSave 1.5.1 DTO

На HEAD `95c474e9a7fe014cc35c9517ae88130fefdaf04a`:
- GitHub Actions: сборка успешна, 0 warnings / 0 errors, 94 offline tests PASS.
- Это offline compile/test, не Android runtime verification.
- DTO остаётся чистой границей без Stardew/xTile/Netcode runtime objects.
- SerializeSidecar всё ещё fail-closed; apply/rollback уже частично реализованы, но полный coverage gate не пройден.

### 8.1 Обнаруженные пробелы в текущем capture

1. Исправление внесено на HEAD `0a45c400`: property bags теперь хранят nullable strings; null-string остаётся присутствующим ключом с типом System.String, а null для Boolean/Int32/Single отклоняется. Schema version повышена до 2, чтобы старый формат не проходил незаметно.
2. Исправление внесено на HEAD `0a45c400`: AnimatedTile frame DTO теперь хранит собственные Properties и PropertyTypes; capture читает свойства каждого StaticTile frame.
3. `CaptureEntityPayload` отдельно захватывает `modData`, `switches` и `localSwitches`, в том числе рекурсивно для вложенных объектов. `CaptureStructuredValue` теперь сохраняет dictionary pair даже при null value. Это исправление внесено на HEAD `0a45c400`; latest CI должен подтвердить warning-free compile/tests.
4. `CollectionNames` — явный allow-list. Перед обещанием полной совместимости нужно сверить его с persisted members каждого класса MineShaft/VolcanoDungeon и GameLocation; отдельно классифицировать transient fields.
5. `CompareWithRuntime` вызывает `CaptureMap(... includeTileCells:false)`, а compatibility checker не сравнивает tile cell grid. Одинаковые MapPath/размеры/tilesheets при разных CP map patches или изменённых runtime tile cells могут пройти preflight. Нужен base-asset fingerprint, отдельный generated-floor state fingerprint и явная версия/набор активных content packs.
6. Animated frames хранятся только как sheet/index/blend/interval. Frame property metadata и runtime-specific transforms должны быть частью DTO.
7. Текущий `PropertyTypes` whitelist — Boolean/Int32/Single/String. Его надо подтвердить на целевой xTile assembly; неизвестный тип должен вызывать fail-closed, а не неявное ToString.
8. Текущий hash подтверждает целостность байтов DTO, но не подлинность и не совместимость исходной карты. В документации это надо разделять.


### 8.3 Новые проверки коллекций и узкие адаптеры (2026-12-25)

1. Capture теперь использует публичные Pairs views для dictionary-backed коллекций (objects, terrainFeatures, doors и т. п.). Обычный IEnumerable у Stardew NetDictionary/OverlaidDictionary может выдавать serialization wrapper dictionary, а не отдельные сущности; прежний обход мог классифицировать wrapper вместо записей.
2. Для interiorDoors capture использует FieldDict и сохраняет точную ссылку на InteriorDoor NetField object, не разворачивая её до bool до того, как adapter получит target. Payload включает open bit, координату и подпись retained tile (runtime type, tilesheet ID/image source, tile index); восстановление разрешает только изменение open bit при совпадении остальных данных. Map cell delta и open bit восстанавливаются в одной транзакции.
3. Для warps идентичность теперь основана на исходной клетке, а не на list index. Узкий adapter меняет только destination name/coordinates и vanilla flags; исходные координаты, runtime type и неизвестные поля должны совпадать. Добавлены строгие проверки JSON shape, identity и rollback.
4. Это не включает создание/удаление сущностей и не покрывает characters/monsters, furniture, debris, nested items/chests или mod-owned entities. SerializeSidecar остаётся закрытым до полного покрытия.

### 8.2 Подтверждение null и tile property поведения в Android SMAPI fork

Изученный `FastMapCache.Codec.cs`:
- сериализует `PropertyValue` как Bool/Int/Float/String;
- для String использует отрицательный string index для null;
- отдельно записывает свойства AnimatedTile frames;
- сохраняет `@Flip` и `@Rotation` как свойства, удаляя только default no-op zero values;
- обращается к xTile внутреннему `PropertyValue.m_value`.

Источник: https://github.com/qninhdt/sdv-very-expanded-android/blob/f997a951376798eb77a075fcce919e2a32016fd3/smapi/src/SMAPI/Mobile/Optimize/FastMapCache.Codec.cs

Это реальный код Android SMAPI fork, но не доказательство точного бинарного ABI xTile в каждом релизе. До применения reflection/UnsafeAccessor требуется сверить assembly на target build.

## 9. Требуемый порядок дальнейшей разработки

1. Исправить xTile property schema: typed value + explicit null marker; добавить тесты на null vs absent и все допустимые типы.
2. Добавить frame-level properties для AnimatedTile, включая null/type metadata.
3. Расширить entity DTO для modData, QualifiedItemId, вложенных предметов и полного allow-list с типоспецифичными сериализаторами.
4. Сделать inventory/collection coverage matrix для MineShaft, VolcanoDungeon, GameLocation, Item, Monster, TerrainFeature, ResourceClump, Debris, Furniture, doors/warps.
5. Разделить base content map fingerprint и runtime generated floor snapshot. Проверять active mod/content pack IDs, versions, configs, CP asset output.
6. Сделать restore только через vanilla-created initialized floor и публичные xTile APIs. Проверка всех данных до mutation; rollback всего этажа при ошибке.
7. Добавить fake/runtime contract tests для tile constructors, collection callbacks, modData, FTM lifecycle и crash points.
8. Проверить сборку на целевом SMAPI 4.3.2.5 / Stardew 1.6.15.3 Android; проверить фактические пути, permissions, save/load, app background/resume, low-storage, force-stop и отчёт в Downloads.
9. Только после всех тестов выпускать install ZIP в отдельную папку мода, не заменяя утверждённую 1.1 baseline и не затрагивая другие Mods.

## 10. Границы доказанного

- Android official docs подтверждают storage restrictions и Android 16 JobScheduler changes.
- Android SMAPI fork source подтверждает app-specific DataPath architecture, but exact 4.3.2.5 source build must be checked before relying on implementation details.
- Decompiled Stardew source is community-maintained and used to inspect 1.6 class behavior; it is not a signed official source release.
- FTM official GitHub source directly confirms QuickSave API and sidecar behavior.
- SVE/Nexus descriptions establish broad content scope, not every internal SVE runtime field.
- 51 offline tests passing do not establish exact world restore on Android.
