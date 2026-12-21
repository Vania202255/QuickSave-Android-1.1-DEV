# QuickSave Android 1.1 DEV — состояние сборки

Дата: 2026-12-21

## Что подтверждено

- В отдельную рабочую копию `QuickSave_Android_1.1_DEV/lib/` помещены все 9 reference DLL из пользовательского архива.
- ZIP с DLL проверен; все 9 SHA-256 проверены повторно в проекте.
- Stardew Valley Android 1.6.15.3 Build 26177 подтверждён informational version strings в игровых assemblies.
- SMAPI Android 4.3.2.5 подтверждён SHA-256 `StardewModdingAPI.dll` и историческим decompilation log; это provenance, а не результат компиляции.
- Локальный preflight references пройден.
- JSON-файлы проекта проверены; `tools/build_and_test.sh` прошёл `bash -n`.
- Подготовлен GitHub Actions workflow `.github/workflows/build.yml`, использующий .NET 9 SDK, компиляцию, offline tests и публикацию build artifact.

## Текущий результат

`REFERENCE_DLLS: PASS (9/9)`

`REFERENCE_SHA256: PASS (9/9)`

`LOCAL_DOTNET_BUILD: BLOCKED (dotnet SDK отсутствует; DNS в контейнере недоступен)`

`REMOTE_CI: PREPARED_NOT_STARTED (нужен private GitHub repository)`

`C_SHARP_COMPILE: NOT RUN`

`OFFLINE_TESTS: NOT RUN`

`ANDROID_RUNTIME: NOT TESTED`

Текущий контейнер не содержит `dotnet`, `csc`, `mcs`, `mono` или `msbuild`; официальный SDK не удалось скачать из-за DNS/network недоступности. В подключённом GitHub workspace сейчас нет доступного репозитория QuickSave, поэтому удалённый workflow ещё не запускался.

## Следующий шаг

Создать private GitHub repository `QuickSave-Android-1.1-DEV`, загрузить туда содержимое этой папки вместе со скрытой `.github/workflows/build.yml`, затем открыть Actions и запустить `QuickSave Android 1.1 DEV build`. Инструкция: `REMOTE_BUILD_GUIDE_RU.md`.

Только после PASS компиляции и offline tests можно рассматривать созданный ZIP как build candidate. Даже тогда обязательны Android runtime tests на отдельной копии сохранения. Не считать runtime-state, FTM sidecar и совместимость модов подтверждёнными до этих тестов.

Старый `QuickSave_Android_1.0` не изменялся. `UniqueID` остаётся `DLX.QuickSave`; 1.0 и 1.1 нельзя держать установленными одновременно.
