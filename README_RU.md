# QuickSave Android - 1.5.1 DEV

Активная ветка: feat/dungeon-entity-stable-identity
Версия исходников: 1.5.1-dev.3
Статус: активная разработка; текущая ветка не является готовым установочным выпуском.

## Сначала прочитать

1. AGENTS.md - правила работы, ограничения Git и критерии доказательств.
2. .state/PROJECT_STATUS.md - актуальный статус ветки и проверок.
3. docs/KNOWN_LIMITATIONS.md - ограничения и блокеры.
4. docs/ANDROID_RUNTIME_TEST_CHECKLIST.md - Android acceptance R1-R12.
5. docs/DOCUMENTATION_INDEX_RU.md - индекс документации.

## Быстрый старт разработчика

    dotnet --info
    bash tools/build_and_test.sh

Скрипт проверяет девять reference DLL и их SHA-256, собирает мод, запускает автономные тесты и Game API probe. Нужен .NET 9 SDK и точные Android references Stardew Valley 1.6.15.3 Build 26177 / SMAPI Android 4.3.2.5.

## Подключённые инструменты github-tools

В `tools/github_tools/` vendored небольшой dependency-free набор из приватного репозитория `Vania202255/github-tools`:
- `check_json.py` проверяет manifest и JSON локализаций перед сборкой.
- `pack_mod.py` проверяет обязательные поля SMAPI manifest, исключает секреты/мусор, отклоняет symlinks, создаёт ZIP атомарно и проверяет CRC.
- `tests/` проверяет структуру `Mods/QuickSave/` и исключение секретных файлов.

GitHub Actions запускает эти проверки до сборки, а для TEST_ONLY artifact использует тот же ZIP builder вместо ручной команды zip. Код скопирован намеренно: публичный QuickSave workflow не должен получать секреты или доступ к приватному репозиторию инструментов. Источник и инструкции синхронизации указаны в `tools/github_tools/README.md`.

Дополнительные Termux-скрипты (безопасный push с подтверждением, sparse download, поиск ID, проверка PNG, безопасное объединение JSON) остаются в отдельном репозитории `github-tools`; они не входят в runtime мода.

Основной GitHub Actions workflow: `.github/workflows/quicksave-1.5.1-ci.yml`. Он выполняет проверки и создаёт только TEST_ONLY artifact, не GitHub Release.

## Ключевые инварианты

- Обычный мир сохраняется стандартным vanilla-путём Stardew Valley.
- Специальный DTO-путь относится только к текущему сгенерированному этажу шахты, Skull Cavern или Volcano Dungeon.
- Правило одного этажа не ограничивает всё сохранение одной локацией.
- Не менять vanilla save path и vanilla backups.
- FTM sidecar coverage должна соответствовать каждому обнаруженному FTM owner.
- Неподдерживаемые данные должны отклоняться безопасно, а не сохраняться частично.

## Статус проверки

Последний подтверждённый commit: `d501e1d0d29d2e47215f516b08d9ff5484fddbcb`; [CI run 51749547903](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51749547903) прошёл: mod build 0 warnings / 0 errors, PASSED=116, FAILED=0, JSON 3/0, package-tool tests 2/2, TEST_ONLY ZIP успешно собран и загружен. Linux пропускает Android-only private-storage, Debris/Chunk live graph и Chest restore проверки. Android runtime для текущей ветки не подтверждён.

Подробный отчёт: reports/CI_20261225_0446_84012.md. Не устанавливать и не публиковать текущий исходник как готовый мод.


## Android pause backup и аварийное восстановление (dev.6)

- SMAPI Android вызывает `Main.TrySaveForAndroidPause()` через `OnWorkerThreadPausing`; полный QuickSave выполняется синхронно на игровом потоке и уважает настройку autoSave.
- После успешного commit создаётся атомарный marker с точными slot + generation nonce + save identity. Marker не содержит данных мира и не изменяет vanilla save.
- Титульный экран принимает восстановление только если marker цел, nonce совпадает с проверенным active/previous generation, исходный vanilla save существует и не новее emergency snapshot.
- Подтверждение восстановления потребляет marker до запуска загрузчика (защита от crash-loop), затем использует обычный QuickSave staging loader. Ошибка не удаляет active/previous generation.
- Штатное событие SMAPI `Saved` очищает marker после обычного сохранения нового дня. Ручной QuickSave также инвалидирует предыдущий emergency marker.
- `DiscardEmergencyBackup` удаляет только marker, не generation.
- CI не доказывает Android callback/lifecycle. Обязательны device tests: pause/resume, background, title prompt, успешная/отклонённая загрузка, normal overnight save, отсутствие изменения vanilla save.
