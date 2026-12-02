"""How close a synthesised drum hit is to the console's, clean and after the console's degrade.

Usage: python drumscore.py refsDir piece candidate.wav [outPrefix] [--lowpass hz]
  piece: a name in refsDir/refs.json, e.g. s3-snare. Needs numpy, scipy (and matplotlib for the picture).

Both are judged over the reference's length only: the console's samples end hard, so the candidate is cut where the
reference ends and may ring on past it. The candidate is aligned to the reference's onset and matched in level (the
level it was off by is reported; a kit's gainDb sets it).

  clean:   the candidate against the reference's bytes upsampled band-limited; only below the reference's Nyquist,
           since above it the reference has nothing of the drum
  console: the candidate degraded as the console plays a sample (band-limited to the reference's rate, 8-bit, each
           value held), against the reference's bytes held the same way

Scores (lower is closer):
  spectral  multi-resolution log spectra (2.7, 11 and 43 ms windows, 48 mel bands), mean dB apart
  bands     16 bands' envelopes every 2 ms, mean dB apart where the reference sounds (within 50 dB of its loudest)
  attack    the bands over the first 20 ms only
  pitch     the low partial's frequency over time (kick and toms), semitones apart on average
"""
import sys, os, json, wave
import numpy as np
from fractions import Fraction
from scipy.signal import resample_poly, stft, butter, sosfilt

FS = 48000


def read(path):
    with wave.open(path) as w:
        rate, ch, width, n = w.getframerate(), w.getnchannels(), w.getsampwidth(), w.getnframes()
        raw = w.readframes(n)
    x = np.frombuffer(raw, '<i2' if width == 2 else np.uint8).astype(float)
    x = (x / 32768) if width == 2 else (x - 128) / 128
    x = x.reshape(-1, ch).mean(axis=1)
    return resample(x, rate, FS), FS


def resample(x, src, dst):
    if abs(src - dst) < 1e-6:
        return x
    fr = Fraction(dst / src).limit_denominator(4000)
    return resample_poly(x, fr.numerator, fr.denominator, window=('kaiser', 10.0))


def hold(x, rate):
    """Values at `rate` held until the next, onto FS."""
    t = np.arange(int(len(x) / rate * FS)) / FS
    return x[np.minimum((t * rate).astype(int), len(x) - 1)]


def degrade(x, rate, lowpass=None):
    """As the console plays a sample: band-limited to its rate, 8-bit, each value held (then the output filter)."""
    y = resample(x, FS, rate)
    y = (np.clip(np.round(y * 128), -128, 127)) / 128
    y = hold(y, rate)
    return sosfilt(butter(2, lowpass, fs=FS, output='sos'), y) if lowpass else y


def onset(x):
    env = np.abs(x)
    return int(np.argmax(env > 0.1 * env.max()))


def align(ref, cand):
    """The candidate from its onset, nudged to the reference's by cross-correlation within 3 ms, cut to its length."""
    r0, c0 = onset(ref), onset(cand)
    w = int(0.03 * FS)
    a = ref[r0:r0 + w]
    best, lag = -1, 0
    for d in range(-int(0.003 * FS), int(0.003 * FS) + 1):
        s = c0 + d
        if s < 0 or s + w > len(cand):
            continue
        b = cand[s:s + w]
        c = np.dot(a, b) / (np.linalg.norm(a) * np.linalg.norm(b) + 1e-12)
        if c > best:
            best, lag = c, d
    start = c0 + lag - r0
    out = np.zeros(len(ref))
    src = cand[max(0, start):max(0, start) + len(ref) - max(0, -start)]
    out[max(0, -start):max(0, -start) + len(src)] = src
    return out


def mel_bank(n_fft, bands, lo, hi):
    mel = lambda f: 2595 * np.log10(1 + f / 700)
    inv = lambda m: 700 * (10 ** (m / 2595) - 1)
    edges = inv(np.linspace(mel(lo), mel(hi), bands + 2))
    freqs = np.fft.rfftfreq(n_fft, 1 / FS)
    bank = np.zeros((bands, len(freqs)))
    for i in range(bands):
        a, c, b = edges[i], edges[i + 1], edges[i + 2]
        bank[i] = np.clip(np.minimum((freqs - a) / (c - a), (b - freqs) / (b - c)), 0, None)
        if bank[i].sum() == 0:
            bank[i, np.argmin(np.abs(freqs - c))] = 1
    return bank


def db(x, floor):
    return 10 * np.log10(np.maximum(x, floor))


def spectral(ref, cand, hi):
    out = []
    for n in (128, 512, 2048):
        _, _, R = stft(ref, FS, nperseg=n, noverlap=n * 3 // 4, boundary=None)
        _, _, C = stft(cand, FS, nperseg=n, noverlap=n * 3 // 4, boundary=None)
        bank = mel_bank(n, 48 if n > 128 else 24, 40, hi)
        r, c = bank @ np.abs(R) ** 2, bank @ np.abs(C) ** 2
        floor = r.max() * 1e-6
        rd, cd = db(r, floor), db(c, floor)
        sounds = rd > db(np.array(r.max()), 1e-30) - 50
        out.append(np.abs(rd - cd)[sounds].mean())
    return float(np.mean(out)), out


def band_env(x, hi, hop_ms=2):
    """16 bands (mel-spaced, 40 Hz to hi), their power every hop_ms, from a 5.3 ms window."""
    n = 256
    hop = int(FS * hop_ms / 1000)
    _, _, X = stft(x, FS, nperseg=n, noverlap=n - hop, boundary=None)
    return mel_bank(n, 16, 40, hi) @ np.abs(X) ** 2


def bands(ref, cand, hi):
    r, c = band_env(ref, hi), band_env(cand, hi)
    floor = r.max() * 1e-5
    rd, cd = db(r, floor), db(c, floor)
    # Over the floor itself (in power): the floor is the gate, so silence sat exactly on a dB gate, in or out by a bit
    sounds = r > floor
    err = cd - rd
    first = np.zeros_like(sounds)
    first[:, :10] = True
    return float(np.abs(err)[sounds].mean()), float(np.abs(err)[sounds & first].mean()), rd, cd, err


def pitch_track(x, cutoff=None):
    """The low partial's frequency every ms, cycle by cycle: the hit low-passed (zero phase) above its fundamental,
    each upward zero crossing timed between samples, a cycle's frequency the inverse of its period. NaN where the low
    partial is under 1% of its peak or no cycle spans the ms."""
    from scipy.signal import sosfiltfilt
    if cutoff is None:
        # Above the strongest low partial at the start, so the first cycles, the fastest, pass
        n = min(len(x), int(0.03 * FS))
        f = np.fft.rfftfreq(1 << 15, 1 / FS)
        m = np.abs(np.fft.rfft(x[:n] * np.hanning(n), 1 << 15))
        band = (f > 40) & (f < 600)
        cutoff = min(1.8 * f[band][np.argmax(m[band])], 900)
    y = sosfiltfilt(butter(4, cutoff, fs=FS, output='sos'), x)
    s = np.nonzero((y[:-1] < 0) & (y[1:] >= 0))[0]
    cross = s + y[s] / (y[s] - y[s + 1])
    ms = np.arange(int(len(x) / FS * 1000))
    track = np.full(len(ms), np.nan)
    if len(cross) < 2:
        return track
    peak = np.abs(y).max()
    mids, freqs = (cross[:-1] + cross[1:]) / 2, FS / np.diff(cross)
    for i, (a, b) in enumerate(zip(cross[:-1], cross[1:])):
        if np.abs(y[int(a):int(b) + 1]).max() < 0.01 * peak:
            freqs[i] = np.nan
    t = ms * FS / 1000
    inside = (t >= mids[0]) & (t <= mids[-1])
    track[inside] = np.interp(t[inside], mids, freqs)
    return track


def body_wave(ref, cand, cutoff=1000, ms=50):
    """How far the body's waveform is from the reference's over its first ms: both low-passed (zero phase) below cutoff,
    so the tone is left and most noise isn't, and the error's energy over the reference's. 0 is the same wave, about 2
    an unrelated one of the same level, 1 silence. Phase-sensitive, as the spectral measures aren't: it sees a cycle's
    shape and when it falls."""
    from scipy.signal import sosfiltfilt
    lp = butter(4, cutoff, fs=FS, output='sos')
    r, c = sosfiltfilt(lp, ref), sosfiltfilt(lp, cand)
    s = slice(onset(ref), onset(ref) + int(ms * FS / 1000))
    return float(((c[s] - r[s]) ** 2).sum() / max((r[s] ** 2).sum(), 1e-20))


EARLY = ((0, 2), (2, 5), (5, 10), (10, 20))


def early_level(ref, cand):
    """The candidate's level against the reference's (dB, RMS) in each stretch of EARLY ms from the onset: a hit that
    slams in where the reference swells, or the other way round."""
    r0 = onset(ref)
    rms = lambda x, a, b: np.sqrt((x[r0 + int(a * FS / 1000):r0 + int(b * FS / 1000)] ** 2).mean() + 1e-12)
    return [float(20 * np.log10(rms(cand, a, b) / rms(ref, a, b))) for a, b in EARLY]


def score(ref, cand, rate, piece, lowpass=None):
    hi = min(rate / 2, FS / 2) * 0.95
    sp, sp_each = spectral(ref, cand, hi)
    bd, at, rd, cd, err = bands(ref, cand, hi)
    res = dict(spectral=round(sp, 2), spectral_by_window=[round(v, 2) for v in sp_each], bands=round(bd, 2), attack=round(at, 2))
    res['wave'] = round(body_wave(ref, cand), 3)
    res['early_db'] = {f'{a}-{b}ms': round(v, 1) for (a, b), v in zip(EARLY, early_level(ref, cand))}
    if 'kick' in piece or 'tom' in piece:
        pr, pc = pitch_track(ref), pitch_track(cand)
        ok = ~np.isnan(pr) & ~np.isnan(pc)
        res['pitch'] = round(float(np.mean(np.abs(12 * np.log2(pc[ok] / pr[ok])))), 2) if ok.any() else None
        res['pitch_ref'] = {f'{t}ms': round(float(pr[t]), 1) for t in (2, 5, 10, 20, 40, 80) if t < len(pr) and not np.isnan(pr[t])}
        res['pitch_cand'] = {f'{t}ms': round(float(pc[t]), 1) for t in (2, 5, 10, 20, 40, 80) if t < len(pc) and not np.isnan(pc[t])}
    return res, (rd, cd, err)


def main():
    args = [a for a in sys.argv[1:]]
    lowpass = None
    if '--lowpass' in args:
        i = args.index('--lowpass')
        lowpass = float(args[i + 1])
        del args[i:i + 2]
    refs, piece, cand_path = args[0], args[1], args[2]
    out = args[3] if len(args) > 3 else None
    meta = json.load(open(os.path.join(refs, 'refs.json')))[piece]
    rate = meta['rate']
    raw = (np.frombuffer(open(os.path.join(refs, piece + '.u8'), 'rb').read(), np.uint8).astype(float) - 128) / 128
    ref_clean = resample(raw, rate, FS)
    ref_console = hold(raw, rate)
    if lowpass:
        ref_console = sosfilt(butter(2, lowpass, fs=FS, output='sos'), ref_console)
    cand, _ = read(cand_path)

    c_clean = align(ref_clean, cand)
    gain = np.sqrt((ref_clean ** 2).mean() / max((c_clean ** 2).mean(), 1e-20))
    c_clean *= gain
    # Degrade the level-matched candidate whole (so its ring past the cut is cut by the hold, as the console's would be)
    c_console = align(ref_console, degrade(cand * gain, rate, lowpass))

    clean, pic_clean = score(ref_clean, c_clean, rate, piece)
    console, pic_console = score(ref_console, c_console, FS, piece, lowpass)
    report = dict(piece=piece, candidate=os.path.basename(cand_path), level_off_db=round(float(-20 * np.log10(gain)), 1),
                  clean=clean, console=console)
    print(json.dumps(report, indent=1))
    if out:
        json.dump(report, open(out + '.json', 'w'), indent=1)
        picture(out + '.png', piece, os.path.basename(cand_path), pic_clean, pic_console, ref_clean, c_clean, rate)
        write(out + '.console.wav', c_console)
        write(out + '.clean.wav', c_clean)


def write(path, x):
    y = np.clip(np.round(x * 32767), -32768, 32767).astype('<i2')
    with wave.open(path, 'wb') as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(FS)
        w.writeframes(y.tobytes())


def picture(path, piece, name, pic_clean, pic_console, ref, cand, rate):
    import matplotlib
    matplotlib.use('Agg')
    import matplotlib.pyplot as plt
    fig, ax = plt.subplots(4, 2, figsize=(13, 11), constrained_layout=True)
    for col, (title, (rd, cd, err)) in enumerate((('clean', pic_clean), ('console', pic_console))):
        top = rd.max()
        ext = [0, rd.shape[1] * 2, 0, 16]
        for row, (lab, m) in enumerate((('reference', rd), (name, cd))):
            ax[row, col].imshow(m, aspect='auto', origin='lower', extent=ext, vmin=top - 60, vmax=top, cmap='magma')
            ax[row, col].set_title(f'{title}: {lab}, 16 bands (dB)')
            ax[row, col].set_ylabel('band')
        im = ax[2, col].imshow(np.where(rd > top - 50, err, np.nan), aspect='auto', origin='lower', extent=ext,
                               vmin=-15, vmax=15, cmap='coolwarm')
        ax[2, col].set_title(f'{title}: ours minus reference (dB; red louder)')
        ax[2, col].set_xlabel('ms')
        fig.colorbar(im, ax=ax[2, col])
    pr, pc = pitch_track(ref), pitch_track(cand)
    ax[3, 0].plot(pr, label='reference')
    ax[3, 0].plot(pc, label=name)
    ax[3, 0].set_title('low partial (Hz) over ms')
    ax[3, 0].legend()
    n = min(len(ref), int(0.05 * FS))
    ax[3, 1].plot(np.arange(n) / FS * 1000, ref[:n], label='reference', lw=0.8)
    ax[3, 1].plot(np.arange(n) / FS * 1000, cand[:n], label=name, lw=0.8)
    ax[3, 1].set_title('first 50 ms, clean')
    ax[3, 1].set_xlabel('ms')
    ax[3, 1].legend()
    fig.suptitle(f'{piece} at {rate:.0f} Hz')
    fig.savefig(path, dpi=80)


if __name__ == '__main__':
    main()
