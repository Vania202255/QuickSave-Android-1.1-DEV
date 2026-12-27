# QuickSave Android 1.1 DEV — изменения

## Новая основа восстановления игрового момента
- Добавлено сохранение игрового времени `Game1.timeOfDay`.
- Добавлено сохранение активной локации `NameOrUniqueName`.
- Добавлены мировые координаты игрока и направление взгляда.
- Runtime state записывается в `QuickSave.meta`, а его целостность защищается существующим SHA-256 хешем метаданных в `READY`.
- Добавлена ранняя попытка восстановления через `Specialized.LoadStageChanged` на стадиях `Preloaded` и `Loaded`.
- Runtime state повторно применяется в `SaveLoaded` и после `DayStarted`.
- Добавлена проверка фактических значений после восстановления.
- Verifier умеет читать legacy format 1, если поколение отдельно перенесено в 1.1 store; без runtime-state оно получает `LOAD PARTIAL`. Автоматического импорта нет.

## Безопасность staging и тестовой среды
- Вместо общего `QuickSaveAndroidLoadTemp` каждая загрузка получает уникальное имя без underscore.
- Добавлен `.quicksave-owner`; удаление требует точного owner/attempt marker, прямого пути под Saves и ожидаемого содержимого. Валидированные файлы удаляются отдельно, каталог удаляется non-recursively.
- Старые фиксированные temp папки без marker автоматически не удаляются.
- Offline test runner использует приватный `Directory.CreateTempSubdirectory` на каждый запуск и сохраняет артефакты при ошибках.

## Исправление поиска FTM
- Ранее сканер прекращал обход при любом `manifest.json`, включая ошибочно размещённый manifest прямо в корне `Mods`.
- Теперь корень `Mods` продолжает сканироваться, чтобы корневой FTM content pack не скрывал вложенный `Mods/FarmTypeManager`.
- Добавлены диагностические сообщения о корневом FTM/content-pack manifest, отсутствующем `data` каталоге и количестве sidecar-файлов.
- В metadata сохраняется число и относительные пути FTM owners; QuickLoad сверяет owner count и число восстановленных sidecar-файлов и выдаёт `LOAD PARTIAL`, если FTM state неполон.
- Добавлены офлайн-тесты root manifest, FTM partial/full assessment и owner path changes.

## Проверки
- JSON и csproj XML проверены.
- Статическая проверка баланса скобок C# прошла.
- `dotnet build` и C# offline tests не запускались: в текущей среде отсутствует .NET SDK и точные Android reference assemblies.
- Android runtime test не проводился.

## Не решено
- FTM sidecar должен быть проверен на устройстве после исправления обхода папок.
- SVE ItemMigrator `path1` исключение остаётся внешней проблемой SVE/Android и требует отдельной проверки обычной загрузки.
- Поведение NPC/модовых расписаний при восстановлении времени требует реального теста.
