# Текущее состояние QuickSave Android

## Этап 7 — Transaction Engine (2026-12-27)

**Статус: автономное ядро и Linux fault-injection suite PASS; Android storage adapter и acceptance BLOCKED.** Source/test commit: `8f32c0c47b28da7a392d347a8709c0495c5d61d0`. [Изолированный CI run 52112133423](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52112133423) — SUCCESS, **15/15** тестов. [Основной CI run 52112133364](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52112133364) — SUCCESS, **169/169** offline, FTM 11/11, Dungeon policy 10/10, Game API probes и diff check PASS; 6 прежних nullable warnings в `src/Core/DungeonMonsterNetFieldsCodec.cs`.

Создан автономный `modules/TransactionEngine` с версионированными journal contracts, состояниями PREPARING/COMMITTING/ROLLING_BACK/COMMITTED, ordered mutation intents/completions, идемпотентным recovery, rollback exact initial state и quarantine. Успешная ротация оставляет только две loadable committed позиции: active и previous. Staging — непубликуемый кандидат; retired — временное место старого previous, очищаемое только после проверки и seal нового active; quarantine не является loadable поколением. Повреждённые active/previous сохраняются в quarantine и не подменяются молча.

Ядро зависит только от собственного `ITransactionStore` и BCL .NET 9. Backend обязан доказать atomic same-volume moves, durable file writes, durable directory metadata, exclusive per-slot lock и no-follow path resolution; при отсутствии любой гарантии commit отклоняется до мутаций. `Inspect` обязан возвращать evidence для каждой существующей директории, включая повреждённую; null означает только доказанное отсутствие. Реального файлового/Android adapter в этом этапе нет.

**Граница готовности:** это завершённое автономное transaction orchestration ядро с in-memory fault-injection backend, а не Android storage implementation. Не подключено к QuickSaveCore, SlotStore, SaveService, другим ядрам или игровому lifecycle. Android scoped storage, directory fsync, same-volume rename, process death/power loss и R1–R12 остаются BLOCKED. Старый `src/Core/SlotStore.cs` не переносился и не изменялся. Vanilla save path, `saveWholeBackup` и `emergencyBackup` не затронуты. Stage 7 начат раньше формального закрытия Stage 4/5 по прямому запросу пользователя, но архитектурная изоляция сохранена.

Подробности: `reports/TRANSACTION_ENGINE_20261227_RU.md`; спецификация: `docs/superpowers/specs/2026-12-27-transaction-engine-design.md`.

## Этап 6 — Integrity Engine (2026-12-27)

**Статус: STANDALONE CI PASS.** Автономное policy-ядро реализовано в `modules/IntegrityEngine`. Source/test commit: `6b9f728dacd3b73d49ba17ddfdceb5a4b98d00bd`. [Изолированный CI run 52110078023](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52110078023) — SUCCESS, **22/22** теста; .NET SDK 9.0.321, warnings-as-errors. [Основной CI run 52110078003](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52110078003) — SUCCESS, 169/169 offline, FTM 11/11, Dungeon policy 10/10, build 0 errors; 6 прежних nullable warnings в DungeonMonsterNetFieldsCodec.

Ядро проверяет schema v1 и allowlist компонентов, размер и SHA-256 payload, точное покрытие entity IDs, обычные location identity отдельно от единственного текущего generated floor, installed/active/captured/restored mod-owner sets, явные диапазоны совместимости версий, restore preflight и post-restore state. Ограничения входа: 64 MiB на payload, 256 MiB суммарно, 100 000 entity identities. Никаких project references на другие QuickSave modules, Stardew, SMAPI или FTM; только чистые DTO и BCL .NET 9.

Архивная основа — `reports/ARCHIVE_FORENSICS_20261225_RU.md`: сохранение 1.6.15.2 / целевая среда 1.6.15.3, Highlands Cavern как обычная SVE location, три активных FTM owners. Компоненты Content Patcher не классифицируются как FTM owner.

**Граница готовности:** это завершённый автономный policy slice с Linux CI, а не интегрированное ядро и не Android acceptance. Ядро не зарегистрировано в QuickSaveCore и не связано с World Save, FTM, Dungeon, Entity, ModEntry, SaveService или игровым lifecycle. Android R1–R12 остаются BLOCKED; живой capture/restore на устройстве не выполнялся. Stage 4 Dungeon и Stage 5 Entity ещё не закрыты полностью; Stage 6 начат раньше их формального закрытия по прямому запросу пользователя, но изоляция сохранена. Обычный vanilla save path и backup-механизмы не менялись.

Подробности: `reports/INTEGRITY_ENGINE_20261227_RU.md`.


## Этап 7 — Transaction Engine (2026-12-27)

**Статус: AUTONOMOUS ORCHESTRATION + POSIX PRIMITIVE PROBE PASS; PHYSICAL ANDROID STORE BLOCKED.** Кодовый контрольный commit: `934b253cda1ce92a1522cabca1a379bec8128820`; последующая запись отчёта: `c47e8c1cc1037ee7eb0b5f4d867ab38db7ab0276`. [Isolated Transaction Engine CI](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52118444756) — SUCCESS, 15/15. [POSIX capability probe](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52118444699) — SUCCESS; Linux CI подтверждает пять примитивов: renameat2(RENAME_NOREPLACE), fsync файла, fsync каталога, flock exclusive и openat(O_NOFOLLOW). [Main CI](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52118444709) — SUCCESS на том же точном code/test commit.

Добавлены `modules/TransactionEngine/PosixStorageCapabilityProbe.cs`, smoke-test project `tests/TransactionEngine.Posix.Tests` и workflow `.github/workflows/transaction-engine-posix-tests.yml`. Probe использует отдельную временную директорию под указанным private root и удаляет тестовые данные. Сохранения Stardew Valley не затрагиваются.

**Ограничение:** probe проверяет доступность низкоуровневых POSIX-примитивов, но ещё не является физической реализацией `ITransactionStore`. Необходимо реализовать Android private-storage backend, направить все операции через descriptor-relative no-follow resolution, добавить реальные filesystem/crash tests и выполнить Android 16 device acceptance. Поэтому Stage 7 пока НЕ ЗАКРЫТ; Android R1–R12 остаются BLOCKED. Ядро автономно, не связано с QuickSaveCore, SaveService, ModEntry, другими ядрами или lifecycle. Vanilla save path, `saveWholeBackup` и `emergencyBackup` не менялись.

Подробности: `reports/TRANSACTION_ENGINE_POSIX_PROBE_20261227_RU.md`.

## Этап 5 — Entity Engine

Автономное ядро и адаптеры точных базовых типов Stardew реализованы. Проверенный source commit `56c338ec1c0865109ff6b2558b59fc5a3cba35b1`. [Изолированный CI](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52010673915) — SUCCESS, 24/24 теста ядра и 19/19 тестов адаптера. [Основной CI](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52010673906) — SUCCESS, 169/169 offline, FTM 11/11, Dungeon policy 10/10, 0 ошибок сборки и 6 прежних nullable warnings.

**Границы готовности.** Поддержаны точные базовые Object, NPC и Monster при воспроизводимом состоянии. Непроверенные подклассы, ссылки и коллекции отклоняются. Полная поддержка реальных игровых разновидностей и Android runtime не доказана. Stage 5 не считать полностью закрытым для игрового мира. Android R1–R12 — BLOCKED. Ядро не интегрировано с другими ядрами или lifecycle. Подробности в `reports/ENTITY_ENGINE_20261226_RU.md`.

## Исторические контрольные точки (до Stage 6–7)

- Repository: \`Vania202255/QuickSave-Android-1.1-DEV\`; active branch: \`feat/dungeon-entity-stable-identity\`.
- Latest verified code/test commit: \`31f453915964d69ba61028e41505bf20feb04509\` (standalone Dungeon Engine policy slice).
- Stage 4 CI [run 51996868883](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51996868883) on exact code/test commit `31f453915964d69ba61028e41505bf20feb04509` — **SUCCESS**.
- .NET 9 build: 0 errors; 6 existing nullable warnings in \`src/Core/DungeonMonsterNetFieldsCodec.cs\`; separate Stardew adapter build: 0 warnings, 0 errors.
- Offline tests: \`PASSED=169\`, \`FAILED=0\`; FTM isolated tests \`11/11\`; standalone Dungeon Engine policy tests \`10/10\`.
- Exact Stardew 1.6.15.3 IL field probe: vanilla SaveGame assignments 84, adapter assignments 84, missing 0, extra 0; source-context IL windows emitted.
- NetFields shape probe confirms \`NetFields.fields\` is enumerable, NetRef/NetList wrappers enumerate values, and \`NetLongDictionary<Inventory>\` enumerates \`SerializableDictionary<long,Inventory>\` / \`KeyValuePair<long,Inventory>\`.
- TEST_ONLY artifact: \`QuickSave_Android_1.5.1-dev.8_TEST_ONLY\`, artifact ID \`17921681796\`, digest \`sha256:e16aee01c3801427597999ecc2379c7207d308e2aba2f2b306d1e63bedb759f8\`. Not a production release or Android acceptance.
- Stage 4 **Dungeon Engine — IN PROGRESS, AUTONOMOUS POLICY SLICE**: standalone \`modules/DungeonEngine\` project has no Stardew/SMAPI/QuickSaveCore dependency; current-floor identity, one-floor sidecar validation, persisted restore-target validation and fail-closed missing/extra descriptor checks are implemented. Its independent test project passes 10/10 in CI run 51996868883. Runtime factories/map restoration are not yet migrated into this module; Volcano remains fail-closed; Android RNG/device validation is BLOCKED. No module integration has been performed.\n- Stage 1 **Foundation — COMPLETE**: QuickSaveCore, registry, module contracts, lifecycle dispatcher and operation/result/error contracts.
- Stage 2 **World Save — IN PROGRESS**: independent policy project \`modules/WorldSave\` and separate Stardew adapter \`modules/WorldSave.StardewAdapter\`. Vanilla SaveGame/Farmer capture, generated MineShaft/Volcano floor exclusion, known polymorphic-slot checks, safe staged-name/busy checks before vanilla \`SaveGame.Load\`, post-load state reader and location/map manifest schema v3 are implemented.
- Schema v3 records ordinary location/interior identity, runtime type, mapPath, loaded-map state/path and SHA-256 fingerprints for already-loaded xTile maps. Fingerprint covers map/layer/sheet metadata, properties, tile cells and animated frame intervals; it does not hash raw texture pixels and does not fingerprint unloaded maps. No lazy map load, asset request or cache mutation.
- \`SaveGame.locations\` mirrors vanilla \`Game1.locations\` except generated floors reserved for Dungeon Engine; nested \`Building.indoors\` interiors are audited separately. Global inventory filtering matches vanilla \`Inventory.HasAny\` without mutating live \`FarmerTeam\`.
- Recursive NetFields audit now follows \`NetFields.fields\`, \`NetField.Value\`, \`NetRef\`, \`NetList\`, \`NetDictionary\` and serialized dictionary key/value entries. It uses a shared reference-identity cycle guard, maximum depth 64 and 100,000-node limit; unknown assemblies, inaccessible NetFields storage, getter/enumeration failures and limit overflow fail closed. Explicit public serialized members also cover location animals/crops, farmhouse fridge, building chests, chest/storage inventories, farmer lost items/quest log, team inventories/collections, special-order objectives and NPC schedule-path reference.
- Remaining Stage 2 blockers: automated semantic source/value equivalence for all 84 SaveGame fields; final audit of any remaining public non-NetFields serialized references; texture-only/unloaded-map compatibility; Android capture and host-driven vanilla \`SaveGame.Load\` round-trip. Do not mark Stage 2 complete.
- Stage 3 **FTM Integration — IMPLEMENTED / CI PASS, AUTONOMOUS**: commit \`1c6e38ce87dd4bdd6e261aaef35b4a8355b0d7d2\`; CI [51957857635](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51957857635) SUCCESS (144 passed, 0 failed). FTM remains unconnected to World Save until final integration.
- No specialized core is connected to another core, QuickSaveCore, ModEntry, SaveService or the game lifecycle. The experimental Lifecycle Bridge remains removed; direct SaveService callbacks are unchanged.
- Existing vanilla save path, \`saveWholeBackup\` and \`emergencyBackup\` were not changed. \`main\` and protected branches were not changed; no PR/merge/release created.
- Android R1–R12, runtime round-trip and release readiness remain **BLOCKED**. Linux CI and decompilation are not Android acceptance.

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