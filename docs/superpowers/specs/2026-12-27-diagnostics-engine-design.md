# Diagnostics Engine — автономная спецификация

Дата: 2026-12-27

## Цель

Stage 8 создаёт автономное .NET 9 ядро, которое пассивно принимает value-only события от будущих адаптеров и сохраняет доказательства всех этапов QuickSave/QuickLoad. Оно не исполняет игровые операции и не определяет, что считать успешным восстановлением: producer обязан передать явный outcome, coverage и reason code.

## Обязательная модель события

Каждая запись содержит:
- локальные SessionId и монотонный Sequence;
- ModuleId, Phase, Stage и EventType;
- Severity, Outcome и стабильный ReasonCode;
- необязательный opaque OperationId для корреляции событий;
- необязательный SHA-256 идентификатора субъекта;
- runtime type / collection token;
- Coverage (COMPLETE/PARTIAL/UNKNOWN/NOT_APPLICABLE) и observed/expected counts;
- payload format, byte length и SHA-256, но не payload content;
- entity index/count, duration;
- exception type, HResult и необязательный stack digest, но не exception message/stack text.

Такой контракт позволяет отдельно фиксировать входные данные, capture, DTO, сериализацию, integrity, restore preflight, mutation/rollback и post-restore validation. Пропуск или неполное покрытие нельзя свести к success.

## Неприкосновенные границы

- Никаких ссылок на Stardew Valley, SMAPI, QuickSaveCore или соседние ядра.
- Никаких lifecycle hooks, API subscriptions, Harmony patches, game object references или callbacks.
- Никакого файлового или сетевого I/O. Engine возвращает UTF-8 JSON bytes; экспортёр и момент экспорта будут реализованы отдельным platform adapter только на финальной интеграции.
- Никаких vanilla save / backup mutations.
- Не сохранять raw SaveGame XML, FTM sidecar bytes, имена слотов/ферм/игроков, локальные пути, сообщения исключений или произвольные строки.
- Сбор ограничен кольцевым буфером; dropped/rejected counters обязательны.

## Базовые лимиты

- 4,096 событий.
- 2 MiB буферизованных событий.
- 4 MiB сериализованного отчёта.
- Ограниченные ASCII tokens и CLR type names.
- SHA-256 only для subject/payload/stack identity.

## Использование проверенных материалов

QuickSave 1.5.1-dev.8 TEST_ONLY README подтверждает fail-closed требования для unsupported/partial dungeon states, FTM owner/sidecar coverage и изоляцию System.Random от Game1.random. Исторический SMAPI trace показывает, что один save имеет отдельные FTM discovery, type audit, serialization, sidecar capture, commit и terminal result; load имеет отдельные sidecar preparation, vanilla loader start/progress и последующую validation. Поэтому Stage 8 сохраняет события этапов, не трактуя промежуточное событие как terminal success.

Существующий Stardew Mod Diagnostics 2.0 используется только как исследовательский материал для bounded buffers и forensic correlation. Это не зависимость Diagnostics Engine и не основание подключать SMAPI lifecycle сейчас.

## Acceptance

- автономный net9.0 build без package dependencies;
- tests: lifecycle, validation, privacy rejects, payload digest-only, coverage states, bounded event/byte buffers, eviction counters, report serialization, concurrency;
- включение автономного test runner в tools/build_and_test.sh;
- GitHub Actions SUCCESS на точном commit;
- source tree подтверждает отсутствие ссылок на другие ядра, SMAPI и Stardew;
- Android Downloads export и game-entry/game-exit hooks остаются BLOCKED до Stage 9.
