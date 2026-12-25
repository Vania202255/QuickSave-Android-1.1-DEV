# Текущее состояние QuickSave Android

- Версия кода: source head `163a6aadeacb7d7761915650fee511f333fc5b4d` в `feat/dungeon-entity-stable-identity`.
- Последний упакованный install ZIP остаётся dev.8 от более раннего commit; он НЕ содержит targeted location lookup cache fix. Следующую тестовую сборку выпускать как dev.9 после floor adapter stage.
- Состояние: активная разработка; `PROJECT_COMPLETE: NO`; release-ready: NO.
- Защищённые ветки и утверждённая рабочая база 1.1 не изменялись.

## Последняя успешная проверка source/test

- CI [run 51863619133](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51863619133) на commit `163a6aadeacb7d7761915650fee511f333fc5b4d`: **SUCCESS**.
- Build succeeded; offline tests: `PASSED=128`, `FAILED=0`; exact target Game API probe, runtime assembly extractor, whitespace check and TEST_ONLY packaging passed.
- Game API probe подтвердил точный `Game1._locationLookup` тип `Dictionary<string,GameLocation>`; `flushLocationLookup` очищает весь словарь.
- `Game1.getLocationFromNameInLocationsList` dispatches to `MineShaft.GetMine(name)` and `VolcanoDungeon.GetLevel(name,isStructure)`, then registers the returned floor in `Game1.locations` and `_locationLookup`.
- `MineShaft.GetMine` creates a missing MineShaft, calls `generateContents()`, then adds it to `activeMines`. `VolcanoDungeon.GetLevel` creates a missing VolcanoDungeon, calls `GenerateContents(Boolean)`, then adds it to `activeLevels`.
- Exact vanilla Monster constructor inventory was emitted by Game API probe; 29 concrete vanilla monster types were inspected. Most expose parameterless and Vector2 constructors; several require mineLevel/mineArea/direction/variant parameters.
- New `DungeonLocationLookupCache` snapshots/restores the exact lookup dictionary and removes only entries for the target floor name or references to its exact instances. Rollback no longer calls global `Game1.flushLocationLookup`.
- `ClearGeneratedCachesForLoad` now removes only target floor entries from `Game1.locations`, `MineShaft.activeMines`, `VolcanoDungeon.activeLevels`, and lookup dictionary. It also detaches a stale `Game1.currentLocation` reference to the target floor before lookup can return the previous instance.
- Character identity remains fail-closed; character list-index mutations disabled. NetLocationRef callback guard remains exact. Startup isolated System.Random probe still needs Android SMAPI log.

## Current correctness blockers / next implementation

- Replace the normal generated-floor router with `IDungeonFloorAdapter`/`DungeonFloorAdapterRegistry`.
- MineShaft custom factory candidate: `new MineShaft(level, savedLoadedMapNumber)`, register manually, call `loadLevel` and `chooseLevelType`, do NOT call `GetMine`/`generateContents`/ `findLadder`/ `populateLevel`; restore map/entity DTO. BrownSpots and all loadLevel side effects need explicit capture/validation.
- Volcano custom factory candidate: `new VolcanoDungeon(level)`, set saved `generationSeed/layoutIndex`, call `GenerateLevel` directly, not `GetLevel`/`GenerateContents`. Scope `Game1.currentLocation` and isolate the observed Game1.random Bat-variant draw without rewinding global RNG.
- Add CollectionIndex/schema migration, deterministic factory fingerprint, typed monster/entity creation adapters, and transactional rollback before enabling snapshot-only membership changes.
- Debris/Chunk restore remains narrow; Android E2E QuickSave → QuickLoad and R1–R12 are not performed. Linux CI/decompilation are not Android device validation.
- Do not install the earlier dev.8 ZIP as the current build; it predates the targeted lookup cache changes. Next package is dev.9.

## Исторические проверки source/test (не использовать как текущий статус)

- Последний проверенный source/test commit на рабочей ветке: `aa3435da20ef26a3b4df2040413fbd337c0da0b2` (FTM manifest discovery with SMAPI trailing commas).
- CI run [51851069063 / run #101](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51851069063) на этом точном commit — **SUCCESS**; build-and-test job завершился успешно, включая metadata JSON, package tooling, .NET build/offline tests/Game API probe, runtime assembly extractor self-test, whitespace check и TEST_ONLY packaging/upload.
- Artifact: `QuickSave_Android_1.5.1-dev.6_TEST_ONLY`, artifact ID `17873457408`, digest загруженного GitHub artifact: `sha256:509e197ecb77debfe4120b9fff83ea8dd601ad9712632a1491be6ea3c797211c`. Это digest контейнера GitHub Actions artifact, не SHA-256 внутреннего mod ZIP.
- Этот CI SUCCESS не подтверждает Android runtime. Все Android-only live checks остаются BLOCKED до проверки на устройстве.
- Предыдущий commit `109295ae13f802072f9edcf2d7dbc6e179abe618` и его подробные количественные результаты сохранены ниже как отдельная предыдущая проверка; не переносить её test counts на commit `aa3435d`.


- Последний проверенный source/test + tooling commit: `109295ae13f802072f9edcf2d7dbc6e179abe618`.
- CI: [run 51845417077](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51845417077) — **SUCCESS**.
- .NET 9 build: 0 warnings, 0 errors; offline tests: `PASSED=122`, `FAILED=0`. Metadata JSON, vendored package tooling, runtime assembly extractor self-test and whitespace check passed. Game API probe compiled; Android-only live checks still require the device.
- Game API probe собран. Linux runner пропускает Android-only live Stardew object checks, включая Debris/Chunk NetFields graph, Item NetRef, CLR DTO для resource/item Debris, оба RNG streams, append cursor и NetCollection runtime behavior. В SMAPI добавлены log markers успешного Debris capture/preflight/apply.
- Test-only ZIP: `QuickSave_Android_1.5.1-dev.6_TEST_ONLY.zip`; artifact [run 51845417077](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51845417077), artifact ID `17871935775`.
- SHA-256 installable ZIP: `9c02546f7f1dfda477bd906cfbbdac4676616ad36cc2bb3989ddaf91a6f67be8`. ZIP structure verified: `Mods/QuickSave/manifest.json`, `QuickSave.dll`, `i18n/default.json`, `i18n/ru.json`, `TEST_ONLY_README_RU.txt`.
- В этот commit интегрированы безопасные JSON/ZIP package tools; обычный world-save/dungeon runtime source не изменялся. Android-only checks по-прежнему не выполнялись на Linux.

## Реальная Android runtime DLL

- Stardew Valley Android 1.6.15.3 Build 26177 runtime DLL извлечена из `part_000`; размер и CRC32 проверены.
- Runtime DLL SHA-256: `498a7f316c6cec8f0f89e8b91e99b810849614f03ea9c536f3e58b82a9a7c8a8`.
- Runtime inspection artifact: `stardew-runtime-debris-chunk-inspection`.
- Повторная декомпиляция Netcode: [run 51736722867](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51736722867) — **SUCCESS**. Проверены `NetCollection`, `NetGuidDictionary`, `NetFieldDictionary`, `NetDictionary`, `NetFarmerRef`, `NetObjectShrinkList`, `NetArray`, `NetRefBase`, `NetFieldBase` и `NetFields`.
- Подтверждены `NetDictionary.Add(Guid, TValue)`, метод `Count()` (не property), публичный `NetCollection.Remove(Guid)` с `void` return, `ContainsGuid`/`GuidOf` и callbacks, поддерживающие упорядоченные list/GUID views.
- `NetFarmerRef` хранит `defined` и `uid`, не добавляет собственных event callbacks; Farmer разрешается по `UniqueMultiplayerID`.

## Debris/Chunk implementation

- `DungeonDebrisClrStateCodec` интегрирован в `DungeonStateCapture`: versioned CLR DTO для Debris и каждого Chunk.
- `DungeonDebrisNetFieldsCodec` интегрирован в capture/restore: полный NetFields payload, динамический `NetRef<Item>`, `NetObjectShrinkList<Chunk>`, callback/type allow-list, round-trip verification.
- После `NetFields.ReadFull` нормализуется приватный `NetArray.appendPosition` в физическое число слотов, включая null slots, чтобы следующий Chunk append не перезаписывал существующий.
- Во время реконструкции сохраняются оба глобальных RNG потока: `Game1.random` и `Game1.recentMultiplayerRandom`.
- `DungeonDebrisHoverReference` использует Farmer UID и stable vanilla Character identity. Capture отвергает NPC, отсутствующего в той же floor character collection.
- Restore preflight проверяет все saved hover tokens; matched Debris обязан ссылаться на точный retained Character/Farmer object. Dangling/ambiguous/modded references fail-closed.
- `DungeonDebrisRestoreAdapter` допускает только неизменённые matched Debris; изменение существующего Debris не применяется.
- `DungeonDebrisCollectionRestoreAdapter` допускает только additions в пустую factory `GameLocation.debris` collection. Сохраняются GUID и порядок; проверяются list count и `NetDictionary.Count()`. Rollback удаляет добавления по GUID в обратном порядке и проверяет исходную пустую коллекцию.
- Factory Debris removals, replacements, mixed matched-plus-added membership, неизвестные callbacks/types и modded Debris subclasses остаются fail-closed.

## Обязательные Android runtime блокеры

1. R8 на Android 16 / Stardew Valley 1.6.15.3 / SMAPI Android 4.3.2.5: resource Debris, item Debris с несколькими Chunk, Item NetRef, CLR state, `toHover`, оба RNG streams, append cursor, GUID/order и rollback.
2. Повторный QuickSave/QuickLoad на том же generated floor; затем обычный vanilla save/reload исходного слота.
3. Проверить, что ordinary world продолжает идти через vanilla save path, а специальный sidecar содержит только один текущий generated Mine/Skull Cavern/Volcano floor.
4. Android private-storage read/write/move/export.
5. Chest и Monster live restore на Android.
6. FTM 1.26.1 sidecar coverage каждого активного owner, включая Grandpa's Farm и SVE.
7. Проверить save identity и rollback; vanilla save и его backups не изменять.

Критерии PASS/FAIL/BLOCKED: `docs/ANDROID_RUNTIME_TEST_CHECKLIST.md`. Ограничения и доказательства: `docs/KNOWN_LIMITATIONS.md`, `reports/DEBRIS_RUNTIME_AUDIT_20261225_RU.md`.

## Ключевые инварианты

- Обычный игровой мир сохраняется стандартным vanilla save path.
- One-floor scope касается только текущего сгенерированного MineShaft / Skull Cavern / VolcanoDungeon этажа, не всего мира.
- Vanilla save и резервные копии не изменять.
- FTM sidecars должны покрывать все активные FTM `FarmDataList` owners; установленные, но неактивные content packs не считаются активными. Неопределённость runtime owner resolution остаётся fail-closed.
- Неподдерживаемые состояния не сохранять частично и не выдавать за успех.

## Рабочие правила

См. `AGENTS.md`. Индекс документации: `docs/DOCUMENTATION_INDEX_RU.md`. Карта веток: `docs/BRANCH_MAP_RU.md`.