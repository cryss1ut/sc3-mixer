"""Reproduce the patcher's embedded delta from local images. No USB or downloads."""
from hashlib import sha256
from pathlib import Path
import sys

ROOT = Path(__file__).resolve().parents[1]
IMAGES = ROOT / "dist" / "SC3-V22"
RESOURCE = ROOT / "patcher" / "K7.delta"


def verified(path: Path, expected: str) -> bytes:
    data = path.read_bytes()
    if len(data) != 1726821 or sha256(data).hexdigest() != expected:
        raise ValueError(f"Unexpected image: {path.name}")
    return data


def export() -> bytes:
    stock = verified(IMAGES / "Original" / "HJ_SK_E08_20230421_V22_0x0209_189.MVA",
                     "01a282431c3d82ffd64aa7095f8e151893f459094e2c5ee08010dba430cffcdd")
    k7 = verified(IMAGES / "K7" / "SC3_V22_DECK_K7.MVA",
                  "0647745750ba4eff496cee3cf8c2b4a35af5bdf2240e5790d2d613e68338842f")
    lines = []
    pos = 0
    while pos < len(stock):
        if stock[pos] == k7[pos]:
            pos += 1
            continue
        start = pos
        delta = bytearray()
        while pos < len(stock) and stock[pos] != k7[pos]:
            delta.append(stock[pos] ^ k7[pos])
            pos += 1
        lines.append(f"{start} {delta.hex()}\n")
    return "".join(lines).encode("ascii")


if __name__ == "__main__":
    if sys.argv[1:] not in ([], ["--create"]):
        sys.exit("Usage: export_k7_delta.py [--create]")
    expected = export()
    if sys.argv[1:] == ["--create"] and not RESOURCE.exists():
        with RESOURCE.open("xb") as target:
            target.write(expected)
    if RESOURCE.read_bytes() != expected:
        sys.exit("Embedded delta does not match the two verified inputs")
    print(f"Verified K7.delta ({len(expected.splitlines())} blocks, {len(expected)} bytes)")
