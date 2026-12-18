"""SC3 K6. Route the native 9+9 LED banks, without changing audio or RGB colors."""
import hashlib
import struct

from deck_k3 import LOG, LOG_END, address
from deck_k4 import FRAME, OVERLAYS, RECEIVE, RENDER, REQUEST, RESUME, STATUS
from deck_k5 import LAMPS, prototype as build_k5
from deck_panel import RGB_MODE
from deck_v22 import Code, DISPLAY, TTL, branch, gp, require, small_imm

K5_CODE = "72b6bb5bf090235ebc1a7204f224dc0636e2000177a2a1f59524c83b9f2a46e0"
ROUTE, RX = 0x2e2d0, 0x2e3a0
SHARED = 0x2e4a4
HOOK, NEXT = 0x2e782, 0x2dafe
GUARD = 0x2ee1e


def router(host_level=None):
    # Only the normal display pass, after both native meters and before
    # transfer. The stock startup animation takes a separate path. No new RAM.
    c = Code(ROUTE)
    c.add(gp("lb",0,TTL))
    c.cond(0xc000,"native")
    c.add(gp("lb",0,DISPLAY),0x54000070)
    if host_level is None:
        c.cond(0xc000,"native")
    c.add(gp("lh",1,LAMPS),gp("lh",2,LAMPS+2))
    if host_level is not None:
        # A zero byte retains the original right bank. Values 1..10 are
        # validated on receipt and encode zero to nine lit segments.
        c.add(gp("lb",3,host_level))
        c.cond(0xc300,"layout")
        c.add(0x8e61,0x8441,0x40210c0c,0x8e41)  # r2 = (1 << (r3 - 1)) - 1
        c.label("layout")
        c.cond(0xc000,"copy")
    for mode,name in enumerate(("off","output","input","swap","left","right"),1):
        c.cond(0x5a000000 | (mode<<12),name)
    c.add(0xfe57)                           # 7: r1 |= r2, longer native bar
    c.label("input")
    c.add(0x8041)                           # both show input
    c.cond(0xd500,"copy")
    c.label("output")
    c.add(0x8022)
    c.cond(0xd500,"copy")
    c.label("swap")
    c.add(0x8001,0x8022,0x8040)
    c.cond(0xd500,"copy")
    c.label("right")
    c.add(0x8420)
    c.cond(0xd500,"copy")
    c.label("off")
    c.add(0x8420)
    c.label("left")
    c.add(0x8440)
    c.label("copy")
    # Replace exactly the two halfwords with a single aligned word store.
    c.add(0x40214008,0xfe8f,gp("sw",2,LAMPS))
    c.label("native")
    c.jump(NEXT)
    require(c.pc <= 0x2e366, "meter routine overflow")
    return c.done()


def receive():
    # Bits 4..6 of DISPLAY were unused. Update mode and lease in the
    # same store. Do not overload the three-byte native/control namespace.
    c = Code(RX)
    c.cond(0x5a780300,"extended")
    c.jump(RECEIVE+4)
    c.label("extended")
    c.cond(0x4c30c000,"reply",14)
    c.cond(0x5a780400,"rgb")
    c.add(gp("lb",0,REQUEST+2),0xe610)         # mute mask 0..15
    c.cond(0xe800,"reply")
    c.add(gp("lb",1,REQUEST+3),0xe628)         # meter mode 0..7
    c.cond(0xe800,"reply")
    c.add(0x944c,0xfe0f)                       # r0 |= mode << 4
    c.cond(0xd500,"lease")
    c.label("rgb")
    c.cond(0x5a782700,"reply")
    c.add(gp("lb",0,REQUEST+2),0x540000f8)
    c.cond(0x5a088000,"reply")                 # 0x80..87 + 36 components
    c.add(address(1,REQUEST+3),address(3,FRAME),small_imm(5,36))
    c.label("byte")
    c.add(0xa608,0xe615)
    c.cond(0xe900,"safe")
    c.add(small_imm(0,20))
    c.label("safe")
    c.add(0xae18,0x8c21,0x8c61,0x8ea1)
    c.cond(0xcd00,"byte")
    c.add(gp("lb",0,REQUEST+2),0x54000007,0x9404,0x58000080)
    c.label("lease")
    c.add(0x58005000,gp("sh",0,DISPLAY))
    c.label("reply")
    c.jump(STATUS)
    require(c.pc <= 0x2e436, "display request overflow")
    return c.done()


def guard(base):
    # Stock renderer gate ignores meter bits. Native indicators still run.
    require(base[GUARD+10:GUARD+14].hex()=="5a088004", "RGB gate drift")
    c = Code(GUARD)
    c.add(gp("lb",0,TTL))
    c.cond(0xc000,"builtin")
    c.add(gp("lb",0,DISPLAY),0x5400008f)
    c.cond(0x5a088000,"builtin")
    c.jump(OVERLAYS)
    c.label("builtin")
    c.add(gp("lb",0,RGB_MODE))
    c.jump(RENDER+4)
    require(c.pc <= RESUME, "guard overflow")
    return c.done()


def prototype(source):
    base,sites = build_k5(source)
    require(hashlib.sha256(base).hexdigest()==K5_CODE, "unexpected K5 image")
    require(base[HOOK:HOOK+4]==branch(HOOK,NEXT,True) and
            base[RECEIVE:RECEIVE+4]==branch(RECEIVE,0x2ee38), "K5 display sites")
    # The temporary MIC, LINE IN and smoothed audio paths have three
    # byte-identical input renderers. Reuse the audio path's branch table
    # and identical continuation instead of modifying the gain computations.
    extra = {}
    for site,table in ((0x2e2c6,ROUTE),(0x2e394,RX)):
        require(base[site:site+4]==(0x44f00000|table).to_bytes(4,"big"), "switch")
        shared = struct.unpack_from("<9I",base,SHARED)
        targets = struct.unpack_from("<9I",base,table)
        require(tuple(p-table for p in targets)==tuple(p-SHARED for p in shared) and
                base[table+36:table+146]==base[SHARED+36:0x2e536] and
                base[table+146:table+150]==branch(table+146,0x2e536), "renderer mismatch")
        for p in range(table,table+150,2):
            ptr = p.to_bytes(4,"little")
            require(ptr not in base[:table] and ptr not in base[table+36:], "external meter pointer")
        extra[site]=(0x44f00000|SHARED).to_bytes(4,"big")
    for pc in range(0x11000,0xd2000,2):
        if base[pc] in (0x48,0x49):
            target = pc+2*int.from_bytes(base[pc+1:pc+4],"big",signed=True)
            require(not (ROUTE<=target<ROUTE+150 or RX<=target<RX+150), "meter jump")
    f5 = bytes.fromhex("44003546ac13")
    require(base[LOG:LOG_END].count(f5)==1 and base[0x1ec98:0x1ec9c].hex()=="4410354b",
            "K5 markers")
    extra.update({0x1ec98: bytes.fromhex("4410364b"),
                  base.index(f5,LOG,LOG_END):bytes.fromhex("44003646"),
                  HOOK:branch(HOOK,ROUTE,True), ROUTE:router(), RX:receive(),
                  RECEIVE:branch(RECEIVE,RX), GUARD:guard(base)})
    out = bytearray(base)
    for pos,code in extra.items():
        out[pos:pos+len(code)] = code
    require(len(out)==len(base) and out[:0x10000]==base[:0x10000], "image bounds")
    return bytes(out),{**sites, **extra}
