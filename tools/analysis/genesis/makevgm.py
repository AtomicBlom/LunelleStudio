"""One SMPS voice playing one note, as a VGM for the YM2612: its registers on channel 1, the note held, then let go.

Usage: python -I makevgm.py voices.asm voiceId midiNote holdSeconds totalSeconds out.vgm [--volume n]
  --volume adds n to the carriers' TL, as a song's channel volume does.
"""
import struct, sys, os

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import smps2lunelle as s2l

CLOCK = 7670453
SPACED = '--spaced' in sys.argv
FS = CLOCK / 144

# Each slot's register offset: OP1 +0, OP2 +8, OP3 +4, OP4 +C (the chip's order is 1, 3, 2, 4)
OFFSET = {1: 0x0, 2: 0x8, 3: 0x4, 4: 0xC}


def vgm(voice, note, hold, total, volume=0):
    out = bytearray()

    def w(reg, val):
        out.extend((0x52, reg, val & 0xFF))
        if SPACED:
            out.append(0x70)    # a sample's wait after each write, so none can crowd another out

    def wait(seconds):
        n = int(round(seconds * 44100))
        while n > 0:
            k = min(n, 65535)
            out.extend((0x61, k & 0xFF, k >> 8))
            n -= k

    alg, fb = voice['Algorithm'][0], voice['Feedback'][0]
    _, carriers = s2l.ALGORITHMS[alg]
    w(0x22, 0)          # LFO off
    w(0x27, 0)          # channel 3 normal
    w(0x2B, 0)          # DAC off
    w(0x28, 0x00)       # channel 1 off
    for arg in range(4):
        slot = s2l.ARG_TO_SLOT[arg]
        o = OFFSET[slot]
        g = lambda k: voice[k][arg]
        tl = g('TotalLevel') & 0x7F
        if slot in carriers:
            tl = min(127, tl + volume)
        w(0x30 + o, (g('Detune') << 4) | g('CoarseFreq'))
        w(0x40 + o, tl)
        w(0x50 + o, (g('RateScale') << 6) | g('AttackRate'))
        w(0x60 + o, (g('AmpMod') << 7) | g('DecayRate1'))
        w(0x70 + o, g('DecayRate2'))
        w(0x80 + o, (g('DecayLevel') << 4) | g('ReleaseRate'))
        w(0x90 + o, 0)
    w(0xB0, (fb << 3) | alg)
    w(0xB4, 0xC0)       # both speakers
    hz = 440 * 2 ** ((note - 69) / 12)
    block = 0
    while True:
        fnum = round(hz * (1 << 20) / FS / (2 ** (block - 1)))
        if fnum < 2048 or block == 7:
            break
        block += 1
    w(0xA4, (block << 3) | (fnum >> 8))
    w(0xA0, fnum & 0xFF)
    wait(0.01)
    w(0x28, 0xF0)       # key on, all four operators
    wait(hold)
    w(0x28, 0x00)
    wait(total - hold - 0.01)
    out.append(0x66)

    header = bytearray(0x100)
    header[0:4] = b'Vgm '
    struct.pack_into('<I', header, 0x04, len(header) + len(out) - 4)
    struct.pack_into('<I', header, 0x08, 0x150)
    struct.pack_into('<I', header, 0x18, int(total * 44100))
    struct.pack_into('<I', header, 0x2C, CLOCK)
    struct.pack_into('<I', header, 0x34, 0x100 - 0x34)
    return bytes(header + out)


if __name__ == '__main__':
    src, vid, note, hold, total, path = sys.argv[1], int(sys.argv[2], 16), int(sys.argv[3]), float(sys.argv[4]), float(sys.argv[5]), sys.argv[6]
    volume = int(sys.argv[sys.argv.index('--volume') + 1]) if '--volume' in sys.argv else 0
    text = open(src, encoding='utf-8').read()
    voices = {v['id']: v for v in s2l.parse(text[text.index('Voices:'):] if 'Voices:' in text else text)}
    open(path, 'wb').write(vgm(voices[vid], note, hold, total, volume))
