#!/usr/bin/env bash
# Read-only inventory of tracked artifacts.
# File movement is intentionally disabled until the owner explicitly authorizes it.
set -euo pipefail
cd "$(dirname "$0")/.."

mode="${1:---dry-run}"
if [[ "$mode" != "--dry-run" && "$mode" != "--apply" ]]; then
  echo 'Usage: bash tools/organize_artifacts.sh [--dry-run|--apply]' >&2
  exit 2
fi

if [[ "$mode" == "--apply" ]]; then
  cat >&2 <<'EOF'
BLOCKED: automatic artifact movement is disabled.
AGENTS.md requires separate owner approval before moving ZIP/7z/.part files,
game saves, or diagnostic logs. This command made no changes.
EOF
  exit 3
fi

# Count tracked paths without printing filenames or file contents.
count_matches() {
  local pattern="$1"
  git ls-files -z -- . |
    while IFS= read -r -d '' path; do
      case "$path" in
        $pattern) printf '.\n' ;;
      esac
    done | wc -l | tr -d ' '
}

save_metadata=$(count_matches '*Autosave*')
save_metadata=$((save_metadata + $(count_matches '*SaveGameInfo*')))
logs=$(count_matches '*QuickSave.log')
diagnostics=$(count_matches '*StardewModDiagnostics_*.txt')
archives=$(git ls-files -z -- '*.zip' '*.7z' '*.part*' | tr -cd '\0' | wc -c | tr -d ' ')

printf 'READ-ONLY ARTIFACT INVENTORY\n'
printf 'Tracked Autosave/SaveGameInfo files: %s\n' "$save_metadata"
printf 'Tracked raw QuickSave logs: %s\n' "$logs"
printf 'Tracked diagnostic reports: %s\n' "$diagnostics"
printf 'Tracked ZIP/7z/part archive files: %s\n' "$archives"
printf 'No files moved, renamed, copied, or modified.\n'
