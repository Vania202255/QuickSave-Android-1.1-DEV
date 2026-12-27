# Этап 7 — Transaction Engine

**Дата:** 2026-12-27  
**Репозиторий:** `Vania202255/QuickSave-Android-1.1-DEV`  
**Ветка:** `feat/dungeon-entity-stable-identity`  
**Точный source/test checkpoint:** `aac4ba2e7f8385971e4329a95d46c8bc8a8fb9f2`  
**Итог:** автономное ядро и физический POSIX backend прошли Linux CI; Android device acceptance остаётся BLOCKED.

## 1. Архитектурные границы

Самостоятельный .NET 9 модуль:
- `modules/TransactionEngine/QuickSave.TransactionEngine.csproj`
- `modules/TransactionEngine/TransactionContracts.cs`
- `modules/TransactionEngine/TransactionEngine.cs`
- `modules/TransactionEngine/AndroidPrivateTransactionStore.cs`
- `modules/TransactionEngine/PosixStorageCapabilityProbe.cs`

Тестовые проекты:
- `tests/TransactionEngine.Tests` — независимая orchestration state machine.
- `tests/TransactionEngine.Posix.Tests` — физическое хранилище, POSIX primitives и restart/process-kill tests.

Модуль не имеет ProjectReference на другие QuickSave kernels, Stardew Valley или SMAPI. Он не зарегистрирован в QuickSaveCore и не подключён к ModEntry, SaveService, SlotStore или игровому lifecycle.

## 2. Протокол поколений и транзакций

Загрузочными committed-позициями являются строго две директории: `active` и `previous`.
- `staging` — временный, незагрузочный кандидат; seal `READY` создаётся последним.
- `retired` — временная позиция прежнего `previous` во время ротации; очищается только после проверки нового active и durable COMMITTED journal.
- `quarantine` — forensic storage повреждённых, orphan и недоверенных данных; никогда не является источником загрузки.

Journal phases: PREPARING, COMMITTING, ROLLING_BACK, COMMITTED. Для каждой мутации сначала durable pending intent, затем filesystem mutation, проверка идентичности source/destination/quarantine и durable completion. Recovery идемпотентен. При невозможности безопасно определить identity или завершить rollback система сохраняет журнал/данные и блокирует новые записи, а не угадывает состояние.

## 3. Физический storage backend

`AndroidPrivateTransactionStore` реализует `ITransactionStore` через POSIX libc:
- descriptor-relative `openat` traversal с `O_NOFOLLOW`;
- атомарные same-volume moves через `renameat2(RENAME_NOREPLACE)`;
- durable file writes через `FileStream.Flush(true)`;
- directory metadata через `fsync(directoryFd)`;
- независимый per-slot writer lock через `flock(LOCK_EX | LOCK_NB)`;
- точный payload SHA-256 inventory, canonical manifest SHA-256 и seal-last generation;
- атомарное durable journal replacement;
- карантин повреждённых поколений и restart-safe retired cleanup.

Capability probe проверяет все пять обязательных возможностей и не допускает commit при неполной поддержке.

Защитные исправления последнего прохода:
- повреждённый FIFO payload открывается nonblocking и отвергается по отсутствию seekable-file semantics; он не может навсегда заблокировать Inspect/Recover;
- ошибки `readdir` отличены от нормального EOF; ошибки перечисления директории приводят к fail-closed отказу, а не к неполному inventory;
- тест проверяет quarantine поколения с FIFO без зависания и без продвижения его в previous.

## 4. Проверки и CI на точном checkpoint

Все три workflow завершились SUCCESS на source/test checkpoint `aac4ba2e7f8385971e4329a95d46c8bc8a8fb9f2`:

- [Transaction Engine isolated tests — run 52128655996](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52128655996): **15/15**.
- [Transaction Engine POSIX capability probe — run 52128656006](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52128656006):
  - AtomicSameVolumeMoves=True
  - DurableFileWrites=True
  - DurableDirectoryMetadata=True
  - ExclusiveWriterLock=True
  - NoFollowPathResolution=True
  - FIFO payload rejected and quarantined without blocking;
  - restart/reopen fault-injection: **15/15**;
  - actual child-process termination and recovery: **15/15**;
  - lock contention, commit/rotation, payload tamper, quarantine, reopen persistence and retired cleanup: PASS.
- [QuickSave main build/test — run 52128656002](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/52128656002): **SUCCESS**; offline tests **169/169**, FTM **11/11**, Dungeon policy **10/10**, Game API probes and `git diff --check` PASS. Android-only live runtime checks were skipped because this runner is Linux; skips are not Android passes.

## 5. Что остаётся до закрытия Stage 7

1. Запустить capability probe и физический backend на Android 16 в private storage именно SMAPI-приложения.
2. Подтвердить реальные Bionic symbols, storage permissions, atomic moves и durable file/directory sync на устройстве.
3. Провести forced process-kill и device restart/power-loss tests на Android.
4. Выполнить Android R1–R12 по `docs/ANDROID_RUNTIME_TEST_CHECKLIST.md` на disposable save.
5. Только на отдельном финальном этапе интеграции подключать Transaction Engine к другим ядрам и QuickSave runtime.

Linux CI не доказывает Android power-loss ordering, Android scoped-storage поведение или SMAPI lifecycle. Поэтому Stage 7 не объявляется полностью принятым для устройства или production.

## 6. Сохранность проекта

Ветка `main` и protected branches не изменялись. PR, merge, tag и release не создавались. Transaction Engine не интегрирован с другими ядрами. Vanilla save path, `saveWholeBackup`, `emergencyBackup` и существующий `src/Core/SlotStore.cs` не менялись. Пользовательские save-файлы и логи не добавлялись в репозиторий.
