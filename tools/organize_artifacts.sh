#!/usr/bin/env bash
# Safe, date-aware reorganization of tracked root-level artifacts.
# Default: preview only. Apply: bash tools/organize_artifacts.sh --apply
set -euo pipefail
cd "$(dirname "$0")/.."
mode="${1:---dry-run}"
if [[ "$mode" != "--dry-run" && "$mode" != "--apply" ]]; then echo 'Usage: bash tools/organize_artifacts.sh [--dry-run|--apply]' >&2; exit 2; fi
if [[ "$mode" == "--apply" ]] && [[ -n "$(git status --porcelain)" ]]; then echo 'ERROR: worktree must be clean' >&2; exit 1; fi
move() {
  local src="$1" dst="$2"
  [[ -f "$src" ]] || return 0
  if [[ -e "$dst" ]]; then echo "SKIP collision: $dst" >&2; return 1; fi
  if [[ "$mode" == "--dry-run" ]]; then printf 'PLAN %s -> %s\n' "$src" "$dst"; else mkdir -p "$(dirname "$dst")"; git mv -- "$src" "$dst"; printf 'MOVED %s -> %s\n' "$src" "$dst"; fi
}
shopt -s nullglob
for f in QuickSave_Android_*.zip; do move "$f" "artifacts/builds/quicksave/$f"; done
for f in 'Content Patcher'*.zip 'Custom Dungeon Floors'*.zip 'Entoarox Framework'*.zip 'Expanded Preconditions Utility'*.zip 'Extra Map Layers'*.zip 'FarmTypeManager'*.zip 'Generic Mod Config Menu'*.zip 'SpaceCore'*.zip 'Spawn.Monsters'*.zip 'Stardust Core'*.zip; do move "$f" "artifacts/third-party/mods/$f"; done
for f in SMAPI-Launcher-*.7z Stardew-Valley-*.7z; do move "$f" "artifacts/third-party/loaders/$f"; done
for f in StardewValleyExpanded-master.zip.part*; do move "$f" "artifacts/third-party/sve/$f"; done
for f in abc.smapi.gameloader.part_*; do move "$f" "artifacts/third-party/gameloader/$f"; done
for f in StardewModDiagnostics_Forensic_*.txt; do
  if [[ "$f" =~ ^StardewModDiagnostics_Forensic_([0-9]{4})([0-9]{2})([0-9]{2})_ ]]; then move "$f" "artifacts/diagnostics/forensic/${BASH_REMATCH[1]}-${BASH_REMATCH[2]}-${BASH_REMATCH[3]}/$f"; fi
done
for f in StardewModDiagnostics_*.txt; do
  if [[ "$f" =~ ^StardewModDiagnostics_([0-9]{4})([0-9]{2})([0-9]{2})_ ]]; then move "$f" "artifacts/diagnostics/smapi/${BASH_REMATCH[1]}-${BASH_REMATCH[2]}-${BASH_REMATCH[3]}/$f"; fi
done
# Excluded deliberately: savegames, raw QuickSave.log, unknown archives, docs, csproj, manifest, scripts.
if [[ "$mode" == "--apply" ]]; then echo 'Review git diff --cached --stat and update links/workflows before commit.'; else echo 'DRY RUN ONLY: nothing changed.'; fi
