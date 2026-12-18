"""Panel and lighting routines used by K3 on the verified FADERS base. No device I/O."""
import hashlib
import struct
from deck_v22 import (Code, START, LIMIT, DISPLAY, EVENT, TTL, WHITE, branch,
                      emit_key, emit_poll, gp, inspect, require, small_imm)

AUX = 0x11e28
PENDING = DISPLAY + 2
MODE, NOTE, RGB_MODE, POWER = 0x2000612c, 0x20006135, 0x2000616c, 0x20007f44
FX = (0x75, 0x76, 0x78, 0x79, 0x7b, 0x7a)
POWER_TAG = 0xd548


def emit_overlay(c, transfer, *, bottom_only=False):
    c.label("overlay")
    c.add(gp("lb",0,TTL))
    c.cond(0xc000,"send")
    c.add(gp("lb",4,DISPLAY),small_imm(5,21))
    # WHITE touches only r0..r3. Each subsequent lamp is 3 bytes earlier.
    c.label("lamp")
    c.add(0x9624)
    c.cond(0xc000,"skip")
    c.add(0x8005)
    c.jump(WHITE,True)
    c.label("skip")
    c.add(0x9281,0x8ea3)
    if bottom_only:
        # Stop after offsets 21, 18, 15, 12, regardless of high status bits.
        # K4 uses bit 7 for zone mode. Iterating to bit 7 whitens CUSTOM B.
        c.cond(0x5a580900,"lamp")              # bnec r5,9,lamp
    else:
        c.cond(0xcc00,"lamp")                  # original K3 layout
    c.label("send")
    c.add(transfer)
    c.jump(0x2f002)


def validate(data):
    inspect(data)
    require(data[AUX-2:AUX] == b"\xdd\x9e" and hashlib.sha256(data[AUX:LIMIT]).hexdigest()
            == "337e5e2640c921f550a5bd7e3f503029ac3cfed84313c1c5fd6e62cb3040d126", "serial delay")
    # The only direct callers of the serial delay were in the removed serial TX.
    calls = []
    for pc in range(0x11000,0xd2000,2):
        if data[pc] in (0x48,0x49):
            target = pc + 2*int.from_bytes(data[pc+1:pc+4],"big",signed=True)
            if AUX <= target < START:
                calls.append((pc,target))
            require(not 0x27d46 <= target < 0x27d64, "scanner log targeted")
    require(calls == [(n,AUX) for n in (0x11e8a,0x11ec2,0x11efa,0x11f10)], "serial calls")
    for endian in ("little","big"):
        require(AUX.to_bytes(4,endian) not in data, "serial delay pointer")
    for key,short,hold in [(16,0x75,0x76),(11,0x78,0x79),(20,0x7b,0x7a),(21,0x77,None)]:
        pair = struct.unpack_from("<HH",data,0xd8d18+10*key+2)
        require(pair == (0x7f00+short,0 if hold is None else 0x7f00+hold), "native key")
    require(data[0x1dde0:0x1dde4].hex()=="44107f61" and
            data[0x27d84:0x27d88]==branch(0x27d84,0x27cc8,True) and
            data[0x27cf0:0x27d0a].hex()=="8e01844542008873461000d858108d18380081013c0bb60ddd9e",
            "message dispatch layout")


def build_panel(data):
    validate(data)
    a = Code(AUX)
    a.add(0xdd9e)                              # original serial delay entry
    a.label("dispatch")
    # Two private messages, not the physical 0x7f77 toggle. Compare at the
    # consumer, after the queue, not just at the time of the host request.
    a.add(0x56107fcc,0xe622)                  # r1 = message XOR 7fcc; unsigned < 2
    a.cond(0xe800,"stock")
    a.add(gp("lb",2,TTL))
    a.cond(0xc200,"reject")
    a.add(gp("lb",2,POWER))
    a.cond(0x4c114000,"reject",14)            # bne r1,r2
    a.jump(0x1e4ec)                           # matched 0 for ON, 1 for OFF
    a.label("reject")
    a.jump(0x1e5b0)                           # original epilogue
    a.label("stock")
    a.add(data[0x1dde0:0x1dde4])
    a.add(0xdd9e)                             # return to 1dde4, caller saved lp
    a.label("status")
    a.add(0xaf10)                             # sb r4,[r2] (MODE read by fc)
    for n,addr in enumerate((NOTE,RGB_MODE,POWER),1):
        a.add(gp("lb",0,addr),0xae10+n)       # sb r0,[r2+n]
    a.jump(0x1ecc6)
    require(a.pc == START, f"aux length {a.pc:x}")

    c = Code(START)
    emit_poll(c)
    c.label("receive")
    # r3 = request prefix, r1 = the panel command marker. A mask renews the lease. A native
    # command never renews it. Never accept a raw 0x77 phantom toggle.
    c.cond(0x5a780300,"reply")
    c.add(gp("lb",0,0x20006ef6))
    c.cond(0x4c30c000,"power",14)             # bne r3,r1
    c.add(0xe610)
    c.cond(0xe800,"effect")
    c.add(0x58005000,gp("sh",0,DISPLAY))
    c.label("reply")
    c.jump(a.labels["status"])
    c.label("effect")
    c.cond(0x5a007700,"reply")                # beqc r0,0x77
    c.add(0x50107f8b,0xe627)                  # unsigned (r0-0x75) < 7
    c.cond(0xe800,"reply")
    c.label("store")
    c.add(gp("sb",0,PENDING))
    c.cond(0xd500,"reply")
    c.label("power")
    c.add(0x44100000|POWER_TAG)
    c.cond(0x4c30c000,"reply",14)
    c.add(0x561000cc,0xe622)
    c.cond(0xe900,"store")                    # bnezs8 (r15)
    c.cond(0xd500,"reply")
    emit_key(c)
    emit_overlay(c, data[0x2effe:0x2f002])
    require(c.pc <= LIMIT, f"serial length {c.pc:x}")

    fc = Code(0x1ec8a)
    # One aligned word at 20004014 for A5 5A FC 05. Keep all four faders,
    # the terminator and original send function.
    fc.add(0x46005fc5,0x58000aa5,0xa830,0x841f,0xae34)
    fc.add(0x4410324b,0xac75,gp("lh",0,EVENT),0xac36,gp("lh",0,DISPLAY),0xac37)
    fc.add(0x8046,0x8c50,gp("lh",3,0x20006ef4),gp("lb",4,MODE))
    fc.jump(c.labels["receive"])
    require(fc.pc == 0x1ecba and data[0x1ece2:0x1ece6].hex()=="d5ebfe0c","FC length")

    k = Code(0x27d3c)
    # Reuse the stock scanner's equivalent key-table helper (same inputs
    # as at 0x2765a). Omit only the AdcKeyMsg debug printf.
    k.add(0x8007,0x8026)
    k.jump(0x27cf0,True)
    k.add(0xd510)
    k.label("take")
    # One poll only. A real panel/fader event always wins. No deferred
    # execution for a command that collided with physical activity.
    k.add(gp("lh",0,0x20004bf2),gp("lb",1,PENDING))
    k.cond(0xc100,"return")
    k.add(0x8440,gp("sb",2,PENDING))
    k.cond(0xc800,"return")
    k.add(gp("lb",2,TTL))
    k.cond(0xc200,"return")
    k.add(0x5800ff00)                         # ori r0,r1,0x7f00
    k.label("return")
    k.add(0xdd9e)
    require(k.pc == 0x27d64, f"scan length {k.pc:x}")
    sites = {
        a.base:a.done(),c.base:c.done(),fc.base:fc.done(),k.base:k.done(),
        0x1ece2:data[0x1ecb8:0x1ecba]+bytes.fromhex("d5eb"), # move li r1,22
        0x1dde0:branch(0x1dde0,a.labels["dispatch"],True),
        0x26994:branch(0x26994,c.labels["initialize"],True),
        0x27d26:branch(0x27d26,c.labels["tick"],True),
        0x27d38:branch(0x27d38,c.labels["key"]),
        0x27d84:branch(0x27d84,k.labels["take"],True),
        0x2effe:branch(0x2effe,c.labels["overlay"]),
    }
    out = bytearray(data)
    for start,raw in sites.items():
        out[start:start+len(raw)] = raw
    return bytes(out),sites
