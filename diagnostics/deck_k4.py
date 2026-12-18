"""Offline SC3 lighting experiment. Changes only a verified K3 in memory."""
import hashlib

from deck_k3 import LOG, LOG_END, address, prototype as build_k3
from deck_panel import RGB_MODE, emit_overlay
from deck_v22 import Code, DISPLAY, LIMIT, TTL, branch, gp, require, small_imm

K3_CODE = "7eae138657f65c4824a687700cd9d7270c6ca4cc844b7d693226bbf4dd5d1912"
PIXEL, RESUME = 0x2edd0, 0x2ee84
RENDER, OVERLAYS = 0x2ec7c, 0x2ee90
RECEIVE, STATUS = 0x11e86, 0x11e9e
FRAME, REQUEST = 0x200041c4, 0x20006ef4
COMPONENTS = (0x200047be, 0x200047bb, 0x200047bd)
FINAL_OVERLAY, FINAL_HOOK = 0x11efe, 0x2effe


def final_overlay(transfer, *, bottom_only=True):
    c = Code(FINAL_OVERLAY)
    emit_overlay(c, transfer, bottom_only=bottom_only)
    require(c.pc <= LIMIT, "overlay exceeds reserved area")
    return c.done()


def fragments():
    # Keep stock colors, brightness and the slot 0/6 swap. Share the three
    # previously unrolled copies of the same multiply and shift sequence.
    c = Code(PIXEL)
    c.labels["resume"] = RESUME
    c.add(address(2,FRAME),0x84a3)
    c.cond(0xc600,"lamp")
    c.cond(0x5a600600,"compute")
    c.add(0x8846)
    c.cond(0xd500,"compute")
    c.label("lamp")
    c.add(0x8c46,0x84a2)
    c.label("compute")
    c.add(0x460ccccc,0x50000ccd)
    for i,addr in enumerate(COMPONENTS):
        c.add(gp("lb",3,addr),0x421180b8,0x8823,0x4010940d,0xae50+i)
    c.cond(0xd500,"resume")

    # Retain boot effects and the stock indicator pass, including 48V.
    # A short mask update or an expired lease resumes the native renderer.
    c.label("guard")
    c.add(gp("lb",0,TTL))
    c.cond(0xc000,"builtin")
    c.add(gp("lb",0,DISPLAY))
    c.cond(0x5a088000,"builtin")
    c.jump(OVERLAYS)
    c.label("builtin")
    c.add(gp("lb",0,RGB_MODE))
    c.jump(RENDER+4)

    c.label("receive")
    c.cond(0x5a780300,"zones")
    c.jump(RECEIVE+4)
    c.label("zones")
    c.cond(0x5a782700,"reply")  # exactly 39 bytes
    c.cond(0x4c30c000,"reply",14)
    c.add(gp("lb",0,REQUEST+2))
    c.cond(0x5a088000,"reply")
    # Fixed destination, no addresses or counts supplied by the host. Cap
    # each component at normal native brightness. Keep r2/r4/r6 for status.
    c.add(address(1,REQUEST+3),address(3,FRAME),small_imm(5,36))
    c.label("byte")
    c.add(0xa608,0xe615)
    c.cond(0xe900,"safe")
    c.add(small_imm(0,20))
    c.label("safe")
    c.add(0xae18,0x8c21,0x8c61,0x8ea1)
    c.cond(0xcd00,"byte")
    c.add(0x44005080,gp("sh",0,DISPLAY))
    c.label("reply")
    c.jump(STATUS)
    require(c.pc <= RESUME, f"LED routine overflow: {c.pc:x}")
    return {
        PIXEL: c.done(),
        RECEIVE: branch(RECEIVE,c.labels["receive"]),
        RENDER: branch(RENDER,c.labels["guard"]),
    }


def prototype(source):
    base,sites = build_k3(source)
    require(hashlib.sha256(base).hexdigest()==K3_CODE, "unexpected K3 code")
    require(base[RECEIVE:RECEIVE+4].hex()=="5a78030c" and
            base[RENDER:RENDER+4]==gp("lb",0,RGB_MODE).to_bytes(4,"big"), "K3 hooks")
    for pc in range(0x11000,0xd2000,2):
        if base[pc] in (0x48,0x49):
            target = pc + 2*int.from_bytes(base[pc+1:pc+4],"big",signed=True)
            require(not PIXEL < target < RESUME, "interior LED jump")
    # These two pre-existing byte sequences in the data section are a table
    # entry and an unaligned field in an unrelated A5 5A template.
    refs = {p:base.find(p.to_bytes(4,"little")) for p in range(PIXEL+2,RESUME,2)}
    require({p:v for p,v in refs.items() if v!=-1}==
            {0x2ee00:0xd2a64,0x2ee6c:0xd5175}, "LED pointer drift")
    f3 = bytes.fromhex("44003346ac13")
    require(base[LOG:LOG_END].count(f3)==1 and base[0x1ec98:0x1ec9c].hex()=="4410334b",
            "K3 marker layout")
    extra = fragments()
    transfer = source[FINAL_HOOK:FINAL_HOOK+4]
    original = final_overlay(transfer, bottom_only=False)
    require(base[FINAL_HOOK:FINAL_HOOK+4] == branch(FINAL_HOOK,FINAL_OVERLAY) and
            base[FINAL_OVERLAY:LIMIT] == original + source[LIMIT-2:LIMIT], "K3 overlay layout")
    extra[FINAL_OVERLAY] = final_overlay(transfer)
    extra[0x1ec98] = bytes.fromhex("4410344b")
    extra[base.index(f3,LOG,LOG_END)] = bytes.fromhex("44003446")
    out = bytearray(base)
    for pos,code in extra.items():
        out[pos:pos+len(code)] = code
    require(out[:0x10000]==base[:0x10000] and len(out)==len(base), "image bounds")
    return bytes(out),{**sites, **extra}
