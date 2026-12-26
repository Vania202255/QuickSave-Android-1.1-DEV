# Контракт автономного World Save

## Граница

Ядро работает с XML проекцией уже захваченного vanilla `SaveGame`. Оно не читает `Game1`, не запускает SMAPI и не вызывает сохранение или загрузку игры. Адаптер `modules/WorldSave.StardewInput` принимает отдельно подготовленный `SaveGame` и вызывает vanilla сериализатор. Он проверяет SHA-256 загруженных StardewValley и MonoGame, отклоняет процедурные локации и строит каталог имён XML типов из проверенных сборок. Версия SMAPI передаётся вызывающей стороной и отдельно не проверяется. Адаптер не создаёт снимок из Game1 и не регистрирует события. Для десериализации доступен `StardewWorldInput.CreateCatalog()`. Передаваемые версии являются утверждением вызывающей стороны, а не результатом проверки работающей игры.

Проекция сохраняет мировые поля целиком, включая вложенные XML данные. Поля игрока, клиентских настроек, обучения и версии сохранения исключены из проекции. Это не сериализатор полного файла Stardew и не механизм восстановления. Состояние сущностей внутри vanilla XML сохраняется как данные без назначения идентичности или создания сущностей.

## Источник схемы

Проверена SHA-256 файла `lib/StardewValley.dll` на исходном коммите `e625f8f72f82956d43b8bad98f09c7bdbe44cc53`. Хеш `498a7f316c6cec8f0f89e8b91e99b810849614f03ea9c536f3e58b82a9a7c8a8` совпал с `lib/REFERENCE_DLL_SHA256SUMS.txt`. Из метаданных PE/CLI прочитаны 88 публичных нестатических полей `StardewValley.SaveGame` и поля `StardewValley.GameLocation` с атрибутами XML. Это проверка метаданных, не запуск игры и не доказательство поведения сериализатора. Версия SMAPI Android 4.3.2.5 указана в `lib/REFERENCE_DLLS_VERSION.txt`.

Ссылки на источники исследования

- [Точная DLL](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/blob/e625f8f72f82956d43b8bad98f09c7bdbe44cc53/lib/StardewValley.dll)
- [Матрица полей проекта](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/blob/e625f8f72f82956d43b8bad98f09c7bdbe44cc53/docs/SAVE_GRAPH_FIELD_MATRIX.md) содержит историческую карту 1.6.15.2. Имена публичных полей отдельно сверены с указанной DLL.
- [Location data](https://stardewvalleywiki.com/Modding%3ALocation_data) описывает различие локации и карты.
- [SMAPI Android Constants](https://github.com/NRTnarathip/SMAPI-Android/blob/6a34bbe/src/SMAPI/Constants.cs) и [Program](https://github.com/NRTnarathip/SMAPI-Android/blob/6a34bbe/src/SMAPI/Program.cs) относятся к версии, указанной в документах проекта.

## Покрытие верхнего уровня

Все 69 полей ниже требуются явно. Пустая коллекция допустима. Отсутствующее поле, null, неизвестное поле, дубликат или неизвестный XML тип отклоняются. Это строгий контракт, поэтому vanilla XML, опускающий null или необязательные поля, будет отклонён. Адаптер должен доказательно представить обязательные значения, а не подставлять значения по умолчанию.

| Категория | Поля SaveGame | Статус |
|---|---|---|
| Локации и вложенные интерьеры | `locations` | XML сохраняется и проверяется наличие |
| Дата и календарь | `currentSeason`, `dayOfMonth`, `year`, `dailyLuck`, `weddingToday`, `weddingsToday` | XML сохраняется и проверяется наличие |
| Погода | `isRaining`, `isDebrisWeather`, `isLightning`, `isSnowing`, `shouldSpawnMonsters`, `locationWeather`, `weatherForTomorrow` | XML сохраняется и проверяется наличие |
| Глобальные идентификаторы и состояние | `worldStateIDs`, `uniqueIDForThisGame`, `latestID`, `CustomData`, `whichFarm` | XML сохраняется и проверяется наличие |
| Ферма, здания и общие ресурсы | `constructedBuildings`, `builders`, `cellarAssignments`, `shippingBin`, `globalInventories` | XML сохраняется и проверяется наличие |
| Прогресс мира и шахт | `lostBooksFound`, `goldenWalnuts`, `goldenWalnutsFound`, `miniShippingBinsObtained`, `mineShrineActivated`, `skullShrineActivated`, `goldenCoconutCracked`, `parrotPlatformsUnlocked`, `farmPerfect`, `foundBuriedNuts`, `checkedGarbage`, `visitsUntilY1Guarantee`, `shuffleMineChests`, `currentGemBirdIndex`, `mine_lowestLevelReached`, `mine_lowestLevelReachedForOrder`, `skullCavesDifficulty`, `minesDifficulty` | XML сохраняется и проверяется наличие |
| Общие события, задания и флаги | `broadcastedMail`, `bannedUsers`, `bundleData`, `limitedNutDrops`, `specialOrders`, `availableSpecialOrders`, `completedSpecialOrders`, `acceptedSpecialOrderTypes`, `returnedDonations`, `collectedNutTracker`, `farmerFriendships`, `junimoKartLeaderboards`, `dishOfTheDay`, `timesFedRaccoons`, `treasureTotemsUsed`, `perfectionWaivers`, `seasonOfCurrentRaccoonBundle`, `raccoonBundles`, `activatedGoldenParrot`, `daysPlayedWhenLastRaccoonBundleWasFinished`, `samBandName`, `elliottBookName`, `moveBuildingPermissionMode`, `useLegacyRandom`, `allowChatCheats`, `hasDedicatedHost`, `highestPlayerLimit` | XML сохраняется и проверяется наличие |

Для каждой обычной локации требуются имя, уникальный ключ и коллекции `objects`, `terrainFeatures`, `characters`, `buildings`, `resourceClumps`, `largeTerrainFeatures`. Требуется локация Farm. Вложенные данные сохраняются в исходном порядке. Карты xTile не входят в сериализуемые поля базового GameLocation (`map` и `mapPath` имеют XmlIgnore). Загрузка карты и проверка её ассетов остаются вне ядра. Поля подклассов, включая ферму и здания, сохраняются как XML без интерпретации.

Исключённые поля

`player`, `farmhands`, `obsolete_mailbox`, `countdownToWedding`, `obsolete_stats`, `junimoChest`, `mine_permanentMineChanges`, `options`, `splitscreenOptions`, `musicVolume`, `soundVolume`, `tutorialData`, `shopLocationsVisited`, `showTutorials`, `gameVersion`, `gameVersionLabel`, `lastAppliedSaveFix`, `hasApplied1_3_UpdateChanges`, `hasApplied1_4_UpdateChanges`.

Поля player/farmhands относятся к состоянию игроков, options и звуковые поля к настройкам, tutorial поля к обучению, поля версии и флаги миграции к формату сохранения. obsolete и junimoChest исключены как устаревшие поля по матрице проекта. mine_permanentMineChanges исключено как данные процедурных этажей. Любое новое поле отклоняется до пересмотра схемы.

## Сериализация

Версия схемы 1. Поля выводятся в фиксированном порядке, атрибуты сортируются, форматирующие пробелы между элементами удаляются. Порядок вложенных элементов сохраняется. UTF-8 без BOM. Числовые и строковые значения не переписываются. При чтении запрещены DTD и внешние сущности, ограничены размер и глубина. Проверяются версия, обязательные поля, типы xsi:type по переданному каталогу, календарь и базовые категории локаций. MineShaft и VolcanoDungeon отклоняются, как и имена с префиксами UndergroundMine и VolcanoDungeon.

Каталог типов является доверенным входом. Адаптер формирует кандидатов из публичных конкретных типов проверенных сборок с учётом XmlType. Это не доказывает, что каждый такой тип разрешён vanilla сериализатором. Не добавлять типы модов и FTM. Проверка не доказывает полноту произвольного вложенного XML и не распознаёт модифицированные данные, маскирующиеся под vanilla. Для реального захвата требуется проверка точного сериализатора, всех вложенных типов и содержимого игровых данных.

## Проверки

`dotnet run --project tests/WorldSave.Kernel.Tests/WorldSave.Kernel.Tests.csproj -c Release` предназначена для .NET 9. В среде исполнения .NET 9 SDK не найден. Чистый C# код и тесты скомпилированы встроенным компилятором .NET Framework 4.8 и выполнены на .NET Framework. Результат 21 PASS, 0 FAIL. Это не проверка .NET 9 или Android.

Проект адаптера к Stardew не компилировался и не запускался на .NET 9. Реальный XML целевой версии и игровые объекты не подавались в тесты. Совместимость с реальным vanilla сериализатором, вложенные подклассы, FTM и полнота живого снимка остаются непроверенными. Задача не включает интеграцию с другими ядрами или игровым циклом.
