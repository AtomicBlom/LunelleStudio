"""Drum patches tuned to the console's own samples, as a song's DAC channel plays them (measured from Nuked stems)."""
import json, sys, os
out = sys.argv[1] if len(sys.argv) > 1 else 'kitgame'
os.makedirs(out, exist_ok=True)
PART = float(os.environ.get('PART', '1'))
NOISE = float(os.environ.get("NOISE", "1.2"))
CUT = float(os.environ.get("CUT", "8000"))
BODYFB = float(os.environ.get('BODYFB', '1.2'))
TOMGRAIN = float(os.environ.get('TOMGRAIN', '0.5'))
KICKGRAIN = float(os.environ.get('KICKGRAIN', '0.1'))
GRAIN = float(os.environ.get('GRAIN', '0.06'))
ABOUT = "tuned to the console's own sample, as Emerald Hill plays it (its channel 6 rendered from the game's music log)"

def save(name, p):
    open(os.path.join(out, f'{name}.patch.json'), 'w').write(json.dumps(p, indent=1))

def ends(decay, end):
    """A struck decay of `decay` seconds (60 dB) that stops dead at `end`, where the sample does: falling steadily to
    where it would be then, and gone 15 ms later."""
    drop = 60 / decay * end
    return f"adsr 0.0005 {decay} {10 ** (-drop / 20):.4g} 0.05 fall 0.015 steady"

def tom(name, hz, mode2, partials, decay, glide, part=1.0, grain=0.06, grain_decay=1.0, end=0.2):
    ops = [{"name": "head", "kind": "sine", "fixed": hz, "envelope": ends(decay, end)},
           {"name": "mode2", "kind": "sine", "fixed": round(hz * mode2, 1), "envelope": ends(decay, end), "level": 0.8}]
    # The upper partials outlast the head, as the sample's do: it brightens as it rings
    for i, (r, lv) in enumerate(partials):
        ops.append({"name": f"partial{i + 1}", "kind": "sine", "fixed": round(hz * r, 1), "envelope": ends(round(decay * 1.3, 3), end), "level": round(lv * part, 3)})
    ops.append({"name": "strike", "kind": "noise", "envelope": "decay 0.025", "level": 0.12})
    # The 8-bit sample's own hiss, there as long as the head is: a larger share of it as the tone fades
    ops.append({"name": "grain", "kind": "noise", "envelope": ends(round(decay * grain_decay, 3), end), "level": grain})
    save(name, {"format": "lunelle-patch/2",
                "about": f"A tom, {ABOUT}: a head gliding down three and a half semitones, its second mode nearly as loud, partials above that outlast it, so it brightens as it rings, and the sample's hiss, all stopping where the sample ends",
                "operators": ops, "out": [{"op": o["name"]} for o in ops],
                "pitchDrop": {"semitones": glide, "seconds": 0.15}, "filter": {"kind": "lowPass", "cutoff": 8000}})

tom("tom-mid", 172, 1.38, [(3.2, 0.5), (3.9, 0.4)], 0.28, 3.4, part=1.6, grain=TOMGRAIN, grain_decay=1.8, end=0.17)
tom("tom-floor", 138, 1.42, [(2.25, 0.3), (3.05, 0.5)], 0.5, 3.6, part=2.2, grain=TOMGRAIN, end=0.22)
save("kick", {"format": "lunelle-patch/2",
    "about": f"A kick, {ABOUT}: a punch around 245 to 520 Hz for its first 40 ms over a 52 Hz body with its harmonics, and the sample's grain over it all, the body and grain stopping sharply at 170 ms, where the sample ends",
    "operators": [
        {"name": "punch", "kind": "sine", "fixed": 245, "envelope": "decay 0.15", "level": 1.2},
        {"name": "punch2", "kind": "sine", "fixed": 370, "envelope": "decay 0.13", "level": 0.8},
        {"name": "punch3", "kind": "sine", "fixed": 520, "envelope": "decay 0.1", "level": 0.45},
        {"name": "body", "kind": "sine", "fixed": 52, "envelope": "adsr 0.0005 2.5 0.63 0.05 fall 0.015 steady", "level": 0.25, "feedback": BODYFB},
        {"name": "grain", "kind": "noise", "envelope": "adsr 0.0005 2.4 0.63 0.05 fall 0.015 steady", "level": KICKGRAIN}],
    "out": [{"op": "punch"}, {"op": "punch2"}, {"op": "punch3"}, {"op": "body"}, {"op": "grain"}],
    "filter": {"kind": "lowPass", "cutoff": 8000}})
save("snare", {"format": "lunelle-patch/2",
    "about": f"A snare, {ABOUT}: hiss over noise ringing five partials from 350 to 900 Hz, falling steadily and stopping at 170 ms, where the sample ends",
    "operators": [
        {"name": "noise", "kind": "noise", "envelope": "adsr 0.0005 0.5 0.1 0.05 fall 0.02 steady"},
        {"name": "shell", "kind": "modes", "modes": ["fixed 350 0.02", "fixed 545 0.02", "fixed 660 0.02", "fixed 830 0.02", "fixed 910 0.02"], "drivenBy": ["noise"]}],
    "out": [{"op": "noise", "level": NOISE}, {"op": "shell", "level": 0.06}],
    "filter": {"kind": "lowPass", "cutoff": CUT}})
