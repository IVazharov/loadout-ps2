# LZARI

Loadout's LZARI decoder, `src/Loadout.Core/Cards/SaveFiles/Lzari.cs`, which unpacks Action Replay MAX saves (`.max`), is ported from Haruhiko Okumura's LZARI.C of 4/7/1989 and altered: it is C#, it decodes only, and it bounds what it reads and gives. The tests' encoder (`tests/Loadout.Tests/Cards/SaveFileWriters.cs`) is ported from the same file.

- Source: `lzari.c` in comp.binaries.ibm.pc v02i054 (9 April 1989), as archived in [lz-comp.txt](https://test.nic.funet.fi/pub/msdos/Info/lz-comp.txt). Nothing is taken from later versions, such as the one in LDS, which adds a line on non-commercial use.
- Licence: the source says: "4/7/1989 Haruhiko Okumura. Use, distribute, and modify this program freely. Please send me your improved versions."
