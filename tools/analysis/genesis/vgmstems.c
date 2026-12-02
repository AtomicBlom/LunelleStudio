/*
 * vgmstems: renders a VGM file (YM2612 + SN76489, as the Mega Drive's music logs) to one WAV per channel:
 * fm1..fm6 (fm6 is the DAC while it's on), psg1..psg3, noise, and the mix. The YM2612 is Nuked-OPN2 (accurate, in
 * YM2612 mode: its DAC's ladder gap included); the PSG is a plain SN76489.
 *
 *   vgmstems in.vgm outPrefix [seconds]
 *
 * Output is 16-bit stereo at the chip's own rate (53267 Hz). Levels: an FM channel at full scale is 0.25, a PSG
 * channel at full volume 0.15, roughly the console's balance.
 */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <math.h>
#include "nuked/ym3438.h"

int nuked_out_channel;

static unsigned char *vgm;
static long vgm_len;

static unsigned u32(long at) { return vgm[at] | vgm[at + 1] << 8 | vgm[at + 2] << 16 | (unsigned)vgm[at + 3] << 24; }

/* --- The YM2612's writes, queued: an address and its data a few cycles apart, as a real bus spaces them --- */
#define QUEUE 65536
static unsigned char q_port[QUEUE], q_val[QUEUE];
static int q_head, q_tail;
static int solo;   /* 0 all, 1..6 one YM2612 channel alone (6 with the DAC) */
static void ym_write(int port, int reg, int val)
{
	if (solo != 0 && port == 0 && reg == 0x28) {
		int code = val & 7, ch = code < 3 ? code + 1 : code;   /* codes 0,1,2,4,5,6 are channels 1-3, 4-6 */
		if (ch != solo) val &= 0x0F;                            /* another channel's key-on, as a key-off */
	}
	if (solo != 0 && solo != 6 && port == 0 && reg == 0x2B) val = 0;   /* the DAC off unless it's the solo */
	q_port[q_tail] = (unsigned char)(port * 2); q_val[q_tail] = (unsigned char)reg; q_tail = (q_tail + 1) % QUEUE;
	q_port[q_tail] = (unsigned char)(port * 2 + 1); q_val[q_tail] = (unsigned char)val; q_tail = (q_tail + 1) % QUEUE;
}

/* --- SN76489 --- */
static int psg_freq[4], psg_att[4] = { 15, 15, 15, 15 }, psg_latch, psg_count[4], psg_out[4] = { 1, 1, 1, 1 };
static unsigned psg_lfsr = 0x8000;
static double psg_vol[16];
static void psg_write(int d)
{
	if (d & 0x80) {
		psg_latch = (d >> 4) & 7;
		int ch = psg_latch >> 1;
		if (psg_latch & 1) psg_att[ch] = d & 15;
		else if (ch < 3) psg_freq[ch] = (psg_freq[ch] & 0x3F0) | (d & 15);
		else { psg_freq[3] = d & 7; psg_lfsr = 0x8000; }
	} else {
		int ch = psg_latch >> 1;
		if (psg_latch & 1) psg_att[ch] = d & 15;
		else if (ch < 3) psg_freq[ch] = (psg_freq[ch] & 15) | ((d & 63) << 4);
		else { psg_freq[3] = d & 7; psg_lfsr = 0x8000; }
	}
}
/* One tick of the PSG's divided clock (clock / 16) */
static void psg_tick(void)
{
	for (int ch = 0; ch < 3; ch++) {
		if (--psg_count[ch] <= 0) {
			psg_count[ch] = psg_freq[ch] ? psg_freq[ch] : 1;
			psg_out[ch] = psg_freq[ch] > 1 ? -psg_out[ch] : 1;
		}
	}
	if (--psg_count[3] <= 0) {
		int r = psg_freq[3] & 3;
		psg_count[3] = r == 0 ? 0x10 : r == 1 ? 0x20 : r == 2 ? 0x40 : (psg_freq[2] ? psg_freq[2] : 1);
		psg_count[3] *= 2;
		int fb = (psg_freq[3] & 4) ? (((psg_lfsr >> 0) ^ (psg_lfsr >> 3)) & 1) : (psg_lfsr & 1);
		psg_lfsr = (psg_lfsr >> 1) | (fb << 15);
		psg_out[3] = (psg_lfsr & 1) ? 1 : -1;
	}
}

/* --- Output: per stem, accumulated stereo at the chip's rate --- */
#define STEMS 11
static const char *stem_name[STEMS] = { "ym", "-", "-", "-", "-", "-", "psg1", "psg2", "psg3", "noise", "mix" };
static short *stem_data[STEMS];
static long frames_out, frames_cap;

static void put(int stem, double l, double r)
{
	short *d = stem_data[stem];
	double vl = l * 32767, vr = r * 32767;
	d[frames_out * 2] = (short)(vl > 32767 ? 32767 : vl < -32768 ? -32768 : vl);
	d[frames_out * 2 + 1] = (short)(vr > 32767 ? 32767 : vr < -32768 ? -32768 : vr);
}

static void write_wav(const char *path, short *data, long frames, int rate)
{
	FILE *f = fopen(path, "wb");
	unsigned bytes = (unsigned)(frames * 4), v;
	fwrite("RIFF", 1, 4, f); v = 36 + bytes; fwrite(&v, 4, 1, f); fwrite("WAVEfmt ", 1, 8, f);
	v = 16; fwrite(&v, 4, 1, f);
	short s = 1; fwrite(&s, 2, 1, f); s = 2; fwrite(&s, 2, 1, f);
	v = (unsigned)rate; fwrite(&v, 4, 1, f); v = (unsigned)rate * 4; fwrite(&v, 4, 1, f);
	s = 4; fwrite(&s, 2, 1, f); s = 16; fwrite(&s, 2, 1, f);
	fwrite("data", 1, 4, f); fwrite(&bytes, 4, 1, f);
	fwrite(data, 4, (size_t)frames, f);
	fclose(f);
}

int main(int argc, char **argv)
{
	if (argc < 3) { fprintf(stderr, "vgmstems in.vgm outPrefix [seconds]\n"); return 1; }
	FILE *f = fopen(argv[1], "rb");
	if (!f) { perror(argv[1]); return 1; }
	fseek(f, 0, SEEK_END); vgm_len = ftell(f); fseek(f, 0, SEEK_SET);
	vgm = malloc((size_t)vgm_len); fread(vgm, 1, (size_t)vgm_len, f); fclose(f);
	if (memcmp(vgm, "Vgm ", 4)) { fprintf(stderr, "not a VGM (ungzip a .vgz first)\n"); return 1; }

	unsigned version = u32(0x08);
	unsigned total = u32(0x18);
	unsigned sn_clock = u32(0x0C);
	unsigned ym_clock = version >= 0x110 ? u32(0x2C) : u32(0x10);
	if (!ym_clock) ym_clock = 7670453;
	if (!sn_clock) sn_clock = 3579545;
	long data = version >= 0x150 && u32(0x34) ? 0x34 + u32(0x34) : 0x40;
	double seconds = argc > 3 ? atof(argv[3]) : total / 44100.0;
	solo = argc > 4 ? atoi(argv[4]) : 0;
	int rate = (int)(ym_clock / 144);

	for (int i = 0; i < 15; i++) psg_vol[i] = pow(10, -2.0 * i / 20);
	psg_vol[15] = 0;

	frames_cap = (long)(seconds * rate) + 16;
	for (int i = 0; i < STEMS; i++) stem_data[i] = calloc((size_t)frames_cap * 2, sizeof(short));

	static ym3438_t chip;
	OPN2_SetChipType(ym3438_mode_ym2612);
	OPN2_Reset(&chip);

	unsigned char *pcm = NULL; long pcm_len = 0, pcm_pos = 0;
	long at = data;
	double vgm_samples = 0;         /* where the log is, in its 44.1 kHz samples */
	double psg_ticks_per_frame = sn_clock / 16.0 / rate, psg_phase = 0;
	int gap = 0;                    /* cycles until the next queued write may go */

	while (frames_out < frames_cap - 1) {
		/* Run the log up to where the output is */
		while (vgm_samples <= (double)frames_out * 44100.0 / rate && at < vgm_len) {
			int c = vgm[at];
			if (c == 0x52 || c == 0x53) { ym_write(c - 0x52, vgm[at + 1], vgm[at + 2]); at += 3; }
			else if (c == 0x50) { psg_write(vgm[at + 1]); at += 2; }
			else if (c == 0x4F) at += 2;
			else if (c == 0x61) { vgm_samples += vgm[at + 1] | vgm[at + 2] << 8; at += 3; }
			else if (c == 0x62) { vgm_samples += 735; at += 1; }
			else if (c == 0x63) { vgm_samples += 882; at += 1; }
			else if (c >= 0x70 && c <= 0x7F) { vgm_samples += (c & 15) + 1; at += 1; }
			else if (c >= 0x80 && c <= 0x8F) {
				if (pcm && pcm_pos < pcm_len) ym_write(0, 0x2A, pcm[pcm_pos++]);
				vgm_samples += c & 15; at += 1;
			}
			else if (c == 0xE0) { pcm_pos = u32(at + 1); at += 5; }
			else if (c == 0x67) {
				unsigned len = u32(at + 3);
				if (vgm[at + 2] == 0x00) { pcm = vgm + at + 7; pcm_len = len; }
				at += 7 + len;
			}
			else if (c == 0x66) { at = vgm_len; }
			else if (c >= 0x30 && c <= 0x3F) at += 2;
			else if (c >= 0x40 && c <= 0x4E) at += 3;
			else if (c >= 0xA0 && c <= 0xBF) at += 3;
			else if (c >= 0xC0 && c <= 0xDF) at += 4;
			else if (c >= 0xE1) at += 5;
			else { fprintf(stderr, "unknown command %02X at %lX\n", c, at); at += 1; }
		}

		/* One output frame: 24 cycles of the YM2612, each a channel's turn at the DAC */
		double ym_l = 0, ym_r = 0;
		for (int cyc = 0; cyc < 24; cyc++) {
			if (gap > 0) gap--;
			else if (q_head != q_tail) {
				OPN2_Write(&chip, q_port[q_head], q_val[q_head]);
				q_head = (q_head + 1) % QUEUE;
				gap = (q_port[q_head == 0 ? QUEUE - 1 : q_head - 1] & 1) ? 32 : 2;   /* after data, a whole round of the slots and more: the chip is busy 32 cycles */
			}
			Bit16s buf[2];
			OPN2_Clock(&chip, buf);
			ym_l += buf[0]; ym_r += buf[1];
		}
		/* Each channel has 4 of the 24 cycles and full scale is 256 a cycle: a channel at full scale is 0.25 */
		double mix_l = ym_l / 4 / 256 * 0.25, mix_r = ym_r / 4 / 256 * 0.25;
		/* The DAC's offset (its ladder gap, even from silent channels) is a constant: blocked, 2 Hz and below */
		static double dc_l, dc_r;
		dc_l += (mix_l - dc_l) * (2 * 3.14159265 * 2 / rate); dc_r += (mix_r - dc_r) * (2 * 3.14159265 * 2 / rate);
		mix_l -= dc_l; mix_r -= dc_r;
		put(0, mix_l, mix_r);

		/* The PSG, averaged over its ticks in this frame */
		double p[4] = { 0 };
		int n = 0;
		for (psg_phase += psg_ticks_per_frame; psg_phase >= 1; psg_phase -= 1, n++) {
			psg_tick();
			for (int ch = 0; ch < 4; ch++) p[ch] += psg_out[ch] * psg_vol[psg_att[ch]];
		}
		for (int ch = 0; ch < 4; ch++) {
			double v = n ? p[ch] / n * 0.15 : 0;
			put(6 + ch, v, v); mix_l += v; mix_r += v;
		}
		put(10, mix_l, mix_r);
		frames_out++;
		if (at >= vgm_len && q_head == q_tail && vgm_samples < (double)frames_out * 44100.0 / rate - 44100) break;
	}

	char path[1024];
	for (int i = 0; i < STEMS; i++) {
		/* A solo run writes only its channel; the full run, the PSG's channels and the mix */
		if (stem_name[i][0] == '-' || (solo != 0 && i != 0) || (solo == 0 && i == 0)) continue;
		snprintf(path, sizeof path, "%s-%s.wav", argv[2], stem_name[i]);
		write_wav(path, stem_data[i], frames_out, rate);
	}
	printf("%ld frames at %d Hz (%.1f s), loop at %.1f s\n", frames_out, rate, frames_out / (double)rate,
		u32(0x1C) ? (total - u32(0x20)) / 44100.0 : -1.0);
	return 0;
}
