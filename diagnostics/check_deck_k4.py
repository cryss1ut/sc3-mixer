"""K4.1 offline tests. The on-wire protocol remains K4. No HID operations.
--with-v22 runs the full local image.
--build also verifies and saves a candidate, without opening any updater.
"""
import argparse
import hashlib

from check_deck_k3 import (Mixer, START, sweeps, mute_and_restore, disconnect,
                           handover)
from check_deck_panel import exercise
from check_deck_v22 import Harness, package_image
from deck_k3 import LOCK
from deck_k4 import (COMPONENTS, FINAL_OVERLAY, FRAME, OVERLAYS, PIXEL, RECEIVE, RENDER,
                     REQUEST, RESUME, STATUS, final_overlay, fragments, prototype)
from deck_panel import PENDING, POWER, RGB_MODE
from deck_v22 import DISPLAY, TTL, WHITE, require, small_imm, verified_source

HEADER = b"K4\x80"
MARKER = int.from_bytes(b"K4","little")
CODE_SHA = "4a5464b8f4b8c313d24e16812c620784ac50dddafc270d6df14e2bbdd00ab1d6"
FILE_SHA = "ad734629b4e33d5b18e9a3c966528c500be87ce9340bddbc42991773b3933a32"


class Zones(Mixer):
    marker = b"K4"


def pixels(h):
    return bytes(h.load(FRAME+i) for i in range(36))


def isolated():
    image = bytearray(0x30000)
    for pos,block in fragments().items():
        image[pos:pos+len(block)] = block
    transfer = small_imm(0,1).to_bytes(2,"big") + small_imm(1,36).to_bytes(2,"big")
    block = final_overlay(transfer)
    image[FINAL_OVERLAY:FINAL_OVERLAY+len(block)] = block
    h = Harness(image)
    for val in range(256):
        vals = [val,255-val,(val+137)%256]
        for addr,v in zip(COMPONENTS,vals):
            h.store(addr,v)
        for i in range(0,36,3):
            h.reg[6] = i
            h.run(PIXEL,{RESUME})
            offset = 6-i if i in (0,6) else i
            scale = 5 if i==0 else 10
            require(h.reg[6]==i and pixels(h)[offset:offset+3]==bytes(v//scale for v in vals),
                    "native color regression")
    print("OK  native color calculation, 256 values on all 12 buttons")
    for count in range(256):
        if count==3:
            h.reg[7] = count
            h.run(RECEIVE,{RECEIVE+4})
            continue
        for tag in (MARKER,0x334b,0xd548,0):
            for op in (0x80,0x8f,0x77,0xcc):
                for i in range(36):
                    h.store(REQUEST+3+i,(count+i)&255)
                h.store(REQUEST+2,op)
                h.reg[1:8] = [MARKER,24,tag,22,10,42,count]
                before = h.ram.copy()
                h.run(RECEIVE,{STATUS})
                require((h.reg[2],h.reg[4],h.reg[6])==(24,22,42),"status registers")
                if count==39 and tag==MARKER and op==0x80:
                    before[DISPLAY],before[TTL] = 128,80
                    for i in range(36):
                        before[FRAME+i] = min(20,(count+i)&255)
                require(before==h.ram,"unexpected RAM write")
                h.store(DISPLAY,0,2)
    print("OK  256 lengths, old and unrelated tags, bounded writes and no power command")
    for ticks in (0,1,80):
        for flag in range(256):
            h.store(DISPLAY,flag)
            h.store(TTL,ticks)
            h.store(RGB_MODE,4)
            end = h.run(RENDER,{RENDER+4,OVERLAYS})
            require(end==(OVERLAYS if ticks and flag==128 else RENDER+4),"renderer gate")
            if end!=OVERLAYS:
                require(h.reg[0]==4,"lost native mode")
    print("OK  768 native / custom transitions")
    # The first K4 build passed the renderer test but subsequently treated
    # bit 7 as another white Mute LED at offset zero (CUSTOM B).
    for ticks in (0,1,80):
        for flag in range(256):
            h.store(DISPLAY,flag)
            h.store(TTL,ticks)
            called = []
            pc = FINAL_OVERLAY
            while h.run(pc,{WHITE,0x2f002}) == WHITE:
                require(len(called)<4, "white overlay outside bottom row")
                called.append(h.reg[0])
                pc = h.reg[30]
            expected = [p for i,p in enumerate((21,18,15,12)) if ticks and flag & (1<<i)]
            require(called==expected and h.reg[:2]==[1,36],"final display mask")
    print("OK  final overlay ignores status bits for all 256 masks, live and expired")


def final_frames(data, factory=Zones):
    h = factory(data)
    # Check all twelve pixels at the entry to the actual LED transfer.
    # Cover all combinations of physical mutes/monitor, power and voice FX.
    frame = bytes([0,0,12] + [i%21 for i in range(33)])
    for mask in range(16):
        for power in (0,1):
            for mode in (27,28,21):
                h.store(POWER,power)
                h.store(0x2000612c,mode)
                expected = bytearray(frame)
                for bit,(address,offset) in enumerate(((0x20007f53,21),(0x20007f56,18),
                                                     (0x20007f54,15),(0x20007f55,12))):
                    h.store(address,(mask>>bit)&1)
                    if mask & (1<<bit):
                        expected[offset:offset+3] = bytes([50]*3)
                if power:
                    expected[33:36] = bytes([50]*3)
                if mode != 27:
                    pos = 30 if mode==28 else 3
                    expected[pos:pos+3] = bytes([50]*3)
                h.exchange(h.marker+b"\x80"+frame)
                h.run(RENDER,{0x2f006})
                require(h.reg[:3]==[1,36,FRAME],"LED driver arguments")
                require(pixels(h)==expected,"unexpected key at LED driver")
    print("OK  96 full frames at LED driver, CUSTOM B green, native indicators preserved")


def stream(data, factory=Zones):
    h = factory(data)
    header = h.marker+b"\x80"
    h.freeze(15)
    h.store(RGB_MODE,1)
    h.store(POWER,1)
    for k in range(256):
        values = bytes((k+i)%256 for i in range(36))
        h.exchange(header+values)
        require(pixels(h)==bytes(min(20,v) for v in values),"frame data")
        require(h.load(DISPLAY,2)==0x5080 and h.load(LOCK)==15,"lease")
        require(not h.load(PENDING) and h.load(POWER)==1 and h.load(RGB_MODE)==1,"panel state")
        h.run(RENDER,{0x2f006})
        require(pixels(h)==bytes(min(20,v) for v in values[:33])+bytes([50]*3),
                "frame overwritten before LED transfer")
        packet = h.exchange(size=28)
        require(packet[14:16]==b"\x80\x50" and packet[18:20]==b"\x01\x01","lighting ack")
        h.verify(START,START,15)
        h.check_gains(START)
    h.exchange(h.marker+b"\x02")
    h.run(RENDER,{RENDER+4})
    require(h.reg[0]==1 and h.load(LOCK)==15,"short release")
    h.exchange(header+bytes(36))
    for _ in range(80):
        h.run(0x27d26,{0x269b4})
    h.run(RENDER,{RENDER+4})
    require(h.reg[0]==1 and not h.load(TTL) and not h.load(LOCK),"lease timeout")
    print("OK  256 full frames, native 48V, held jacks, short release and timeout")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--with-v22",action="store_true")
    parser.add_argument("--build",action="store_true")
    args = parser.parse_args()
    isolated()
    if args.with_v22 or args.build:
        mva,record,table,source = verified_source()
        data,sites = prototype(source)
        print("K4.1 code",hashlib.sha256(data).hexdigest())
        exercise(data,b"K4")
        final_frames(data)
        stream(data)
        for test in (sweeps,mute_and_restore,disconnect,handover):
            test(data,Zones)
        if args.build:
            require(hashlib.sha256(data).hexdigest()==CODE_SHA,"unexpected K4.1 code")
            package_image(mva,record,table,data,sites,FILE_SHA,"K4.1")


if __name__=="__main__":
    main()
