# QuickSave Android — 1.5.1 DEV

<escape>**Статус: ACTIVE DEVELOPMENT / NOT RELEASE-READY.**</escape>
Текущая рабочая ветка: `feat/dungeon-entity-stable-identity`.
Текущий статус, точный HEAD, CI и ограничения всегда сверяйте с [`.state/PROJECT_STATUS.md`](.state/PROJECT_STATUS.md).

## Начать работу с ChatGPT / coding agent

1. [`AGENTS.md`](AGENTS.md) — обязательные правила Git, безопасности и тестирования.
2. [`CHATGPT_WORKFLOW_RU.md`](CHATGPT_WORKFLOW_RU.md) — полный рабочий процесс ChatGPT/OpenCode, источники истины, handoff и критерии завершения.
3. [`.github/copilot-instructions.md`](.github/copilot-instructions.md) — короткие инструкции coding agents.
4. [`.state/PROJECT_STATUS.md`](.state/PROJECT_STATUS.md) — единственный актуальный статус текущей рабочей линии.
5. [`docs/KNOWN_LIMITATIONS.md`](docs/KNOWN_LIMITATIONS.md) — ограничения и блокеры.
6. [`docs/ANDROID_RUNTIME_TEST_CHECKLIST.md`](docs/ANDROID_RUNTIME_TEST_CHECKLIST.md) — Android acceptance R1–R12.
7. [`docs/DOCUMENTATION_INDEX_RU.md`](docs/DOCUMENTATION_INDEX_RU.md) — индекс технической документации.

## Ключевые инварианты

- Обычный игровой мир продолжает сохраняться штатным vanilla save path.
- Специальное сохранение касается только одного текущего сгенерированного этажа MineShaft / Skull Cavern / VolcanoDungeon, где находится игрок.
- Не сохранять все посещённые/кэшированные этажи; не ограничивать весь игровой мир одной локацией.
- Не изменять vanilla save и его резервные копии.
- FTM sidecars должны покрывать каждый обнаруженный активный FarmData owner.
- Неподдерживаемые состояния должны fail-closed до частичной мутации/commit.
- Linux CI, offline tests и Android runtime — разные уровни доказательств.

## Сборка и проверки

Требуется .NET 9 SDK и точные reference assemblies целевой игры/SMAPI:

```bash
dotnet --info
bash tools/build_and_test.sh
git diff --check
```

Подробности и требования к reference DLL: [`docs/BUILD_AND_TEST_RU.md`](docs/BUILD_AND_TEST_RU.md).

## Артефакты и релизы

GitHub Actions может создавать только явно помеченные TEST_ONLY artifacts для device testing. TEST_ONLY не означает готовый релиз и не подтверждает Android runtime. Не устанавливать на единственный/основной save: использовать disposable copy. Production release запрещён до PASS всех обязательных acceptance gates.

## Границы репозитория

- Runtime QuickSave, source, tests, technical docs and CI live here.
- Общие Termux/GitHub scripts live in the separate private [`github-tools`](https://github.com/Vania202255/github-tools) repository.
- ChatGPT/Termux task relay lives in [`OpenCode-Free-Agent-Bridge`](https://github.com/Vania202255/OpenCode-Free-Agent-Bridge).
- Android storage repair work is tracked separately in [`QuickSave-Android-Fix`](https://github.com/Vania202255/QuickSave-Android-Fix).
- External mods, user saves, diagnostic dumps and raw game archives are reference evidence, not runtime dependencies. Do not add new unrelated binary material to the root.

## Безопасность и инструменты

Только бесплатные инструменты и бесплатные лимиты. Не помещать секреты, токены, личные сохранения и приватные данные в Git. Не удалять архивы/ветки и не переписывать историю без отдельного разрешения. См. [`AGENTS.md`](AGENTS.md).
