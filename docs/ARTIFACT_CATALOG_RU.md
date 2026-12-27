# Каталог артефактов и исходных данных

Это навигация, а не подтверждение целостности, лицензии или происхождения.

## Пользовательские данные — оставлены без перемещения
В корне остаются реальные игровые сохранения, метаданные слотов и персональные QuickSave/SMAPI diagnostics. Содержимое не изменялось. Они по-прежнему публично доступны при текущей видимости репозитория; перенос в другую папку не сделал бы их приватными. Удаление из дерева и очистка Git history требуют отдельного решения.

## Исторические QuickSave builds
- 1.1: artifacts/historical/quicksave/1.1/
- 1.4: artifacts/historical/quicksave/1.4/
- 1.5.0: artifacts/historical/quicksave/1.5.0/
- 1.5.1-dev.3 TEST_ONLY: artifacts/historical/quicksave/1.5.1-dev.3/
Это исторические/TEST_ONLY ZIP, не актуальная рабочая база.

## Сторонние моды
Архивы сгруппированы в artifacts/third-party/mods/ по имени и версии. SVE parts — artifacts/third-party/sve/. Android/GameLoader parts — artifacts/third-party/gameloader/. CI проверяет CRC/manifest только для SVE, Content Patcher и Farm Type Manager.

## Немодовые и исследовательские материалы
- reference/game/ — игровой архив.
- reference/loaders/ — архив загрузчика.
- artifacts/research/dungeon/ — исследовательский набор.
- source-materials/incoming/unclassified/ — источники без подтверждённой классификации.

## История
Прототип 1.1: archive/legacy-1.1/. Модельная цепочка находится в models/ и не запускалась при сортировке.
