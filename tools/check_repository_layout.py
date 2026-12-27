#!/usr/bin/env python3
"""Read-only repository layout regression check."""
from pathlib import Path
import sys

ROOT = Path(__file__).resolve().parents[1]
required = [
    "archive/legacy-1.1/models/MODEL_CHAIN_1.1_DEV.md",
    "archive/legacy-1.1/models/run_quicksave_chain.sh",
    "artifacts/historical/quicksave/1.1/QuickSave_Android_1.1_DEV_TEST_INSTALL.zip",
    "artifacts/third-party/sve/StardewValleyExpanded-master.zip.part000",
    "artifacts/third-party/sve/StardewValleyExpanded-master.zip.part005",
    "artifacts/third-party/gameloader/abc.smapi.gameloader.part_000",
    "artifacts/third-party/gameloader/abc.smapi.gameloader.part_017",
    "artifacts/third-party/mods/ContentPatcher/2.9.1/Content Patcher 2.9.1-1915-2-9-1-1773542770.zip",
    "artifacts/third-party/mods/FarmTypeManager/1.26.1/FarmTypeManager RUS v1.26.1-45272-1-1776886914.zip",
    "reference/game/StardewValley/1.6.15.2-patched/Stardew-Valley-v1-6-15-2-patched.7z",
    "source-materials/incoming/unclassified/README.md",
    "docs/REPOSITORY_STRUCTURE_RU.md",
    "docs/SOURCE_MATERIALS_INDEX_RU.md",
]
missing=[p for p in required if not (ROOT/p).is_file()]
root_archives=[p.name for p in ROOT.iterdir() if p.is_file() and p.suffix.lower() in {".zip",".7z",".pdf"}]
if missing or root_archives:
    if missing: print(f"FAIL: missing required organized paths: {len(missing)}")
    if root_archives: print(f"FAIL: archive-like files remain at root: {len(root_archives)}")
    sys.exit(1)
print(f"PASS: repository layout; {len(required)} required paths present; no archive-like files at root")
