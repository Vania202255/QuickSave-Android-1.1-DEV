# Отчёт: интеграция github-tools в QuickSave Android

Дата: 2026-12-25
Репозиторий QuickSave: `Vania202255/QuickSave-Android-1.1-DEV`
Ветка: `feat/dungeon-entity-stable-identity`
Проверенный commit: `d501e1d0d29d2e47215f516b08d9ff5484fddbcb`

## Что изменено

- Добавлены `tools/github_tools/check_json.py` и `tools/github_tools/pack_mod.py` — автономные, dependency-free копии проверенных утилит из приватного репозитория `Vania202255/github-tools`.
- Добавлены unit tests: проверка структуры `Mods/QuickSave/`, manifest, исключения секретных файлов, CRC ZIP и запрета перезаписи существующего архива без явного разрешения.
- GitHub Actions теперь валидирует `manifest.json` и `i18n/*.json`, запускает тесты packer и использует его для создания TEST_ONLY ZIP вместо ручной упаковки через `zip -qr`.
- Публичный QuickSave CI не обращается к приватному репозиторию и не требует его credentials.
- Runtime save/load code, vanilla save path, dungeon DTO logic и игровые данные не менялись.

## Проверка QuickSave

Workflow: [51749547903](https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51749547903)

- .NET SDK: 9.0.321.
- Mod build: 0 warnings, 0 errors.
- Offline tests: `PASSED=116`, `FAILED=0`.
- Metadata JSON: 3 files, 0 errors.
- Vendored packaging tests: 2 passed.
- Android runtime assembly extractor self-test: passed.
- `git diff --check`: passed.
- TEST_ONLY ZIP build and upload: passed.

## TEST_ONLY artifact

- Name: `QuickSave_Android_1.5.1-dev.3_TEST_ONLY.zip`
- Artifact ID: `17833004734`
- Download page: https://github.com/Vania202255/QuickSave-Android-1.1-DEV/actions/runs/51749547903/artifacts/17833004734
- ZIP SHA-256: `8ce9d810786070093b344a3aa30c3f9a2c5eceef291f968ec97a7674b22a4a27`
- Retention expiry: 2027-01-08.

## Upstream tools

Private upstream: https://github.com/Vania202255/github-tools
Feature branch: `feat/safe-quicksave-tooling`
The separate tools branch includes guarded `quick_push.sh`, safe sparse folder download, JSON validation, ID search, PNG chunk/CRC validation, conflict-safe JSON merge, safe manifest-aware ZIP packing and CI tests.

## Limitations

This is a source/CI integration only. Linux CI does not prove Android private-storage access, live Debris/Chunk NetFields restoration, Chest/Monster runtime restore, FTM/SVE integration, or vanilla save/reload safety. Keep the TEST_ONLY label and Android R1-R12 release gates. Do not install against the only copy of a save.
