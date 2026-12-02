"""Every voice of a song, rendered on the chip (Nuked-OPN2) and as converted patches, scored side by side."""
import sys, subprocess, os, json
here = os.path.dirname(os.path.abspath(__file__))
# What this builds and writes (the chip stems, the bench, each run's voices) lives in out/analysis
root = os.path.join(here, '..', '..', '..', 'out', 'analysis')
sys.path.insert(0, here)
import makevgm, smps2lunelle as s2l
import smps2song

src, tag = sys.argv[1], sys.argv[2]
variants = sys.argv[3:] or ['index=8,fb=5']
note, hold, total = 60, 1.5, 2.5
VOLUME = int(os.environ.get('VOLUME', '16'))
text = open(src, encoding='utf-8').read()
voices = {v['id']: v for v in s2l.parse(text[text.index('Voices:'):] if 'Voices:' in text else text)}
out = os.path.join(root, 'voicetest', tag)
os.makedirs(out, exist_ok=True)
for vid, v in sorted(voices.items()):
    vgm = os.path.join(out, f'v{vid:02x}.vgm')
    open(vgm, 'wb').write(makevgm.vgm(v, note, hold, total, VOLUME))
    subprocess.run([os.path.join(root, 'stems', 'vgmstems.exe'), vgm, os.path.join(out, f'v{vid:02x}'), str(total), '1'], capture_output=True, check=True)
    up = smps2song.octave_up(v)
    line = f'voice {vid:02x} (alg {v["Algorithm"][0]}, fb {v["Feedback"][0]}{", an octave up" if up else ""}):'
    print(line)
    for var in variants:
        for part in var.split(','):
            if part.startswith('index='): s2l.INDEX = float(part.split('=')[1])
            if part.startswith('fb='): s2l.FB_SHIFT = float(part.split('=')[1])
        patch = os.path.join(out, f'v{vid:02x}{var.replace("--", "-").replace("=", "").replace(",", "")}.patch.json')
        open(patch, 'w').write(json.dumps(s2l.convert(v, 'v'), indent=1))
        r = subprocess.run([os.path.join(root, 'bench', 'out', 'Bench.exe'), 'score', os.path.join(out, f'v{vid:02x}-ym.wav'), patch,
                            str(note), str(hold), str(total), str(note - 12 if up else note)], capture_output=True, text=True)
        print(f'   {var:12} {r.stdout.strip() or r.stderr.strip()[:200]}')
