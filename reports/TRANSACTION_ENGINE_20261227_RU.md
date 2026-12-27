# Этап 7 — Transaction Engine

**Дата:** 2026-12-27  
**Репозиторий:** `Vania202255/QuickSave-Android-1.1-DEV`  
**Ветка:** `feat/dungeon-entity-stable-identity`  
**Source/test commit:** `8f32c0c47b28da7a392d347a8709c0495c5d61d0`  
**Итог:** автономное orchestration ядро — PASS; Android storage adapter/device acceptance — BLOCKED.

## 1. Что создано

Новый самостоятельный .NET 9 модуль:
- `modules/TransactionEngine/QuickSave.TransactionEngine.csproj`
- `modules/TransactionEngine/TransactionContracts.cs`
- `modules/TransactionEngine/TransactionEngine.cs`
- `tests/TransactionEngine.Tests/QuickSave.TransactionEngine.Tests.csproj`
- `tests/TransactionEngine.Tests/Program.cs`
- `.github/workflows/transaction-engine-tests.yml`

Модуль не имеет ProjectReference на другие QuickSave kernels, Stardew Valley или SMAPI. Он не зарегистрирован в QuickSaveCore и не подключён к ModEntry, SaveService, старому SlotStore или игровому lifecycle.

## 2. Протокол поколений

Loadable committed areas — строго две: `active` и `previous`.

- `staging` — временный непубликуемый кандидат; seal записывается последним.
- `retired` — временное место старого previous во время ротации. Оно удаляется только после проверки нового active и durable COMMITTED journal.
- `quarantine` — не-loadable forensic storage для повреждённых, orphan или недоверенных данных.

Обычная ротация: предыдущий previous перемещается в retired, active перемещается в previous, staging перемещается в active. После проверки active и записи COMMITTED retired очищается. Повреждённый active/previous сохраняется в quarantine. При отсутствующем/повреждённом active валидный previous не продвигается автоматически и остаётся на своей позиции.

## 3. Journal и crash recovery

Реализованы фазы:
- PREPARING — фиксирует исходные active/previous identity до staging.
- COMMITTING — содержит упорядоченный mutation plan.
- ROLLING_BACK — фиксирует обратный план и прогресс.
- COMMITTED — новый active и ожидаемый previous уже проверены; остаётся cleanup.

Для каждой мутации:
1. Durable pending intent в журнале.
2. Move/quarantine/restore.
3. Повторная проверка source/destination/quarantine identity.
4. Durable completed-step update.

Повторное выполнение распознаёт уже завершённую операцию по идентичности исходной и целевой областей. Если rollback не удаётся завершить, журнал и данные сохраняются, новые записи блокируются. Нечитаемый/некорректный журнал помещается в quarantine; active/previous не меняются и автоматическая запись блокируется.

## 4. Storage capability gate

`ITransactionStore` — единственная внешняя граница ядра. Backend обязан заявить и реально обеспечить:
- atomic same-volume directory moves без overwrite;
- durable file writes;
- durable parent-directory metadata sync;
- exclusive per-slot writer lock;
- no-follow path resolution.

Если хотя бы одна capability отсутствует, commit отклоняется до мутаций. `Inspect` обязан возвращать evidence для любой существующей директории, даже повреждённой; null означает только доказанное отсутствие. Если backend не может безопасно определить наличие/identity, он должен выбросить ошибку, и ядро остановится fail-closed.

В этой реализации нет физического filesystem backend. Это намеренно оставляет platform-specific fsync, path resolution, locking и Android scoped storage за отдельной адаптерной работой, а не делает неподтверждённых заявлений о durability.

## 5. Тесты и CI

Изолированный CI [run 52112133423](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52112133423) — SUCCESS:
- **15/15** тестов;
- crash injection после каждой durable mutation boundary;
- first commit / rotation / exactly two loadable positions;
- damaged active/previous quarantine;
- PREPARING recovery, orphan staging, unreadable journal;
- rollback exact original layout, включая invalid evidence;
- idempotent recovery;
- durability capability gate, writer lock, unsafe paths и duplicate generation IDs.

Основной CI [run 52112133364](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52112133364) — SUCCESS:
- offline tests **169/169**;
- FTM **11/11**;
- Dungeon policy **10/10**;
- Game API probes и `git diff --check` PASS;
- 6 прежних CS8602 nullable warnings в `src/Core/DungeonMonsterNetFieldsCodec.cs`; Stage 7 не изменял этот файл.

## 6. Исследования и архивные источники

- GitHub: проверены текущий `src/Core/SlotStore.cs`, `tests/QuickSave.Tests/Program.cs` и исторический `archive/legacy-1.0/docs/TRANSACTION_AND_RECOVERY_1.0.md`. Использованы сценарии PREPARED/COMMITTING, READY-last, rotation, rollback, unreadable journal и crash recovery. Старый SlotStore не копировался и не менялся.
- Floot: прочитан QSL research protocol и сохранена отдельная запись `static/__dev/notes/transaction-engine-stage7.md` в QuickSave Android Research Lab. Floot использован как исследовательский журнал, не как QuickSave runtime/code repo.
- Firecrawl: проверен исходник AndroidX `AtomicFile.java` на androidx-main. Он sync-ит временный файл до rename и прямо указывает, что не предоставляет file-locking; взаимное исключение остаётся обязанностью вызывающей стороны. Источник: [AndroidX AtomicFile.java](https://github.com/androidx/androidx/blob/androidx-main/core/core/src/main/java/androidx/core/util/AtomicFile.java).
- Context7: получены сведения о `FileStream.Flush(true)`/Unix fsync. Context7 предупредил, что точного ответа для .NET 9.0.23 не нашёл и использовал документацию .NET Runtime 11.0.1. Поэтому это не считается доказательством .NET 9 или Android поведения. Отдельный durable-directory-metadata capability оставлен обязательным.
- Dropbox: поиск свежих transaction-specific binary archives не вернул доступных файлов. Дополнительный бинарный архив в этом проходе не скачивался и не распаковывался.
- Firecrawl credit usage: отображаемый остаток был 1422 до и после поиска/скрейпа; доступный индикатор не показал уменьшения. Выделенный лимит 100 не исчерпан.

## 7. Что ещё не закрыто

1. Реализовать физический `ITransactionStore` backend для Android private storage.
2. Подтвердить реальную atomic directory rename, durable journal replace, file fsync и parent-directory fsync на целевой Android/SMAPI среде.
3. Проверить lock между конкурентными writer'ами и восстановление после process kill/power loss на устройстве.
4. Пройти Android R1–R12 с disposable save.
5. Только в финальном интеграционном этапе подключать модуль к другим ядрам и QuickSaveCore.

Stage 7 начат раньше формального завершения Stage 4/5 по прямому запросу пользователя; изоляция соблюдена. Ни `main`, ни protected branches не изменялись; PR/merge/release не создавались. Установочный ZIP не создавался. Vanilla save path, `saveWholeBackup`, `emergencyBackup` и `src/Core/SlotStore.cs` не изменялись.
