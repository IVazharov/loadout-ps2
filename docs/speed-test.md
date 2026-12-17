# Speed test

The speed test measures how fast game data can travel from the PC to the PS2. Loadout Bay receives the data into memory and throws it away, or, in a disk run, writes it to the hard disk. It times each run itself. `tools/Loadout.SpeedTest` sends the data and prints the PC's figure next to Loadout Bay's.

1 MB is 1048576 bytes. Every number on the wire is little-endian.

## Run it

1. Start Loadout Bay on the PS2. The speed test listens on TCP 45070 and UDP 45071; the network settings screen (Triangle) lists the ports.
2. On the PC, from the repository root:

```powershell
dotnet run --project tools/Loadout.SpeedTest -c Release -- 192.168.1.50 tcp --mb 256
dotnet run --project tools/Loadout.SpeedTest -c Release -- 192.168.1.50 udp --mb 256 --rate 6,8,10,12
```

A disk run writes the TCP data to the hard disk:

```powershell
dotnet run --project tools/Loadout.SpeedTest -c Release -- 192.168.1.50 tcp --mb 256 --disk
```

`--rate` paces UDP in MB/s, and a list runs one test per rate. `--rate 0` sends as fast as the PC can, which mostly measures how many packets the PS2 drops. `--datagram` sets the UDP packet size, up to 1472 bytes.

Loadout Bay shows each run on its screen, and the tool prints both measurements.

## Disk runs

A disk run removes any partition named `LOADOUT.SPEEDTEST`, creates a new one just big enough for the data, and writes the data after the partition's 4 MB header area, the way game data is stored. Each 256 KiB block is copied to IOP memory and written with the hard disk driver's `HIOCTRANSFER` command. Writes go through a 16 MB ring of 64 blocks: a writer thread, one priority step below the receiver, writes the oldest block while new ones are received, and a slow write does not stall the network. The time runs until the last block is on the disk. The partition is removed afterwards. With `--keep` it stays, so the data can be checked; the next disk run replaces it.

The partition is typed PFS but never formatted, and its name has no `PP.` prefix, so Open PS2 Loader does not list it as a game. A disk run writes nothing else on the disk. The data size must be a whole number of 512-byte sectors.

The partition keeps within where a game's must end (CONSOLE_INFO's `apa_limit`: an APA-Jail disk's APA area, or 128 GiB on a disk Sony's 28-bit software reads), checked before it is made and after, as a game's is; past it, the run ends without writing.

`--unit` sets how many KiB each disk write covers, and a list such as `--unit 32,64,128,256` runs one disk test per size. On the console, smaller writes were slower: each write has a fixed cost. Writes of 512 KiB, gathered from two blocks, were no faster than 256 KiB, and a 1 MiB buffer did not fit in IOP memory.

## TCP, port 45070

The PC connects and sends a 16-byte header, then the data.

| Offset | Size | Field |
|---|---|---|
| 0 | 4 | magic `LBT1` (0x3154424C) |
| 4 | 4 | flags: bit 0 writes to the hard disk, bit 1 keeps the test partition, bits 16-31 set the size of each disk write in KiB (16, 32, 64, 128, or 256; 0 means 256) |
| 8 | 8 | total data bytes that follow |

After the last byte, Loadout Bay replies with 24 bytes and closes the connection:

| Offset | Size | Field |
|---|---|---|
| 0 | 8 | data bytes received |
| 8 | 8 | microseconds from the first data byte to the last, writes included |
| 16 | 4 | status: 0, or a negative errno when a disk run failed |
| 20 | 4 | reserved, 0 |

## UDP, port 45071

Each datagram starts with a 12-byte header, followed by any payload.

| Offset | Size | Field |
|---|---|---|
| 0 | 4 | magic `LBU1` (0x3155424C) |
| 4 | 4 | run ID, chosen by the PC |
| 8 | 4 | sequence number, from 0 |

A new run ID starts a new count. The end packet has sequence number 0xFFFFFFFF and 4 more bytes: the number of data packets sent. The PC repeats it until Loadout Bay replies, because it can be lost like any other packet. Loadout Bay answers every end packet for the current run with 32 bytes:

| Offset | Size | Field |
|---|---|---|
| 0 | 4 | magic `LBR1` (0x3152424C) |
| 4 | 4 | run ID |
| 8 | 4 | data packets received |
| 12 | 4 | data packets sent, copied from the end packet |
| 16 | 8 | bytes received, headers included |
| 24 | 8 | microseconds from the first data packet to the last |

A run with no packet for 3 seconds ends without a reply.

The tool has other commands for working with Loadout Bay. Run it without arguments for the list.

## Files on the console

With Loadout Bay 0.12.0 or later, these commands read and change the console's files by path, through the PATH commands of [bay-protocol.md](bay-protocol.md#paths-and-the-guard), so console tests need no steps on the TV. A path is `hdd0:<partition>/<path>`, such as `hdd0:+OPL/APPS/wLaunchELF/BOOT.ELF`, `mc0:/<path>` or `mc1:/<path>` on memory card 1 or memory card 2, or `mass0:/<path>` on the USB stick. An older Loadout Bay answers that it needs updating, and one before 0.12.0-dev.37 reads and changes only the hard disk.

| Command | What it does |
|---|---|
| `<ps2-address> console` | Prints how the PS2 starts, as Loadout Bay finds it, in CONSOLE_INFO's `key=value` form: `romver`, `hdd_boot`, `opl_partition`, `opl_free`, `apa_jail`, `apa_limit` and `apa_past_limit` (where new partitions must end, 0 for anywhere, and whether one already ends past it), `config_unparsed` (1 when a launcher's settings couldn't be read, so every ELF and IRX needs a yes), `bay` (where Loadout Bay was started from), `console_id` (`(given)` when Loadout Bay gave the console's ID, never the ID itself, which Loadout keeps only as a hash; empty when it gave none) and `bay_started` (when Loadout Bay started, by the PS2's clock, which changes each time it starts; Loadout Bay 0.12.0-dev.136 or later for both), then a `launcher`, `launch`, `launch_by` or `marker` line for each launcher settings file, file a launcher starts, settings file and file it starts (`launch_by=<settings file>|<file>`), and sign of how the PS2 starts. |
| `<ps2-address> path list <folder>` | Lists a folder, or a partition's root such as `hdd0:+OPL` (Loadout Bay 0.12.0-dev.130 or later): each name, as the other commands take it in a path (`%XX` for a character a path must escape, the name itself after it), or said to be one no path can carry, with its size and when it last changed in UTC, and on a memory card its mode (such as `mode 0x8427` for a save's folder; Loadout Bay 0.12.0-dev.136 or later), then the PC's own UTC time to compare with. |
| `<ps2-address> path class <path>` | How the guard judges writing the path: `Free`, `Confirm` or `Never`, with its reason. |
| `<ps2-address> path tree <path>` | Counts what is under a file, a folder, or a partition's or device's root, with `PATH_TREE` (Loadout Bay 0.12.0-dev.132 or later), a reply about every second until the count is whole: the files, folders and bytes, the names left out (ones a path can't name, by the rules for existing names or the 255 bytes of an escaped path, and everything in such a folder), the files of 4 GiB or more with the first one's path, and how the guard judges deleting it all: `Free`, `Confirm` or `Never`, with its reason. It also prints how many replies the count took and how long. |
| `<ps2-address> path get <path> <file>` | Reads a file into a file on the PC and prints its SHA-256. |
| `<ps2-address> path put <file> <path> [--confirmed] [--cancel-after <MB>] [--new-card-file]` | Writes a file, which goes into `<path>.part` and replaces the file once all of it is there; the old file stays as `<path>.bak`. Its folder must be there. `--cancel-after` cancels once that many MB are sent, between chunks, and asks Loadout Bay to delete the `.part`, which it does without a yes, as its own write made it; the old file stays whole. A Loadout Bay before 0.12.0-dev.37 refuses that delete where the guard wants a yes for it or never allows it, and the `.part` stays until the next write of that name replaces it. `--new-card-file` (Loadout Bay 0.12.0-dev.136 or later) writes a new file on a memory card straight to its name, with no `.part` and no `.bak`, so its name may have up to 31 letters, and (Loadout Bay 0.12.0-dev.137 or later) characters such as `'` or `!` written as `%XX`, as in `mc1:/BASLUS-97198YAOTWTD%21/Funk%27s.x`: a file of that name already there is refused (status -17), and so is a place that isn't only the card's question, such as a launcher's file (status -22); a cancel then asks Loadout Bay to delete the name itself, and closing the connection mid-file leaves nothing of it. |
| `<ps2-address> path setinfo <path> [--created <time>] [--modified <time>] [--mode <hex>] [--confirmed]` | Sets a file's or folder's times and permission bits on a memory card with `PATH_SETINFO` (Loadout Bay 0.12.0-dev.136 or later): a time in ISO 8601 form, such as `2026-11-27T14:05:00Z` (UTC unless it says its zone), and the mode's permission bits in hex (`1` read, `2` write, `4` execute, `8` protected, `2000` hidden; a mode as `path list` prints it, such as `0x8427`, sends only those bits). What isn't given stays as it is. Off a memory card Loadout Bay refuses it (status -134). |
| `<ps2-address> path rm <path> [--confirmed]` | Deletes a file, or a folder with everything in it. A file a launcher or OPL depends on is kept as `<name>.bak` instead. |
| `<ps2-address> path mkdir <path> [--confirmed]` | Makes a folder in a folder that is there. On a memory card its name may hold characters such as `!` written as `%XX` (Loadout Bay 0.12.0-dev.137 or later). |
| `<ps2-address> path mv <from> <to> [--confirmed]` | Renames a file or folder within its folder. On a memory card, which has no rename, Loadout Bay copies a file and deletes the old one, and doesn't rename a folder. |
| `<ps2-address> card info [--watch <seconds>]` | What is in each memory card slot, with `CARD_INFO` (Loadout Bay 0.12.0-dev.134 or later): the kind (`None`, `Ps2`, `Ps2Unformatted`, `PlayStation` or `Other`), the free KB, the size in KB (not known: the PS2's own card driver doesn't tell it) and whether another card was put in since the connection's setup was found. `--watch` finds the setup first, asks again every 2 seconds for that many seconds, which keeps the connection, printing the slots each time they change, so a card can be swapped meanwhile; then, on each slot that shows the swap, it tries making the folder `LOADOUT-SWAP-CHECK`, which Loadout Bay must refuse with `-ESTALE` (status -133), and says so. |
| `<ps2-address> card format <1\|2> [--confirmed]` | Formats memory card 1 or 2 with `CARD_FORMAT` (Loadout Bay 0.12.0-dev.134 or later), which erases everything on it. Loadout Bay refuses a card the PS2 starts from (`Never`, with its reason, such as "FreeMcBoot starts the PS2 from this card."), one with no PS2 card in the slot, and one swapped since the setup was found; without `--confirmed` it asks for the yes (`Confirm`). |
| `<ps2-address> app install <elf> --name <folder> --title <title> [--confirmed]` | Puts a PS2 ELF into OPL's Apps, as OPL lists apps: `APPS/<folder>` in OPL's partition (`OPL/APPS/<folder>` in one whose name doesn't start with `+`), with the ELF under its own file name and a `title.cfg` (`title=` and `boot=`). It checks the room in OPL's partition first and prints what is left. |

Every change goes through Loadout Bay's never-brick guard. A change that could stop the PS2 from starting is refused whatever the command says (`Never`), and one that a launcher or OPL depends on, or any change on a memory card, is refused unless `--confirmed` gives the yes that Loadout asks the user for (`Confirm`). A refusal prints the class and the guard's reason, such as `Refused (Never, status -13): Loadout Bay keeps itself here.`

## Drives on this PC

`drives [--virtual] [--games]` lists the drives the target picker offers: USB, SD and removable-media drives, never an internal disk, with each one's bus, file system, space and volume serial number; `--virtual` adds virtual disks (a mounted .vhd), and `--games` lists the games Loadout finds in each drive's DVD and CD folders, with the disc ID from the file's name or from the iso. It opens each drive's device without admin rights.

`eject <drive> [--virtual]` ejects one of those drives as Loadout's Eject does and prints how it went: `Ejected`, `InUse` (a program has a file open on it) or `Failed` with Windows' reason. A virtual disk is let go of but stays attached: only Disk Management's Detach VHD takes it away.

## Original discs in a PC drive

A proof of concept for installing a game from its original disc. The disc commands open the drive (such as `E:`) without admin rights and read its 2048-byte sectors, the same bytes as the Redump iso.

- `disc-info E:` shows the disc type, size and layers, and the game's disc ID.
- `read-image E: [--out <iso>]` reads the whole disc, prints the speed and the MD5 and SHA-1 that Redump lists, and can save it as an iso.
- `<ps2-address> install E: [--check]` streams the disc straight to Loadout Bay.
- `disc-copy E: <iso> [--minutes <n>] [--cleaned | --another-drive]` backs up a damaged disc to an iso with Loadout's own disc copier (`src/Loadout.Core/Discs`). A first pass reads it in order and jumps past weak spots. Then passes go over what is missing in pieces of 128, 16 or 1 sectors: smaller after a failure, bigger after good reads, every second pass from the end backwards, and the rest of a dead 16-sector error-correction block is left for the next pass. After each failed read the drive is rested until it reads again, because some drives refuse every read for half a minute after one fails. It never gives up by itself: it goes on until the copy is complete or it is stopped (Ctrl+C or `--minutes`), and says when it has stalled. Progress is kept in `<iso>.map`, so the same command goes on after a stop. `--cleaned` (after cleaning the disc) and `--another-drive` start the passes over in big pieces. An incomplete copy lists the missing stretches, how far from the centre they are, and the files they are in.
- `write-chd <iso> <chd> [--threads <n>]` and `write-chd <bin> <chd> --cd MODE2_RAW` write a DVD iso or a one-track CD bin as a chd, as Back up discs does, then read it back with Loadout's chd reader and print the size, the speed and the SHA-1 Redump lists for the iso or bin. On a laptop with an i7-12700H, 10 threads wrote 23-25 MB/s: The Mummy Returns to 58.6% of its iso, Need for Speed ProStreet to 81.0%, NBA Street's bin to 60.9%, each read back unchanged.
- `write-zso <iso|bin|chd> <zso> [--fat32]` compresses an image as ZSO, as an install to a drive does for OPL 1.2 (each 2048-byte sector as an LZ4 block when that saves 5%, on half the processor's threads; `--fat32` stops it past 4 GB), then reads it back as that install checks it and prints the size, how many sectors were kept as they are, the speeds and the image's SHA-1. On a laptop with an i7-12700H: LEGO Star Wars II (4.29 GB, from a chd) to 30.6% at 245 MB/s; a 400 MB stretch of it to 84.5%, within 0.003% of OPL's own pc/ziso.py at its highest level.
- `unpack-7z <archive.7z> <folder>` unpacks a 7z archive with the reader Loadout uses for Neutrino's release (stored, LZMA and LZMA2 blocks, each file's CRC checked) and lists its files.
- `prepare-image <disk image or fixed .vhd> fat32|exfat [<label>]` lays a disk image out as Prepare for PS2 lays a drive out, with no admin rights: the first and last MiB wiped, one MBR partition from 1 MiB, and for fat32 Loadout's own FAT32 (exfat leaves the partition for Windows to format). A fixed .vhd keeps its footer, so a detached test drive can be laid out and attached again.
- `nhddl [<folder> [--mx4sio]]` reads NHDDL's latest release on GitHub and the Neutrino it ships (else Neutrino's latest release) and prints them with the SHA-256s GitHub gives; with a folder, it downloads both, checks them, and copies them into the folder as Loadout does onto a drive set up for OPL and NHDDL (`nhddl.elf`, or `nhddl-m4s.elf` with `--mx4sio`, at the root and in `APPS\NHDDL`; Neutrino in `neutrino\`).
- `redump-check <iso> [--refresh]` hashes an image (size, CRC-32, MD5, SHA-1) and checks it against Redump's PS2 list with Loadout's own check, which downloads the list from http://redump.org/datfile/ps2/ to `%TEMP%\Loadout.SpeedTest\redump` when it has none or it is a month old (`--refresh`: now). A complete `disc-copy` ends with this check.
- `disc-map`, `disc-probe` and `disc-fastfail` are the experiments that shaped `disc-copy`.

Tested with one slim USB drive: a clean DVD read at 5.4 MB/s and matched Redump; a badly scratched one took a 20-minute fast pass to 97%, then sweeps and two cleanings to a full copy that matched Redump.
