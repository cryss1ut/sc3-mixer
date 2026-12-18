"""Offline panel tests shared with the K3 instruction harness."""
from deck_v22 import DISPLAY, TTL, require
from deck_panel import FX, MODE, NOTE, PENDING, POWER, POWER_TAG, RGB_MODE
from check_deck_v22 import Harness, simulate


def exercise(data, marker):
    simulate(data,marker)
    h = Harness(data)

    def poll(local=0):
        h.store(0x20004bf2,local,2)
        h.run(0x27d84,{0x27d88})
        return h.reg[0]

    def dispatch(message):
        h.reg[0] = message
        return h.run(0x1dde0,{0x1dde4,0x1e4ec,0x1e5b0})

    # Verify branch destinations, argument order and stock key-table reuse.
    for key in range(11,23):
        for kind in range(1,6):
            h.reg[6:8] = [key,kind]
            h.run(0x27d3c,{0x27cf0})
            require(h.reg[:2]==[kind,key] and h.reg[30]==0x27d44,"stock key arguments")
            h.run(0x27d44,{0x27d64})
    h.exchange(marker+b"\x05")
    for mode,note,rgb,power in [(27,0,0,0),(28,11,11,1),(24,2,7,0),(0,0,0,255)]:
        for addr,v in zip((MODE,NOTE,RGB_MODE,POWER),(mode,note,rgb,power)):
            h.store(addr,v)
        require(h.exchange(size=20)[14:]==bytes([5,80,mode,note,rgb,power]),"state reply")
    print(f"OK  stock key path and {marker.decode()} state reply")
    tag = POWER_TAG.to_bytes(2,"little")
    for prefix in [marker,tag,b"K1",b"\x00\x00",marker[::-1],tag[::-1]]:
        for value in range(256):
            allowed = (prefix==marker and value in FX) or (prefix==tag and value in [0xcc,0xcd])
            h.store(DISPLAY,0x400d,4)
            h.exchange(prefix+bytes([value]))
            require(h.load(DISPLAY,2)==(0x5000+value if prefix==marker and value<16 else 0x400d),"lease changed")
            require(poll()==(0x7f00+value if allowed else 0),"command filter")
            require(not poll() and not h.load(PENDING),"repeat")
            if allowed:
                for local in (0x7f77,0x7f70,0x7f7a):
                    h.exchange(prefix+bytes([value]))
                    require(poll(local)==local and not poll(),"physical event lost or command deferred")
                h.exchange(prefix+bytes([value]))
                h.store(TTL,0)
                require(not poll() and not h.load(PENDING),"expired")
                for bad in (prefix,prefix+bytes([value,0]),prefix[:1],b""):
                    h.store(TTL,80)
                    h.exchange(bad)
                    require(not poll(),"length not checked")
    print("OK  six command namespaces x 256 bytes, no raw 48V toggle, expiry and panel priority")
    for i in range(65536):
        if i not in (0x7fcc,0x7fcd):
            require(dispatch(i)==0x1dde4 and h.reg[0:2]==[i,0x7f61],"native dispatcher changed")
    for start in range(256):
        for bit in (0,1):
            for ttl in (0,1,80):
                h.store(TTL,ttl)
                h.store(POWER,start)
                chosen = dispatch(0x7fcc+bit)
                require(chosen==(0x1e4ec if ttl and bit==start else 0x1e5b0),"power interlock")
                if chosen==0x1e4ec:
                    # Model completion of the stock 0x7f77 handler.
                    h.store(POWER,1-start)
                    require(dispatch(0x7fcc+bit)==0x1e5b0,"duplicate changes power")
    print("OK  65536 message IDs, 256 power states, delayed/duplicate requests")
