"""DAC hits as the console played them: runs split where the bank pointer jumps, quiet tails stored apart joined back,
and runs cut where a loud head (a sample's start) begins."""
import sys, os, collections, numpy as np
sys.path.insert(0, os.path.dirname(__file__))
from vgmdac import dac_writes

def peak(bank, s, n=48):
    x = np.frombuffer(bank[s:s+n], np.uint8).astype(int) - 128
    return int(np.abs(x).max()) if len(x) else 0

def hits(path, limit_s=None):
    w, bank, _, _ = dac_writes(path, limit_s)
    w = [x for x in w if x[0] > 0 and x[2] is not None]   # the logger's pre-roll dump at t=0, and direct writes
    segs, cur = [], []
    for x in w:
        if cur and (x[2] != cur[-1][2] + 1 or x[0] - cur[-1][0] > 882):
            segs.append(cur); cur = []
        cur.append(x)
    if cur: segs.append(cur)
    heads = {s[0][2] for s in segs if peak(bank, s[0][2]) > 40}
    # cut at heads inside runs
    cut = []
    for s in segs:
        part = [s[0]]
        for x in s[1:]:
            if x[2] in heads: cut.append(part); part = []
            part.append(x)
        cut.append(part)
    # join quiet tails that follow without a gap
    out = []
    for s in cut:
        if out and s[0][2] not in heads and s[0][0] - out[-1][-1][0] <= 6:
            out[-1] = out[-1] + s
        else: out.append(s)
    res = []
    for h in out:
        if len(h) < 40 or h[0][2] not in heads: continue
        span = h[-1][0] - h[0][0]
        res.append(dict(t=h[0][0] / 44100, head=h[0][2], n=len(h), rate=44100 * (len(h) - 1) / max(1, span),
                        data=bytes(x[1] for x in h), gap_end=h[-1][0]))
    # did each hit end on its own, or was it cut by the next?
    for a, b in zip(res, res[1:]): a['cut'] = b['t'] * 44100 - a['gap_end'] <= 6
    if res: res[-1]['cut'] = False
    return res, bank

if __name__ == '__main__':
    hs, bank = hits(sys.argv[1], float(sys.argv[2]))
    g = collections.defaultdict(list)
    for h in hs: g[h['head']].append(h)
    for head, lst in sorted(g.items(), key=lambda kv: min(h['t'] for h in kv[1])):
        whole = [h for h in lst if not h['cut']]
        rates = sorted(h['rate'] for h in lst)
        cl = [[rates[0]]]
        for r in rates[1:]: (cl[-1].append(r) if r / np.median(cl[-1]) < 1.06 else cl.append([r]))
        print(f"head {head:6} hits {len(lst):3} (whole {len(whole):3}) full len {max((h['n'] for h in whole), default=0):5} first {min(h['t'] for h in lst):6.2f}s  rates " +
              ', '.join(f'{np.median(c):.0f} x{len(c)}' for c in cl))
