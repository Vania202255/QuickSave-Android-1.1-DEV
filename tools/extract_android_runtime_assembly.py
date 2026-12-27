#!/usr/bin/env python3
"""Extract the Stardew Valley runtime DLL from split ZIP part_000.

The target entry is fully contained in part_000, so the other 17 parts and a
full 445 MB reassembly aren't needed. Source parts are read-only.
"""
from __future__ import annotations

import argparse
import hashlib
import os
import struct
import tempfile
import zlib
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
DEFAULT_PART = ROOT / "reference" / "android-runtime-package-parts" / "abc.smapi.gameloader.part_000"
ENTRY = "abc.smapi.gameloader/files/Stardew Assemblies/StardewValley.dll"
EXPECTED = (2_617_635, 9_285_120, 0x28900663)  # compressed size, size, CRC32
LOCAL_HEADER = 0x04034B50


class ArchiveEntryError(RuntimeError):
    pass


def extract_entry(part: Path, wanted: str) -> tuple[bytes, dict[str, int | str]]:
    """Read local ZIP headers and extract one stored/DEFLATE entry."""
    with part.open("rb") as stream:
        while True:
            offset = stream.tell()
            header = stream.read(30)
            if not header:
                break
            if len(header) != 30 or struct.unpack_from("<I", header)[0] != LOCAL_HEADER:
                raise ArchiveEntryError(f"unexpected/truncated ZIP local header at offset {offset}")

            flags, method = struct.unpack_from("<HH", header, 6)
            crc_expected, compressed_size, size = struct.unpack_from("<III", header, 14)
            name_len, extra_len = struct.unpack_from("<HH", header, 26)
            raw_name = stream.read(name_len)
            extra = stream.read(extra_len)
            if len(raw_name) != name_len or len(extra) != extra_len:
                raise ArchiveEntryError(f"truncated entry header at offset {offset}")
            name = raw_name.decode("utf-8").rstrip("\x00")

            if flags & 0x08:
                raise ArchiveEntryError(f"entry {name!r} uses an unsupported trailing data descriptor")
            if compressed_size == 0xFFFFFFFF or size == 0xFFFFFFFF:
                raise ArchiveEntryError(f"entry {name!r} uses ZIP64 sizes; refusing unsafe skip")

            if name != wanted:
                stream.seek(compressed_size, os.SEEK_CUR)
                continue

            compressed = stream.read(compressed_size)
            if len(compressed) != compressed_size:
                raise ArchiveEntryError(f"truncated compressed payload for {name!r}")
            if method == 0:
                payload = compressed
            elif method == 8:
                try:
                    payload = zlib.decompress(compressed, -zlib.MAX_WBITS)
                except zlib.error as exc:
                    raise ArchiveEntryError(f"DEFLATE failed for {name!r}: {exc}") from exc
            else:
                raise ArchiveEntryError(f"unsupported ZIP compression method {method} for {name!r}")

            crc_actual = zlib.crc32(payload) & 0xFFFFFFFF
            if len(payload) != size or crc_actual != crc_expected:
                raise ArchiveEntryError(
                    f"size/CRC mismatch for {name!r}: size {len(payload)}/{size}, "
                    f"CRC {crc_actual:08x}/{crc_expected:08x}"
                )
            return payload, {
                "entry": name,
                "offset": offset,
                "method": method,
                "compressed_size": compressed_size,
                "size": size,
                "crc32": crc_actual,
            }

    raise ArchiveEntryError(f"entry {wanted!r} wasn't found in {part}")


def self_test() -> None:
    expected = b"QuickSave ZIP extraction self-test\n" * 2048 + bytes(range(256))
    with tempfile.TemporaryDirectory(prefix="quicksave-zip-test-") as temp:
        archive = Path(temp) / "sample.zip"
        with zipfile.ZipFile(archive, "w", compression=zipfile.ZIP_DEFLATED) as zf:
            zf.writestr("sample/", b"")
            zf.writestr("sample/runtime.bin", expected)
        actual, meta = extract_entry(archive, "sample/runtime.bin")
        if actual != expected:
            raise SystemExit("FAIL: extracted bytes differ")
        print(f"PASS: local-header extraction, DEFLATE, size and CRC32 ({meta['size']} bytes)")


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--part", type=Path, default=DEFAULT_PART, help="path to part_000")
    parser.add_argument("--output", type=Path, default=Path.cwd() / "StardewValley.runtime.dll")
    parser.add_argument("--overwrite", action="store_true")
    parser.add_argument("--self-test", action="store_true")
    args = parser.parse_args()

    if args.self_test:
        self_test()
        return 0
    if not args.part.is_file():
        parser.error(f"runtime package part not found: {args.part}")

    source_path = args.part.resolve()
    output_path = args.output.resolve()
    if output_path == source_path or (
        output_path.parent == source_path.parent
        and output_path.name.startswith("abc.smapi.gameloader.part_")
    ):
        parser.error("output must not overwrite any source runtime package part")
    if args.output.exists() and not args.overwrite:
        parser.error(f"output exists (use --overwrite): {args.output}")

    payload, meta = extract_entry(args.part, ENTRY)
    if (meta["compressed_size"], meta["size"], meta["crc32"]) != EXPECTED:
        raise ArchiveEntryError("StardewValley.dll header differs from the inspected package part")

    args.output.parent.mkdir(parents=True, exist_ok=True)
    temp_path: Path | None = None
    try:
        with tempfile.NamedTemporaryFile(
            mode="wb",
            prefix=args.output.name + ".",
            suffix=".tmp",
            dir=args.output.parent,
            delete=False,
        ) as temp_file:
            temp_path = Path(temp_file.name)
            temp_file.write(payload)
            temp_file.flush()
            os.fsync(temp_file.fileno())
        if args.output.exists() and not args.overwrite:
            raise FileExistsError(args.output)
        os.replace(temp_path, args.output)
        temp_path = None
    finally:
        if temp_path is not None:
            try:
                temp_path.unlink()
            except OSError:
                pass

    print(f"Extracted: {meta['entry']}")
    print(f"Output: {args.output}")
    print(f"Size: {meta['size']} bytes; CRC32: {meta['crc32']:08x}")
    print(f"SHA256: {hashlib.sha256(payload).hexdigest()}")
    print("Source part and game saves were not modified.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
