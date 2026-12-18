"""Exercise the actual prototype instruction bytes in a small offline test CPU.
No connected device or USB library required. Unknown instructions stop the test.
"""
import hashlib
import binascii
from deck_v22 import BASE, CUSTOM, DISPLAY, GP, RGB, TTL, require


def signed(word, width):
    sign = 1 << (width-1)
    return ((word & (2*sign-1)) ^ sign) - sign


class Harness:
    def __init__(self, data):
        self.data = data
        self.ram = {}
        self.reg = [0]*32

    def load(self, addr, size=1):
        return sum(self.ram.get(addr+i,0) << (8*i) for i in range(size))

    def store(self, addr, val, size=1):
        require(addr % size == 0, "alignment")
        for i in range(size):
            self.ram[addr+i] = (val >> (8*i)) & 255

    def run(self, pc, ends):
        r = self.reg
        for _ in range(800):
            if pc in ends:
                return pc
            size = 2 if self.data[pc]&128 else 4
            x = int.from_bytes(self.data[pc:pc+size],"big")
            nip = pc + size
            a,b,c = x>>20&31,x>>15&31,x>>10&31
            if size == 4:
                op = x>>25
                if op==36:
                    if x & 0x1000000:
                        r[30] = nip
                    nip = pc+2*signed(x,24)
                elif op==45:
                    if (r[a] != signed(x>>8,11)) == bool(x & 0x80000):
                        nip = pc+2*signed(x,8)
                elif op==38:
                    if (r[a]!=r[b]) == bool(x&0x4000):
                        nip = pc+2*signed(x,14)
                elif x==0x4a000000:
                    nip = r[0]
                elif x>>16==0x4ef2:
                    if not r[15]: nip = pc+2*signed(x,16)
                elif op==34:
                    r[a] = signed(x,20) & 0xffffffff
                elif op==35:
                    r[a] = (x&0xfffff)<<12
                elif op==40:
                    r[a] = (r[b]+signed(x,15)) & 0xffffffff
                elif op==42:
                    r[a] = r[b] & (x&32767)
                elif op==43:
                    r[a] = r[b] ^ (x&32767)
                elif op==44:
                    r[a] = r[b] | (x&32767)
                elif op==32 and (x&1023)==8:
                    r[a] = (r[b] << c)&0xffffffff
                elif op==32 and (x&1023)==10:
                    r[a] = (signed(r[b],32) >> c)&0xffffffff
                elif op==32 and (x&1023)==12:
                    r[a] = (r[b] << (r[c]&31)) & 0xffffffff
                elif op==32 and (x&1023)==13:
                    r[a] = r[b] >> (r[c]&31)
                elif op==33 and (x&1023)==0xb8:
                    r[a] = ((signed(r[b],32)*signed(r[c],32))>>32)&0xffffffff
                elif op==46:
                    r[a] = int(r[b] < (signed(x,15)&0xffffffff))
                elif op==51:
                    r[a] = r[b] & ~(x&32767)
                elif op==23 and not x&0x80000:
                    r[a] = self.load(GP+signed(x,19))
                elif op==31:
                    addr = GP+signed(x,19)
                    if x&0x80000: r[a] = addr
                    else: self.store(addr,r[a])
                elif op==30 and (x>>18&3)==0:
                    r[a] = self.load(GP+2*signed(x,18),2)
                elif op==30 and (x>>18&3)==2:
                    self.store(GP+2*signed(x,18),r[a],2)
                elif op==30 and (x>>17&7)==6:
                    r[a] = self.load(GP+4*signed(x,17),4)
                elif op==30 and (x>>17&7)==7:
                    self.store(GP+4*signed(x,17),r[a],4)
                elif op==28 and x&1023==0:
                    r[a] = self.load(r[b]+r[c])
                elif op==28 and x&1023==0x202:
                    addr = r[b]+4*r[c]
                    require(addr%4==0 and 0<=addr<=len(self.data)-4,"code lookup")
                    r[a] = int.from_bytes(self.data[addr:addr+4],"little")
                elif op==28 and x&1023==8:
                    self.store(r[b]+r[c],r[a])
                elif op in (0,1):
                    r[a] = self.load(r[b]+(signed(x,15)<<op),1<<op)
                elif op in (8,9,10):
                    width = 1<<(op-8)
                    self.store(r[b]+signed(x,15)*width,r[a],width)
                else:
                    raise ValueError(f"{pc:x}: unknown {x:08x}")
            else:
                a,b,c = x>>6&7, x>>3&7, x&7
                f,g = x>>5&31,x&31
                if x == 0xdd9e: nip = r[30]
                elif x>>5==0x6e8: nip = r[g]  # jr5
                elif x>>10==0x20: r[f] = r[g]
                elif x>>10==0x21: r[f] = signed(g,5)&0xffffffff
                elif x>>9==0x7d: r[f&15] = g+16
                elif x>>9==0x44: r[f&15] = (r[f&15]+r[g])&0xffffffff
                elif x>>9==0x46: r[f&15] += g
                elif x>>9==0x47: r[f&15] = (r[f&15]-g)&0xffffffff
                elif x>>9==0x49: r[f&15] >>= g
                elif x>>9==0x4a: r[a] = (r[b]<<c)&0xffffffff
                elif x>>9==0x4c: r[a] = (r[b]+r[c])&0xffffffff
                elif x>>9==0x4d: r[a] = (r[b]-r[c])&0xffffffff
                elif x>>9==0x53: r[a] = self.load(r[b]+c)
                elif x>>9==0x4e: r[a] = r[b]+c
                elif x>>9==0x54: self.store(r[b]+4*c,r[a],4)
                elif x>>9==0x57: self.store(r[b]+c,r[a])
                elif x>>9==0x56: self.store(r[b]+2*c,r[a],2)
                elif x>>9==0x73: r[15] = int(r[f&15] < g)
                elif x>>9==0x7f and c==4: r[a] = (r[a]*r[b])&0xffffffff
                elif x>>9==0x7f and c==6: r[a] &= r[b]
                elif x>>9==0x7f and c==7: r[a] |= r[b]
                elif x>>9==0x4b and c==0: r[a] = r[b]&255
                elif x>>9==0x4b and c==1: r[a] = r[b]&65535
                elif x>>9==0x4b and c==4: r[a] = r[b]&1
                elif x>>11 in (24,25) or x>>8 in (0xe8,0xe9):
                    if bool(r[15 if x>>9==0x74 else (x>>8&7)]) == (x>>11==25 or x>>8==0xe9):
                        nip = pc+signed(x,8)*2
                elif x>>8==0xd5:
                    nip = pc+signed(x,8)*2
                else:
                    raise ValueError(f"{pc:x}: unknown {x:04x}")
            pc = nip
        raise ValueError("execution budget exceeded")

    def exchange(self, payload=b"", size=16):
        base = 0x20004014
        self.reg[6],self.reg[7] = base,len(payload)
        for i,b in enumerate(payload):
            self.store(0x20006ef4+i,b)
        self.run(0x1ec8a,{0x1ecc0})
        require(self.reg[:2]==[base,10],"report send arguments")
        return bytes(self.load(base+i) for i in range(size))

    def key(self, code, kind):
        self.reg[6],self.reg[7] = code,kind
        action = self.run(0x27d38,{0x27d64,0x27d3c})
        require(self.reg[6:8]==[code,kind],"clobbered scanner inputs")
        return action==0x27d64

    def lights(self, mask, already=0):
        addr = 0x200041c4
        template = bytearray(range(36))
        for i,pos in enumerate(RGB):
            if already & 1<<i: template[pos:pos+3] = bytes([50]*3)
        for i,n in enumerate(template):
            self.store(addr+i,n)
        for i,pos in enumerate(RGB):
            if mask & (1<<i): template[pos:pos+3] = bytes([50]*3)
        self.run(0x2effe,{0x2f002})
        require(self.reg[:2]==[1,36], "LED transfer arguments")
        actual = bytes(self.load(addr+i) for i in range(36))
        require(actual==template,"unexpected changes to RGB frame")


def simulate(data, marker):
    h = Harness(data)
    for i,b in enumerate((16,22,25,15)):
        h.store(0x20007f48+i,b)
    h.store(DISPLAY,0xffffffff,4)
    h.run(0x26994,{0x26998})
    require(not h.load(DISPLAY,4),"reset")
    header = bytes.fromhex("a55afc05ff1016190f16")
    require(h.exchange()==header+marker+bytes(4),"compatibility and marker")
    for bad in [b"",b"K",b"K1",b"K0\x08",b"K1\x01\x00"]+[b"K1"+bytes([n]) for n in range(16,256)]:
        h.exchange(bad)
        require(not h.load(DISPLAY,2),"invalid LED request accepted")
    for mask in range(16):
        h.exchange(marker+bytes([mask]))
        reply = h.exchange()
        require(reply[:12]==header+marker and reply[14:]==bytes([mask,80]),"display ack")
        for already in range(16):
            h.lights(mask,already)
    print("OK  old faders, extension, invalid frames and all 16 LED masks")
    seq = 0
    for active in (True,False):
        for _ in range(12):
            for key in range(11,23):
                h.store(TTL,80 if active else 0)
                seq = (seq+1)&255
                for state in [1,3,4,4,5,2]:
                    if state!=1: h.store(TTL,0 if active else 80)
                    require(h.key(key,state)==(active and key in CUSTOM),"key ownership")
                    require(h.exchange()[12:14]==bytes([key,seq]),"sequence or repeat error")
    print("OK  12 physical codes, press/hold/release, changing host, counter wrap")
    h.exchange(marker+b"\x0f")
    for rem in range(79,-1,-1):
        h.run(0x27d26,{0x269b4})
        require(h.load(TTL)==rem and h.reg[30]==0x27d2a,"timer")
    h.lights(0)
    require(not h.key(CUSTOM[0],1),"did not return to native mode")
    print("OK  timeout restores local LED state and sample handling")


def package_k3(mva,record,table,modified,sites,expected):
    package_image(mva,record,table,modified,sites,expected,"K3")


def package_image(mva,record,table,modified,sites,expected,version):
    require(version in ("K3","K4.1","K5","K6","K7"), "unknown candidate")
    from decrypt import container, image
    payload = image.encrypt_code(modified,record.payload,table)
    rebuilt = container.rebuild(mva,{container.TYPE_CODE:payload})
    parsed = container.parse(rebuilt)
    require(parsed.crc_ok and parsed.record(container.TYPE_CODE).payload == payload,"rebuilt CRC or payload")
    result = image.decrypt_code(parsed.record(container.TYPE_CODE).payload,table)[0]
    require(result==modified and len(rebuilt)==len(BASE.read_bytes()),"container round trip")
    allowed = {i//4 for start,raw in sites.items() for i in range(start,start+len(raw))}
    require(payload[:4]==record.payload[:4]==bytes(4),"flash base")
    changed = {i for i,(a,b) in enumerate(zip(image.code_words(payload)[0],
                                              image.code_words(record.payload)[0])) if a!=b}
    require(changed<=allowed and min(changed)*4>=0x10000,"unrelated change")
    require(len(parsed.records)==len(mva.records) and
            all(a.type==b.type and (a.type==container.TYPE_CODE or a.payload==b.payload)
                for a,b in zip(mva.records,parsed.records)), "non-code section changed")
    require(payload[:4+0x10000]==record.payload[:4+0x10000],"boot area")
    require(binascii.crc_hqx(rebuilt[:-4],0)==parsed.stored_crc,"independent CRC")
    digest = hashlib.sha256(rebuilt).hexdigest()
    require(digest==expected, "unexpected prototype "+digest)
    print(f"OK  {len(sites)} sites, {len(changed)} changed code words, boot and other sections unchanged")
    print(f"Size 0x{len(rebuilt):X}, CRC 0x{parsed.stored_crc:04X}, temp_codeversion 0x{int.from_bytes(payload[0x100bc:0x100c0],'little'):08X}")
    print("SHA256",digest)
    dest = BASE.parents[1] / version / f"SC3_V22_DECK_{version}.MVA"
    dest.parent.mkdir(exist_ok=True)
    if not dest.exists():
        with dest.open("xb") as f: f.write(rebuilt)
    require(dest.read_bytes()==rebuilt,"output differs, original kept")
    print("Verified local candidate",dest)
