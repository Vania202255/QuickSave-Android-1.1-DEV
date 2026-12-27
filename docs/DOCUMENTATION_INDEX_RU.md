# Индекс документации QuickSave Android 1.5.1

## ChatGPT и coding agents
- ../CHATGPT_WORKFLOW_RU.md - полный регламент ChatGPT/OpenCode: источники истины, рабочий цикл, Git safety, уровни доказательств и handoff.
- ../AGENTS.md - обязательные правила проекта.
- ../.github/copilot-instructions.md - краткие инструкции coding agents.
- CONNECTED_REPOSITORIES_RU.md - границы и назначение связанных GitHub-репозиториев.

## Начать работу
- ../AGENT_START_HERE_RU.md - короткая точка входа для нового чата/агента.
- ../AGENTS.md - правила работы, ограничения Git и критерии доказательств.
- ../.state/PROJECT_STATUS.md - актуальный статус ветки и проверок.
- KNOWN_LIMITATIONS.md - известные ограничения и блокеры.
- ANDROID_RUNTIME_TEST_CHECKLIST.md - Android acceptance R1-R12.
- BUILD_AND_TEST_RU.md - reference DLL, сборка и тестирование.

## Архитектура центрального ядра
- CORE_ARCHITECTURE_1.5.1_RU.md - центральное ядро, семь модулей, контракты, lifecycle, состояния операций и модель ошибок.

## Текущая техническая документация
- DUNGEON_STATE_DTO_DESIGN_1.5.1.md - формат и архитектура DTO текущего этажа.
- DUNGEON_RUNTIME_FIELD_MATRIX_1.5.1.md - инвентаризация полей generated floors.
- ANDROID16_SAVE_GRAPH_COMPATIBILITY_AUDIT_1.5.1_RU.md - Android 16 / SMAPI storage и save graph audit.
- SAVE_GRAPH_FIELD_MATRIX.md - карта vanilla SaveGame graph с version caveats.
- COMPATIBILITY_FTM_CONTENT_PATCHER_RU.md - FTM/Content Patcher совместимость и ограничения.
- ../reports/INTEGRITY_ENGINE_20261227_RU.md - автономное ядро целостности: schema, hashes, coverage, compatibility, preflight и post-restore.
- ../reports/TRANSACTION_ENGINE_20261227_RU.md - автономное ядро транзакций: staging, journal, two-generation rotation, rollback, quarantine и recovery.
- ../reports/TRANSACTION_ENGINE_POSIX_PROBE_20261227_RU.md - физический POSIX backend, capability probe, Linux restart/process-kill матрица и границы Android acceptance.
- ../reports/DIAGNOSTICS_ENGINE_20261227_RU.md - автономное ядро пассивной диагностики: event contract, bounded buffer, privacy rules, JSON report и CI 19/19.
- ../reports/FTM_INTEGRATION_20261227_RU.md - автономное FTM ядро: active-owner coverage, sidecar capture/restore, rollback hardening, three-owner regression и CI 13/13.
- superpowers/specs/2026-12-27-diagnostics-engine-design.md - контракт, ограничения изоляции и acceptance Stage 8.
- superpowers/specs/2026-12-27-transaction-engine-design.md - контракт и crash-consistency invariants Transaction Engine.
- superpowers/plans/2026-12-27-transaction-engine.md - план реализации и evidence Stage 7.
- REPOSITORY_STRUCTURE_RU.md - каталоги и классификация материалов.
- ARCHIVE_INVENTORY_RU.md - сохранённые сторонние бинарные материалы.
- BRANCH_MAP_RU.md - рабочие, защищённые и исторические ветки.

## Исторические материалы
Документы 1.0, 1.1, 1.4 и 1.5.0 перемещены в ../archive/. Они остаются доступными для расследования и аудита, но не являются текущей спецификацией. Исторические логи, отчёты и handoff-записи также лежат в архиве.

## Правило источника истины
Если исторический документ противоречит текущим исходникам, тестам, KNOWN_LIMITATIONS.md или этому индексу, не переносить старое утверждение в текущую разработку без повторной проверки.
