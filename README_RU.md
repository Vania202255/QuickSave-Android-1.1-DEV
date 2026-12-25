# QuickSave Android - 1.5.1 DEV

Активная ветка разработки: `feat/dungeon-entity-stable-identity`
Версия исходников: 1.5.1-dev.3
Статус: активная разработка; текущая ветка не является готовым установочным выпуском.

**Навигация по репозиторию:** [REPOSITORY_MAP_RU.md](REPOSITORY_MAP_RU.md)

## Сначала прочитать

1. `AGENTS.md` — правила работы, ограничения Git и критерии доказательств.
2. `.state/PROJECT_STATUS.md` — актуальный статус ветки и проверок.
3. `docs/KNOWN_LIMITATIONS.md` — ограничения и блокеры.
4. `docs/ANDROID_RUNTIME_TEST_CHECKLIST.md` — Android acceptance R1–R12.
5. `docs/DOCUMENTATION_INDEX_RU.md` — индекс документации.
6. [Карта репозитория](REPOSITORY_MAP_RU.md) — расположение исходников, данных и архивных материалов.

## Быстрый старт разработчика

    dotnet --info
    bash tools/build_and_test.sh

Скрипт проверяет reference DLL и их SHA-256, собирает мод, запускает автономные тесты и Game API probe. Нужен .NET 9 SDK и точные Android references Stardew Valley 1.6.15.3 Build 26177 / SMAPI Android 4.3.2.5.

## Подключённые инструменты github-tools

В `tools/github_tools/` vendored небольшой dependency-free набор из приватного репозитория `Vania202255/github-tools`:
- `check_json.py` проверяет manifest и JSON локализаций перед сборкой.
- `pack_mod.py` проверяет обязательные поля SMAPI manifest, исключает секреты/мусор, отклоняет symlinks, создаёт ZIP атомарно и проверяет CRC.
- `tests/` проверяет структуру `Mods/QuickSave/` и исключение секретных файлов.

GitHub Actions запускает эти проверки до сборки, а для TEST_ONLY artifact использует тот же ZIP builder вместо ручной команды zip. Публичный QuickSave workflow не должен получать секреты или доступ к приватному репозиторию инструментов. Источник и инструкции синхронизации указаны в `tools/github_tools/README.md`.

Дополнительные Termux-скрипты остаются в отдельном репозитории [github-tools](https://github.com/Vania202255/github-tools); они не входят в runtime мода.

Основной GitHub Actions workflow: `.github/workflows/quicksave-1.5.1-ci.yml`. Он выполняет проверки и создаёт только TEST_ONLY artifact, не GitHub Release.

## Ключевые инварианты

- Обычный мир сохраняется стандартным vanilla-путём Stardew Valley.
- Специальный DTO-путь относится только к текущему сгенерированному этажу шахты, Skull Cavern или Volcano Dungeon.
- Правило одного этажа не ограничивает всё сохранение одной локацией.
- Не менять vanilla save path и vanilla backups.
- FTM sidecar coverage должна соответствовать каждому обнаруженному FTM owner.
- Неподдерживаемые данные должны отклоняться безопасно, а не сохраняться частично.

## Статус проверки

Последний подтверждённый CI run: [51749547903](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51749547903). В нём сборка завершилась без ошибок, автономные тесты: 116 пройдены, 0 провалено. Linux пропускает Android-only private-storage, Debris/Chunk live graph и Chest restore проверки. Android runtime для текущей ветки не подтверждён.

Подробный отчёт находится в `reports/`. Не устанавливать и не публиковать текущий исходник как готовый мод до прохождения Android acceptance.
