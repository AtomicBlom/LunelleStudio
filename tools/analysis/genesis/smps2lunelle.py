"""SMPS2ASM FM voices -> lunelle-patch/2 JSON, from the YM2612's own arithmetic.

Usage: python -I smps2lunelle.py voices.asm outdir prefix [--index=4]
"""
import json, math, os, re, sys

INDEX = float(next((a.split('=')[1] for a in sys.argv if a.startswith('--index=')), 8))
FB_SHIFT = float(next((a.split('=')[1] for a in sys.argv if a.startswith('--fb=')), 5))
FS = 7670453 / 144          # the chip's sample rate (NTSC)
EG_HZ = FS / 3              # the envelope generator ticks every third sample
DB_PER_UNIT = 96 / 1024     # attenuation is 10 bits over 96 dB

AVG_LOW = [0.5, 0.625, 0.75, 0.875]


def inc_per_tick(r):
    """Mean attenuation units per EG tick at effective rate r (0..63), from MAME's eg_inc/eg_rate_shift tables."""
    if r < 2:
        return 0.0
    if r < 48:
        return AVG_LOW[r & 3] / (1 << (11 - (r >> 2)))
    if r >= 60:
        return 8.0
    return (1 << ((r >> 2) - 12)) * (1 + 0.25 * (r & 3))


def keycode(hz):
    """Block and the top fnum bits, as the chip derives them for rate scaling and detune."""
    # SMPS's own table keeps fnum between 0x284 and 0x4C3 and moves the block an octave at a time
    x = hz * (1 << 20) / FS      # fnum * 2^(block-1)
    for block in range(8):
        fnum = int(x * 2 / (1 << block))
        if fnum < 1250:
            break
    fnum = min(fnum, 2047)
    b10, b9, b8, b7 = (fnum >> 10) & 1, (fnum >> 9) & 1, (fnum >> 8) & 1, (fnum >> 7) & 1
    n3 = (b10 & (b9 | b8 | b7)) | ((1 - b10) & b9 & b8 & b7)
    return (block << 2) | (b10 << 1) | n3


def eff_rate(rate5, ks, kc):
    if rate5 == 0:
        return 0
    return min(63, 2 * rate5 + (kc >> (3 - ks)))


def db_per_second(r):
    return inc_per_tick(r) * EG_HZ * DB_PER_UNIT


def attack_seconds(ar, ks, kc):
    r = eff_rate(ar, ks, kc)
    if r >= 62:
        return 0.0005
    if r < 2:
        return None  # never attacks: silent operator
    # vol += (~vol * inc) >> 4, simulated with the real per-tick pattern averaged
    shift = 11 - (r >> 2) if r < 48 else 0
    # increment pattern per update (MAME rows), averaged per update rather than per tick
    if r < 48:
        rows = [[0,1,0,1,0,1,0,1],[0,1,0,1,1,1,0,1],[0,1,1,1,0,1,1,1],[0,1,1,1,1,1,1,1]]
        pattern = rows[r & 3]
    else:
        base = 1 << ((r >> 2) - 12)
        rows = [[1,1,1,1,1,1,1,1],[1,1,1,2,1,1,1,2],[1,2,1,2,1,2,1,2],[1,2,2,2,1,2,2,2]]
        pattern = [v * base for v in rows[r & 3]] if r < 60 else [8] * 8
    vol, ticks, step = 1023, 0, 0
    while vol > 0 and ticks < 10_000_000:
        ticks += 1 << shift
        inc = pattern[step & 7]; step += 1
        vol += ((~vol) * inc) >> 4
    return ticks / EG_HZ


def seconds_for_60db(r):
    d = db_per_second(r)
    return None if d == 0 else 60.0 / d


def ratio_of(mul):
    return 0.5 if mul == 0 else float(mul)


DT_TAB = {
    1: [0,0,0,0,1,1,1,1,1,1,1,1,2,2,2,2,2,3,3,3,4,4,4,5,5,6,6,7,8,8,8,8],
    2: [1,1,1,1,2,2,2,2,2,3,3,3,4,4,4,5,5,6,6,7,8,8,9,10,11,12,13,14,16,16,16,16],
    3: [2,2,2,2,2,3,3,3,4,4,4,5,5,6,6,7,8,8,9,10,11,12,13,14,16,17,19,20,22,22,22,22],
}


def detune_cents(dt, kc, hz):
    if dt in (0, 4):
        return 0.0
    sign = 1 if dt < 4 else -1
    dhz = DT_TAB[dt & 3][min(kc, 31)] * FS / (1 << 20)
    return sign * 1200 * math.log2((hz + dhz) / hz) if sign > 0 else -1200 * math.log2(hz / max(hz - dhz, 1e-3))


# Which slot each algorithm feeds from which; carriers. Slots S1..S4, S1 has the feedback.
ALGORITHMS = {
    0: ({2: [1], 3: [2], 4: [3]}, [4]),
    1: ({3: [1, 2], 4: [3]}, [4]),
    2: ({3: [2], 4: [1, 3]}, [4]),
    3: ({2: [1], 4: [2, 3]}, [4]),
    4: ({2: [1], 4: [3]}, [2, 4]),
    5: ({2: [1], 3: [1], 4: [1]}, [2, 3, 4]),
    6: ({2: [1]}, [2, 3, 4]),
    7: ({}, [1, 2, 3, 4]),
}

# SMPS2ASM's op1..op4 arguments are slots S4, S3, S2, S1 (its TL carrier masks show it: op1 is always a carrier,
# op4 only in algorithm 7)
ARG_TO_SLOT = {0: 4, 1: 3, 2: 2, 3: 1}


def parse(text):
    voices, cur = [], None
    for line in text.splitlines():
        m = re.match(r'\s*;\s*Voice \$([0-9A-Fa-f]+)', line)
        if m:
            cur = {'id': int(m.group(1), 16)}; voices.append(cur); continue
        m = re.match(r'\s*(smpsVc\w+)\s+(.*)', line)
        if m and cur is not None:
            vals = [int(v.strip().lstrip('$'), 16) for v in m.group(2).split(';')[0].split(',') if v.strip()]
            cur[m.group(1)[6:]] = vals
    return voices


def convert(v, name, fall=False, hz=261.63):
    kc = keycode(hz)
    alg, fb = v['Algorithm'][0], v['Feedback'][0]
    feeds, carriers = ALGORITHMS[alg]
    slot = {}
    for arg in range(4):
        s = ARG_TO_SLOT[arg]
        slot[s] = {k: v[k][arg] for k in ('Detune', 'CoarseFreq', 'RateScale', 'AttackRate', 'DecayRate1', 'DecayRate2',
                                          'DecayLevel', 'ReleaseRate', 'TotalLevel')}
    ops, notes = [], []
    for s in (1, 2, 3, 4):
        o = slot[s]
        tl = o['TotalLevel'] & 0x7F
        ks = o['RateScale']
        attack = attack_seconds(o['AttackRate'], ks, kc)
        d1 = seconds_for_60db(eff_rate(o['DecayRate1'], ks, kc))
        d2 = seconds_for_60db(eff_rate(o['DecayRate2'], ks, kc))
        rr = seconds_for_60db(min(63, 4 * o['ReleaseRate'] + 2 + (kc >> (3 - ks))))
        sl_db = 93.0 if o['DecayLevel'] == 15 else 3.0 * o['DecayLevel']
        if attack is None:
            notes.append(f'S{s} never attacks')
            attack = 10.0
        if sl_db == 0:
            # No first decay to speak of: it holds at full, or falls at D2R
            decay1, sustain = 0.0005, 1.0
        else:
            decay1 = d1 if d1 is not None else 1e4
            sustain = 0.0 if sl_db >= 90 else 10 ** (-sl_db / 20)
            if d1 is None:
                sustain = 1.0  # D1R 0: never reaches the decay level
        # The chip's own shape: a steady fall in dB to D1L, then on at D2R while held
        env = f'adsr {attack:.4g} {decay1:.4g} {sustain:.4g} {rr:.4g}' + (f' fall {d2:.4g}' if d2 else '') + ' steady'
        op = {'name': f's{s}', 'kind': 'sine', 'ratio': ratio_of(o['CoarseFreq']), 'envelope': env,
              'level': round(10 ** (-0.75 * tl / 20), 4)}
        cents = detune_cents(o['Detune'], kc, hz)
        if abs(cents) > 0.05:
            op['detune'] = round(cents, 2)
        if s == 1 and fb:
            op['feedback'] = round(math.pi * 2 ** (fb - FB_SHIFT), 4)
        if s in feeds:
            op['modulatedBy'] = [{'op': f's{m}', 'index': round(INDEX * math.pi, 4)} for m in feeds[s]]
        share = 1 - 2 ** (-(4 >> (3 - ks)) / 4) if ks else 1 - 2 ** (-0.125)
        op['keyDecay'] = round(share, 3)
        if op['ratio'] == 1.0:
            del op['ratio']
        ops.append(op)
    # A voice whose lowest carrier is at MUL 0.5 sounds an octave below the note it's given; the songs play it up one.
    # A patch sounds at its note, so the whole voice goes up an octave (the SF2 recordings are rooted the same way)
    lowest = min(slot[c]['CoarseFreq'] for c in carriers)
    if lowest == 0:
        for op in ops:
            op['ratio'] = op.get('ratio', 1.0) * 2
            if op['ratio'] == 1.0:
                del op['ratio']
    patch = {
        'format': 'lunelle-patch/2',
        'about': f'Converted from an SMPS voice: algorithm {alg}, feedback {fb}' + (f' ({"; ".join(notes)})' if notes else ''),
        'operators': ops,
        'out': [{'op': f's{c}'} for c in carriers],
    }
    return patch


if __name__ == '__main__':
    src, out, prefix = sys.argv[1], sys.argv[2], sys.argv[3]
    fall = '--fall' in sys.argv
    os.makedirs(out, exist_ok=True)
    for v in parse(open(src).read()):
        p = convert(v, f'{prefix}-{v["id"]:02x}', fall)
        path = os.path.join(out, f'{prefix}-{v["id"]:02x}.patch.json')
        open(path, 'w').write(json.dumps(p, indent=1))
        print(path, '|', p['about'])
        for o in p['operators']:
            print('   ', o['name'], o.get('ratio', 1), o['envelope'], 'L', o['level'], 'fb', o.get('feedback', ''))
