#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
REFS="${SDV_REFS_PATH:-$ROOT/lib}"
PROJECT="$ROOT/diagnostics/KernelDiagnostics/KernelDiagnostics.csproj"
BUILD="$ROOT/diagnostics/.build"
PACKAGE="$ROOT/diagnostics/dist"
OBJ="$ROOT/diagnostics/.obj"
REQUIRED=(StardewModdingAPI.dll SMAPI.Toolkit.dll SMAPI.Toolkit.CoreInterfaces.dll StardewValley.dll StardewValley.GameData.dll MonoGame.Framework.dll xTile.dll BmFont.dll Lidgren.Network.dll)
for f in "${REQUIRED[@]}"; do
  test -f "$REFS/$f" || { echo "MISSING reference assembly: $REFS/$f"; exit 2; }
done
VERSION_FILE="$REFS/REFERENCE_DLLS_VERSION.txt"
HASH_FILE="$REFS/REFERENCE_DLL_SHA256SUMS.txt"
test -f "$VERSION_FILE" || { echo "MISSING $VERSION_FILE"; exit 2; }
test -f "$HASH_FILE" || { echo "MISSING $HASH_FILE"; exit 2; }
grep -Fq "Stardew Valley Android 1.6.15.3 Build 26177" "$VERSION_FILE" || { echo "Wrong Stardew reference version"; exit 2; }
grep -Fq "SMAPI Android 4.3.2.5" "$VERSION_FILE" || { echo "Wrong SMAPI reference version"; exit 2; }
(cd "$REFS" && sha256sum -c REFERENCE_DLL_SHA256SUMS.txt)
for f in "${REQUIRED[@]}"; do grep -Fq "  $f" "$HASH_FILE" || { echo "Checksum manifest missing $f"; exit 2; }; done
rm -rf "$BUILD" "$PACKAGE" "$OBJ"
mkdir -p "$BUILD" "$PACKAGE" "$OBJ"
entries=(
  "quicksave-core|QS_KERNEL_CORE|QuickSaveCoreDiagnostics|DLX.QuickSave.Diagnostics.Core|QuickSaveCore Diagnostics"
  "world-save|QS_KERNEL_WORLD|WorldSaveDiagnostics|DLX.QuickSave.Diagnostics.WorldSave|World Save Engine Diagnostics"
  "ftm-integration|QS_KERNEL_FTM|FTMEngineDiagnostics|DLX.QuickSave.Diagnostics.FTM|FTM Integration Engine Diagnostics"
  "dungeon|QS_KERNEL_DUNGEON|DungeonEngineDiagnostics|DLX.QuickSave.Diagnostics.Dungeon|Dungeon Engine Diagnostics"
  "entity|QS_KERNEL_ENTITY|EntityEngineDiagnostics|DLX.QuickSave.Diagnostics.Entity|Entity Engine Diagnostics"
  "integrity|QS_KERNEL_INTEGRITY|IntegrityEngineDiagnostics|DLX.QuickSave.Diagnostics.Integrity|Integrity Engine Diagnostics"
  "transaction|QS_KERNEL_TRANSACTION|TransactionEngineDiagnostics|DLX.QuickSave.Diagnostics.Transaction|Transaction Engine Diagnostics"
  "diagnostics|QS_KERNEL_DIAGNOSTICS|DiagnosticsEngineDiagnostics|DLX.QuickSave.Diagnostics.Diagnostics|Diagnostics Engine Diagnostics"
)
for entry in "${entries[@]}"; do
  IFS='|' read -r id symbol folder uid name <<< "$entry"
  out="$BUILD/$id"
  mkdir -p "$out" "$PACKAGE/$folder"
  dotnet build "$PROJECT" -c Release -v minimal \
    -p:SdvRefsPath="$REFS" \
    -p:DefineConstants="$symbol" \
    -p:AssemblyName="$folder" \
    -p:OutputPath="$out/" \
    -p:BaseIntermediateOutputPath="$OBJ/$id/"
  cp "$out/$folder.dll" "$PACKAGE/$folder/$folder.dll"
  cat > "$PACKAGE/$folder/manifest.json" <<EOF
{
  "Name": "$name",
  "Author": "QuickSave Android contributors",
  "Version": "0.1.0-alpha.1",
  "Description": "Independent passive SMAPI host-event diagnostics for $id. Internal kernel tracing is not yet connected.",
  "UniqueID": "$uid",
  "EntryDll": "$folder.dll",
  "MinimumApiVersion": "4.3.0",
  "UpdateKeys": []
}
EOF
done
mkdir -p "$ROOT/release"
(cd "$PACKAGE" && zip -qr "$ROOT/release/QuickSave_8_Kernel_Diagnostics_ALPHA.zip" .)
sha256sum "$ROOT/release/QuickSave_8_Kernel_Diagnostics_ALPHA.zip" > "$ROOT/release/QuickSave_8_Kernel_Diagnostics_ALPHA.zip.sha256"
echo "PACKAGED: $ROOT/release/QuickSave_8_Kernel_Diagnostics_ALPHA.zip"
unzip -l "$ROOT/release/QuickSave_8_Kernel_Diagnostics_ALPHA.zip"
