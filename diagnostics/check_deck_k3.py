"""Offline K3 tests. The default suite needs only Python. --with-v22 adds
the actual panel scanner, FC response, fader handlers, mute and restore paths.
--build additionally verifies and saves a local candidate. No device I/O.
"""
import argparse
import hashlib

from check_deck_panel import exercise as check_panel
from check_deck_v22 import Harness, package_k3
from deck_panel import MODE, NOTE, RGB_MODE
from deck_k3 import (ADC, APPLY, COMMAND, EXPIRE, FINISH, FREEZE, LEVEL, LOCK,
                     LOG, LOG_END, REPORT, SEEN, SHADOW, fragments, prototype)
from deck_v22 import ROOT, TTL, require, verified_source

# Independent fixture in physical panel order. Message high byte, USB slot.
PANEL = ((0x94,1), (0x93,3), (0x92,2), (0x91,0))
BASE = 0x20004014
HP, OUT, MIC = 0x2d540, 0x2d59e, 0x39f5a
LINE_GAIN = 0x20007ed4
MIC_L, MIC_R = 0x2000717e, 0x20007180
START = (11, 17, 8, 24)  # deliberately distinct, in USB order


def four(h, address):
    return tuple(h.load(address+i) for i in range(4))


def isolated_cpu():
    code = bytearray(0x20000)
    for pos,block in fragments().items():
        code[pos:pos+len(block)] = block
    return Harness(code)


def matrix():
    """Execute the new instructions without redistributing any vendor code."""
    h = isolated_cpu()
    h.run(LOG,{LOG_END})
    for code,slot in PANEL:
        for original in range(32):
            h.store(LEVEL+slot,original)
            for position in range(32):
                for mask in range(16):
                    h.store(LOCK,mask)
                    h.store(SEEN,0)
                    h.store(SHADOW,0,4)
                    h.reg[6:8] = [code-0x90,position]
                    end = h.run(ADC,{APPLY,FINISH})
                    held = bool(mask & (1<<slot))
                    require(end==(FINISH if held else APPLY), "incorrect hardware branch")
                    require(h.reg[6:8]==[code-0x91,position], "stock arguments")
                    require(h.load(SEEN)==1<<slot,"slot mapping")
                    expected = position+1 if held and position!=original else 0
                    require(h.load(SHADOW,4)==expected<<(8*slot), "cross-channel write")
                    require(h.load(LEVEL+slot)==original, "premature level write")
    for channel in range(256):
        for value in (0,31,32,255):
            if 1<=channel<=4 and value<=31:
                continue
            before = h.ram.copy()
            h.reg[6:8] = [channel,value]
            h.run(ADC,{FINISH})
            require(h.ram==before, "out-of-range event changed RAM")
    print("OK  65,536 motion cases: 4 slots x 32 levels x 32 positions x 16 masks")


def controls():
    h = isolated_cpu()
    for seen in range(16):
        for ttl in (0,1,80):
            for mask in range(16):
                old = seen & 5 if ttl else 0
                h.store(LOCK,old)
                h.store(SEEN,seen)
                h.store(TTL,ttl)
                h.reg[0] = FREEZE+mask
                h.run(COMMAND,{0x11e9e})
                expected = mask if ttl and (mask & seen)==mask else old
                require(h.load(LOCK)==expected and h.load(TTL)==ttl,"unready or expired request")
    # Start with a headphone level of 8. Send 30 to the PC, lose the
    # connection, move across 8 skipping it, match it, then regain control.
    h.store(LOCK,4)
    h.store(LEVEL+2,8)
    for value,target in ((30,FINISH),(31,FINISH),(0,FINISH),(8,FINISH),(9,APPLY)):
        h.reg[6:8] = [2,value]
        require(h.run(ADC,{APPLY,FINISH})==target,"pickup")
        if target==APPLY:
            break
        h.reg[2],h.reg[6] = BASE+16,BASE
        h.run(REPORT,{0x1ecba})
        require(h.load(BASE+7)==value and h.load(BASE+22)==8,"HP report")
        if value==30:
            for remaining in (79,1,0):
                h.reg[0] = remaining
                h.run(EXPIRE,{0x269b4})
                require(h.load(LOCK)==(4 if remaining else 0),"lock timeout")
    print("OK  readiness, lease, report and exact pickup after lost connection")


class Mixer(Harness):
    """Run up to the driver boundary. Capture arguments instead of simulating
    converters, physical voltages, the analog path or subjective loudness.
    """
    marker = b"K3"

    def __init__(self,data):
        super().__init__(data)
        self.calls = []
        self.run(0x26994,{0x26998})
        for code,slot in PANEL:
            self.move(code,START[slot])
        require(four(self,LEVEL)==START and self.load(SEEN)==15,"initial tracking")
        require(self.calls==[(MIC,17*132,17*132),(HP,8),(OUT,11)],"driver mapping")
        self.check_gains(START)
        self.exchange(self.marker+b"\x00")

    def audio(self,start,end):
        pc = start
        for _ in range(5):
            pc = self.run(pc,{end,HP,OUT,MIC})
            if pc==end:
                return
            if pc==MIC:
                require(self.reg[0]==1,"unexpected ADC")
                self.calls.append((MIC,self.reg[1],self.reg[2]))
            else:
                self.calls.append((pc,self.reg[0]))
            pc = self.reg[30]
        raise ValueError("unexpected driver loop")

    def move(self,code,position):
        self.reg[0] = (code<<8) | position
        self.audio(0x1dc9e,FINISH)  # after the unchanged prologue

    def freeze(self,mask):
        self.exchange(self.marker+bytes([FREEZE+mask]))
        require(self.load(LOCK)==mask,"missing mask acknowledgement")

    def check_gains(self,levels):
        require(self.load(LINE_GAIN,4)==132*levels[3],"line gain")
        for addr in (MIC_L,MIC_R):
            require(self.load(addr,2)==132*levels[1],"mic gain")

    def verify(self,positions,levels,mask):
        packet = self.exchange(size=28)
        require(packet[:5]==bytes.fromhex("a55afc05ff") and packet[9:12]==b"\x16"+self.marker,"FC header")
        require(packet[26:28]==b"F"+self.marker[1:],"missing fader trailer")
        require(tuple(packet[5:9])==tuple(positions),"lost USB motion")
        require(tuple(packet[20:24])==tuple(levels),"wrong hardware feedback")
        require(four(self,LEVEL)==tuple(levels) and packet[25]==mask,"state disagrees with feedback")


def sweeps(data, factory=Mixer):
    for mask in range(16):
        h = factory(data)
        h.freeze(mask)
        levels,positions = list(START),list(START)
        for pos in (*range(32),*reversed(range(32))):
            for code,slot in PANEL:
                before = h.ram.copy()
                count = len(h.calls)
                h.move(code,pos)
                positions[slot] = pos
                if mask & (1<<slot):
                    require(len(h.calls)==count,"driver called while held")
                    before[SHADOW+slot] = pos+1 if pos!=levels[slot] else 0
                    require(h.ram==before,"isolated event wrote outside shadow")
                else:
                    levels[slot] = pos
                    if slot!=3:
                        expected = ((OUT,pos),(MIC,132*pos,132*pos),(HP,pos))[slot]
                        require(h.calls[count:]==[expected],"wrong device or output level")
                h.verify(positions,levels,mask)
                h.check_gains(levels)
    print("OK  4,096 full handler moves, all 16 masks, FC body + feedback, driver arguments")


def mute_and_restore(data, factory=Mixer):
    h = factory(data)
    h.freeze(15)
    toggles = (0x1e0c0,0x1e06a,0x1e10a,0x1e09a)  # MIC, IN, MONITOR, OUT
    for value in (0,31):
        h.calls.clear()
        for pc in toggles:
            h.audio(pc,0x1e5b0)
        require(h.calls==[(MIC,0,0),(OUT,0)],"hardware mute")
        require(h.load(0x20007f54)==1,"monitor toggle")
        h.calls.clear()
        for code,_ in PANEL:
            h.move(code,value)
        h.audio(0x1dc30,0x1dc82)  # stock level restore during mute
        h.audio(0x1c2e2,0x1c302)  # LINE IN routing refresh
        require(h.calls==[(HP,8)],"restore overrode mute")
        h.check_gains((0,0,8,0))
        h.calls.clear()
        for pc in toggles:
            h.audio(pc,0x1e5b0)
        require(h.load(0x20007f54)==0,"monitor restore")
        require(h.calls==[(MIC,2244,2244),(OUT,11)],"unmute used raw position")
        h.check_gains(START)
        h.calls.clear()
        h.audio(0x1dc30,0x1dc82)
        h.audio(0x1c2e2,0x1c302)
        require(h.calls==[(OUT,11),(MIC,2244,2244),(HP,8)],"restore used raw position")
        h.check_gains(START)
        h.verify([value]*4,START,15)
    print("OK  physical mute, monitor, unmute and stock level refresh at both end stops")


def disconnect(data, factory=Mixer):
    for reason in ("unlock","timeout","scanner reset"):
        h = factory(data)
        h.freeze(15)
        for code,_ in PANEL:
            h.move(code,31)
        if reason=="unlock":
            h.freeze(0)
        elif reason=="timeout":
            for _ in range(80):
                h.run(0x27d26,{0x269b4})
            require(h.load(TTL)==0,"lease live")
            h.exchange(h.marker+b"\x4f")
        else:
            h.run(0x26994,{0x26998})
        h.verify([31]*4,START,0)
        h.exchange(h.marker+b"\x03")  # reconnecting must not restore a lock
        h.calls.clear()
        levels = list(START)
        for code,slot in PANEL:
            for value in (30,0,START[slot]):
                h.move(code,value)
                require(four(h,LEVEL)==tuple(levels) and not h.calls,"jump at pickup")
            h.move(code,START[slot]+1)
            levels[slot] += 1
            h.calls.clear()
            h.check_gains(levels)
            require(four(h,LEVEL)==tuple(levels),"did not resume independently")
        h.verify(levels,levels,0)
    print("OK  explicit release, timeout, scanner reinitialization and reconnect")


def handover(data, factory=Mixer):
    h = factory(data)
    h.freeze(6)
    h.move(0x92,30)
    h.move(0x94,0)
    h.verify([11,0,30,24],START,6)
    # Release MIC while its raw value is zero. Keep HP isolated and add
    # LINE IN. Neither a renewal nor a mask change may resample the levels.
    h.freeze(12)
    h.exchange(h.marker+b"\x05")
    h.freeze(12)
    h.move(0x94,31)
    h.move(0x92,22)
    h.move(0x93,3)
    h.move(0x91,12)
    h.verify([12,31,22,3],[12,17,8,24],12)
    h.move(0x94,17)
    h.move(0x94,16)
    h.verify([12,16,22,3],[12,16,8,24],12)
    h.check_gains([12,16,8,24])
    # After the matching step, moving off it while still isolated must
    # re-establish pickup if the host then goes away.
    h.move(0x92,8)
    h.move(0x92,31)
    h.freeze(0)
    h.move(0x92,30)
    h.verify([12,16,30,3],[12,16,8,24],0)
    print("OK  live mask changes, rearming, renewed lease and independent pickup")


def host_fixture(data):
    h = Mixer(data)
    for addr,val in ((MODE,27),(NOTE,4),(RGB_MODE,2)):
        h.store(addr,val)
    h.freeze(6)  # MIC and HEADPHONE
    before = h.exchange(size=28)
    h.move(0x94,0)
    h.move(0x92,30)
    after = h.exchange(size=28)
    fixture = (ROOT / "tests/K3Reports.hex").read_text(encoding="ascii").splitlines()
    require([bytes.fromhex(line) for line in fixture]==[b"\x00"+p for p in (before,after)],
            "C# report fixture drift")
    print("OK  PC test packets match emulated K3 before and after independent MIC + HP motion")


def protocol(data):
    h = Mixer(data)
    for mask in range(16):
        h.freeze(mask)
        for bad in (b"K2\x4f",b"K1\x40",b"K3",b"K3\x40\x00",b"K3\x50",b"K3\xff",b"K3\x77"):
            h.exchange(bad)
            require(h.load(LOCK)==mask and h.load(TTL)==80,"invalid freeze request")
    for op in range(256):
        h.freeze(5)
        h.exchange(b"K3"+bytes([op]))
        require(h.load(LOCK)==(op-64 if 64<=op<=79 else 5),"opcode collision")
        require(four(h,LEVEL)==START,"USB changed a level")
    print("OK  all 256 K3 command bytes, rejected old markers and malformed lengths")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--with-v22",action="store_true",help="also run K3 on a verified local FADERS base")
    parser.add_argument("--build",action="store_true",help="verify V22 and save the local K3 candidate without flashing")
    args = parser.parse_args()
    matrix()
    controls()
    if args.with_v22 or args.build:
        mva,record,table,source = verified_source()
        data,sites = prototype(source)
        print(f"V22 + K3 in memory: {len(sites)} regions over the fader base, code SHA256 {hashlib.sha256(data).hexdigest()}")
        check_panel(data,b"K3")
        sweeps(data)
        mute_and_restore(data)
        disconnect(data)
        handover(data)
        protocol(data)
        host_fixture(data)
        if args.build:
            require(hashlib.sha256(data).hexdigest()=="7eae138657f65c4824a687700cd9d7270c6ca4cc844b7d693226bbf4dd5d1912",
                    "unexpected K3 code")
            package_k3(mva,record,table,data,sites,
                    "fe64f5da0176c5c73f45e8e7a13ae59b52111492423df9189b1013593d30b74d")


if __name__=="__main__":
    main()
