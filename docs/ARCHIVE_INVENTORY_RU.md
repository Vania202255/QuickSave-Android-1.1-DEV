# Инвентаризация сохранённых архивных материалов

## Android package parts
18 файлов `abc.smapi.gameloader.part_000 … part_017` находятся в `reference/android-runtime-package-parts/`; общий размер — 444,863,013 байт. Проверен первый фрагмент: он начинается с ZIP local-file header (`PK\\x03\\x04`) и содержит начало дерева `abc.smapi.gameloader/`. В первых 25 MiB разобраны 258 локальных ZIP-записей, включая реальные runtime assemblies:
- `Stardew Assemblies/StardewValley.dll` — DEFLATE, 2,617,635 байт сжатых / 9,285,120 байт распакованных данных;
- `Stardew Assemblies/StardewModdingAPI.dll` — 465,552 / 1,243,136 байт;
- `Stardew Assemblies/StardewValley.GameData.dll` — 53,917 / 97,280 байт;
- `Stardew Assemblies/MonoGame.Framework.dll` — 376,427 / 1,107,456 байт.

Это части одного ZIP-архива с деревом Android app-data, а не 18 самостоятельных ZIP. Фрагменты не объединялись; CRC всех записей, центральный каталог и внутренние версии assemblies ещё не проверены. Не считать этот архив полностью проверенным и не подменять им compile-time references в `lib/`. Файлы не изменялись.

Для локального извлечения только runtime DLL добавлен `tools/extract_android_runtime_assembly.py`. Скрипт читает один `part_000`, находит локальную ZIP-запись `StardewValley.dll`, распаковывает DEFLATE и проверяет размер/CRC перед записью результата. Полная сборка 445 MB не нужна. Проверка инструмента:
```bash
python3 tools/extract_android_runtime_assembly.py --self-test
python3 tools/extract_android_runtime_assembly.py --output "$HOME/StardewValley.runtime.dll"
``
Первую команду можно выполнить в любой среде с Python 3. Вторую — из корня клона репозитория, где доступен `reference/android-runtime-package-parts/abc.smapi.gameloader.part_000`. CI проверил синтетический ZIP; настоящий runtime DLL ещё не извлекался в этой среде.

## Историческая сборка QuickSave
artifacts/historical/QuickSave_Android_1.1_DEV_TEST_INSTALL.zip сохранён как исторический артефакт. Он не относится к текущей версии 1.5.1 и не должен устанавливаться вместо текущего тестового кандидата.

## Исторические документы и доказательства
- 1.0: archive/legacy-1.0/
- 1.1: archive/legacy-1.1/
- 1.4: archive/legacy-1.4/
- 1.5.0: archive/legacy-1.5.0/
- старые workflow: archive/workflows/

Файлы перемещены без изменения содержимого. Их исторические утверждения не считаются актуальным статусом текущей ветки.
