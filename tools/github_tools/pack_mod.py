#!/usr/bin/env python3
"""Create a safe Stardew Valley mod ZIP with a validated manifest."""
import argparse, json, os
from pathlib import Path, PurePosixPath
import tempfile, zipfile

IGNORE_DIRS = {".git", "__pycache__", "node_modules", ".venv", "bin", "obj", "TestResults"}
IGNORE_FILES = {".DS_Store", "Thumbs.db"}
SECRET_NAMES = {".env", "id_rsa", "id_ed25519", "credentials.json", "secrets.json"}
SECRET_SUFFIXES = {".pem", ".key", ".p12", ".pfx", ".jks", ".keystore"}

def manifest_check(path: Path) -> None:
    manifest = path / "manifest.json"
    if not manifest.is_file(): raise ValueError(f"manifest.json is missing in {path}")
    data = json.loads(manifest.read_text(encoding="utf-8"))
    if not isinstance(data, dict): raise ValueError("manifest.json root must be an object")
    missing = [key for key in ("Name", "Version", "UniqueID") if not isinstance(data.get(key), str) or not data[key].strip()]
    if missing: raise ValueError("manifest.json missing required non-empty fields: " + ", ".join(missing))

def should_skip(path: Path) -> bool:
    if any(part in IGNORE_DIRS for part in path.parts): return True
    name = path.name.lower()
    return name in IGNORE_FILES or name in SECRET_NAMES or name.startswith(".env.") or path.suffix.lower() in SECRET_SUFFIXES

def build(source: Path, output: Path, prefix: str, force: bool = False) -> int:
    source = source.resolve(strict=True); output = output.resolve()
    if not source.is_dir(): raise ValueError("source must be a directory")
    manifest_check(source)
    if output == source or source in output.parents: raise ValueError("output ZIP must be outside the source directory")
    if output.exists() and not force: raise ValueError(f"output already exists; pass --force to replace: {output}")
    archive_prefix = PurePosixPath(prefix)
    if archive_prefix.is_absolute() or ".." in archive_prefix.parts: raise ValueError("archive prefix must be a safe relative path")
    output.parent.mkdir(parents=True, exist_ok=True)
    count = 0
    fd, temp_name = tempfile.mkstemp(prefix=output.name + ".", suffix=".tmp", dir=output.parent); os.close(fd)
    try:
        with zipfile.ZipFile(temp_name, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
            for path in sorted(source.rglob("*")):
                if path.is_symlink(): raise ValueError(f"symlinks are not allowed: {path}")
                relative = path.relative_to(source)
                if should_skip(relative) or not path.is_file(): continue
                zf.write(path, str(archive_prefix / PurePosixPath(relative.as_posix()))); count += 1
        with zipfile.ZipFile(temp_name, "r") as zf:
            bad = zf.testzip()
            if bad: raise ValueError(f"ZIP CRC verification failed: {bad}")
            expected = str(archive_prefix / "manifest.json")
            if expected not in zf.namelist(): raise ValueError(f"ZIP is missing {expected}")
        os.replace(temp_name, output)
    except Exception:
        try: os.unlink(temp_name)
        except FileNotFoundError: pass
        raise
    return count

def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--prefix", default=None)
    parser.add_argument("--force", action="store_true", help="replace an existing output ZIP")
    args = parser.parse_args()
    try: count = build(args.source, args.output, args.prefix or args.source.name, args.force)
    except (OSError, ValueError, json.JSONDecodeError, zipfile.BadZipFile) as exc: parser.exit(2, f"[ERROR] {exc}\n")
    print(f"[OK] Packaged {count} files: {args.output}")
    return 0

if __name__ == "__main__": raise SystemExit(main())
