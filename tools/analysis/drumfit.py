"""Fits a clean FM drum patch to a console reference: a template's parameters searched (differential evolution), each
generation rendered in one batch by the bench and scored by drumscore.py.

Usage: python drumfit.py refsDir piece template outDir [--gens n] [--pop n] [--bench path/to/Bench.exe] [--seed n]
  template: kick, tom or snare. Writes outDir/<piece>.patch.json (the best), and its score as drumscore would.

The cost is what the ear is asked to judge: the hit after the console's degrade (its spectra and its bands, the attack
counted again), the clean bands as a check that it's right without the degrade, and the low partial's pitch.
"""
import sys, os, json, subprocess, tempfile, time
import numpy as np
from scipy.optimize import differential_evolution

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import drumscore as ds

# --- Templates: each a list of (name, lo, hi, log) and a function from values to a patch ---------------------------

KICK = [('end', 45, 110, True), ('drop', 6, 30, False), ('dropT', 0.01, 0.2, True), ('decay', 0.05, 1.5, True),
        ('fb', 0, 2.0, False), ('modRatio', 0.5, 4, True), ('modIndex', 0, 4, False), ('modDecay', 0.005, 0.3, True),
        ('click', 0, 1.0, False), ('clickDecay', 0.001, 0.02, True), ('grit', 0, 0.3, False), ('gritDecay', 0.02, 0.5, True),
        ('cutoff', 800, 12000, True),
        # The body's swell, where in its cycle it starts, and its 2nd and 3rd harmonics (in phase with it, so the 3rd
        # flattens its tops), the rounder shape a saturated sine has where feedback leans it toward a saw
        ('attack', 0.0003, 0.008, True), ('phase', 0, 1, False), ('h2', 0, 0.5, False), ('h3', 0, 0.4, False)]


def kick(v):
    body_env = f"adsr {v['attack']:.5f} {v['decay']:.4f} 0 {v['decay']:.4f}"
    harm = lambda n: {'name': f'h{n}', 'kind': 'sine', 'fixed': round(v['end'] * n, 2), 'phase': round((v['phase'] * n) % 1, 4),
                      'envelope': body_env}
    return {
        'format': 'lunelle-patch/2',
        'about': 'A kick: a sine swelling in and swept down onto its body, rounded by its harmonics, FM for its edge, a click and grit of noise',
        'operators': [
            {'name': 'edge', 'kind': 'sine', 'fixed': round(v['end'] * v['modRatio'], 2), 'envelope': f"decay {v['modDecay']:.4f}"},
            {'name': 'body', 'kind': 'sine', 'fixed': round(v['end'], 2), 'phase': round(v['phase'], 4), 'envelope': body_env,
             'feedback': round(v['fb'], 3), 'modulatedBy': [{'op': 'edge', 'index': round(v['modIndex'], 3)}]},
            harm(2), harm(3),
            {'name': 'click', 'kind': 'noise', 'envelope': f"decay {v['clickDecay']:.4f}"},
            {'name': 'grit', 'kind': 'noise', 'envelope': f"decay {v['gritDecay']:.4f}"},
        ],
        'out': [{'op': 'body'}, {'op': 'h2', 'level': round(v['h2'], 4)}, {'op': 'h3', 'level': round(v['h3'], 4)},
                {'op': 'click', 'level': round(v['click'], 4)}, {'op': 'grit', 'level': round(v['grit'], 4)}],
        'pitchDrop': {'semitones': round(v['drop'], 3), 'seconds': round(v['dropT'], 4)},
        'filter': {'kind': 'lowPass', 'cutoff': round(v['cutoff'], 1)},
    }


TOM = [('end', 80, 400, True), ('drop', 0, 12, False), ('dropT', 0.01, 0.4, True), ('decay', 0.05, 1.5, True),
       ('fb', 0, 1.5, False), ('over', 1.2, 3.2, False), ('overLevel', 0, 0.8, False), ('overDecay', 0.01, 0.5, True),
       ('modIndex', 0, 3, False), ('modDecay', 0.003, 0.2, True), ('skin', 0, 1.0, False), ('skinDecay', 0.01, 0.4, True),
       ('cutoff', 800, 12000, True)]


def tom(v):
    return {
        'format': 'lunelle-patch/2',
        'about': 'A tom: a head gliding down, an overtone, FM on the strike and skin noise',
        'operators': [
            {'name': 'strike', 'kind': 'sine', 'fixed': round(v['end'] * 1.5, 2), 'envelope': f"decay {v['modDecay']:.4f}"},
            {'name': 'head', 'kind': 'sine', 'fixed': round(v['end'], 2), 'envelope': f"decay {v['decay']:.4f}",
             'feedback': round(v['fb'], 3), 'modulatedBy': [{'op': 'strike', 'index': round(v['modIndex'], 3)}]},
            {'name': 'overtone', 'kind': 'sine', 'fixed': round(v['end'] * v['over'], 2), 'envelope': f"decay {v['overDecay']:.4f}"},
            {'name': 'skin', 'kind': 'noise', 'envelope': f"decay {v['skinDecay']:.4f}"},
        ],
        'out': [{'op': 'head'}, {'op': 'overtone', 'level': round(v['overLevel'], 4)}, {'op': 'skin', 'level': round(v['skin'], 4)}],
        'pitchDrop': {'semitones': round(v['drop'], 3), 'seconds': round(v['dropT'], 4)},
        'filter': {'kind': 'lowPass', 'cutoff': round(v['cutoff'], 1)},
    }


SNARE = [('head', 120, 400, True), ('headDecay', 0.03, 0.6, True), ('headLevel', 0, 1, False), ('over', 1.3, 3.5, False),
         ('overLevel', 0, 0.8, False), ('overDecay', 0.01, 0.3, True), ('drop', 0, 8, False), ('dropT', 0.005, 0.1, True),
         ('noise', 0.2, 1.5, False), ('noiseDecay', 0.05, 0.8, True), ('snap', 0, 1.0, False), ('snapDecay', 0.003, 0.05, True),
         ('cutoff', 1500, 14000, True), ('hp', 40, 2000, True)]


def snare(v):
    return {
        'format': 'lunelle-patch/2',
        'about': 'A snare: a head and its overtone, a snap of noise and the wires ringing on',
        'operators': [
            {'name': 'head', 'kind': 'sine', 'fixed': round(v['head'], 2), 'envelope': f"decay {v['headDecay']:.4f}"},
            {'name': 'overtone', 'kind': 'sine', 'fixed': round(v['head'] * v['over'], 2), 'envelope': f"decay {v['overDecay']:.4f}"},
            {'name': 'snap', 'kind': 'noise', 'envelope': f"decay {v['snapDecay']:.4f}"},
            {'name': 'wires', 'kind': 'noise', 'envelope': f"decay {v['noiseDecay']:.4f}"},
        ],
        'out': [{'op': 'head', 'level': round(v['headLevel'], 4)}, {'op': 'overtone', 'level': round(v['overLevel'], 4)},
                {'op': 'snap', 'level': round(v['snap'], 4)}, {'op': 'wires', 'level': round(v['noise'], 4)}],
        'pitchDrop': {'semitones': round(v['drop'], 3), 'seconds': round(v['dropT'], 4)},
        'filter': {'kind': 'lowPass', 'cutoff': round(v['cutoff'], 1)},
    }


TEMPLATES = {'kick': (KICK, kick), 'tom': (TOM, tom), 'snare': (SNARE, snare)}


def values(spec, x):
    return {n: float(np.exp(u) if log else u) for (n, lo, hi, log), u in zip(spec, x)}


def bounds(spec):
    return [(np.log(lo), np.log(hi)) if log else (lo, hi) for n, lo, hi, log in spec]


# The body's waveform below 1 kHz over 50 ms (0 the same, about 2 unrelated), and the level in the first 20 ms (mean dB
# off): what the spectral measures can't see, a cycle's shape and timing, and a hit that slams in where it should swell
WAVE_WEIGHT, EARLY_WEIGHT = 4.0, 0.5


class Judge:
    def __init__(self, refs, piece):
        meta = json.load(open(os.path.join(refs, 'refs.json')))[piece]
        self.piece, self.rate = piece, meta['rate']
        raw = (np.frombuffer(open(os.path.join(refs, piece + '.u8'), 'rb').read(), np.uint8).astype(float) - 128) / 128
        self.clean, self.console = ds.resample(raw, self.rate, ds.FS), ds.hold(raw, self.rate)
        self.pitched = 'kick' in piece or 'tom' in piece
        self.ref_pitch = ds.pitch_track(self.clean) if self.pitched else None
        self.seconds = len(raw) / self.rate + 0.1

    def cost(self, wav):
        cand, _ = ds.read(wav)
        if not np.isfinite(cand).all() or np.abs(cand).max() < 1e-6:
            return 1e3, None
        c = ds.align(self.clean, cand)
        gain = np.sqrt((self.clean ** 2).mean() / max((c ** 2).mean(), 1e-20))
        c *= gain
        k = ds.align(self.console, ds.degrade(cand * gain, self.rate))
        hi_clean = min(self.rate / 2, ds.FS / 2) * 0.95
        sp, _ = ds.spectral(self.console, k, ds.FS / 2 * 0.95)
        bd, at, *_ = ds.bands(self.console, k, ds.FS / 2 * 0.95)
        cbd, cat, *_ = ds.bands(self.clean, c, hi_clean)
        wave = ds.body_wave(self.clean, c)
        early = float(np.mean(np.abs(ds.early_level(self.clean, c))))
        total = sp + bd + 0.5 * at + 0.5 * cbd + WAVE_WEIGHT * wave + EARLY_WEIGHT * early
        pitch = None
        if self.pitched:
            pc = ds.pitch_track(c)
            ok = ~np.isnan(self.ref_pitch) & ~np.isnan(pc)
            pitch = float(np.mean(np.abs(12 * np.log2(pc[ok] / self.ref_pitch[ok])))) if ok.sum() > 5 else 12.0
            total += 2 * pitch
        return float(total), dict(spectral=sp, bands=bd, attack=at, clean_bands=cbd, wave=wave, early=early, pitch=pitch)


def main():
    args = sys.argv[1:]

    def opt(name, default):
        if name in args:
            i = args.index(name)
            val = args[i + 1]
            del args[i:i + 2]
            return val
        return default
    gens, pop = int(opt('--gens', 40)), int(opt('--pop', 8))
    seed = int(opt('--seed', 1))
    bench = opt('--bench', os.environ.get('DRUM_BENCH', ''))
    refs, piece, template, out = args
    spec, make = TEMPLATES[template]
    judge = Judge(refs, piece)
    work = tempfile.mkdtemp(prefix=f'fit-{piece}-')
    os.makedirs(out, exist_ok=True)
    best = {'cost': np.inf}
    gen = [0]
    t0 = time.time()

    def evaluate(xs):
        xs = np.atleast_2d(xs.T)
        lines, paths = [], []
        for i, x in enumerate(xs):
            p = os.path.join(work, f'{gen[0]}-{i}.patch.json')
            w = os.path.join(work, f'{gen[0]}-{i}.wav')
            json.dump(make(values(spec, x)), open(p, 'w'))
            lines.append(f'{p}\t{w}\t{judge.seconds:.3f}')
            paths.append(w)
        listfile = os.path.join(work, 'batch.txt')
        open(listfile, 'w').write('\n'.join(lines))
        r = subprocess.run([bench, 'batch', listfile], capture_output=True, text=True)
        if r.stdout.strip():
            print(r.stdout.strip()[:500])
        costs = []
        for x, w in zip(xs, paths):
            c, parts = judge.cost(w) if os.path.exists(w) else (1e3, None)
            costs.append(c)
            if c < best['cost']:
                best.update(cost=c, x=x.copy(), parts=parts)
            if os.path.exists(w):
                os.remove(w)
        gen[0] += 1
        parts = best.get('parts') or {}
        print(f"gen {gen[0]:3}  best {best['cost']:6.2f}  " + '  '.join(f'{k} {v:.2f}' for k, v in parts.items() if v is not None)
              + f'  ({time.time() - t0:.0f}s)', flush=True)
        return np.array(costs)

    differential_evolution(evaluate, bounds(spec), vectorized=True, updating='deferred', popsize=pop, maxiter=gens,
                           seed=seed, tol=1e-4, polish=False, mutation=(0.5, 1.0), recombination=0.7)
    patch = make(values(spec, best['x']))
    path = os.path.join(out, f'{piece}.patch.json')
    json.dump(patch, open(path, 'w'), indent=1)
    json.dump(dict(cost=best['cost'], parts=best['parts'], values=values(spec, best['x'])),
              open(os.path.join(out, f'{piece}.fit.json'), 'w'), indent=1)
    print(path)


if __name__ == '__main__':
    main()
