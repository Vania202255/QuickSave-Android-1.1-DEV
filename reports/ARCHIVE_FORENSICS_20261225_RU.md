# Архивная проверка сохранений и моддинг-материалов — 2026-12-25

## Область и безопасность

Проверены read-only копии пользовательского сохранения, архивов `Saves.zip` и `QuickSave.zip`, тестового ZIP 1.5.0-test.2, архива Stardew Mod Diagnostics и `dungeon-research-kit.zip`. Оригинальные файлы не изменялись, не переименовывались и не перемещались. Сохранения и ZIP, содержащие игровые данные, в репозиторий не копировались.

База анализа исходников: `feat/dungeon-entity-stable-identity`, code/test commit `6a49f68358251e9c87663095d9524bd82032ffd0`.

## 1. Сохранение и обычный мир

- Проверенный SaveGame XML: 8,182,342 байта; сохранённая версия игры — Stardew Valley 1.6.15.2.
- В обычном XML обнаружено 217 записей локаций и ни одной записи с именем сгенерированного этажа `UndergroundMine*` или `VolcanoDungeon*`. Это соответствует разделению: обычный мир остаётся в vanilla XML, а сгенерированный текущий этаж должен храниться отдельно.
- В `IslandWest` сохранено `SandDuggy.whacked=true`. Это подтверждает, что XML содержит состояние флажка, но не runtime-only коллекцию точек/лунок.
- Сохранение содержит десять SVE-локаций `Custom_*`, включая `Custom_HighlandsCavern`, `Custom_HighlandsCavernPrison`, `Custom_ForbiddenMaze` и `Custom_CrimsonBadlands`. Они представлены как обычные GameLocation-записи, а не как generated MineShaft/VolcanoDungeon floors.

## 2. Старый QuickSave 1.4 alpha

Архив `QuickSave.zip` относится к старой сборке QuickSave Android 1.4 alpha (commit `d25c45eee4c24aa96b91d1002edb2231ac07cd9e`). В активном поколении metadata указывала текущую локацию `UndergroundMine95`, версия игры в поколении — 1.6.15.3.

При этом сохранённый XML содержал 217 обычных локаций и не содержал сгенерированного этажа; отдельного `DynamicLocations.json` в поколении также не было. Следовательно, этот старый формат не сохранял состояние текущего сгенерированного этажа. Это исторический дефект 1.4 alpha, а не поведение текущей линии 1.5.1.

Встроенный старый `QuickSave.log` содержит строки успешного сохранения/загрузки, но Build Info самого пакета помечает Android runtime как NOT TESTED на момент упаковки. Эти сведения нельзя считать Android PASS для 1.5.1.

## 3. FTM sidecar: архивное подтверждение временных файлов

В `QuickSave.zip` обнаружено три активных FTM owner. Архивные manifests содержат:

- active: 21 кандидатный sidecar;
- previous: 18 кандидатных sidecar;
- в каждом поколении — ровно по одному файлу ожидаемого имени текущего сохранения на каждого из трёх owners; остальные имена относятся к `QuickSaveAndroidLoadTemp*`.

Текущий `FtmSidecarStore.CaptureLive` выбирает только точное ожидаемое имя файла и не должен захватывать соседние временные имена. Регрессионный тест `TestFtmCaptureIgnoresTempStagingSidecars` усилен: он создаёт три owner, шесть временных файлов на каждого (21 кандидат), затем имитирует previous-форму с 18 кандидатами. В обоих случаях ожидаемый результат — ровно три sidecar текущего сохранения.

Исторический `Saves.zip` также содержит поколения старой линии 1.1 с 15/12 sidecar-файлами и тремя owners. Эти архивы подтверждают ценность проверки по владельцам и точному имени, но не являются runtime-доказательством текущего кода.

## 4. SVE 1.15.11 и Highlands Cavern

Проверен официальный исходный репозиторий SVE на commit `7481ed586043802876d047d09aeaa3a6b7834858`; manifest указывает SVE 1.15.11.

- Content Patcher определяет `Custom_HighlandsCavern` как создаваемую при загрузке обычную локацию с map path `Maps/Custom_HighlandsCavern`.
- Статическая карта загружается из `assets/Maps/NewLocations/HighlandsCavern.tbin`.
- В FTM content pack найдено 74 текстовых ссылки на `Custom_HighlandsCavern`, включая определения spawn areas.
- В пользовательском SaveGame эта локация также присутствует как обычная GameLocation.

Вывод: Highlands Cavern — одна статическая SVE custom location с FTM-managed spawn state, а не набор процедурно сгенерированных этажей. Её нельзя переносить в one-floor dungeon DTO или исключать из vanilla world graph. Обычная локация сохраняется штатно, а FTM-managed состояние остаётся в sidecar соответствующего FTM owner.

## 5. Историческая SandDuggy ошибка

В старом диагностическом логе 1.4.4 зафиксирован сбой XML round-trip в `SandDuggy.OnWhackedChanged` / `NetList.get_Item`. В сохранении флаг `whacked` равен true, тогда как runtime-only `holeLocations` не сериализуется.

В текущем `SnapshotBuilder.VerifyRoundTrip` десериализация выполняется при временном `Game1.gameMode=6`, а исходный режим восстанавливается в `finally`. Это адресное source-level исправление; Android runtime-проверка именно текущей ветки всё ещё требуется. Другой отчёт 1.4.5 содержит `NullReferenceException` без достаточного stack trace для достоверной локализации причины.

## 6. Дополнительные архивы

- `dungeon-research-kit.zip` содержит только бесплатные read-only скрипты и документацию: sparse checkout SVE Content Patcher и SHA-256 inventory. Он не устанавливает моды и не обращается к живым Saves/Mods.
  - SHA-256: `91023a9a441619732816cf8f29ee5dfbf91799934ee2ef6088fe5bd6ba5c03aa`.
- `QuickSave_Android_1.5.0-test.2_INSTALL.zip` — исторический тестовый пакет 1.5.0-test.2, commit `12ba4f50d76767d40d8180fc46b548c89ffb3dd4`; Build PASS, offline tests PASS, Android runtime NOT TESTED. Он не является сборкой текущей ветки и не использовался как install candidate.
  - SHA-256: `bf6925a99abc5bdc0c8f2b032904829c6d9c0f92e8c14f1cdbb3f53731301d73`.
- `StardewModDiagnostics_1.4.1-alpha.1_INSTALL.zip` сохранён как диагностический инструмент, а не как часть QuickSave.
  - SHA-256: `0c02d036f6d24fb395d13302578697ba70d6d3d4f60b662eb536a05cc31cc0e0`.
- 18 частей `abc.smapi.gameloader.part_000…017` имеют общий размер 444,863,013 байт. Первый фрагмент подтверждён как начало ZIP-архива с деревом Android app-data; в первых 25 MiB обнаружены runtime entries `StardewValley.dll` (2,617,635 сжатых / 9,285,120 распакованных байт) и `StardewModdingAPI.dll` (465,552 / 1,243,136 байт). Полный ZIP не объединялся, CRC/central directory и внутренние версии assemblies не проверялись. Добавлен `tools/extract_android_runtime_assembly.py`: он извлекает `StardewValley.dll` из одного `part_000` и проверяет размер/CRC, не затрагивая исходные части. CI run 51729813060 подтвердил синтаксис и self-test на синтетическом ZIP; настоящий runtime DLL пока не извлекался. Этот архив потенциально позволит изучить runtime IL, но пока не заменяет reference assemblies в `lib/`.

## 7. Проверка текущего code/test commit

Source/test workflow: [51728274394](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51728274394); tooling/helper workflow: [51729813060](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51729813060). Последний включает Python syntax/self-test extractor и `git diff --check`.

- Commit: `6a49f68358251e9c87663095d9524bd82032ffd0`.
- .NET SDK: 9.0.321.
- Build: 0 warnings, 0 errors.
- Offline tests: `PASSED=115`, `FAILED=0`.
- Game API probe завершился успешно.
- Linux пропустил Android-only private-storage FileOps, live Debris/Chunk NetFields graph и Chest NetFields restore callback.
- Это source/CI PASS, не Android runtime PASS. R1–R12 на устройстве остаются невыполненными.

Первый commit с расширенной фикстурой `0fd73fdf` не прошёл компиляцию из-за неправильного экранирования JSON в тестовых строках. Исправление внесено в `6a49f683`; повторный workflow завершился успешно. Производственный код QuickSave не менялся.

## Итог для дальнейшей разработки

1. Сохранить строгий one-floor scope только для generated MineShaft/Skull Cavern/VolcanoDungeon.
2. Оставить SVE custom locations, включая Highlands Cavern, в обычном vanilla world graph.
3. Сохранять FTM sidecar отдельно для каждого owner и только по точному имени текущего сохранения.
4. Не ослаблять fail-closed проверку Debris/Chunk и других неподдерживаемых сущностей.
5. Следующий главный блокер — безопасная реализация и Android-проверка полного entity restore, прежде всего Debris/Chunk; текущие архивы не содержат готового сгенерированного этажа для доказательства этого round-trip.
6. Не создавать installable ZIP 1.5.1 до прохождения требуемых Android runtime gates.
