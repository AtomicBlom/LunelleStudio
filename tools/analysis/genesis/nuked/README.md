# Nuked-OPN2

A die-traced YM2612/YM3438 emulator by Alexey Khokholov (Nuke.YKT). `vgmstems.c` and `egprobe.c` build against it, to
render the real chip's output one channel at a time. It's LGPL 2.1, so it isn't kept in this repository: fetch it here.

1. Download `ym3438.c` and `ym3438.h` from <https://github.com/nukeykt/Nuked-OPN2> into this folder. The measurements
   in `samples/SixteenBit/NOTES.md` were made with version 1.0.12.
2. Build into `out/analysis/stems`, where `voicecal.py` and `egcal.py` look for them. From `tools/analysis/genesis`:

       gcc -O2 -o ../../../out/analysis/stems/vgmstems vgmstems.c nuked/ym3438.c -lm
       gcc -O2 -o ../../../out/analysis/stems/egprobe egprobe.c nuked/ym3438.c -lm

Everything in this folder but this README is ignored by git.
