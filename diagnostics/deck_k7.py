"""SC3 K7. Optional host peak on the right, before K6 layout selection."""
import hashlib

from deck_k3 import LOG, LOG_END, address
from deck_k4 import FRAME, RECEIVE, REQUEST, RESUME, STATUS
from deck_k6 import ROUTE, RX, prototype as build_k6, router
from deck_v22 import Code, DISPLAY, EVENT, TTL, branch, gp, require, small_imm

K6_CODE = "713a219c3238ac76444076deb7367c7c9c65d1f178cde1c7474f8d8b03a62f6b"
HOST = EVENT+2  # private byte previously used for press ownership
KEY, HELD, SHORT = 0x11ec6, 0x11ee0, 0x11ece
PRESS, REPORT = 0x2ee3c, 0x1ec9e
CHECK_KEY, PASS = 0x11ee8, 0x11efa


def key_and_feedback():
    # Keep one ownership decision through the full key press. The scanner
    # supplies codes 11..22, so bit 7 of the latched key can hold the flag.
    # Publish key + sequence in the same aligned store as before. No shared
    # read-modify-write with the host display handler.
    a = Code(KEY)
    a.labels["held"] = HELD
    a.cond(0x5a780100,"held")
    a.jump(PRESS)
    require(a.pc==SHORT, "key stub")
    # Old three-byte LED command explicitly returns to hardware meters.
    a.add(0x8420,gp("sb",1,HOST),0x58005000)
    a.jump(0x11e9a)
    require(a.pc<=HELD,"short LED command overflow")
    b = Code(HELD)
    b.add(gp("lb",0,EVENT),0x9207)
    b.labels["pass"] = PASS
    b.cond(0xc000,"pass")
    require(b.pc==CHECK_KEY,"hold stub")

    c = Code(PRESS)
    c.add(gp("lb",0,TTL))
    c.cond(0xc000,"local")
    for active in (True,False):
        if not active:
            c.label("local")
        c.add(gp("lb",0,EVENT+1),0x8c01,0x40002008,0xfe37)
        if active:
            c.add(0x58000080)
        c.add(gp("sh",0,EVENT))
        c.jump(CHECK_KEY if active else PASS)
    reply = c.pc
    c.add(gp("lh",0,EVENT),0x66000080,0xac36)  # hide the internal owner bit
    c.add(gp("lb",0,HOST),0x10030022)           # feedback byte at offset 34
    c.jump(REPORT+6)
    require(c.pc<=RESUME, f"key/feedback overflow {c.pc:x}")
    return {KEY:a.done(),HELD:b.done(),PRESS:c.done(),
            REPORT:branch(REPORT,reply),0x11e96:branch(0x11e96,SHORT)}


def receive():
    # K6 low three layout bits plus 0 for native or (LED count+1) << 3.
    # Same lengths, fixed payloads, and full marker check for K7 only.
    c = Code(RX)
    c.cond(0x5a780300,"extended")
    c.jump(RECEIVE+4)
    c.label("extended")
    c.cond(0x4c30c000,"reply",14)
    c.cond(0x5a780400,"rgb")
    c.add(gp("lb",0,REQUEST+2),0xe610)
    c.cond(0xe800,"reply")
    c.add(gp("lb",1,REQUEST+3),0x5cf08058)
    c.cond(0xe800,"reply")
    c.cond(0xd500,"lease")
    c.label("rgb")
    c.cond(0x5a782700,"reply")
    c.add(gp("lb",0,REQUEST+2),0x56000080,0x5cf00058)
    c.cond(0xe800,"reply")
    # Keep the validated value in r5, use r15 only for the brightness test.
    c.add(0x80a0,address(1,REQUEST+3),address(3,FRAME))
    c.label("byte")
    c.add(0xa608,0xe615)
    c.cond(0xe900,"safe")
    c.add(small_imm(0,20))
    c.label("safe")
    c.add(0xae18,0x8c21,0x8c61,address(0,FRAME+36))
    c.cond(0x4c304000,"byte",14)
    c.add(0x8025,0x44000080)
    c.label("lease")
    c.add(0x8061,0x9263,gp("sb",3,HOST))
    c.add(0x54108007,0x944c,0xfe0f,0x58005000,gp("sh",0,DISPLAY))
    c.label("reply")
    c.jump(STATUS)
    require(c.pc<=0x2e436,f"receive overflow {c.pc:x}")
    return c.done()


def prototype(source):
    base,sites = build_k6(source)
    require(hashlib.sha256(base).hexdigest()==K6_CODE, "unexpected K6 code")
    require(base[REPORT:REPORT+6]==gp("lh",0,EVENT).to_bytes(4,"big")+bytes.fromhex("ac36")
            and base[0x11e96:0x11e9a].hex()=="58005000"
            and base[CHECK_KEY:CHECK_KEY+4].hex()=="50037ff4" and
            base[PASS:PASS+4]==branch(PASS,0x27d3c), "key or lease layout")
    # Only use the unused former K4 receiver tail after the K6 gate.
    for pc in range(0x11000,0xd2000,2):
        if base[pc] in (0x48,0x49):
            target = pc+2*int.from_bytes(base[pc+1:pc+4],"big",signed=True)
            require(not (PRESS<=target<RESUME or KEY<target<CHECK_KEY), "interior jump")
        if base[pc] in (0x2e,0x3e) and int.from_bytes(base[pc:pc+4],"big") & 0xfe0fffff in (
                gp("lb",0,HOST),gp("sb",0,HOST)):
            require(pc in (0x11ede,0x11ee2), "unexpected ownership byte user")
    f6 = bytes.fromhex("44003646ac13")
    require(base[LOG:LOG_END].count(f6)==1 and base[0x1ec98:0x1ec9c].hex()=="4410364b",
            "K6 markers")
    extra = {**key_and_feedback(),ROUTE:router(HOST),RX:receive(),
             0x1ec98:bytes.fromhex("4410374b"),
             base.index(f6,LOG,LOG_END):bytes.fromhex("44003746")}
    out = bytearray(base)
    for pos,code in extra.items():
        out[pos:pos+len(code)] = code
    require(len(out)==len(base) and out[:0x10000]==base[:0x10000], "image bounds")
    return bytes(out),{**sites, **extra}
