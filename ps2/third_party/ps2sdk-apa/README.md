# ps2sdk APA hard disk driver

The PS2 hard disk driver that Loadout Bay loads, built as `loadout-hdd.irx`.

- Source: [ps2sdk](https://github.com/ps2dev/ps2sdk) commit `47f6b2e276cba202999d3f24081f56c844ee30aa` (2026-11-16), the same ps2sdk as the `ps2dev/ps2dev` image that builds Loadout Bay (the image of that day, pinned by its digest in CI).
- Files: `iop/hdd/apa/src/*` and `iop/hdd/libapa/src/*.c` and `iop/hdd/libapa/include/libapa.h`, copied into `src/`, unchanged apart from line endings, the third switch below and the two changes after it.
- Licence: AFL-2.0, in `LICENSE` (ps2sdk's licence file).

The build differs from ps2sdk's own `ps2hdd.irx` by three compile switches, set in the `Makefile`:

- `APA_SUPPORT_HDL` lets the driver create partitions of the HDLoader type (`0x1337`).
- `APA_SUPPORT_IOCTL_GETPARTSTART` lets the driver return each part's first sector on the disk, which the game header records.
- `APA_LOADOUT_NO_RAW_WRITES`, Loadout's own (`src/hdd_fio.c`), makes `HDIOC_WRITESECTOR` (a raw sector write) and `HDIOC_SETOSDMBR` (where the MBR says the boot program is) return `-EPERM`, so Loadout Bay changes the disk only through the driver's partitions and files. Reading a sector (`HDIOC_READSECTOR`) still works.

HDLGameInstaller uses a driver with the first two features to lay out its game partitions. Loadout Bay installs games in that layout, so Open PS2 Loader and HDLGameInstaller can both read them.

Apart from that switch, the sources differ from ps2sdk's in two places, each marked `Loadout:` in a comment:

- The driver replays its journal at start again (`src/hdd.c`, with `apaJournalInit` in `src/journal.c` and `src/libapa.h`). ps2sdk commit [`f978fb75`](https://github.com/ps2dev/ps2sdk/commit/f978fb75c80641daa31376d41dbf1375e113c0f3) (2025-01-26) meant to skip the journal of an unformatted disk, but its test is true for every disk, so the journal was never replayed, and the first change after each start wrote a journal without its magic, which no driver replays. A power cut while a partition was made could then leave the partition list broken at its end. Now a formatted disk replays its journal at start, and an unformatted one only gets the journal ready in memory, with nothing written to it.
- Making a partition at the end of a partition list that doesn't end on a 128 MB boundary, as tools that make 8 MB partitions can leave it, fails with `-EINVAL` (`hddAddPartitionHere` in `src/hdd.c`), where ps2sdk's driver loops forever. This is the guard from ps2sdk pull request [#976](https://github.com/ps2dev/ps2sdk/pull/976), not merged when this was written; its other changes are left out.
