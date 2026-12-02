"""An SMPS2ASM song (Sonic 1, 2 or 3) -> a Lunelle project folder: its FM voices as patches, PSG patches, a drum kit of
patches, and the song, its intro as one section and its loop as another that repeats.

Usage: python -I smps2song.py song.asm outProjectDir songName --driver 1|2|3 --drums drumPatchDir
         [--voices bank.asm] [--sixteenth ticks] [--hooks Name,...]

--voices reads the FM voices from another file: Sonic 3's universal voice bank, in its driver.
--sixteenth says how many ticks a sixteenth is, where the finest notes are thirty-seconds (Hydrocity: 4).
"""
import json, math, os, re, sys
from collections import Counter
from fractions import Fraction

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import smps2lunelle

SEMIS = {'C': 0, 'D': 2, 'E': 4, 'F': 5, 'G': 7, 'A': 9, 'B': 11}


def note_value(name):
    """nC0 = $81, contiguous by semitone: nCs0, nDb0, nEs0 (F), nFb0 (E), nBs0 (C of the next), nCb1 (B of the last)."""
    m = re.fullmatch(r'n([A-G])(s|b)?(\d)', name)
    if not m:
        return None
    s = SEMIS[m.group(1)] + (1 if m.group(2) == 's' else -1 if m.group(2) == 'b' else 0)
    return 0x81 + 12 * int(m.group(3)) + s


DRUMS = {
    1: {'dKick': 0x81, 'dSnare': 0x82, 'dTimpani': 0x83, 'dHiTimpani': 0x88, 'dMidTimpani': 0x89, 'dLowTimpani': 0x8A,
        'dVLowTimpani': 0x8B},
    2: {n: 0x81 + i for i, n in enumerate(['dKick', 'dSnare', 'dClap', 'dScratch', 'dTimpani', 'dHiTom', 'dVLowClap',
                                           'dHiTimpani', 'dMidTimpani', 'dLowTimpani', 'dVLowTimpani', 'dMidTom', 'dLowTom',
                                           'dFloorTom', 'dHiClap', 'dMidClap', 'dLowClap'])},
    3: {n: 0x81 + i for i, n in enumerate(['dSnareS3', 'dHighTom', 'dMidTomS3', 'dLowTomS3', 'dFloorTomS3', 'dKickS3',
                                           'dMuffledSnare'])},
}

# Each DAC note as a kit piece, and the patch the piece plays
PIECES = {
    1: {0x81: 'kick', 0x82: 'snare', 0x83: 'timpani', 0x88: 'timpani-high', 0x89: 'timpani-mid', 0x8A: 'timpani-low',
        0x8B: 'timpani-vlow'},
    2: {0x81: 'kick', 0x82: 'snare', 0x83: 'clap', 0x85: 'timpani', 0x86: 'tom-high', 0x88: 'timpani-high',
        0x89: 'timpani-mid', 0x8A: 'timpani-low', 0x8B: 'timpani-vlow', 0x8C: 'tom-mid', 0x8D: 'tom-low', 0x8E: 'tom-floor'},
    3: {0x81: 'snare', 0x82: 'tom-high', 0x83: 'tom-mid', 0x84: 'tom-low', 0x85: 'tom-floor', 0x86: 'kick',
        0x87: 'snare'},
}

NO_ATTACK = 0xE7


def tokens(text, driver):
    """The song as labels and items: ('b', byte) for data, ('c', name, args) for commands."""
    items, labels = [], {}
    drums = DRUMS[driver]
    for raw in text.splitlines():
        line = raw.split(';')[0].rstrip()
        if not line.strip():
            continue
        m = re.match(r'^([A-Za-z_][\w.]*):', line)
        if m:
            labels[m.group(1)] = len(items)
            line = line[m.end():]
            if not line.strip():
                continue
        line = line.strip()
        if line.startswith('dc.b'):
            for t in [t.strip() for t in line[4:].split(',') if t.strip()]:
                if t.startswith('$'):
                    items.append(('b', int(t[1:], 16)))
                elif t in ('nMaxPSG', 'nMaxPSG1', 'nMaxPSG2'):
                    items.append(('b', note_value('nA5')))
                elif t == 'nRst':
                    items.append(('b', 0x80))
                elif t == 'smpsNoAttack':
                    items.append(('b', NO_ATTACK))
                elif t in drums:
                    items.append(('b', drums[t]))
                elif note_value(t) is not None:
                    items.append(('b', note_value(t)))
                elif t.isdigit():
                    items.append(('b', int(t)))
                else:
                    raise ValueError(f'unknown data {t!r} in {raw!r}')
        else:
            parts = line.split(None, 1)
            args = [a.strip() for a in parts[1].split(',')] if len(parts) > 1 else []
            items.append(('c', parts[0], args))
    return items, labels


def num(a):
    a = a.strip()
    if a.startswith('$'):
        v = int(a[1:], 16)
    else:
        v = int(a)
    return v


def signed(v):
    return v - 256 if v >= 128 else v


def header(items, labels):
    h = {'fm': [], 'psg': []}
    for it in items:
        if it[0] != 'c':
            continue
        name, args = it[1], it[2]
        if name == 'smpsHeaderTempo':
            h['divider'], h['tempo'] = num(args[0]), num(args[1])
        elif name == 'smpsHeaderDAC':
            h['dac'] = args[0]
        elif name == 'smpsHeaderFM':
            h['fm'].append((args[0], signed(num(args[1])), num(args[2])))
        elif name == 'smpsHeaderPSG':
            h['psg'].append((args[0], signed(num(args[1])), num(args[2]), args[4] if len(args) > 4 else '0'))
        elif name == 'smpsHeaderVoice':
            h['voices'] = args[0]
    return h


class Channel:
    """Plays one channel's data to timed notes: (tick, ticks, note or None, voice, volume, tied, pan)."""

    def __init__(self, name, kind, items, labels, start, transpose, volume, voice=0, divider=1):
        self.name, self.kind, self.items, self.labels = name, kind, items, labels
        self.pc = labels[start]
        self.transpose, self.volume, self.voice = transpose, volume, voice
        self.divider = divider
        self.events, self.tick = [], 0
        self.stack, self.loops = [], {}
        self.first_tick = {}
        self.loop_start = None
        self.note, self.dur = 0x80, 0
        self.no_attack = False
        self.fill = 0
        self.pan = 0
        self.noise = False
        self.mod = None          # (wait, speed, change, steps) while the driver's modulation is on
        self.detune = 0          # smpsAlterNote's fine detune, in frequency units (FM) or PSG period steps
        self.mod_set = None

    def run(self, limit=200000):
        while self.tick < limit:
            if self.pc not in self.first_tick:
                self.first_tick[self.pc] = self.tick
            it = self.items[self.pc]
            self.pc += 1
            if it[0] == 'b':
                b = it[1]
                if b == NO_ATTACK:
                    self.no_attack = True
                    continue
                if b >= 0x80:
                    self.note = b
                    if self.pc < len(self.items) and self.items[self.pc][0] == 'b' and self.items[self.pc][1] < 0x80:
                        self.dur = self.items[self.pc][1]
                        self.pc += 1
                    self.play()
                else:
                    self.dur = b
                    self.play()
            else:
                if self.command(it[1], it[2]):
                    return
        raise RuntimeError(f'{self.name}: never jumped back')

    def play(self):
        ticks = self.dur * self.divider
        n = None if self.note == 0x80 else self.note
        self.events.append(dict(tick=self.tick, ticks=ticks, raw=n, transpose=self.transpose, voice=self.voice,
                                volume=self.volume, tied=self.no_attack, fill=self.fill, pan=self.pan, noise=self.noise,
                                mod=self.mod, detune=self.detune))
        self.no_attack = False
        self.tick += ticks

    def command(self, name, args):
        if name == 'smpsSetvoice':
            self.voice = num(args[0])
        elif name == 'smpsPSGvoice':
            self.voice = 0 if args[0] in ('$00', '0') else int(args[0].split('_')[1], 16)
        elif name == 'smpsAlterVol':
            self.volume += signed(num(args[0]))
        elif name == 'smpsFMAlterVol':
            # Sonic 3's two-argument form ignores its first; the one-argument form is smpsAlterVol
            self.volume += signed(num(args[-1]))
        elif name == 'smpsPSGAlterVol':
            self.volume += signed(num(args[0]))
        elif name == 'smpsAlterPitch':
            self.transpose += signed(num(args[0]))
        elif name == 'smpsNoteFill':
            self.fill = num(args[0])
        elif name == 'smpsPan':
            self.pan = {'panLeft': -1, 'panRight': 1, 'panCenter': 0, 'panCentre': 0}.get(args[0], 0)
        elif name == 'smpsPSGform':
            self.noise = num(args[0]) != 0
        elif name == 'smpsModSet':
            self.mod = self.mod_set = (num(args[0]), num(args[1]), signed(num(args[2])), num(args[3]))
        elif name == 'smpsModOff':
            self.mod = None
        elif name == 'smpsAlterNote':
            self.detune = signed(num(args[0]))
        elif name == 'smpsModOn':
            self.mod = self.mod_set
        elif name == 'smpsCall':
            self.stack.append(self.pc)
            self.pc = self.labels[args[0]]
        elif name == 'smpsReturn':
            self.pc = self.stack.pop()
        elif name == 'smpsLoop':
            key = (num(args[0]), self.pc)
            count = self.loops.get(key, num(args[1]))
            count -= 1
            if count > 0:
                self.loops[key] = count
                self.pc = self.labels[args[2]]
            else:
                self.loops.pop(key, None)
        elif name == 'smpsJump':
            target = self.labels[args[0]]
            if target not in self.first_tick:
                # Somewhere this channel hasn't been: a move, into another channel's data (Hydrocity's PSG2 plays
                # PSG1's, a tick late), not the jump back
                self.pc = target
                return False
            self.loop_start = self.first_tick[target]
            return True
        elif name == 'smpsStop':
            self.loop_start = None
            return True
        # smpsModSet/smpsModOff (vibrato), smpsAlterNote (fine detune), smpsNop and the rest: not carried
        return False


def octave_up(v):
    """Whether smps2lunelle moves this voice up an octave: its lowest carrier at MUL 0 (half the note)."""
    alg = v['Algorithm'][0]
    _, carriers = smps2lunelle.ALGORITHMS[alg]
    mul = {smps2lunelle.ARG_TO_SLOT[a]: v['CoarseFreq'][a] for a in range(4)}
    return min(mul[c] for c in carriers) == 0


def merge_graces(events):
    """A note of a tick or two that slides, unstruck, into the next is a grace: the next note, from where it started."""
    out = []
    for e in events:
        if e['tied'] and out and out[-1]['raw'] is not None and out[-1]['ticks'] <= 2 and e['raw'] is not None                 and e['raw'] != out[-1]['raw']:
            g = out.pop()
            e = dict(e, tick=g['tick'], ticks=g['ticks'] + e['ticks'], tied=g['tied'])
        out.append(e)
    return out


MAJOR = [0, 2, 4, 5, 7, 9, 11]
MINOR = [0, 2, 3, 5, 7, 8, 10]
SHARP_NAMES = ['C', 'C#', 'D', 'D#', 'E', 'F', 'F#', 'G', 'G#', 'A', 'A#', 'B']
ROMAN = ['I', 'II', 'III', 'IV', 'V', 'VI', 'VII']
KK_MAJOR = [6.35, 2.23, 3.48, 2.33, 4.38, 4.09, 2.52, 5.19, 2.39, 3.66, 2.29, 2.88]
KK_MINOR = [6.33, 2.68, 3.52, 5.38, 2.60, 3.53, 2.54, 4.75, 3.98, 2.69, 3.34, 3.17]


def corr(x, y):
    mx, my = sum(x) / len(x), sum(y) / len(y)
    num = sum((a - mx) * (b - my) for a, b in zip(x, y))
    den = math.sqrt(sum((a - mx) ** 2 for a in x) * sum((b - my) ** 2 for b in y))
    return num / den if den else 0


def best_key(w):
    """The key whose profile the weights correlate with best: (root pitch class, 'major' or 'minor')."""
    best = None
    for r in range(12):
        rot = w[r:] + w[:r]
        for mode, prof in (('major', KK_MAJOR), ('minor', KK_MINOR)):
            c = corr(rot, prof)
            if best is None or c > best[0]:
                best = (c, r, mode)
    return best[1], best[2]


QUALITIES = {'M': (0, 4, 7), 'm': (0, 3, 7), 'dim': (0, 3, 6)}


def scale_triad(rel, steps):
    """The quality of the scale's own triad on the degree rel semitones above the root, or None off the scale."""
    if rel not in steps:
        return None
    i = steps.index(rel)
    third = (steps[(i + 2) % 7] - rel) % 12
    fifth = (steps[(i + 4) % 7] - rel) % 12
    return {(4, 7): 'M', (3, 7): 'm', (3, 6): 'dim'}.get((third, fifth), 'M')


def best_chord(w, key, steps):
    """The triad that best covers the weights, a little in favour of the scale's own and of one on the bass:
    ((root pitch class, quality), the share of the weight it covers)."""
    total = sum(w) or 1
    best = None
    for r in range(12):
        for q, iv in QUALITIES.items():
            tones = {(r + i) % 12 for i in iv}
            inside = sum(w[t] for t in tones)
            score = inside - 0.6 * (total - inside) + (0.08 * total if scale_triad((r - key) % 12, steps) == q else 0) \
                + 0.15 * w[r]
            if best is None or score > best[0]:
                best = (score, (r, q), inside / total)
    return best[1], best[2]


def roman(chord, key, steps):
    """A chord as Lunelle writes it: its degree's numeral, and its quality only where the scale's own differs."""
    r, q = chord
    rel = (r - key) % 12
    own = scale_triad(rel, steps)
    if own is not None:
        return ROMAN[steps.index(rel)] + ('' if own == q else q)
    # A root off the scale: the degree above it, flattened, its quality said
    up = (rel + 1) % 12
    numeral = 'b' + ROMAN[steps.index(up)] if up in steps else '#' + ROMAN[steps.index((rel - 1) % 12)]
    return numeral + q


def degree_in(midi, key, steps, octave):
    """A MIDI note as a Line token: its degree of the scale from the track's octave (degree 1 the key's root in it)."""
    rel = midi - ((octave + 1) * 12 + key)
    o, s = divmod(rel, 12)
    if s in steps:
        tok = str(steps.index(s) + 1)
    elif s - 1 >= 0 and (s - 1) in steps:
        tok = '#' + str(steps.index(s - 1) + 1)
    else:
        up = s + 1
        if up == 12:
            up, o = 0, o + 1
        tok = 'b' + str(steps.index(up) + 1)
    return tok + ("'" * o if o > 0 else "," * -o)


def track_vibrato(kind, evs, mean):
    """The vibrato most of a track's sounding time has, as (rate Hz, depth semitones, delay s), or None.

    The driver steps the pitch every `speed` frames (60 a second) by `change`, `steps` times, then spends a frame
    turning round: a triangle of 2 (steps + 1) speed frames, peaking steps x change / 2 either side, starting `wait`
    frames into each note. Measured against Emerald Hill's log: 6 Hz, +-8 at 965 for $30, $01, $04, $04.
    """
    time, total = {}, 0
    for e in evs:
        total += e['ticks']
        if e['mod']:
            time[e['mod']] = time.get(e['mod'], 0) + e['ticks']
    if not time:
        return None
    mod, t = max(time.items(), key=lambda kv: kv[1])
    if t < 0.5 * total:
        return None
    wait, speed, change, steps = mod
    if not speed or not steps or not change:
        return None
    rate = 60 / (2 * (steps + 1) * speed)
    peak = steps * abs(change) / 2
    if kind == 'fm':
        # In frequency units of the note's octave: SMPS keeps fnum from 644 (C) to 1219 (B)
        fnum = 644 * 2 ** ((mean % 12) / 12)
        cents = 1200 * math.log2((fnum + peak) / fnum)
    else:
        # A PSG period: the pitch is the clock over 32 periods
        hz = 440 * 2 ** ((mean - 69) / 12)
        period = 3579545 / 32 / hz
        cents = 1200 * math.log2(period / max(period - peak, 1))
    return round(rate, 2), round(cents / 100, 3), round(wait / 60, 3)


def echo_copy(echo, mean, sixteenth):
    """A channel's echo as a copy of its notes: as many ticks later as it is (a tick a 64th, at 4 ticks a sixteenth),
    moved and detuned as the echo's channel is from it, panned where it is, as loud as it is against it."""
    whole = 16 * sixteenth
    g = math.gcd(echo['ticks'], whole)
    copy = {'time': f'{echo["ticks"] // g}/{whole // g}'}
    if echo['kind'] == 'fm':
        # A detune adds to the note's frequency number, which SMPS keeps from 644 (C) to 1219 (B) in each octave
        fnum = 644 * 2 ** ((mean % 12) / 12)
        cents = 1200 * math.log2((fnum + echo['detune']) / fnum)
        level = -0.75 * echo['volume']
    else:
        # On the PSG it adds to the tone's period: longer, lower
        hz = 440 * 2 ** ((mean + echo['semis'] - 69) / 12)
        period = 3579545 / 32 / hz
        cents = -1200 * math.log2((period + echo['detune']) / period)
        level = -2 * echo['volume']
    if echo['semis']:
        copy['transpose'] = echo['semis']
    if round(cents, 1):
        copy['cents'] = round(cents, 1)
    if level:
        copy['level'] = level
    if echo['pan'] != echo['own_pan']:
        copy['pan'] = echo['pan'] * 0.6
    return copy


def lcm(a, b):
    return a * b // math.gcd(a, b)


def unroll(ch, start, end):
    """The channel's notes from start to end ticks, its loop repeated past where it jumps back."""
    out = []
    loop_len = ch.tick - ch.loop_start
    events = ch.events
    t = 0
    k = 0
    while True:
        for e in events if k == 0 else [e for e in events if e['tick'] >= ch.loop_start]:
            at = e['tick'] + (k * loop_len if k else 0)
            if at >= end:
                return out
            if at + e['ticks'] > start:
                out.append(dict(e, tick=at))
        k += 1


DEGREE = {0: '1', 1: '#1', 2: '2', 3: 'b3', 4: '3', 5: '4', 6: '#4', 7: '5', 8: 'b6', 9: '6', 10: 'b7', 11: '7'}


def degree(midi, octave):
    """A MIDI note as a Line token over C major, from the track's octave (degree 1 is C of it)."""
    rel = midi - (octave + 1) * 12
    o, s = divmod(rel, 12)
    return DEGREE[s] + ("'" * o if o > 0 else "," * -o)


def to_line(notes, start, bars, bar_ticks, step, octave):
    """Notes (tick, ticks, midi, tied) to a Line in steps of `step` ticks over `bars` bars from `start`."""
    steps_per_bar = bar_ticks // step
    cells = ['.'] * (bars * steps_per_bar)
    for n in notes:
        a = round((n['tick'] - start) / step)
        length = max(1, round(n['ticks'] / step))
        if a < 0 or a >= len(cells):
            continue
        if n['tied'] and a > 0 and cells[a - 1] != '.':
            cells[a] = '-'
        else:
            cells[a] = degree(n['midi'], octave)
        for i in range(a + 1, min(a + length, len(cells))):
            cells[i] = '-'
    # A hold can't open a bar after a rest... Lunelle holds across bar lines, so leave as is
    out = []
    for b in range(bars):
        bar = cells[b * steps_per_bar:(b + 1) * steps_per_bar]
        out.append(' '.join(' '.join(bar[i:i + 4]) for i in range(0, len(bar), 4)))
    # Holds at the start of a part follow nothing: a rest instead
    text = ' | '.join(out)
    return text


def main():
    src, outdir, song = sys.argv[1], sys.argv[2], sys.argv[3]
    driver = int(sys.argv[sys.argv.index('--driver') + 1])
    drumdir = sys.argv[sys.argv.index('--drums') + 1]
    text = open(src, encoding='utf-8').read()
    items, labels = tokens(text, driver)
    h = header(items, labels)

    # Ticks per second, from the driver's tempo
    if driver == 2:
        tps = 60 * h['tempo'] / 256 / h['divider']
    elif driver == 3:
        # Sonic 3 holds every track back a frame each time the tempo added to an accumulator overflows
        tps = 60 * (256 - h['tempo']) / 256 / h['divider']
    else:
        t = h['tempo']
        tps = 60 * (t - 1) / t / h['divider'] if t > 1 else 60 / h['divider']

    chans = []
    dac = Channel('dac', 'dac', items, labels, h['dac'], 0, 0, divider=h['divider'])
    chans.append(dac)
    for i, (lab, tr, vol) in enumerate(h['fm']):
        chans.append(Channel(f'fm{i + 1 if i < 5 else 6}', 'fm', items, labels, lab, tr, vol, divider=h['divider']))
    for i, (lab, tr, vol, tone) in enumerate(h['psg']):
        v = 0 if tone in ('$00', '0') else int(tone.split('_')[1], 16)
        chans.append(Channel(f'psg{i + 1}', 'psg', items, labels, lab, tr, vol, voice=v, divider=h['divider']))
    for c in chans:
        c.run()
        c.events = merge_graces(c.events)

    # A channel that opens on a short rest may be an echo of another, all its notes that late (Hydrocity 1's FM3 of FM1
    # and PSG2 of PSG1, a tick; Hydrocity 2's FM3 of FM1, 7 ticks). Where it plays another channel's notes that much
    # after it, it becomes that channel's tracks' copy, a note effect. Else a tick's rest plays on time, and the report
    # says so
    lags, echoes, echo_of = [], {}, set()
    for c in chans:
        if c.events and c.events[0]['raw'] is None and c.events[0]['ticks'] < 16:
            k = c.events[0]['ticks']
            notes = [e for e in c.events if e['raw'] is not None]
            best = None
            for s in chans:
                if s is c or s.kind != c.kind or s.name in echo_of:
                    continue
                at = {e['tick']: e for e in s.events if e['raw'] is not None}
                pairs = [(at[e['tick'] - k], e) for e in notes if e['tick'] - k in at
                         and (c.kind != 'fm' or at[e['tick'] - k]['voice'] == e['voice'])]
                shifts = Counter(e['raw'] + e['transpose'] - a['raw'] - a['transpose'] for a, e in pairs)
                if shifts and (best is None or shifts.most_common(1)[0][1] > best[1]):
                    best = (s, shifts.most_common(1)[0][1], pairs, shifts.most_common(1)[0][0])
            if best and best[1] >= 0.95 * len(notes) and best[1] >= 0.95 * sum(1 for e in best[0].events if e['raw'] is not None):
                s, _, pairs, semis = best
                mode = lambda xs: Counter(xs).most_common(1)[0][0]
                echoes[s.name] = dict(of=c.name, kind=c.kind, ticks=k, semis=semis, detune=mode([e['detune'] - a['detune'] for a, e in pairs]),
                                      volume=mode([e['volume'] - a['volume'] for a, e in pairs]), pan=mode([e['pan'] for a, e in pairs]),
                                      own_pan=mode([a['pan'] for a, e in pairs]))
                echo_of.add(c.name)
                continue
            if k != 1:
                continue
            c.events = [dict(e, tick=e['tick'] - 1) for e in c.events[1:]]
            c.tick -= 1
            c.loop_start = max(0, c.loop_start - 1)
            lags.append(c.name)
    chans = [c for c in chans if c.name not in echo_of]

    # The grid: the largest step every note starts on (a length off it, a staccato stab, rounds to a step)
    starts = [e['tick'] for c in chans for e in c.events if e['raw'] is not None]
    # Within a tick of it, for a step of 4 or more: a channel a tick behind the rest (a phrase a tick long) still fits
    def near(t, s):
        r = t % s
        return r == 0 or (s >= 4 and (r == 1 or r == s - 1))
    def fits(s):
        return sum(near(t, s) for t in starts) >= 0.995 * len(starts)
    if '--sixteenth' in sys.argv:
        # Ticks a sixteenth, said: the grid is it, or its half where notes fall between (thirty-seconds)
        sixteenth = int(sys.argv[sys.argv.index('--sixteenth') + 1])
        step = next(s for s in (sixteenth, sixteenth // 2) if s and fits(s))
    else:
        step = sixteenth = next(s for s in (12, 8, 6, 4, 3, 2, 1) if fits(s))
    step_name = 'sixteenths' if step == sixteenth else 'thirty-seconds'
    beat = sixteenth * 4
    bar = beat * 4
    bpm = tps * 60 / beat
    loops = [c.tick - c.loop_start for c in chans]
    L = 1
    for x in loops:
        L = lcm(L, x)
    # Where the loop starts, to the step: a channel a tick late (a phrase a tick long) starts with the rest
    intro = max(round(c.loop_start / step) * step for c in chans)
    intro_bars = -(-intro // bar)
    I = intro_bars * bar
    loop_bars = L // bar
    report = [f'{song}: {tps:.2f} ticks/s, step {step} ticks, {bpm:.1f} BPM, intro {intro} ticks -> {intro_bars} bars, '
              f'loop {L} ticks = {L / bar} bars; channel loops {loops}, starts {[c.loop_start for c in chans]}, '
              f'in {step_name}' + (f'; a tick late, played on time: {", ".join(lags)}' if lags else '')
              + ''.join(f'; {e["of"]} doubles {s} {e["ticks"]} tick(s) late' for s, e in echoes.items())]
    if L % bar:
        report.append('  the loop is not a whole number of bars')

    pdir = os.path.join(outdir, 'Patches', song)
    os.makedirs(pdir, exist_ok=True)

    # FM voices as patches
    if '--voices' in sys.argv:
        # A bank outside the song (Sonic 3's universal voice bank, from the driver): its 1Fh numbers as $1F
        bank = open(sys.argv[sys.argv.index('--voices') + 1], encoding='utf-8').read()
        bank = bank[bank.index('z80_UniVoiceBank:'):] if 'z80_UniVoiceBank:' in bank else bank
        bank = re.sub(r'Voice ([0-9A-Fa-f]+)h', lambda m: f'Voice ${m.group(1)}', bank)
        bank = re.sub(r'\b0*([0-9A-Fa-f]{1,2})h\b', lambda m: f'${m.group(1)}', bank)
        voices = {v['id']: v for v in smps2lunelle.parse(bank)}
    else:
        voices = {v['id']: v for v in smps2lunelle.parse(text[text.index(h['voices'] + ':'):])}
    # Each channel, unrolled over the intro and the loop, as cells a step each: per track (channel and voice) a line,
    # per kit track its rows
    total = (I + L) // step
    model = []          # dicts: name, kind ('line' or 'beat'), meta (the track's entry), cells or rows
    song_patches = {}   # the song's own patches: a voice with its channel's vibrato
    drum_rows = {}
    for c in chans:
        for e in c.events:
            e['midi'] = None
            if e['raw'] is None:
                continue
            if c.kind == 'fm':
                e['midi'] = e['raw'] - 0x81 + 12 + e['transpose']
                # A voice the patch moved up an octave (its lowest carrier at MUL 0.5) is played an octave down for it
                if octave_up(voices[e['voice']]):
                    e['midi'] -= 12
            elif c.kind == 'psg':
                # Sonic 3's PSG table starts an octave lower (at C2, its first notes held at the chip's lowest)
                e['midi'] = e['raw'] - 0x81 + (36 if driver == 3 else 48) + e['transpose']
    for c in chans:
        span = unroll(c, 0, I + L)
        if c.kind == 'dac' or (c.kind == 'psg' and any(e['noise'] for e in c.events)):
            rows = {}
            for e in span:
                if e['raw'] is None:
                    continue
                piece = PIECES[driver].get(e['raw'], 'snare') if c.kind == 'dac' else 'hat-closed'
                at = round(e['tick'] / step)
                if at < total:
                    rows.setdefault(piece, ['.'] * total)[at] = 'x'
                    drum_rows[piece] = True
            name = 'drums' if c.kind == 'dac' else 'hats'
            level = -3 if c.kind == 'dac' else -6 - 2 * c.events[0]['volume']
            model.append(dict(name=name, kind='beat', rows=rows, meta={'name': name, 'kit': f'{song}-drums', 'level': level}))
            continue
        by_voice = {}
        for e in span:
            if e['midi'] is not None:
                by_voice.setdefault(e['voice'], []).append(e)
        for vi, (voice, evs) in enumerate(sorted(by_voice.items())):
            cells = [None] * total      # None rest, '-' hold, or a MIDI note struck
            for e in evs:
                ticks = e['ticks']
                if e['fill'] and not e['tied']:
                    ticks = min(ticks, e['fill'] * h['divider'])
                at = round(e['tick'] / step)
                n = max(1, round(ticks / step))
                if at >= total:
                    continue
                cells[at] = '-' if e['tied'] and at > 0 and cells[at - 1] is not None else e['midi']
                for i in range(at + 1, min(at + n, total)):
                    cells[i] = '-'
            if c.kind == 'fm':
                patch_id = f'{song}/fm-{voice:02x}'
                if not os.path.exists(os.path.join(pdir, f'fm-{voice:02x}.patch.json')):
                    p = smps2lunelle.convert(voices[voice], patch_id)
                    open(os.path.join(pdir, f'fm-{voice:02x}.patch.json'), 'w').write(json.dumps(p, indent=1))
                # The channel's volume adds to its carriers' TL (0.75 dB a step); 7.5 dB down puts a Lunelle FM patch
                # level with the chip's channel, as measured against Nuked-OPN2's stems
                level = -0.75 * sum(e['volume'] for e in evs) / len(evs) - 7.5
            else:
                patch_id = f'{song}/psg-{voice:02x}'
                write_psg(pdir, voice, driver, tps)
                level = -2 * sum(e['volume'] for e in evs) / len(evs) - 6
            pans = [e['pan'] for e in evs]
            pan = max(set(pans), key=pans.count) * 0.6
            mean = sum(e['midi'] for e in evs) / len(evs)
            vibrato = track_vibrato(c.kind, evs, mean)
            register = 'bass' if mean < 52 else 'mid' if mean < 67 else 'high'
            many = len(by_voice) > 1
            name = f'{c.name.upper()} {register}' + (f' {"abcdefgh"[vi]}' if many else '')
            if vibrato:
                # The song's own patch: the voice with its channel's vibrato
                own = re.sub(r'[^a-z0-9]+', '-', name.lower()).strip('-')
                song_patches[own] = {'base': patch_id, 'set': {'vibrato.rate': vibrato[0], 'vibrato.depth': vibrato[1],
                                                               'vibrato.delay': vibrato[2]}}
                patch_id = own
            meta = {'name': name, 'patch': patch_id, 'level': round(level, 1), **({'pan': pan} if pan else {})}
            if c.name in echoes:
                meta['noteEffects'] = [{'fx': 'double', 'copies': [echo_copy(echoes[c.name], mean, sixteenth)]}]
            model.append(dict(name=name, kind='line', cells=cells, mean=mean, meta=meta))

    # The hats join the drums: one beat track, the noise channel's hits a row of it, its level against the drums' the
    # kit's gain on that piece (--hats-apart keeps them a track of their own)
    piece_gain = {}
    drums = next((t for t in model if t['name'] == 'drums'), None)
    hats = next((t for t in model if t['name'] == 'hats'), None)
    if drums is not None and hats is not None and '--hats-apart' not in sys.argv:
        for pc, r in hats['rows'].items():
            mine = drums['rows'].setdefault(pc, ['.'] * total)
            for i, x in enumerate(r):
                if x == 'x':
                    mine[i] = 'x'
            piece_gain[pc] = hats['meta']['level'] - drums['meta']['level']
        model.remove(hats)

    # The key: the pitch classes' weights (how long each sounds) against the Krumhansl-Kessler profiles
    weights = [0.0] * 12
    for t in model:
        if t['kind'] == 'line':
            held = None
            for cell in t['cells']:
                if cell is None:
                    held = None
                elif cell != '-':
                    held = cell
                if held is not None:
                    weights[held % 12] += 1
    root, mode = best_key(weights)
    steps_ = MAJOR if mode == 'major' else MINOR
    scale_text = f'{SHARP_NAMES[root]} {mode}'
    for t in model:
        if t['kind'] == 'line':
            t['octave'] = round((t['mean'] - root) / 12) - 1
            t['meta']['octave'] = t['octave']

    # What sounds at each step, per line track: the note struck or held, or None
    for t in model:
        if t['kind'] == 'line':
            sounding, held = [], None
            for cell in t['cells']:
                if cell is None:
                    held = None
                elif cell != '-':
                    held = cell
                sounding.append(held)
            t['sounding'] = sounding

    # The chords: each bar's, or each half bar's where it changes, by the notes sounding, the lowest counting double
    steps_per_bar = bar // step
    def chord_at(a, b):
        w = [0.0] * 12
        for i in range(a, b):
            now = [t['sounding'][i] for t in model if t['kind'] == 'line' and t['sounding'][i] is not None]
            for m in now:
                w[m % 12] += 1
            if now:
                w[min(now) % 12] += 1
        return best_chord(w, root, steps_)
    raw = []
    for k in range(total // steps_per_bar):
        a = k * steps_per_bar
        whole = chord_at(a, a + steps_per_bar)
        first, second = chord_at(a, a + steps_per_bar // 2), chord_at(a + steps_per_bar // 2, a + steps_per_bar)
        raw.append([first[0], second[0]] if first[0] != second[0] and first[1] > 0.6 and second[1] > 0.6 else [whole[0]])

    # A major key and its relative minor share their notes: the one whose own chord is heard more, a phrase's first
    # bar counting double, is the key
    major_root = root if mode == 'major' else (root + 3) % 12
    minor_root = (major_root + 9) % 12
    def tonic_count(chord):
        n = 0
        for k, cs in enumerate(raw):
            weight = 2 if k >= intro_bars and (k - intro_bars) % 8 == 0 else 1
            n += weight * sum(1 for c in cs if c == chord)
        return n
    if tonic_count((major_root, 'M')) >= tonic_count((minor_root, 'm')):
        root, mode = major_root, 'major'
    else:
        root, mode = minor_root, 'minor'
    if '--key' in sys.argv:
        # Said rather than found ("C minor"): where the notes can't tell a key from its relative
        name, mode = sys.argv[sys.argv.index('--key') + 1].split()
        root = (SEMIS[name[0].upper()] + name.count('#') - name[1:].count('b')) % 12
    steps_ = MAJOR if mode == 'major' else MINOR
    scale_text = f'{SHARP_NAMES[root]} {mode}'
    for t in model:
        if t['kind'] == 'line':
            t['octave'] = round((t['mean'] - root) / 12) - 1
            t['meta']['octave'] = t['octave']
    bar_chords = [' '.join(roman(c, root, steps_) for c in cs) for cs in raw]

    # The sections: the intro, then the loop in phrases of 8 bars (or 4), lettered by their pitched parts: a phrase
    # whose pitched parts are an earlier one's has its letter
    phrases = []
    def split(start, bars, intro):
        # 8-bar phrases, or 4 where those fit; a loop that fits neither is 8s with what's left over as its last
        # (Hydrocity 2's 42 bars: 8s and a 2-bar turnaround)
        size = 8 if bars % 8 == 0 or intro else 4 if bars % 4 == 0 else 8 if bars > 8 else bars
        k = 0
        # An intro's odd bars are its lead-in, played before its phrases (Green Hill: a bar's run, then 8 bars)
        if intro and bars % size:
            phrases.append((start, bars % size, intro))
            k = bars % size
        while k < bars:
            n = min(size, bars - k)
            phrases.append((start + k, n, intro))
            k += n
    # --sections "intro:6,A:6,A 2:6,...": the sections named and measured by hand, the intro's then the loop's bars
    # (Hydrocity 2: its phrases are 6 of these bars, its own bar being one and a half of them)
    chosen = None
    if '--sections' in sys.argv:
        chosen = [(x.rsplit(':', 1)[0].strip(), int(x.rsplit(':', 1)[1])) for x in sys.argv[sys.argv.index('--sections') + 1].split(',')]
        assert sum(n for _, n in chosen) == intro_bars + loop_bars, f'--sections covers {sum(n for _, n in chosen)} bars of {intro_bars + loop_bars}'
        b = 0
        for _, n in chosen:
            phrases.append((b, n, b < intro_bars))
            b += n
    else:
        split(0, intro_bars, True)
        split(intro_bars, loop_bars, False)
    letters, names = {}, []
    intros = sum(1 for p in phrases if p[2])
    for (b0, n, intro) in phrases:
        if chosen:
            names.append(chosen[len(names)][0])
            continue
        if intro:
            names.append('intro' if intros == 1 else f'intro {sum(1 for x in names if x.startswith("intro")) + 1}')
            continue
        sig = tuple(tuple(t['cells'][b0 * steps_per_bar:(b0 + n) * steps_per_bar]) for t in model if t['kind'] == 'line')
        letter = letters.setdefault(sig, 'ABCDEFGHIJKLMNOP'[len(letters)])
        seen = sum(1 for x in names if x.split()[0] == letter)
        names.append(letter if seen == 0 else f'{letter} {seen + 1}')

    def line_text(cells, held_before, octave, tie_out=False):
        """Cells as a Line's bars. A part that opens on a hold ties in to the note it holds (-5), carrying on the one
        the part before tied out; with tie_out (what follows opens on a hold), the note sounding at its end ties out (5~)."""
        toks = []
        for i, cell in enumerate(cells):
            if cell is None:
                toks.append('.')
            elif cell == '-':
                if i == 0:
                    toks.append('-' + degree_in(held_before, root, steps_, octave) if held_before is not None else '.')
                else:
                    toks.append('-')
            else:
                toks.append(degree_in(cell, root, steps_, octave))
        if tie_out and cells and cells[-1] is not None:
            last = max(i for i, c in enumerate(cells) if c != '-' or i == 0)
            if toks[last] != '.':
                toks[last] += '~'
        return ' | '.join(' '.join(' '.join(toks[x + j:x + j + 4]) for j in range(0, steps_per_bar, 4))
                          for x in range(0, len(toks), steps_per_bar))

    def shortest(bars_cells, cut=False):
        """The fewest bars that repeat through the section, and whether only the last bar differs (a fill). Any length,
        so a song whose bar is 1.5 of ours finds its 3-bar groove. With cut (a beat's), the repeat may be cut partway
        at the section's end or the fill, as the player cuts it; else (a line's, whose ties fall at a repeat's end, or
        the chords) it fits whole."""
        n = len(bars_cells)
        for p in range(1, n):
            if (cut or n % p == 0) and all(bars_cells[i] == bars_cells[i % p] for i in range(n)):
                return p, False
        for p in range(1, n - 1):
            if (cut or (n - 1) % p == 0 or n % p == 0) and all(bars_cells[i] == bars_cells[i % p] for i in range(n - 1)):
                return p, True
        return n, False

    def all_cells(b, n):
        return tuple(tuple(t['cells'][b * steps_per_bar:(b + n) * steps_per_bar]) if t['kind'] == 'line'
                     else tuple((pc, tuple(r[b * steps_per_bar:(b + n) * steps_per_bar])) for pc, r in sorted(t['rows'].items()))
                     for t in model)

    # The sections: a phrase, or (named again straight after with --sections, or the same in every part) a phrase
    # played more than once in a row, one section passed through again by its exit. Each is its first bar's index and
    # length, and the first bars of its passes
    groups = []
    k = 0
    while k < len(phrases):
        b0, n, intro = phrases[k]
        passes = [b0]
        while k + len(passes) < len(phrases):
            nb, nn, ni = phrases[k + len(passes)]
            same_name = chosen and names[k + len(passes)] == names[k]
            same_music = not chosen and nn == n and ni == intro and all_cells(nb, n) == all_cells(b0, n)
            if not (nn == n and (same_name or same_music)):
                break
            passes.append(nb)
        groups.append((names[k], n, passes, intro))
        k += len(passes)

    # --lead-ins: a run of notes after a rest at the end of the bar before a section, the same at every way into it,
    # that leads into a fresh note, is the section's lead-in: taken out of the bars before and played as its pickup
    lead_ins = {}
    if '--lead-ins' in sys.argv:
        total = next(len(t['cells']) for t in model if t['kind'] == 'line')
        for gi, (gname, n, passes, _) in enumerate(groups):
            # The ways in: each pass's start but the song's very first bar, and the loop coming round to its start
            entries = [b for b in passes if b > 0]
            if gname == next((g[0] for g in groups if not g[3]), None):
                entries.append(total // steps_per_bar)
            if not entries:
                continue
            for t in model:
                if t['kind'] != 'line':
                    continue
                runs = []
                for b in entries:
                    bar = t['cells'][(b - 1) * steps_per_bar:b * steps_per_bar]
                    first = t['cells'][I] if b * steps_per_bar >= total else t['cells'][b * steps_per_bar]
                    rests = [i for i, c in enumerate(bar) if c is None]
                    p = rests[-1] + 1 if rests else 0
                    ok = (first not in (None, '-') and 0 < p < steps_per_bar and p >= steps_per_bar // 4
                          and all(c is None for c in bar[max(0, p - 4):p]) and bar[p] not in (None, '-'))
                    runs.append(tuple(bar) if ok else None)
                if runs[0] is None or any(r != runs[0] for r in runs):
                    continue
                bar = list(runs[0])
                lead_ins[(gname, t['name'])] = {'line': step_name, 'notes': line_text(bar, None, t['octave'])}
                p = max(i for i, c in enumerate(bar) if c is None) + 1
                for b in entries:
                    for i in range((b - 1) * steps_per_bar + p, b * steps_per_bar):
                        t['cells'][i] = None
                        t['sounding'][i] = None

    def line_cells(t, b, n):
        return t['cells'][b * steps_per_bar:(b + n) * steps_per_bar]

    def beat_cells(t, b, n):
        return {pc: r[b * steps_per_bar:(b + n) * steps_per_bar] for pc, r in t['rows'].items()}

    def beat_rows(rows):
        return {pc: ' | '.join(' '.join(''.join(r[x + j:x + j + 4]) for j in range(0, steps_per_bar, 4))
                               for x in range(0, len(r), steps_per_bar)) for pc, r in sorted(rows.items()) if 'x' in r}

    # Music written once and played in more than one place: (kind, track, its text) -> the dicts that write it
    uses = {}

    def piece(t, b, n, after_hold=None, into=None):
        """Bars b to b+n of a track as a part's content (into a part's own dict, if given): a line, tied in and out where
        its notes run across, or a beat."""
        a = b * steps_per_bar
        content = {} if into is None else into
        if t['kind'] == 'line':
            cells = line_cells(t, b, n)
            after = t['cells'][a + n * steps_per_bar if a + n * steps_per_bar < len(t['cells']) else I]
            content.update({'line': step_name, 'notes': line_text(cells, t['sounding'][a - 1] if a else None, t['octave'],
                                                                  tie_out=after == '-' if after_hold is None else after_hold)})
            uses.setdefault(('line', t['name'], content['notes']), []).append(content)
        else:
            content.update({'beat': step_name, 'rows': beat_rows(beat_cells(t, b, n))})
            uses.setdefault(('beat', t['name'], json.dumps(content['rows'], sort_keys=True)), []).append(content)
        return content

    def run(t, b, m):
        """Bars b to b+m of a track as pieces: its fewest repeating bars, each repeat a piece where it plays, and a part
        of one where the stretch ends partway through (the repeat split there, so both halves are pieces played again)."""
        cells = [bar_of(t, b + i) for i in range(m)]
        p = next(q for q in range(1, m + 1) if all(cells[i] == cells[i % q] for i in range(m)))
        if p == m:
            return [piece(t, b, m)]
        whole, rest = divmod(m, p)
        out = []
        for k in range(whole):
            at = b + k * p
            out.extend([piece(t, at, rest), piece(t, at + rest, p - rest)] if rest else [piece(t, at, p)])
        if rest:
            out.append(piece(t, b + whole * p, rest))
        return out

    def silent(t, b, n):
        if t['kind'] == 'line':
            return all(x is None for x in line_cells(t, b, n))
        return not any('x' in r for r in beat_cells(t, b, n).values())

    def bar_of(t, b):
        return tuple(line_cells(t, b, 1)) if t['kind'] == 'line' else tuple(sorted(beat_cells(t, b, 1).items()))

    sections, variations = [], []
    for (name, n, passes, intro) in groups:
        b0 = passes[0]
        parts = []
        slug = re.sub(r'[^a-z0-9]+', '-', name.lower()).strip('-')
        varied = False
        for t in model:
            if all(silent(t, b, n) for b in passes):
                continue
            same = all(bar_of(t, b + i) == bar_of(t, b0 + i) for b in passes for i in range(n))
            if same:
                # Every pass alike: the fewest bars that repeat through it, and a fill if only its last bar differs
                a = b0 * steps_per_bar
                if t['kind'] == 'line':
                    cells = line_cells(t, b0, n)
                    bars_cells = [tuple(cells[i * steps_per_bar:(i + 1) * steps_per_bar]) for i in range(n)]
                    p, fill = shortest(bars_cells)
                    after = a + n * steps_per_bar
                    after = t['cells'][after if after < len(t['cells']) else I]
                    # A pass of the part runs into the next pass, or, for the last, into what follows the section
                    body_out = (p < n and cells[0] == '-') or (not fill and after == '-')
                    part = piece(t, b0, p, after_hold=body_out, into={'track': t['name']})
                    if fill:
                        part['endWith'] = {'line': step_name, 'notes': line_text(cells[(n - 1) * steps_per_bar:], t['sounding'][a + (n - 1) * steps_per_bar - 1],
                                                                                 t['octave'], tie_out=after == '-')}
                else:
                    rows = beat_cells(t, b0, n)
                    bars_cells = [tuple((pc, r[i * steps_per_bar:(i + 1) * steps_per_bar]) for pc, r in sorted(rows.items())) for i in range(n)]
                    p, fill = shortest(bars_cells, cut=True)
                    part = piece(t, b0, p, into={'track': t['name']})
                    if fill:
                        part['endWith'] = {'beat': step_name, 'rows': beat_rows({pc: r[(n - 1) * steps_per_bar:] for pc, r in rows.items()})}
            elif all(bar_of(t, b + i) == bar_of(t, b0 + i) for b in passes for i in range(n - 1)):
                # Passes that differ only in their last bar: what they share, as its fewest repeating bars, and a fill that
                # is a variation item, each pass's own last bar
                varied = True
                bars_cells = [bar_of(t, b0 + i) for i in range(n - 1)]
                p = next(q for q in range(1, n) if (t['kind'] == 'beat' or (n - 1) % q == 0 or n % q == 0)
                         and all(bars_cells[i] == bars_cells[i % q] for i in range(n - 1)))
                if t['kind'] == 'line':
                    part = piece(t, b0, p, after_hold=line_cells(t, b0, 1)[0] == '-', into={'track': t['name']})
                else:
                    part = piece(t, b0, p, into={'track': t['name']})
                part['endWith'] = {'play': [{'variation': f'{slug}-pass', 'options': [piece(t, b + n - 1, 1) for b in passes]}]}
            else:
                # Passes that differ: a "play" list, the bars every pass shares as their repeating pieces, and where they
                # part a variation item, an option a pass, picked in turn
                varied = True
                items, i = [], 0
                while i < n:
                    alike = all(bar_of(t, b + i) == bar_of(t, b0 + i) for b in passes)
                    j = i + 1
                    while j < n and all(bar_of(t, b + j) == bar_of(t, b0 + j) for b in passes) == alike:
                        j += 1
                    if alike:
                        items.extend(run(t, b0 + i, j - i))
                    else:
                        items.append({'variation': f'{slug}-pass', 'options': [piece(t, b + i, j - i) for b in passes]})
                    i = j
                part = {'track': t['name'], 'play': items}
            if (name, t['name']) in lead_ins:
                part['leadIn'] = lead_ins[(name, t['name'])]
            parts.append(part)
        for (lead_section, lead_track), lead in lead_ins.items():
            if lead_section == name and not any(p['track'] == lead_track for p in parts):
                parts.append({'track': lead_track, 'line': step_name, 'notes': ' | '.join(['. ' * (steps_per_bar - 1) + '.'] * n), 'leadIn': lead})
        if varied:
            variations.append({'name': f'{slug}-pass', 'options': len(passes), 'pick': 'cycle'})
        chords = bar_chords[b0:b0 + n]
        cp, _ = shortest([(c,) for c in chords], cut=False)
        if _:
            cp = n
        section = {'name': name, 'bars': n, 'chords': ' | '.join(chords[:cp]), 'parts': parts}
        if len(passes) > 1:
            section['exits'] = [{'when': f'pass < {len(passes)}', 'then': name}]
        sections.append(section)
    first_loop = next(g[0] for g in groups if not g[3]) if chosen else next(sec['name'] for sec in sections if not sec['name'].startswith('intro'))
    for i, sec in enumerate(sections):
        nxt = sections[i + 1]['name'] if i + 1 < len(sections) else first_loop
        sec.setdefault('exits', []).append({'then': nxt})

    # Music played in more than one place: one of the song's own patterns, each place naming it
    song_patterns, count = {}, {}
    for (kind, track, _), used in uses.items():
        if len(used) < 2:
            continue
        tslug = re.sub(r'[^a-z0-9]+', '-', track.lower()).strip('-')
        count[tslug] = count.get(tslug, 0) + 1
        pid = f'{tslug}-{count[tslug]}'
        song_patterns[pid] = {k: v for k, v in used[0].items() if k in ('line', 'notes', 'beat', 'rows')}
        for content in used:
            for key in ('line', 'notes', 'beat', 'rows'):
                content.pop(key, None)
            content['pattern'] = pid
    # A play list's item naming a pattern alone is just its name, and one named again straight after itself is played
    # that many times
    def plain(items):
        named = [it['pattern'] if isinstance(it, dict) and set(it) == {'pattern'} else it for it in items]
        for it in named:
            if isinstance(it, dict) and 'options' in it:
                it['options'] = [o['pattern'] if isinstance(o, dict) and set(o) == {'pattern'} else o for o in it['options']]
        out = []
        for it in named:
            last = out[-1] if out else None
            if isinstance(it, str) and (last == it or (isinstance(last, dict) and set(last) == {'pattern', 'times'} and last['pattern'] == it)):
                out[-1] = {'pattern': it, 'times': (last['times'] if isinstance(last, dict) else 1) + 1}
            else:
                out.append(it)
        return out
    for sec in sections:
        for part in sec['parts']:
            for holder in (part, part.get('endWith'), part.get('leadIn')):
                if isinstance(holder, dict) and 'play' in holder:
                    holder['play'] = plain(holder['play'])

    tracks = [t['meta'] for t in sorted(model, key=lambda t: (t['kind'] != 'beat', t.get('mean', 0)))]
    out = {'format': 'lunelle-song/3', 'about': f'Converted from SMPS: {os.path.basename(src)}. Its key and chords were found from its notes.',
           'tempo': round(bpm, 2), 'scale': scale_text, 'voices': 48, 'tracks': tracks, 'sections': sections}
    if song_patches:
        out['patches'] = song_patches
    if variations:
        out['variations'] = variations
    if song_patterns:
        out['patterns'] = song_patterns
    # The sections last: what they play is above them
    out['sections'] = out.pop('sections')
    if '--hooks' in sys.argv:
        out['hooks'] = sys.argv[sys.argv.index('--hooks') + 1].split(',')
    os.makedirs(os.path.join(outdir, 'Songs'), exist_ok=True)
    open(os.path.join(outdir, 'Songs', f'{song}.song.json'), 'w').write(json.dumps(out, indent=1))
    report.append(f'  key {scale_text}; sections ' + ', '.join(
        sec['name'] + (f" x{sec['exits'][0]['when'].split()[-1]}" if 'when' in sec['exits'][0] else '') for sec in sections)
        + f'; {len(song_patterns)} patterns of its own; lead-ins ' + (', '.join(f'{t} into {s}' for s, t in lead_ins) or 'none'))
    report.append('  chords: ' + ' / '.join(f"{sec['name']}: {sec['chords']}" for sec in sections))

    # The kit, each piece a drum patch, at the gain its channel had against the drums' where it joined them

    kit = {'format': 'lunelle-kit/1', 'about': f'Drums for {song}', 'pieces': []}
    os.makedirs(os.path.join(outdir, 'Kits'), exist_ok=True)
    for piece in drum_rows:
        src_patch = os.path.join(drumdir, f'{piece}.patch.json')
        if not os.path.exists(src_patch):
            report.append(f'  no drum patch for {piece}: using the snare')
            src_patch = os.path.join(drumdir, 'snare.patch.json')
        open(os.path.join(pdir, f'drum-{piece}.patch.json'), 'w').write(open(src_patch).read())
        entry = {'piece': piece, 'patch': f'{song}/drum-{piece}'}
        if piece_gain.get(piece):
            entry['gainDb'] = piece_gain[piece]
        kit['pieces'].append(entry)
    open(os.path.join(outdir, 'Kits', f'{song}-drums.kit.json'), 'w').write(json.dumps(kit, indent=1))
    print('\n'.join(report))


PSG_ENVELOPES = {
    2: {
        1: [0,0,0,1,1,1,2,2,2,3,3,3,4,4,4,5,5,5,6,6,6,7],
        2: [0,2,4,6,8,16],
        3: [0,0,1,1,2,2,3,3,4,4,5,5,6,6,7,7],
        4: [0,0,2,3,4,4,5,5,5,6],
        5: [0]*10 + [1]*14 + [2]*8 + [3]*8 + [4],
        6: [3,3,3,2,2,2,2,1,1,1,0,0,0,0],
        7: [0]*6 + [1]*5 + [2]*5 + [3]*3 + [4]*3 + [5]*3 + [6, 7],
        8: [0]*5 + [1]*5 + [2]*6 + [3]*5 + [4]*5 + [5]*6 + [6]*5 + [7]*3,
        9: list(range(16)),
        10: [0]*10 + [1]*30 + [2]*10 + [3]*10 + [4],
        11: [4,4,4,3,3,3,2,2,2,1,1,1,1,1,1,1,2,2,2,2,2,3,3,3,3,3,4],
        12: [4,4,3,3,2,2] + [1]*20 + [2]*20 + [3]*20 + [4]*20 + [5]*10,
    },
    # Sonic 3's, from its driver's VolEnv tables. Those ending 83h cut the note: a step at 15 (silent) for them
    3: {
        1: [2, 15],
        2: [0, 2, 4, 6, 8, 16, 15],
        8: [0, 0, 0, 2, 3, 3, 4, 5, 6, 7, 8, 9, 10, 11, 14, 15, 15],
        10: [1, 0, 0, 0, 0, 1, 1, 1, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 5, 5],
        12: [0, 0, 1, 1, 3, 3, 4, 5, 15],
    },
}


def write_psg(pdir, voice, driver, tps=37.0):
    """A square wave, its envelope the driver's: 2 dB a step, a step a tick, fitted to a steady decay and a fall."""
    path = os.path.join(pdir, f'psg-{voice:02x}.patch.json')
    if os.path.exists(path):
        return
    env = PSG_ENVELOPES.get(driver, PSG_ENVELOPES[2]).get(voice, [0])
    peak = min(env)
    start = env[0]
    # Rising first (a soft start): an attack over the ticks it takes to reach its loudest
    rise = env.index(peak)
    attack = max(0.002, rise / tps) if start > peak else 0.002
    after = env[rise:]
    end_db = 2 * (after[-1] - peak)
    if end_db >= 28:
        # Gone: a steady fall to silence at its mean rate
        secs = len(after) / tps
        shape = f'adsr {attack:.3g} {60 * secs / max(end_db, 1):.3g} 0 0.05 steady'
    elif end_db > 0:
        secs = len(after) / tps
        shape = f'adsr {attack:.3g} {60 * secs / end_db:.3g} {10 ** (-end_db / 20):.3g} 0.05 steady'
    else:
        shape = f'adsr {attack:.3g} 0.1 1 0.05'
    p = {'format': 'lunelle-patch/2', 'about': f'A PSG square wave, its volume envelope the driver\'s tone {voice:02X}',
         'operators': [{'name': 'square', 'kind': 'pulse', 'envelope': shape, 'level': 0.5}],
         'out': [{'op': 'square'}]}
    open(path, 'w').write(json.dumps(p, indent=1))


if __name__ == '__main__':
    main()
