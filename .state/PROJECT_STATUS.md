# Текущее состояние QuickSave Android

- Версия исходников: `1.5.1-dev.2`.
- Рабочая ветка: `feat/dungeon-entity-stable-identity`.
- HEAD на момент обновления: `9bbc76a2172a1af28f124e02589f72194d31fec1`.
- Состояние проекта: разработка, `PROJECT_COMPLETE: NO`.
- Установочный ZIP для текущей ветки не собран и не подтверждён.

## Последняя подтверждённая проверка исходников

Source commit: `46021cc9c2403e8e8990ba719d95d2339e43a1ce`.

- GitHub Actions build: success.
- DTO validation: success.
- Автономные тесты: `PASSED=115`, `FAILED=0`.
- Build: 0 warnings, 0 errors.
- Android-only проверки на Linux были пропущены; это не Android runtime proof.

Текущий HEAD `9bbc76a2172a1af28f124e02589f72194d31fec1` включает последующие изменения документации относительно source commit выше.

## Критические незакрытые проверки

1. Android private-storage read/write/move и экспорт.
2. Реальный round-trip обычного мира с последующим vanilla save/load.
3. Сохранение и восстановление ровно текущего сгенерированного этажа шахты / Skull Cavern / вулкана.
4. Debris/Chunk: пока не поддерживается; при наличии на выбранном этаже требуется fail-closed.
5. Chest и Monster live restore на Android.
6. FTM 1.26.1 sidecar coverage для всех активных owners, включая Grandpa's Farm и SVE.
7. Проверка vanilla save path и rollback на реальном Android.

Подробности и критерии PASS/FAIL/BLOCKED: `docs/KNOWN_LIMITATIONS.md`, `docs/ANDROID_RUNTIME_TEST_CHECKLIST.md`.

## Правила безопасности

- Не менять vanilla save и его резервные копии.
- Не тестировать на единственной копии сохранения.
- Обычный игровой мир остаётся на обычном vanilla save path.
- Ограничение «один этаж» относится только к сгенерированным этажам подземелий, не ко всему игровому миру.
- Не публиковать и не выдавать ZIP за установочный до прохождения release gates.
