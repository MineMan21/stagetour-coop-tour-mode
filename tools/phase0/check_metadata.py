#!/usr/bin/env python3
"""Check whether global-metadata.dat looks like plain IL2CPP metadata.

Exit 0: magic OK and the string table reads as identifiers.
Exit 2: looks encrypted or obfuscated (Phase 0 says: stop and report).
Exit 3: magic OK, but the string-table heuristic couldn't run or was inconclusive.
"""
import struct
import sys

MAGIC = 0xFAB11BAF


def main(path: str) -> int:
    with open(path, "rb") as f:
        data = f.read()
    print(f"file: {path}")
    print(f"size: {len(data):,} bytes")
    if len(data) < 64:
        print("RESULT: file too small to be IL2CPP metadata")
        return 2
    magic, version = struct.unpack_from("<Ii", data, 0)
    print(f"magic: 0x{magic:08X} (expected 0x{MAGIC:08X})")
    print(f"version: {version}")
    if magic != MAGIC:
        print("RESULT: ENCRYPTED/OBFUSCATED (bad magic). Stop and report.")
        return 2
    if not 16 <= version <= 64:
        print("RESULT: ENCRYPTED/OBFUSCATED (implausible version). Stop and report.")
        return 2

    # Heuristic: in metadata v24..v31 the header starts with int32 pairs
    # (offset, size) after sanity+version;
    # the third pair (ints 6,7) is the identifier string table. Newer layouts differ.
    if not 24 <= version <= 31:
        print(f"note: string-table heuristic only knows v24-v31 layouts; skipped for v{version}")
        print("RESULT: MAGIC OK, heuristic skipped")
        return 3
    str_off, str_size = struct.unpack_from("<ii", data, 24)  # ints 6 and 7
    if not (0 < str_off < len(data) and 0 < str_size <= len(data) - str_off):
        print(f"string table offset/size out of range ({str_off}, {str_size})")
        print("RESULT: MAGIC OK, header looks odd (possible header obfuscation)")
        return 3
    sample = data[str_off:str_off + min(str_size, 65536)]
    words = [w for w in sample.split(b"\0") if w]
    ok = sum(1 for w in words if all(32 <= b < 127 for b in w))
    ratio = ok / max(1, len(words))
    preview = [w.decode("ascii", "replace") for w in words[:15]]
    print(f"string table: offset {str_off}, size {str_size:,}")
    print(f"printable strings in first 64 KiB: {ok}/{len(words)} ({ratio:.1%})")
    print(f"first strings: {preview}")
    if ratio >= 0.95:
        print("RESULT: PLAIN (not encrypted)")
        return 0
    print("RESULT: strings look scrambled. Likely encrypted string table. Stop and report.")
    return 2


if __name__ == "__main__":
    if len(sys.argv) != 2:
        sys.exit("usage: check_metadata.py <global-metadata.dat>")
    sys.exit(main(sys.argv[1]))
