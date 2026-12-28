# Stardew Valley World Save Adapter

## Назначение

Адаптер связывает автономное ядро `WorldSave` с точными runtime-классами Stardew Valley 1.6.15.3 build 26177 и SMAPI 4.3.2.5. Он не подключён к QuickSaveCore, ModEntry, SaveService или игровому lifecycle.

## Текущая реализация

- Читает текущие identity и metadata.
- Рекурсивно обходит сериализуемый runtime-граф и NetFields.
- Собирает vanilla SaveGame location list из `Game1.locations`, затем рекурсивно добавляет nested interiors через `Building.indoors.Value` с reference-identity deduplication. Generated mine/volcano floors остаются за Dungeon Engine.
- Собирает Map Manifest из этого точного сериализуемого location graph.
- Читает backing field `GameLocation.map`, а не lazy property `GameLocation.Map`.
- Строит structural fingerprint уже загруженного xTile.Map.
- Читает уже существующий кэш `XnaDisplayDevice.m_tileSheetTextures` только через reflection и только если передан реальный display device.
- Проверяет загруженные Texture2D по disposal state и dimensions относительно xTile tile-image bounds; не загружает отсутствующие текстуры и не вызывает GPU readback.
- После vanilla load повторно сериализует live SaveGame/Farmer graph для semantic comparison.

## Texture fingerprint

Новый opaque формат MapFingerprint:

```text
WSMF2:<structural-sha256>:<texture-complete-flag>:<texture-sha256-or-empty>
```

Старые 64-char SHA-256 fingerprints остаются допустимыми. Сравнение texture metadata выполняется только если обе стороны имеют полный набор уже загруженных tilesheet textures. При неполном кэше проверка пропускается с диагностическим сообщением. Это предотвращает ложные отказы из-за lazy loading.

Pixel content не хешируется. Точная MonoGame Android реализация Texture2D.GetData использует OpenGL GL.ReadPixels, а SMAPI GameContentManager не предоставляет IRawTextureData для игровых XNB. GPU readback и принудительная загрузка ресурсов запрещены.

## Runtime evidence

- Exact runtime target: Stardew Valley 1.6.15.3 build 26177 / SMAPI 4.3.2.5.
- Public non-NetFields assignment audit: 84/84; четыре явных legacy exclusions.
- CI #422: 184/184 PASS.
- Exact runtime decompilation #53: SUCCESS.
- TEST_ONLY runtime probe #19: SUCCESS (build/package only; Android execution pending).

## Runtime probe

Отдельный проект `tests/WorldSave.RuntimeProbe` проверяет на Android live capture, preflight, live semantic self-comparison и неизменность набора загруженных карт. Команда: `worldsave_probe_capture`. Он не пишет и не загружает файлы сохранения, не применяет restore plan и не подписывается на lifecycle.


## Generated Floor Archive runtime catalog (Stage 3)

 
`StardewWorldFloorCatalogReader.ReadActiveFloors()` читает только существующие `MineShaft.activeMines` и `VolcanoDungeon.activeLevels`. Он не вызывает генераторы и не обращается к lazy `GameLocation.Map`.

Проверяется неизменность:
- состава и порядка `MineShaft.activeMines`;
- состава и порядка `VolcanoDungeon.activeLevels`;
- состава и порядка `Game1.locations`;
- ссылок на уже загруженные `GameLocation.map`;
- внутреннего состояния `Game1.random`.

Собираются floor identity, generation fingerprint, map fingerprint, NetFields/XML byte counts и hash, локальный RNG algorithm/hash. Неизвестный RNG layout не считается сохранённым.

**Важно:** observation всегда `PARTIAL`. Это не полный FloorSnapshot: полный сериализуемый xTile payload, asset rebinding и transactional restore пока отсутствуют.
