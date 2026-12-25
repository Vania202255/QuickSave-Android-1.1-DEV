# Карта веток и Pull Requests

Перечень отражает назначение веток на момент инвентаризации. Это не разрешение их удалять.

## Рабочие ветки

- feat/dungeon-entity-stable-identity - единственная текущая рабочая ветка.
- quicksave-1.5.1-dungeon-state-dto - защищённая/базовая линия; не изменять.
- main - отдельная ветка; не изменять.

## Связанные ветки 1.5.1

- feat/dungeon-restore-transaction-core
- feat/dungeon-runtime-restore-foundation
- feat/dungeon-tile-dto-hardening
- fix/dungeon-dto-empty-floor-hash

Эти ветки содержат связанные этапы разработки. Не cherry-pick/merge автоматически: сначала сравнить commits и проверить, не содержатся ли изменения уже в текущей линии.

## Открытые PR, обнаруженные при инвентаризации

- PR #9: feat/dungeon-tile-dto-hardening -> feat/dungeon-restore-transaction-core, open, not merged. Не закрывать и не менять base/head автоматически.
- PR #2: временный CI PR для линии 1.3, open/draft. Исторический; не закрывать автоматически.

## Исторические и вспомогательные ветки

Сохранены без изменений: quicksave-1.2-test, quicksave-1.3-ci-base, quicksave-1.3-test, quicksave-1.4* branches, quicksave-1.5.0-dungeon-state-replay, backup/merge-smapi-parts, feature/quicksave-analyzer-standalone, stardew-android-repairer, stardew-mod-diagnostics* и вспомогательные chore/*, включая `chore/chatgpt-workflow-and-navigation`.

## Недавние организационные изменения

- PR #11 (`chore/chatgpt-workflow-and-navigation` -> `feat/dungeon-entity-stable-identity`) merged as `1ee3fe9faf8b0e7c7f1db98658bfc9ed1c0d6e37`; documentation/templates only, no runtime source changes.

## Политика уборки

- Не удалять ветки только потому, что они старые.
- Перед удалением сравнить ветку с текущей, проверить PR/tag/release references и сохранить уникальные commits.
- Не force-push и не переписывать историю.
