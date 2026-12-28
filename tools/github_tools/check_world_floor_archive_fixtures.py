#!/usr/bin/env python3
"""Validate anonymized aggregate metadata extracted from supplied Stardew SaveGame XML fixtures."""
import json
import sys
from pathlib import Path

path=Path(sys.argv[1] if len(sys.argv)>1 else "tests/fixtures/world-floor-archive-save-fixtures.json")
data=json.loads(path.read_text(encoding="utf-8"))
assert data.get("schemaVersion")==1, "unsupported fixture schema"
assert data.get("gameVersion")=="1.6.15.3", "fixture game version mismatch"
slots=data.get("slots")
assert isinstance(slots,list) and len(slots)==2, "expected exactly two primary save fixtures"
assert len({s.get("fixtureId") for s in slots})==2, "fixture ids must be unique"
for slot in slots:
    assert slot["locationCount"]>0, "empty location graph"
    assert slot["customLocationCount"]==130, "modded Custom_* map count changed"
    assert slot["fixedMineLocationPresent"] is True, "fixed Mine location missing"
    assert slot["generatedMineFloorCount"]==0, "fixture unexpectedly contains generated mine floors"
    assert slot["generatedVolcanoFloorCount"]==0, "fixture unexpectedly contains generated volcano floors"
print("PASS: 2 anonymized save-derived fixtures; 130 Custom_* locations each; no generated-floor XML records.")
