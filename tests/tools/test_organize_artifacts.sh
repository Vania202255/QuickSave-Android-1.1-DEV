#!/usr/bin/env bash
set -euo pipefail

repo="$(mktemp -d)"
trap 'rm -rf "$repo"' EXIT
mkdir -p "$repo/tools"
cp "$(dirname "$0")/../../tools/organize_artifacts.sh" "$repo/tools/"
cd "$repo"
git init -q
git config user.name test
git config user.email test@example.invalid
printf 'save fixture\n' > Autosave
printf 'log fixture\n' > QuickSave.log
printf 'diagnostic fixture\n' > StardewModDiagnostics_Forensic_20261228_test.txt
printf 'archive fixture\n' > 'Stardew-Valley-test.7z'
git add .
git commit -qm fixture

output="$(bash tools/organize_artifacts.sh --dry-run)"
grep -q 'Tracked Autosave/SaveGameInfo files: 2' <<<"$output"
grep -q 'Tracked raw QuickSave logs: 2' <<<"$output"
grep -q 'Tracked diagnostic reports: 2' <<<"$output"
grep -q 'Tracked ZIP/7z/part archive files: 2' <<<"$output"
grep -q 'No files moved' <<<"$output"
test -f Autosave
test -f QuickSave.log
test -f StardewModDiagnostics_Forensic_20261228_test.txt
test -f Stardew-Valley-test.7z

if bash tools/organize_artifacts.sh --apply >/dev/null 2>&1; then
  echo 'FAIL: --apply unexpectedly succeeded' >&2
  exit 1
else
  status=$?
  test "$status" -eq 3
fi
test -f Autosave
test -f QuickSave.log
test -f StardewModDiagnostics_Forensic_20261228_test.txt
test -f Stardew-Valley-test.7z
echo 'PASS: read-only inventory and apply-block guard'
