import struct, sys

def chunks(data, off, end):
    while off < end:
        cid = data[off:off+4].decode('latin1'); size = struct.unpack('<I', data[off+4:off+8])[0]
        yield cid, off+8, size
        off += 8 + size + (size & 1)

path = sys.argv[1]
data = open(path, 'rb').read()
assert data[:4] == b'RIFF' and data[8:12] == b'sfbk'
lists = {}
for cid, o, s in chunks(data, 12, len(data)):
    if cid == 'LIST':
        lists[data[o:o+4].decode()] = (o+4, o+s)

info = {}
for cid, o, s in chunks(data, *lists['INFO']):
    info[cid] = data[o:o+s].rstrip(b'\0').decode('latin1', 'replace')
print('INFO', info)

pdta = {}
for cid, o, s in chunks(data, *lists['pdta']):
    pdta[cid] = data[o:o+s]

def recs(name, fmt):
    sz = struct.calcsize(fmt); b = pdta[name]
    return [struct.unpack(fmt, b[i:i+sz]) for i in range(0, len(b), sz)]

phdr = recs('phdr', '<20sHHHIII')
pbag = recs('pbag', '<HH'); pgen = recs('pgen', '<HH')
inst = recs('inst', '<20sH'); ibag = recs('ibag', '<HH'); igen = recs('igen', '<Hh')
shdr = recs('shdr', '<20sIIIIIBbHH')
nm = lambda b: b.split(b'\0')[0].decode('latin1')

print('presets', len(phdr)-1, 'instruments', len(inst)-1, 'samples', len(shdr)-1)
for i in range(len(phdr)-1):
    n, prog, bank, bagi = nm(phdr[i][0]), phdr[i][1], phdr[i][2], phdr[i][3]
    insts = []
    for b in range(bagi, phdr[i+1][3]):
        for g in range(pbag[b][0], pbag[b+1][0]):
            if pgen[g][0] == 41: insts.append(nm(inst[pgen[g][1]][0]))
    print(f'P {bank:3}:{prog:3} {n:20} -> {insts}')

mode = sys.argv[2] if len(sys.argv) > 2 else ''
if mode == 'inst':
    for i in range(len(inst)-1):
        zones = []
        for b in range(inst[i][1], inst[i+1][1]):
            z = {}
            for g in range(ibag[b][0], ibag[b+1][0]):
                op, amt = igen[g]
                if op == 53: z['s'] = nm(shdr[amt][0])
                elif op == 43: z['key'] = (amt & 0xff, (amt >> 8) & 0xff)
                elif op == 58: z['root'] = amt
                elif op == 54: z['loop'] = amt
                else: z[op] = amt
            zones.append(z)
        print('I', nm(inst[i][0]), zones)
if mode == 'samples':
    for s in shdr[:-1]:
        n, st, en, ls, le, rate, pitch, corr, link, typ = s
        print(f'S {nm(n):22} len={en-st:7} loop={ls-st}-{le-st} rate={rate} root={pitch} corr={corr} type={typ}')
if mode == 'extract':
    import re, wave, os
    pat = re.compile(sys.argv[3]); out = sys.argv[4]; os.makedirs(out, exist_ok=True)
    so, ss = None, None
    for cid, o, s in chunks(data, *lists['sdta']):
        if cid == 'smpl': so = o
    for s in shdr[:-1]:
        n = nm(s[0])
        if not pat.search(n): continue
        st, en, rate = s[1], s[2], s[5]
        w = wave.open(os.path.join(out, n + '.wav'), 'wb'); w.setnchannels(1); w.setsampwidth(2); w.setframerate(rate)
        w.writeframes(data[so + st*2: so + en*2]); w.close()
        print('wrote', n, en - st, rate, 'root', s[6])
