# Удалённая сборка QuickSave Android 1.1 DEV через GitHub Actions

Эта сборка запускается на временном Linux runner GitHub. .NET 9 не требуется устанавливать на Android или в Termux.

## Важно

- Создай **private** репозиторий GitHub. Не публикуй проект публично.
- Загрузи в него всё содержимое папки `QuickSave_Android_1.1_DEV`, включая скрытую папку `.github`.
- Workflow `.github/workflows/build.yml` запускается при push в `main`/`master` и вручную через Actions.
- В репозитории содержатся reference DLL игры/SMAPI. Оставляй репозиторий приватным и не добавляй личные сохранения игры.

## После загрузки

1. Открой вкладку **Actions** репозитория.
2. Выбери **QuickSave Android 1.1 DEV build**.
3. Открой последний запуск. Успешный запуск должен завершить шаги сборки и offline tests.
4. Внизу страницы запуска открой **Artifacts** и скачай `QuickSave_Android_1.1_DEV_BUILD`.
5. Пришли мне ссылку на репозиторий или страницу запуска Actions. Я проверю результат и журналы.

## Что делает workflow

- Устанавливает .NET 9 SDK на GitHub runner.
- Запускает `bash tools/build_and_test.sh`, который проверяет девять DLL и SHA-256, компилирует `QuickSave.csproj` и запускает консольный набор offline tests.
- При успешном прохождении создаёт ZIP-кандидат с `QuickSave.dll`, `manifest.json` и `i18n`.
- Отмечает Android runtime как `NOT TESTED`: успешная компиляция не доказывает корректность поведения в игре.

**Нельзя устанавливать артефакт до проверки результатов сборки и последующих Android runtime tests.**
