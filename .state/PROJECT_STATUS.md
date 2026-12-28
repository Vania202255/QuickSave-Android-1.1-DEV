## World Save Engine — Stage 2 (2026-12-28)

- Branch: `feat/dungeon-entity-stable-identity`; head `acd1316593312afd35c2ec6d7f0b08c7d9e3fdb3`.
- Main CI #422: SUCCESS, 184/184 tests.
- Exact runtime decompilation #53: SUCCESS (Stardew 1.6.15.3, xTile, MonoGame, SMAPI 4.3.2.5).
- Public non-NetFields assignment coverage: 84/84; four explicit legacy exclusions.
- Implemented: post-load live SaveGame/Farmer reserialization, field-by-field semantic comparison, streaming XML hashes, immutable payload sharing, WSMF2 map/loaded-texture metadata fingerprint with legacy schema-v3 compatibility.
- Texture audit is metadata-only; no Texture2D.GetData/GPU readback and no lazy asset loads.
- TEST_ONLY Android runtime probe #19 builds successfully. It checks live self-comparison and that capture/read do not change loaded-map state across Game1.locations plus nested Building.indoors. Actual Android execution and full round-trip remain pending.
- Still pending: actual Android validation of unloaded/nested map behavior, capture→vanilla load→semantic round-trip, texture metadata stability after restore, and FTM sidecar integration at final integration stage.
- No main/protected branch, PR, merge, release or lifecycle integration.

---

## Этап 3 — FTM Integration (2026-12-27)

**Статус: AUTONOMOUS MODULE + DEDICATED CI 13/13; ANDROID LIVE FTM ACCEPTANCE BLOCKED.** Source/test checkpoint `ed2f49e42bbba258f95372d5ad7eb95618e54d10`. Dedicated FTM workflow [run 52136187453](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52136187453) — SUCCESS, assembly build + 13/13 tests. Main CI [run 52135961868](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52135961868) — SUCCESS; FTM 13/13, offline 169/169, World Save 84-field probe, Dungeon 10/10, Diagnostics 19/19, Game API and whitespace checks PASS.

Использованы архивные сведения и forensic logs: три активных owners — FarmTypeManager, Grandpa's Farm FTM pack и SVE FTM pack; sidecar payload sizes 115 B / 6,533 B / 645,260 B. Rollback hardening предотвращает overwrite неожиданного live sidecar, сохраняет failed steps для retry и проверяет успешное восстановление read-back/SHA-256. Добавлены трёх-owner capture/restore/rollback и reflection fixture FTM 1.26.1.

На более позднем HEAD общий CI run 52136570123 упал в отдельном Stage 2 World Save mutation-boundary probe; в нём FTM 13/13 и offline 171/171 прошли. Android private storage, официальный FTM DLL/live event order и Android E2E не проверены. Ядро остаётся автономным; интеграции нет. Подробности: `reports/FTM_INTEGRATION_20261227_RU.md`.

## Этап 8 — Diagnostics Engine (2026-12-27)

**Статус: AUTONOMOUS CORE + 19/19 TESTS + MAIN CI PASS; ANDROID LIFECYCLE/EXPORT BLOCKED UNTIL FINAL INTEGRATION.** Source/test commit: [f7c3f6fdada7bf2e8fd86b2dacbdb9ec3928387b](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/commit/f7c3f6fdada7bf2e8fd86b2dacbdb9ec3928387b). Main build/test CI [run 52129500193](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52129500193) — SUCCESS. Exact diagnostics suite: 19/19 passed, 0 failed. Same run: offline 169/169, FTM 11/11, Dungeon policy 10/10, .NET 9 builds, Game API probe, Android assembly extractor self-test and git diff check passed. Main build retains 6 pre-existing CS8602 nullable warnings in DungeonMonsterNetFieldsCodec.cs; DiagnosticsEngine project has TreatWarningsAsErrors and produced no diagnostics warnings. TEST_ONLY package steps were skipped; no install artifact was created.

Implemented autonomous module: modules/DiagnosticsEngine (net9.0, BCL only), with DiagnosticEventInput/DiagnosticEvent contracts, session lifecycle, per-session monotonic sequence, 32-hex opaque operation correlation IDs, SHA-256-only subject identity, payload format/length/hash metadata, coverage and observed/expected counts, explicit phase/outcome/reason, exception type/HResult/stack digest only, bounded ring buffer (4,096 events / 2 MiB), dropped/rejected counters and UTF-8 JSON report serialization (4 MiB cap). Test project: tests/DiagnosticsEngine.Tests; integrated into tools/build_and_test.sh.

Isolation manually verified: no references to Stardew Valley, SMAPI, QuickSaveCore or other specialized modules; no lifecycle hooks, API subscriptions, Harmony, callbacks, game objects, file/network I/O, vanilla save mutation or direct report file writes. TryCreateReport returns bytes only. Automatic start on game entry and Downloads export after game exit are intentionally deferred to final integration. This is an autonomous diagnostics engine, not yet a live in-game diagnostics mod.

Research evidence applied: the inspected QuickSave_Android_1.5.1-dev.8 TEST_ONLY package says unsupported floor/entity states remain PARTIAL/UNKNOWN/FAILED, FTM owner/sidecar coverage must fail closed, and its isolated System.Random probe must not touch Game1.random. Historical SMAPI trace shows distinct FTM owner discovery, type audit, serialization, three sidecar captures, commit and terminal result; load separately records sidecar preparation and vanilla loader progress. The engine records these as separate events and never infers final success from an intermediate event. Existing StardewModDiagnostics 2.0 code was used only as a reference for bounded forensic capture, not as a dependency. Папка 34.7z was inspected; Нова папка.7z exceeded the 100 MiB materialization limit and was not inspected.

Stage 7 remains AUTONOMOUS ENGINE + PHYSICAL POSIX BACKEND + LINUX RESTART/PROCESS-KILL CI PASS; Android device acceptance BLOCKED (see Transaction Engine checkpoint below). Stage 8 does not authorize early integration. Remaining earlier-core work must still be completed independently before final integration.

Report: reports/DIAGNOSTICS_ENGINE_20261227_RU.md. Design: docs/superpowers/specs/2026-12-27-diagnostics-engine-design.md.

# Текущее состояние QuickSave Android

## Этап 7 — Transaction Engine (2026-12-27)

**Статус: AUTONOMOUS ENGINE + PHYSICAL POSIX BACKEND + LINUX RESTART/PROCESS-KILL CI PASS; ANDROID DEVICE ACCEPTANCE BLOCKED.** Exact source/test checkpoint: `aac4ba2e7f8385971e4329a95d46c8bc8a8fb9f2`. Latest isolated orchestration CI [run 52128655996](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52128655996) — SUCCESS, 15/15. Latest POSIX physical-store CI [run 52128656006](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52128656006) — SUCCESS; all five capability probes true. FIFO payload rejection/quarantine without blocking PASS; restart/reopen matrix 15/15 and actual child-process-kill matrix 15/15 PASS. Latest main build/test CI [run 52128656002](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52128656002) — SUCCESS; offline tests 169/169, FTM 11/11, Dungeon policy 10/10, Game API probes and whitespace checks PASS. Android-only runtime probes were skipped/blocked as designed; this is not Android acceptance.

Physical backend: `modules/TransactionEngine/AndroidPrivateTransactionStore.cs`; runtime capability probe: `modules/TransactionEngine/PosixStorageCapabilityProbe.cs`; independent tests: `tests/TransactionEngine.Tests` and `tests/TransactionEngine.Posix.Tests`. Backend uses descriptor-relative `openat(O_NOFOLLOW)`, `renameat2(RENAME_NOREPLACE)`, file/directory fsync, `flock`, canonical manifest and per-payload SHA-256, READY-last sealing, durable journal replacement, quarantine and restart-safe retired cleanup. Special-file payloads use nonblocking open and seekability validation so FIFO corruption cannot hang inspection/recovery. Directory enumeration now distinguishes EOF from libc errors and fails closed.

**Remaining acceptance:** physical/process-kill evidence is from 64-bit Linux CI only. Android 16 private-storage probe, target SMAPI app permission/lifecycle validation, Android process-kill/device power-loss tests and Android R1–R12 remain BLOCKED. Linux CI is not Android Bionic/device acceptance. Keep the kernel autonomous; do not integrate with QuickSaveCore, SaveService, ModEntry, other kernels or game lifecycle until the final integration stage. Vanilla save path, `saveWholeBackup` and `emergencyBackup` were not changed.

Подробности: `modules/TransactionEngine/README.md`, `reports/TRANSACTION_ENGINE_20261227_RU.md`, `reports/TRANSACTION_ENGINE_POSIX_PROBE_20261227_RU.md`.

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