# Loadout Bay control protocol

Loadout talks to Loadout Bay over this protocol to read the PS2's game library, to install, delete, and edit games on the PS2's hard disk, to read and write Open PS2 Loader's artwork and game settings, and to read and change files on the console by path, as far as Loadout Bay's never-brick guard allows. A game's data travels over a second connection, the data connection, which `INSTALL_BEGIN` opens the way for. The speed test has its own ports and format, described in [speed-test.md](speed-test.md).

## Connection

Loadout Bay listens on TCP port 45060 for the control connection and on TCP port 45061 for the data connection. The PC always opens both, so the PC needs no inbound firewall rule. Loadout Bay serves one control connection at a time. While one is open, a second connection and the speed test wait. Loadout Bay closes a control connection that sends no request for 30 seconds, unless game data is arriving on its data connection. It sends each reply on the control connection at once, without Nagle's algorithm (`TCP_NODELAY`, since 0.12.0-dev.196), as the PC sends one request at a time.

Every number is little-endian. Strings are UTF-8, padded with NUL bytes to their field size.

## Discovery

Settings' Find Bay locates Loadout Bay without its address. Loadout sends an 8-byte probe from each of the PC's IPv4 addresses to UDP port 45060, at that subnet's broadcast address and at 255.255.255.255 (a Loadout Bay whose netmask differs from the PC's, as PCSX2's DHCP hands out, hears only the second). It sends the probe three times in 1.5 seconds and takes every answer in that time.

| Offset | Size | Probe field |
|---|---|---|
| 0 | 4 | Magic `0x3144424C` ("LBD1") |
| 4 | 4 | The PC's protocol version |

Loadout Bay answers the sender alone with 28 bytes, and ignores any other datagram on the port. The PC takes Loadout Bay's address from the answer's source.

| Offset | Size | Answer field |
|---|---|---|
| 0 | 4 | Magic `0x3144424C` |
| 4 | 4 | Loadout Bay's protocol version |
| 8 | 4 | Flags: bit 0 set when a hard disk is ready |
| 12 | 16 | Loadout Bay's version, such as `0.9.0` |

Loadout Bay answers from its main loop, so a probe that arrives during a control connection waits until it ends. When no Loadout Bay answers, Loadout greets every address of the PC's subnets with HELLO on the control port, 1.5 seconds each and 512 at a time, which also finds a Loadout Bay when broadcasts do not get through. A subnet larger than a /22 is swept only in the /24 around the PC's address. The PC needs no inbound firewall rule: Windows lets the unicast answer to a broadcast through for a few seconds.

## Requests and replies

The PC sends a 12-byte header and then the payload:

| Offset | Size | Field |
|---|---|---|
| 0 | 4 | magic `LBC1` (0x3143424C) |
| 4 | 4 | command |
| 8 | 4 | payload length, at most 66048 (64 KiB + 512) |

Loadout Bay answers each request with a 12-byte header and then the payload:

| Offset | Size | Field |
|---|---|---|
| 0 | 4 | magic `LBC1` (0x3143424C) |
| 4 | 4 | status: 0, or a negative errno value |
| 8 | 4 | payload length |

A request with the wrong magic or a payload over 66048 bytes (65664 before 0.12.0) gets no reply: Loadout Bay closes the connection. An unknown command gets status `-ENOSYS` and no payload. Every command other than `HELLO` gets `-EPROTO` until a `HELLO` with a matching protocol version has succeeded on that connection, apart from `ELF_BEGIN`, `ELF_DATA`, and `ELF_RUN`, which follow any `HELLO` (see [A new Loadout Bay](#a-new-loadout-bay)).

## Commands

### 1: HELLO

Request payload, 4 bytes: the PC's protocol version (currently 8).

Reply payload, 40 bytes:

| Offset | Size | Field |
|---|---|---|
| 0 | 4 | Loadout Bay's protocol version |
| 4 | 4 | flags: bit 0 is set when a usable hard disk was found |
| 8 | 16 | Loadout Bay's version, major.minor.patch, such as `0.9.0` |
| 24 | 16 | the run tag this copy was started with by `ELF_RUN`, NUL-padded; all zeros when a launcher started it |

When the protocol versions differ, the status is `-EPROTONOSUPPORT` and the payload is still sent, so the PC can name the Loadout Bay version it found.

### 2: FREE_SPACE

No request payload.

Reply payload, 16 bytes:

| Offset | Size | Field |
|---|---|---|
| 0 | 8 | total sectors on the hard disk, 512 bytes each (`HDIOC_TOTALSECTOR`) |
| 8 | 8 | free sectors the hard disk driver can still hand out as new partitions (`HDIOC_FREESECTOR`). APA partition sizes are powers of two, so this can be less than the unused space. |

On a disk where new partitions must end before a limit (CONSOLE_INFO's `apa_limit`: an APA-Jail disk's APA area, or 128 GiB on a disk Sony's 28-bit software reads; see INSTALL_BEGIN), both count only that part: the total is at most the limit, and the free sectors at most the room between the partition list's end and the limit, as only that room takes a new game. Since 0.12.0-dev.62; before, both counted the whole disk. Loadout Bay's screen shows the same free room, labelled FIRST 128 GB FREE or PS2 PART FREE on such a disk (since 0.12.0-dev.65).

Without a usable hard disk the status is `-ENODEV` and there is no payload.

### 3: LIST_GAMES

Request payload, 4 bytes: the number of the first game to send, starting at 0.

Reply payload: 8 bytes, then up to 64 game entries:

| Offset | Size | Field |
|---|---|---|
| 0 | 4 | total number of games on the disk |
| 4 | 4 | number of entries in this reply |
| 8 | 1064 each | game entries |

A game is an APA partition of type `0x1337` (HDLoader) that is not a sub-partition, in the disk's partition order. The PC asks again from the next number until it has them all. A total that changes between replies means the disk changed while it was read.

Without a usable hard disk the status is `-ENODEV` and there is no payload.

### 4: READ_ENTRY

Request payload: the partition name, 1 to 32 bytes, without `hdd0:` and without a trailing NUL. A comma is refused, because it would start a partition password.

Reply payload: one game entry. The status is `-ENOENT` when no game partition has that name.

### 5: INSTALL_BEGIN

Request payload, 252 bytes:

| Offset | Size | Field |
|---|---|---|
| 0 | 16 | disc ID, such as `SLUS-20043`: 1 to 10 letters, digits, `-` or `_`, NUL-padded |
| 16 | 60 | startup file name, such as `SLUS_200.43`, NUL-padded, at most 59 bytes |
| 76 | 160 | title, UTF-8, NUL-padded |
| 236 | 4 | layer 0 sectors (2048 bytes each) |
| 240 | 4 | layer 1 sectors, 0 except on a DVD9: the sectors after layer 0. Layer 1's own volume starts 16 sectors before layer 0 ends, so this is its volume size − 16. |
| 244 | 1 | disc type, as the header stores it: `0x12` CD, `0x14` DVD |
| 245 | 1 | compatibility flags (`ops2l_compat_flags`) |
| 246 | 1 | transfer type, `0x40` for UDMA |
| 247 | 1 | transfer mode, 4 by default |
| 248 | 4 | flags: bit 0 asks for the check (see `INSTALL_END`) |

Loadout Bay names the game the way HDLGameInstaller does: `PP.<disc ID>.HDL.<title>`, keeping the first 14 characters of the title and turning each one that is not a letter, a digit or `_` into `_`. A character outside ASCII becomes one `_`. Loadout Bay first removes every incomplete install of the same disc ID (see `REMOVE_INCOMPLETE`), such as one cut off when the PS2 lost power, so the new install replaces it. The status is `-EEXIST` when a partition still has that name, or when a whole game with the same disc ID is on the disk.

Loadout Bay then creates the partitions:

- APA partition sizes run from 128 MB to 4 GB, and the largest the disk allows is `HDIOC_MAXSECTOR`.
- The main partition keeps its first 4 MB for headers, and each sub-partition its first 2048 bytes.
- Each part takes the smallest size that holds what is left of the game, or the largest the disk allows. It takes one size smaller when that would leave a whole 128 MB unused.
- When the disk has no room for a size, the part tries one size smaller. A partition list that doesn't end on a 128 MB boundary, as tools that make 8 MB partitions can leave it, has no room at its end, only in its gaps.

On an APA-Jail disk, as PSBBN Definitive sets one up, the APA partitions keep to the first part of the disk and other partitions follow it. Sector 0 then carries `APAJ` at byte `0xE0` (PSBBN writes `APAJ-A2` and a NUL) and a PC partition table whose first entry, of type `0x17`, is the APA area. The APA driver doesn't know where that area ends, so Loadout Bay reads sector 0 (read only) and refuses a game that would end past it with `-EFBIG`: first with each of the game's parts placed at the end of the partition list, before any is made, as the driver places a part when no empty partition is big enough; then with the parts as the driver made them, removing them again if one ends past the area. A mark without a usable first entry also gives `-EFBIG`, as no place is known to be safe.

The same checks keep a game within the first 128 GiB (sector 268,435,456) on a disk that Sony's own 28-bit software reads, as its driver can't reach further and Sony's HDD-OSD (the HDD Browser) and the original PSBBN hang once the partition list goes past it. Loadout Bay counts a disk as one when its `__system` partition holds PSBBN's `p2lboot/osdboot.elf`, or HDD-OSD's `osd/hosdsys.elf`, `osd100/hosdsys.elf` or `osd100/OSDSYS_A.XLF`, unless every such HDD-OSD file is a copy known to use a 48-bit driver (by its SHA-256: the one HOSDMenu's README names from the Sony Utility Disc Compilation 4), or the disk is APA-Jail with HOSDMenu's `osdmenu/hosdmenu.elf` and without PSBBN's file (HOSDMenu gives HDD-OSD a 48-bit driver). A `__system` that can't be read counts as one too. A limit at or past the disk's end is none, as nothing can end past it: Sony's 40 GB disk, as any disk of 128 GiB or less, is whole for its driver (since 0.12.0-dev.68; dev.62 to dev.67 told the 128 GiB line on it too). Everything is read only, once a run of Loadout Bay; the limit is CONSOLE_INFO's `apa_limit`. Since 0.12.0-dev.62.

Loadout Bay clears the place where the header goes, so a header left behind by a removed game is never read as this one's. It does not write the header yet.

Reply payload, 44 bytes:

| Offset | Size | Field |
|---|---|---|
| 0 | 40 | partition name, NUL-padded |
| 40 | 4 | number of parts: the main partition and its sub-partitions |

Other statuses:

- `-EBUSY`: an install is already open on this connection.
- `-ENOSPC`: the partitions do not fit, or the game would need more than 64 sub-partitions (the disk's free space is in too many small pieces).
- `-EFBIG`: the game would end past the APA area of an APA-Jail disk, or past the first 128 GiB of a disk Sony's software reads.
- `-EINVAL`: the request cannot be a game.
- `-ENODEV`: there is no usable hard disk.

When creation fails part-way, the new partitions are removed again.

### The data connection

After a successful `INSTALL_BEGIN`, the PC connects to TCP port 45061 and sends the game's sectors in order: (layer 0 + layer 1) × 2048 bytes, raw, with no framing.

- Loadout Bay accepts one data connection per install. A connection that was already waiting before `INSTALL_BEGIN` is refused.
- Each 256 KiB is written as it arrives, through the speed test's 16 MB ring, filling the parts in order.
- With the check flag, the game's last byte is followed by its checksums: one CRC-32C (Castagnoli, as the PC's CRC32 instruction computes it) per MiB of the game, the last one over what is left, 4 bytes each, little-endian. The check covers games up to 16 GiB; a larger one, which no PS2 disc is, is refused with `-EINVAL`.
- Loadout Bay closes the data connection after the last byte (or the last checksum), or when a disk write fails.

### 6: INSTALL_STATUS

No request payload.

Reply payload, 24 bytes:

| Offset | Size | Field |
|---|---|---|
| 0 | 8 | the game's size in bytes |
| 8 | 8 | bytes received on the data connection |
| 16 | 8 | bytes written to the disk |

The status is 0, or the first disk write error. The payload is sent with an error too, so the PC can say how far the copy got. Without an open install the status is `-ENOENT` and there is no payload.

### 7: INSTALL_END

No request payload. A reply payload only when the install failed, 8 bytes:

| Offset | Size | Field |
|---|---|---|
| 0 | 4 | with `-EILSEQ`, the first MiB of the game that differs; otherwise 0 |
| 4 | 4 | 1 when the game's partitions were removed, 0 when removing them failed |

The PC sends `INSTALL_END` after its last byte, or after it stops sending. Loadout Bay then:

1. receives what is still on its way;
2. waits until everything received is on the disk;
3. with the check flag, reads the whole game back from the disk, part by part as it was written, and compares the CRC-32C of each MiB with the one the PC sent, stopping at the first that differs;
4. only when every byte of the game is on the disk, and the check found no difference, writes the game's header and closes the install.

The check exists because data can be spoiled between Loadout Bay's memory and the disk, after the network's own checks have passed. PCSX2's emulated network adapter and hard disk do this now and then: a received network frame lands in the data being written. The check reads the game back at the disk's speed, so `INSTALL_END` can take minutes; the PC waits up to one second per MiB, plus 30 seconds.

The status is 0 when the game is installed. Otherwise no header is written, and Loadout Bay removes the game's partitions, as a game without its header is of no use. The status is then `-EPIPE` when the data or its checksums stopped before the end, `-EILSEQ` when the check found a difference, or else the first disk error. Without an open install the status is `-ENOENT`, and the payload's second field is 0.

When the control connection closes with an install open, as when Loadout is closed or the PC loses the network, the install ends the same way: without a header, and its partitions removed.

Only a PS2 that loses power, or a removal that fails, leaves an incomplete install on the disk, which `LIST_GAMES` lists with a zero header. The next `INSTALL_BEGIN` of that disc replaces it, and `REMOVE_INCOMPLETE` removes it.

The header comes last on purpose; this is the one difference from HDLGameInstaller, which writes the header before the data. With the header last, a copy that stops early can never be listed as a whole game.

### 8: REMOVE_INCOMPLETE

Request payload: the partition name, 1 to 32 bytes, without `hdd0:` and without a trailing NUL. No reply payload.

Removes an incomplete install: the main partition and its sub-partitions. Loadout Bay reads the partition's header again, so a list read earlier cannot remove a game that has been installed since. It removes the partition only when all of these hold:

- it is a game partition (type `0x1337`, not a sub-partition);
- its name has the form `PP.<disc ID>.<rest>`, with a disc ID as `INSTALL_BEGIN` accepts it: `PP.<disc ID>.HDL.<title>` as Loadout Bay and HDLGameInstaller name games, or another tool's form, such as `PP.<disc ID>..<title>`;
- its header was read without error, and all 1024 bytes of it are zeros, the way an install that stopped early leaves it.

Statuses:

- `-ENOENT`: no game partition has that name.
- `-EPERM`: the name is not in that form, or the partition holds a header. Nothing is removed.
- `-EBUSY`: the game is being installed right now.
- `-EIO`: the header could not be read. Nothing is removed.

### 9: READ_SECTORS

Reads part of a game partition back, to find out what the disk holds. Loadout does not use it; the speed test tool's `read-sectors` command does.

Request payload, 52 bytes:

| Offset | Size | Field |
|---|---|---|
| 0 | 40 | partition name, NUL-padded, without `hdd0:` |
| 40 | 4 | part: 0 for the main partition, then 1 for the first sub-partition, and so on |
| 44 | 4 | first sector (512 bytes) in that part, counted from the part's start, as the hard disk driver's `HIOCTRANSFER` counts it |
| 48 | 4 | number of sectors, 1 to 128 |

Reply payload: the sectors, 512 bytes each. They are read through the same path the check reads a game back.

The hard disk driver does not read a part's reserved area: sectors below 0x2000 in the main partition, or below 2 in a sub-partition, are refused with `-EINVAL`. So the game's header cannot be read this way; `READ_ENTRY` returns it.

### 10: CHECKSUM_SECTORS

Takes the CRC-32C of part of a game partition, so a large range can be compared with the PC's copy without sending it. The speed test tool's `checksum-sectors` command uses it.

Request payload, 56 bytes: the 52 bytes of `READ_SECTORS`, with no limit on the number of sectors, then:

| Offset | Size | Field |
|---|---|---|
| 52 | 4 | sectors per read, 1 to 512 |

Reply payload, 4 bytes: the CRC-32C of the sectors, computed the way the check computes it.

For both commands, a name is found the way `READ_ENTRY` finds it, and a header that cannot be read does not stop the read. Statuses:

- `-ENOENT`: no game partition has that name.
- `-EBUSY`: an install is open.
- `-EINVAL`: the request has the wrong size, a count is out of range, or the sectors start in the reserved area.
- `-ENODEV`: there is no usable hard disk.
- Any other negative status is the hard disk driver's error.

### 11: DELETE_GAME

Request payload: the partition name, 1 to 32 bytes, without `hdd0:` and without a trailing NUL. No reply payload.

Deletes a whole game: the main partition and its sub-partitions. Loadout Bay reads the partition's header again and deletes it only when all of these hold:

- it is a game partition (type `0x1337`, not a sub-partition);
- its name has the form `PP.<disc ID>.<rest>`, with a disc ID as `INSTALL_BEGIN` accepts it: `PP.<disc ID>.HDL.<title>` as Loadout Bay and HDLGameInstaller name games, or another tool's form, such as `PP.<disc ID>..<title>`;
- its header has the HDLoader magic `0xDEADFEED`.

The game's files in `+OPL`, such as its artwork and its CFG file, stay. An incomplete install goes through `REMOVE_INCOMPLETE` instead.

Statuses:

- `-ENOENT`: no game partition has that name.
- `-EPERM`: the name is not in that form, or the header is not a game's. Nothing is removed.
- `-EBUSY`: an install is open.
- `-EIO` or another driver error: the header could not be read, or the removal failed.

### 12: UPDATE_GAME

Rewrites the fields of a game's header that Loadout lets the user edit.

Request payload, 204 bytes:

| Offset | Size | Field |
|---|---|---|
| 0 | 40 | partition name, NUL-padded, without `hdd0:` |
| 40 | 160 | title, UTF-8, 1 to 159 bytes, NUL-padded |
| 200 | 1 | compatibility flags (`ops2l_compat_flags`) |
| 201 | 1 | transfer type |
| 202 | 1 | transfer mode |
| 203 | 1 | disc type: `0x12` CD, `0x13` CDDA, `0x14` DVD, or the one the header already has |

Reply payload: the game's entry, read back from the disk after the write.

Current Open PS2 Loader takes a game's title and disc type from this header, but its compatibility modes and transfer mode from the game's CFG file in `+OPL` (`$Compatibility` and `$DMA`). Only HDLGameInstaller and older loaders read those two header fields, so Loadout sends them back as the header holds them.

Loadout Bay accepts a partition the way `DELETE_GAME` does. It reads the header, changes those fields, and writes the 1024 bytes back in one write. Every other byte stays, including the HDL compatibility flags at offset 168, which HDLGameInstaller's update sets to 0. The partition name keeps the old title, as with HDLGameInstaller.

Statuses:

- `-ENOENT`, `-EPERM`, `-EBUSY`: as for `DELETE_GAME`. Nothing is written.
- `-EINVAL`: the request has the wrong size, the name does not end in a NUL, the title is empty or fills its field, or the disc type is not allowed.
- `-EIO`: the header read back after the write differs from the one written.

### OPL's files

Commands 13 to 17 and 22 read and write files in four folders of the partition Open PS2 Loader keeps its own files in, and 23 measures its free space: `ART` (artwork, `<startup>_COV.png` and so on), `CFG` (game settings, `<startup>.cfg`), `VMC` (virtual memory cards, `<name>.bin`), and `APPS/Loadout-Bay` (Loadout Bay itself as an OPL app: `loadout-bay.elf`, the `title.cfg` that lists it in OPL's Apps menu, and an optional `loadout-bay.cfg`). Loadout Bay finds that partition the way OPL does: `hdd0:__common` holds `OPL/conf_hdd.cfg`, whose `hdd_partition` names it, and without that file it is `+OPL`. A partition whose name starts with `+` holds the folders at its root; any other holds them in an `OPL` folder. Loadout Bay never creates the partition, which OPL makes the first time it lists games from the hard disk. It creates a folder when a file is first written there.

The partition is mounted for the first file command and unmounted when the connection ends. While an install is open, every file command gets `-EBUSY`.

Every file request but `FILE_LIST` starts with these 72 bytes:

| Offset | Size | Field |
|---|---|---|
| 0 | 4 | folder: 0 `ART`, 1 `CFG`, 2 `VMC`, 3 `APPS/Loadout-Bay` |
| 4 | 68 | file name, NUL-padded: 1 to 64 letters, digits, `_`, `.` or `-`, not `.` or `..`; in `VMC`, ending in `.bin` |

A memory card may hold saves, so Loadout Bay never replaces one: a `FILE_WRITE` at offset 0 or a `FILE_COMMIT` for a card that is already in `VMC` gets `-EEXIST`, and the commit deletes its `.part` file. Replacing a card takes a `FILE_DELETE` first.

Common statuses:

- `-EINVAL`: an unknown folder, or the request has the wrong size.
- `-EPERM`: the file name breaks the rules above.
- `-EEXIST`: the memory card is already there.
- `-ENOENT`: no OPL partition, or no such file.
- `-EBUSY`: an install is open.
- `-ENODEV`: there is no usable hard disk.

### 13: FILE_LIST

Request payload, 8 bytes: the folder, and the number of the first file to send, starting at 0.

Reply payload: the total number of files (4 bytes), the number in this reply (4 bytes), then up to 512 entries of 72 bytes: the name field as above, then the size in bytes (4 bytes). Only regular files with names that keep the rules are listed. A folder that does not exist yet has no files.

### 14: FILE_READ

Request payload, 80 bytes: the 72 bytes above, the offset to read from (4 bytes), and the number of bytes wanted (4 bytes, at most 65536).

Reply payload: the bytes read. Fewer than asked means the file ends there, or that the read failed partway, as `PATH_READ` says. Loadout asks for 64 KiB at a time, for `PATH_READ` too. Before 0.12.0-dev.196 it asked for 16 KiB, as in PCSX2 a reply of three full frames or more could wait for lwIP's retransmission, and every one of 16 KiB or more did: PCSX2's network adapter never raises TXDNV after a send, which ps2sdk's driver waited for to send the frame its 4 KiB transmit FIFO had no room for. Loadout Bay's own copy of the driver sends it once the PC acknowledges the frames before it (`ps2/third_party/ps2sdk-smap`).

### 15: FILE_WRITE

Request payload: the 72 bytes above, the offset (4 bytes), then 1 to 65536 bytes of the file. No reply payload.

The bytes go into `<name>.part`, never into the file itself. The offset must be the `.part` file's size so far, so a missing chunk is noticed; offset 0 starts the `.part` file again. Another offset gets `-EINVAL`.

### 16: FILE_COMMIT

Request payload, 76 bytes: the 72 bytes above and the file's size (4 bytes). No reply payload.

When `<name>.part` holds exactly that many bytes, Loadout Bay deletes the file, if there is one, and renames `<name>.part` to it, then flushes the partition. Until the commit the old file stays whole, so a transfer that stops early leaves only a `.part` file, which the next transfer of that name starts again. Another size gets `-EPIPE`, and nothing changes.

### 17: FILE_DELETE

Request payload, 72 bytes: the fields above. No reply payload. Deletes the file and flushes the partition.

### 22: FILE_RUNS

Request payload, 72 bytes: the fields above. Reply payload, 4 bytes: the number of block runs the file's PFS inode lists, its own block included (`number_data`, which ps2sdk's PFS driver gives in the stat's `private_3`). OPL reads the same count from the inode and refuses a VMC on the hard disk as fragmented when it is 11 or more, so Loadout checks a new card with it.

### 23: FILE_SPACE

No request payload. Reply payload, 8 bytes: the free bytes in OPL's partition, the free zones times the zone size (`PDIOC_ZONEFREE` and `PDIOC_ZONESZ` of ps2sdk's PFS driver). New memory cards go there, and the partition is often far smaller than the hard disk, so Loadout checks that the cards it is about to make fit. The statuses are the file commands' common ones.

### A new Loadout Bay

Loadout sends a new Loadout Bay ELF to the running copy, which starts it from memory. The new copy then gets the same ELF again and saves it over the file it was started from. `ELF_BEGIN`, `ELF_DATA`, and `ELF_RUN` keep the form below in every protocol version from 5 on and are taken after any `HELLO`, even one whose versions differ, so a newer Loadout can always send a newer Loadout Bay. `ELF_SAVE` needs a matching `HELLO`, like the other commands.

### 18: ELF_BEGIN

Request payload, 4 bytes: the ELF's size, 1 byte to 8 MiB. No reply payload. Makes room for the ELF in memory and drops one received before. A size out of range gets `-EINVAL`; no room gets `-ENOMEM`.

### 19: ELF_DATA

Request payload: the offset (4 bytes), then 1 to 65536 bytes of the ELF. No reply payload. The offset must be the number of bytes received so far; another offset, or more bytes than the size left, gets `-EINVAL`. Without `ELF_BEGIN` the status is `-ENOENT`.

### 20: ELF_RUN

Request payload, 16 bytes: the run tag, 1 to 16 letters, digits, or dashes, NUL-padded. No reply payload.

When the whole ELF is there and ps2sdk's loader can place it (`elf_loader_is_elf_valid_for_loading`), the status is 0. After the reply, Loadout Bay closes the connection, waits a second, resets the IOP, and starts the ELF from memory with ps2sdk's `elf-loader2`. Its `argv[0]` is the running copy's own, so it reads `loadout-bay.cfg` from the same place, and its `argv[1]` is `--run-tag=<tag>`, which its `HELLO` then names. A partial ELF or a bad tag gets `-EINVAL`; a file the loader cannot place gets `-ENOEXEC`, and the running copy carries on.

### 21: ELF_SAVE

No request or reply payload. Writes the ELF received over the file in this copy's `argv[0]`, which must be on a USB drive (`mass`) or on the hard disk; otherwise the status is `-EPERM`. OPL starts an app on the hard disk with an `argv[0]` such as `hdd0:+OPL:pfs0:APPS/Loadout-Bay/loadout-bay.elf`: the partition, then the path on it. wLaunchELF's ELFs on the hard disk start through ps2sdk's loader, which puts the partition and the path together with no colon between: `hdd0:__commonpfs0:/loadout-bay.elf`, where `pfs` and its digits end the partition's name. Loadout Bay mounts that partition to save there, and to read `loadout-bay.cfg` beside the ELF when it starts. The ELF goes to `<file>.part` first and is read back and compared (`-EIO` when it differs). Then the old file becomes `<file>.bak`, replacing an older `.bak`, and `<file>.part` takes the file's name. If that last rename fails, the old file gets its name back. A partial ELF gets `-EINVAL`, one the loader cannot place `-ENOEXEC`.

Since 0.12.0 the file must also be Loadout Bay's own, and the guard (see [Paths and the guard](#paths-and-the-guard)) must not call it Never; otherwise the status is `-EPERM` and nothing is written:

- Its name is `loadout-bay.elf`, in any case, or it is directly in Loadout Bay's folder in OPL's partition (`APPS/Loadout-Bay`, or `OPL/APPS/Loadout-Bay` in a partition whose name doesn't start with `+`). On a USB drive, `argv[0]` must start with `mass:` or `mass0:`, and is judged as the `mass0:/…` path.
- The guard's boot rules don't call it Never: it is not in a place a PS2 starts from, and no launcher's settings load it as a driver. Confirm needs no yes here: a launcher may start Loadout Bay's own file (as its own launcher entry does), and every ELF is Confirm when Loadout Bay couldn't read a launcher's settings file, but the new copy has already started and the old file stays as its `.bak`. The rule that keeps the PATH commands out of Loadout Bay's own folder, and the one that keeps them in OPL's partition, don't apply here.

The console's setup is found for this as for a PATH command, so `ELF_SAVE` gets `-EBUSY` while an install is open.

### Paths and the guard

Commands 27 to 36 and 39, new in 0.12.0 without a new protocol version, read and change files on the console by path (36, `PATH_TREE`, since 0.12.0-dev.132; 39, `PATH_SETINFO`, since 0.12.0-dev.136). An older Loadout Bay answers them `-ENOSYS`, which tells Loadout it needs a newer one. The never-brick guard lives in Loadout Bay, so no client, old, broken or hand-made, can get past it.

**Paths** are text: `hdd0:<partition>/<path>`, such as `hdd0:+OPL/APPS/wLaunchELF/BOOT.ELF`, `mc0:/<path>` and `mc1:/<path>` on the memory cards in slots 1 and 2, and `mass0:/<path>` on the USB stick. The device may be in any case. Each segment between the `/` is 1 to 64 letters, digits, spaces, `_`, `.`, `-`, `+`, `(` or `)`, never `.` or `..`, and never ends in `.` or a space: a USB stick's FAT drops those, so `mass0:/RESCUE.ELF.` would make `RESCUE.ELF` (a name on a memory card may end so, below). Empty segments (`//`, a trailing `/`) are dropped; the whole path is at most 255 bytes. `hdd0:<partition>` alone is the partition's root, and `mc0:/` or `mass0:/` the device's. Anything else gets `-EINVAL`. The guard matches names in any case, but PFS and memory cards tell cases apart, so a path that matches a launcher's settings file, a file a launcher starts, or OPL's partition in another case is used in that one's own spelling.

**Every name usable** (since 0.12.0-dev.130; an older Loadout Bay answers a path with a `%` `-EINVAL`). A segment may also carry any byte of a name already on the console as `%XX`, two hex digits in either case. Loadout sends every byte outside letters, digits, space and `_ . - + ( )` that way, `%` itself included, with upper-case hex, so `BASLUS-21005KINGDOM#2` is `BASLUS-21005KINGDOM%232`. No path inside the rules above holds a `%`, so each means what it meant.

- **Existing names.** In `PATH_LIST`, `PATH_CLASS`, `PATH_READ`, `PATH_DELETE`, `PATH_TREE`, `PATH_SETINFO`, `PATH_RENAME`'s old path, and the folders above the last segment of `PATH_WRITE`, `PATH_COMMIT`, `PATH_MKDIR` and `PATH_RENAME`'s new path, a segment decodes to 1 to 255 bytes (a partition's to at most 32 and without a `,`, which the disk's driver reads as the start of a password, naming another partition; a name on a memory card still has at most 31, `-ENAMETOOLONG`), with no NUL (`%00`) and no `/` (`%2F`), never `.` or `..`, and never ending in `.` or a space. Only on a memory card may it end in a `.` or a space, escaped or not, such as `mc0:/BASLUS-20062GTA30000/1 %27THE EXCHANGE%27...`, as GTA III's saves do: the card's driver keeps a name's bytes, where a USB stick's FAT drops its end (since 0.12.0-dev.142; before, `-EINVAL`). There too a name of nothing but dots and spaces, such as `...`, `. ` or `.. ` (escaped or not), gets `-EINVAL`, as it would be `.` or `..`, or no name, if the card's driver dropped what a name ends in (since 0.12.0-dev.146; dev.142 to dev.145 refused only `.` and `..`). On a memory card or the USB stick it also holds none of `? * " < > | \` and no byte below 0x20, which their drivers read as patterns or refuse. A `:` (`%3A`) is refused on the USB stick, whose FAT can't hold it, but taken inside a name on a memory card, such as `mc0:/BESLES-54135GTA30001/1%3A The Sicilian Gambit`: the card's driver keeps it, as games make such files, and the device's own `:` comes before the first `/` (since 0.12.0-dev.234; before, `-EINVAL`). Unescaped, a `:` is no part of a name on any device. The whole path, escaped, is at most 255 bytes. Anything else, and a `%` without two hex digits after it, gets `-EINVAL`.
- **Names Loadout Bay makes** keep the rules above: the last segment of `PATH_WRITE`, `PATH_COMMIT`, `PATH_MKDIR` and `PATH_RENAME`'s new path holds no `%` and has at most 64 bytes (`-EINVAL`), so Loadout Bay never makes a name a driver would change. On a memory card, whose driver keeps a name's bytes as they are, the last segment of `PATH_MKDIR` and of `PATH_WRITE` and `PATH_COMMIT` with the new card file flag may also carry `%XX`, as real saves have such names (since 0.12.0-dev.137; before, `-EINVAL`): the name decodes to 1 to 31 bytes (`-ENAMETOOLONG` past that) with none of `? * " < > | \` and no byte below 0x20 (a `:` is taken since 0.12.0-dev.234), never of nothing but dots and spaces (`-EINVAL`: `.` and `..` always, any other since 0.12.0-dev.146); it may end in `.` or a space (since 0.12.0-dev.142). The guard judges such a name as it judges an existing one outside the segment rules, in each of its forms (below), so a protected name with dots or spaces after it is judged as the protected one; another odd name is judged as its bytes, so a launcher's own odd file (FunTuna's `BOOT/POWEROFF,ELF`) is the launcher's. `PATH_WRITE` and `PATH_COMMIT` without the flag, `PATH_RENAME`'s new path, and every other device keep the rules above.
- **The exact entry.** Before `PATH_READ`, `PATH_DELETE`, `PATH_RENAME` or `PATH_TREE` goes through a path whose last segment is escaped, Loadout Bay finds the entry in its folder's listing whose name is exactly those bytes, and answers `-ENOENT` without one, so a driver that finds a name in any case or folds characters (the stick's FAT) can't take the command to another entry. On the USB stick, every command that goes to the stick so finds every escaped segment of its path, the folders above the last one too (since 0.12.0-dev.142): its driver also finds a long name by its FAT short name, so `mass0:/APPS/WLAUNC%7E1/BOOT.ELF` would reach `wLaunchELF/BOOT.ELF`, a launcher's program, under a name the guard doesn't know. A name the listing itself shows as a short one, as the stick's driver does where its code page can't hold the long one, is found by those bytes. `PATH_CLASS` goes to no device, and judges the path as it is written.
- **The spelling.** A path with an escape keeps its bytes, as Loadout read them in their folders, but OPL's partition always takes its own name (since 0.12.0-dev.131). The guard matches a launcher's settings file (Confirm even in a folder that is Never) and a file a launcher starts in any case, while a memory card tells cases apart. A command that changes something (`PATH_CLASS`, `PATH_WRITE`, `PATH_COMMIT`, `PATH_MKDIR`, `PATH_DELETE`, `PATH_RENAME`, `PATH_SETINFO`) through an escaped path that matches one of those files only in another case therefore gets `-EINVAL`: on an icon-exploit card, whose `BOOT` folder is Never, `mc0:/BOO%54/funtuna.cnf` would otherwise be judged as FunTuna's `BOOT/FUNTUNA.CNF` and make another file beside it. `PATH_LIST`, `PATH_READ` and `PATH_TREE` read such a path's own bytes. A path without an escape takes the matched file's spelling, as before.

**Memory cards and the USB stick** are read and changed since 0.12.0-dev.37, as the hard disk is, through the drivers Loadout Bay already loads (the BIOS's own memory card driver, and the USB stick's FAT driver); an older Loadout Bay answers `-ENOTSUP` for them. A command on a memory card finds the card first: with no card in the slot, an unformatted one or one that isn't a PS2 memory card, it gets `-ENODEV`, and so does a command on the USB stick when none is plugged in. The card's driver may tell an unformatted card only at its first look after the card is put in, so Loadout Bay keeps that for each slot while it runs (since 0.12.0-dev.134; before, a later look took such a card as formatted), and a command that meets one through the driver's own "not formatted" gets `-ENODEV` too (since 0.12.0-dev.135; before, `-ENOENT`). A name on a memory card has at most 31 bytes (`-ENAMETOOLONG`): the card keeps 32 and cuts a longer one short.

**The setup.** At the first PATH command or `CONSOLE_INFO` of a connection, Loadout Bay finds how the console starts, reading only: ROMVER, whether the disk is APA-Jail, the launchers' files in `__system` and `__sysconf` (mounted read-only), on both memory cards and on the USB stick, the settings files among them and what those start and load, and OPL's partition (found as for the file commands). On a memory card a launcher's folder or file is also found under its name with dots or spaces after it, such as `SYS-CONF ` or `BAEXEC-SYSTEM.`, and taken as under the plain name, as the guard judges a card's names in that form too (since 0.12.0-dev.146). It keeps the setup until the connection ends, so a memory card or USB stick changed meanwhile is seen at the next connection (after a `CARD_FORMAT`, at the next command). While an install is open and the setup isn't known yet, the commands get `-EBUSY`.

**A memory card swapped meanwhile** (since 0.12.0-dev.134). Loadout Bay looks at both slots (libmc's `mcGetInfo` through the BIOS's `MCSERV`) when it finds the setup, before it reads the cards and again once the setup is found (since 0.12.0-dev.142), and at each command on a card and at `CARD_INFO`. The card's driver tells that another card was put in once, to whichever look or file operation comes first after it, so Loadout Bay takes it from all of them (since 0.12.0-dev.135): a look that finds a formatted card put in, an unformatted card where a formatted card or none was, or a card where there was none; any read or change on the card, the setup's own reads included, that answers the driver's "another card" (its -1); a read of the setup's inside a card that says no card is there (the driver's -10 to -14), or an open there that says a folder or file the card's listing just showed isn't there (its -4; both since 0.12.0-dev.142); a look that fails as the setup is found, which leaves the slot's card unknown (since 0.12.0-dev.142); and a `CARD_FORMAT` listing that shows the card isn't the unformatted one the slot held. A look that answers "unformatted" again where the slot held an unformatted card is no swap, as the driver may answer so at every look of such a card (two unformatted cards hold nothing to tell apart), and any other look that fails says nothing. Any other answer to the setup's reads of a card gives no sign either: a damaged card's, such as a page that can't be read (-21), the repair of a cut write (-42 to -48) or a bad folder cluster (-70, -71), and "nothing there" from a folder's or a file's read rather than its open, come from the same card, whose read fails as before and leaves the setup unparsed (since 0.12.0-dev.146; dev.142 to dev.145 took every answer from -10 down, and a read's -4, as the sign, so such a card refused every change). That slot then has the swap sign, which `CARD_INFO` shows, and from then until the connection ends every command that would change something on that card (`PATH_WRITE`, `PATH_COMMIT`, `PATH_MKDIR`, `PATH_DELETE`, `PATH_RENAME`, `PATH_SETINFO`, `CARD_FORMAT`) gets `-ESTALE`, as what Loadout read, and the setup, may be the other card's; the operation that met the driver's "another card" gets `-ESTALE` itself, and so does the command that changes something and whose finding of the setup set the sign (a connection's first, since 0.12.0-dev.142; before, it went on). It is checked again before a commit, a delete kept as `.bak` or a rename changes anything there, and a chunk or commit refused so deletes no `.part`, or new card file, either. Loadout reads the card again on a new connection. Reading is never refused, and a card taken out gets `-ENODEV`, as before. The connection's end leaves a `.part`, or a new card file, of this connection's on a swapped card, as the file of that name there is another card's; a new card file is left so whatever ends its transfer, also the start of another one on the other slot, as Loadout Bay looks at the file's own slot first (since 0.12.0-dev.142). What the sign can't see is a swap the driver never tells, such as one whose "another card" an operation of the driver's own took without answering it.

**Classes.** Every change is judged before anything touches the disk. Reading is never refused.

- **Never**, refused with `-EACCES` whatever the flags say: the disk's `__mbr`, `__system` and `__sysconf` (apart from the launcher settings files found there), `__net`, `__contents`, `__linux.*`, `__.POPS*` and game partitions (`PP.*`); Loadout Bay's own folder in OPL's partition (`APPS/Loadout-Bay` and `OPL/APPS/Loadout-Bay`), which only `ELF_SAVE` writes; every driver a launcher's settings load. On memory cards: the folders a PS2 starts from (`B?EXEC-SYSTEM`, `B?EXEC-DVDPLAYER`, `B?DATA-SYSTEM`, and the icon-exploit folders `OPENTUNA`, `FORTUNA`, `BXEXEC-OPENTUNA`, `BXEXEC-FUNTUNA`), FreeMcBoot's drivers and `.dat` files in `SYS-CONF`, OSDMenu's `SYS-CONF/osdsys.bin`, PS2BBL's drivers (`PS2BBL/*.IRX`), the `BOOT` folder of a card with an icon exploit or with ProtoPwn's `BIEXEC-SYSTEM/OSBROWS`, `BOOT/BOOT.ELF` on a card with a system-update folder (a `B?EXEC-SYSTEM`, from which DEV1 modchips and LoadBOOTer start that file), and a delete of its `BOOT` folder there, `APPS/ULE.ELF` and `APPS/OPNPS2LD.ELF` on a card with the original OpenTuna's `OPENTUNA` folder (its payload starts one of them), and, on a card that holds a FreeMcBoot multi-install (found by its `SYS-CONF/FMCBUINST.dat` or `uninstall.dat`), FreeMcBoot's own folders whole (every `B?EXEC-*`, `B?DATA-SYSTEM`, `SYS-CONF` with its launcher settings file, `BOOT` and `APPS`), the card's root itself and the files there, OPL's settings files in its `OPL` folder, and a delete of that folder; the saves on such a card change as on any card (since 0.12.0-dev.230; before, every change on it was Never). A place at that card's root is judged as a save's folder, which may be made, deleted or get its times set, but for `PATH_RENAME`, as a card renames only files: `PATH_WRITE`, `PATH_COMMIT` and `PATH_CLASS` judge a file there, and `PATH_DELETE`, `PATH_SETINFO` and `PATH_TREE` do once they find one, whatever the flags say; a copy-protected save's folder there is a folder (since 0.12.0-dev.230), which loses its protection and is deleted as on any card. On the USB stick: `RESCUE.ELF`, `PS2BBL/CONFIG.INI`, `FREEMCB.CNF` and `FUNTUNA.CNF`, unless one is a launcher settings file found there. On the hard disk also every partition but OPL's, apart from the launcher settings files found, with the reason "Loadout can't change this place yet."
- **Confirm**, refused with `-ECANCELED` unless the request carries the confirmed flag: the launcher settings files found, OPL's settings files (`conf_*.cfg`) where OPL keeps them, beside its folders in its partition, in `OPL` on a memory card and at the root of the USB stick (there since 0.12.0-dev.70: an older Loadout Bay takes them as Free), any file a launcher starts, every `.ELF` and `.IRX` file when a launcher settings file couldn't be read, deleting anything in OPL's partition outside an app's folder (`APPS/<name>`, or `OPL/APPS/<name>` in a partition whose name doesn't start with `+`), and every other change on a memory card, with the reason "Loadout asks before it changes a memory card."
- **Free**: everything else in OPL's partition and on the USB stick.

Deleting or renaming a folder takes the strictest class of everything in it, and renaming one also that of each place its contents would move to; a Never anywhere refuses the command before anything changes. A file a change makes beside another, its `<name>.part` or `<name>.bak`, takes the class a launcher's settings give that name too. A name outside the segment rules, as another tool may leave it, at a path's end (escaped) or inside a folder a change takes along, is judged in each of these forms, and the strictest class wins: as its bytes (a launcher's settings may name a file with a character a FAT long name may hold, as FunTuna's `POWEROFF,ELF`); with `_` for each byte a path can't have, a name over 64 bytes cut to its last 64; and on the USB stick also with each such character (a UTF-8 sequence, or a byte that isn't one) standing for any one character, as the stick's FAT folds case and characters in a long name, so `mass0:/r%C3%A9scue.elf` is judged as `RESCUE.ELF`; and on a memory card, when a name ends in `.` or a space, also without those at each name's end (since 0.12.0-dev.142), so `mc0:/BAEXEC-SYSTEM./x` is judged as `BAEXEC-SYSTEM/x`, though the card's driver takes it for another name. A path too long to judge is Confirm.

Both refusals have a 128-byte reply payload: a short reason in plain English, NUL-padded, such as "A launcher starts this file.", which Loadout shows in its warning. Loadout sets the confirmed flag only after the user said yes to that warning, or to finish a write the user said yes to: the next Connect sets the times of a save written whole before a cut came, on the card that write went to.

**Requests.** Every PATH request starts with these 260 bytes, then the command's own fields; a request of another size gets `-EINVAL`:

| Offset | Size | Field |
|---|---|---|
| 0 | 4 | flags: bit 0, confirmed, is the user's yes to a Confirm change; bit 1, new card file, is `PATH_WRITE`'s and `PATH_COMMIT`'s own (since 0.12.0-dev.136); bit 2, all names, is `PATH_LIST`'s own (since 0.12.0-dev.130). A bit the command doesn't take gets `-EINVAL`. |
| 4 | 256 | path, NUL-padded; a field without a NUL gets `-EINVAL` |

**Writing safely.** A write goes to `<name>.part`, never into the file itself; only a new file on a memory card written with the new card file flag (see `PATH_WRITE`) goes straight to its name, and is removed as a `.part` is when its write doesn't end in its commit. The commit checks its size, flushes the partition, keeps the old file as `<name>.bak` (one generation: an older `.bak` goes), renames `<name>.part` to the name, and flushes again. A failed or short write deletes the `.part`. A commit that fails deletes the `.part`, after a failure before anything changed, once the old file got its name back, and for a new file (with no old one) always, so a transfer that can't be committed takes no room. Only when an old file lost its name and even its way back failed, so the name is missing, does the `.part` (the new file) stay beside the `.bak` (the old one), so neither is lost (since 0.12.0-dev.133; before, the `.part` went there too). The connection's end leaves such a `.part`, and the next write of that name starts it again. Deleting a Confirm file keeps it as `<name>.bak` too. A partition stays mounted between commands, and the connection's end unmounts it with everything flushed, so a PS2 switched off between connections leaves a clean file system. The memory cards' driver writes a file's last bytes when it closes it, and the stick's FAT at each close and change of name, so they need no flush.

The `.part` that a connection's last `PATH_WRITE` started is that connection's until its commit: `PATH_DELETE` takes it without the confirmed flag, as the write that made it was judged with it, and Loadout Bay deletes it when the connection ends without the commit (a transfer cancelled or cut short), as it would only take room.

**Memory cards have no rename:** the BIOS's card driver is an older kind of driver, and the I/O manager answers a rename there with its own "not supported". So on a memory card Loadout Bay copies, and checks each copy's size before the original goes:

- A commit first checks that the card has room for the whole change: a copy of the larger of the old file and the new one, in clusters of 1 KiB, and one cluster more for its entry in its folder, with an older `.bak`'s room given back. Without it the commit gets `-ENOSPC`: the file, if there is one, and its `.bak` stay as they were, and the `.part` is deleted. Then the older `.bak` is deleted, the old file is copied to `<name>.bak` and deleted, `<name>.part` is copied to the name, and the `.part` is deleted. If that last copy fails, the `.bak` is copied back to the name and the `.part` is deleted; if the copy back fails too, both the `.part` and the `.bak` stay, as above. A new file whose copy fails leaves no name, and its `.part` is deleted.
- From the old file's delete until the new one's copy is whole, a PS2 switched off leaves the name missing or half-written, with `<name>.part` (the new file) and `<name>.bak` (the old one) whole. Restoring the `.bak` (writing it over the name) puts the old file back.
- A Confirm file deleted is copied to its `.bak`, and a file renamed is copied to its new name, each once the card has room for the copy (`-ENOSPC` otherwise, with nothing changed). A folder isn't renamed on a card (`-ENOTSUP`).

Common statuses: `-EINVAL`, `-ENOTSUP`, `-ENODEV` (no usable hard disk, no formatted PS2 memory card in the slot, or no USB stick), `-ESTALE` (a change to a memory card whose slot has the swap sign: another card put in while the setup was found or since, or a look at the slot that failed as it was found), `-EBUSY` (an install is open), `-ENOENT` (no such partition, file or folder), `-EACCES` and `-ECANCELED` with their reason, and the file system's own errors, such as `-ENOTDIR`. A file system error that would read as `-EACCES` or `-ECANCELED` comes as `-EIO`. The memory cards' driver and the stick's give their own codes, which Loadout Bay turns into these errnos: a card's -4 and the stick's FatFs -4 and -5 as `-ENOENT`, a full card as `-ENOSPC`, the stick's -8 as `-EEXIST`, no card, an unformatted card (a card's -2) or no stick as `-ENODEV`, and a card's "another card was put in" (its -1) as `-ESTALE`.

### 27: CONSOLE_INFO

No request payload. Reply payload: the setup, as `key=value` lines that end in LF, without a NUL, at most 64 KiB (32 KiB before 0.12.0-dev.62):

| Key | Value |
|---|---|
| `romver` | ROMVER's first 14 characters: version, region, type and date, such as `0220EC20060210`; empty when they can't be read |
| `hdd_boot` | whether the PS2 starts from the hard disk: `1`, `0`, or `unknown`, which this version always says |
| `opl_partition` | OPL's partition, as OPL finds it (`+OPL` until OPL makes it); empty without a usable hard disk, or when `conf_hdd.cfg` names one Loadout Bay won't use |
| `opl_free` | the free bytes in it |
| `apa_jail` | `1` on an APA-Jail disk, else `0` |
| `apa_limit` | where new partitions must end, in 512-byte sectors (INSTALL_BEGIN): the APA area's end on an APA-Jail disk, at most `268435456` (128 GiB) on a disk Sony's 28-bit software reads; `0` for anywhere, also when that end is at or past the disk's end (since 0.12.0-dev.68). Since 0.12.0-dev.62 |
| `apa_past_limit` | `1` when a partition, empty or not, already ends past `apa_limit` (Loadout 0.11 or another tool can have put it there; Loadout Bay moves nothing), else `0`. Since 0.12.0-dev.62 |
| `config_unparsed` | `1` when a launcher settings file couldn't be read, came shorter than its size (a read its device's driver failed; since 0.12.0-dev.239), or more were found than Loadout Bay keeps, so any `.ELF` or `.IRX` might start the PS2 and each needs a yes; else `0`. Also `1` when the `launch` lines don't fit in the reply and are left out (see below). Since 0.12.0-dev.37 |
| `bay` | the file Loadout Bay was started from (its `argv[0]`), such as `hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf` (OPL's Apps tab), `hdd0:__common/loadout-bay.elf` (wLaunchELF), `mass0:/loadout-bay.elf` or `mc0:/APPS/loadout-bay.elf`; empty when it was started from anywhere else (a disc, a PC) or its path has a name the wire form can't carry. A Loadout Bay that Loadout sent with `ELF_RUN` and that runs from memory tells the file of the copy that started it, as that is its `argv[0]`. Since 0.12.0-dev.43 |
| `console_id` | the console's ID, since 0.12.0-dev.136: the drive controller's i.LINK ID, which every PS2 has (libcdvd's `sceCdRI`), as 16 hex digits, else the network adapter's MAC as 12; an ID of only zeros or only `FF` bytes is passed over. Left out when neither can be read. Loadout keeps only its SHA-256, never the ID itself, and logs neither |
| `bay_started` | when Loadout Bay started, by the PS2's clock (libcdvd's `sceCdReadClock`): seconds since 2000-01-01 00:00 as the clock keeps it, in Japan's time, read once as it starts. Opaque, compared only with another: a different one means Loadout Bay was started again. Left out when the clock can't be read or says it stopped. Since 0.12.0-dev.136 |
| `launcher` | `<kind>\|<path>`, the kind and the path with a `\|` between, one line per launcher settings file found. The kinds: `fmcb` (FreeMcBoot's `FREEMCB.CNF`, Free HDBoot's `FREEHDB.CNF` on the disk, a memory card or the USB stick, OSDMenu's `OSDMENU.CNF`), `ps2bbl` (PS2BBL's `CONFIG.INI`, its 1.2.0's `PS2BBL/CONFIG.INI` on a memory card, and `PS2BBL.INI`), `osdmbr` (OSDMenu's `OSDMBR.CNF`, which names what the disk starts) and `funtuna` (FunTuna's `FUNTUNA.CNF`, FreeMcBoot 1.8's format, read by the same rules since 0.12.0-dev.62) |
| `launch` | a file a launcher starts, one line each: one named with `mc?:` is told for each card, and one on the USB stick as `mass0:/…` however the settings name it (`mass:`, `mass0:`, and OSDMenu's `usb:`, `usb0:`, `usb?:` and `mass?:`). A file in a place that is Never whatever else is found isn't told, as nothing changes it anyway: the disk's system and game partitions, a memory card's boot folders (such as `B?DATA-SYSTEM`, which FreeMcBoot's and Free HDBoot's own settings name, with the console's region letter for the `?`) and FreeMcBoot's, OSDMenu's and PS2BBL's files there, and the USB stick's start files |
| `launch_by` | `<settings path>\|<file path>`: a launcher settings file (as in `launcher`) and a file it starts (as in `launch`), one line for each settings file that names each file, so a file two settings files name has two lines, and one named with `mc?:` has a line for each card. Either every pair is told or, when they don't all fit in the reply, none is: then, as with a Loadout Bay before 0.12.0-dev.43, Loadout counts every launcher found for each file in `launch`. When the `launch` lines don't fit either, they are left out too and `config_unparsed` is `1` |
| `marker` | a file or folder that shows how the PS2 starts but holds no settings, one line each: the boot files of Free HDBoot, HDD-OSD, HOSDMenu, PSBBN and SoftDev2 on the disk; a memory card's system-update and icon-exploit folders and FreeMcBoot's multi-install records |

Paths are in the wire form above. The first nine keys, `romver` to `bay`, come once, in this order (`config_unparsed` since 0.12.0-dev.37, `bay` since 0.12.0-dev.43, `apa_limit` and `apa_past_limit` since 0.12.0-dev.62); then `console_id` and `bay_started`, each once when Loadout Bay knows it; the others follow in the table's order. Loadout ignores keys it doesn't know.

How the settings are read, since 0.12.0-dev.62: a path may also be OSDMenu's `hdd0:<partition>/<path>`, read as `hdd0:<partition>:pfs:/<path>` (PSBBN Definitive writes HOSDMenu's items so), and `hdd0:<partition>:PATINFO` names a partition's own header, no file; a file's or folder's name may hold any character a FAT long name may but `~` (a FAT short name's `~<n>` on the stick stands for another, long name), though Loadout Bay never writes such a name (FunTuna's own settings name `mc?:/BOOT/POWEROFF,ELF`); on a memory card it may also end in `.` or a space, as the card's driver keeps them, so a change to such a file is the launcher's (since 0.12.0-dev.146; before, such a path left the settings unparsed), though not a name of nothing but dots and spaces; an argument (`arg_OSDSYS_ITEM_<n>`, OSDMenu MBR's `boot_<button>_arg[<n>]`, `ARG_<button>_E<n>`) is read as any value is, as a loader may start the file it names, but OSDMenu MBR's argument on `pfs0:` is a file in `__system` when every `boot_<button>` it belongs to is `$PSBBN`, which runs from there (PSBBN Definitive passes PS2 Linux's kernel as `pfs0:/p2lboot/ps2-linux-ntsc`; since 0.12.0-dev.65), and otherwise names a partition Loadout Bay can't tell, so the settings are unparsed: `$HOSDSYS`'s too (since 0.12.0-dev.68; dev.65 to dev.67 read it as `__system` as well), until OSDMenu MBR's source shows where it mounts `pfs0:`. Loadout Bay keeps up to 512 `launch` files (64 before) and 64 drivers.

### 28: PATH_LIST

Request payload, 264 bytes: the 260 bytes above, then the number of the first entry to send (4 bytes), starting at 0. The path is a folder, a partition's root or a device's root; a file on a memory card gets `-ENOTDIR`. Flag bit 2, all names (since 0.12.0-dev.130), asks for every name the folder holds (below).

Reply payload: the total number of entries (4 bytes), the number in this reply (4 bytes), then up to 512 entries of 80 bytes, paged like `FILE_LIST`:

| Offset | Size | Field |
|---|---|---|
| 0 | 68 | name, NUL-padded |
| 68 | 4 | flags: bit 0 is set for a folder, on a memory card also a copy-protected one (since 0.12.0-dev.230; before, such a folder, mode `0x842F`, was listed as a file, as the I/O manager takes the BIOS's card driver's protect bit for a link's); bit 1, with all names, for a name outside the segment rules, which a path carries escaped (one that only ends in `.` or a space, on a memory card, as it is); on a memory card, the upper 16 bits are the entry's mode (since 0.12.0-dev.136, below) |
| 72 | 4 | size in bytes (`0xFFFFFFFF` from 4 GiB on) |
| 76 | 4 | when it was last changed, in seconds since 2000-01-01 00:00 UTC; 0 when not known. The PS2's clock keeps Japan's time, so Loadout Bay takes 9 hours off the time PFS and memory cards store. On the USB stick it is 0: FAT stores local time without its zone, the PS2's Japan time for a file the PS2 wrote and the PC's own for one a PC wrote. |

Names that can't be a path segment, `.` and `..` among them, are left out and not counted. With all names, every name of 1 to 67 bytes but `.` and `..` is sent as its bytes, NUL-padded, with bit 1 for one outside the segment rules; Loadout reads its bytes as UTF-8 when they are valid UTF-8, else as Latin-1, and keeps the escaped form to send back. A name no path may carry, such as one holding `<` or, on a memory card, one of nothing but dots and spaces, is listed all the same. A name of 68 bytes or more is still left out and not counted. Without the flag the reply is as before.

An entry's mode on a memory card is the card's own: 0x0001 read, 0x0002 write, 0x0004 execute, 0x0008 protected (from copying), 0x0010 a file, 0x0020 a folder, 0x2000 hidden, 0x8000 the entry is there, and the card driver's others (such as 0x0400, which a PS2 file has), so a save's folder is usually `0x8427` and its files `0x8417`. The I/O manager keeps only the kind and the read, write and execute bits of the BIOS's older card driver, so Loadout Bay reads the modes with libmc's `mcGetDir` through the BIOS's `MCSERV`, by name, after the folder's listing; an entry it doesn't give has 0, and so does every entry on the hard disk and the stick. A listing whose `mcGetDir` meets the card driver's "another card was put in" gets `-ESTALE`, as any read that meets it.

### 29: PATH_CLASS

Request payload, 260 bytes: the fields above; the flags are not used. Reply payload, 132 bytes: the class `PATH_WRITE` of the path would get (4 bytes: 0 Free, 1 Confirm, 2 Never), then its reason (128 bytes, NUL-padded, empty for Free). Any device's path is judged. Deleting or renaming may be stricter: `PATH_DELETE` and `PATH_RENAME` answer for themselves with `-EACCES` or `-ECANCELED` and the reason, so Loadout can ask then.

### 30: PATH_READ

Request payload, 268 bytes: the fields above, the offset to read from (4 bytes), and the number of bytes wanted (4 bytes, at most 65536). Reply payload: the bytes read. Fewer than asked means the file ends there, or that the device's driver failed the read partway, as on a memory card's unreadable page or dirty contact: fileXio then gives what it had read, with no error. So Loadout compares what it read of a file on a card with the size `PATH_LIST` gives, reads a shorter one once more, and never takes one still shorter for the file. The path must be a file (`-EISDIR` for a partition's root, and for a folder on a memory card or the stick).

### 31: PATH_WRITE

Request payload: the fields above, the offset (4 bytes), then 1 to 65536 bytes of the file. No reply payload, apart from a refusal's reason.

The bytes go into `<name>.part`. The offset must be the `.part` file's size so far, so a missing chunk is noticed; offset 0 starts it again. A chunk at another offset (`-EINVAL`), one written short because the partition, the memory card or the stick is full (`-ENOSPC`), and one that fails otherwise each delete the `.part`, so a transfer cut short takes no room. The file's name is at most 59 bytes, 26 on a memory card, so its `.part` and `.bak` names keep the rules (`-ENAMETOOLONG`); a folder of that name gets `-EISDIR`. Its folder must be there (`PATH_MKDIR`). The guard judges every chunk.

**The new card file flag** (bit 1, since 0.12.0-dev.136; an older Loadout Bay answers `-EINVAL`). On a memory card, for a file that isn't there yet, in a place that is only the card's question (not a file a launcher starts, not a launcher's settings file or OPL's, nothing Never, such as a FreeMcBoot multi-install's folders or a file at such a card's root; before 0.12.0-dev.224, nothing on a card that holds one), the chunks go straight to the name: no `.part`, no `.bak`, and no copy at the commit. So the name may have up to 31 bytes, the file needs only its own room on the card, and it is written once. The first chunk (offset 0) makes the file; a file or folder of that name gets `-EEXIST` and is left as it is, unless it is the file this connection's last such write is writing, which starts again. A later chunk must be that file's (`-EINVAL`, nothing of that name touched, when it isn't), at its size so far (`-EINVAL`, and the file goes, when it isn't). A failed or short chunk removes the file, as it removes a `.part`, and so do a `PATH_DELETE` of the name (without the confirmed flag, as Loadout sends after a Cancel), the start of another such file before this one's commit, and the connection's end; one that another means put there since, of another size, stays. Each first looks at the file's own slot, and leaves everything on a card swapped since; a removal that fails otherwise is tried again at the connection's end, unless another transfer started meanwhile (since 0.12.0-dev.142). Another device, the card's root, or another place gets `-EINVAL`; the confirmed flag is still needed, as for every change on a card (`-ECANCELED` with "Loadout asks before it changes a memory card."). The name may be one outside the segment rules, escaped within the card's (see "Names Loadout Bay makes", since 0.12.0-dev.137).

A PS2 that goes off, or a card taken out, while such a file is written leaves it on the card, short. The card's driver writes the file's size in its folder at each write it gets, and it gets a chunk as fileXio passes it on: what stands before the next 64-byte boundary of Loadout Bay's memory, 56 bytes (since 0.12.0-dev.235; before, a multiple of 8 that came out otherwise at each build), then 16 KiB at a time. So such a file has 0 bytes, or ends where one of its chunks or one of those pieces does: 56, 16,440, 32,824, 49,208 and 65,400 in its first chunk. Its size may have reached the card before all its bytes and the list of where they are; the driver then reads it only so far, and `PATH_READ` gives fewer bytes than `PATH_LIST` says, with no error. Loadout keeps the SHA-256 of the file up to each of those sizes while it writes it, to know such a file for its own at the next Connect.

Loadout sends a file's first chunk 136 bytes short of 64 KiB, so that its request fits the 65664 bytes a Loadout Bay older than 0.12.0 takes: such a Bay answers `-ENOSYS` instead of closing the connection. A transfer the user cancels stops between chunks, and Loadout then asks to delete the `.part` with `PATH_DELETE`, without the confirmed flag, as the user's yes was for the file; Loadout Bay takes the `.part` of the connection's own write without it, and deletes one the connection leaves when it ends, cancelled, cut short or lost. The file itself stays whole. A Loadout Bay before 0.12.0-dev.37 judged that delete (asking a yes outside an app's folder in OPL's partition) and kept a `.part` a lost connection left, until the next write of the same name started it again.

### 32: PATH_COMMIT

Request payload, 264 bytes: the fields above and the file's size (4 bytes). No reply payload, apart from a refusal's reason.

With the new card file flag (above), the commit takes the file this connection's chunks wrote with the flag (`-ENOENT` without one): each chunk counted only once the card's driver answered its close, which writes a file's last bytes and its folder entry, so the file must now hold exactly that many bytes (`-EPIPE` otherwise, and the file goes); then it stays, and is the connection's no more. A file of 0 bytes has no chunk: its commit with the flag makes it, where nothing has its name (`-EEXIST`). The guard judges such a commit as it judges its chunks.

Without the flag: when `<name>.part` holds exactly that many bytes, Loadout Bay flushes the partition, renames the file, if there is one, to `<name>.bak` (an older `.bak` goes first), renames `<name>.part` to the name, and flushes the partition again. If that last rename fails, the old file gets its name back and the `.part` is deleted; if that fails too, the `.part` and the `.bak` both stay. A new file (with no old one) whose commit fails has its `.part` deleted. On a memory card it copies instead, after checking the card has room for the whole change (`-ENOSPC`, with the file, if there is one, and its `.bak` as they were and the `.part` deleted): see [Paths and the guard](#paths-and-the-guard). Another size gets `-EPIPE` and deletes the `.part`; without a `.part` the status is `-ENOENT`. The guard judges the commit as it judges the write.

### 33: PATH_MKDIR

Request payload, 260 bytes: the fields above. No reply payload, apart from a refusal's reason. Makes one folder, whose parent must be there (`-ENOENT`). A folder that is already there gives 0; a file of that name gets `-EEXIST`; a partition's root gets `-EINVAL`. On a memory card the folder's name may be one outside the segment rules, escaped within the card's (see "Names Loadout Bay makes", since 0.12.0-dev.137).

### 34: PATH_DELETE

Request payload, 260 bytes: the fields above. No reply payload, apart from a refusal's reason. Deletes a file, or a folder with everything in it, which Loadout uses to remove an app:

- A file the guard says is Confirm by itself (a launcher's settings file, a file a launcher starts, OPL's settings) is not deleted but kept as `<name>.bak`; an older `.bak` goes. The yes every change on a memory card needs doesn't make a file Confirm by itself: a save deleted with it goes, and so does a folder of saves with everything in it.
- The `.part` that this connection's last `PATH_WRITE` started and didn't commit is deleted without the confirmed flag, and so is the file a `PATH_WRITE` with the new card file flag is writing (since 0.12.0-dev.136).
- A folder is judged whole first. When nothing in it is Confirm by itself, as in an ordinary app, everything in it goes, `.bak` files too, and then the folder. When something is, as in the app a launcher starts, those files are kept as `<name>.bak`, every `.bak` file stays, and so do the folders that hold them; the rest goes.
- Anything else in OPL's partition outside an app's folder, such as a memory card in `VMC` or artwork, needs the confirmed flag and then goes for good.

Nothing at the path gets `-ENOENT`; a partition's root gets `-EINVAL`, as partitions are never deleted.

### 35: PATH_RENAME

Request payload, 516 bytes: the fields above, then the new path in a second 256-byte field, NUL-padded. No reply payload, apart from a refusal's reason. Renames a file or a folder within its folder; a new path in another folder, partition or device gets `-EXDEV`. The old path is judged as a name renamed away, the new one as a name renamed onto, and a folder's contents at both places. A new name that is taken gets `-EEXIST`, unless it differs from the old one only in case on the hard disk or the stick (a memory card tells cases apart); a partition's or device's root gets `-EINVAL`. On a memory card a file is copied to its new name and then deleted, once the card has room for the copy (`-ENOSPC`), and a folder gets `-ENOTSUP`.

### 36: PATH_TREE

New in 0.12.0-dev.132; an older Loadout Bay answers `-ENOSYS`. Counts what is under a path, so Loadout can say what a copy or a delete takes before it starts, and Cancel can stop a long count.

Request payload, 264 bytes: the fields above (no flag but the confirmed one, which changes nothing here), then "go on" (4 bytes): 0 starts the count of the path, 1 goes on with the count of the same path, byte for byte. A "go on" without that count, as when the count is done or another command came between, and any other value, get `-EINVAL`, and the count is over: a new one starts with 0. Loadout sends each "go on" right after the reply before it, on the same connection, so it doesn't meet this; it reports any status but 0 as the count's failure. Every command but `PATH_TREE` ends the count first, as the count keeps its place in the folder walks that `PATH_DELETE` and `PATH_RENAME` use.

The path is a file, a folder, or a partition's or device's root, as an existing name (above); nothing there gets `-ENOENT`. Loadout Bay walks it for about a second, then answers with what it has counted so far and whether the count is done. A file is counted at once. It only reads: nothing is changed, and the folder it reads isn't kept open between replies.

Reply payload, 424 bytes:

| Offset | Size | Field |
|---|---|---|
| 0 | 8 | files |
| 8 | 8 | folders, the path itself not counted |
| 16 | 8 | bytes in those files |
| 24 | 4 | names left out: places a path can't name, as their name breaks the rules for existing names (above) or their path is over 255 bytes once escaped; everything in such a folder is left out too. They count in none of the three above. |
| 28 | 4 | files of 4 GiB or more, which count in the files and bytes too |
| 32 | 4 | done: 1 once the count is whole, 0 when a "go on" comes next |
| 36 | 4 | the strictest class a `PATH_DELETE` of the path gets: 0 Free, 1 Confirm, 2 Never. It is the path's own class (as `PATH_DELETE` judges it, a root as everything in it), and, as the walk goes, that of each place inside as a folder's delete takes it along, until one is Never. |
| 40 | 128 | that class's reason, NUL-padded, empty for Free |
| 168 | 256 | the first file of 4 GiB or more's path, in the wire form (escaped as Loadout sends paths), NUL-padded; empty without one |

### 37: CARD_INFO

New in 0.12.0-dev.134; an older Loadout Bay answers `-ENOSYS`. No request payload. Looks at both memory card slots (libmc's `mcGetInfo` through the BIOS's `MCSERV`), so Loadout can tell what is in each before it reads the cards; `-EBUSY` while an install is open, and a look the driver fails gets its error (`-EIO`).

Reply payload, 32 bytes: slot 1's (`mc0:`) four fields, then slot 2's (`mc1:`) at offset 16:

| Offset | Size | Field |
|---|---|---|
| 0 | 4 | kind: 0 no card, 1 a formatted PS2 memory card, 2 a PS2 memory card that isn't formatted, 3 a PlayStation memory card, 4 another kind (such as a PocketStation) |
| 4 | 4 | free KB (clusters of 1 KiB) on a formatted PS2 card; else 0 |
| 8 | 4 | the card's size in KB, 0 when not known, which it always is now: `MCSERV`'s calls don't tell it |
| 12 | 4 | flags: bit 0, the swap sign (see "The setup"): another card was put in, or a card where there was none, since the connection's setup was found. It is 0 while the setup isn't found yet. |

### 38: CARD_FORMAT

New in 0.12.0-dev.134; an older Loadout Bay answers `-ENOSYS`. Formats the memory card in a slot with libmc's `mcFormat` through the BIOS's `MCSERV`, which erases everything on it.

Request payload, 8 bytes:

| Offset | Size | Field |
|---|---|---|
| 0 | 4 | flags: bit 0, confirmed, is the user's yes; another bit gets `-EINVAL` |
| 4 | 4 | slot: 0 for memory card 1, 1 for memory card 2; another gets `-EINVAL` |

No reply payload, apart from a refusal's reason, 128 bytes as the guard's. Loadout Bay finds the setup first, then answers, in this order:

- `-EBUSY` while an install is open; `-ENODEV` with no card in the slot, a PlayStation card or another kind (a PS2 card is formatted whether it is formatted already or not); `-ESTALE` for a slot with the swap sign: another card put in while the connection's setup was found or since, or a look at it that failed as the setup was found.
- `-EACCES` with a reason, by the refusal rule on a fresh listing of the card's top folder, and of `SYS-CONF` and `BOOT` in it, every name in any case and also without the dots and spaces it ends in, as the guard judges a card's names (since 0.12.0-dev.146), so `BAEXEC-SYSTEM.` or `SYS-CONF /FREEMCB.CNF` refuses it as the plain name does: each region's `B?EXEC-SYSTEM` (ProtoPwn's `BIEXEC-SYSTEM/OSBROWS` with it) and `B?EXEC-DVDPLAYER`; a launcher's settings file (`SYS-CONF/FREEMCB.CNF`, `FREEHDB.CNF`, `OSDMENU.CNF` and `PS2BBL.INI`, `PS2BBL.INI` at the card's root, `BOOT/CONFIG.INI`, `BOOT/FUNTUNA.CNF`); `SYS-CONF`'s drivers (`.IRX`), programs (`.ELF`), `.dat` files (a FreeMcBoot multi-install's) and `osdsys.bin`; the `PS2BBL` folder and the icon-exploit folders `OPENTUNA`, `FORTUNA`, `BXEXEC-OPENTUNA` and `BXEXEC-FUNTUNA`; what the setup found on the card (a multi-install, an icon exploit, a system-update folder); a driver a launcher loads, or a launcher settings file, that the setup names on the card, while it is there; and a top folder, or a folder in it, that can't be listed. `B?DATA-SYSTEM` (the PS2's play history), saves, and the folders other tabs own (`OPL`, `APPS`, a program a launcher starts) don't refuse it. The reason names the launcher where it can, such as "FreeMcBoot starts the PS2 from this card."
- A card the slot holds as unformatted (`CARD_INFO`'s kind 2) is formatted when its top folder answers the driver's own "not formatted" (since 0.12.0-dev.135; any other failure is refused as above), unless the setup found something on that slot's card (`-EACCES`, as above) or read a launcher's settings from it, which says it was another card (`-ESTALE`). When such a card's top folder lists, even empty, it isn't the card the slot held: `-ESTALE`, and the slot holds it as unformatted no more. A listing that meets the driver's "another card" gets `-ESTALE` too.
- `-ECANCELED` without the confirmed flag, with the reason "Loadout asks before it changes a memory card."
- Then the slot is looked at again, so a card put in while the card was listed gets `-ESTALE` (or `-ENODEV`) too, and the card is formatted; the driver's failure comes as an errno, as for the PATH commands. After the format the setup is forgotten, so the next command finds it again, and a `.part` this connection's `PATH_WRITE` had on the card is gone with it.

Whether the card holds the last way to start Loadout Bay is the PC's check.

### 39: PATH_SETINFO

New in 0.12.0-dev.136; an older Loadout Bay answers `-ENOSYS`. Sets a file's or folder's times and permission bits on a memory card with libmc's `mcSetFileInfo` through the BIOS's `MCSERV`, so a save copied there keeps its own.

Request payload, 272 bytes: the 260 bytes above (no flag but the confirmed one), then:

| Offset | Size | Field |
|---|---|---|
| 260 | 4 | created, in seconds since 2000-01-01 00:00 UTC; 0 leaves it as it is |
| 264 | 4 | modified, the same way. Loadout Bay adds the 9 hours `PATH_LIST` takes off, as the card keeps the PS2 clock's Japan time |
| 268 | 4 | mode: only the permission bits, 0x0001 read, 0x0002 write, 0x0004 execute, 0x0008 protected (from copying) and 0x2000 hidden; any other bit, a kind bit (0x0010, 0x0020) among them, gets `-EINVAL`. The entry's other bits stay the card's: Loadout Bay reads them first (`mcGetDir`), as the card's driver would otherwise take them from the request too. 0 leaves the mode as it is |

No reply payload, apart from a refusal's reason. The path is an existing name; it is judged as a `PATH_WRITE` of it, so a place Loadout Bay never changes gets `-EACCES` with its reason, and the card's question `-ECANCELED` without the confirmed flag, asked once the entry is found, as a file at the root of a card that holds a FreeMcBoot multi-install gets `-EACCES` with or without it (since 0.12.0-dev.230). A mode (not 0) decides whether the entry, and everything a folder holds, can be read, so since 0.12.0-dev.137 it is set only where the place is nothing but the card's question: a file a launcher starts, a launcher's settings file, OPL's, a place Loadout Bay never changes, and a folder that holds any of them, as a delete of the folder judges everything inside it (the folder's own class, then a fresh listing of all it holds), get `-EACCES` with the reason, the confirmed flag or not. Times alone are judged as a write. Another device gets `-ENOTSUP`, the card's root `-EINVAL`, nothing at the path `-ENOENT`, and a card whose slot has the swap sign (another card put in while the setup was found or since, or a look that failed as it was found) `-ESTALE`.

### Game entry

| Offset | Size | Field |
|---|---|---|
| 0 | 40 | partition name, NUL-padded; a name is at most 32 bytes |
| 39 | 1 | flags: bit 0 is set when the header could not be read |
| 40 | 1024 | the game's HDLoader header, as it is on the disk |

Loadout Bay opens the partition read-only and reads the header 1 MB into it. Reads on an open APA partition start 4 KB in, so that is 1 MB + 4 KB from the partition's first sector, where HDLGameInstaller writes it.

The PC tells three cases apart:

- **Unreadable:** the header could not be read. The entry carries zeros there with flag bit 0 set, and the PC shows the game as unreadable.
- **Incomplete install:** the header was read and is all zeros, under a name of the form `PP.<disc ID>.<rest>`. The PC shows it under its disc ID and offers `REMOVE_INCOMPLETE`, which runs only after the user confirms.
- **Unrecognised:** any other header without the HDLoader magic is shown as unreadable too, and cannot be removed this way.

The PC decodes the header (`HdlGameHeader`):

| Offset | Field |
|---|---|
| 0 | magic `0xDEADFEED` |
| 6 | version, 1 |
| 8 | title, 160 bytes, UTF-8 |
| 169 | compatibility flags (`ops2l_compat_flags`) |
| 170, 171 | transfer type and mode |
| 172 | startup file name, 60 bytes, such as `SLUS_206.75`, which gives the disc ID `SLUS-20675` |
| 232 | layer 1 start: layer 0 sectors − 16 on a DVD9, otherwise 0 |
| 236 | disc type |
| 240 | number of parts |
| 244 | 12 bytes per part: its first game sector, its first data sector on the disk (512 bytes, after the part's reserved area), and its size in bytes |

The game size is the sum of each part's size divided by 2048. `INSTALL_END` writes the header in this same form.

## Status values

These are the PS2 newlib errno values, from `sys/errno.h` in the ps2dev toolchain.

| Status | Name | Meaning here |
|---|---|---|
| -1 | `EPERM` | the partition is not the kind of game the command takes, a file name breaks the rules, or `ELF_SAVE` finds that this copy was not started from a USB drive or the hard disk, or that its file is not Loadout Bay's own or is one the guard never allows changing, so nothing was changed |
| -2 | `ENOENT` | no game partition, file or folder with that name, no OPL partition, or no install open |
| -20 | `ENOTDIR` | `conf_hdd.cfg` names OPL's partition in a form Loadout Bay won't use: an empty name, or one with anything but letters, digits, `+`, `_`, `.` and `-`; or a folder in a path is a file |
| -5 | `EIO` | the hard disk driver failed, a header read back differs from the one written, or a saved ELF read back differs; also a file system error that would read as `-EACCES` or `-ECANCELED` |
| -8 | `ENOEXEC` | the ELF sent cannot be started |
| -12 | `ENOMEM` | no room in memory for the ELF sent |
| -13 | `EACCES` | the guard never allows this change (Never), `CARD_FORMAT`'s rule refuses the card, or `PATH_SETINFO` would set a mode on a place that is more than the card's question, or on a folder holding one; the reply carries the reason |
| -16 | `EBUSY` | an install is open |
| -17 | `EEXIST` | the partition name or the disc ID is already on the disk, a memory card of that name is in `VMC`, a file has the name `PATH_MKDIR` was to give a folder, `PATH_RENAME`'s new name is taken, or a file or folder has the name a `PATH_WRITE` with the new card file flag was to make |
| -18 | `EXDEV` | `PATH_RENAME`'s new path is in another folder |
| -19 | `ENODEV` | no usable hard disk; for a path on a memory card, no formatted PS2 memory card in its slot; for one on the USB stick, no stick; for `CARD_FORMAT`, no PS2 memory card in the slot |
| -21 | `EISDIR` | a folder has the name of the file to read or write |
| -22 | `EINVAL` | the request payload has the wrong size, or cannot be a game; a path that breaks the rules, a path field without a NUL, or a flag Loadout Bay doesn't know; a `PATH_TREE` "go on" without the count of that path; the new card file flag off a memory card or in a place that isn't only the card's question; a `PATH_SETINFO` mode bit other than the permission ones |
| -27 | `EFBIG` | the game would end past the APA area of an APA-Jail disk, or past the first 128 GiB of a disk Sony's software reads |
| -24 | `EMFILE` | a memory card's or the stick's driver has too many files open |
| -28 | `ENOSPC` | the game's partitions do not fit on the disk, or would need more sub-partitions than APA allows; or a file does not fit in its partition, on its memory card or on the stick |
| -30 | `EROFS` | the USB stick is write-protected |
| -32 | `EPIPE` | the game's data stopped before its last byte, or a file's `.part`, or a new card file, does not have the size its commit names |
| -90 | `ENOTEMPTY` | a memory card's folder to delete still holds something |
| -91 | `ENAMETOOLONG` | a file to write has a name over 59 bytes (26 on a memory card, 31 with the new card file flag), a name on a memory card is over 31 bytes, or a folder holds paths longer than PFS allows |
| -133 | `ESTALE` | a change to a memory card whose slot had another card put in, or a card where there was none, while the connection's setup was found or since, or whose look failed as it was found (since 0.12.0-dev.142); until the connection ends (since 0.12.0-dev.134); also an operation on a card that meets its driver's "another card was put in" (since 0.12.0-dev.135) |
| -134 | `ENOTSUP` | a folder renamed on a memory card; `PATH_SETINFO` off a memory card; from a Loadout Bay before 0.12.0-dev.37, a path on a memory card or the USB stick, which it doesn't read or change |
| -138 | `EILSEQ` | the check found that the copy on the disk differs from what the PC sent |
| -140 | `ECANCELED` | the guard allows this change, or `CARD_FORMAT`, only with the user's yes (Confirm), and the request has no confirmed flag; the reply carries the reason |
| -71 | `EPROTO` | no successful `HELLO` on this connection yet |
| -88 | `ENOSYS` | unknown command, or one newer than this Loadout Bay |
| -123 | `EPROTONOSUPPORT` | the protocol versions differ |
