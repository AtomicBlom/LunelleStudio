"""The chip's envelope rates from Nuked's own state, against smps2lunelle's formula."""
import sys, subprocess, os
here = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, here)
import smps2lunelle as s
# Built from egprobe.c into out/analysis/stems (see nuked/README.md)
EXE = os.path.join(here, '..', '..', '..', 'out', 'analysis', 'stems', 'egprobe.exe')

def probe(ar=31, d1r=0, d2r=0, d1l=15, rr=15, ks=0, block=4, fnum=644, hold=9, seconds=3):
    out = subprocess.run([EXE] + [str(x) for x in (ar, d1r, d2r, d1l, rr, ks, block, fnum, hold, seconds)], capture_output=True, text=True, check=True).stdout
    return [(float(a), int(b)) for a, b in (l.split() for l in out.splitlines())]

def rate_db(points, lo=64, hi=600):
    """dB per second over the attenuation's run from lo to hi (of 1023)."""
    a = next((t for t, v in points if v >= lo), None); b = next((t for t, v in points if v >= hi), None)
    return (hi - lo) * 96 / 1024 / (b - a) if a is not None and b is not None and b > a else 0.0

kc = s.keycode(261.63)
print('D1R: chip vs formula (dB/s)')
for d1r in (2, 4, 6, 8, 10, 12, 14, 16, 20, 24):
    print(f'  {d1r:2}: {rate_db(probe(d1r=d1r, seconds=20 if d1r < 6 else 4)):8.1f}  {s.db_per_second(s.eff_rate(d1r, 0, kc)):8.1f}')
print('RR: chip vs formula (dB/s)')
for rr in (1, 2, 4, 6, 8, 10, 12, 15):
    pts = probe(rr=rr, d1l=0, hold=0.1, seconds=20 if rr < 3 else 4)
    print(f'  {rr:2}: {rate_db([p for p in pts if p[0] > 0.1]):8.1f}  {s.db_per_second(min(63, 4 * rr + 2 + (kc >> 3))):8.1f}')
print('AR: chip seconds to full vs formula')
for ar in (10, 14, 18, 22, 26, 31):
    pts = probe(ar=ar, seconds=2)
    t = next((t for t, v in pts if v == 0), None)
    print(f'  {ar:2}: {t}  {s.attack_seconds(ar, 0, kc):.3f}')
