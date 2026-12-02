"""The DAC channel of a VGM as a list of (time in samples at 44100, value 0..255) writes, from data-block (0x8n) or direct (0x52 2A) writes."""
import gzip, struct, sys, collections

def load(path):
    raw = open(path, 'rb').read()
    if raw[:2] == b'\x1f\x8b':
        raw = gzip.decompress(raw)
    return raw

def dac_writes(path, limit_s=None):
    d = load(path)
    ver = struct.unpack_from('<I', d, 8)[0]
    off = 0x34 + struct.unpack_from('<I', d, 0x34)[0] if ver >= 0x150 else 0x40
    loop = struct.unpack_from('<I', d, 0x1C)[0]
    t, i, bank, ptr = 0, off, bytearray(), 0
    writes, other = [], collections.Counter()
    dac_on = []
    end = limit_s * 44100 if limit_s else None
    while i < len(d):
        c = d[i]
        if end and t > end: break
        if c == 0x66: break
        elif c == 0x67:
            typ, size = d[i+2], struct.unpack_from('<I', d, i+3)[0]
            if typ == 0: bank += d[i+7:i+7+size]
            i += 7 + size; continue
        elif c == 0xE0:
            ptr = struct.unpack_from('<I', d, i+1)[0]; i += 5; continue
        elif 0x80 <= c <= 0x8F:
            writes.append((t, bank[ptr] if ptr < len(bank) else 128, ptr)); ptr += 1; t += c & 15; i += 1; continue
        elif c == 0x52:
            if d[i+1] == 0x2A: writes.append((t, d[i+2], None))
            elif d[i+1] == 0x2B: dac_on.append((t, d[i+2] >> 7))
            i += 3; continue
        elif c == 0x53 or c == 0x50 and False: i += 3 if c == 0x53 else 2; continue
        elif c == 0x50: i += 2; continue
        elif c == 0x61: t += struct.unpack_from('<H', d, i+1)[0]; i += 3; continue
        elif c == 0x62: t += 735; i += 1; continue
        elif c == 0x63: t += 882; i += 1; continue
        elif 0x70 <= c <= 0x7F: t += (c & 15) + 1; i += 1; continue
        elif 0x90 <= c <= 0x95:
            other[hex(c)] += 1; i += {0x90:5,0x91:5,0x92:6,0x93:11,0x94:2,0x95:5}[c]; continue
        elif 0x30 <= c <= 0x3F: i += 2; continue
        elif 0x40 <= c <= 0x4E or 0x51 <= c <= 0x5F or 0xA0 <= c <= 0xBF: i += 3; continue
        elif 0xC0 <= c <= 0xDF: i += 4; continue
        elif 0xE1 <= c <= 0xFF: i += 5; continue
        else: other[hex(c)] += 1; i += 1
    return writes, bytes(bank), dac_on, other

if __name__ == '__main__':
    w, bank, on, other = dac_writes(sys.argv[1], 60)
    print('writes', len(w), 'bank', len(bank), 'dac on/off', len(on), 'other', dict(other))
    print('first', w[:5])
