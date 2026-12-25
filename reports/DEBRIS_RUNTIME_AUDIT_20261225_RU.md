# Runtime-аудит Debris / Chunk — Stardew Valley Android 1.6.15.3

Дата: 2026-12-25  
Ветка: `feat/dungeon-entity-stable-identity`  
Исследуемая сборка: `StardewValley.dll`, версия assembly `1.6.15.3`  
SHA-256 runtime DLL: `498a7f316c6cec8f0f89e8b91e99b810849614f03ea9c536f3e58b82a9a7c8a8`  
Артефакт декомпиляции: GitHub Actions run [51731255263](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51731255263), artifact `stardew-runtime-debris-chunk-inspection` (SHA-256 ZIP `e92dab01bfa7df0b5243da15165699c4c467dbc4c642bf48c5189c2613ffaee8`).

## Источник и воспроизводимость

Runtime DLL извлечена из сохранённого Android package part_000 скриптом `tools/extract_android_runtime_assembly.py`. Скрипт проверил ожидаемые compressed/uncompressed size и CRC32 до записи. После этого ILSpy декомпилировал именно эту DLL в `Debris.cs`, `Chunk.cs`, `Debris.il`, `Chunk.il`. Исходные части архива и игровые сохранения не изменялись.

## Debris: точный состав NetFields

`Debris.InitNetFields()` добавляет в `Debris.NetFields` следующие узлы:

- `chunks` — `NetObjectShrinkList<Chunk>`;
- `chunkType`, `sizeOfSourceRectSquares`;
- `netItemQuality`, `netChunkFinalYLevel`, `netChunkFinalYTarget`;
- `scale`, `_chunksMoveTowardsPlayer`, `DroppedByPlayerID`, `floppingFish`;
- `debrisType`, `isSinking`, `debrisMessage`;
- `nonSpriteChunkColor`, `chunksColor`, `spriteChunkSheetName`;
- `netItem` (`NetRef<Item>`), `player.NetFields` (`NetFarmerRef`), `itemId`.

`_spriteChunkSheet` — runtime texture cache, не входит в NetFields и не должна переноситься как состояние.

## Debris: состояние вне NetFields

Следующие поля являются обычным CLR-состоянием и должны иметь отдельное представление в DTO:

| Поле | Тип | Значение для восстановления |
|---|---|---|
| `relativeXPosition` | float | горизонтальное смещение числового popup относительно `toHover` |
| `timeSinceDoneBouncing` | float | возраст/таймер затухания и удаления |
| `movingUp` | bool | режим начального движения/отскока |
| `isFishable` | bool | режим притягивания рыбы |
| `movingFinalYLevel` | bool | активность перемещения целевой высоты |
| `animationTimer` | float | таймер анимации GoldCoin |
| `timeBeforeReturnToDroppingPlayer` | int | задержка перед возвратом к игроку; default 1200 |
| `toHover` | `Character` | обычная CLR-ссылка, не NetRef и не NetField |

`toHover` нельзя сериализовать как произвольный объект. Нужен ограниченный reference token: для персонажа эта ссылка должна разрешаться в ровно один объект текущего этажа по уже существующему stable character identity; для Farmer — по `UniqueMultiplayerID`. Null остаётся null. Неоднозначная, внешняя или неподдерживаемая ссылка должна отклонять восстановление до первой мутации.

## Chunk: точный состав

`Chunk.NetFields` содержит:

- `position.NetFields`, `xVelocity`, `yVelocity`;
- `sinkTimer`, `netDebrisType`;
- `xSpriteSheet`, `ySpriteSheet`;
- `netScale`, `netAlpha`;
- `hasPassedRestingLineOnce`.

Обычные CLR-поля каждого Chunk:

- `bounces` (int);
- `bob` (float);
- `hitWall` (bool);
- `rotation` (float);
- `rotationVelocity` (float).

`randomOffset` — свойство-псевдоним `netDebrisType.Value`, отдельным CLR-полем не является. Количество и порядок Chunk входят в состояние `Debris.chunks`; нельзя сохранять только NetFields родителя, игнорируя CLR-поля каждого вложенного Chunk.

## Дополнительный runtime-аудит Netcode primitives

Повторная декомпиляция той же `StardewValley.dll` подтвердила:

- `NetObjectShrinkList<T>` хранит элементы через `NetArray<T, NetRef<T>>`; `ReadFull` и `WriteFull` делегируют полному массиву. `NetArray.ReadFull` читает длину, очищает прежние slots, создаёт новый `NetRef<T>` для каждого slot и вызывает его `ReadFull`. Это переменная коллекция реальных Chunk, а не фиксированный набор двух полей. `NetObjectShrinkList` перечисляет только ненулевые targets, сохраняя внутренние null slots в NetArray payload; CLR DTO должен соответствовать числу и порядку активных Chunk после NetFields restore.
- `NetFarmerRef` содержит только `defined` и `uid`, не добавляет собственных event callbacks. Его `Value` ищет Farmer через `Game1.getAllFarmers()` по `UniqueMultiplayerID`. Ссылка `Debris.player` поэтому восстанавливается через штатный NetFields UID-путь.
- `NetRefBase<T, TSelf>.ReadFull` читает тип из payload и создаёт объект через `Activator.CreateInstance(type)`, затем читает его полный NetFields state. Следовательно, embedded type manifest обязателен и должен быть проверен до вызова `ReadFull`; неизвестные/modded runtime-типы недопустимы.
- `NetRefBase.Serializer` может включать XML serialization; такой путь не должен разрешаться. `OnConflictResolve` callbacks тоже должны быть пустыми или иметь точную reviewed allow-list.
- `NetFields.ReadFull` читает фиксированные поля в порядке регистрации, а `WriteFull` пишет их в том же порядке. Schema fingerprint должен описывать фиксированную структуру, а не текущее количество Chunk или наличие/отсутствие dynamic NetRef target.

У `NetArray` есть ещё один derived cursor: private `appendPosition`. `NetArray.ReadFull` очищает и заново заполняет внутренний `elements`, но не обновляет `appendPosition`. У нового `Debris()` cursor равен нулю; после чтения непустой `chunks` следующий `Chunks.Add` мог бы перезаписать первый slot. Штатный Debris добавляет Chunk только в `InitializeChunks` при конструировании и далее удаляет их, но восстановленный объект должен иметь корректный append cursor и для последующих модификаций. После NetFields read нужно проверить точный runtime layout и установить `NetArray.appendPosition` в физическое число slots (`elements.Count`, включая null holes), а не в активный `Chunks.Count`. Это derived cursor; он не входит в payload.

Дополнительный важный эффект конструктора: `Chunk()` выполняет `Game1.random.Next(1900, 2401)`, чтобы инициализировать `sinkTimer`. `NetRefBase.ReadFull` создаёт каждый вложенный Chunk через `Activator.CreateInstance(type)`, то есть восстановление списка Chunk потребляет глобальный `Game1.random`, даже если сохранённый `sinkTimer` затем перезаписывает случайное значение. Сохранение только `MineShaft.mineRandom` этого не компенсирует. Production Debris restore сохраняет и восстанавливает точное состояние обоих глобальных потоков `Game1.random` и `Game1.recentMultiplayerRandom` вокруг полного NetFields read, включая исключительный путь; обе ссылки также проверяются на неизменность. Проверка обоих RNG после restore является отдельным assertion.

Это подтверждает, что factory-safe restore должен сначала создать пустой точный vanilla Debris, проверить root schema, embedded type names и callbacks, затем прочитать полный NetFields payload. После этого CLR codec проверяет совпадение количества Chunk и восстанавливает обычные поля. Фактическая способность NetArray восстановить пустую коллекцию из полного payload всё ещё требует live Android round-trip.

### GameLocation.debris collection

В точной runtime-сборке `GameLocation.debris` объявлен как `Netcode.NetCollection<Debris>` и включён в `GameLocation.NetFields` под именем `debris`. `NetCollection<T>` хранит GUID-ключи в приватном `NetGuidDictionary<T, NetRef<T>> elements` и отдельно поддерживает упорядоченные `guids`/`list` списки через `OnValueAdded`, `OnValueRemoved` и `OnValueTargetUpdated`. Публичный `NetCollection.Add(T)` генерирует новый GUID, поэтому production adapter заранее проверяет приватное поле `elements`, затем вызывает на нём штатный `NetDictionary.Add(Guid, TValue)` с сохранённым GUID. Этот метод создаёт NetRef и вызывает те же dictionary callbacks, которые обновляют NetCollection list/guids и parent/root wiring. `NetDictionary.Count()` — метод, а не property; его точная сигнатура подтверждена повторной декомпиляцией. Публичные `ContainsGuid`, `GuidOf` и `Remove(Guid)` доступны; `Remove(Guid)` возвращает void, поэтому rollback проверяет отсутствие GUID после вызова. Adapter сверяет одновременно `NetCollection.Count` и `NetDictionary.Count()`, точные ссылки, GUID и порядок; rollback удаляет добавления в обратном порядке и проверяет восстановление исходной пустой коллекции. GameLocation сам добавляет/удаляет Debris через эту коллекцию; она участвует в NetFields graph location. `DungeonEntityCollectionDeltaPlanner` сортирует identity keys лексикографически, поэтому Debris key кодирует zero-padded order и GUID вместе (например, `debris:00000003:<guidN>#0`); adapter проверяет непрерывные order indices и уникальные GUID, затем добавляет в сохранённом порядке. Точный runtime-код сохранён в artifact `stardew-runtime-debris-chunk-inspection` run [51736722867](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51736722867).

### Порядок разрешения `toHover`

Ссылка `toHover` разрешается во время preflight по factory-generated character records **до** любых membership mutations. Для NPC дополнительно требуется, чтобы тот же stable key присутствовал в сохранённой коллекции characters; иначе snapshot отклоняется, поскольку такой NPC будет удалён и ссылка стала бы dangling. Для Farmer разрешение выполняется по `UniqueMultiplayerID`. Для matched Debris adapter требует, чтобы существующее поле `toHover` ссылалось именно на тот же объект Character/Farmer, который разрешён из factory records; совпадения одного текстового token недостаточно. Для добавляемого Debris уже разрешённая ссылка сохраняется в prepared object и назначается после NetFields/CLR восстановления. Неоднозначный, отсутствующий, modded или не сохранённый Character/Farmer приводит к отказу до первой мутации.

## Вывод для реализации

Безопасный контракт Debris должен состоять из трёх согласованных частей:

1. **NetFields payload** — полный `Debris.NetFields.WriteFull`, включая коллекцию реальных Chunk, Item/Player NetRef state и сетевые значения Chunk.
2. **CLR payload** — перечисленные CLR-поля Debris и CLR-поля каждого Chunk; без текстурного cache.
3. **Reference binding** — отдельный token для `toHover`, который разрешается только после восстановления characters/monsters.

Production-порядок: во время preflight валидировать все saved hover tokens, создать detached `new Debris()` и восстановить NetFields/CLR; до mutation проверить schema, embedded types, callbacks, chunk count, append cursor и exact hover binding. Затем применить map/scalars и поддерживаемые entity/character изменения; добавление новых Debris в `GameLocation.debris` выполняется последним через сохранённые GUID. Matched Debris остаются неизменными; любой matched payload delta, factory Debris removal/replacement или mixed matched-plus-added collection fail-closed. Добавления транзакционны; rollback удаляет только добавленные GUID и проверяет исходную пустую коллекцию.

Не следует повторно запускать `InitializeChunks`, генерацию случайных скоростей или игровые update-методы для воссоздания сохранённого состояния: они потребляют RNG и меняют физическое состояние. Production path использует factory-safe `new Debris()` + полный проверенный NetFields read + отдельный CLR restore, сохраняя оба глобальных RNG-потока; живой Android round-trip всё ещё обязателен.

## Текущий статус

- Runtime DLL извлечена и проверена; реальные C# и IL для Debris/Chunk сохранены в CI artifact.
- Повторная декомпиляция Netcode подтверждает `NetFarmerRef`, `NetCollection`, `NetGuidDictionary`, `NetFieldDictionary` и `NetDictionary`; `NetDictionary.Add(Guid, TValue)`, `Count()`, `Remove(TKey)` и callback behavior проверены по точному runtime source. Artifact: `stardew-runtime-debris-chunk-inspection`, workflow [run 51736722867](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51736722867).
- `DungeonDebrisClrStateCodec` подключён к `DungeonStateCapture.CaptureEntityPayloadJson` и отдельному CLR DTO.
- `DungeonDebrisNetFieldsCodec` подключён к capture/restore: dynamic Item NetRef, Chunk shrink-list, callback/type allow-list, full read/write equality, appendPosition normalization и сохранение `Game1.random` + `Game1.recentMultiplayerRandom`.
- `DungeonDebrisHoverReference` формирует stable Farmer/NPC tokens; capture отвергает NPC, отсутствующего в той же floor character collection. Restore preflight проверяет saved membership, factory identity и exact object reference для matched Debris.
- `DungeonDebrisRestoreAdapter` принимает только неизменённые matched Debris; in-place mutation fail-closed.
- `DungeonDebrisCollectionRestoreAdapter` поддерживает только saved additions в пустую factory collection: точный GUID/order, preflight private NetCollection elements/Add/Count metadata, post-apply count/reference/GUID verification и reverse GUID rollback. Removals, replacements и mixed membership остаются запрещены.
- Game API probe содержит Android-only проверки CLR DTO для resource/item Debris, Debris NetFields round-trip для resource/item Debris, обоих RNG streams, Chunk append cursor и NetCollection GUID/order/rollback. Linux runner компилирует probe, но пропускает live Stardew execution. В SMAPI добавлены log markers: `Generated-floor Debris capture validated`, `Generated-floor Debris preflight passed`, `Generated-floor Debris collection applied`.
- Последняя source/test/package CI проверка: commit `adc340ed933728f87334721d1dc0e9d2fb4f4b75`, [run 51737964674](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51737964674) — **SUCCESS**, build 0 warnings / 0 errors, `PASSED=116`, `FAILED=0`; тестовый ZIP собран и загружен как artifact `17829957578`.
- Installable TEST_ONLY ZIP: `QuickSave_Android_1.5.1-dev.3_TEST_ONLY.zip`. SHA-256: `a0afac3ea18b13772b7e998c5378ba62d3cc4962f13178af367833de66a37025`. ZIP structure verified: `Mods/QuickSave/manifest.json`, `QuickSave.dll`, `i18n/default.json`, `i18n/ru.json`, `TEST_ONLY_README_RU.txt`.
- Пакет создан только для сбора Android evidence по явному запросу пользователя; это не production release. Android runtime proof всё ещё отсутствует, production release gate закрыт.

## Следующие технические шаги

1. Установить TEST_ONLY build на Android 16 / Stardew Valley 1.6.15.3 / SMAPI Android 4.3.2.5 и выполнить R8: resource Debris, item Debris с несколькими Chunk, Item NetRef, `toHover`, оба RNG streams, append cursor и GUID/order/rollback.
2. Если live graph выявит callback/type layout, которого нет в allow-list, исправить codec fail-closed и повторить CI до нового теста на устройстве.
3. Проверить повторный QuickSave/QuickLoad того же generated floor и штатный vanilla save/reload исходного слота; обычный мир остаётся на vanilla save path, sidecar содержит ровно один текущий generated floor.
4. Проверить Android private-storage read/write/move/export, Chest/Monster live restore и FTM 1.26.1 sidecar coverage каждого активного owner.
5. Не снимать Android production release gate и не публиковать release/tag до PASS evidence по обязательным device checks. TEST_ONLY ZIP существует только для выполнения этих проверок.
