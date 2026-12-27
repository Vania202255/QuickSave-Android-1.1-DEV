# World Save Runtime Probe (TEST-ONLY)

Это отдельный временный SMAPI-мод для проверки World Save в настоящем игровом процессе. Он не является частью QuickSave и не подключает World Save к QuickSaveCore, ModEntry или игровым событиям.

## Запуск

1. Используй только отдельное тестовое сохранение или копию мира.
2. Установи папку `WorldSaveRuntimeProbe` из ZIP в `Mods`.
3. Запусти игру и загрузи тестовый мир.
4. Выполни SMAPI-команду:

```text
worldsave_probe_capture
```

5. Найди в SMAPI-логе строки `World Save raw capture`, `World Save unsupported` и итог `PASS` либо `World Save capture rejected`.

## Что проверяет

- Реальное чтение текущего игрового состояния на игровом потоке через ручную консольную команду.
- Runtime coverage audit и fail-closed причины для неподдерживаемых объектов.
- Реальную сериализацию SaveGame и Farmer в памяти.
- Контракт WorldSaveEngine, SHA-256 и self-preflight снимка.

## Чего не делает

- Не записывает и не заменяет файлы сохранения.
- Не вызывает SaveGame.Save или SaveGame.Load.
- Не создаёт staging-каталоги и не меняет текущий слот.
- Не подписывается на SaveLoaded, Saving, UpdateTicked или другие lifecycle-события.
- Не подключается к QuickSaveCore и другим специализированным ядрам.

Если проверка завершается отказом, передай SMAPI-лог. Не удаляй сообщения об unsupported findings: это диагностические причины, по которым снимок был отклонён.
