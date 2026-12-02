# SMPS sources

The Sonic songs and sound driver that `smps2song.py` and `smps2lunelle.py` convert, as SMPS2ASM source. They're Sega's
music data, so they aren't kept in this repository. Each comes from a Sonic Retro disassembly:

| File here | Disassembly | File there |
|---|---|---|
| `s1-ghz.asm` | <https://github.com/sonicretro/s1disasm> | Green Hill's music (`Mus81`, in the sound folder) |
| `s2-ehz.asm` | <https://github.com/sonicretro/s2disasm> | Emerald Hill's music (in the sound folder) |
| `s3-hcz1.asm` | <https://github.com/sonicretro/skdisasm> | `Sound/Music/HCZ1.asm` |
| `s3-hcz2.asm` | <https://github.com/sonicretro/skdisasm> | `Sound/Music/HCZ2.asm` |
| `s3-driver.asm` | <https://github.com/sonicretro/skdisasm> | `Sound/Z80 Sound Driver.asm` (its universal voice bank) |

Copy each in under the name in the first column. `samples/SixteenBit/NOTES.md` has the commands that convert them.

Everything in this folder but this README is ignored by git.
