# Сборка и тестирование QuickSave Android 1.5.1 DEV

Цель: .NET 9, Stardew Valley Android 1.6.15.3 Build 26177, SMAPI Android 4.3.2.5.

## Необходимые reference assemblies

В lib/ (или SDV_REFS_PATH) должны присутствовать:
- StardewModdingAPI.dll
- SMAPI.Toolkit.dll
- SMAPI.Toolkit.CoreInterfaces.dll
- StardewValley.dll
- StardewValley.GameData.dll
- MonoGame.Framework.dll
- xTile.dll
- BmFont.dll
- Lidgren.Network.dll

Дополнительно обязательны:
- REFERENCE_DLLS_VERSION.txt с подтверждёнными строками Stardew Valley Android 1.6.15.3 Build 26177 и SMAPI Android 4.3.2.5;
- REFERENCE_DLL_SHA256SUMS.txt с SHA-256 всех девяти DLL.

Не подменять их references из другой версии игры или SMAPI. Источник и способ проверки должны быть задокументированы.

## Запуск полного локального набора

    dotnet --info
    bash tools/build_and_test.sh

Скрипт:
1. проверяет наличие девяти DLL и двух metadata-файлов;
2. проверяет целевые версии и SHA-256;
3. собирает QuickSave.csproj в Release;
4. запускает tests/QuickSave.Tests;
5. запускает tests/QuickSave.GameApiProbe с ограничением времени.

Не запускать тесты на пользовательском единственном сохранении. Offline tests не заменяют Android acceptance R1-R12.

## GitHub Actions

Основной workflow: .github/workflows/quicksave-1.5.1-ci.yml. Он собирает и тестирует, но намеренно не создаёт install ZIP и не публикует release.

DTO migration workflow — отдельная проверка для связанных веток/PR. Ручная схема-проверка находится в .github/workflows/dungeon-dto-schema-validation.yml.

## Результаты

Перед записью PASS сохранить:
- точный commit SHA;
- GitHub Actions run URL или полную команду;
- SDK и reference versions;
- число пройденных/проваленных тестов;
- пропущенные Android-only проверки;
- hashes артефактов, если они создавались.

См. ANDROID_RUNTIME_TEST_CHECKLIST.md и KNOWN_LIMITATIONS.md.
