# QuickSave Android — реестр проблем и техническое исследование

Дата: 21.12.2026  
Целевая среда: Stardew Valley Android 1.6.15.3 (Build 26177), SMAPI Android 4.3.2.5.

## Краткий вывод

QuickSave Android 1.0 не восстанавливает полноценное состояние игрового момента. Он формирует отдельный vanilla-format XML и загружает его через штатный `SaveGame.Load`, но vanilla save graph не содержит нескольких важных runtime-полей. Штатная загрузка затем возвращает игрока к кровати/дому. Поэтому сообщение `LOAD OK` в 1.0 подтверждает завершение конвейера загрузки, но не равенство загруженного состояния состоянию на момент QuickSave.

Диагностический архив пользователя содержит активный QuickSave XML размером около 9.6 MB и vanilla save XML около 8.2 MB. В QuickSave XML отсутствует поле `timeOfDay`; в сериализованном Farmer также нет текущих `Position` и активной локации. Это согласуется с кодом загрузчика игры: `SaveGame.Load` выбирает `lastSleepLocation`/`lastSleepPoint`, иначе переводит игрока в `FarmHouse`.

## Проблемы по приоритету

### P0 — неверное восстановление момента времени (подтверждено)

**Симптом:** после QuickLoad игрок возвращается к утреннему состоянию обычной загрузки вместо времени нажатия QuickSave.

**Причина:** `Game1.timeOfDay` не записывается в vanilla `SaveGame` XML. Загрузка штатного сохранения создаёт состояние нового игрового дня/утреннее состояние. Старый QuickSave не имел отдельного runtime-state sidecar.

**Решение в 1.1-dev:** сохранять `timeOfDay` в проверяемые метаданные каждого поколения; сначала пытаться восстановить на специализированной стадии `LoadStageChanged:Preloaded/Loaded`, затем повторно на `SaveLoaded` и после всех обработчиков `DayStarted`.

Важное уточнение: документация SMAPI говорит, что `SaveLoaded` вызывается непосредственно перед `DayStarted`, а к `DayStarted` мир уже инициализирован. Поэтому одной подписки на `SaveLoaded` недостаточно, чтобы гарантировать, что исходная day-start инициализация использовала сохранённое время. `LoadStageChanged:Preloaded/Loaded` выбран как более ранняя низкоуровневая точка; её точный порядок на SMAPI Android 4.3.2.5 нужно подтвердить на устройстве, поскольку специализированные стадии могут меняться между версиями.

### P0 — неверная локация и позиция игрока (подтверждено архитектурой загрузчика)

**Симптом:** загрузчик может возвращать игрока к кровати/в дом, а не к месту, где он нажал QuickSave.

**Причина:** штатный загрузчик явно устанавливает `Game1.currentLocation` на последнюю кровать или `FarmHouse` и назначает позицию из `lastSleepPoint`. Текущая runtime-позиция не является полным полем vanilla SaveGame XML.

**Решение в 1.1-dev:** записывать `NameOrUniqueName`, мировые координаты `Farmer.Position.X/Y` и `FacingDirection`; восстанавливать `Game1.currentLocation`, `Farmer.currentLocation`, карту, позицию и направление на ранней стадии загрузки и повторно после SMAPI load events.

### P0 — статус LOAD OK не доказывает корректность состояния

**Симптом:** старый журнал сообщает `LOAD OK`, хотя пользователь видит не тот игровой момент.

**Причина:** завершение `SaveGame.Load`/`SaveLoaded`/`DayStarted` проверялось, но не сравнивалось с данными runtime-снимка.

**Решение в 1.1-dev:** различать `LOAD OK` и `LOAD PARTIAL`; успешный статус разрешён только при наличии и применении runtime-state. Старые поколения 1.0 продолжают читаться, но помечаются как legacy/partial, потому что у них нет времени, локации и позиции.

### P1 — Farm Type Manager 1.26.1: sidecar не получен (подтверждено журналом; точная причина ещё расследуется)

**Доказательства из журнала:**

- FTM owner найден: `.`;
- подписчики QuickSave API: `saving=1`, `saved=1`;
- `ftmFiles=0`;
- `FTM_PRESENT_NO_SIDECAR`;
- при загрузке `restored=0`.

Это значит, что обработчики QuickSave API были подписаны, но QuickSave не нашёл файл `*_QuickSave_SaveData.save` в ожидаемом каталоге `data` владельца. Нельзя утверждать, что FTM не имеет никакого состояния: отсутствие файла может означать неверный путь/имя, отсутствие sidecar для текущего состояния или неправильную структуру установки.

**Дополнительный признак:** SMAPI одновременно сообщает, что файлы модов лежат непосредственно в `Mods`, а `i18n` загружается как отдельный ошибочный мод. `owner='.'` означает, что manifest самого FTM или одного из FTM content packs был обнаружен непосредственно в корне `Mods`. Это ненормальная структура установки и вероятный фактор неправильного поиска sidecar.

**Решение:**

1. Установить FTM в `Mods/FarmTypeManager/` со всем содержимым и manifest внутри.
2. В 1.1-dev исправлен конкретный дефект обхода: корневой `manifest.json` больше не останавливает рекурсивный поиск вложенного FTM; добавлен тест на сценарий `owner="."` плюс вложенный `FarmTypeManager`.
3. Убедиться, что QuickSave API сохраняет `IsSaving` на всём интервале события.
4. Зафиксировать реальный путь и точное имя sidecar, созданного FTM 1.26.1; не расширять whitelist файлов наугад.
5. Диагностика владельца, каталога `data` и числа файлов-кандидатов добавлена в 1.1-dev.
6. Протестировать на ферме, где FTM content pack действительно создал отслеживаемые объекты/спавны.

Публичный readme FTM описывает установку, каталог `FarmTypeManager/data` и API для content packs, но не документирует полный QuickSave sidecar persistence contract. Поэтому точный sidecar-контракт должен подтверждаться фактическим кодом/поведением FTM 1.26.1, а не только публичным readme.

### P1 — устаревшая модель в управляющем скрипте (QS-01, workflow issue)

В исходном `run_quicksave_chain.sh` была модель `opencode/flint-v1.1-free`, у которой пользователь ранее получал `free usage limit reached`; отсутствовала доступная `opencode/big-pickle`. В 1.1-dev скрипт обновлён на восемь выбранных пользователем моделей, `flint` удалён, `big-pickle` добавлен. Модели, отсутствующие в `opencode models` или не прошедшие короткий preflight, пропускаются, а цепочка продолжает работу со следующей моделью. Скрипт не запускался в этой задаче.

### P1 — устаревшие SHA-256 в историческом release отчёте (QS-02)

В унаследованном 1.0 `CHECKSUMS.txt` и Session 25 handoff присутствуют суммы предыдущих ZIP, которые не должны использоваться как актуальные. В 1.1-dev `CHECKSUMS.txt` помечен `HISTORICAL ONLY`; никаких 1.1 release hashes пока нет, потому что installable ZIP/DLL не собраны. Для нового source ZIP будет создан внешний `.sha256` после окончательной упаковки. Старые отчёты 1.0 не переписывались задним числом.

### P1/P2 — неполный комплект для повторной сборки (QS-03)

Исходный архив 1.0 ссылается на `lib/*.dll`, но папки `lib/` в архиве нет. 1.1-dev не притворяется self-contained: добавлен `tools/build_and_test.sh`, который до сборки проверяет обязательные reference DLL и сообщает точный список отсутствующих файлов. Точные DLL, их версии и SHA-256 должны быть получены из правильного Android toolchain; произвольные DLL не скачивать и не подменять.

### P1 — reference assemblies старее целевой игры (QS-04)

Исторические материалы используют Stardew Valley 1.6.15.2/build 26086, а целевая среда пользователя — 1.6.15.3/build 26177 и SMAPI Android 4.3.2.5. Это не доказательство поломки, но API/runtime совместимость не подтверждена. В 1.1-dev build заблокирован до появления точных refs; .NET 9 и exact SMAPI refs также обязательны.

### P0 — небезопасное удаление временной папки загрузки (QS-05, подтверждено исходником)

В старой версии `PrepareLoadStaging` удаляла существующую `QuickSaveAndroidLoadTemp` рекурсивно до проверки владельца. `DeleteLoadStagingDir` проверяла имя и нахождение под `Saves`, но не требовала доказательства, что каталог создан именно текущим QuickSave. Это риск удаления чужого каталога с совпавшим именем.

**Решение в 1.1-dev:**
- уникальная папка на каждую загрузку: `QuickSaveAndroidLoadTemp` + 32 hex GUID (без `_`, чтобы не влиять на разбор имени слота игрой);
- `.quicksave-owner` с форматом, owner ID, temp name, attempt ID и временем;
- существующий путь никогда не перезаписывается;
- удаление разрешается только при совпадении маркера, точном прямом расположении под `Saves`, ожидаемом attempt ID (кроме stale cleanup), отсутствии subdirectories и неожиданных файлов, а также отсутствии reparse point на корне/папке/файлах;
- старые фиксированные папки 1.0 без маркера не удаляются автоматически;
- stale cleanup обходит только новые имена и удаляет только папки с доказанным владением.

Добавлены offline-тесты: валидный владелец удаляется; папка без маркера, с чужим attempt, неожиданным файлом или вне Saves остаётся нетронутой. Runtime Android test обязателен.

### P1 — общий фиксированный каталог offline-тестов (QS-06, подтверждено исходником)

Старый тестовый runner удалял `/data/data/com.termux/files/usr/tmp/opencode/qs-tests-tmp` целиком перед запуском. Это общий фиксированный путь; параллельный процесс или чужие данные могли быть удалены.

**Решение в 1.1-dev:** каждый запуск получает собственный каталог через `.NET Directory.CreateTempSubdirectory("quicksave-tests-")`; на Unix API создаёт private temp subdirectory. Удаляется только этот каталог, созданный текущим тестовым процессом, и только после успешного прогона. При ошибках артефакты сохраняются и путь выводится в консоль. Вложенный `within-root` test path также перенесён внутрь текущего уникального каталога.

### P2 — сознательный компромисс SnapshotBuilder

`SnapshotBuilder` пропускает `GameLocation.cleanupBeforeSave()` и trinket unapply, чтобы не мутировать живой мир. Это не доказанная ошибка, и в 1.1-dev поведение не менялось. Последствия должны проверяться сравнением с vanilla save на тестовой копии; любые будущие cleanup операции должны быть строго обратимыми и защищены `finally`.

### P2 — fail-closed аудит неизвестных типов

Не ослаблять текущую блокировку неизвестных external/runtime types в polymorphic slots ради успешного сохранения. Неизвестный тип должен приводить к отказу до commit, а не к частичному snapshot.

### P1 — изоляция данных 1.0 и 1.1

Generation format 2 нужен, чтобы старая 1.0 не могла молча принять новые mid-day поколения без runtime-state. Чтобы не затронуть старые active/previous поколения, 1.1-dev использует отдельный каталог `Saves/QuickSaveAndroid_1.1`; старое `Saves/QuickSaveAndroid` остаётся нетронутым. Автоматического переноса 1.0 поколений в 1.1 пока нет. Если пользователь позже захочет миграцию, она должна быть отдельной read-only проверяемой операцией с резервной копией.

### P2 — согласованность истории сессии 25

В материалах 1.0 есть противоречие между `.state/PROJECT_STATUS.md` и отчётом Session 25 о том, менялся ли `SaveService`. Это проблема достоверности отчётности, не игровая ошибка. В 1.1-dev исходный архив сохранён как база, а все новые изменения выделены в отдельном changelog/status-файле; историю 1.0 задним числом не переписывали.

### P1 — SVE 1.15.11 / встроенный JsonAssets ItemMigrator (source-level cause found; Android runtime confirmation pending)

**Ошибка из Android-журнала:**

`ArgumentNullException: Value cannot be null. (Parameter 'path1')`  
`System.IO.Path.Combine(String path1, String path2, String path3)`  
`JsonAssets.ItemMigrator.LoadDictionary(...)`  
`StardewValleyExpanded.ModEntry.OnSaveLoaded(...)`.

Исходник SVE 1.15.11 `Third Party/JA/ItemMigrator.cs` показывает точное выражение:

`Path.Combine(Constants.CurrentSavePath, "JsonAssets", filename)`.

SMAPI `Constants.CurrentSavePath` вычисляет текущую папку из `Game1.GetSaveGameName(false)` и `Game1.uniqueIDForThisGame`, ожидая каталог `<saveName>_<uniqueID>`; если такой каталог не существует, свойство возвращает null. QuickSave 1.4 загружал staging под именем `QuickSaveAndroidLoadTemp...`, а исходное имя фермы восстанавливал только после завершения `SaveLoaded`. Поэтому в обработчике SVE SMAPI искал путь для временного имени, которого нет в стандартной структуре папок. Это объясняет именно null в первом аргументе Path.Combine и связывает ошибку с взаимодействием staged load и SVE, а не с отсутствующим отдельным модом Json Assets.

**Исправление в ветке `quicksave-1.4.1-runtime-state-fix`:**

- На стадии SMAPI `Preloaded` QuickSave возвращает исходное имя сохранения до обычных `SaveLoaded` обработчиков.
- До вызова сторонних обработчиков QuickSave проверяет `Constants.CurrentSavePath` и пишет точный путь или предупреждение.
- Исключение SVE не подавляется, файлы SVE/Json Assets не изменяются.

**Проверка, ещё обязательная на Android:**

1. Сравнить обычную загрузку исходной фермы и QuickLoad нового поколения.
2. В логе QuickLoad должна появиться строка `SMAPI CurrentSavePath is available before SaveLoaded handlers`.
3. Убедиться, что `ItemMigrator` больше не выдаёт `ArgumentNullException(path1)`.
4. Если ошибка возникает и при обычной загрузке, отдельно проверить установку code mod SVE, `[CP]` и `[FTM]` пакетов и передать автору SVE лог.
5. Не устанавливать отдельный Json Assets наугад: в данном стеке выполняется встроенный в SVE `ItemMigrator`.

### P1 — динамические шахты, Пещера Черепа и вулканические этажи (snapshot gap addressed; Android runtime pending)

Сгенерированные этажи не покрываются одним только списком `Game1.locations`: игра держит активные экземпляры шахт и вулканических этажей в отдельных статических коллекциях `MineShaft.activeMines` и `VolcanoDungeon.activeLevels`. В QuickSave 1.4 эти объекты не попадали в vanilla `SaveGame.locations`, поэтому после загрузки runtime-позиция могла вернуться на `UndergroundMine95`, но сам этаж генерировался заново.

В 1.4.1 QuickSave добавляет активные generated levels в сериализуемый список локаций, переносит их обратно в игровые статические коллекции на `Preloaded` и сверяет число восстановленных этажей с метаданными поколения. Несовпадение даёт `LOAD PARTIAL`, а не ложный `LOAD OK`.

Это source-level implementation; сохранение карты/объектов/монстров и точного состояния шахты, Пещеры Черепа и вулкана всё ещё должно быть подтверждено тестом на Android. Старые поколения 1.4 без `dynamicStateVersion=1` не содержат этих данных и должны быть пересозданы новой версией.

### P1 — несовпадение структуры Mods

SMAPI явно сообщает:

- файлы модов находятся прямо в `Mods` и игнорируются;
- `i18n` содержит файлы, но не содержит `manifest.json`, поэтому ошибочно определяется как отдельный мод.

**Решение:** каждый мод — отдельная папка с собственным `manifest.json`; папка `i18n` должна находиться внутри папки QuickSave, а не прямо в `Mods`.

### P2 — целевые игровые reference assemblies не совпадают с устройством

Старый проект документирует Android reference assemblies Stardew 1.6.15.24156 / 1.6.15.2. Пользователь запускает 1.6.15.3 Build 26177. Новая версия должна компилироваться против точных Android assemblies этой версии. Исходный архив проекта не содержит `lib/*.dll`, а текущая среда сборки здесь не имеет .NET SDK.

**Решение:** собрать в Termux/OpenCode с .NET 9 и reference assemblies из SMAPI Android toolchain для Stardew 1.6.15.3. Не выдавать сборку против старых refs за проверенную.

### P2 — ограниченная совместимость модовых состояний

Vanilla SaveGame XML не является универсальным снимком внутренних данных всех SMAPI-модов. FTM имеет отдельный путь совместимости; другие моды могут иметь собственные внутренние кэши, runtime-состояние и обработчики загрузки.

**Решение:** список поддерживаемых интеграций должен быть явным. Не объявлять «совместимо со всеми модами» без индивидуального теста.

### P2 — Android runtime-проверки отсутствуют для новой реализации

Офлайн-тесты и компиляция не доказывают правильное восстановление мира на телефоне. Для 1.1 обязательны проверки: сохранение в нескольких игровых временах, в разных локациях, с перемещением и изменением инвентаря, FTM sidecar и обычная/QuickLoad загрузка с SVE.

### P2 — 5 ошибок PatoShield в агрегате SMAPI

В предоставленном фрагменте указано `PatoShield — 5 errors`, но сами пять сообщений не показаны. Их нельзя классифицировать без raw log. Не приписывать их QuickSave.

## Обязательная Android runtime-приёмка (после сборки)

На отдельной копии сохранения выполнить R1–R12 из исходного handoff: правильная установка/manifest; создание и проверка generation/hash/XML; active→previous rotation; A/B state restore в разное время и локациях; обычный vanilla save после QuickLoad должен идти в исходный слот; безопасное восстановление имени после ошибки; изоляция двух слотов; FTM A/B/stale/interrupted/rollback; сравнение SVE обычной загрузки и QuickLoad; аварийное завершение на staging/commit этапах; сенсорные кнопки Android; проверка неповреждённости vanilla save и backup. Каждый тест получает ровно один статус: PASS / FAIL / BLOCKED / NOT TESTED. Offline tests не заменяют эти проверки.

## Android storage caution

Не сканировать весь `/storage/emulated/0` и не обходить Android scoped storage широкими разрешениями. Использовать фактические SMAPI/game providers для `Saves` и `Mods`, фиксировать их реальные пути и доступность. При недоступном Mods root — явное предупреждение и ограниченная настройка пути, а не неограниченный поиск.

## Веб-источники и технические основания

1. Stardew Valley decompiled SaveGame source mirror — `SaveGame.getSaveEnumerator()` и `SaveGame.Load()`:
   - https://github.com/WeDias/StardewValley/blob/main/SaveGame.cs
   - Сериализатор формирует `SaveGame` из текущего `Game1.player` и `Game1.locations`; поле `timeOfDay` в этом графе не обнаружено.
   - Загрузчик в конце устанавливает игрока в последнюю кровать или `FarmHouse`.
   - Это зеркало декомпилированного исходного кода, не официальный исходный репозиторий ConcernedApe; сверять с Android 1.6.15.3 reference assemblies при сборке.
2. SMAPI events wiki:
   - https://wiki.stardewvalley.net/Modding:Modder_Guide/APIs/Events
   - `SaveLoaded` происходит после собственного day-start initialization игры и непосредственно перед mod `DayStarted`; `TimeChanged` вызывается после изменения часов с интервалом 10 игровых минут.
   - `LoadStageChanged` exposes lower-level loading stages earlier than the normal `SaveLoaded`/`DayStarted` flow; these stages are less stable and must be tested on the exact Android SMAPI build.
3. Farm Type Manager readme:
   - https://github.com/Esca-MMC/FarmTypeManager/blob/master/readme.md
   - Описывает установку FTM, каталог `FarmTypeManager/data` и публичный `IFtmApi`; публичный API readme не описывает QuickSave sidecar persistence.
4. SMAPI Android installation wiki:
   - https://stardewvalleywiki.com/Modding:Installing_SMAPI_on_Android
   - Android SMAPI всё ещё экспериментален; некоторые моды могут не работать.
6. SMAPI Android 4.3.2.5 release listing:
   - https://www.nexusmods.com/stardewvalley/mods/44436
7. SMAPI mod folder structure:
   - https://stardewvalleywiki.com/Modding:Game_folder
   - Каждый мод должен находиться в собственной подпапке с `manifest.json`.
8. SVE troubleshooting:
   - https://github-wiki-see.page/m/FlashShifter/StardewValleyExpanded/wiki/troubleshooting
   - Сообщение SMAPI «contains files, but none of them is manifest.json» у SVE обозначено как результат неправильной установки; code/CP/FTM компоненты должны быть расположены корректно.
9. Публичное сообщение с той же SVE `ItemMigrator` ошибкой (13.03.2025):
   - https://www.taptap.cn/moment/649305011796315684
   - Подтверждает, что аналогичная ошибка существовала отдельно от данного QuickSave; не доказывает конкретный фикс.
10. SMAPI Android source build requirements:
   - Release list подтверждает точный SMAPI Android 4.3.2.5-(1775226918), совпадающий с журналом пользователя: https://github.com/NRTnarathip/SMAPI-Android/releases
   - Build guide требует .NET 9 и game assemblies из APK `Assemblies-1.6.15.3`: https://github.com/NRTnarathip/SMAPI-Android-Launcher/blob/master/Launcher/docs/building.md
   - Текущий публичный mod-reference-assemblies набор основан на SMAPI 4.4.0, поэтому он не заменяет точные SMAPI 4.3.2.5 refs: https://github.com/StardewModders/mod-reference-assemblies

## Исторический статус 1.1-dev (2026-12-19)

- Добавлен `RuntimeSnapshotState.cs`.
- Добавлен `LoadStagingOwnership.cs`: уникальные staging-папки с marker ownership и fail-closed deletion.
- Тестовый runner перешёл с фиксированного Termux temp path на уникальную папку каждого запуска.
- В generation metadata добавлены `runtimeStateVersion`, `timeOfDay`, `locationName`, `playerX`, `playerY`, `facingDirection`; поля защищены уже существующей SHA-256 подписью `READY -> QuickSave.meta`.
- Состояние восстанавливается в `SaveLoaded`, затем повторно после всех `DayStarted` handlers.
- Старые поколения 1.0 остаются читаемыми, но должны отображаться как `LOAD PARTIAL`, потому что runtime-state в них отсутствует.
- Добавлены проверки валидности runtime metadata и офлайн-тесты на legacy и повреждённые метаданные.
- Исправлен обход FTM: корневой `manifest.json` больше не останавливает поиск вложенного `Mods/FarmTypeManager`; добавлено предупреждение о FTM/FTM content-pack manifest в корне Mods и диагностика отсутствующего `data` каталога/числа sidecar-файлов.
- Добавлена ранняя попытка runtime-state restore через `Specialized.LoadStageChanged` на стадии `Loaded`; точный порядок события на Android ещё требует теста.
- Добавлены offline-тесты staging ownership: marker, attempt, path containment, unexpected files.

## Исторические незакрытые пункты 1.1-dev

- FTM sidecar 1.26.1: путь/имя/условия создания должны быть подтверждены на устройстве.
- Состояние NPC и других модов после восстановления времени: требует runtime-теста.
- Реальный Android-тест не выполнен.

## Дополнение: QuickSave 1.4.1-test.1

- Точная source-level причина SVE `ItemMigrator` установлена: временное имя staging активно во время SVE `SaveLoaded`, из-за чего SMAPI `Constants.CurrentSavePath` не находит стандартную папку `<saveName>_<uniqueID>` и возвращает null.
- Ветка `quicksave-1.4.1-runtime-state-fix` восстанавливает исходное имя на `Preloaded` до сторонних `SaveLoaded` обработчиков и логирует `Constants.CurrentSavePath`.
- `DynamicLocationSnapshot` включает `MineShaft.activeMines` и `VolcanoDungeon.activeLevels` в snapshot, а затем reattach-ит десериализованные generated levels до runtime location restore.
- FTM capture ограничен точным sidecar текущей фермы + unique ID; временные staging sidecars игнорируются. При загрузке старых поколений полный manifest проверяется, но временные staging entries не восстанавливаются; живые временные файлы кэшируются в карантин, а FTM assessment считает только ожидаемые current-save entries.
- Offline/build проверки не заменяют Android runtime test. Проверить SVE, FTM, обычную шахту, Пещеру Черепа, вулкан и обычное сохранение после QuickLoad по `docs/ANDROID_TEST_1.4.1_RU.md`.
