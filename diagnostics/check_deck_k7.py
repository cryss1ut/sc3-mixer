"""Offline K7 tests. Exercise real instructions and reply bytes without hardware."""
import argparse
import hashlib

from check_deck_k3 import Mixer, sweeps, mute_and_restore, disconnect, handover
from check_deck_k4 import final_frames, pixels, stream
from check_deck_k6 import expected
from check_deck_panel import exercise
from check_deck_v22 import Harness, package_image
from deck_k3 import LOCK
from deck_k4 import FRAME, REQUEST, STATUS
from deck_k5 import LAMPS
from deck_k6 import HOOK, NEXT, ROUTE, RX
from deck_k7 import HOST, prototype, receive, router
from deck_panel import MODE, PENDING, POWER, RGB_MODE
from deck_v22 import DISPLAY, TTL, branch, require, verified_source

CODE_SHA = "fef52a87e3c01e43af231387b9d60cabb752f4d4673f6f4bfb66d05bb0e344c6"
FILE_SHA = "0647745750ba4eff496cee3cf8c2b4a35af5bdf2240e5790d2d613e68338842f"


class HostDeck(Mixer):
    marker = b"K7"


def isolated():
    data = bytearray(0x30000)
    for pos,code in ((ROUTE,router(HOST)),(RX,receive()),(HOOK,branch(HOOK,ROUTE,True))):
        data[pos:pos+len(code)] = code
    h = Harness(data)
    for size,vals in [(4,range(256)),(39,range(256))]+[(i,(0,87,128,215)) for i in range(256) if i not in (3,4,39)]:
        for tag in (0x374b,0x364b,0xd548,0):
            for value in vals:
                for i in range(36):
                    h.store(REQUEST+3+i,value if not i else 35-i)
                h.store(REQUEST+2,13 if size==4 else value)
                h.reg[1:8] = [0x374b,24,tag,22,10,42,size]
                before = h.ram.copy()
                h.run(RX,{STATUS})
                require((h.reg[2],h.reg[4],h.reg[6])==(24,22,42),"reply registers")
                if tag==0x374b and ((size==4 and value<88) or (size==39 and 128<=value<216)):
                    before[DISPLAY] = (13 if size==4 else 128) | ((value&7)<<4)
                    before[TTL],before[HOST] = 80,(value&127)>>3
                    if size==39:
                        for i in range(36):
                            before[FRAME+i] = min(20,before[REQUEST+3+i])
                require(h.ram==before,"invalid command or collateral change")
                h.store(HOST,0)
                h.store(DISPLAY,0,2)
    print("OK  K7 bounded RGB and meter receiver, all 256 codes, rejected tags and lengths")
    for mode in range(8):
        for ttl in (0,1,80):
            for value in range(11):
                for left in range(10):
                    for right in range(10):
                        a,b = (1<<left)-1,(1<<right)-1
                        h.store(LAMPS,a|(b<<16),4)
                        h.store(DISPLAY,mode<<4)
                        h.store(TTL,ttl)
                        h.store(HOST,value)
                        before = h.ram.copy()
                        h.run(HOOK,{NEXT})
                        target = expected(mode if ttl else 0,a,(1<<(value-1))-1 if value and ttl else b)
                        for i,v in enumerate(target.to_bytes(4,"little")):
                            before[LAMPS+i] = v
                        require(h.ram==before and h.reg[30]==HOOK+4,"routing or collateral change")
    print("OK  26400 display combinations including native selection, zero peak, expiry and all layouts")


def live_packets(data):
    h = HostDeck(data)
    h.freeze(15)
    h.store(MODE,27)
    h.store(RGB_MODE,1)
    h.store(0x20007f4c,0,4)
    for mode in range(8):
        for rgb in (False,True):
            for peak in (None,0,1,2,3,4,5,6,7,8,9,0,None):
                value = 0 if peak is None else peak+1
                control = mode | value<<3
                request = b"K7"+(bytes([128+control])+bytes(range(36)) if rgb else bytes([9,control]))
                h.exchange(request)
                if rgb:
                    require(pixels(h)==bytes(min(20,v) for v in range(36)),"RGB data")
                h.run(0x2da66,{0x2da7c})
                h.store(0x20004d31,0)
                h.store(0x20004d30,3)
                h.store(0x20004830,2)
                h.run(0x2e298,{NEXT})
                lamps = expected(mode,7,3 if peak is None else (1<<peak)-1)
                packet = h.exchange(size=36)
                require(packet[26:]==b"F7"+lamps.to_bytes(4,"little")+bytes([22,0,value,0])
                        and packet[14:16]==bytes([(128 if rgb else 9)|(mode<<4),80]) and
                        h.load(LOCK)==15 and not h.load(PENDING) and not h.load(POWER),"feedback")
                if mode==0 and peak==8 and not rgb:
                    require(packet.hex()=="a55afc05ff0b110818164b37000009501b0001000b1108180f0f46370700ff0016000900",
                            "K7 Windows vector mismatch: "+packet.hex())
    print("OK  K7 real display pipeline, 2 native vs 8 host segments, shared Windows vector, no gain changes")
    for key in range(11,23):
        for live in (True,False):
            h.store(TTL,80 if live else 0)
            own = live and key in (12,13,18,19)
            require(h.key(key,1)==own,"ownership")
            for state in (3,4,4,5,2):
                h.exchange(b"K7\x09\x50")
                require(h.key(key,state)==own and h.load(HOST)==10,"meter affected key")
                require(h.exchange(size=35)[12]==key,"owner flag leak")
            h.exchange(b"K7\x0d")
            require(h.load(DISPLAY)==13 and h.load(HOST)==0,"native release")
    h.exchange(b"K7\x09\x50")
    for _ in range(80):
        h.run(0x27d26,{0x269b4})
    h.store(LAMPS,0x30007,4)
    h.run(HOOK,{NEXT})
    require(h.load(LAMPS,4)==0x30007 and not h.load(TTL),"timeout")
    print("OK  12 keys with changing peaks, lease expiry and explicit native release")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--with-v22",action="store_true")
    parser.add_argument("--build",action="store_true")
    args = parser.parse_args()
    isolated()
    if args.with_v22 or args.build:
        mva,record,table,source = verified_source()
        data,sites = prototype(source)
        require(hashlib.sha256(data).hexdigest()==CODE_SHA,"unexpected K7 code")
        live_packets(data)
        exercise(data,b"K7")
        final_frames(data,HostDeck)
        stream(data,HostDeck)
        for test in (sweeps,mute_and_restore,disconnect,handover):
            test(data,HostDeck)
        if args.build:
            package_image(mva,record,table,data,sites,FILE_SHA,"K7")


if __name__=="__main__":
    main()
