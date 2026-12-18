"""K6 display tests. Offline emulation only, no USB or updater access."""
import argparse
import hashlib

from check_deck_k3 import Mixer, sweeps, mute_and_restore, disconnect, handover
from check_deck_k4 import final_frames, stream
from check_deck_panel import exercise
from check_deck_v22 import Harness, package_image
from deck_k3 import LEVEL, LOCK
from deck_k4 import FRAME, OVERLAYS, RENDER, REQUEST, STATUS
from deck_k5 import LAMPS
from deck_k6 import HOOK, NEXT, ROUTE, RX, GUARD, guard, prototype, receive, router
from deck_panel import MODE, PENDING, POWER, RGB_MODE
from deck_v22 import DISPLAY, TTL, branch, require, verified_source

CODE_SHA = "713a219c3238ac76444076deb7367c7c9c65d1f178cde1c7474f8d8b03a62f6b"
FILE_SHA = "ebc7110dad112ebff9f7e10ea566748b89172feabaa593ded0176df6713dd913"


class RoutedDeck(Mixer):
    marker = b"K6"


def expected(mode, left, right):
    peak = max(left,right)
    a,b = [(left,right),(0,0),(right,right),(left,left),(right,left),
           (left,0),(0,right),(peak,peak)][mode]
    return a | (b<<16)


def isolated():
    data = bytearray(0x30000)
    data[GUARD+10:GUARD+14] = bytes.fromhex("5a088004")
    for pos,code in ((ROUTE,router()),(RX,receive()),(GUARD,guard(data)),(HOOK,branch(HOOK,ROUTE,True))):
        data[pos:pos+len(code)] = code
    h = Harness(data)
    for ticks in (0,1,80):
        for state in range(256):
            h.store(DISPLAY,state)
            h.store(TTL,ticks)
            h.store(RGB_MODE,4)
            end = h.run(GUARD,{RENDER+4,OVERLAYS})
            require(end==(OVERLAYS if ticks and state&143==128 else RENDER+4),"RGB gate")
            for left,right in ((0,0),(511,7),(15,31),(1,255)):
                h.store(LAMPS,left | (right<<16),4)
                before = h.ram.copy()
                h.run(HOOK,{NEXT})
                require(h.reg[30]==HOOK+4,"return address")
                target = expected((state>>4)&7 if ticks else 0,left,right)
                for i,v in enumerate(target.to_bytes(4,"little")):
                    before[LAMPS+i] = v
                require(h.ram==before,"output or collateral write")
    print("OK  display routing, native timeout, all 256 status bytes and RGB gate")
    for size in range(256):
        if size==3:
            continue  # native, tested in exercise()
        for tag in (0x364b,0x354b,0xd548,0):
            for op,mode in ((0,0),(7,4),(15,7),(16,7),(2,8),(3,255),(0x77,1),
                            (0x80,3),(0x87,6),(0x88,6),(0xcc,1)):
                for i in range(36):
                    h.store(REQUEST+3+i,mode if not i else i+1)
                h.store(REQUEST+2,op)
                h.reg[1:8] = [0x364b,24,tag,22,10,42,size]
                before = h.ram.copy()
                h.run(RX,{STATUS})
                require((h.reg[2],h.reg[4],h.reg[6])==(24,22,42),"reply registers")
                if tag==0x364b and size==4 and op<=15 and mode<=7:
                    before[DISPLAY],before[TTL] = op | mode<<4,80
                if tag==0x364b and size==39 and 128<=op<=135:
                    before[DISPLAY],before[TTL] = 128 | (op&7)<<4,80
                    for i in range(36):
                        before[FRAME+i] = min(20,before[REQUEST+3+i])
                require(h.ram==before,"packet size, namespace or bounds")
                h.store(DISPLAY,0,2)
    print("OK  256 lengths, mode bounds, unrelated tags, fixed RGB copy and status registers")


def displays(data):
    h = RoutedDeck(data)
    h.freeze(15)
    h.store(MODE,27)
    h.store(RGB_MODE,1)
    for mode in range(8):
        for rgb in (False,True):
            request = b"K6"+(bytes([128+mode])+bytes(range(36)) if rgb else bytes([9,mode]))
            flags = (128 if rgb else 9) | (mode<<4)
            h.exchange(request)
            for left in range(10):
                for right in range(10):
                    h.run(0x2da66,{0x2da7c})
                    h.store(0x20007f4c,0,4)
                    h.store(0x20004d31,0)
                    h.store(0x20004d30,left)
                    h.store(0x20004830,right)
                    h.run(0x2e298,{NEXT})
                    lamps = expected(mode,(1<<left)-1,(1<<right)-1)
                    require(h.load(LAMPS,4)==lamps,"driver mismatch")
                    packet = h.exchange(size=34)
                    require(packet[26:]==b"F6"+lamps.to_bytes(4,"little")+b"\x16\x00" and
                            packet[14:16]==bytes([flags,80]) and packet[25]==15,"USB feedback")
                    if mode==2 and rgb and left==3 and right==8:
                        require(packet.hex()=="a55afc05ff0b110818164b360000a0501b0001000b1108180f0f4636ff00ff001600",
                                "Windows K6 test vector drift")
            for mask in range(16):
                h.exchange(b"K6"+bytes([mask,mode]))
                h.lights(mask)
                require(not h.load(PENDING) and not h.load(POWER) and h.load(LOCK)==15,"panel changed")
    print("OK  1600 native LED pairs, 8 modes, built-in and RGB, Mute mask, unchanged jack holds")
    h.exchange(b"K6\x00")
    for index in range(4):
        for step in range(32):
            h.run(0x2da66,{0x2da7c})
            h.store(0x20007f4c,0,4)
            h.store(0x20007f4c+index,1)
            h.store(LEVEL+index,step)
            h.store(0x20004d30,0)
            h.store(0x20004d31,0)
            h.store(0x20004830,0)
            h.run(0x2e298,{NEXT})
            bits = ((1<<(step*9//31))-1) << (16 if index in (0,2) else 0)
            require(h.load(LAMPS,4)==bits,f"native fader {index} at {step}")
    print("OK  128 temporary physical fader displays through the actual V22 switch tables")
    h.exchange(b"K6\x00\x01")
    for _ in range(80):
        h.run(0x27d26,{0x269b4})
    h.store(LAMPS,0x1ff0001,4)
    h.run(HOOK,{NEXT})
    require(h.load(LAMPS,4)==0x1ff0001 and not h.load(TTL),"timeout")
    print("OK  automatic native display after timeout")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--with-v22",action="store_true")
    parser.add_argument("--build",action="store_true")
    args = parser.parse_args()
    isolated()
    if args.with_v22 or args.build:
        mva,record,table,source = verified_source()
        data,sites = prototype(source)
        require(hashlib.sha256(data).hexdigest()==CODE_SHA,"unexpected K6 code")
        displays(data)
        exercise(data,b"K6")
        final_frames(data,RoutedDeck)
        stream(data,RoutedDeck)
        for test in (sweeps,mute_and_restore,disconnect,handover):
            test(data,RoutedDeck)
        if args.build:
            package_image(mva,record,table,data,sites,FILE_SHA,"K6")


if __name__=="__main__":
    main()
