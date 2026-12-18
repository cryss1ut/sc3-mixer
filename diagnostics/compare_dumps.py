"""Compare two local raw SPI reads against the verified SC3 V22 archive. No USB I/O."""
import argparse
from hashlib import sha256
from pathlib import Path
from struct import unpack_from


ORIGINAL = (Path(__file__).resolve().parents[1] / "dist/SC3-V22/Original"
            / "HJ_SK_E08_20230421_V22_0x0209_189.MVA")


def regions():
    mva = ORIGINAL.read_bytes()
    if sha256(mva).hexdigest() != "01a282431c3d82ffd64aa7095f8e151893f459094e2c5ee08010dba430cffcdd":
        raise ValueError("Unexpected reference MVA. Stopped.")
    # V22 Code and Const records begin with a four-byte flash address.
    offset = 5
    for _ in range(mva[4]):
        kind, length = unpack_from("<BI", mva, offset)
        offset += 5
        if kind in (2, 4):
            base, = unpack_from("<I", mva, offset)
            data = mva[offset + 4:offset + length]
            if kind == 2:
                yield "Boot region (first 64 KiB)", base, data[:0x10000]
                yield "Application", base + 0x10000, data[0x10000:]
            else:
                yield "Const", base, data
        offset += length


def compare(first, second, capacity):
    if len(first) != capacity or len(second) != capacity or capacity < 0x200000:
        raise ValueError("Check both lengths against the actual chip capacity in bytes.")
    if first != second:
        raise ValueError("Reads differ. Do not rely on these files for recovery.")
    if first.count(255) == capacity or first.count(0) == capacity:
        raise ValueError("Blank read. Check the connection.")
    return [(label, first[base:base+len(ref)] == ref) for label, base, ref in regions()]


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("first", type=Path)
    p.add_argument("second", type=Path)
    p.add_argument("--bytes", required=True, type=int, help="Capacity from the chip specification, in bytes")
    args = p.parse_args()
    try:
        if args.first.samefile(args.second):
            raise ValueError("Provide two independent reads, not the same file twice.")
        if not all(f.is_file() and f.stat().st_size == args.bytes for f in (args.first, args.second)):
            raise ValueError("Both files must be full-length raw reads.")
        first = args.first.read_bytes()
        checks = compare(first, args.second.read_bytes(), args.bytes)
    except (OSError, ValueError) as exc:
        p.error(str(exc))
    print("Identical files, SHA256 =", sha256(first).hexdigest())
    for label, ok in checks:
        print(label, "matches V22" if ok else "DIFFERS from V22")
    print("Only the archived regions were compared. No compatibility or recovery guarantee.")
    return 0 if all(ok for _, ok in checks) else 1


if __name__ == "__main__":
    raise SystemExit(main())
