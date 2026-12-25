#!/data/data/com.termux/files/usr/bin/bash

set -u

PROJECT="$HOME/QuickSave_Android_1.1_DEV"
SOURCES="/storage/emulated/0/Download/mods 2.0"
LOCK="$PROJECT/.state/chain.lock"
STATUS="$PROJECT/.state/PROJECT_STATUS_1.1_DEV.md"

MODELS=(
  "opencode/deepseek-v4.1-flash-free"
  "opencode/big-pickle"
  "opencode/hy4-flash-free"
  "opencode/iceman-free"
  "opencode/mimo-v2.6-flash-free"
  "opencode/muse-ember-1.1-free"
  "opencode/nemotron-3.5-lightning-free"
  "opencode/nemotron-3.5-super-vl-free"
)

cd "$PROJECT" || exit 1

if [ ! -d "$SOURCES" ]; then
  echo "STOP: папка исходных материалов не найдена: $SOURCES"
  exit 1
fi

if ! command -v opencode >/dev/null 2>&1; then
  echo "STOP: OpenCode не найден."
  exit 1
fi

echo "=== Проверка OpenCode ==="
opencode --version || exit 1

if ! opencode run --help 2>&1 | grep -q -- '--model'; then
  echo "STOP: установленная версия не подтвердила поддержку --model."
  echo "Проверь opencode run --help. Никакие агенты не запущены."
  exit 1
fi

mkdir -p logs handoffs .state backup

if ! mkdir "$LOCK" 2>/dev/null; then
  echo "STOP: обнаружен активный или оставшийся lock:"
  echo "$LOCK"
  echo "Не удаляй его, пока не проверишь, не работает ли другая эстафета."
  exit 1
fi

cleanup() {
  rmdir "$LOCK" 2>/dev/null || true
}
trap cleanup EXIT INT TERM

MODEL_LIST="$(opencode models 2>&1)" || {
  echo "STOP: не удалось получить список моделей."
  exit 1
}

READY_MODELS=()
PREFLIGHT_LOG="$PROJECT/logs/model_preflight_$(date '+%Y%m%d_%H%M%S').log"
echo "=== Проверка восьми выбранных моделей ===" | tee -a "$PREFLIGHT_LOG"
for model in "${MODELS[@]}"; do
  if ! printf '%s\n' "$MODEL_LIST" | grep -Fq "$model"; then
    echo "SKIP: модель отсутствует в локальном списке: $model" | tee -a "$PREFLIGHT_LOG"
    continue
  fi

  if [ "${QUICKSAVE_SKIP_PREFLIGHT:-0}" = "1" ]; then
    echo "LIST-ONLY: $model START=$(date -Iseconds) END=$(date -Iseconds)" | tee -a "$PREFLIGHT_LOG"
    READY_MODELS+=("$model")
    continue
  fi

  preflight_start="$(date -Iseconds)"
  echo "PREFLIGHT START: $model at $preflight_start" | tee -a "$PREFLIGHT_LOG"
  preflight_output="$(opencode run --model "$model" "Ответь ровно одним словом: OK." 2>&1)"
  preflight_code=$?
  preflight_end="$(date -Iseconds)"
  {
    printf '%s\n' "$preflight_output"
    echo "PREFLIGHT_START=$preflight_start"
    echo "PREFLIGHT_END=$preflight_end"
    echo "PREFLIGHT_EXIT=$preflight_code"
  } >> "$PREFLIGHT_LOG"
  if [ "$preflight_code" -eq 0 ]; then
    echo "READY: $model" | tee -a "$PREFLIGHT_LOG"
    READY_MODELS+=("$model")
  else
    echo "SKIP: preflight failed for $model (exit=$preflight_code)" | tee -a "$PREFLIGHT_LOG"
  fi
done

if [ "${#READY_MODELS[@]}" -eq 0 ]; then
  echo "STOP: ни одна модель не прошла preflight. Лог: $PREFLIGHT_LOG"
  exit 1
fi

echo "Готовые модели: ${#READY_MODELS[@]} из ${#MODELS[@]}" | tee -a "$PREFLIGHT_LOG"

PROMPT=$(cat <<'TASK'
ТЫ — ОДИН ИЗ ПОСЛЕДОВАТЕЛЬНЫХ AI-РАЗРАБОТЧИКОВ QUICKSave ANDROID 1.1 DEV.

РАБОЧАЯ ПАПКА:
~/QuickSave_Android_1.1_DEV

КОНТЕКСТ:
Это отдельная рабочая копия на основе последнего исходного архива QuickSave Android 1.0. Не начинай с нуля и не переписывай архитектуру без доказанной необходимости. Не изменяй QuickSave Android 1.0, его резервные копии и исходные материалы в /storage/emulated/0/Download/mods 2.0.

ОБЯЗАТЕЛЬНО В НАЧАЛЕ:
1. Прочитай README_RU.md, CHANGELOG_1.1_DEV_RU.md, docs/ISSUE_REGISTER_AND_RESEARCH_RU.md, docs/BUILD_REQUIREMENTS_RU.md и .state/PROJECT_STATUS_1.1_DEV.md.
2. Изучи текущий diff и фактические исходники; не повторяй уже выполненную работу.
3. Проверь точные зависимости и target assemblies. Целевая среда пользователя: Stardew Valley Android 1.6.15.3 Build 26177, SMAPI Android 4.3.2.5. Не подменяй их assemblies другой версии.
4. Проверь доступность .NET 9 SDK и все файлы lib/; если чего-то нет, укажи точный blocker, не выдумывай сборку.

ТЕКУЩИЕ ГЛАВНЫЕ ЗАДАЧИ:
- Проверить и завершить runtime-state восстановление: timeOfDay, current location, player coordinates, facing; особенно порядок LoadStageChanged:Preloaded/Loaded / SaveLoaded / DayStarted на SMAPI Android 4.3.2.5.
- Проверить новый LoadStagingOwnership: GUID-папки, marker, безопасное удаление, старые папки без marker оставлять нетронутыми.
- Проверить исправление FTM scanner: корневой manifest не должен скрывать вложенный Mods/FarmTypeManager; затем подтвердить реальные sidecars FTM 1.26.1.
- Сохранить fail-closed аудит сериализации и проверить последствия пропуска cleanupBeforeSave/trinket unapply; не удалять эту защиту без доказательства.
- SVE JsonAssets.ItemMigrator path1 error исследовать отдельно: сравнить обычную загрузку и QuickLoad, не исправлять SVE внутри QuickSave.
- Исправить все compile/test ошибки, добавить регрессионные тесты, подготовить точный handoff.

КРИТИЧЕСКИЕ ОГРАНИЧЕНИЯ:
- Не изменять оригинальный QuickSave Android 1.0 и пользовательские сохранения.
- Не запускать destructive git actions.
- Не удалять staging без проверенного owner marker.
- Не ослаблять проверки checksum, ownership, path containment или неизвестных типов.
- Не считать offline tests доказательством Android runtime.
- Не создавать установочный ZIP до успешной сборки и проверки структуры.
- Не запускать другие агенты, параллельные цепочки или повторный chain script.
- Не выставлять PROJECT_COMPLETE: YES без всех доказательств.

ПОРЯДОК:
Продолжай с текущего состояния 1.1 DEV. Перед изменениями сохрани diff/checksum и резервную копию рабочей папки. После работы обнови logs/, reports/, .state/PROJECT_STATUS_1.1_DEV.md и отдельный handoff. Разделяй PASS / FAIL / BLOCKED / NOT TESTED.

ФИНАЛЬНОЕ УСЛОВИЕ:
Пока нет точных reference assemblies, успешной сборки и реального Android A/B QuickSave/QuickLoad теста (включая FTM), проект остаётся DEVELOPMENT / NOT COMPLETE.
TASK
)

CYCLE=1

while true; do
  echo
  echo "=========================================="
  echo "QUICKSAVE ANDROID 1.1 DEV — ЦИКЛ $CYCLE"
  echo "=========================================="

  for index in "${!READY_MODELS[@]}"; do
    model="${READY_MODELS[$index]}"
    number=$((index + 1))
    timestamp="$(date '+%Y%m%d_%H%M%S')"
    logfile="$PROJECT/logs/C${CYCLE}_A${number}_${timestamp}.log"

    if grep -Fxq 'PROJECT_COMPLETE: YES' "$STATUS" 2>/dev/null; then
      echo "Проект отмечен завершённым. Эстафета остановлена."
      exit 0
    fi

    echo
    echo "=== Цикл $CYCLE / Агент $number / $model ==="
    echo "Лог: $logfile"

    {
      echo "PROJECT=$PROJECT"
      echo "SOURCE=$SOURCES"
      echo "CYCLE=$CYCLE"
      echo "AGENT=$number"
      echo "MODEL=$model"
      echo "START=$(date -Iseconds)"
      echo "------------------------------------------"
    } >> "$logfile"

    opencode run --model "$model" "$PROMPT" 2>&1 | tee -a "$logfile"
    result=${PIPESTATUS[0]}

    {
      echo
      echo "EXIT_CODE=$result"
      echo "END=$(date -Iseconds)"
    } >> "$logfile"

    echo "Агент $number завершил запуск. Код возврата: $result"

    if grep -Fxq 'PROJECT_COMPLETE: YES' "$STATUS" 2>/dev/null; then
      echo "Подтверждён маркер завершения. Эстафета остановлена."
      exit 0
    fi

    echo "Передача следующему агенту. Сначала он проверит handoff и фактические файлы."
  done

  echo
  echo "Цикл $CYCLE завершён. Проект пока не отмечен как готовый."
  CYCLE=$((CYCLE + 1))
done
