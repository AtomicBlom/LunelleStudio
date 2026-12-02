"""Writes SixteenBit's two original zone songs (meadow-run, palm-ridge), their patterns, the zone cues and hooks.

Every line, beat and strum is checked bar by bar before anything is written.
Usage: python -I zone_songs.py <SixteenBit folder>
"""
import json, os, re, sys

root = sys.argv[1]
STEPS = {'sixteenths': 16, 'eighths': 8, 'quarters': 4}


def bars_of_line(notes, step, where):
    for i, bar in enumerate(notes.split('|')):
        n = len(bar.split())
        if n != STEPS[step]:
            raise SystemExit(f'{where}: bar {i + 1} has {n} steps, not {STEPS[step]}: {bar!r}')
    return len(notes.split('|'))


def bars_of_beat(rows, where):
    counts = set()
    for piece, row in rows.items():
        bars = row.replace(' ', '').split('|')
        for i, bar in enumerate(bars):
            if len(bar) != 16:
                raise SystemExit(f'{where} {piece}: bar {i + 1} has {len(bar)} steps: {bar!r}')
        counts.add(len(bars))
    if len(counts) != 1:
        raise SystemExit(f'{where}: rows differ in length')
    return counts.pop()


TOKEN = re.compile(r"^(\^?)([b#]*)([1-9])([',]*)(~?)$")


def third_below(notes):
    """The line a diatonic third lower, accidentals dropped: a harmony that stays in the scale."""
    out = []
    for bar in notes.split('|'):
        toks = []
        for t in bar.split():
            m = TOKEN.match(t)
            if not m:
                toks.append(t)
                continue
            acc, deg, marks, slide = m.group(1), int(m.group(3)), m.group(4), m.group(5)
            octave = marks.count("'") - marks.count(',')
            pos = (deg - 1) + 7 * octave - 2
            d, o = pos % 7 + 1, pos // 7
            toks.append(acc + str(d) + ("'" * o if o > 0 else ',' * -o) + slide)
        out.append(' '.join(toks))
    return ' | '.join(out)


def check_part(p, where):
    if 'line' in p:
        return bars_of_line(p['notes'], p['line'], where)
    if 'beat' in p:
        return bars_of_beat(p['rows'], where)
    if 'strum' in p:
        for i, bar in enumerate(p['notes'].replace(' ', '').split('|')):
            if len(bar) != STEPS[p['strum']]:
                raise SystemExit(f'{where}: strum bar {i + 1} is {len(bar)} long')
    return None


def write(path, obj):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(obj, f, indent=1, ensure_ascii=False)
        f.write('\n')


# ---- What every melodic sound gets: a low-pass the "submerge" macro (0) closes, and a send to the space it opens ----
def submerge(set_=None, wobble=False):
    s = dict(set_ or {})
    s['filter'] = {'kind': 'lowPass', 'cutoff': 15000}
    macros = [
        {'macro': 0, 'target': 'filterOctaves', 'from': 0, 'to': -4},
        {'macro': 0, 'target': 'gain', 'from': 1, 'to': 1.6},
        {'macro': 0, 'target': 'sendSpace', 'from': 0, 'to': 0.45},
    ]
    if wobble:
        macros.append({'macro': 0, 'target': 'vibratoDepth', 'from': 1, 'to': 2.5})
    s['macros'] = macros
    return {'set': s}


def derived(base, vibrato=None):
    entry = submerge({f'vibrato.{k}': v for k, v in (vibrato or {}).items()}, wobble=bool(vibrato))
    entry['base'] = base
    return {'base': entry.pop('base'), **entry}


FOLLOW = [{'macro': 'submerge', 'follow': 'zone/underwater', 'from': 0, 'to': 1}]


def track(name, sound, level, octave=None, pan=None, kit=False, melodic=True):
    t = {'name': name, ('kit' if kit else 'patch'): sound, 'level': level}
    if octave is not None:
        t['octave'] = octave
    if pan is not None:
        t['pan'] = pan
    if melodic and not kit:
        t['macros'] = FOLLOW
    return t


def song(sid, data, patterns, sections, hook_class):
    for pid, (notes, step, about) in patterns.items():
        bars_of_line(notes, step, f'pattern {pid}')
        write(os.path.join(root, 'Patterns', sid, f'{pid}.pattern.json'),
              {'format': 'lunelle-pattern/1', 'kind': 'line', 'about': about, 'step': step, 'notes': notes})
    for sec in sections:
        for p in sec['parts']:
            n = check_part(p, f"{sid} {sec['name']} {p['track']} {p.get('name', '')}")
            if n and n > sec['bars']:
                raise SystemExit(f"{sid} {sec['name']}: a part is {n} bars in a {sec['bars']}-bar section")
            if 'endWith' in p:
                check_part(p['endWith'], f"{sid} {sec['name']} {p['track']} fill")
        sec['chords'].count('|') + 1 == sec['bars'] or sys.exit(f"{sid} {sec['name']}: chords don't fill {sec['bars']} bars")
    data['sections'] = sections
    write(os.path.join(root, 'Songs', f'{sid}.song.json'), data)
    names = ', '.join('Section ' + re.sub(r'[^a-z0-9]', '', s['name'].lower()) for s in sections)
    with open(os.path.join(root, 'Songs', f'{hook_class}.cs'), 'w', encoding='utf-8', newline='\n') as f:
        f.write('using BinaryVibrance.Lunelle.Music;\n\nnamespace SixteenBit.Songs;\n\n'
                f'static partial class {hook_class}\n{{\n'
                '\t// The song file\'s "hooks": ["ConsoleOutput"], run once the rest is built: the console\'s output stage on its master\n'
                f'\tstatic partial void ConsoleOutput(Song song, {names}) =>\n\t\tCatalog.UseConsoleOutput(song);\n}}\n')


CUES = {'zone/speed': None, 'zone/underwater': None, 'zone/act': None}
EFFECTS = {'space': [{'fx': 'reverb', 'decaySeconds': 2.4}]}
SUBMERGED = ['dive', 'depths', 'surface']


def sweeps(tracks, frm, to):
    return [{'track': t, 'macro': 'submerge', 'from': frm, 'to': to} for t in tracks]


# =====================================================================================================================
# meadow-run: a sunny, bouncing hillside run in G major, on Green Hill's voices
# =====================================================================================================================
LEAD_A = ('3 - 5 . 1\' - 7 6 - 5 . 6 - . 4 . | 5 - - - - - . 2 - 4 . 5 - 7 - . | '
          '6 - - . 1\' - 6 . 3\' - 2\' 1\' - . 7 . | 7 - 5 . 3 - - . 4 - 6 . 1\' - - . | '
          '3 - 5 . 1\' - 7 6 - 5 . 6 - . 4 . | 5 - - - 2\' - 1\' . 1\' - - . 7 - 6 . | '
          '6 - 4 . 1\' - 6 . 7 - 5 . 2\' - 7 . | 1\' - - - - - - - - - . . 5 6 7 .')
LEAD_B = ('3 - 5 . 1\' - 7 6 - 5 . 6 - . 4 . | 5 - - - - - . 2 - 4 . 5 - 7 - . | '
          '6 - - . 1\' - 6 . 3\' - 2\' 1\' - . 7 . | 7 - 5 . 3 - - . 4 - 6 . 1\' - - . | '
          '3\' - 2\' . 1\' - 5 . 6 - 1\' . 4\' - 3\' . | 2\' - - - 7 . 5 . 6 - 7 . 1\' - 3\' . | '
          '4\' - 3\' . 2\' - 1\' . 7 - 2\' . 5\' - 4\' . | 3\' - - - 1\' - - - - - . . . . . .')
BRIDGE = ('6 - - - 5 - 6 . 1\' - - - 7 - 6 . | 7 - - - 5 - - . 3 - 5 . 7 - - . | '
          '1\' - - - 7 - 6 . 4 - 6 . 1\' - 2\' . | 3\' - - - - - 2\' . 1\' - - - 5 - - . | '
          '6 - - - 5 - 6 . 1\' - - - 7 - 6 . | 7 - - - 5 - - . 3 - 5 . 7 - - . | '
          '2\' - 1\' . 6 - 4 . 6 - 1\' . 2\' - 4\' . | 5\' - - - 4\' - 2\' . 7 - 2\' . 5 - 7 .')
SPRINT = ('^1\' . 6 . ^4\' . 1\' . 6 - 4 . 6 - 1\' . | ^2\' . 7 . ^5\' . 2\' . 7 - 5 . 7 - 2\' . | '
          '^3\' . 7 . ^5\' . 3\' . 7 - 5 . 7 - 3\' . | ^1\' . 6 . ^3\' . 1\' . 6 - 3\' . 4\' - 5\' .')
DEPTHS = ('3\' - - - - - - - 1\' - - - 2\' - - - | 1\' - - - - - - - 6 - - - - - - - | '
          '5 - - - - - 3 . 5 - - - 1\' - - - | 7 - - - - - - - - - - - . . . . | '
          '3\' - - - - - - - 4\' - - - 3\' - - - | 1\' - - - - - - - 6 - - - 4 - - - | '
          '6 - - - - - 5 . 4 - - - 2 - - - | 5 - - - - - - - - - - - . . . .')

mr_patterns = {
    'lead-a': (LEAD_A, 'sixteenths', 'The run\'s tune: a statement that lands home'),
    'lead-b': (LEAD_B, 'sixteenths', 'The run\'s tune, answered: its second half climbs instead'),
    'harmony-a': (third_below(LEAD_A), 'sixteenths', 'lead-a a third below, in the scale'),
    'harmony-b': (third_below(LEAD_B), 'sixteenths', 'lead-b a third below, in the scale'),
    'bridge': (BRIDGE, 'sixteenths', 'The bridge\'s tune, over the relative minor'),
    'bridge-harmony': (third_below(BRIDGE), 'sixteenths', 'The bridge a third below'),
    'sprint': (SPRINT, 'sixteenths', 'Accented arpeggios for top speed'),
    'depths': (DEPTHS, 'sixteenths', 'Long notes for under the water'),
    'bass-run': ('^1 . 1\' . 5 . 1 1\' . 1 . 1\' ^5 . 3 .', 'sixteenths', 'The bouncing bass: root, octave pops and a fifth'),
    'bass-stroll': ('1 - - - - - 5 . 1\' - - - 5 - 3 .', 'sixteenths', 'The bass at a walk'),
    'bass-pump': ('1 1\' 1 1\' 1 1\' 1 1\' 1 1\' 1 1\' 1 1\' 5 1\'', 'sixteenths', 'Octaves every sixteenth'),
    'arps': ('1 3 5 1\' 5 3 1 3 5 1\' 3\' 1\' 5 3 5 3', 'sixteenths', 'Arpeggios over the chords'),
}

mr_melodic = ['bass', 'bass2', 'lead', 'harmony', 'stabs', 'sparkle', 'pad', 'arps', 'counter']
mr_tracks = [
    track('drums', 'ghz-drums', -3, kit=True),
    track('hats', 'ghz-drums', -12, kit=True),
    track('bass', 'ghz/fm-05', -22, octave=1),
    track('bass2', 'ghz/fm-01', -16, octave=2),
    track('lead', 'lead', -15, octave=3),
    track('harmony', 'harmony', -21, octave=3, pan=-0.5),
    track('stabs', 'ghz/fm-07', -27, octave=3, pan=0.3),
    track('sparkle', 'ghz/fm-02', -23, octave=4, pan=0.5),
    track('pad', 'ghz/fm-08', -21, octave=2),
    track('arps', 'ghz/psg-01', -10, octave=4, pan=-0.3),
    track('counter', 'ghz/psg-05', -10, octave=4, pan=0.3),
]
mr_patches = {
    'ghz/fm-05': submerge(), 'ghz/fm-01': submerge(), 'ghz/fm-07': submerge(), 'ghz/fm-02': submerge(),
    'ghz/fm-08': submerge(), 'ghz/psg-01': submerge(), 'ghz/psg-05': submerge(),
    'lead': derived('ghz/fm-06', {'rate': 6.0, 'depth': 0.234, 'delay': 0.217}),
    'harmony': derived('ghz/fm-04', {'rate': 6.0, 'depth': 0.15, 'delay': 0.25}),
}

ACT1, ACT2 = 'zone/act is Act1', 'zone/act is Act2'
STAB = {'strum': 'sixteenths', 'notes': '..D_ ..D_ ..D_ ..D_', 'voicing': 'close', 'spread': 0}


def basses(pattern, extra=None):
    """The bass, on Act 1's slap voice or Act 2's rounder one."""
    return [{'track': 'bass', 'pattern': pattern, 'overChords': True, 'when': ACT1, **(extra or {})},
            {'track': 'bass2', 'pattern': pattern, 'overChords': True, 'when': ACT2, **(extra or {})}]


def tune(sid, a, b=None, harm_a=None, harm_b=None, cond=None, **extra):
    """The lead (a, or a and b in turn by the phrase variation), and in Act 2 its harmony a third below."""
    parts = []
    for n, pat, harm in ((1, a, harm_a), (2, b, harm_b)):
        if pat is None:
            continue
        when = ' and '.join(c for c in (cond, f'phrase is {n}' if b else None) if c)
        lead = {'track': 'lead', 'name': pat, 'pattern': f'{sid}/{pat}', 'onPhrase': True, **extra}
        if when:
            lead['when'] = when
        parts.append(lead)
        if harm:
            parts.append({'track': 'harmony', 'name': harm, 'pattern': f'{sid}/{harm}', 'onPhrase': True,
                          'when': ' and '.join(c for c in (ACT2, when) if c), **extra})
    return parts


RUN_CHORDS = 'I IV | V | VI | III IV | I IV | V VI | IV V | I'
mr_sections = [
    {
        'name': 'intro', 'bars': 4, 'chords': 'IV | V | III VI | II V',
        'about': 'Stabs and a falling arpeggio over a kick, into a snare pickup. Slow (speed under 0.3) goes to the stroll; otherwise the run',
        'parts': [
            {'track': 'drums', 'beat': 'sixteenths', 'rows': {
                'kick': 'x... .... x... .... | x... .... x... .... | x... .... x... .... | x... .... .... ....',
                'snare': '.... .... .... .... | .... .... .... .... | .... .... .... .... | x.x. x.x. xxxx XXXX'}},
            *basses('meadow-run/bass-stroll'),
            {'track': 'stabs', **STAB},
            {'track': 'sparkle', 'line': 'sixteenths', 'notes': '1\' 5 3 1 . . . . 3\' 1\' 5 3 . . . .', 'overChords': True},
        ],
        'exits': [{'when': 'zone/speed < 0.3', 'then': 'stroll'}, {'then': 'run'}],
    },
    {
        'name': 'stroll', 'bars': 8, 'chords': RUN_CHORDS,
        'about': 'Walking pace: half-time drums, the bass at a walk, and the tune played softly on the harmony voice. Picks up into the run past 0.35',
        'parts': [
            {'track': 'drums', 'beat': 'sixteenths', 'rows': {'kick': 'x... .... .... ..x.', 'snare': '.... .... x... ....'}},
            {'track': 'hats', 'beat': 'sixteenths', 'rows': {'hat-closed': 'x... x... x... x...'}, 'velocity': 0.6},
            *basses('meadow-run/bass-stroll'),
            {'track': 'harmony', 'name': 'tune, softly', 'pattern': 'meadow-run/lead-a', 'velocity': 0.6, 'onPhrase': True},
            {'track': 'stabs', 'strum': 'sixteenths', 'notes': 'd_.. .... d_.. ....', 'voicing': 'close', 'spread': 0},
            {'track': 'counter', 'line': 'eighths', 'notes': '1 . . 5 . . 3 .', 'overChords': True, 'when': ACT2},
        ],
        'exits': [{'when': 'zone/underwater > 0.5', 'then': 'dive'}, {'when': 'zone/speed > 0.35', 'then': 'run'}, {'then': 'stroll'}],
    },
    {
        'name': 'run', 'bars': 8, 'chords': RUN_CHORDS,
        'about': 'The main tune at a run. The drums pick a groove (and its fill) at random, the tune states and answers in turn, '
                 'the hats swell with the speed and double past 0.75, where the sparkle doubles the tune an octave up. '
                 'Act 2 swaps the stabs for arpeggios, rounds the bass and harmonises the tune',
        'parts': [
            {'track': 'drums', 'name': 'groove 1', 'beat': 'sixteenths', 'when': 'groove is 1',
             'rows': {'kick': 'x... ..x. x... ....', 'snare': '.... x... .... x...'},
             'endWith': {'beat': 'sixteenths', 'rows': {'kick': 'x... ..x. .... ....', 'snare': '.... x... x.xx x.XX'}}},
            {'track': 'drums', 'name': 'groove 2', 'beat': 'sixteenths', 'when': 'groove is 2',
             'rows': {'kick': 'x... ..x. ..x. ....', 'snare': '.... x... .... x..o'},
             'endWith': {'beat': 'sixteenths', 'rows': {'kick': 'x... ..x. ..x. ....', 'snare': '.... x..x .xx. XXXX'}}},
            {'track': 'drums', 'name': 'groove 3', 'beat': 'sixteenths', 'when': 'groove is 3',
             'rows': {'kick': 'x..x ..x. x... ..x.', 'snare': '.... x... .o.. x...'},
             'endWith': {'beat': 'sixteenths', 'rows': {'kick': 'x... x... x... x...', 'snare': '5566 7788 99XX XXXX'}}},
            {'track': 'hats', 'name': 'eighths', 'beat': 'sixteenths', 'rows': {'hat-closed': 'x.x. x.x. x.x. x.x.'}, 'level': 'zone/speed'},
            {'track': 'hats', 'name': 'doubled', 'beat': 'sixteenths', 'rows': {'hat-closed': '.o.o .o.o .o.o .o.o'}, 'when': 'zone/speed > 0.75'},
            *basses('meadow-run/bass-run'),
            *tune('meadow-run', 'lead-a', 'lead-b', 'harmony-a', 'harmony-b'),
            {'track': 'sparkle', 'name': 'tune up an octave', 'pattern': 'meadow-run/lead-a', 'when': 'zone/speed > 0.75 and phrase is 1', 'onPhrase': True},
            {'track': 'sparkle', 'name': 'answer up an octave', 'pattern': 'meadow-run/lead-b', 'when': 'zone/speed > 0.75 and phrase is 2', 'onPhrase': True},
            {'track': 'stabs', **STAB, 'when': ACT1},
            {'track': 'arps', 'pattern': 'meadow-run/arps', 'overChords': True, 'when': ACT2},
        ],
        'exits': [{'when': 'zone/underwater > 0.5', 'then': 'dive'}, {'when': 'zone/speed > 0.85', 'then': 'sprint'},
                  {'when': 'zone/speed < 0.25', 'then': 'stroll'}, {'when': 'pass < 2', 'then': 'run'}, {'then': 'bridge'}],
    },
    {
        'name': 'bridge', 'bars': 8, 'chords': 'VI | III | IV | I | VI | III | II | V',
        'about': 'A turn to the relative minor, the tune lower and longer; then back to the run',
        'parts': [
            {'track': 'drums', 'beat': 'sixteenths', 'rows': {'kick': 'x... .... x.x. ....', 'snare': '.... x... .... x...'},
             'endWith': {'beat': 'sixteenths', 'rows': {'kick': 'x... .... .... ....', 'snare': '.... x... xxxx XXXX'}}},
            {'track': 'hats', 'beat': 'sixteenths', 'rows': {'hat-closed': 'x.x. x.x. x.x. x.x.'}, 'level': 'zone/speed'},
            *basses('meadow-run/bass-run'),
            *tune('meadow-run', 'bridge', harm_a='bridge-harmony'),
            {'track': 'stabs', 'strum': 'sixteenths', 'notes': 'D_.. ..D_ ..D_ ....', 'voicing': 'close', 'spread': 0},
            {'track': 'counter', 'line': 'eighths', 'notes': '5 . 3 . 1 . 3 .', 'overChords': True, 'when': ACT2},
        ],
        'exits': [{'when': 'zone/underwater > 0.5', 'then': 'dive'}, {'then': 'run'}],
    },
    {
        'name': 'sprint', 'bars': 4, 'chords': 'IV | V | III | VI',
        'about': 'Top speed (over 0.85): four on the floor, the bass in octaves, the tune broken into accented arpeggios. Up to four times while the speed holds',
        'parts': [
            {'track': 'drums', 'beat': 'sixteenths', 'rows': {'kick': 'x... x... x... x...', 'snare': '.... X... .... X.xx'},
             'endWith': {'beat': 'sixteenths', 'rows': {'kick': 'x... x... x... x...', 'snare': '.... X... 7788 99XX'}}},
            {'track': 'hats', 'beat': 'sixteenths', 'rows': {'hat-closed': 'xoxo xoxo xoxo xoxo'}},
            *basses('meadow-run/bass-pump'),
            *tune('meadow-run', 'sprint'),
            {'track': 'sparkle', 'pattern': 'meadow-run/arps', 'overChords': True},
        ],
        'exits': [{'when': 'zone/speed > 0.85 and pass < 4', 'then': 'sprint'}, {'then': 'run'}],
    },
    {
        'name': 'dive', 'bars': 2, 'chords': 'VI | V',
        'about': 'Into the water: everything melodic closes down to the depths\' muffle across two bars, over a falling arpeggio',
        'parts': [
            {'track': 'drums', 'beat': 'sixteenths', 'rows': {'kick': 'x... .... .... .... | x... .... .... ....'}},
            *basses('meadow-run/bass-stroll'),
            {'track': 'sparkle', 'line': 'sixteenths', 'notes': '5\' 3\' 1\' 5 3 1 5, 3, 1, . . . . . . . | 5\' 3\' 1\' 5 3 1 5, 3, 1, . . . . . . .', 'overChords': True},
        ],
        'exits': [{'then': 'depths'}],
    },
    {
        'name': 'depths', 'bars': 8, 'chords': 'VI | IV | I | V | VI | IV | II | V',
        'about': 'Under the water (over 0.5): a muffled, echoing pad, bubbling arpeggios, the bass and a soft kick, and long notes with a wider vibrato. Surfaces under 0.5',
        'parts': [
            {'track': 'drums', 'beat': 'sixteenths', 'rows': {'kick': 'x... .... .... ....'}, 'velocity': 0.6},
            *basses('meadow-run/bass-stroll', {'velocity': 0.7}),
            {'track': 'pad', 'strum': 'sixteenths', 'notes': 'D... .... .... ....', 'voicing': 'close'},
            {'track': 'sparkle', 'line': 'sixteenths', 'notes': '1 . 5 . 1\' . 5 . 3\' . 1\' . 5 . 3 .', 'overChords': True, 'velocity': 0.6},
            *tune('meadow-run', 'depths', velocity=0.7),
            {'track': 'counter', 'line': 'quarters', 'notes': '5 . 3 .', 'overChords': True, 'when': ACT2},
        ],
        'exits': [{'when': 'zone/underwater < 0.5', 'then': 'surface'}, {'then': 'depths'}],
    },
    {
        'name': 'surface', 'bars': 2, 'chords': 'IV | V',
        'about': 'Breaking the surface: a rising arpeggio over a snare roll, back into the run',
        'parts': [
            {'track': 'drums', 'beat': 'sixteenths', 'rows': {
                'kick': 'x... x... x... x... | x... x... x... x...',
                'snare': '3333 4444 5555 6666 | 7777 8888 9999 XXXX'}},
            *basses('meadow-run/bass-pump'),
            {'track': 'sparkle', 'line': 'sixteenths', 'notes': '1, 3, 5, 1 3 5 1\' 3\' 5\' . . . . . . . | 1, 3, 5, 1 3 5 1\' 3\' 5\' . . . . . . .', 'overChords': True},
        ],
        'exits': [{'then': 'run'}],
    },
]

song('meadow-run', {
    'format': 'lunelle-song/3',
    'cues': CUES,
    'about': 'An original hillside run in G major at 150, on Green Hill\'s voices and drums (by reference, so fixes to them '
             'reach this too). Speed picks the arrangement: a stroll under 0.3, the run, and a sprint past 0.85; the hats '
             'follow it. Underwater muffles every melodic voice at once (filter, reverb and vibrato follow the cue through '
             'the submerge macro; ramp the cue for a gentler plunge), and the arrangement dives into the depths as the '
             'section ends, surfacing the same way. Act 2 rounds the bass, swaps stabs for arpeggios and harmonises '
             'the tune. The drums pick a groove at random each time round; the tune states and answers in turn',
    'tempo': 150,
    'scale': 'G major',
    'voices': 48,
    'effects': EFFECTS,
    'hooks': ['ConsoleOutput'],
    'variations': [
        {'name': 'groove', 'options': 3, 'pick': 'random', 'weights': [3, 2, 1]},
        {'name': 'phrase', 'options': 2, 'pick': 'cycle'},
    ],
    'patches': mr_patches,
    'tracks': mr_tracks,
}, mr_patterns, mr_sections, 'MeadowRun')

# =====================================================================================================================
# palm-ridge: a bright, bouncing coastal ridge in D major with a flat seven, on Emerald Hill's voices
# =====================================================================================================================
CRUISE_A = ('. . 5 . 1\' . 2\' . 3\' - - . 2\' 1\' . . | b7 - - - - . 4 . 6 . b7 . 1\' - 6 . | '
            '4 - - . 6 . 1\' . 2\' - 1\' . 6 - - . | 5 - - - - - . . 3 . 5 . 6 . 5 . | '
            '. . 5 . 1\' . 2\' . 3\' - - . 5\' - 3\' . | 4\' - - . 2\' . b7 . 1\' - - . 2\' . 4\' . | '
            '3\' - 1\' . 6 - - . 2\' - 7 . 5 - 2\' . | 1\' - - - - - - - . . . . 5 6 7 .')
CRUISE_B = ('. . 5 . 1\' . 2\' . 3\' - - . 2\' 1\' . . | b7 - - - - . 4 . 6 . b7 . 1\' - 6 . | '
            '4 - - . 6 . 1\' . 2\' - 1\' . 6 - - . | 5 - - - - - . . 3 . 5 . 6 . 5 . | '
            '3\' - 2\' 1\' . 5 . . 6 - 1\' . 3\' - 5\' . | 4\' - - - 2\' . 1\' . b7 - - . 4 - 6 . | '
            '1\' - - . 6 . 4 . 7 - 2\' . 5\' - 4\' . | 3\' - - - 2\' - - - 1\' - - - . . . .')
HILLTOP = ('6 - - - 1\' - - . 3\' - - - 2\' 1\' 7 6 | 4 - - - - - 6 . 1\' - - . 6 - 4 . | '
           '5 - - - 3 - - . 1 - 3 . 5 - 1\' . | 7 - - - - - 5 . 2\' - - . 7 - - . | '
           '6 - - - 1\' - - . 3\' - - - 4\' 3\' 2\' 1\' | 2\' - - - 1\' - 6 . 4 - 6 . 1\' - - . | '
           '2\' - - . 1\' - 6 . 4 - 6 . 2\' - 1\' . | 7 - - - 5 - - - 2\' - - - 4\' - 5\' .')
BOOST = ('^1\' . 5 . ^3\' . 1\' . 5\' - 3\' . 1\' - 5 . | ^b7 . 4 . ^2\' . b7 . 4\' - 2\' . b7 - 4 . | '
         '^1\' . 6 . ^4\' . 1\' . 6\' - 4\' . 1\' - 6 . | ^2\' . 7 . ^5\' . 2\' . 7 - 5 . 2\' 3\' 4\' #4\'')
LAGOON = ('6 - - - - - - - 5 - - - 4 - - - | 3 - - - - - - - . . . . 5 - - - | '
          '6 - - - 1\' - - - 3\' - - - 2\' - 1\' - | 7 - - - - - - - - - - - . . . . | '
          '6 - - - - - - - 5 - - - 4 - - - | 3 - - - - - 5 - 1\' - - - - - - - | '
          '2\' - - - 1\' - - - 6 - - - 4 - - - | 5 - - - - - - - - - - - . . . .')

pr_patterns = {
    'cruise-a': (CRUISE_A, 'sixteenths', 'The ridge\'s tune, with its flat seven'),
    'cruise-b': (CRUISE_B, 'sixteenths', 'The ridge\'s tune, answered higher'),
    'harmony-a': (third_below(CRUISE_A), 'sixteenths', 'cruise-a a third below'),
    'harmony-b': (third_below(CRUISE_B), 'sixteenths', 'cruise-b a third below'),
    'hilltop': (HILLTOP, 'sixteenths', 'The second tune, from the relative minor'),
    'hilltop-harmony': (third_below(HILLTOP), 'sixteenths', 'hilltop a third below'),
    'boost': (BOOST, 'sixteenths', 'Accented arpeggios for top speed'),
    'lagoon': (LAGOON, 'sixteenths', 'Long notes for under the water'),
    'bass-cruise': ('^1 . 1\' . 5 1 . 1 1\' . 5 . 1\' . 6 5', 'sixteenths', 'The bouncing bass'),
    'bass-hill': ('1 - - . 1 - 5 . 1\' - - . 5 - 3 .', 'sixteenths', 'A rounder bass for the second tune'),
    'bass-pump': ('1 1\' 1 1\' 1 1\' 1 1\' 1 1\' 1 1\' 5 1\' 3\' 1\'', 'sixteenths', 'Octaves every sixteenth'),
    'bass-long': ('1 - - - - - - - 5, - - - - - - -', 'sixteenths', 'Root and fifth, held'),
    'chimes': ('. . 3 . . . 5 . . . 3 . . . 5 .', 'sixteenths', 'Off-beat chimes over the chords'),
    'arps': ('1 5 1\' 5 3 5 1\' 5 1 5 1\' 5 3\' 5 1\' 5', 'sixteenths', 'Arpeggios over the chords'),
}

pr_melodic = ['bass', 'lead', 'lead-low', 'harmony', 'stabs', 'chime', 'pad', 'arps', 'counter']
pr_tracks = [
    track('drums', 'ehz-drums', -3, kit=True),
    track('hats', 'ehz-drums', -10, kit=True),
    track('bass', 'ehz/fm-07', -18, octave=2),
    track('lead', 'lead', -24, octave=5),
    track('lead-low', 'lead', -24, octave=4, pan=-0.6),
    track('harmony', 'harmony', -26, octave=5, pan=0.5),
    track('stabs', 'ehz/fm-06', -26, octave=4, pan=0.3),
    track('chime', 'ehz/fm-00', -22.5, octave=5, pan=0.6),
    track('pad', 'pad', -26, octave=4),
    track('arps', 'ehz/psg-0b', -20, octave=6, pan=-0.3),
    track('counter', 'ehz/psg-02', -23, octave=5, pan=0.3),
]
pr_patches = {
    'ehz/fm-07': submerge(), 'ehz/fm-06': submerge(), 'ehz/fm-00': submerge(), 'ehz/psg-0b': submerge(), 'ehz/psg-02': submerge(),
    'lead': derived('ehz/fm-03', {'rate': 6.0, 'depth': 0.13, 'delay': 0.4}),
    'harmony': derived('ehz/fm-01', {'rate': 6.0, 'depth': 0.149, 'delay': 0.5}),
    'pad': derived('ehz/fm-08', {'rate': 6.0, 'depth': 0.09, 'delay': 0.033}),
}

FAST, SLOW = 'zone/speed > 0.25', 'not zone/speed > 0.25'


def ridge_tune(a, b=None, harm_a=None, harm_b=None, **extra):
    """The tune doubled an octave down (the low copy panned left), and in Act 2 harmonised."""
    parts = tune('palm-ridge', a, b, harm_a, harm_b, **extra)
    lows = [dict(p, track='lead-low') for p in parts if p['track'] == 'lead']
    return parts + lows


CRUISE_CHORDS = 'I | bVIIM | IV | I | I | bVIIM | IV V | I'
pr_sections = [
    {
        'name': 'intro', 'bars': 2, 'chords': 'I | bVIIM',
        'about': 'The bass and chimes over the kick, and a tom pickup into the cruise',
        'parts': [
            {'track': 'drums', 'beat': 'sixteenths', 'rows': {
                'kick': 'x... .... x... .... | x... .... .... ....',
                'snare': '.... .... .... .... | .... x... .... ....',
                'tom-mid': '.... .... .... .... | .... .... xx.x ....',
                'tom-floor': '.... .... .... .... | .... .... .... xxxx'}},
            {'track': 'bass', 'pattern': 'palm-ridge/bass-cruise', 'overChords': True},
            {'track': 'chime', 'pattern': 'palm-ridge/chimes', 'overChords': True},
        ],
        'exits': [{'then': 'cruise'}],
    },
    {
        'name': 'cruise', 'bars': 8, 'chords': CRUISE_CHORDS,
        'about': 'The main tune, doubled an octave down. Under speed 0.25 the drums drop to half-time at the next bar and the '
                 'bass holds; above it they pick a groove with a tom fill at random. Arpeggios join past 0.6 and the hats '
                 'follow the speed. Act 2 trades the stabs for chimes and harmonises the tune. Twice, then the hilltop',
        'parts': [
            {'track': 'drums', 'name': 'half-time', 'beat': 'sixteenths', 'when': SLOW,
             'rows': {'kick': 'x... .... .... ..x.', 'snare': '.... .... x... ....'}},
            {'track': 'drums', 'name': 'groove 1', 'beat': 'sixteenths', 'when': f'{FAST} and groove is 1',
             'rows': {'kick': 'x... .... x... ....', 'snare': '.... x... .... x...', 'tom-mid': '.... .... .... ....', 'tom-floor': '.... .... .... ....'},
             'endWith': {'beat': 'sixteenths', 'rows': {'kick': 'x... .... .... ....', 'snare': '.... x... .... ....',
                                                        'tom-mid': '.... .... xx.x ....', 'tom-floor': '.... .... .... xx.x'}}},
            {'track': 'drums', 'name': 'groove 2', 'beat': 'sixteenths', 'when': f'{FAST} and groove is 2',
             'rows': {'kick': 'x... ..x. x... ....', 'snare': '.... x... .... x..o'},
             'endWith': {'beat': 'sixteenths', 'rows': {'kick': 'x... .... .... ....', 'snare': '.... x... x.xx x.x.'}}},
            {'track': 'drums', 'name': 'groove 3', 'beat': 'sixteenths', 'when': f'{FAST} and groove is 3',
             'rows': {'kick': 'x..x ..x. x... ..x.', 'snare': '.... x... .o.. x...', 'tom-mid': '.... .... .... ....', 'tom-floor': '.... .... .... ....'},
             'endWith': {'beat': 'sixteenths', 'rows': {'kick': 'x... .... x... ....', 'snare': '.... .... .... ....',
                                                        'tom-mid': 'x.x. x.x. .... ....', 'tom-floor': '.... .... x.x. xxxx'}}},
            {'track': 'hats', 'beat': 'sixteenths', 'rows': {'hat-closed': 'x.xx x.xx x.xx x.x.'}, 'level': 'zone/speed'},
            {'track': 'bass', 'name': 'bounce', 'pattern': 'palm-ridge/bass-cruise', 'overChords': True, 'when': FAST},
            {'track': 'bass', 'name': 'held', 'pattern': 'palm-ridge/bass-long', 'overChords': True, 'when': SLOW},
            *ridge_tune('cruise-a', 'cruise-b', 'harmony-a', 'harmony-b'),
            {'track': 'stabs', **STAB, 'when': ACT1},
            {'track': 'chime', 'pattern': 'palm-ridge/chimes', 'overChords': True, 'when': ACT2},
            {'track': 'arps', 'pattern': 'palm-ridge/arps', 'overChords': True, 'when': 'zone/speed > 0.6'},
        ],
        'exits': [{'when': 'zone/underwater > 0.5', 'then': 'dive'}, {'when': 'zone/speed > 0.85', 'then': 'boost'},
                  {'when': 'pass < 2', 'then': 'cruise'}, {'then': 'hilltop'}],
    },
    {
        'name': 'hilltop', 'bars': 8, 'chords': 'VI | IV | I | V | VI | IV | II | V',
        'about': 'The second tune from the relative minor, with a counter-line in Act 2; a tom fill back into the cruise',
        'parts': [
            {'track': 'drums', 'beat': 'sixteenths', 'when': FAST,
             'rows': {'kick': 'x... ..x. x... ....', 'snare': '.... x... .... x...', 'tom-mid': '.... .... .... ....', 'tom-floor': '.... .... .... ....'},
             'endWith': {'beat': 'sixteenths', 'rows': {'kick': 'x... .... .... ....', 'snare': 'x.x. x.x. .... ....',
                                                        'tom-mid': '.... .... xxxx ....', 'tom-floor': '.... .... .... xxxx'}}},
            {'track': 'drums', 'beat': 'sixteenths', 'when': SLOW, 'rows': {'kick': 'x... .... .... ..x.', 'snare': '.... .... x... ....'}},
            {'track': 'hats', 'beat': 'sixteenths', 'rows': {'hat-closed': 'x.x. x.x. x.x. x.x.'}, 'level': 'zone/speed'},
            {'track': 'bass', 'pattern': 'palm-ridge/bass-hill', 'overChords': True},
            *ridge_tune('hilltop', harm_a='hilltop-harmony'),
            {'track': 'stabs', 'strum': 'sixteenths', 'notes': 'D_.. ..D_ ..D_ ....', 'voicing': 'close', 'spread': 0},
            {'track': 'counter', 'line': 'eighths', 'notes': '3 . 5 . 1\' . 5 .', 'overChords': True, 'when': ACT2},
        ],
        'exits': [{'when': 'zone/underwater > 0.5', 'then': 'dive'}, {'then': 'cruise'}],
    },
    {
        'name': 'boost', 'bars': 4, 'chords': 'I | bVIIM | IV | V',
        'about': 'Top speed (over 0.85): four on the floor, the bass in octaves, the tune as accented arpeggios and a tom run home. Up to four times while the speed holds',
        'parts': [
            {'track': 'drums', 'beat': 'sixteenths',
             'rows': {'kick': 'x... x... x... x...', 'snare': '.... X... .... X...', 'tom-mid': '.... .... .... ....', 'tom-floor': '.... .... .... ....'},
             'endWith': {'beat': 'sixteenths', 'rows': {'kick': 'x... x... x... x...', 'snare': '..xx ..xx .... ....',
                                                        'tom-mid': 'xx.. xx.. xx.. ....', 'tom-floor': '.... .... ..xx XXXX'}},
             'velocity': 0.8},
            {'track': 'hats', 'beat': 'sixteenths', 'rows': {'hat-closed': 'xoxo xoxo xoxo xoxo'}},
            {'track': 'bass', 'pattern': 'palm-ridge/bass-pump', 'overChords': True},
            *ridge_tune('boost'),
            {'track': 'arps', 'pattern': 'palm-ridge/arps', 'overChords': True},
        ],
        'exits': [{'when': 'zone/speed > 0.85 and pass < 4', 'then': 'boost'}, {'then': 'cruise'}],
    },
    {
        'name': 'dive', 'bars': 2, 'chords': 'IV | bVIIM',
        'about': 'Into the water: chimes falling over a lone kick, into the lagoon. The muffle itself follows the underwater cue as it moves',
        'parts': [
            {'track': 'drums', 'beat': 'sixteenths', 'rows': {'kick': 'x... .... .... ....', 'tom-floor': '.... .... x... ....'}},
            {'track': 'bass', 'pattern': 'palm-ridge/bass-long', 'overChords': True},
            {'track': 'chime', 'line': 'sixteenths', 'notes': '5\' 3\' 1\' 5 3 1 5, . . . . . . . . . | 5\' 3\' 1\' 5 3 1 5, . . . . . . . . .', 'overChords': True},
        ],
        'exits': [{'then': 'lagoon'}],
    },
    {
        'name': 'lagoon', 'bars': 8, 'chords': 'IV | I | VI | V | IV | I | II | V',
        'about': 'Under the water (over 0.5): the pad holds the chords, chimes bubble, the harmony voice sings long notes with a wider vibrato, and Act 2 adds a slow counter-line. Surfaces under 0.5',
        'parts': [
            {'track': 'drums', 'beat': 'sixteenths', 'rows': {'kick': 'x... .... .... ....', 'tom-floor': '.... .... .... ..x.'}, 'velocity': 0.55},
            {'track': 'bass', 'pattern': 'palm-ridge/bass-long', 'overChords': True, 'velocity': 0.7},
            {'track': 'pad', 'strum': 'sixteenths', 'notes': 'D... .... .... ....', 'voicing': 'close'},
            {'track': 'chime', 'line': 'sixteenths', 'notes': '1 . 5 . 1\' . . . 3\' . 1\' . . . 5 .', 'overChords': True, 'velocity': 0.6},
            {'track': 'harmony', 'name': 'lagoon', 'pattern': 'palm-ridge/lagoon', 'onPhrase': True},
            {'track': 'counter', 'line': 'quarters', 'notes': '1 . 3 .', 'overChords': True, 'when': ACT2},
        ],
        'exits': [{'when': 'zone/underwater < 0.5', 'then': 'surface'}, {'then': 'lagoon'}],
    },
    {
        'name': 'surface', 'bars': 2, 'chords': 'V | V',
        'about': 'Breaking the surface: a tom roll back into the cruise',
        'parts': [
            {'track': 'drums', 'beat': 'sixteenths', 'rows': {
                'kick': 'x... x... x... x... | x... x... x... x...',
                'snare': '3.3. 4.4. 5.5. 6.6. | .... .... .... ....',
                'tom-mid': '.... .... .... .... | 7777 8888 .... ....',
                'tom-floor': '.... .... .... .... | .... .... 9999 XXXX'}},
            {'track': 'bass', 'pattern': 'palm-ridge/bass-pump', 'overChords': True},
            {'track': 'arps', 'pattern': 'palm-ridge/arps', 'overChords': True},
        ],
        'exits': [{'then': 'cruise'}],
    },
]

song('palm-ridge', {
    'format': 'lunelle-song/3',
    'cues': CUES,
    'about': 'An original coastal ridge in D major with a flat seven at 142, on Emerald Hill\'s voices and drums (by '
             'reference, so fixes to them reach this too). The tune is doubled an octave down. Speed changes the drums '
             'and bass at the next bar (half-time under 0.25), brings in arpeggios past 0.6 and a boost past 0.85; the '
             'hats follow it. Underwater muffles every melodic voice at once (the submerge macro), and the arrangement '
             'dives into the lagoon as the section ends, surfacing the same way. '
             'Act 2 harmonises the tune and adds chimes and counter-lines. Grooves and their tom fills are picked at random',
    'tempo': 142,
    'scale': 'D major',
    'voices': 48,
    'effects': EFFECTS,
    'hooks': ['ConsoleOutput'],
    'variations': [
        {'name': 'groove', 'options': 3, 'pick': 'random', 'weights': [3, 2, 2]},
        {'name': 'phrase', 'options': 2, 'pick': 'cycle'},
    ],
    'patches': pr_patches,
    'tracks': pr_tracks,
}, pr_patterns, pr_sections, 'PalmRidge')

write(os.path.join(root, 'Cues', 'zone.cues.json'), {
    'format': 'lunelle-cues/1',
    'namespace': 'zone',
    'about': 'What a level tells its music',
    'cues': [
        {'name': 'speed', 'initial': 0.5, 'about': 'How fast the player is going: 0 standing, 1 flat out'},
        {'name': 'underwater', 'initial': 0, 'about': '1 while the player is under water'},
        {'name': 'act', 'options': [{'name': 'Act1', 'about': 'The first act: the plainer arrangement'},
                                    {'name': 'Act2', 'about': 'The second act: harmonies and counter-lines'}],
         'initial': 'Act1'},
    ],
})
print('written')
