/*
 * egprobe: the YM2612's envelope, read from Nuked-OPN2's own state. One operator (channel 1's OP4) is set up with the
 * given rates and keyed on at a note's frequency; its attenuation (0 to 1023, 0.09375 dB a step) is printed every
 * 10 ms, with the key let go at `hold` seconds.
 *
 *   egprobe ar d1r d2r d1l rr ks block fnum hold seconds
 */
#include <stdio.h>
#include <stdlib.h>
#include "nuked/ym3438.h"

int nuked_out_channel;
static ym3438_t chip;

static void clocks(int n) { Bit16s b[2]; for (int i = 0; i < n; i++) OPN2_Clock(&chip, b); }
static void w(int reg, int val) { OPN2_Write(&chip, 0, (Bit8u)reg); clocks(2); OPN2_Write(&chip, 1, (Bit8u)val); clocks(32); }

int main(int argc, char **argv)
{
	if (argc < 11) { fprintf(stderr, "egprobe ar d1r d2r d1l rr ks block fnum hold seconds\n"); return 1; }
	int ar = atoi(argv[1]), d1r = atoi(argv[2]), d2r = atoi(argv[3]), d1l = atoi(argv[4]), rr = atoi(argv[5]), ks = atoi(argv[6]);
	int block = atoi(argv[7]), fnum = atoi(argv[8]);
	double hold = atof(argv[9]), seconds = atof(argv[10]);
	OPN2_SetChipType(ym3438_mode_ym2612);
	OPN2_Reset(&chip);
	w(0x22, 0); w(0x27, 0); w(0x2B, 0);
	/* OP4 of channel 1 is register offset +0x0C */
	w(0x3C, 0x01); w(0x4C, 0); w(0x5C, (ks << 6) | ar); w(0x6C, d1r); w(0x7C, d2r); w(0x8C, (d1l << 4) | rr); w(0x9C, 0);
	w(0xB0, 7); w(0xB4, 0xC0);
	w(0xA4, (block << 3) | (fnum >> 8)); w(0xA0, fnum & 0xFF);
	w(0x28, 0x80);   /* OP4 alone on */
	const int rate = 7670453 / 144;
	long frames = (long)(seconds * rate), off = (long)(hold * rate);
	/* Which slot is channel 1's OP4: the one whose level moves from 0x3FF */
	int slot = -1;
	for (long f = 0; f < frames; f++) {
		if (f == off) w(0x28, 0x00);
		clocks(24);
		if (slot < 0) for (int s = 0; s < 24; s++) if (chip.eg_level[s] != 0x3FF) slot = s;
		if (f % (rate / 100) == 0) printf("%.2f %d\n", f / (double)rate, slot < 0 ? 1023 : chip.eg_level[slot]);
	}
	return 0;
}
