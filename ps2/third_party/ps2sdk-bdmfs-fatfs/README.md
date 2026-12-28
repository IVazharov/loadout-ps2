# ps2sdk BDM FAT driver with FatFs

The USB stick's file system driver that Loadout Bay loads, built as `loadout-fatfs.irx` in place of ps2sdk's `bdmfs_fatfs.irx`.

- Source: [ps2sdk](https://github.com/ps2dev/ps2sdk) commit `47f6b2e276cba202999d3f24081f56c844ee30aa` (2026-11-16), the same ps2sdk as the `ps2dev/ps2dev` image that builds Loadout Bay (the image of that day, pinned by its digest in CI), and the same commit as `ps2sdk-apa`.
- Files: `iop/fs/bdmfs_fatfs/src/*` copied into `src/`, and FatFs's `source/diskio.c`, `ff.c`, `ffsystem.c`, `ffunicode.c` and `source/include/*` into `src/fatfs/`, from [fjtrujy/FatFs](https://github.com/fjtrujy/FatFs) commit `18cc3d9e07473a6aa3d783a66224b243a7b4974c` (branch `iop-r0.16`, FatFs R0.16 with the IOP's changes), the FatFs that ps2sdk's `download_dependencies.sh` fetches at that ps2sdk commit. Unchanged apart from line endings and the changes below, each marked `Loadout:`.
- Licences: ps2sdk's code is AFL-2.0, in `LICENSE` (ps2sdk's licence file); FatFs is under its own BSD-style licence, in `LICENSE-FatFs.txt` (FatFs's `LICENSE.txt`). `include/loadout-fatfs.h` and `src/loadout_room.c` are Loadout's own, MIT as the rest of Loadout.
- The `Makefile` sets the switches of ps2sdk's own `bdmfs_fatfs.irx`. Built without the changes, it makes a file byte for byte the same as the image's `bdmfs_fatfs.irx` (checked 2026-12-18).

## Why

ps2sdk's driver has no call for a volume's free room: its devctl only stops a unit. And it gives and takes names in code page 869 (Greek), which has no `é`: a `Pokémon` folder a PC wrote listed under its FAT short name, such as `POKMO~1`, and a copy to the PC would lose its real name. It also answered a read error inside a folder as the folder's end, so a listing that failed part-way looked whole.

## The changes

In `src/fatfs/include/ffconf.h`:

- `FF_LFN_UNICODE 2` (0 in ps2sdk): names come and go as UTF-8, so every long name keeps its letters. A short name without a long one (written by an old tool) is converted from code page 869, as FatFs did before. A path that isn't valid UTF-8 names nothing; Loadout Bay answers it `-ENOENT` before it reaches the driver.
- `FF_SFN_BUF 34` (12): room for a short name of 11 characters in UTF-8, where a letter from code page 869 takes up to 3 bytes, and its dot; with 12, such a name would list as `?`.
- `FF_USE_LABEL 1` (0): `f_getlabel` gives the volume's serial number for the stick's mark.

In `src/fs_driver.c`:

- **Three devctls on `mass<n>:`**, with their layouts in `include/loadout-fatfs.h`: `0x4C01` (`LOADOUT_FATFS_ROOM`) fills 20 bytes, the volume's clusters, its free clusters, the bytes in a cluster, its serial and the driver's change count; `0x4C02` (`LOADOUT_FATFS_MARK`) fills 12 bytes without counting, its clusters, the bytes in a cluster and its serial; `0x4C03` (`LOADOUT_FATFS_IOP_FREE`) fills 4 bytes, the largest free block of the IOP's memory, as sysmem's `QueryMaxFreeMemSize` gives it without taking it, with or without a stick (so Loadout Bay never takes the IOP's memory to measure it, which a driver allocating meanwhile, such as a stick's as it attaches, could find taken). The free clusters are FatFs's own count when it has one (FAT32's FSINFO, kept up to date since), else they are counted from the FAT (exFAT: its allocation bitmap) as FatFs's `f_getfree` counts them, but in steps (`src/loadout_room.c`): a call counts at most the sectors its argument says and answers how many it has counted so far, or 0 once the count is whole. It reads up to 16 sectors at a time (`LOADOUT_FATFS_BATCH`), as over USB 1.1 a read of one sector costs about as much as one of several, into an 8 KiB block it takes from the IOP's heap for that call only, through the module's own `malloc` and `free`, which keep interrupts off around sysmem's calls as the driver's other heap calls do, or one sector at a time into its own when the heap has no such block free; a sector FatFs holds changed in its window is taken from there (`loadout_fatfs_window`). FatFs keeps a whole count as `f_getfree` would, so it answers the next call at once and writes the count to the FSINFO sector at its next change there: one made in one call, and one made in steps when nothing changed between them (`loadout_fatfs_keeps`): the driver counts every call that may change a volume (a file opened to write, a write, a seek or a close of such a file, a remove, a folder made, a rename) and every mount and unmount, each step after the first carries the count its first one answered, and a count made over a change isn't kept, as FatFs would go by a wrong count (it takes a count of 0 as a full stick). A FAT32 stick of a few hundred GB with no count of its own has a FAT of hundreds of MB, minutes to read over USB 1.1, and Loadout Bay's watchdog (`src/upgrade.h`) must see the count move on between calls.
- **Errors where ps2sdk's driver gave 0**: `fs_dread`, `fs_read` and `fs_write` give FatFs's error, negated as the driver's other calls give theirs. ps2sdk's gave 0, so a read error inside a folder read as the folder's end and a failed read as the file's end. Only a folder's listing (and a close) passes the error on to Loadout Bay: ps2sdk's fileXio server (`fileXio_Read_RPC`, `fileXio_Write_RPC`) answers a read or a write by the count done before an error, so a file's read that fails still comes back short, which Loadout reads once more, and a write that fails reads as one written short, which the file's close then tells from a full stick.
- **`fs_close` gives the error a write of the file had**, where FatFs's own close may answer that all is well once the stick answers again: a write written short on a file that closes well is a full stick.
- **A name of 255 bytes keeps its end**: `fs_dread` copies a name with `strncpy(buffer->name, fno.fname, 255)`, which leaves the last of iomanX's 256 bytes as it was for a name of exactly 255 bytes, so it came without its NUL and a reader ran past it. The name's end is written there. With UTF-8 such names (85 letters of 3 bytes, or 127 of 2 and one more) list by their long name, where they listed as short names before.
- **`fs_close` and `fs_dclose` free their slot also when FatFs answers an error**, as iomanX forgets the file or folder anyway. ps2sdk's kept the slot taken, so each file or folder open when the stick was pulled kept one of its 128 file and 16 folder slots for as long as the driver ran.

In `src/fatfs/ff.c`: the words of six comments, no code.

In `src/imports.lst`: sysmem's `QueryMaxFreeMemSize`, for `0x4C03`.

The module takes about 4.8 KB more of the IOP's memory than ps2sdk's (59,193 bytes against 54,265: text, data and bss), 512 of them the count's own sector buffer, and an 8 KiB block more while it counts.

## Limits

- A long name of more than 255 bytes in UTF-8 (more than about 85 letters of 3 bytes, such as Japanese) lists under its short name, as iomanX's folder entry holds 255 bytes. On exFAT, which keeps no short names, it lists as `?`, a name Loadout Bay refuses, so its lists leave it out.
- FatFs reads a folder of up to 65,536 entries (2 MB of them), on exFAT more: a folder whose cluster chain loops ends there.
