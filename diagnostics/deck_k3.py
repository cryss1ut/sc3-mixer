"""Experimental SC3 fader isolation. In-memory NDS32 fragments, no USB or packager."""
import hashlib
import struct

from deck_panel import build_panel
from deck_v22 import Code, DISPLAY, EVENT, GP, TTL, branch, gp, require

PANEL_CODE = "6e5a9e11ff8f58c9596d59526e32f25fe6df277823a635879f96060c56dd5dbf"
LEVEL = 0x20007f48  # Original levels, always in USB order: OUT, MIC, HP, IN.
SEEN = EVENT + 3    # ADC events since scanner initialization
LOCK = DISPLAY + 3  # Cleared with the panel display lease
SHADOW = DISPLAY + 4  # Last unused serial word, zeroed by the stock BSS clear.
LOG, LOG_END = 0x1d178, 0x1d218
ADC, APPLY, FINISH = 0x1dcae, 0x1dcd2, 0x1dd84
REPORT = 0x1ecc6
EXPIRE, COMMAND = 0x11e82, 0x11ea2
FREEZE = 0x40


def address(reg, addr):
    return gp("sb", reg, addr) | 0x80000  # addi.gp


def fragments():
    # The original volume menu sets its state before LOG. Replace ONLY the
    # final debug string switch with a jump to its original epilogue.
    c = Code(LOG)
    c.add(0xd500 | ((LOG_END - LOG) // 2))
    c.label("motion")
    # r6 = channel in ADC event order, r7 = 0..31, r1 = slot, r2 = shadow.
    # No hardware writes or stock calls on the isolated path. A zero shadow
    # means coupled. Nonzero holds position+1, including the zero end stop.
    c.add(0x38310400, 0x84a1, 0x4052840c)     # r3=shadow[slot], r5=1<<slot
    c.add(gp("lb",4,SEEN), 0xff2f, gp("sb",4,SEEN))
    c.add(gp("lb",0,LOCK), 0xfe2e, 0xfe1f)    # (mask & bit) | shadow[slot]
    c.cond(0xc000,"coupled")
    c.add(address(0,LEVEL), 0x38000400, 0x8460)
    # Exact pickup: the matching event itself is silent. If disconnected
    # while far from the held level, do not jump on the next movement.
    c.cond(0x4c038000,"save",14)              # beq r0,r7
    c.add(0x9cf9)                             # r3 = r7 + 1
    c.label("save")
    c.add(0x38310408)                         # shadow[slot] = r3
    c.jump(FINISH)
    c.label("coupled")
    c.jump(APPLY)

    c.label("expire")
    # The panel code leaves the remaining lease in r0. Never drop a pending pickup.
    c.cond(0xc800,"scan")
    c.add(gp("sb",0,LOCK))
    c.label("scan")
    c.jump(0x269b4)

    c.label("command")
    # Only reached on length 3, marker K3 and value >=16. No gain writes.
    # Retain the explicit rejection of the raw phantom-power toggle.
    c.add(0x56500000 | FREEZE, 0xe6b0)        # (value XOR 0x40) < 16
    c.cond(0xe900,"mask")
    c.cond(0x5a007700,"reply")
    c.jump(COMMAND+4)
    c.label("mask")
    c.add(gp("lb",0,TTL))
    c.cond(0xc000,"reply")
    c.add(gp("lb",0,SEEN), 0xfe2e)
    c.cond(0x4c02c000,"reply",14)             # all requested slots initialized
    c.add(gp("sb",5,LOCK))
    c.label("reply")
    c.jump(0x11e9e)

    c.label("positions")
    c.add(0x44003346,0xac13)                  # F3 at 26..27, guard against truncated K3
    # Use the same hardware snapshot for the extension and the old FC body.
    c.add(0x9c75,0x8484)                      # r1=base+5, count=4
    c.label("slot")
    c.add(0xa618)                             # r0 = *shadow
    c.cond(0xc000,"actual")
    c.add(0x8e01)
    c.cond(0xd500,"copy")
    c.label("actual")
    c.add(0xa610)                             # r0 = *level
    c.label("copy")
    c.add(0xae08,0x8c21,0x8c41,0x8c61,0x8e81)
    c.cond(0xcc00,"slot")
    c.add(0x8006,0xfa26)
    c.jump(0x1ecba)
    require(c.pc <= LOG_END, f"menu log overflow: {c.pc:x}")

    # Replace the two ADC printf calls. Bound both indices before any access.
    a = Code(ADC)
    a.labels["reject"] = FINISH
    a.add(0x8ec1,0xe6c4)
    a.cond(0xe800,"reject")
    a.add(0x5cf38020)
    a.cond(0xe800,"reject")
    # Two-bit table 0x78: ADC codes 91,92,93,94 -> USB slots 0,2,3,1.
    a.add(0x44100078,0x9431,0x4010800d,0x54108003,address(2,SHADOW))
    a.jump(c.labels["motion"])
    require(a.pc <= APPLY, "ADC log overflow")

    # Panel status leaves r2 pointing at byte 16, local report has no HID ID.
    f = Code(REPORT)
    f.add(0x3c0c0000 | (((LEVEL-GP)//4) & 0x1ffff),0xa811)  # aligned lw.gp, sw +20
    f.add(gp("lb",0,SEEN),0x10010008,gp("lb",0,LOCK),0x10010009)
    f.add(address(3,SHADOW),0x8c44)
    f.jump(c.labels["positions"])
    require(f.pc == 0x1ece6, "FC tail size")
    return {
        LOG: c.done(), ADC: a.done(), REPORT: f.done(),
        EXPIRE: branch(EXPIRE,c.labels["expire"]),
        COMMAND: branch(COMMAND,c.labels["command"]),
        0x1ec98: bytes.fromhex("4410334b"),    # K3 request and response marker
    }


def prototype(source):
    base,panel_sites = build_panel(source)
    require(hashlib.sha256(base).hexdigest() == PANEL_CODE, "unrecognized panel code")
    require(struct.unpack_from("<4I",base,0x1dce0) ==
            (0x1dd26,0x1dd46,0x1dd60,0x1dcf0), "ADC handlers")
    require(base[0x2d16e:0x2d180].hex() == "3e2f67e0800284203e389fe09a9a49052028",
            "cold start must zero the serial word")
    require(base[0x1d170:0x1d178].hex() == "c60484003c0fd80b" and
            base[LOG_END:LOG_END+8].hex() == "ec083a6f9884dd9e", "volume menu return")
    # Check the only little-endian interior pointers are in the removed
    # switch table. This cannot exclude computed or indirect accesses.
    for target in range(LOG+2,LOG_END,2):
        ptr = target.to_bytes(4,"little")
        require(ptr not in base[:0x1d188] and ptr not in base[0x1d1b8:], "external menu pointer")
    # The panel code removed the only observed user of this serial-port word. Guard
    # against other direct GP references of each supported width/register.
    for endian in ("little","big"):
        require(SHADOW.to_bytes(4,endian) not in base, "serial word pointer")
    refs = {op for i in range(4) for op in (
        gp("lb",0,SHADOW+i),gp("sb",0,SHADOW+i),address(0,SHADOW+i))}
    for i in (0,2):
        refs.update((gp("lh",0,SHADOW+i),gp("sh",0,SHADOW+i)))
    refs.update((gp("sw",0,SHADOW),gp("sw",0,SHADOW)^0x20000))
    for pc in range(0x11000,0xd2000,2):
        if base[pc] in (0x2e,0x3c,0x3e):
            require(int.from_bytes(base[pc:pc+4],"big") & 0xfe0fffff not in refs,
                    "serial word still in use")
        if base[pc] in (0x48,0x49):
            target = pc + 2*int.from_bytes(base[pc+1:pc+4],"big",signed=True)
            require(not (LOG < target < LOG_END or ADC < target < APPLY or
                         REPORT < target < 0x1ece6), "interior jump")
    sites = fragments()
    out = bytearray(base)
    for pos,code in sites.items():
        out[pos:pos+len(code)] = code
    require(out[:0x10000] == base[:0x10000] and len(out) == len(base), "image bounds")
    return bytes(out),{**panel_sites, **sites}
