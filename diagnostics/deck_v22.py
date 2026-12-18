"""SC3 V22 deck prototype. Offline only. Does not open USB or run an updater."""
from __future__ import annotations

import hashlib
from pathlib import Path
import struct
import sys

ROOT = Path(__file__).resolve().parents[1]
TOOLS = ROOT / ".build/v22/tools"
BASE = ROOT / "dist/SC3-V22/Faders/SC3_V22_FADERS.MVA"
GP = 0x2000DFD8
# Reserved only in this experimental build. These words belong to the same
# software serial routine as the code block below. Indirect references remain
# a hardware validation item. No absolute host-controlled memory addresses.
EVENT = 0x20004834                   # low byte key, high byte event sequence
DISPLAY = 0x20004838                 # low byte mask, high byte remaining polls
TTL = DISPLAY + 1
START = 0x11E66
LIMIT = 0x11F24
WHITE = 0x2E9BC
# Key scan IDs, based on the V22 message lookup and sample indices.
CUSTOM = (19, 18, 13, 12)
BOTTOM = (17, 22, 15, 14)
RGB = (21, 18, 15, 12)


def require(ok, why):
    if not ok:
        raise ValueError(why)


def verified_source():
    require(hashlib.sha256(BASE.read_bytes()).hexdigest() ==
            "cf804b35bef85ffdc2e3368ed3712e854abc617b386fbc0e9afffbf8b61bc5b1", "Unexpected MVA")
    sys.path.insert(0, str(TOOLS))
    from decrypt import container, image
    mva = container.load(BASE)
    require(mva.crc_ok, "Bad container CRC")
    table, _ = image.resolve_table(mva, force=True)
    record = mva.record(container.TYPE_CODE)
    data, stats = image.decrypt_code(record.payload, table)
    require(not stats["unsolved"] and hashlib.sha256(data).hexdigest() ==
            "45b4a94fcc0207734b7656812dd4496f4a4aa5cb45b052db6148eeb3b614433e", "Unexpected V22 code")
    return mva, record, table, data


def inspect(data):
    require(data[START-2:START] == bytes.fromhex("dd9e"), "fallthrough at serial routine")
    require(hashlib.sha256(data[START:LIMIT]).hexdigest() ==
            "2f777341f03f326dd581183d6f7c68ba92f1e978fdf4963be11c2e9f694e4acc", "occupied routine")
    require(data[WHITE:WHITE+8] == bytes.fromhex("3e1f61ec44200032"), "RGB helper")
    # Cross-check message lookup: five halfwords per key, release at index 1.
    for key, message in zip(CUSTOM + BOTTOM, (0x57,0x58,0x86,0x87,0x73,0x71,0x70,0x72)):
        release = struct.unpack_from("<H",data,0xD8D18 + 10*key + 2)[0]
        require(release == 0x7F00 + message, f"key table {key}")
    for i, dest in enumerate((21,15,18,12)):
        pc = 0x2EEBA + 12*i
        op = int.from_bytes(data[pc+6:pc+8],"big")
        require(op == small_imm(0,dest), f"white offset {dest}")
        require(data[pc+8:pc+12] == branch(pc+8, WHITE, True), "white call")
    for pc in range(0x11000,0xd2000,2):
        if data[pc] in (0x48,0x49):
            target = pc + 2*int.from_bytes(data[pc+1:pc+4],"big",signed=True)
            require(not START <= target < LIMIT, "serial routine directly referenced")
    for arg in (START, EVENT, DISPLAY, DISPLAY+4):
        for endian in ("little","big"):
            require(arg.to_bytes(4,endian) not in data, f"literal pointer {arg:x}")


def small_imm(reg, value):
    require(0 <= reg < 8 and 0 <= value < 48, "compact constant")
    return (0x8400 + value if value < 16 else 0xfa00 + value-16) + (reg << 5)


def branch(pc, target, link=False):
    require((pc | target) % 2 == 0 and abs(target-pc)<0x1000000, "jump range")
    return bytes([0x49 if link else 0x48]) + ((target-pc)//2).to_bytes(3,"big",signed=True)


def gp(op, reg, address):
    unit, base, bits = {
        "lb":(1,0x2e000000,19), "sb":(1,0x3e000000,19),
        "lh":(2,0x3c000000,18), "sh":(2,0x3c080000,18),
        "sw":(4,0x3c0e0000,17)
    }[op]
    value = (address-GP)//unit
    require(address%unit==0 and -(1<<(bits-1)) <= value < (1<<(bits-1)), "gp offset")
    return base | reg<<20 | (value & ((1<<bits)-1))


class Code:
    """Small set of fixed-width encodings for one build of the NDS32 application."""
    def __init__(self, base):
        self.base, self.data, self.labels, self.refs = base, bytearray(), {}, []

    def add(self,*values):
        for v in values:
            self.data.extend(v if isinstance(v,bytes) else v.to_bytes(2 if v<=65535 else 4,"big"))

    @property
    def pc(self):
        return self.base + len(self.data)

    def label(self,name):
        self.labels[name] = self.pc

    def cond(self, insn, label, bits=8):
        self.refs.append((self.pc, insn, label, bits))
        self.add(insn)

    def jump(self, address, link=False):
        self.add(branch(self.pc,address,link))

    def done(self):
        for pc,insn,label,bits in self.refs:
            delta = (self.labels[label]-pc)//2
            require(-(1<<(bits-1)) <= delta < (1<<(bits-1)), label)
            off, length = pc-self.base, (2 if insn<=65535 else 4)
            self.data[off:off+length] = (insn | (delta & ((1<<bits)-1))).to_bytes(length,"big")
        return bytes(self.data)


def emit_poll(c):
    c.add(0xdd9e)                                  # old serial entry: return
    c.label("initialize")
    c.add(gp("sw",0,0x2000481c), gp("sw",0,EVENT), gp("sw",0,DISPLAY), 0xdd9e)
    c.label("tick")
    c.add(gp("lb",0,TTL))
    c.cond(0xc000,"scan")
    c.add(0x8e01, gp("sb",0,TTL))                  # subi45 r0,1
    c.label("scan")
    c.jump(0x269b4)                                # tail call to original debouncer


def emit_key(c):
    c.label("key")
    c.cond(0x5a780100,"held")                      # only type 1 is a new debounced press
    c.add(gp("lb",0,EVENT+1),0x8c01,0x40002008,0xfe07 | (6<<3),gp("sh",0,EVENT))
    # Keep one ownership decision through the whole hold, including a USB outage.
    c.add(gp("lb",0,TTL),gp("sb",0,EVENT+2))
    c.label("held")
    c.add(gp("lb",0,EVENT+2))
    c.cond(0xc000,"pass")
    c.add(0x50037ff4,0x5400001e)                   # (r6-12)&30, scanner IDs 11..22
    c.cond(0xc000,"consume")
    c.cond(0x5a080600,"pass")                     # only 12/13 and 18/19 are custom
    c.label("consume")
    c.jump(0x27d64)                                # still service the faders
    c.label("pass")
    c.jump(0x27d3c)                                # replaced call was a bare ret
