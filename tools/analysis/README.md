# Analysis tools

Tools for measuring Lunelle's sound against references and fitting patches to them. None of this ships. Unlike the
library, these tools may use outside packages.

## Drums: `drums.cs`

A file-based app that references Lunelle from your checkout (`$(LunelleSource)`, as the solution does). It renders
patches in memory, scores them against console drum references, fits templates to them, and builds the listening page.
Run it from the repository root:

    dotnet run tools/analysis/drums.cs -c Release -- <command> ...

or publish it once, as a native AOT executable, and run that:

    dotnet publish tools/analysis/drums.cs -o out/analysis/bin
    out/analysis/bin/drums <command> ...

| Command | What it does |
|---|---|
| `score <refsDir> <piece> <candidate.wav \| patch.json> <outPrefix>` | Scores one candidate. Writes `outPrefix.json` (scores and the picture's data), `.console.wav` and `.clean.wav`. A patch is rendered first, to `<name>.wav` beside it. |
| `rescore <analysisDir> <set>` | Scores every candidate in `drum-scores/<set>` again, with the current measures. |
| `fit <refsDir> <piece> <template> <outDir> [--gens n] [--pop n] [--seed n]` (template: `kick`, `tom`, `snare` or `snare-thud`) | Fits a template by differential evolution. Writes `<piece>.patch.json`, `.fit.json`, `.wav` and its score `vs-<piece>.*`. |
| `page <analysisDir> <set[=label]> ...` | Writes `drum-refs/listen.html`: each reference beside each set, with its pictures. |

Each hit is scored clean and after a console-style degrade: held at the sample's rate, 8-bit. Its measures are:

- spectra and band envelopes;
- the attack;
- the body's waveform below 1 kHz;
- the level over the first 20 ms;
- the low partial's pitch.

The doc comments in `lib/DrumScore.cs` say what each measures. `lib/Dsp.cs` matches scipy.signal, and the scores
match the Python scorer's to the last rounded digit.

`drumscore.py`, `drumfit.py` and `drumpage.py` are that Python scorer, fitter and page builder. `drums.cs` replaces
them; they need numpy, scipy and matplotlib.

## Genesis: `genesis/`

The Mega Drive / Genesis side, all in Python (numpy and scipy):

- the VGM and SMPS readers;
- the SMPS-to-Lunelle converters behind `samples/SixteenBit`;
- the drum reference extractor (`drumrefs.py`);
- the chip probes and the bench.

Two folders there are fetched by hand: `nuked/` and `smps-sources/` (see their READMEs).

## Output

Everything these tools make goes under `out/` at the repository root, which git ignores:

- `out/analysis/drum-refs`: the references (`drumrefs.py`) and `listen.html`.
- `out/analysis/drum-scores/<set>`: each scored set.
- `out/analysis/zone-renders`: the converted zone songs beside the originals.
- `out/analysis/stems`: the chip probes, built (see `genesis/nuked/README.md`).
- `out/analysis/bin`: `drums`, published.
- `out/tours`: the tours of the sample's songs.

For example:

    python -I tools/analysis/genesis/drumrefs.py <ripsDir> out/analysis/drum-refs
    out/analysis/bin/drums fit out/analysis/drum-refs s3-kick kick out/analysis/drum-scores/mine
    out/analysis/bin/drums page out/analysis "mine=My kit"
