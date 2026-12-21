# Сборка QuickSave Android 1.1 DEV в Termux

Проект ориентирован на .NET 9 и Android assemblies Stardew Valley 1.6.15.3 / SMAPI Android 4.3.2.5.

**Не использовать старые reference assemblies 1.6.15.2 / 1.6.15.24156 без отдельной проверки.** Пользовательский runtime — Stardew Valley Android 1.6.15.3 Build 26177.

## Где брать точные reference assemblies

- Release SMAPI Android 4.3.2.5-(1775226918): https://github.com/NRTnarathip/SMAPI-Android/releases
- Android source build guide: https://github.com/NRTnarathip/SMAPI-Android-Launcher/blob/master/Launcher/docs/building.md
- Build guide указывает, что `StardewValley.dll`, `StardewValley.GameData.dll` и `MonoGame.Framework.dll` извлекаются из APK игры в `Assemblies-1.6.15.3`.
- `StardewModdingAPI.dll`, `SMAPI.Toolkit.dll`, `SMAPI.Toolkit.CoreInterfaces.dll` и остальные API/runtime refs должны соответствовать именно SMAPI Android 4.3.2.5. Не брать их из текущего reference-assemblies репозитория вслепую: опубликованный там набор сейчас основан на Stardew 1.6.15 / SMAPI 4.4.0.
- Источники: https://github.com/StardewModders/mod-reference-assemblies и https://github.com/ThatHunky/CustomLanguageFixes (описан Android APK assembly extraction workflow).

Нужны следующие DLL в `lib/` (или в каталоге, переданном через `SDV_REFS_PATH`):

- StardewModdingAPI.dll
- SMAPI.Toolkit.dll
- SMAPI.Toolkit.CoreInterfaces.dll
- StardewValley.dll
- StardewValley.GameData.dll
- MonoGame.Framework.dll
- xTile.dll
- BmFont.dll
- Lidgren.Network.dll

После размещения точных refs добавь рядом два файла:

- `REFERENCE_DLLS_VERSION.txt` — подтверждённые строки `Stardew Valley Android 1.6.15.3 Build 26177` и `SMAPI Android 4.3.2.5`;
- `REFERENCE_DLL_SHA256SUMS.txt` — вывод `sha256sum` для всех девяти DLL.

Пример создания checksum manifest после проверки источника DLL:

```bash
REFS="${SDV_REFS_PATH:-$HOME/QuickSave_Android_1.1_DEV/lib}"
cd "$REFS"
sha256sum StardewModdingAPI.dll SMAPI.Toolkit.dll SMAPI.Toolkit.CoreInterfaces.dll StardewValley.dll StardewValley.GameData.dll MonoGame.Framework.dll xTile.dll BmFont.dll Lidgren.Network.dll > REFERENCE_DLL_SHA256SUMS.txt
```

В `REFERENCE_DLLS_VERSION.txt` записывай только версии, которые реально подтверждены по источнику/пакету; не копируй эти строки вслепую.

После этого:

```bash
cd ~/QuickSave_Android_1.1_DEV
bash tools/build_and_test.sh
```

Скрипт проверяет наличие DLL, версии в version record, SHA-256 каждой DLL и только затем запускает Release build и offline logic tests.

Скрипт сначала проверяет наличие всех DLL, затем запускает Release build и offline logic tests. Он не копирует, не удаляет и не меняет старый QuickSave 1.0.

Сейчас в контейнере разработки нет `dotnet`, а исходный архив 1.0 не содержал папки `lib/`; поэтому здесь build не запускался и DLL не создана.
