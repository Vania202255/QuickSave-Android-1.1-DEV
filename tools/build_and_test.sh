#!/data/data/com.termux/files/usr/bin/bash
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
REFS="${SDV_REFS_PATH:-$ROOT/lib}"
REQUIRED=(StardewModdingAPI.dll SMAPI.Toolkit.dll SMAPI.Toolkit.CoreInterfaces.dll StardewValley.dll StardewValley.GameData.dll MonoGame.Framework.dll xTile.dll BmFont.dll Lidgren.Network.dll)
MISSING=0
for file in "${REQUIRED[@]}"; do
  if [[ ! -f "$REFS/$file" ]]; then
    echo "MISSING: $REFS/$file"
    MISSING=1
  fi
done
if [[ "$MISSING" -ne 0 ]]; then
  echo "STOP: add exact Android game/SMAPI reference assemblies first."
  exit 2
fi

VERSION_FILE="$REFS/REFERENCE_DLLS_VERSION.txt"
HASH_FILE="$REFS/REFERENCE_DLL_SHA256SUMS.txt"
if [[ ! -f "$VERSION_FILE" || ! -f "$HASH_FILE" ]]; then
  echo "STOP: missing reference version/hash records:"
  echo "  $VERSION_FILE"
  echo "  $HASH_FILE"
  echo "Record the verified game/SMAPI versions and SHA-256 of every required DLL before building."
  exit 2
fi
if ! grep -Fq 'Stardew Valley Android 1.6.15.3 Build 26177' "$VERSION_FILE"; then
  echo "STOP: reference version record does not identify Stardew Valley Android 1.6.15.3 Build 26177."
  exit 2
fi
if ! grep -Fq 'SMAPI Android 4.3.2.5' "$VERSION_FILE"; then
  echo "STOP: reference version record does not identify SMAPI Android 4.3.2.5."
  exit 2
fi
if ! command -v sha256sum >/dev/null 2>&1; then
  echo "STOP: sha256sum is required to verify reference assemblies."
  exit 3
fi
(
  cd "$REFS"
  sha256sum -c REFERENCE_DLL_SHA256SUMS.txt
)
for file in "${REQUIRED[@]}"; do
  if ! grep -Fq "  $file" "$HASH_FILE"; then
    echo "STOP: checksum manifest does not list required file: $file"
    exit 2
  fi
done

if ! command -v dotnet >/dev/null 2>&1; then
  echo "STOP: .NET 9 SDK (dotnet) is not installed in this Termux environment."
  exit 3
fi
if ! dotnet --list-sdks | grep -Eq '^9\.'; then
  echo "STOP: this project targets net9.0; install a .NET 9 SDK before building."
  exit 3
fi
cd "$ROOT"
if ! cmp -s src/Core/FtmRuntimeOwnerResolver.cs modules/FTM/FtmRuntimeOwnerResolver.cs; then
  echo "STOP: FTM resolver compatibility copy diverged from the standalone module source."
  exit 4
fi
dotnet build QuickSave.csproj -c Release -v minimal -p:SdvRefsPath="$REFS"
dotnet build modules/WorldSave.StardewAdapter/QuickSave.WorldSave.StardewAdapter.csproj -c Release -v minimal -p:SdvRefsPath="$REFS"
dotnet build modules/DungeonEngine.StardewAdapter/QuickSave.DungeonEngine.StardewAdapter.csproj -c Release -v minimal -p:SdvRefsPath="$REFS"
dotnet run --project tests/FTM.Tests/QuickSave.FTM.Tests.csproj -c Release
dotnet run --project tests/QuickSave.Tests/QuickSave.Tests.csproj -c Release
timeout 240s dotnet run --project tests/QuickSave.GameApiProbe/QuickSave.GameApiProbe.csproj -c Release -p:SdvRefsPath="$REFS"
dotnet run --project tests/DungeonEngine.Tests/QuickSave.DungeonEngine.Tests.csproj -c Release
dotnet run --project tests/DiagnosticsEngine.Tests/QuickSave.DiagnosticsEngine.Tests.csproj -c Release
