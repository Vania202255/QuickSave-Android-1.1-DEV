# Реестр связанных GitHub-репозиториев

Инвентаризация доступных репозиториев владельца на 2026-12-25. Реестр описывает назначение, а не разрешает автоматически переносить файлы или объединять проекты.

| Репозиторий | Роль | Правило взаимодействия |
|---|---|---|
| [QuickSave-Android-1.1-DEV](https://github.com/Vania202255/QuickSave-Android-1.1-DEV) | Единственный текущий репозиторий исходников QuickSave 1.5.1 DEV | Runtime-разработка только по AGENTS.md, CHATGPT_WORKFLOW_RU.md и .state/PROJECT_STATUS.md. |
| [QuickSave-Android-Fix](https://github.com/Vania202255/QuickSave-Android-Fix) | Отдельный ремонтный/архивный проект Android storage и сопутствующих материалов | Не считать основной веткой QuickSave runtime. Не переносить код автоматически. |
| [OpenCode-Free-Agent-Bridge](https://github.com/Vania202255/OpenCode-Free-Agent-Bridge) | Частный мост задач ChatGPT ↔ GitHub ↔ OpenCode в Termux | Инфраструктура исполнения задач; issue-текст не является shell-командой. |
| [github-tools](https://github.com/Vania202255/github-tools) | Частная коллекция общих GitHub/Termux/modding scripts | Инструменты разработки, не runtime-зависимость QuickSave. В публичный QuickSave CI не добавлять доступ к приватному репозиторию. |
| [150](https://github.com/Vania202255/150) | Пустой репозиторий на момент проверки | Не назначать ему проект и не удалять без решения пользователя. |

## Разделение проектов

- QuickSave Android — единственная текущая линия разработки мода.
- Android repairer — самостоятельный инструмент/исследование, не часть QuickSave runtime.
- OpenCode Bridge — транспорт и запуск задач, не источник истины по коду.
- github-tools — общие вспомогательные скрипты; runtime QuickSave использует только намеренно vendored и протестированную копию package tooling.
- Winter Santa's Village и LORIA не обнаружены среди пяти доступных репозиториев этой GitHub-инвентаризации. Это не доказывает, что проектов нет в других аккаунтах/организациях/пространствах; не создавать для них репозитории и не переносить туда файлы по догадке.

## Правила для ChatGPT

1. Перед работой сверять список доступных репозиториев и текущий статус.
2. Не считать похожие названия доказательством, что это один проект.
3. Не использовать QuickSave-Fix как альтернативную ветку runtime-мода.
4. Не хранить source-of-truth статусы в Bridge или github-tools.
5. Межрепозиторные копии скриптов должны быть осознанными, иметь источник, версию/commit и тесты.
6. Не переносить saves, private logs, APKs или сторонние моды в репозитории исходников.
7. Любое изменение границ проектов фиксировать здесь и в README соответствующего репозитория.

## Завершённые организационные изменения

- QuickSave docs/agent workflow: PR #11 merged into active feature branch; merge commit `1ee3fe9faf8b0e7c7f1db98658bfc9ed1c0d6e37`.
- QuickSave-Fix navigation and safe archive paths: PR #1 merged into `main`; merge commit `f077c9ca937e4e2828e12c808ef20a78e55a0df6`.
- OpenCode Bridge navigation/safety: PR #5 merged into `main`; merge commit `05fa08aa74f78e0aaf5620af63f865525d35f1ac`.
- github-tools navigation/safety: PR #1 merged into `main`; merge commit `c62d9b0bac299c50fb94b1b4395c05ed45204884`.

Изменения ограничены навигацией, документацией и шаблонами. Runtime QuickSave не изменялся.
