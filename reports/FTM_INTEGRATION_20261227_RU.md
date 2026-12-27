# Этап 3 — FTM Integration: контрольная точка 27.12.2026

**Репозиторий:** `Vania202255/QuickSave-Android-1.1-DEV`  
**Рабочая ветка:** `feat/dungeon-entity-stable-identity`  
**Проверенный source/test checkpoint:** `ed2f49e42bbba258f95372d5ad7eb95618e54d10`  
**Dedicated workflow commit:** `fe47ae6cd09044dc84e2b7698562f7458f1aba9f`  
**Статус:** автономное FTM ядро и независимые тесты PASS; Android runtime acceptance BLOCKED.

## Данные и профиль owners

Использованы результаты исследования архивных материалов QuickSave 1.5.1-dev.8, upstream-контракта Farm Type Manager 1.26.1 и SMAPI forensic logs.

Реальный профиль активных FTM owners:
- `FarmTypeManager` — локальный FTM owner;
- `Grandpa's Farm/[FTM] Grandpa's Farm`;
- `Stardew Valley Expanded/[FTM] Stardew Valley Expanded`.

Forensic log зафиксировал sidecar sizes **115 B**, **6,533 B** и **645,260 B** соответственно. Эти размеры воспроизведены в regression test как валидные JSON payloads. Реальный load trace подтверждает обнаружение и восстановление всех трёх owners. Архивный профиль используется как тестовые данные, не как доказательство live Android acceptance.

## Реализация и hardening

Модуль `modules/FTM` остаётся отдельной .NET 9 assembly без ProjectReference на QuickSaveCore, SMAPI или Stardew Valley. FarmDataList предоставляется через узкий runtime owner source boundary.

В `src/Core/FtmSidecarStore.cs` и `modules/FTM/FtmIntegrationEngine.cs` укреплён rollback:
- неожиданный live sidecar по исходному пути больше не перезаписывается при возврате из quarantine;
- failed rollback steps не удаляются из transaction record;
- успешные обратные операции проходят read-back/size/SHA-256 verification, затем снимаются с retry списка;
- reparse-point и directory targets отвергаются;
- при неполном автоматическом rollback сохраняются transaction handle и явный `RollbackPending`.

Тесты дополнены трёх-owner layout, точными sidecar sizes, capture → manifest/hash verification → restore → exact rollback, конфликтом при возврате из quarantine и повторной попыткой rollback. Reflection fixture воспроизводит локальный FTM owner и реальные UniqueID content packs Grandpa's Farm/SVE.

## CI и тесты

### Dedicated FTM workflow

[FTM Integration isolated tests — run 52136187453](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52136187453) — **SUCCESS**:
- standalone FTM assembly build — PASS;
- integration + reflection contract tests — **13/13 passed, 0 failed**.

Добавлен workflow `.github/workflows/ftm-integration-tests.yml`, который запускает только FTM module и его test projects.

### Общая сборка проекта

[Main build/test — run 52135961868](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52135961868) — **SUCCESS**:
- FTM isolated tests 13/13;
- offline tests 169/169;
- World Save exact 1.6.15.3 source-provenance probe 84 fields — PASS;
- Dungeon Engine 10/10;
- Diagnostics Engine 19/19;
- Game API probe, Android runtime assembly extractor self-test и whitespace check — PASS.

На более позднем HEAD `ac7500dfce204f9c4d6858c0f36a7465693a1ba9` общий workflow [run 52136570123](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52136570123) завершился ошибкой в новом World Save Capture mutation-boundary probe: ожидалось две записи Farmer.gameVersion, фактически четыре. В этом же прогоне FTM isolated tests прошли 13/13, а общие offline tests — 171/171. Это отдельный Stage 2 World Save тест, не FTM failure; его исправление не входит в эту задачу.

В общей сборке также остаются шесть nullable warnings в `DungeonMonsterNetFieldsCodec.cs`; они не относятся к FTM. Android private-storage probe на Linux пропускается и не считается Android PASS.

## FTM test coverage

1. FTM отсутствует и sidecar set пуст — корректный no-op.
2. Дублирующиеся owner UniqueID — fail closed.
3. FarmDataList недоступен после DayStarted — rollback.
4. Захватываются только свежезаписанные sidecars активных owners; installed-but-inactive packs исключаются.
5. Отсутствующий sidecar активного owner и unresolved runtime owners — fail closed.
6. FarmDataList повторно разрешается после SavingEvent.
7. Изменение active owner set на restore preflight отклоняется до мутации live files.
8. Symlinked owner ancestors и symlinked live targets отвергаются.
9. Полное восстановление sidecars и точный rollback исходного live состояния.
10. Три реальных FTM owners с payload sizes 115/6533/645260 bytes проходят capture, manifest/hash validation, restore и rollback.
11. Rollback не перезаписывает неожиданный live file; failed step сохраняется и успешно повторяется после устранения конфликта.
12. Source-mirrored reflection contract FTM 1.26.1 разрешает локального owner и реальные content-pack UniqueID Grandpa's Farm/SVE.

## Изоляция и сохранность

- FTM ядро не подключено к QuickSaveCore, Transaction Engine, SaveService, ModEntry, другим специализированным ядрам или игровому циклу.
- Существующий SaveService FTM pipeline не изменялся.
- Vanilla save path, `saveWholeBackup`, `emergencyBackup`, игровые объекты и пользовательские сохранения не изменялись.
- `main` и protected branches не изменялись. PR, merge, release и production ZIP не создавались.

## Android blockers

Stage 3 не объявляется полностью принятым до выполнения на реальном Android 16 / SMAPI Android / Stardew Valley 1.6.15.3:
1. запуск с официальным FTM 1.26.1 DLL;
2. проверка точной runtime формы `FarmTypeManager.ModEntry+Utility.FarmDataList`;
3. capture всех трёх активных sidecar owners на SavingEvent;
4. restore и post-DayStarted owner re-resolution;
5. rollback/quarantine в private Mods storage;
6. повторный QuickSave/QuickLoad и последующий vanilla save/reload на disposable save.

Linux CI доказывает автономную сборку и контракты, но не Android Bionic/scoped storage, live FTM event ordering или реальную совместимость пользовательского набора модов.
