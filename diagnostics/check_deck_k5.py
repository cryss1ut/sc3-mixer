"""K5 offline status/LED tests. --build packages only the verified image.
Does not access the device or start the updater.
"""
import argparse
import hashlib

from check_deck_k3 import Mixer, sweeps, mute_and_restore, disconnect, handover
from check_deck_k4 import final_frames, stream
from check_deck_panel import exercise
from check_deck_v22 import Harness, package_image
from deck_k5 import LAMPS, RETURN, FC_EXIT, meter_reply, prototype
from deck_panel import MODE, RGB_MODE
from deck_v22 import require, verified_source

CODE_SHA = "72b6bb5bf090235ebc1a7204f224dc0636e2000177a2a1f59524c83b9f2a46e0"
FILE_SHA = "9524175d3a3c1d9c47c5a4bdc36078b60b278decc73fbecdac10f5fb912ac52f"
BASE = 0x20004014


class MeterDeck(Mixer):
    marker = b"K5"


def isolated():
    code = bytearray(0x20000)
    fragment = meter_reply()
    code[RETURN:RETURN+len(fragment)] = fragment
    h = Harness(code)
    for bit in range(32):
        h.reg[2],h.reg[6] = BASE+24, BASE
        h.store(LAMPS,1<<bit,4)
        expected = h.ram.copy()
        expected.update({BASE+28+i:v for i,v in enumerate((1<<bit).to_bytes(4,"little")+b"\x16\0")})
        h.run(RETURN,{FC_EXIT})
        require(h.ram==expected and h.reg[:2]==[BASE,22],"unexpected readback or collateral write")
    print("OK  aligned display copy, 32 single bits and reply bounds")


def meters(data):
    h = MeterDeck(data)
    h.freeze(15)
    h.store(0x20007f4c,0,4)  # temporary fader display expired
    # Execute both real V22 jump tables after the smoothing step. The two
    # sides must agree with the buffer actually sent to the LED controller.
    for left in range(10):
        for right in range(10):
            h.run(0x2da66,{0x2da7c})
            h.store(0x20004d31,0)
            h.store(0x20004d30,left)
            h.store(0x20004830,right)
            h.run(0x2e298,{0x2e782})
            expected = (1<<left)-1 | (((1<<right)-1)<<16)
            require(h.load(LAMPS,4)==expected,"native LED bank order")
            for payload in (b"",b"K5\x80"+bytes(range(36)),b"K5\x00"):
                packet = h.exchange(payload,size=36)
                require(packet[26:36]==b"F5"+expected.to_bytes(4,"little")+b"\x16\0\0\0",
                        "wrong meter feedback")
                require(h.load(LAMPS,4)==expected and packet[25]==15,"display/hold changed")
    print("OK  100 input/output combinations from the actual V22 display tables, with and without RGB")
    # Native peak thresholds with unchanged faders. Inject the resulting level
    # after the smoothing delay to exercise the final native LED lookup.
    h.store(MODE,27)
    h.store(RGB_MODE,1)
    h.store(0x20004d30,0)
    for peak,count in ((0,0),(700,0),(701,1),(8000,6),(10001,8),(12001,9),(0,0)):
        h.store(0x20007604,peak,4)
        h.run(0x2d8f0,{0x2da64})
        require(h.load(0x20007f50)==count,"native threshold")
        h.store(0x20004830,count)
        h.store(0x20004d31,0)
        h.run(0x2da66,{0x2da7c})
        h.run(0x2e298,{0x2e782})
        packet = h.exchange(size=34)
        require(packet[28:32]==((1<<count)-1<<16).to_bytes(4,"little"),"fixed fader with varying peak")
        if count==8:
            require(packet.hex()=="a55afc05ff0b110818164b35000000501b0001000b1108180f0f46350000ff001600",
                    "Windows K5 test vector drift")
    print("OK  fixed faders, silence to peak and back, shared Windows 8-LED test vector")
    h.exchange(b"K5\x03")
    h.exchange(b"K4\x80"+bytes(36))
    require(h.exchange(size=34)[14:16]==b"\x03\x50","K4 RGB accepted on K5")
    print("OK  K4 zone frames ignored by K5")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--with-v22",action="store_true")
    parser.add_argument("--build",action="store_true")
    args = parser.parse_args()
    isolated()
    if args.with_v22 or args.build:
        mva,record,table,source = verified_source()
        data,sites = prototype(source)
        require(hashlib.sha256(data).hexdigest()==CODE_SHA,"unexpected K5 code")
        meters(data)
        exercise(data,b"K5")
        final_frames(data,MeterDeck)
        stream(data,MeterDeck)
        for test in (sweeps,mute_and_restore,disconnect,handover):
            test(data,MeterDeck)
        if args.build:
            package_image(mva,record,table,data,sites,FILE_SHA,"K5")


if __name__=="__main__":
    main()
