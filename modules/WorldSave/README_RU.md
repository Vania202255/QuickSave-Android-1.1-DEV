# World Save Engine

## Stage 2 — состояние на 28.12.2026

**Статус:** семантическое сравнение реализовано; Android runtime self-test готов к проверке на устройстве. Полный Android round-trip ещё не подтверждён.

- Целевая версия: Stardew Valley 1.6.15.3 build 26177, SMAPI 4.3.2.5.
- Формат снимка: schema v3.
- Ядро автономно: не подключено к QuickSaveCore, ModEntry, SaveService, другим ядрам или игровому lifecycle.
- Последняя проверка: GitHub Actions CI #422 — SUCCESS, 184/184 теста.

## Capture и restore

1. Capture читает живой runtime-граф и сериализует ванильные `SaveGame` и `Farmer` XML.
2. Coverage audit рекурсивно обходит NetFields и проверяет структурную поддержку.
3. PrepareRestore валидирует документ, identity, metadata, Map Manifest и строит изолированный restore plan.
4. После ванильной загрузки `StardewWorldSaveRuntimeStateReader.ReadCurrent()` повторно читает живой мир, строит новый `SaveGame` и сериализует фактические значения.
5. `WorldSaveEngine.CompleteRestore` сравнивает каждый прямой XML field отдельно. Проверяются атрибуты корня, пустые значения, пропуски, значения и порядок повторяющихся элементов внутри одного поля.
6. Порядок верхнеуровневых XML fields не считается различием. Исключаются только `gameVersion` и `gameVersionLabel`, если изменилась версия игры.
7. Несовпадение или невозможность выполнить сравнение приводит к fail-closed результату `PostLoadSemanticMismatch`; в диагностике указываются имена полей, но не их значения.

XML field hashes вычисляются потоково. Внутренние неизменяемые массивы не копируются повторно между документом и restore plan; публичные getter по-прежнему возвращают defensive copies.

## Map Manifest и texture metadata

- Ванильный список берётся из `Game1.locations`; затем сериализуемый граф рекурсивно расширяется через `Building.indoors.Value` с дедупликацией по reference identity. Генерируемые этажи шахт и вулкана остаются ответственностью Dungeon Engine.
- Manifest читает backing field `GameLocation.map`, `mapPath` и `loadedMapPath` без обращения к lazy `GameLocation.Map` getter.
- Fingerprint карты строится по уже загруженному `xTile.Map`; метод не загружает карты и content assets.
- Формат fingerprint: `WSMF2:<structural-sha256>:<texture-complete-flag>:<texture-sha256-or-empty>`.
- Старые 64-символьные schema-v3 fingerprints поддерживаются; сравнение с новым форматом идёт по structural hash. Версия schema не менялась.
- Для уже загруженных текстур читается кэш `xTile.Display.XnaDisplayDevice.m_tileSheetTextures`. Проверяются наличие, `IsDisposed`, ширина/высота относительно точных xTile tile-image bounds, ImageSource и metadata tilesheet.
- Не вызываются `LoadTileSheet`, `ContentManager.Load` или `Texture2D.GetData`; незагруженные текстуры не загружаются специально.
- Если кэш неполный, texture comparison пропускается и это отражается в сообщении успешной проверки.
- Это metadata verification, не pixel hash. Точная MonoGame Android реализация `Texture2D.GetData` использует OpenGL `GL.ReadPixels`; такой GPU readback не применяется. SMAPI GameContentManager также не предоставляет `IRawTextureData` для игровых XNB.

## Проверки

- Публичные non-NetFields поля: 84/84 назначений подтверждены точным runtime IL; четыре legacy/obsolete поля явно исключены: `countdownToWedding`, `junimoChest`, `obsolete_mailbox`, `obsolete_stats`.
- CI #419: 184 passed, 0 failed.
- Exact runtime decompilation #53: SUCCESS.
- Game API probe подтвердил точный список `Game1.locations`, отдельное включение вложенных `Building.indoors` и исключение generated mine/volcano floors.
- TEST_ONLY Android runtime probe #16: SUCCESS (пакет собран).

## Android runtime probe

Отдельный тестовый мод находится в `tests/WorldSave.RuntimeProbe`; latest package build #19 — SUCCESS. После установки его папки `WorldSaveRuntimeProbe` в Mods команда:

```text
worldsave_probe_capture
```

выполняет in-memory capture, preflight, повторное чтение живого состояния и semantic self-comparison. До и после чтения проверяется, что набор уже загруженных карт не изменился. Мод не пишет/не загружает сохранения, не применяет restore plan, не создаёт staging-файлы и не подписывается на lifecycle-события.

Это live runtime self-comparison, а не полный Android round-trip.

## Оставшиеся задачи

1. Выполнить TEST_ONLY probe на реальном Android и проверить SMAPI log.
2. Завершить runtime-проверки unloaded и nested locations, не вызывая lazy loading.
3. Провести Android capture → vanilla load → live reserialization → semantic comparison на копии сохранения.
4. Проверить стабильность texture metadata после реального restore.
5. Pixel identity ванильных XNB остаётся ограничением до появления безопасного CPU-side источника.
6. FTM-owned объекты остаются fail-closed до отдельного этапа интеграции с FTM sidecars.


## Stage 3 — World Floor Archive (в разработке)

В изолированном модуле добавлены:

- versioned `WorldFloorArchiveDocument` и `WorldFloorSnapshot`;
- строгий JSON codec: ограничение размера, запрет неизвестных и дублирующихся свойств;
- merge каталога, сохраняющий ранее заархивированные этажи, даже если они отсутствуют в текущих runtime-кэшах;
- fail-closed preflight: `RECIPE_ONLY` и `PARTIAL` не считаются пригодными для точного восстановления;
- semantic verifier, сравнивающий map/entity/NetFields/CLR/RNG/asset payloads после restore;
- 16 офлайн-регрессионных тестов.

В `WorldSave.StardewAdapter` добавлены:

- read-only каталог существующих `MineShaft.activeMines` и `VolcanoDungeon.activeLevels`;
- полный xTile tBIN map payload и отдельное сохранение `Map.ElapsedTime`;
- fingerprint текущего SMAPI и загруженных модов/content packs; он входит в fingerprint этажа, а restore preflight и map overlay отказываются работать при несовпадении манифеста;
- ограниченный по памяти потоковый SHA-256 pixel hash для каждой загруженной текстуры;
- повторная загрузка текстур временной картой и проверка совпадения asset manifest;
- tBIN decode/re-encode проверка;
- SaveSerializer XML deserialize/re-serialize проверка реального `GameLocation` с проверкой сохранения runtime-типа;
- повторная запись NetFields после XML-десериализации и побайтовое сравнение с исходным payload;
- map-only overlay transaction с rollback, проверкой map path, location identity и texture pixel hashes.

Runtime probe дополнительно проверяет неизменность `Game1.locations`, кэшей этажей, ссылок на уже загруженные карты и `Game1.random`. Команда map overlay немедленно откатывает временную подмену ссылки на карту.

**Текущий статус runtime snapshot — `PARTIAL`.** Добавлен runtime-аудит публичных CLR-полей и свойств с классификацией маршрута покрытия (map, RNG, NetFields, scalar, XML или unsupported). Если остаются неохваченные публичные члены, снимок получает `PARTIAL` и конкретные `CaptureWarnings`. Даже при полном захвате `RestoreSupported=false`: транзакционное восстановление сущностей, NetFields, CLR и RNG ещё не реализовано, поэтому restore preflight намеренно отказывает. Map-only overlay нельзя считать полным восстановлением этажа.

Никаких ссылок на DungeonEngine, QuickSaveCore, FTM или gameplay lifecycle не добавлено. Модуль остаётся автономным.


Runtime evidence: `inspect-stardew-runtime.yml` теперь дополнительно извлекает точные типы xTile `FormatManager`, `TbinFormat`, `Layer`, `Tile`, `StaticTile`, `AnimatedTile`, `TileArray`, `PropertyCollection` и `PropertyValue` из pinned `lib/xTile.dll`.
