# Текущее состояние QuickSave Android

- Current source HEAD: `a689d6d5ea22cef6e3b8dc681cd0b0121646e41b` в `feat/dungeon-entity-stable-identity`.
- CI [run 51956098379](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51956098379) на точном source commit `a689d6d5ea22cef6e3b8dc681cd0b0121646e41b` — **SUCCESS**.
- .NET 9 build: succeeded; 6 существующих nullable warnings в `src/Core/DungeonMonsterNetFieldsCodec.cs`; новые предупреждения от этапа 2 не добавлены.
- Offline tests: `PASSED=141`, `FAILED=0`.
- Game API probe, runtime assembly extractor self-test, JSON/package tooling, `git diff --check` и TEST_ONLY ZIP packaging прошли.
- Linux runner явно пропустил Android-only private-storage probe, live Debris/Chunk NetFields graph и Chest NetFields restore callback. Это не Android runtime PASS.
- TEST_ONLY artifact ID `17915261374`; uploaded artifact digest `sha256:9e0820e18094686dce41b84e3e418ff878e79e37c43dc8c205afb3db47fa4cf8`; внутренний install ZIP SHA-256 `1c483bb6cb5b841971d4ca8f9c23cc15772a86799c6e82af5e26b792d7624f70`. Не production release.
- Этап 1 **COMPLETE**: QuickSaveCore, registry, module contracts v1, lifecycle dispatcher и operation/error contracts.
- Этап 2 **IMPLEMENTED / CI PASS**: `ModEntry` создаёт QuickSaveCore после существующего SaveService; зарегистрирован один реальный `SaveServiceLifecycleModule` (ID `world-save`) как переходный узкий адаптер. Он маршрутизирует `GameLaunched`, `SaveLoaded` и `ReturnedToTitle` к прежним методам SaveService.
- `UpdateTicked`, `LoadStageChanged`, `Saved` и `DayStarted` остаются на прежних прямых обработчиках. При недоступности/ошибке инициализации core применяется compatibility fallback к старым прямым lifecycle callbacks.
- Этап 2 не переносил сериализацию, save/load pipeline, FTM API/event ordering, Android pause/emergency recovery или файловые транзакции в новые модули. `saveWholeBackup` и `emergencyBackup` не менялись.
- Следующие специализированные модули не регистрируются заглушками; этапы 3–7 ещё не выполнены.
- Android R1–R12 остаются **BLOCKED**; runtime validation и release-ready статус не заявляются.
- `main`, защищённые baseline ветки, PR и releases не затрагивались.

## Исторические и технические сведения


- Версия кода: source HEAD `2b40e5ab9ddb2202630ac636ad394eb55838a2ec` в `feat/dungeon-entity-stable-identity`.
- Последняя TEST_ONLY упаковка: `QuickSave_Android_1.5.1-dev.8_TEST_ONLY`, artifact ID `17879101708`, SHA-256 `04202093304ca2eea6d8a5b279ff95173f031ab1b247febce2c0a92ffd9143d2`. Это dev.8 artifact с cache lookup и brownSpots fixes; он всё ещё не содержит floor adapter registry.
- Состояние: активная разработка; `PROJECT_COMPLETE: NO`; release-ready: NO.
- Защищённые ветки и утверждённая рабочая база 1.1 не изменялись.

## Последняя успешная проверка source/test

- CI [run 51864776445](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51864776445) на commit `2b40e5ab9ddb2202630ac636ad394eb55838a2ec`: **SUCCESS**.
- Build succeeded; offline tests: `PASSED=128`, `FAILED=0`; exact target Game API probe, Android runtime assembly extractor self-test, whitespace check and TEST_ONLY packaging passed.
- Exact Game API probe confirms `MineShaft.brownSpots` is `List<Vector2>`, `mineRandom` is `System.Random`, `forceLayout` is nullable int, `loadedMapNumber` is int; Volcano seed/layout and per-floor Random fields are present.
- `DungeonMineMutableStateCodec` now parses the captured `brownSpots` JSON array of coordinate strings, preserves order and duplicates, and rejects malformed/out-of-map values. `DungeonMineMutableStateRestoreAdapter` restores the exact list transactionally and verifies/rolls it back.
- BrownSpots were already captured in floor scalars; the gap was that the Mine mutable-state adapter did not restore them. The adapter now handles this scalar so factory-generated BrownSpots do not cause false scalar mismatches.
- Location lookup remains scoped: `DungeonLocationLookupCache` snapshots/restores exact `Dictionary<string,GameLocation>`; load removes only target floor entries and detaches stale target `Game1.currentLocation`. No global flush in this path.
- Standard router still regenerates floors: `MineShaft.GetMine` calls `generateContents`; `VolcanoDungeon.GetLevel` calls `GenerateContents(Boolean)`. Specialized floor adapters are not yet implemented.
- Character composite identity remains fail-closed; snapshot-only monster creation remains unsupported. Startup isolated System.Random probe still needs Android SMAPI log.

## Current correctness blockers / next implementation

- Implement `IDungeonFloorAdapter`/`DungeonFloorAdapterRegistry`, then specialized MineShaft and Volcano factories that bypass normal regenerating routers.
- MineShaft candidate: direct constructor with saved `loadedMapNumber/forceLayout`, register manually, call `loadLevel`/`chooseLevelType`, skip `GetMine/generateContents/findLadder/populateLevel`; BrownSpots are now restored. Audit all remaining loadLevel side effects and scalar fields.
- Volcano candidate: direct constructor, set saved `generationSeed/layoutIndex`, call `GenerateLevel` directly; bypass `GetLevel/GenerateContents/activeLevels`. Validate generationRandom state and scope currentLocation.
- Add CollectionIndex/schema migration, deterministic character factory fingerprint, typed monster/entity creation adapters, and transaction rollback before enabling snapshot-only membership changes.
- Debris/Chunk restore remains narrow; Android E2E QuickSave → QuickLoad and R1–R12 are not performed. Linux CI/decompilation are not Android device validation.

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