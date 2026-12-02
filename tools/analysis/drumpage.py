"""The drum listening page: each reference beside each candidate set's hit, scored (drumscore.py's output).

Usage: python drumpage.py analysisDir set[=label] ...   (analysisDir: out/analysis at the repository root)
  Reads drum-refs/ and drum-scores/<set>/vs-<piece>.{json,png,console.wav,clean.wav} (and <set>/<patch>.wav, the
  full render, named in the json). Writes drum-refs/listen.html.
"""
import sys, os, json, html

tools, sets = sys.argv[1], [a.split('=', 1) if '=' in a else (a, a) for a in sys.argv[2:]]
refs = json.load(open(os.path.join(tools, 'drum-refs', 'refs.json')))


def audio(src):
    return f"<audio controls preload=none src='{html.escape(src)}'></audio>"


def scores(d):
    def part(s):
        out = f"spectral {s['spectral']:.1f} · bands {s['bands']:.1f} · attack {s['attack']:.1f}"
        if s.get('pitch') is not None:
            out += f" · pitch {s['pitch']:.1f} st"
        if 'wave' in s:
            out += f" · wave {s['wave']:.2f} · first 2/5/10/20 ms " + '/'.join(f'{v:+.0f}' for v in s['early_db'].values()) + ' dB'
        return out
    return (f"<div class=s><b>clean</b> {part(d['clean'])}</div><div class=s><b>console</b> {part(d['console'])}</div>"
            f"<div class=s>level off {d['level_off_db']:+.1f} dB</div>")


rows = []
for piece, meta in refs.items():
    cells = [f"<td class=ref><h3>{piece}</h3><div class=m>{meta['rate']:.0f} Hz · {meta['ms']} ms</div>"
             f"<div>console {audio(piece + '.console.wav')}</div><div>clean {audio(piece + '.clean.wav')}</div></td>"]
    for key, label in sets:
        base = os.path.join(tools, 'drum-scores', key, f'vs-{piece}')
        if not os.path.exists(base + '.json'):
            cells.append('<td></td>')
            continue
        d = json.load(open(base + '.json'))
        rel = f'../drum-scores/{key}/'
        cells.append(f"<td><div class=m>{html.escape(label)}: {html.escape(d['candidate'])}</div>"
                     f"<div>full {audio(rel + d['candidate'])}</div>"
                     f"<div>cut, console {audio(rel + f'vs-{piece}.console.wav')}</div>"
                     f"<div>cut, clean {audio(rel + f'vs-{piece}.clean.wav')}</div>{scores(d)}"
                     f"<a href='{rel}vs-{piece}.png' target=_blank><img src='{rel}vs-{piece}.png'></a></td>")
    rows.append('<tr>' + ''.join(cells) + '</tr>')

head = ''.join(f'<th>{html.escape(label)}</th>' for _, label in sets)
page = f"""<!doctype html><meta charset=utf-8><meta name=viewport content="width=device-width,initial-scale=1">
<title>Drum references</title>
<style>
:root{{--bg:#fff;--fg:#111;--muted:#666;--line:#ddd}}
@media (prefers-color-scheme:dark){{:root{{--bg:#16161a;--fg:#eee;--muted:#999;--line:#333}}}}
body{{font:14px system-ui;margin:16px;background:var(--bg);color:var(--fg)}}
table{{border-collapse:collapse}} td,th{{padding:8px;border-bottom:1px solid var(--line);vertical-align:top;text-align:left}}
h3{{margin:0 0 4px}} .m,.s{{color:var(--muted);font-size:12px;margin:2px 0}} .s b{{color:var(--fg)}}
audio{{height:28px;width:220px;vertical-align:middle}} img{{width:360px;margin-top:6px;display:block}}
</style>
<h1>Drum references and ours</h1>
<p>Reference <b>console</b>: the bytes held, as the DAC plays them; <b>clean</b>: the drum without the console's images.
Ours <b>full</b>: the patch as rendered; <b>cut</b>: aligned, level-matched and cut where the reference ends, then
degraded as the console would (<b>console</b>) or not (<b>clean</b>). Scores are mean dB apart (pitch: semitones);
lower is closer. Playing a reference against itself through the degrade scores under 0.5. <b>wave</b>: the body's
waveform below 1 kHz over its first 50 ms, the error's energy over the reference's (0 the same, about 2 unrelated);
<b>first ms</b>: our level against the reference's in each stretch after the onset (+ louder).</p>
<table><tr><th>reference</th>{head}</tr>{''.join(rows)}</table>"""
open(os.path.join(tools, 'drum-refs', 'listen.html'), 'w', encoding='utf-8').write(page)
print('drum-refs/listen.html')
