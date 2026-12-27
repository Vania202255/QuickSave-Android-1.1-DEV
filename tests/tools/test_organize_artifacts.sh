#!/usr/bin/env bash
set -euo pipefail

repo="$(mktemp -d)"
trap 'rm -rf "$repo"' EXIT
mkdir -p "$repo/tools"
cp "$(dirname "$0")/../../tools/organize_artifacts.sh" "$repo/tools/"
cp "$(dirname "$0")/../../.gitignore" "$repo/.gitignore"
cd "$repo"
git init -q
git config user.name test
git config user.email test@example.invalid
mkdir -p nested
printf 'save fixture\n' > Autosave
printf 'metadata fixture\n' > nested/SaveGameInfo_old
printf 'log fixture\n' > QuickSave.log
printf 'nested log fixture\n' > nested/QuickSave.log
printf 'diagnostic fixture\n' > StardewModDiagnostics_Forensic_20261228_test.txt
printf 'nested diagnostic fixture\n' > nested/StardewModDiagnostics_20261228_test.txt
printf 'archive fixture\n' > 'Stardew-Valley-test.7z'
printf 'nested archive fixture\n' > nested/Other.zip
git add .
git add -f Autosave nested/SaveGameInfo_old QuickSave.log nested/QuickSave.log StardewModDiagnostics_Forensic_20261228_test.txt nested/StardewModDiagnostics_20261228_test.txt
git commit -qm fixture
mkdir -p nested/new
touch nested/Autosave_new nested/SaveGameInfo_new nested/new/QuickSave.log nested/StardewModDiagnostics_20261228_new.txt
git check-ignore -q nested/Autosave_new
git check-ignore -q nested/SaveGameInfo_new
git check-ignore -q nested/new/QuickSave.log
git check-ignore -q nested/StardewModDiagnostics_20261228_new.txt

output="$(bash tools/organize_artifacts.sh --dry-run)"
grep -q 'Tracked Autosave/SaveGameInfo files: 2' <<<"$output"
grep -q 'Tracked raw QuickSave logs: 2' <<<"$output"
grep -q 'Tracked diagnostic reports: 2' <<<"$output"
grep -q 'Tracked ZIP/7z/part archive files: 2' <<<"$output"
grep -q 'No files moved' <<<"$output"
test -f Autosave
test -f nested/SaveGameInfo_old
test -f QuickSave.log
test -f nested/QuickSave.log
test -f StardewModDiagnostics_Forensic_20261228_test.txt
test -f nested/StardewModDiagnostics_20261228_test.txt
test -f Stardew-Valley-test.7z
test -f nested/Other.zip

if bash tools/organize_artifacts.sh --apply >/dev/null 2>&1; then
  echo 'FAIL: --apply unexpectedly succeeded' >&2
  exit 1
else
  status=$?
  test "$status" -eq 3
fi
test -f Autosave
test -f nested/SaveGameInfo_old
test -f QuickSave.log
test -f nested/QuickSave.log
test -f StardewModDiagnostics_Forensic_20261228_test.txt
test -f nested/StardewModDiagnostics_20261228_test.txt
test -f Stardew-Valley-test.7z
test -f nested/Other.zip
echo 'PASS: read-only inventory, ignore rules, and apply-block guard'
