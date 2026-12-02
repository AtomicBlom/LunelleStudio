"""Sound-alikes of the two converted songs: jade-coast (after ehz) and verdant-valley (after ghz).

What makes a zone recognisable is kept from the converted song: tempo, key, chords, drums, hats, voices, levels,
registers, section lengths and the accompaniment's textures (held pads, stabs, pumping eighths). Every tune, bass
line, counter-line, run and fill is new: new pitches, mostly on the source's rhythms. Then the zone cues are laid on
top (speed, underwater, act) with a fill variation.

Usage: python -I soundalike.py <SixteenBit folder>
"""
import copy, json, os, re, sys

root = sys.argv[1]
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
TOK = re.compile(r"^(\^?)([b#]*)([1-9])([',]*)(~?)$")
STEPS = {'sixteenths': 16, 'eighths': 8, 'quarters': 4}


def load(path):
    with open(path, encoding='utf-8') as f:
        return json.load(f)


def write(path, obj):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, 'w', encoding='utf-8', newline='\n') as f:
        json.dump(obj, f, indent=1, ensure_ascii=False)
        f.write('\n')


def inline(part):
    """A part's pattern written in, so the song stands alone."""
    if 'pattern' not in part:
        return part
    pat = load(os.path.join(root, 'Patterns', part.pop('pattern') + '.pattern.json'))
    if pat['kind'] == 'line':
        part['line'], part['notes'] = pat['step'], pat['notes']
    elif pat['kind'] == 'beat':
        part['beat'], part['rows'] = pat['step'], pat['rows']
    else:
        raise SystemExit(f'pattern kind {pat["kind"]}')
    return part


def check(notes, step, where):
    for i, bar in enumerate(notes.split('|')):
        if len(bar.split()) != STEPS[step]:
            raise SystemExit(f'{where}: bar {i + 1} has {len(bar.split())} steps: {bar!r}')


def shift_octave(notes, by):
    out = []
    for bar in notes.split('|'):
        toks = []
        for t in bar.split():
            m = TOK.match(t)
            if not m:
                toks.append(t)
                continue
            acc, d, marks, slide = m.group(1) + m.group(2), m.group(3), m.group(4), m.group(5)
            o = marks.count("'") - marks.count(',') + by
            toks.append(acc + d + ("'" * o if o > 0 else ',' * -o) + slide)
        out.append(' '.join(toks))
    return ' | '.join(out)


def third_below(notes):
    out = []
    for bar in notes.split('|'):
        toks = []
        for t in bar.split():
            m = TOK.match(t)
            if not m:
                toks.append(t)
                continue
            deg, marks = int(m.group(3)), m.group(4)
            pos = (deg - 1) + 7 * (marks.count("'") - marks.count(',')) - 2
            d, o = pos % 7 + 1, pos // 7
            toks.append(m.group(1) + str(d) + ("'" * o if o > 0 else ',' * -o) + m.group(5))
        out.append(' '.join(toks))
    return ' | '.join(out)


def delayed(notes, steps):
    """The line `steps` sixteenths later, as an echo: rests in front, its end cut."""
    toks = notes.replace('|', ' ').split()
    toks = ['.'] * steps + toks[:-steps]
    if toks[steps] == '-':
        toks[steps] = '.'
    return ' | '.join(' '.join(toks[i:i + 16]) for i in range(0, len(toks), 16))


SUBMERGE = [
    {'macro': 0, 'target': 'filterOctaves', 'from': 0, 'to': -4},
    {'macro': 0, 'target': 'gain', 'from': 1, 'to': 1.6},
    {'macro': 0, 'target': 'sendSpace', 'from': 0, 'to': 0.45},
]
WOBBLE = {'macro': 0, 'target': 'vibratoDepth', 'from': 1, 'to': 2.5}
FOLLOW = [{'macro': 'submerge', 'follow': 'zone/underwater', 'from': 0, 'to': 1}]
FAST, SLOW = 'zone/speed > 0.25', 'not zone/speed > 0.25'
ACT2 = 'zone/act is Act2'


def make(src, sid, cls, about, keep_sections, nexts, lines, ends, extra_tracks, extra_patches, fills, arps, harmony,
         underwater_from, underwater_name, act2):
    song = load(os.path.join(root, 'Songs', src + '.song.json'))
    song['about'] = about
    song['cues'] = {'zone/speed': None, 'zone/underwater': None, 'zone/act': None}
    song['effects'] = {'space': [{'fx': 'reverb', 'decaySeconds': 2.4}]}
    song['sections'] = [s for s in song['sections'] if s['name'] in keep_sections]
    used = set()
    for sec in song['sections']:
        sec['parts'] = [inline(p) for p in sec['parts']]
        for p in sec['parts']:
            if 'endWith' in p:
                inline(p['endWith'])
            key = (sec['name'], p['track'])
            if key in lines:
                p['notes'] = lines.pop(key)
                check(p['notes'], p['line'], key)
                used.add(key)
            if key in ends:
                p['endWith'] = {'line': 'sixteenths', 'notes': ends.pop(key)}
                check(p['endWith']['notes'], 'sixteenths', key)
    if lines or ends:
        raise SystemExit(f'unplaced: {list(lines) + list(ends)}')

    # The sounds: every pitched one muffles under water, by a song-local override that only adds to it
    patches = song.get('patches', {})
    for t in song['tracks'] + extra_tracks:
        if 'patch' not in t:
            continue
        ref = t['patch']
        if ref in patches:
            entry = patches[ref]
            entry.setdefault('set', {})
            entry['set']['filter'] = {'kind': 'lowPass', 'cutoff': 15000}
            entry['set']['macros'] = SUBMERGE + ([WOBBLE] if any(k.startswith('vibrato') for k in entry['set']) else [])
        elif ref not in extra_patches:
            patches[ref] = {'set': {'filter': {'kind': 'lowPass', 'cutoff': 15000}, 'macros': SUBMERGE}}
        t['macros'] = FOLLOW
    for ref, entry in extra_patches.items():
        entry['set']['filter'] = {'kind': 'lowPass', 'cutoff': 15000}
        entry['set']['macros'] = SUBMERGE + [WOBBLE]
        patches[ref] = entry
    song['patches'] = patches
    song['tracks'] += extra_tracks
    song['variations'] = [{'name': 'fill', 'options': 2, 'pick': 'shuffle'}]

    for sec in song['sections']:
        main = sec['name'] in fills
        parts = []
        for p in sec['parts']:
            if p['track'] == 'hats':
                p['level'] = 'zone/speed'
            if p['track'] == 'drums' and main:
                # The source's drums when moving, in its fill or a second one; half-time when nearly still
                a = dict(p, name='groove', when=f'{FAST} and fill is 1')
                b = dict(copy.deepcopy(p), name='groove, second fill', when=f'{FAST} and fill is 2')
                b['endWith'] = {'beat': 'sixteenths', 'rows': fills[sec['name']]}
                parts += [a, b, {'track': 'drums', 'name': 'half-time', 'when': SLOW, 'beat': 'sixteenths',
                                 'rows': {'kick': 'x... .... .... ..x.', 'snare': '.... .... x... ....'}}]
                continue
            parts.append(p)
        if sec['name'] in arps:
            parts.append({'track': 'arps', 'line': 'sixteenths', 'notes': '1 3 5 1\' 5 3 1 3 5 1\' 3\' 1\' 5 3 5 3',
                          'overChords': True, 'when': 'zone/speed > 0.75'})
        sec['parts'] = parts

    # Act 2: the same sections, the story moved on. The tune stays (it's the same place); the chords, drums and
    # colour change, and the tune is harmonised
    seconds = []
    for sec in [s for s in song['sections'] if s['name'] in fills]:
        two = copy.deepcopy(sec)
        two['name'] = sec['name'] + ' act 2'
        two['about'] = act2['about'] + ' ' + sec.get('about', '')
        two['chords'] = ' | '.join(' '.join(act2['chord'](c) for c in bar.split()) for bar in sec['chords'].split('|'))
        parts = []
        for p in two['parts']:
            if 'notes' in p and 'line' in p and not p.get('overChords'):
                p['notes'] = act2['note'](p['notes'])
                if 'endWith' in p and 'notes' in p['endWith']:
                    p['endWith']['notes'] = act2['note'](p['endWith']['notes'])
            if p['track'] == 'drums' and p.get('name', '').startswith('groove'):
                p['rows'] = act2['drums']
            if p['track'] == 'hats':
                p['rows'] = {'hat-closed': act2['hats']}
                p.pop('endWith', None)
            if p['track'] == 'arps':
                if act2['arps_when']:
                    p['when'] = act2['arps_when']
                else:
                    p.pop('when', None)
            parts.append(p)
        for lead_track, octave in harmony.get(sec['name'], []):
            lead = next(p for p in parts if p['track'] == lead_track)
            h = {'track': 'harmony', 'name': f'{lead_track} harmonised', 'line': lead['line'],
                 'notes': act2['note'](third_below(lead['notes']))}
            if octave:
                h['octave'] = octave
            if 'endWith' in lead and 'notes' in lead['endWith']:
                h['endWith'] = {'line': 'sixteenths', 'notes': act2['note'](third_below(lead['endWith']['notes']))}
            parts.append(h)
        two['parts'] = parts
        seconds.append(two)
    song['sections'] += seconds

    # Exits: under the water from any main section; otherwise on to the next section of whichever act is playing
    for sec in song['sections']:
        name = sec['name']
        is2 = name.endswith(' act 2')
        base = name[:-6] if is2 else name
        nxt = nexts[base]
        under = [{'when': 'zone/underwater > 0.5', 'then': underwater_name}] if base in fills else []
        if nxt not in fills:
            sec['exits'] = under + [{'then': nxt}]
        elif is2:
            sec['exits'] = under + [{'when': 'zone/act is Act1', 'then': nxt}, {'then': nxt + ' act 2'}]
        else:
            sec['exits'] = under + [{'when': ACT2, 'then': nxt + ' act 2'}, {'then': nxt}]

    # Under the water: the source section with its drums gone to a soft kick, every voice muffled by the macro
    deep = copy.deepcopy(next(s for s in song['sections'] if s['name'] == underwater_from))
    deep['name'] = underwater_name
    deep['about'] = (f'Under the water (over 0.5): {underwater_from} without its drums or hats, over a soft kick, '
                     'every voice muffled and echoing. Surfaces under 0.5')
    deep['parts'] = [p for p in deep['parts'] if p['track'] not in ('drums', 'hats', 'arps')]
    deep['parts'].insert(0, {'track': 'drums', 'beat': 'sixteenths', 'rows': {'kick': 'x... .... .... ....'}, 'velocity': 0.6})
    deep['exits'] = [{'when': 'zone/underwater < 0.5 and ' + ACT2, 'then': nexts[underwater_from] + ' act 2'},
                     {'when': 'zone/underwater < 0.5', 'then': nexts[underwater_from]}, {'then': underwater_name}]
    song['sections'].append(deep)

    write(os.path.join(root, 'Songs', sid + '.song.json'), song)
    names = ', '.join('Section ' + (lambda w: w[0].lower() + ''.join(x[:1].upper() + x[1:].lower() for x in w[1:]))(s['name'].split()) for s in song['sections'])
    with open(os.path.join(root, 'Songs', cls + '.cs'), 'w', encoding='utf-8', newline='\n') as f:
        f.write('using BinaryVibrance.Lunelle.Music;\n\nnamespace SixteenBit.Songs;\n\n'
                f'static partial class {cls}\n{{\n'
                '\t// The song file\'s "hooks": ["ConsoleOutput"], run once the rest is built: the console\'s output stage on its master\n'
                f'\tstatic partial void ConsoleOutput(Song song, {names}) =>\n\t\tCatalog.UseConsoleOutput(song);\n}}\n')


def bars(*b):
    return ' | '.join(b)


def retoken(notes, fn):
    return ' | '.join(' '.join(fn(t) for t in bar.split()) for bar in notes.split('|'))


def naturals(t):
    m = TOK.match(t)
    return t if not m or m.group(2) != '#' or m.group(3) not in '356' else m.group(1) + m.group(3) + m.group(4) + m.group(5)


def aeolian(t):
    m = TOK.match(t)
    return t if not m or m.group(2) or m.group(3) not in '367' else m.group(1) + 'b' + m.group(3) + m.group(4) + m.group(5)


MINOR_OF = {'I': 'Im', 'II': 'IIdim', 'III': 'bIIIM', 'IV': 'IVm', 'V': 'Vm', 'VI': 'bVIM', 'VII': 'bVIIM'}
JADE_STORM = {
    'about': 'Act 2, a storm rolls in over the coast: the same tune with its chords and sharps gone to minor, the drums '
             'driving under rolling toms, sixteenth hats and arpeggios running throughout like rain.',
    'chord': lambda c: 'IV' if c == 'IVM' else c,
    'note': lambda n: retoken(n, naturals),
    'drums': {'kick': 'x..x ..x. x..x ..x.', 'snare': '.... x... .... x.x.', 'tom-mid': '.... .... .... ....', 'tom-floor': '.... .... .... ....'},
    'hats': 'xoxo xoxo xoxo xoxo',
    'arps_when': None,
}
VERDANT_DUSK = {
    'about': 'Act 2, dusk, and something is coming: the same tune borrowed into C minor, every chord with it, over '
             'heavier drums and sixteenth hats.',
    'chord': lambda c: MINOR_OF.get(c, c),
    'note': lambda n: retoken(n, aeolian),
    'drums': {'kick': 'x..x ..x. x... x.x.', 'snare': '.... x... ..x. x...'},
    'hats': 'xoxo xoxo xoxo xoxo',
    'arps_when': 'zone/speed > 0.5',
}

# =====================================================================================================================
# jade-coast, after ehz: A minor-ish over C | D | Bb | A, 138.87
# =====================================================================================================================
J_A = bars('. . 3 . 5 . 3 . 7, . 7, . 1 3 . .', '. . #6, - - - 1 . 2 2 . 1 - . . .',
           '. . . . . 4 6 4 #1 . 4 . 6 4 . 5', '- - - - - - - - - - - - . . . .',
           '. . 3 . 5 . 3 . 7, . 7, . 1 3 . .', '. . #6, - - - 1 - 2 - . 1 - . . .',
           '. . . . . 4 6 4 #1 . 4 . 6 4 . 5', '- - - - - - - - - - - - . . . .')
J_B = bars('. . 3 . 3 - 5 . 7 . 7 - 1\' - 7 -', '#6 - 1\' - - - 4 - - - - - - - - -',
           '. . 4 . 4 - 6 - #1\' - 6 - 4 6 - -', '5 - - - - - - - - - - - - - - -',
           '. . 3 - - - 5 - 7 . 7 - 1\' - 7 -', '#6 - 1\' - - - 4 - - - - - - - - -',
           '. . 4 . 4 - 6 - #1\' - 6 - 4 6 - 5', '- - - - - - - - - - - - - - - -')
J_BASS = bars('3, - 3 . 7, - 3 - 5 - - 3 - 5, 7, 3', '4, - 4 . 1 - 4 - #6 - - 4 . 1 #6, 4,',
              '#1, - #1 . 4 - #1 - 6 - - 4 - #1 4, 6,', '1, - 1 1, 7,, - 7, 7,, 6,, - 6, 6,, 5,, - 5, 5,,')
J_C_LEAD = bars('1\' - - - 6 - - - 5 - . . 3 - 5 -', '4 - 5 - 4 - 2 - . . . . . . . .',
                '. . . . 7, - 2 - 4 - 5 - 4 - 2 -', '#3 - - - 1 - - - . . . . . . . .',
                '1\' - - - 6 - - - 5 - . . 3 - 5 -', '4 - 5 - 4 - 2 - . . . . . . . .',
                '5 4 . #3 - - - - - - - - - - - -', '- - - - - - - - - - - . . . . .')
J_C_COUNTER = bars('. . . . 1 - - - 7, - - - 6, - - -', '5, - - - 6, - - - 7, - - - 2 - - -',
                   '. . . . 2 - - - 1 - - - 7, - - -', '1 - - - #3 - - - 5 - - - #3 - - -',
                   '. . . . 1 - - - 7, - - - 6, - - -', '5, - - - 6, - - - 7, - - - 2 - - -',
                   '. . . . . . . . . . . . . . . .', '. . . . . . . . . . . . . . . .')
J_C_BASS = bars('6, - 6 - 1 - 3 - 6, - 6 - 1 - 3 -', '5, - 5 - 7, - 2 - 5, - 5 - 7, - 2 -',
                '5, - 5 - 7, - 2 - #5, - #5, - 7, - 2 -', '1, - 1 - #3, - 5, - 1, - 1 - 5, - #3, -',
                '6, - 6 - 1 - 3 - 6, - 6 - 1 - 3 -', '5, - 5 - 7, - 2 - 5, - 5 - 7, - 2 -',
                '5,, 5,, . 1, - - - - - - - - - - - -', '1, 1, - 1, 7,, - 6,, - 5,, - 6,, - 7,, 1, - -')
REST = '. . . . . . . . . . . . . . . .'
HOLD = '- - - - - - - - - - - - - - - -'


def only_bar(n, total, bar):
    return bars(*[bar if i == n else REST for i in range(1, total + 1)])


j_lines = {
    ('intro', 'FM1 bass'): bars('3, - - 5, - - - - - - - - - 3, 5, 7,', '1, - 1 1 1, - 1 1 #1, - #1 #1 #1, - #1 #1'),
    ('intro', 'FM5 high a'): bars('. . . . . . . . 3, 5, 7, 3 5 7 5 3', '1, #3, 5, 1 #3 5 #3 1 #1, 4, 6, #1 4 6 4 #1'),
    ('A', 'FM1 bass'): J_BASS, ('B', 'FM1 bass'): J_BASS,
    ('A', 'FM2 high b'): J_A, ('A', 'FM3 high b'): shift_octave(J_A, -1),
    ('B', 'FM2 high c'): J_B, ('B', 'FM3 high c'): delayed(J_B, 5),
    ('B', 'FM3 high d'): bars(REST, REST, REST, '. . . . . . . . 5 3 . 3 1 - 2 -'),
    ('C', 'FM1 bass'): J_C_BASS, ('C', 'FM3 high b'): J_C_LEAD, ('C', 'FM2 high d'): J_C_COUNTER,
    ('C', 'FM2 high e'): bars(REST, REST, REST, REST, REST, REST, '#3, #3, . 5, - - - - - - - - - - - -', REST),
    ('C', 'FM4 mid b'): bars(REST, REST, REST, REST, REST, REST, '1, . . #3, - - - - - - - - - - - -', '- - - - - - - - - - - . . . . .'),
    ('C', 'FM5 high d'): bars(REST, REST, REST, REST, REST, REST, '5, . . 1 - - - - - - - - - - - -', '- - - - - - - - - - - . . . . .'),
    ('C', 'FM3 high a'): bars(REST, '. . . . . . . . 4 . 3 1 - - - -', REST, REST),
    ('C', 'PSG1 high a'): bars(REST, '. . . . . . . . . . . . . 4 . 4', REST, REST),
    ('C', 'PSG1 high b'): bars(REST, '. . . . . . . . 4 . 3 1 - . . .', REST, '5, . 5, - - - 3, - . . . . . . . .'),
    ('C', 'PSG2 high a'): bars(REST, '. . . . . . . . 4 . 3 1 - . . .', REST, REST),
    ('C', 'PSG2 high b'): bars(REST, '. . . . . . . . . . . . . 4 . 4', REST, REST),
}
j_ends = {
    ('B', 'FM3 high d'): '. . 5 - 4 . 3 . 2 - - 1 . . . .',
    ('C', 'FM2 high a'): '1, #3, 5, 1 #3 5 1\' #3\' 5\' #3\' 1\' 5 #3 1 5, #3,',
}
make('ehz', 'jade-coast', 'JadeCoast',
     'A sound-alike after Emerald Hill: its tempo, chords, drums, voices, registers and textures (the tune doubled an '
     'octave down, the held chords, the canon in B), with a new tune, bass and counter-lines throughout. Speed drops '
     'the drums to half-time under 0.25, turns the hats up with it and adds arpeggios past 0.75. Underwater muffles '
     'every voice through the submerge macro and moves to the lagoon (C without drums) at the section\'s end. Act 2 '
     'is a storm rolling in over the coast. The drums take their own fill or a second, shuffled',
     ['intro', 'A', 'B', 'C'],
     {'intro': 'A', 'A': 'B', 'B': 'C', 'C': 'A'},
     j_lines, j_ends,
     [{'name': 'arps', 'patch': 'ehz/psg-0b', 'level': -22, 'octave': 4, 'pan': -0.3},
      {'name': 'harmony', 'patch': 'jade-harmony', 'level': -28, 'octave': 5, 'pan': 0.5}],
     {'jade-harmony': {'base': 'ehz/fm-01', 'set': {'vibrato.rate': 6.0, 'vibrato.depth': 0.149, 'vibrato.delay': 0.5}}},
     {'A': {'kick': 'x... .... x... ....', 'snare': '.... x... .... ....', 'tom-mid': '.... .... xx.. ....', 'tom-floor': '.... .... ..x. xxx.'},
      'B': {'kick': 'x... .... x... ....', 'snare': '.... x... x.x. ....', 'tom-mid': '.... .... .... xx..', 'tom-floor': '.... .... .... ..xx'},
      'C': {'kick': 'x... .... x... ....', 'snare': 'x.x. x.x. .... ....', 'tom-mid': '.... .... xxxx ....', 'tom-floor': '.... .... .... xxXX'}},
     {'A', 'B'},
     {'A': [('FM2 high b', 0)], 'B': [('FM2 high c', -1)], 'C': [('FM3 high b', 0)]},
     'C', 'lagoon', JADE_STORM)

# =====================================================================================================================
# verdant-valley, after ghz: C major, 150
# =====================================================================================================================
V_LEAD = bars('. . . . . . . . 3 - 5 - - - 3 -', '4 - - - 3 - 2 - - - 7, - - - - -',
              '- - - - - - 1 - 3 - 5 - - - 6 -', '5 - - - 4 - 2 - - - 5, - - - - -',
              '- - - - - - - - 3 - 5 - - - 1\' -', '7 - - - 5 - 3 - - - 2 - - - - -',
              '- - - - - - 1 - 3 - 6 - - - 4 -', '5 - - - 4 - 3 - - - 2 - - - 1 -')
V_LEAD_B = bars('5, - - - - - - - 3 - 5 - - - 3 -', *V_LEAD.split(' | ')[1:7], '5 - - - 4 - 3 - - - 1 - 2 - 3 -')
V_BROKEN = bars('1 - 1 - 3 - 3 - 4 - 4 - 6 - 6 -', '7, - 7, - 2 - 2 - 5, - 5, - 7, - 7, -',
                '1 - 1 - 3 - 3 - 4 - 4 - 6 - 6 -', '7, - 7, - 2 - 2 - 5, - 5, - 7, - 7, -',
                '1 - 1 - 3 - 3 - 4 - 4 - 6 - 6 -', '7, - 7, - 2 - 2 - 3 - 3 - 5 - 5 -',
                '6, - 6, - 1 - 1 - 2 - 2 - 4 - 4 -', '5, - 5, - . . . . . . . . . . . .')
V_PUMP = bars('4 . 4 . 4 . 4 . 4 . 4 . 4 . 4 -', '3 . 3 . 3 . 3 . 3 . 5 - 4 - 3 -',
              '4 . 4 . 4 . 4 . 4 . 4 . 4 . 4 -', '3 . 3 . 3 . 3 . 3 . 5 - 4 - 3 -',
              '4 . 4 . 4 . 4 . 4 . 4 . 4 . 4 -', '3 . 3 . 3 . 3 . 3 . 3 . 3 . 3 -',
              '2 . 2 . 2 . 2 . 2 . 2 . 2 . 2 -', '1 . 1 . 1 . 1 . 1 . 5 - 4 - 3 -')
V_PUMP_B = bars(*V_PUMP.split(' | ')[:7], '1 . 1 . 1 . 1 . 1 . 1 . 1 . 1 .')
V_C_BASS = bars('#6, - - - - - 2 - - - - - 4 - - -', '- - 6 - - - - - 4 - . . 2 - . .',
                '6, - - - - - 1 - - - - - 3 - - -', '- - 6 - - - - - 3 - . . 1 - . .',
                '#5, - - - - - 1 - - - - - #2 - - -', '- - #5 - - - - - #2 - . . 1 - . .',
                '2 - - - - - 4 - - - - - 6 - - -', '- - 1\' - 6 - 3 - 4 - 6 - 1\' - 4 -')
V_C_LEAD = bars('4, - - - - - - - - - - - - - - -', '- - - - - - - - - - 6, - 4, - 2, -',
                '3, - - - - - - - - - - - - - - -', '- - - - - - - - - - 1 - 6, - 3, -',
                '1 - - - - - - - - - - - - - - -', '- - - - - - - - - - #2 - 1 - #5, -',
                '2 - - - - - - - - - - - . . . .', REST)
V_RUN = bars('4, 5, 6, 7, 1 2 3 4 5 4 3 2 1 7, 6, 5,', '3 5 3 5 3 5 3 5 3 5 3 5 3 5 3 5', '3 5 3 5 3 5 3 5 3 5 3 . . . . .',
             REST, REST, REST, REST, REST)
V_UP = bars(*['5, - 6, - 7, - 1 - 5, - 6, - 7, - 1 -'] * 7)
v_lines = {
    # intro 1 is the bar's lead-in run; intro 2 the 8 bars after it
    ('intro 1', 'FM1 high a'): V_RUN.split(' | ')[0], ('intro 1', 'FM3 high a'): V_RUN.split(' | ')[0],
    ('intro 1', 'FM2 bass a'): '. . 2 - 2, - 2 - 1 - 1, - 1 - 7, -',
    ('intro 2', 'FM1 high a'): bars(*V_RUN.split(' | ')[1:], REST),
    ('intro 2', 'FM2 bass b'): bars(*['1 . 1 . 1 . 1 . 1 . 1 . 1 . 1 .'] * 3, '1 . 1 - 5, . 5, - 6, . 6, - 7, . 7, -',
                                    *['1 . 1 . 1 . 1 . 1 . 1 . 1 . 1 .'] * 3, '1 . 1 . 1 . 1 . 1 . 3 - 2 - 3 -'),
    ('intro 2', 'PSG2 high c'): bars(*['5, - 6, - 7, - 1 - 5, - 6, - 7, - 1 -'] * 8),
    ('A', 'FM1 high c'): V_LEAD, ('B', 'FM1 high c'): V_LEAD_B,
    ('A', 'FM2 bass b'): V_PUMP, ('B', 'FM2 bass b'): V_PUMP_B,
    ('A', 'FM4 bass b'): V_BROKEN, ('A', 'FM5 bass b'): V_BROKEN,
    ('A', 'FM3 bass b'): bars(REST, '. . . . . . . . . . 3 2 1 - 2 -', REST, '. . . . . . . . . . 3 2 1 - 5 -'),
    ('B', 'FM3 bass b'): bars('1, - 3, . . . . . . . . . 1, - 3, .', '7,, - 2, . . . . . . . 3 2 1 - 2 -',
                              '1, - 3, . . . . . . . . . 1, - 3, .', '7,, - 2, . . . . . . . 3 2 1 - 5 -',
                              '1, - 3, . . . . . . . . . 1, - 3, .', '7,, - 2, . . . . . . . 3 2 1 - 2 -',
                              '6,, - 1, . . . . . . . . . . . 5 -', '. . 5 - . . 3 - 3 - 3 . 5 . 1\' .'),
    ('B', 'FM4 high a'): bars('3 - - - - - - - - - - - - - - -', '- - - - 2 - - - 4 - - - 7, - - -',
                              '3 - - - - - - - - - - - - - - -', '- - - - 2 - - - 5, - - - 7, - - -'),
    ('B', 'FM5 high a'): bars('3 - - - - - - - - - - - - - - -', '- - - - 2 - - - 4 - - - 7, - - -',
                              '3 - - - - - - - - - - - - - - -', '- - - - 2 - - - 5, - - - 7, - - -'),
    ('C', 'FM2 bass a'): V_C_BASS, ('C', 'FM1 high c'): V_C_LEAD,
    ('C', 'PSG2 high a'): shift_octave(V_C_LEAD, 1),
    ('C', 'PSG1 high b'): bars(*shift_octave(V_C_BASS, 1).split(' | ')[:6], '. . 4 - 6 - 4 - - - 4 - 2 - . .', '. . 1 - - - - - 1 - . . 1 - . .'),
    ('C', 'FM1 mid b'): bars(*[REST] * 6, '. . . . . . . . . . . . . . 5 -', '- . 5 - 4 - 5 - 3 - 5 - - - 6 -'),
    ('C', 'FM5 high a'): bars(*['4, - 2 - #6, - 2 - 4, - 2 - #6, - 2 -'] * 2, *['3, - 1 - 6, - 1 - 3, - 1 - 6, - 1 -'] * 2,
                              *['#2, - 1 - #5, - 1 - #2, - 1 - #5, - 1 -'] * 2, *['3 - 1 - 6, - 1 - 3 - 1 - 6, - 1 -'] * 2),
}
v_ends = {
    ('A', 'FM3 bass b'): '. . 5 . . . 3 - - - 2 . 3 . 5 .',
    ('A', 'FM4 high a'): '. . . . 2 - - - 7, - - - 5, - - -',
    ('A', 'FM5 high a'): '. . . . 2 - - - 7, - - - 5, - - -',
    ('B', 'FM4 high a'): '3 - - - - - - - - - - - - - - -',
    ('B', 'FM5 high a'): '3 - - - - - - - - - - - - - - -',
}
make('ghz', 'verdant-valley', 'VerdantValley',
     'A sound-alike after Green Hill: its tempo, chords, drums, voices, registers and textures (the pumping eighths, the '
     'broken chords in doubled eighths, the off-beat stabs, the held chords), with a new intro run, tune, bass lines '
     'and counter-lines throughout. Speed drops the drums to half-time under 0.25, turns the hats up with it and adds '
     'arpeggios past 0.75. Underwater muffles every voice through the submerge macro and moves to the depths (C '
     'without drums) at the section\'s end. Act 2 is dusk, and something coming. The drums take their '
     'own fill or a second, shuffled',
     ['intro 1', 'intro 2', 'A', 'B', 'C'],
     {'intro 1': 'intro 2', 'intro 2': 'A', 'A': 'B', 'B': 'C', 'C': 'A'},
     v_lines, v_ends,
     [{'name': 'arps', 'patch': 'ghz/psg-01', 'level': -12, 'octave': 4, 'pan': -0.3},
      {'name': 'harmony', 'patch': 'verdant-harmony', 'level': -24, 'octave': 5, 'pan': 0.5}],
     {'verdant-harmony': {'base': 'ghz/fm-04', 'set': {'vibrato.rate': 6.0, 'vibrato.depth': 0.15, 'vibrato.delay': 0.25}}},
     {'A': {'kick': 'x... ..x. x... ....', 'snare': '.... x... x.xx xxXX'},
      'B': {'kick': 'x... ..x. x... ....', 'snare': '.... x... xx.x .x.X'},
      'C': {'kick': 'x... x... x... x...', 'snare': '.... x... ..x. xxxx'}},
     {'A', 'B'},
     {'A': [('FM1 high c', 0)], 'B': [('FM1 high c', 0)], 'C': [('FM1 high c', 0)]},
     'C', 'depths', VERDANT_DUSK)
print('written')
