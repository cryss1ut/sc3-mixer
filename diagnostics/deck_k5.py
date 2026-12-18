"""K5 adds read-only meter feedback to the verified K4.1 status reply."""
import hashlib

from deck_k3 import LOG, LOG_END
from deck_k4 import prototype as build_k4
from deck_v22 import Code, GP, branch, require

K41_CODE = "4a5464b8f4b8c313d24e16812c620784ac50dddafc270d6df14e2bbdd00ab1d6"
# The native display writer at 2dd86 sends the first 16 bytes of this
# buffer. Its first two little-endian halfwords drive the two 9-LED banks.
LAMPS = 0x200134f8
RETURN = 0x1d206
FC_EXIT = 0x1ecba


def meter_reply():
    # At the end of the fader copy, r6 = reply, r2 = reply+24.
    # Take one aligned snapshot without touching the renderer or ADC.
    c = Code(RETURN)
    require(LAMPS % 4 == 0 and 0 <= LAMPS-GP < 0x40000, "meter address")
    c.add(0x3c0c0000 | ((LAMPS-GP)//4), 0xa837)  # lw.gp r0,lamps / sw r0,[r6+28]
    c.add(0x8006,0xfa26,0xac54)                 # original args + 16 00 at 32..33
    c.jump(FC_EXIT)
    require(c.pc <= LOG_END, "status reply overflow")
    return c.done()


def prototype(source):
    base,sites = build_k4(source)
    require(hashlib.sha256(base).hexdigest()==K41_CODE, "unexpected K4.1 image")
    require(base[RETURN:RETURN+8] == bytes.fromhex("8006fa26")+branch(RETURN+4,FC_EXIT)
            and base[RETURN+8:LOG_END] == source[RETURN+8:LOG_END], "status tail layout")
    f4 = bytes.fromhex("44003446ac13")
    require(base[LOG:RETURN].count(f4)==1 and base[0x1ec98:0x1ec9c].hex()=="4410344b",
            "K4 marker layout")
    extra = {0x1ec98: bytes.fromhex("4410354b"),
             base.index(f4,LOG,RETURN): bytes.fromhex("44003546"),
             RETURN: meter_reply()}
    out = bytearray(base)
    for pos,code in extra.items():
        out[pos:pos+len(code)] = code
    require(len(out)==len(base) and out[:0x10000]==base[:0x10000], "image bounds")
    return bytes(out),{**sites, **extra}
