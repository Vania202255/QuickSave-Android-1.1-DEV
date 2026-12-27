# Структура QuickSave Android

## Код и тесты
- src/ — исходный код.
- modules/ — автономные специализированные ядра, если есть в выбранной ветке.
- tests/ — offline tests и runtime probes.
- lib/ — compile-time reference assemblies; сверять версии и SHA-256.
- i18n/ — локализация.
- tools/ — инструменты текущей линии.
- .github/workflows/ — CI.

## Документы и доказательства
- docs/ — текущие спецификации, исследования совместимости и индексы.
- reports/ — отчёты текущей линии с commit SHA.
- logs/ — воспроизводимые логи текущей линии.
- handoffs/ — передачи текущей линии.
- .state/ — актуальный статус, если присутствует.

## История
- archive/legacy-1.1/docs/ — документы и инструкции прототипа 1.1.
- archive/legacy-1.1/models/ — модельная цепочка и скрипт; не запускать без прямого запроса.
- archive/legacy-1.1/reports/ — исторические статусы.
- archive/legacy-1.1/handoffs/ — исторические передачи.
- archive/legacy-1.1/checksums/ — исторические checksum records.
- artifacts/historical/quicksave/<version>/ — старые тестовые ZIP по версии.

## Моды и немодовые источники
- artifacts/third-party/mods/<Mod>/<Version>/ — архивы модов.
- artifacts/third-party/sve/ — шесть частей одного SVE архива.
- artifacts/third-party/gameloader/ — Android/GameLoader package parts, не мод.
- reference/game/ и reference/loaders/ — немодовые игровые и launcher архивы.
- artifacts/research/dungeon/ — исследовательский набор.
- source-materials/incoming/unclassified/ — источники без подтверждённого типа.

## Правила
Сохранять оригинальные имена и даты из метаданных; не использовать дату перемещения как дату создания. Бинарные файлы переносить без распаковки/перекодирования. Неизвестные архивы держать в unclassified до проверки. Перемещение внутри публичного репозитория не делает пользовательские данные приватными.
