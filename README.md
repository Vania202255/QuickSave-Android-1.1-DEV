# QuickSave Android 1.1 DEV

> **SOURCE-ONLY / NOT VERIFIED FOR INSTALLATION.** Сборка и Android runtime требуют отдельного подтверждения.

## Быстрый вход
- [Инструкции для ChatGPT и AI-агентов](AGENTS.md)
- [Описание проекта на русском](README_RU.md)
- [Текущее состояние и ограничения](AGENT_START_HERE_RU.md)
- [Карта репозитория](docs/REPOSITORY_MAP_RU.md)
- [Каталог архивов, логов и сохранений](docs/ARTIFACT_CATALOG_RU.md)
- [План безопасной сортировки](docs/REORGANIZATION_PLAN_RU.md)

## Где искать
| Задача | Путь |
| --- | --- |
| Логика QuickSave / QuickLoad | `src/Core/` |
| Точка входа SMAPI | `src/ModEntry.cs` |
| API | `src/Api/` |
| Настройки | `src/ModConfig.cs` |
| Тесты | `tests/QuickSave.Tests/` |
| Сборка | `QuickSave.csproj`, `tools/`, `.github/workflows/` |
| Локализация | `i18n/` |
| Библиотеки | `lib/` |
| Исследования и отчёты | `docs/`, `reports/`, `handoffs/` |

**Важно:** корень содержит исторические архивы, логи и пользовательские сохранения. Они пока не перемещены: перемещение может нарушить ссылки, проверки целостности или раскрыть данные. См. каталог и план.
