# SixteenBit: notes

How this sample came to be, what was measured, and where to go next. Written 2026-11-30.

**Not all of it is in the repository.** The converted songs (`ehz`, `ghz`, `hcz1`, `hcz2`), their voices and kits
(`Patches/<song>/`, `Kits/<song>-drums`) and the sound-alikes (`jade-coast`, `verdant-valley`) are Sega's music and voice
data. They're converted from the sonicretro disassemblies with the tools below, and `.gitignore` keeps them out. The
repository has what's ours: `ConsoleOutput.cs`, the bonus drums, the two original zone songs (`meadow-run`,
`palm-ridge`) and the tools. The zone songs play the converted voices and kits by reference, and `Catalog.cs` lists
every song, so the sample builds only once you've converted the songs (the commands are under "Converting a song" and
the HCZ sections) and made the sound-alikes (`soundalike.py`) yourself.

## What's here

- `Songs/ehz.song.json`, `Songs/ghz.song.json`: Sonic 2's Emerald Hill and Sonic 1's Green Hill, converted from SMPS.
  They have 8-bit phrase sections lettered by their melody, a key and chords worked out from the notes, parts written as
  their shortest repeat with `endWith` fills, shared material as `Patterns/`, and vibrato as song-derived patches.
- `Patches/<song>/fm-XX`: the YM2612 voices, converted. `psg-XX`: PSG squares with the driver's own volume envelopes.
- `Patches/<song>/drum-*`: synthesised drums tuned to the drum machine's originals (the HQ pack's `BONUS` recordings).
  This is the set that sounded best. `Patches/bonus/` and the `bonus-drums` kit are copies.
- `ConsoleOutput.cs`: a master effect for the console's output stage (9-bit steps, the ladder gap, a 3.4 kHz low-pass).
  The songs' `"hooks": ["ConsoleOutput"]` add it through `Songs/*.cs`.
- The tools used to make and check it (below) are in `tools/analysis/genesis` at the repository root, and what they
  render goes to `out/analysis` and `out/tours`. Paths to tools below are from the repository root. The SMPS sources and
  Nuked-OPN2 aren't kept in the repository: `tools/analysis/genesis/smps-sources/README.md` and `nuked/README.md` say
  where to get them.

## Converting a voice (`tools/analysis/genesis/smps2lunelle.py`)

SMPS2ASM's `smpsVc*` macros are the exact YM2612 register values. Each maps straight onto Lunelle:

| Chip | Lunelle | Notes |
|---|---|---|
| op1..op4 arguments | slots OP4, OP3, OP2, OP1 | the TL carrier masks in `_smps2asm_inc.asm` prove the order |
| algorithm 0–7 | `modulatedBy` routing, operators in slot order | |
| MUL | `ratio` (0 → 0.5) | a voice whose lowest carrier is ×0.5 is moved up an octave and its notes down |
| TL | operator `level` = 10^(−0.75·TL/20) | the level is inside the envelope, so it scales feedback as TL does |
| modulation | `index` = **8π** | measured; 4π (from misreading Nuked's code) left every voice dull |
| FB n | `feedback` = **π·2^(n−5)** | measured, as above |
| AR, D1R, D1L, D2R, RR | `adsr a d s r fall f steady` | MAME's rate tables; matched the chip's own `eg_level` exactly |
| KS | `keyDecay` | |
| DT | `detune` cents | |

Lunelle gained `fall` (D2R) and `steady` (decay even in dB) for this: Sirrow#10, Lunelle#7, LunelleStudio#23.

## Converting a song (`tools/analysis/genesis/smps2song.py`)

It interprets each channel (calls, loops, the jump back, note fill, grace notes that slide in unstruck) and fits the
notes to a sixteenth grid. It also finds the key and chords from the notes, and splits the song into phrases.

- **Pitch.** FM note = byte − $80, PSG = byte − $81 over a C3 table (Sonic 1 and 2 alike).
- **Tempo.** Sonic 2 moves a tick on frames where the tempo overflows an accumulator: 60·t/256 ticks/s. Sonic 1 holds
  every t-th frame back: 60·(t−1)/t.
- **Vibrato.** `smpsModSet wait, speed, change, steps` steps every `speed` 60 Hz frames, plus a frame to turn round:
  60/(2(steps+1)·speed) Hz, peak steps·|change|/2 frequency units, starting after wait/60 s. Measured in Emerald Hill's
  log: 6 Hz, about ±14 cents, 0.8 s in.
- **FM track level.** −0.75 dB per volume step − 7.5 dB, calibrated against the chip's channels (within ~1 dB).
- **Intro phrases.** An intro's bars over a multiple of 8 are its lead-in and come first: Green Hill is `intro 1`, the
  one-bar run, then `intro 2`, the 8-bar intro.

Run: `python -I tools/analysis/genesis/smps2song.py song.asm outDir name --driver 1|2 --drums <drum patch dir> --hooks ConsoleOutput`.

## Converted again (2026-12-02)

Every song (GHZ with `--driver 1 --drums tools/analysis/genesis/bonus-tuned-drums --hooks ConsoleOutput`, EHZ the same with
`--driver 2`, HCZ1 and HCZ2 as below) was converted again by the converter as it now is:

- **Hats are a row of the drums** (the PSG noise channel's hits, `hat-closed`), their level against the drums' the
  kit piece's `gainDb` (-9 dB; -7 for one song). It needs Lunelle's fix for a patch piece's gain (PR #10).
- **Grooves of any length**, cut where a section or a fill cuts them; a fill that differs pass to pass a variation
  item in `endWith`; shared bars as their repeating pieces, named and played again.
- **A song's own patterns**, not `Patterns/<song>`: GHZ's and EHZ's pattern folders went.

Checked by rendering each with the hats kept apart (`--hats-apart`): bit for bit what was installed, so nothing but
the layout changed. With the hats joined: within 0.25 dB over 2 s, the waveform apart where the hats sound (a track's
noise is seeded by its name). The files before are in the session's scratch (`reconv/backup`).

## How it was checked

1. **Stems from the real music.** VGZ rips of the games' music are logs of
   every register write. `tools/analysis/genesis/vgmstems.c` replays one through Nuked-OPN2 (`tools/analysis/genesis/nuked`, a die-traced YM2612, LGPL)
   one channel at a time: every other channel's key-on becomes a key-off. Build it with
   `gcc -O2 -o vgmstems vgmstems.c nuked/ym3438.c -lm`, ungzip the `.vgz`, then run
   `vgmstems in.vgm outPrefix seconds channel`.
   - Attributing Nuked's time-multiplexed output to channels by cycle was wrong. Soloing by key-on is right.
   - The chip's ladder gap leaves a DC floor that makes quiet envelopes look slow. The renderer blocks it.
   - ffmpeg's libgme renders VGZ too, but adds a treble cut. It agreed with Nuked at 0.83–0.86 once aligned.
2. **Voices one at a time.** `tools/analysis/genesis/makevgm.py` writes a VGM of one voice holding one note. `tools/analysis/genesis/voicecal.py`
   renders it on Nuked and scores the converted patch against it (harmonics, envelope, brightness). This settled 8π and
   π·2^(n−5). `tools/analysis/genesis/egprobe.c` reads the chip's own envelope state, which confirmed the rate formulas (`tools/analysis/genesis/egcal.py`).
3. **Songs channel by channel.** The bench (`tools/analysis/genesis/bench/Program.cs.txt`, a scratch console app referencing Lunelle and
   this project; renamed from `.cs`, because the studio compiles any `.cs` in the folder that MSBuild didn't list, an
   exclusion in the `.csproj` notwithstanding) solos our tracks by channel (`solo`), lines up loudness to find which channel is which (`map`), and
   compares level and brightness (`pair`). After the fixes, Emerald Hill's five FM channels sit within 1.4 dB and ~6%
   brightness of the chip.

## What the chip still does that we don't

- **Channel clipping.** A channel's sum clips at 14 bits, so several loud carriers distort.
- **9-bit output per channel, with the ladder gap.** Fading notes linger as a faint buzz of about one step.
  `ConsoleOutput` does this over the whole mix, which is gentler. Per channel, on each track's group, would be closer.
- **Volume changes partway through a part** (`smpsAlterVol`). Each track plays at its average volume. A patch gain macro
  swept per section, or held by the track, would carry them.
- **The PSG noise channel's hats.** The real ones are ~10 dB louder, longer and darker. The noise follows PSG3's pitch
  (`smpsPSGform $E7`) and a PSG volume envelope.

## The drums: what was tried, and why it didn't land

Sonic 1 and 2's kick, snare and toms are 8-bit DAC samples, the toms one sample played at several speeds. The `BONUS`
recordings in the HQ pack are the drum machine's originals. Three sets were made:

1. **BONUS-tuned** (the kits now). Tuned by level over time and spectral peaks to `BONUS/Kick.wav`, `Snare.wav` and
   `Tom.wav`. The toms are the BONUS tom scaled by the driver's rate factors (1.7× mid, 1.1× floor), which put the floor
   tom about 4 semitones below the game's. Liked best: "a touch off, the toms especially".
2. **Game-tuned, by numbers.** Tuned to the real channel 6 (Nuked stem) by 10 ms level, centroid and the top three
   peaks. The numbers matched within 2–4 dB, but it sounded "quite out".
3. **Game-tuned, by spectrogram** (`tools/analysis/genesis/game-tuned-drums`, made by `tools/analysis/genesis/gamedrums.py`). Added broadband grain and
   hard sample ends. It sounded like "toy/electronic drums", with a kick "missing any punch, kinda wood-blocky".

Why 2 and 3 failed, as far as can be told:

- **The kick's punch was built as fixed sines** at 245, 370 and 520 Hz with short decays. Inharmonic fixed partials that
  decay fast are how a woodblock is synthesised. The real punch is more likely a fast pitch sweep (a chirp from a few
  hundred Hz down onto the body). A 30 ms window's three strongest peaks can't tell a sweep from fixed partials: both
  show energy at 240–370 Hz.
- **The grain was white noise at a level.** The real grain comes from the sample itself: quantisation error that follows
  the waveform, and the images left by holding each sample at a low rate. Those track the tone and sound like a gritty
  drum; added noise sounds like a hiss laid over it, hence "electronic".
- **Matching averages can't make a sound right.** Level per 10 ms and spectral centroid both matched while the sound
  was wrong. Every measure used here summarises, and can be satisfied by a different sound.

## How we could get closer

- **Make the grain the real way.** Write a drum-bus effect for this project, like `ConsoleOutput`: sample-rate reduction
  with zero-order hold (to the DAC rate, ~8–17 kHz) and 8-bit quantisation, on a group the drum track plays through.
  Then the synthesised drums gain the grain and aliasing that follow their own waveform, and the patches go back to
  clean (the BONUS-tuned ones are a good start).
- **Build the kick's punch as a sweep.** One sine with a large, fast `pitchDrop` (an octave or two in 20–40 ms) onto the
  body, rather than partials. Check it with a pitch track (the instantaneous frequency of the first 50 ms, at a
  sub-millisecond step), not peaks in a 30 ms window.
- **Take the toms' pitch from the game,** not the BONUS tom scaled: the game's mid tom glides about 207 → 172 Hz and the
  floor tom about 170 → 138 Hz, a ratio of 1.25 between them, not 1.55. Keep the BONUS set's character otherwise.
- **Measure with something that hears.** Compare per-band envelopes (say 8 bands, each over time) rather than one
  centroid. Compare the transient alone (the first 20 ms, finely). Above all, listen blind: the measures disagreed
  with the ear twice.
- **Or play samples.** Lunelle's `Sample` operator and sampled kits play recordings. A local-only kit made from the
  user's own `BONUS` recordings, played through the bit-reduction effect above, would be the closest of all, though
  it can't be shipped.

## Other next steps

- Per-channel `ConsoleOutput`, channel clipping, volume changes partway through a part, the PSG noise hats (above).
- The voice converter as a general tool: read a common voice-dump format (TFI, DMP, VGM-extracted voices), not only the
  SMPS2ASM macros. Planned for the end.
- Ship the effect outside Lunelle's library: a song file can only name Lunelle's own `Fx`, so this project uses a hook,
  whose partial method lists every section and breaks when one is renamed. A Lunelle change to name a project's own
  effect in a song (or a hook that takes only the song) would fix that.

## The original zone songs: `meadow-run` and `palm-ridge`

Two songs of our own in the spirit of Green Hill and Emerald Hill. Their tunes, chords and structure are new. They play
the converted voices and drum kits **by reference** (`ghz/fm-06`, `ehz-drums`, …), through song-local overrides that
only add to them, so any fix to a voice or a drum patch reaches these songs too. Both are written by
`tools/analysis/genesis/zone_songs.py`, which checks every bar before writing; edit the script and re-run it
(`python -I tools/analysis/genesis/zone_songs.py samples/SixteenBit` from the repository root) rather than editing the JSON, or edit the JSON and stop using the script.

| | meadow-run | palm-ridge |
|---|---|---|
| Key, tempo | G major, 150 | D major with a flat seven (`bVIIM`), 142 |
| Voices | lead `ghz/fm-06`, harmony `ghz/fm-04`, bass `ghz/fm-05` / `fm-01`, stabs `fm-07`, sparkle `fm-02`, pad `fm-08`, PSG `01`/`05` | lead `ehz/fm-03` doubled an octave down, harmony `fm-01`, bass `fm-07`, stabs `fm-06`, chime `fm-00`, pad `fm-08`, PSG `0b`/`02` |
| Sections | intro, stroll, run, bridge, sprint, dive, depths, surface | intro, cruise, hilltop, boost, dive, lagoon, surface |

**The cues** (`Cues/zone.cues.json`, shared by both):

- `zone/speed`, 0 to 1. meadow-run changes **section** by it: stroll under 0.3, run, sprint past 0.85, heard at the
  section's end. palm-ridge changes **parts** by it at the next bar: half-time drums and a held bass under 0.25, and
  arpeggios past 0.6. It uses the boost section past 0.85. In both, the hats' level follows the speed (`"level": "zone/speed"`).
- `zone/underwater`, 0 to 1. Every melodic track follows it through the project's `submerge` macro (0). Each sound the
  songs use gets a song-local override: a low-pass at 15 kHz that the macro closes 4 octaves, a gain of up to 1.6×
  to make up the loss, a reverb send up to 0.45, and on vibrato voices a vibrato 2.5× as deep. The muffle is immediate.
  The arrangement (dive, then the depths or lagoon, then surface) changes at the section's end. A game should ramp the
  cue over half a second or so for a gentler plunge.
- `zone/act`, Act1 or Act2. Act 2 harmonises the tune a diatonic third below (the harmony patterns are made by the
  script from the tune), rounds meadow-run's bass, and trades stabs for arpeggios or chimes, with PSG counter-lines.

**The variations:** `groove` (random, weighted) picks the drums and their fill each time round. `phrase` (cycle) takes the
tune's statement and its answer in turn.

**Tried and dropped:** section sweeps of `submerge` over dive and surface. A sweep overrides the track's follow, so with
the cue already followed the muffle snapped shut, reopened, then closed again. The cue alone drives it now.

**Checked** with the bench's `zone` command (`zone <song> <seconds> <out.wav> time:cue=value …`), which prints each
section as it starts. A tour of each is in `out/tours/` at the repository root. Run sits at −22 dB; the depths −23.6 dB and about half
as bright; the lagoon −29 dB and dark (it's the calm one). Peaks stay under 0.85.

**Ideas not done:** the latency to an arrangement change is up to a section (8 bars, about 13 s). Shorter underwater
sections, or a `pass`-free exit check every 4 bars (two 4-bar halves), would answer sooner. A speed-driven tempo isn't
possible (a song has one tempo), but a speed cue could pick between half- and double-time patterns more finely.

## The sound-alikes: `jade-coast` (after ehz) and `verdant-valley` (after ghz)

The originals above turned out too far from the source; the aim here is "oh, that's Emerald Hill… wait?". Written by
`tools/analysis/genesis/soundalike.py`, which starts from the converted song itself and keeps what makes the zone recognisable:
tempo, key, chords, drums, hats, voices, levels, registers, section lengths, and the accompaniment textures (held
chords, stabs, pumping eighths, Green Hill's broken chords in doubled eighths, Emerald Hill's octave-doubled tune and
B-section canon, recomputed as a 5-sixteenth echo of the new tune). Every tune, bass line, counter-line, run and fill
gets new pitches, mostly on the source's rhythms: the tunes are new, because the "wait?" needs them to be. These two
aren't in the repository (they keep too much of the originals).

**Acts tell a story, as in Sonic 3.** Each main section has an `… act 2` copy, chosen at each section's end by
`zone/act`. Act 2 keeps the tune (the same place) and moves the story on:

- jade-coast: a storm rolls in. `IVM` becomes `IV` and the tune's sharps go natural (all minor), the drums drive, hats
  run in sixteenths, arpeggios run throughout, and the tune is harmonised a third below.
- verdant-valley: dusk, and something coming. Every chord and natural 3, 6 and 7 borrowed into C minor, heavier drums,
  sixteenth hats, harmony.

Speed (half-time under 0.25, hats follow it, arpeggios past 0.75) and underwater (submerge macro, then the lagoon or
depths, which are C without drums) work as in the originals. A `fill` variation shuffles the source's fill against a
second one. Tours: `out/tours/jade-tour.wav` and `verdant-tour.wav` at the repository root.

## Hydrocity Zone Act 1 (`hcz1`), from Sonic 3

Converted by the same `tools/analysis/genesis/smps2song.py`, as a proof that Lunelle can carry a Sonic 3 song:

    python -I tools/analysis/genesis/smps2song.py tools/analysis/genesis/smps-sources/s3-hcz1.asm samples/SixteenBit hcz1 --driver 3 --drums tools/analysis/genesis/bonus-tuned-drums
        --voices tools/analysis/genesis/smps-sources/s3-driver.asm --sixteenth 4 --key "C minor" --hooks ConsoleOutput
        --sections "A:6,A:6,B:6,B:6,C:6,C:6" --lead-ins

The sources are skdisasm's `Sound/Music/HCZ1.asm` and its `Sound/Z80 Sound Driver.asm`. What Sonic 3's driver does
differently, and the converter now handles:

- **Voices** come from the driver's universal voice bank (`smpsHeaderVoiceUVB`), not the song. `--voices` reads them
  from the driver, and its `1Fh` numbers are read as `$1F`.
- **Tempo** is inverted: each time the tempo added to an accumulator overflows, every track is held back a frame.
  That gives 60·(256−t)/256 ticks/s; Hydrocity's $53 is 40.55 ticks/s, 152 BPM at 4 ticks a sixteenth.
- **PSG pitch**: the PSG table starts an octave lower (C2) than Sonic 1 and 2's.
- **PSG envelopes** (VolEnv) can end `83h`, which cuts the note, or `81h`, which holds it.
- **Drums**: numbered from `dSnareS3` ($81), with the kick at $86. They're mapped onto the BONUS-tuned set, by choice,
  so drum fixes reach this song too.
- **`smpsFMAlterVol`** is a volume change.
- **Echo channels**: FM3 plays FM1's part, and PSG2 plays PSG1's, a tick late and detuned (`smpsAlterNote`). PSG2
  jumps into PSG1's data, so a jump to somewhere a channel hasn't been is now a move, not the loop. The converter
  makes a late channel that copies another into a Lunelle note effect on that channel's tracks: a `double`. FM1's
  tracks get a copy `"1/64"` later (a tick, at 4 ticks a sixteenth), about 4 cents sharp, panned left. PSG1's get a
  copy an octave down (PSG2's header transposes it 12 further) and about 5 cents flat. A late channel that copies
  nothing is played on time, and the report names it.
- **Thirty-seconds**: about one note in six of FM1's falls between sixteenths. This needed a new step in Lunelle,
  `"thirty-seconds"` (120 ticks), on the `thirty-seconds` branches of Lunelle and LunelleStudio. `--sixteenth 4` says
  how long a sixteenth is, so the converter writes thirty-seconds where notes fall between.
- **The key** can't be told from its relative major by the notes alone, so `--key` names it.

**Checked** against the rip (`Sonic 3 & Knuckles - Hydrocity Zone 1.vgz`), rendered through Nuked-OPN2 with
`vgmstems`. Both loop at 56.80 s, and every 4 bars are within 1.4 dB of the original's level. The renders are
`out/analysis/zone-renders/hcz1-original.wav` and `hcz1.wav`.

With the doubles, every section is still within 1.4 dB of the original. Its stereo width (side against mid) is 0 to 4
dB narrower, as the converter pans SMPS's hard left and right to ±0.6.

**Phrases** (re-chopped 2026-12-02, as Act 2): its bar is 96 ticks too, one and a half of these 4/4 bars (the hats
repeat every dotted quarter, the drums every 3 of our bars), so its 4-bar phrases are 6 bars here. The first
conversion's nine 4-bar sections cut across them; counted along, two of the song's bars ran over three of ours. The
36-bar loop is six phrases in pairs, each pair on the same chords: A, B and C, each played twice, the second pass's
differences as variation items. It has no lead-ins. Rendered against the 4-bar version, level is within 0.06 dB
second by second; the waveforms differ only where a note crosses an edge, as a tie or a cut (the renderer is
deterministic: the same song renders identically).

**Drums** (2026-12-02): each section's drums are one 3-bar groove (two of the song's bars) played twice, the passes
differing in their fill. The converter now finds a repeat of any length (it tried only 1, 2, 4 and 8 bars), so A's
drums are the groove with a fill, the fill a variation item (`endWith: { play: [{ variation, options }] }`); B's and C's,
whose passes part over two bars, are the groove's pieces named and played again (`drums-2, drums-3, drums-2`, then each
pass's ending). Rendered against the version before, bit for bit the same.

**The hats join the drums**: the noise channel's hits are a `hat-closed` row of the drums' beat, not a track of their
own, and their level against the drums' (-9 dB) is the kit's `gainDb` on that piece (`--hats-apart` keeps the old
way). That needed a fix in Lunelle (branch `kit-piece-gain`): a kit piece made of a patch ignored its `gainDb` and
`pan`, which only sampled pieces applied. Rendered against the hats apart, level is within 0.12 dB over 2 s; the
waveform differs where the hats sound, as a track's noise is seeded by its name.

**Not carried yet:**

- Sonic 3's own drum sounds.

## Hydrocity Zone Act 2 (`hcz2`)

    python -I tools/analysis/genesis/smps2song.py tools/analysis/genesis/smps-sources/s3-hcz2.asm samples/SixteenBit hcz2 --driver 3 --drums tools/analysis/genesis/bonus-tuned-drums
        --voices tools/analysis/genesis/smps-sources/s3-driver.asm --sixteenth 4 --key "C minor" --hooks ConsoleOutput
        --sections "intro:6,A:6,A:6,B:6,B:6,C:6,C:6" --lead-ins

The tempo byte is $25, which gives 51.33 ticks a second. At 4 ticks a sixteenth that's 192.5 BPM, with notes on
32nds; the loop is 42 bars (52.35 s, the same as the rip). The bass sits on C under Ab, Eb and Bb, so the key is C
minor, as Act 1 is. The notes alone suggested Bb major.

What it needed from the converter:

- **An echo of any lag.** FM3 opens on a 7-tick rest and then plays FM1's part: a real echo, written as a copy at
  `"7/64"`, 3 dB down and about 7 to 10 cents sharp. PSG2 doubles PSG1 a tick late, as in Act 1. Detection now tries
  a channel's opening rest, whatever its length (under 16 ticks), and a copy's pan is written only where it differs
  from its note's.
- **Phrases.** The song's own bar is 96 ticks, one and a half of these 4/4 bars, so its 4-bar phrases are 6 bars
  here. The loop is the whole song (the game plays the intro again too), chopped by hand with `--sections`
  (name:bars, in order): a 6-bar intro of tom rolls and bass, then A, B and C, each followed by its variation (B's
  starts at bar 25). The converter's own guess, 8-bar chops, cut the song's bars in half. Without `--sections`, a
  loop of neither 8s nor 4s is 8s with the remainder last; HCZ1, GHZ and EHZ convert as before.
- **One section a phrase and its variation.** A name given twice in a row in `--sections` (`A:6,A:6`) is one section
  played twice (`pass < 2`). Each part that differs between the passes is a `play` list: the bars both passes share
  written once, and the bars where they part a variation item, `{ "variation": "a-pass", "options": [pass 1's, pass 2's] }`,
  picked in turn (a `cycle`). A part the same in both is written as before.
- **Lead-ins** (`--lead-ins`). A run of notes after a rest in the bar before a section, the same at every way into
  it and leading into a fresh note, becomes the section's `leadIn` and is taken out of the bars before. Hydrocity 2
  has one: FM1's G and Bb into A, from the intro and from A's first pass. FM1's run into B is only before B's first
  pass, so it stays where it is.
- **Music used more than once** is one of the song's own `patterns`, named where it plays, not a file under
  `Patterns/`. HCZ1, GHZ and EHZ were checked: converted again, each plays what it did, pattern for pattern. Their
  installed files are left as they were, still using pattern files.

**Checked** against the 6-bar version before folding: every pass of every part plays the same notes, bar for bar (a
note held across two pieces is tied, `3,~` then `-3,`). The renders match second by second to 0.1 dB in level; their
waveforms differ a little from 7.6 s, where the notes start reaching the chip in a different order. Lunelle had a bug
this found: a song with lead-ins picks its next section's variations as the last bar starts, and that switched A's
own last bar to its second ending. Those picks are now held until the section starts.

**Checked** against the rip (under the old 8-bar chop; the notes haven't changed since). All but the opening were
within 0.9 dB of it. The opening was 2.9 dB louder: the intro's tom roll (twice) is about 5 dB louder on the
BONUS-tuned toms than on Sonic 3's samples. The song is mono apart from
that roll, which the game pans left to right. Beat rows can't pan a hit, so here the roll stays centred. The renders
are `out/analysis/zone-renders/hcz2-original.wav` and `hcz2.wav`.

The chord names in A and B (`bIVdim`, `bVIIdim`) are the chord finder struggling with busy voicings. They only label
the song; no part plays over them.

## Ties across sections

A note could not cross a section's edge. Lunelle cut it at the section's end, and the converter struck it again
at the next section's start. In Hydrocity 2 that meant 1 to 5 notes per channel at every 8-bar edge, which was
jarring. Lunelle (`thirty-seconds` branch) now has ties, which a part opts into:

- `5~` at a part's end (a slide, as `~` already was) is **tied out**. It sounds its full length, plus 20 ms, while
  waiting for the next part.
- `-5` is **tied in**. It carries on the 5 the track still sounds, on the same lane (so a double's copies carry on
  too), with no new attack: the chip extends the voice's gate. With nothing to carry on (a cue chose a section that
  doesn't continue it, or the voice was stolen) it is struck as usual. After a 5 in the same line it's a plain hold.
  A repeating part can tie its last note into its own first.

The converter writes both: `~` on the note sounding at a part's end where what follows opens on a hold, and `-` on
the held note a part opens with. Hydrocity 1 and 2 and Green Hill gained ties. Emerald Hill has no notes crossing an
edge, so it is unchanged. HCZ2 needed ties only while it was chopped into 8 bars, whose edges fell mid-bar. In its
own 6-bar phrases no note crosses an edge, so it has no ties now. The ties still matter wherever a note does cross.
