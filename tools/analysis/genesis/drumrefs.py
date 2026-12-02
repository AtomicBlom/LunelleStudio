"""Usage: python drumrefs.py ripsDir outDir  (needs numpy and scipy).
  ripsDir: VGM rips of the games' music, laid out as RIPS below names them (each game's pack in its own folder).
Reference drum hits from the rips: each piece's bytes, at each rate it plays, as WAVs.
  <game>-<piece>.console.wav  the bytes held until the next (zero-order hold), at 48 kHz: what the DAC puts out
  <game>-<piece>.clean.wav    the bytes upsampled band-limited to 48 kHz: the drum without the console's images
  <game>-<piece>.u8           the bytes themselves; refs.json their rates"""
import sys, os, json, numpy as np, wave
from scipy.signal import resample_poly
from fractions import Fraction
sys.path.insert(0, os.path.dirname(__file__))
from vgmdac import dac_writes
from vgmhits import hits

RIPS = {'hcz1': 'Sonic the Hedgehog 3 and Knuckles/Sonic 3 & Knuckles - Hydrocity Zone 1.vgz',
        'hcz2': 'Sonic the Hedgehog 3 and Knuckles/Sonic 3 & Knuckles - Hydrocity Zone 2.vgz',
        'ghz': 'Sonic the Hedgehog/Sonic the Hedgehog - Green Hill Zone.vgz',
        'ehz': 'Sonic the Hedgehog 2/Sonic the Hedgehog 2 - 03 - Emerald Hill Zone.vgz'}
# (game, piece): (rip, bank start, length, [(rip, head, rate band)...] whose hits give its rate)
PIECES = {
    ('s3', 'kick'):      ('hcz1', 974, 1438, [('hcz1', 974, None), ('hcz1', 1468, None), ('hcz2', 3836, None)]),
    ('s3', 'snare'):     ('hcz2', 0, 3836, [('hcz2', 0, None), ('hcz1', 2412, None)]),
    ('s3', 'tom-high'):  ('hcz2', 5186, 1120, [('hcz2', 5186, (9000, 10500)), ('hcz1', 5274, (9000, 10500))]),
    ('s3', 'tom-mid'):   ('hcz2', 5186, 1120, [('hcz2', 5186, (7200, 8400)), ('hcz1', 7461, (7200, 8400))]),
    ('s3', 'tom-low'):   ('hcz2', 5186, 1120, [('hcz2', 5186, (6100, 7100)), ('hcz1', 5274, (6100, 7100))]),
    ('s3', 'tom-floor'): ('hcz2', 5186, 1120, [('hcz2', 5186, (5000, 6000))]),
    ('s1', 'kick'):      ('ghz', 0, 5380, [('ghz', 0, (7000, 9000))]),
    ('s1', 'snare'):     ('ghz', 5381, 3808, [('ghz', 5381, None), ('ghz', 9189, None)]),
    ('s2', 'kick'):      ('ehz', 421, 1319, [('ehz', 421, None)]),
    ('s2', 'snare'):     ('ehz', 6303, 3654, [('ehz', 6303, None)]),
    ('s2', 'tom-mid'):   ('ehz', 1740, 3192, [('ehz', 1740, (18500, 21000)), ('ehz', 4932, (18500, 21000))]),
    ('s2', 'tom-floor'): ('ehz', 1740, 3192, [('ehz', 1740, (13000, 15000)), ('ehz', 4932, (13000, 15000))]),
}
G, OUT = os.path.join(sys.argv[1], ''), sys.argv[2]
os.makedirs(OUT, exist_ok=True)
banks, hitsof = {}, {}
for k, f in RIPS.items():
    banks[k] = dac_writes(G + f, 1)[1]
    hitsof[k] = hits(G + f, 120)[0]

def write(path, x, rate):
    y = np.clip(np.round(x * 32767), -32768, 32767).astype('<i2')
    with wave.open(path, 'wb') as w:
        w.setnchannels(1); w.setsampwidth(2); w.setframerate(rate); w.writeframes(y.tobytes())

manifest = {}
for (game, piece), (rip, start, n, sources) in PIECES.items():
    rates = [h['rate'] for r, head, band in sources for h in hitsof[r]
             if h['head'] == head and (band is None or band[0] <= h['rate'] <= band[1])]
    rate = float(np.median(rates))
    data = banks[rip][start:start + n]
    x = (np.frombuffer(data, np.uint8).astype(float) - 128) / 128
    name = f'{game}-{piece}'
    open(os.path.join(OUT, name + '.u8'), 'wb').write(data)
    # console: zero-order hold onto 48 kHz
    t = np.arange(int(len(x) / rate * 48000)) / 48000
    write(os.path.join(OUT, name + '.console.wav'), x[np.minimum((t * rate).astype(int), len(x) - 1)], 48000)
    fr = Fraction(48000 / rate).limit_denominator(2000)
    write(os.path.join(OUT, name + '.clean.wav'), resample_poly(x, fr.numerator, fr.denominator, window=('kaiser', 10.0)), 48000)
    manifest[name] = dict(rate=round(rate, 1), rate_spread=round(float(np.std(rates)), 1), hits=len(rates), bytes=n,
                          ms=round(1000 * n / rate, 1), rip=rip, bank=start)
    print(f'{name:14} {rate:8.0f} Hz (sd {np.std(rates):5.0f}, {len(rates):3} hits)  {n:5} bytes  {1000*n/rate:6.1f} ms')
json.dump(manifest, open(os.path.join(OUT, 'refs.json'), 'w'), indent=1)
