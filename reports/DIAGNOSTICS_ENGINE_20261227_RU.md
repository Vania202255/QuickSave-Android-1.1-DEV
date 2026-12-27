# Diagnostics Engine — Stage 8 report

Date: 2026-12-27  
Repository: Vania202255/QuickSave-Android-1.1-DEV  
Branch: feat/dungeon-entity-stable-identity  
Source/test commit: f7c3f6fdada7bf2e8fd86b2dacbdb9ec3928387b  
Main CI: 52129500193 — SUCCESS

## Result

The autonomous .NET 9 Diagnostics Engine is implemented in modules/DiagnosticsEngine. Its dedicated console suite passed 19/19 tests in the main build-and-test workflow. The test runner is now part of tools/build_and_test.sh.

The same CI run reported:
- main offline tests: 169/169;
- FTM isolated tests: 11/11;
- Dungeon Engine policy tests: 10/10;
- main and adapter builds succeeded;
- Game API probe passed;
- Android runtime assembly extractor self-test passed;
- git diff whitespace check passed;
- no build errors.

The main project still emits six pre-existing CS8602 warnings in src/Core/DungeonMonsterNetFieldsCodec.cs. The DiagnosticsEngine project enables TreatWarningsAsErrors and passed without warnings. The workflow's TEST_ONLY packaging steps were skipped; this commit did not create an installable mod artifact.

## Implemented contract

The engine records:
- session ID, UTC timestamps and monotonic event sequence;
- module, phase, stage, event type and severity;
- explicit outcome and stable reason code;
- opaque 32-hex operation correlation ID;
- SHA-256 subject identity;
- runtime type and collection tokens;
- COMPLETE/PARTIAL/UNKNOWN/NOT_APPLICABLE coverage with observed/expected counts;
- payload format, length and SHA-256 only;
- entity index/count and duration;
- exception type, HResult and optional stack digest only.

The event input has no raw payload, arbitrary message, exception object, raw stack, save name, player name or path field. Token validation rejects path-like and non-ASCII user data. The ring buffer is bounded to 4,096 events and 2 MiB by default; dropped and rejected records are counted. JSON report serialization is capped at 4 MiB.

## Non-interference and isolation

The module targets net9.0 and has no package dependencies or project references to Stardew Valley, SMAPI, QuickSaveCore, or any other specialized core. It has no lifecycle hooks, API subscriptions, Harmony patches, callbacks, game object references, file/network I/O or vanilla-save mutations.

TryCreateReport returns UTF-8 JSON bytes. It does not choose a path or write a file. Automatic session start on game entry and export to Android Downloads after game exit remain final-integration work. This module is not yet a live diagnostics mod.

## Research evidence applied

The QuickSave_Android_1.5.1-dev.8 TEST_ONLY package README requires unsupported or incomplete floor/entity restoration to remain PARTIAL/UNKNOWN/FAILED, FTM owner/sidecar coverage to fail closed, and the isolated System.Random capability probe not to touch Game1.random.

The historical SMAPI trace demonstrates that save work must be represented as separate stages: FTM owner discovery, type audit, snapshot serialization, sidecar capture, commit and terminal result. The load trace separately shows sidecar preparation, vanilla loader start/progress and later validation. An intermediate stage must not be reported as final success.

The existing StardewModDiagnostics 2.0 code was used only as a research reference for bounded forensic capture, not as a dependency. Папка 34.7z was materialized and inspected; its QuickSave 1.5.1-dev.8 TEST_ONLY ZIP and README were extracted. Нова папка.7z was not inspected because its 204 MB file exceeded the 100 MiB materialization limit.

## Test coverage

19/19:
1. session start and value-only event;
2. reject before session;
3. reject replacement of active session;
4. idempotent completion and immutability;
5. event-count ring eviction and drop counter;
6. byte-budget eviction;
7. oversized event rejection;
8. path/save-name token rejection;
9. digest-only payload metadata;
10. incomplete payload rejection;
11. invalid digest rejection;
12. partial coverage and counts;
13. invalid entity index/count;
14. valid JSON report and raw payload exclusion;
15. active report marked incomplete;
16. concurrent producers and unique ordered sequences;
17. new-session buffer reset;
18. unsafe input property absence;
19. invalid options rejection.

## Remaining boundaries

- No integration with other kernels, QuickSaveCore, ModEntry, SaveService or game lifecycle.
- No automatic start on game entry.
- No Android Downloads writer.
- No Android device/runtime acceptance.
- Earlier specialized cores still have their own outstanding acceptance gates.
- Stage 7 Linux physical backend/process-kill evidence is not Android Bionic/device evidence.

Next project work: continue closing the remaining earlier autonomous cores. Keep all modules isolated until the separate final integration stage.
