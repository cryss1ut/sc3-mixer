"""Reproduce the offline comparison hashes using the existing V22 tools.

Run from the project root. Only pre-verified local images are accepted.
No USB access. This script stores no firmware or vendor labels.
"""
import hashlib
import re
import sys
from pathlib import Path

root = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(root / ".build/v22/tools"))
from decrypt import container, image

images = {
    "Original/HJ_SK_E08_20230421_V22_0x0209_189.MVA":
        "01a282431c3d82ffd64aa7095f8e151893f459094e2c5ee08010dba430cffcdd",
    "Faders/SC3_V22_FADERS.MVA":
        "cf804b35bef85ffdc2e3368ed3712e854abc617b386fbc0e9afffbf8b61bc5b1",
}

for relative, expected in images.items():
    path = root / "dist/SC3-V22" / relative
    if hashlib.sha256(path.read_bytes()).hexdigest() != expected:
        sys.exit(f"Unexpected image: {path.name}")
    mva = container.load(path)
    if not mva.crc_ok:
        sys.exit(f"Bad CRC: {path.name}")
    table, _ = image.resolve_table(mva, force=relative.startswith("Faders/"))
    data, _ = image.decrypt_code(mva.record(container.TYPE_CODE).payload, table)
    # docs/acp-protocol.md, "The effect table". Strip trailing padding.
    labels = [data[i:i+25].rstrip(b" \x00") for i in range(0xD4508, 0xD4A4E, 25)]
    if len(labels) != 54 or not all(re.fullmatch(rb"[1-4]:[ -~]+", name) for name in labels):
        sys.exit("Unexpected effect table format.")
    print(path.name)
    print("Labels:", hashlib.sha256(b"\n".join(labels)).hexdigest().upper())
    for offset, size in ((0xDABAC, 250), (0xDA7CC, 273)):
        configuration = data[offset:offset+size]
        if not configuration.startswith(b"\x09\x02" + size.to_bytes(2, "little") + b"\x05"):
            sys.exit("Unexpected configuration header.")
        print(f"USB configuration ({size} bytes):", hashlib.sha256(configuration).hexdigest().upper())
