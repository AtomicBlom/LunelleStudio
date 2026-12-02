"""Isolated drum hits, cut from a real stem and ours, a WAV per piece each, for measuring side by side.

Usage: python -I drumcut.py song.asm driver real.wav ours.wav outDir [seconds]
The hits are the DAC channel's, by the song's own data; each kept hit has 250 ms or more before the next.
"""
import sys, os, wave, array, math
here = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, here)
sys.argv, args = sys.argv[:1], sys.argv[1:]
import smps2song as s

src, driver, real_path, ours_path, out = args[0], int(args[1]), args[2], args[3], args[4]
limit = float(args[5]) if len(args) > 5 else 45
os.makedirs(out, exist_ok=True)
text = open(src, encoding='utf-8').read()
items, labels = s.tokens(text, driver)
h = s.header(items, labels)
tps = 60 * h['tempo'] / 256 / h['divider'] if driver == 2 else 60 * (h['tempo'] - 1) / h['tempo'] / h['divider']
dac = s.Channel('dac', 'dac', items, labels, h['dac'], 0, 0, divider=h['divider'])
dac.run()
hits = [(e['tick'] / tps, s.PIECES[driver].get(e['raw'], hex(e['raw']))) for e in s.unroll(dac, 0, int(limit * tps)) if e['raw']]


def read(path):
    w = wave.open(path)
    rate, ch, n = w.getframerate(), w.getnchannels(), w.getnframes()
    a = array.array('h', w.readframes(n))
    return rate, [a[i * ch] / 32768 for i in range(n)]


def onset(x, rate, near):
    """Where a hit really starts, within 60 ms of where it should: the first 2 ms block 20 dB over the one before."""
    lo, hi = max(0, int((near - 0.06) * rate)), min(len(x), int((near + 0.06) * rate))
    blk = max(1, rate // 500)
    best, at = 0, int(near * rate)
    for i in range(lo + blk, hi, blk):
        e0 = sum(v * v for v in x[i - blk:i]) + 1e-12
        e1 = sum(v * v for v in x[i:i + blk]) + 1e-12
        if e1 / e0 > best:
            best, at = e1 / e0, i
    return at


for which, path in (('real', real_path), ('ours', ours_path)):
    rate, x = read(path)
    done = {}
    for k, (t, piece) in enumerate(hits):
        gap = (hits[k + 1][0] - t) if k + 1 < len(hits) else 1
        if gap < (0.18 if piece.startswith('tom') else 0.25) or done.get(piece, 0) >= 3:
            continue
        a = onset(x, rate, t)
        seg = x[a:a + int(min(gap, 0.6) * rate)]
        done[piece] = done.get(piece, 0) + 1
        w = wave.open(os.path.join(out, f'{which}-{piece}-{done[piece]}.wav'), 'wb')
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(rate)
        w.writeframes(array.array('h', (int(max(-1, min(1, v)) * 32767) for v in seg)).tobytes())
        w.close()
    print(which, {p: n for p, n in done.items()})
