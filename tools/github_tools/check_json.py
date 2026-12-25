#!/usr/bin/env python3
"""Validate JSON syntax in one or more files/directories."""
import json, sys
from pathlib import Path
SKIP = {".git", "node_modules", ".venv", "bin", "obj", "__pycache__"}

def main() -> int:
    roots = [Path(x) for x in sys.argv[1:]] or [Path(".")]
    files = []
    for root in roots:
        if root.is_file() and root.suffix.lower() == ".json": files.append(root)
        elif root.is_dir(): files.extend(p for p in root.rglob("*.json") if not any(part in SKIP for part in p.parts))
        else:
            print(f"[ERROR] Missing JSON path: {root}")
            return 2
    files = sorted(set(files)); errors = 0
    for path in files:
        try: json.loads(path.read_text(encoding="utf-8"))
        except (OSError, UnicodeError, json.JSONDecodeError) as exc:
            print(f"[ERROR] {path}: {exc}"); errors += 1
    print(f"Checked JSON: {len(files)} | Errors: {errors}")
    return 1 if errors else 0

if __name__ == "__main__": raise SystemExit(main())
