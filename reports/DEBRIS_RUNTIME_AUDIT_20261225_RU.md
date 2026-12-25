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
- `NetFarmerRef` содержит только `defined` и `uid`. Его `Value` ищет Farmer через `Game1.getAllFarmers()` по `UniqueMultiplayerID`. Ссылка `Debris.player` поэтому восстанавливается через штатный NetFields UID-путь.
- `NetRefBase<T, TSelf>.ReadFull` читает тип из payload и создаёт объект через `Activator.CreateInstance(type)`, затем читает его полный NetFields state. Следовательно, embedded type manifest обязателен и должен быть проверен до вызова `ReadFull`; неизвестные/modded runtime-типы недопустимы.
- `NetRefBase.Serializer` может включать XML serialization; такой путь не должен разрешаться. `OnConflictResolve` callbacks тоже должны быть пустыми или иметь точную reviewed allow-list.
- `NetFields.ReadFull` читает фиксированные поля в порядке регистрации, а `WriteFull` пишет их в том же порядке. Schema fingerprint должен описывать фиксированную структуру, а не текущее количество Chunk или наличие/отсутствие dynamic NetRef target.

У `NetArray` есть ещё один derived cursor: private `appendPosition`. `NetArray.ReadFull` очищает и заново заполняет внутренний `elements`, но не обновляет `appendPosition`. У нового `Debris()` cursor равен нулю; после чтения непустой `chunks` следующий `Chunks.Add` мог бы перезаписать первый slot. Штатный Debris добавляет Chunk только в `InitializeChunks` при конструировании и далее удаляет их, но восстановленный объект должен иметь корректный append cursor и для последующих модификаций. После NetFields read нужно проверить точный runtime layout и установить `NetArray.appendPosition` в физическое число slots (`elements.Count`, включая null holes), а не в активный `Chunks.Count`. Это derived cursor; он не входит в payload.

Дополнительный важный эффект конструктора: `Chunk()` выполняет `Game1.random.Next(1900, 2401)`, чтобы инициализировать `sinkTimer`. `NetRefBase.ReadFull` создаёт каждый вложенный Chunk через `Activator.CreateInstance(type)`, то есть восстановление списка Chunk потребляет глобальный `Game1.random`, даже если сохранённый `sinkTimer` затем перезаписывает случайное значение. Сохранение только `MineShaft.mineRandom` этого не компенсирует. Production Debris restore обязан сохранить и восстановить точное состояние `Game1.random` вокруг полного NetFields read (включая исключительный путь), либо доказать другой путь создания Chunk без RNG draw. Проверка RNG после restore должна быть отдельным assertion.

Это подтверждает, что factory-safe restore должен сначала создать пустой точный vanilla Debris, проверить root schema, embedded type names и callbacks, затем прочитать полный NetFields payload. После этого CLR codec проверяет совпадение количества Chunk и восстанавливает обычные поля. Фактическая способность NetArray восстановить пустую коллекцию из полного payload всё ещё требует live Android round-trip.

### GameLocation.debris collection

В точной runtime-сборке `GameLocation.debris` объявлен как `Netcode.NetCollection<Debris>` (это подтверждено индексом типов самой runtime DLL) и включён в `GameLocation.NetFields` под именем `debris`. `NetCollection<T>` хранит GUID-ключи в `NetGuidDictionary<T, NetRef<T>> elements` и отдельно поддерживает упорядоченные `guids`/ `list` списки через `OnValueAdded`, `OnValueRemoved` и `OnValueTargetUpdated`. Публичный `Add(T)` генерирует новый GUID; для точного restore требуется сохранить исходный GUID каждого Debris и вставить объект в `elements` с этим GUID, чтобы штатные callbacks восстановили list/guids в том же порядке. `GuidOf(Debris)` и `Remove(Guid)` доступны публично. Это не обычный `List<Debris>`: добавление/удаление должно проходить через штатный NetCollection API, чтобы сохранить parent/root wiring. GameLocation сам добавляет и удаляет Debris через `debris.Add`, `RemoveAt` и `RemoveWhere`; коллекция участвует в штатном NetFields graph location. Поэтому отдельный collection adapter обязан сохранять точные исходные ссылки и порядок, применять изменения через NetCollection, проверять membership и восстанавливать исходные ссылки при rollback. Дополнительно: `DungeonEntityCollectionDeltaPlanner` сортирует identity keys лексикографически, поэтому исходный порядок `NetCollection` нельзя полагать на порядок DTO. Debris key должен кодировать zero-padded order и GUID вместе (например, `debris:00000003:<guidN>#0`); adapter проверяет непрерывные order indices и уникальные GUID, затем добавляет в сохранённом порядке. Так сохраняются и порядок `list`, и GUID-identity. Точный внутренний контракт NetCollection/NetList проверяется отдельной runtime-декомпиляцией.

### Порядок разрешения `toHover`

Ссылка `toHover` должна разрешаться во время preflight по factory-generated character records **до** применения удаления умерших/исчезнувших Monster из `GameLocation.characters`. Тогда можно сохранить точную ссылку на объект, который factory создал, даже если membership plan позднее удалит его из коллекции: Debris продолжит удерживать сам объект. Prepared Debris restore должен сохранить эту уже разрешённую ссылку и назначить её после NetFields/CLR восстановления. Если target отсутствует в factory records и не является известным Farmer по multiplayer ID, preflight отклоняет поколение. Нельзя разрешать token повторным поиском после character-removal phase.

## Вывод для реализации

Безопасный контракт Debris должен состоять из трёх согласованных частей:

1. **NetFields payload** — полный `Debris.NetFields.WriteFull`, включая коллекцию реальных Chunk, Item/Player NetRef state и сетевые значения Chunk.
2. **CLR payload** — перечисленные CLR-поля Debris и CLR-поля каждого Chunk; без текстурного cache.
3. **Reference binding** — отдельный token для `toHover`, который разрешается только после восстановления characters/monsters.

Порядок восстановления: map/scalars и обычные коллекции → characters/monsters → NetFields/CLR для существующих Debris → добавление восстановленных Debris в `GameLocation.debris` последним. Добавления должны быть транзакционными; rollback обязан вернуть исходный список и исходные ссылки. Если factory уже создал Debris, а безопасное сопоставление с сохранёнными объектами невозможно, preflight должен fail closed.

Не следует повторно запускать `InitializeChunks`, генерацию случайных скоростей или игровые update-методы для воссоздания сохранённого состояния: они потребляют RNG и меняют физическое состояние. Нужны factory-safe `new Debris()` + проверенный NetFields restore и отдельное восстановление CLR state; этот путь ещё требует Android runtime round-trip.

## Текущий статус

- Runtime DLL извлечена и проверена; реальные C# и IL для Debris/Chunk сохранены в CI artifact.
- Offline CI для исправленного Game API probe: [run 51731154305](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51731154305) — SUCCESS.
- Диагностический NetFields probe проверяет именно реальные Chunk instances из `Debris.chunks`, а не независимый пустой Chunk.
- Добавлен отдельный версионированный `DungeonDebrisClrStateCodec`: он покрывает CLR-поля Debris/Chunk, сериализацию DTO, точное количество Chunk и guarded `toHover` resolution. Offline CI [run 51731820432](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51731820432) — SUCCESS, `PASSED=116`, `FAILED=0`.
- Этот CLR codec пока изолированный: он ещё не подключён к `CaptureEntityRecords`, DTO NetFields payload или production restore transaction.
- Живой graph/callback audit и NetFields read/write round-trip всё ещё требуют Android runtime. Для точного изучения Netcode graph primitives добавлен повторный decompile workflow; его результат ожидается.
- Производственный Debris adapter и collection membership transaction ещё не реализованы. `toHover` rebinding существует только на уровне проверенного CLR codec, не в игровом restore path. До полной интеграции Debris остаётся fail-closed; это не объявляется поддержкой.

## Следующие технические шаги

1. Добавить versioned CLR DTO и точный capture/restore для Debris + Chunk.
2. Добавить Debris NetFields codec со schema/callback allow-list; сначала подтвердить live graph на Android.
3. Добавить stable `toHover` token и строгий resolver для текущего этажа.
4. Добавить отдельный транзакционный adapter для `GameLocation.debris`, включая rollback и post-restore equality.
5. Добавить regression tests для 0/1/N chunks, null/non-null `toHover`, Item/Resource/Sprite/Number debris, CLR timer fields, partial apply rollback и exact collection order.
6. Только после этого снимать fail-closed guard и проверять полный generated-floor round-trip на Android. Обычный world-save path, vanilla save и правило одного текущего generated floor остаются неизменными.
