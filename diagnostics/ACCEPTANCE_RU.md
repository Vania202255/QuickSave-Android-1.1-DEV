# Критерии готовности восьми диагностических модов

## Текущий alpha-slice
- 8 отдельных SMAPI manifests и DLL с уникальными UniqueID.
- Автоматическое открытие диагностической сессии при GameLaunched.
- Отдельный JSONL-файл в папке конкретного мода.
- Запись SMAPI lifecycle событий: GameLaunched, SaveLoaded, Saving, Saved, DayStarted, heartbeat, ReturnedToTitle.
- Никаких вызовов Save/Load, Harmony, изменения мира, чтения XML или sidecar payload.
- Все создаваемые файлы находятся внутри папки соответствующего мода.

## Не закрыто — не называть готовым
- Внутренние события специализированных ядер (capture, DTO, serializer, hashes, coverage, restore, rollback).
- Проверки kernel-specific invariants и сопоставление expected/observed.
- Финальный агрегированный отчёт с findings.
- Сборка на точных Android/SMAPI references и успешный CI artifact.
- Android device acceptance на Stardew Valley Android 1.6.15.3 / SMAPI 4.3.2.5.

## Release gate
ZIP разрешено выдавать как installable alpha только после успешной GitHub Actions сборки, проверки восьми manifests/DLL в архиве, проверки SHA-256 и ручного Android smoke test на копии сохранения. Полная диагностика остаётся отдельным gate после добавления kernel-specific trace adapters.
