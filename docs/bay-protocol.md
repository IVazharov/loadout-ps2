# Loadout Bay control protocol

Loadout talks to Loadout Bay over this protocol to read the PS2's game library, to install, delete, and edit games on the PS2's hard disk, to read and write Open PS2 Loader's artwork and game settings, and to read and change files on the console by path, as far as Loadout Bay's never-brick guard allows. A game's data travels over a second connection, the data connection, which `INSTALL_BEGIN` opens the way for. The speed test has its own ports and format, described in [speed-test.md](speed-test.md).

## Connection

Loadout Bay listens on TCP port 45060 for the control connection and on TCP port 45061 for the data connection. The PC always opens both, so the PC needs no inbound firewall rule. Loadout Bay serves one control connection at a time. While one is open, a second connection and the speed test wait. Loadout Bay closes a control connection that sends no request for 30 seconds, unless game data is arriving on its data connection. Since 0.12.0-dev.320 the 30 seconds count within a request and a reply too: a PC that sends nothing more in the middle of a request, or takes nothing more of a reply, is gone, as one that lost its power or its network sends no end of its connection. Each byte that comes starts the time anew, so a slow PC is never cut off; of a reply longer than 46 KB, the PC must take about 23 KB in 30 seconds. Loadout Bay then closes the connection as if the PC had, and serves the next one. Before, it waited for the rest without end. A connection of Loadout's sends a `HELLO` each time it had nothing else to send for 10 seconds, whatever the PC is busy with meanwhile, such as making thousands of folders on a slow drive (since 0.12.0-dev.376; before, only during the waits that knew they could be long). Between the steps of a folder's delete or count, which another command would end, it sends none. It sends each reply on the control connection at once, without Nagle's algorithm (`TCP_NODELAY`, since 0.12.0-dev.196), as the PC sends one request at a time.

When somebody leaves Loadout Bay with START on the controller (since 0.12.0-dev.320), the request that runs ends first and gets its reply; then Loadout Bay takes no other, closes the connection as when Loadout goes (an unfinished install, `.part` or new card file is removed, and what is mounted is unmounted), and only then resets the PS2's I/O processor. After a minute of waiting the TV asks whether to leave all the same; the PS2 is never reset in the middle of a write without that yes.

Every number is little-endian. Strings are UTF-8, padded with NUL bytes to their field size.

## Discovery

**Find the PS2**, and Connect while Settings has no address or nothing answers there, locate Loadout Bay without its address. Loadout sends an 8-byte probe from each of the PC's IPv4 addresses to UDP port 45060, at that subnet's broadcast address and at 255.255.255.255 (a Loadout Bay whose netmask differs from the PC's, as PCSX2's DHCP hands out, hears only the second). It sends the probe three times in 1.5 seconds and takes every answer in that time.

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
| 4 | 4 | flags: bit 0 is set when a usable hard disk was found; bit 1 while Loadout Bay changes OPL's partition (`OPL_MOVE`, `OPL_SWITCH`; since 0.12.0-dev.339), when it answers only `HELLO`, `OPL_STATUS` and `OPL_CANCEL` |
| 8 | 16 | Loadout Bay's version, major.minor.patch, such as `0.9.0` |
| 24 | 16 | the run tag this copy was started with by `ELF_RUN`, NUL-padded; all zeros when a launcher started it |

When the protocol versions differ, the status is `-EPROTONOSUPPORT` and the payload is still sent, so the PC can name the Loadout Bay version it found. A payload of another size than 4 bytes gets `-EINVAL` and none back.

A `HELLO`, whatever its version or size, is a PC's greeting, which turns the way back of a copy that `ELF_RUN` started to its watchdog, or off (see [The way back](#the-way-back), since 0.12.0-dev.259). One that comes while the way back is starting the saved Loadout Bay gets no reply: Loadout Bay closes the connection, as its IOP is about to be reset.

### 2: FREE_SPACE

No request payload.

Reply payload, 16 bytes:

| Offset | Size | Field |
|---|---|---|
| 0 | 8 | total sectors on the hard disk, 512 bytes each (`HDIOC_TOTALSECTOR`) |
| 8 | 8 | free sectors: those no partition holds, in the empty partitions between others and after the partition list's end, counted over the disk's partition list (since 0.12.0-dev.274). A partition's size is a power of two and starts on a multiple of it, so what fits in one piece can be less: `PART_LIST` tells that. An empty partition that no new partition can take, under 128 MB or of a length that isn't a power of two, as other tools can leave, counts too. After a list that doesn't end on a 128 MB boundary the driver adds nothing (see INSTALL_BEGIN), so there only the empty partitions count. |

A read of the partition list that the disk's driver fails part-way is the reply's status, such as `-EIO`, never a smaller or larger count. Before 0.12.0-dev.274 the free sectors were the hard disk driver's own figure (`HDIOC_FREESECTOR`), Sony's estimate: it counts a second empty partition of a size as less than it is, and a third often not at all, so after an install or after games were removed it told up to a few GB less than the disk had.

On a disk where new partitions must end before a limit (CONSOLE_INFO's `apa_limit`: an APA-Jail disk's APA area, or 128 GiB on a disk Sony's 28-bit software reads; see INSTALL_BEGIN), both count only that part: the total is at most the limit, and the free sectors at most the room between the partition list's end and the limit, as only that room takes a new game. Since 0.12.0-dev.62; before, both counted the whole disk. Loadout Bay's screen shows the same free room, labelled FIRST 128 GB FREE or PS2 PART FREE on such a disk (since 0.12.0-dev.65).

Without a usable hard disk the status is `-ENODEV` and there is no payload. A disk of more than 2 TiB counts as none: its driver counts sectors of 512 bytes in 32 bits and gives no size for it.

### 3: LIST_GAMES

Request payload, 4 bytes: the number of the first game to send, starting at 0.

Reply payload: 8 bytes, then up to 64 game entries:

| Offset | Size | Field |
|---|---|---|
| 0 | 4 | total number of games on the disk |
| 4 | 4 | number of entries in this reply |
| 8 | 1064 each | game entries |

A game is an APA partition of type `0x1337` (HDLoader) that is not a sub-partition, in the disk's partition order. The PC asks again from the next number until it has them all. A total that changes between replies means the disk changed while it was read. A read of the partition list that the disk's driver fails part-way is the reply's status, such as `-EIO` (since 0.12.0-dev.257; before, Loadout Bay took it for the list's end and told fewer games than the disk holds), and Loadout says it couldn't read the whole list. A partition whose name is empty, which the driver lists with a name of no bytes, as it lists the list's end, is told from that end by its size and passed over (since 0.12.0-dev.258; before, the games after it went untold). A partition header no list can go on from, one of length 0 or whose next partition isn't further on the disk, is `-EIO` too, here and for every command that reads or changes the partition list (since 0.12.0-dev.277; before, the first ended the list without a word, though the partitions after it could still be opened, and the second made Loadout Bay stop responding). A game whose name the driver would read as another partition's, one with a space first or a comma in it, is listed as unreadable, and its header isn't asked for (since 0.12.0-dev.274; before, another partition's could come in its place).

Without a usable hard disk the status is `-ENODEV` and there is no payload.

### 4: READ_ENTRY

Request payload: the partition name, 1 to 32 bytes, without `hdd0:` and without a trailing NUL. A comma is refused (`-EINVAL`), because it would start a partition password, and so is a name that starts with a space, which the disk's driver skips (since 0.12.0-dev.274), so the partition opened is always the one the name says. The commands below that take a game's name find it the same way.

Reply payload: one game entry. The status is `-ENOENT` when no game partition has that name, and the driver's error when the partition list can't be read to its end (since 0.12.0-dev.274; before, a game after the bad spot was `-ENOENT`, and `INSTALL_BEGIN` could miss that its disc was on the disk).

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

The PC sends `INSTALL_END` after the last byte of an install without the check, or after it stops sending. With the check it sends `INSTALL_FINISH` (24, below) after its last byte, and `INSTALL_END` only when an older Loadout Bay answers that with `-ENOSYS`. At `INSTALL_END` Loadout Bay:

1. receives what is still on its way;
2. waits until everything received is on the disk;
3. with the check flag, reads the whole game back from the disk, part by part as it was written, and compares the CRC-32C of each MiB with the one the PC sent, stopping at the first that differs;
4. only when every byte of the game is on the disk, and the check found no difference, writes the game's header and closes the install.

The check exists because data can be spoiled between Loadout Bay's memory and the disk, after the network's own checks have passed. PCSX2's emulated network adapter and hard disk do this now and then: a received network frame lands in the data being written. The check reads the game back at the disk's speed, so `INSTALL_END` with the check can take minutes; the PC then waits up to one second per MiB, plus 30 seconds.

The status is 0 when the game is installed. Otherwise no header is written, and Loadout Bay removes the game's partitions, as a game without its header is of no use. The status is then `-EPIPE` when the data or its checksums stopped before the end, `-EILSEQ` when the check found a difference, or else the first disk error. Without an open install the status is `-ENOENT`, and the payload's second field is 0. While a check that `INSTALL_FINISH` started still runs it is `-EBUSY`, also with those 8 bytes, and the install goes on.

The game's bytes may pause, as when they come from a slow disc or a file in the cloud, for as long as requests come on the control connection: Loadout asks for `INSTALL_STATUS` every second. Since 0.12.0-dev.320 they are answered within about 2 seconds then, also when the pause falls in the middle of a 256 KiB block; before, only once the block was whole. After the PC's last request (`INSTALL_END` or `INSTALL_FINISH`) Loadout Bay waits at most 30 seconds for each of the bytes still on their way. When they stop without the data connection's end, it answers, then closes the control connection, as the PC is gone.

When the control connection closes with an install open, as when Loadout is closed or the PC loses the network (nothing on either connection for 30 seconds), the install ends the same way: without a header, and its partitions removed. A check that `INSTALL_FINISH` started is the exception: every byte of the game is on the disk by then, so Loadout Bay ends the check first, and a game without a difference is installed.

Only a PS2 that loses power, or a removal that fails, leaves an incomplete install on the disk, which `LIST_GAMES` lists with a zero header. The next `INSTALL_BEGIN` of that disc replaces it, and `REMOVE_INCOMPLETE` removes it.

The header comes last on purpose; this is the one difference from HDLGameInstaller, which writes the header before the data. With the header last, a copy that stops early can never be listed as a whole game.

### 24: INSTALL_FINISH

New in 0.11.0 without a new protocol version; an older Loadout Bay answers `-ENOSYS`. No request payload. As `INSTALL_END`, but a check runs after the reply, between requests, so Loadout can follow it, skip it or cancel the install.

Loadout Bay receives what is still on its way and waits until it is on the disk. Without the check flag it then ends the install. The status is 0 with a 4-byte payload: 1 when a check now runs, 0 when the game is installed. An install that failed answers as `INSTALL_END` does, with its status and 8 bytes. `-ENOENT` without an open install, `-EBUSY` while a check runs already.

While the check runs, the install counts as open, so other commands answer as they do during an install. The 30 seconds of silence that end a connection don't count while it runs.

### 25: CHECK_STATUS

New in 0.11.0, as `INSTALL_FINISH`. No request payload. How far the check has got, or how it ended. Loadout asks about once a second. Reply payload, 40 bytes:

| Offset | Size | Field |
|---|---|---|
| 0 | 8 | the game's size in bytes |
| 8 | 8 | bytes checked |
| 16 | 4 | 1 once the check has ended, else 0; the fields after it are 0 until then |
| 20 | 4 | how the install ended: 0 when the game is installed, `-ECANCELED` after a cancel, else as `INSTALL_END`'s status |
| 24 | 4 | with `-EILSEQ`, the first MiB of the game that differs; otherwise 0 |
| 28 | 4 | 1 when the partitions of an install that failed or was cancelled were removed, else 0 |
| 32 | 4 | 1 when the rest of the check was skipped, else 0 |
| 36 | 4 | 0 |

The reply's own status is 0, also for an install that failed. It is `-ENOENT`, with no payload, when no check has run since the last install began.

### 26: CHECK_STOP

New in 0.11.0, as `INSTALL_FINISH`. Request payload, 4 bytes: 1 ends the check and keeps the game, installed without the rest of it; 0 cancels the install, and its partitions are removed. Another size gets `-EINVAL`. Replies as `CHECK_STATUS`. A check that had ended already stays as it ended.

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

Commands 13 to 17 and 22 read and write files in four folders of the partition Open PS2 Loader keeps its own files in, and 23 measures its free space: `ART` (artwork, `<startup>_COV.png` and so on), `CFG` (game settings, `<startup>.cfg`), `VMC` (virtual memory cards, `<name>.bin`), and `APPS/Loadout-Bay` (Loadout Bay itself as an OPL app: `loadout-bay.elf`, the `title.cfg` that lists it in OPL's Apps menu, and an optional `loadout-bay.cfg`). Loadout Bay finds that partition the way OPL does: `hdd0:__common` holds `OPL/conf_hdd.cfg`, whose `hdd_partition` names it, and without that file it is `+OPL`. Since 0.12.0-dev.256 it reads the file line by line as OPL's own reader does: a UTF-8 byte order mark at its start skipped, a line starting with `#` skipped, spaces and tabs before a key skipped, the key all before the first `=` and the value all after it as they are (one `\r` before the line's end left off), a line `x:` making `x_` the prefix of the keys on the following lines that start with a space or a tab, and the last `hdd_partition` line winning; before, it took the first `hdd_partition=` anywhere in the file, inside a comment too. A file that names no partition so, or one OPL's own reading isn't sure of (a NUL byte in it, or a prefix of 32 bytes or more), leaves `+OPL` for these commands, and the guard counts OPL's partition as unknown (below). A file that couldn't be read isn't one that names none (since 0.12.0-dev.357): the file commands get `-EIO` then, also where the disk's driver says "no such file" because it couldn't read the way to it, as `+OPL` may be the partition OPL left; before, they went on there. A `__common` that doesn't mount is mounted once more, and after a second failure leaves `+OPL`, as OPL does: a disk prepared on a PC can have one without a file system. A partition whose name starts with `+` holds the folders at its root; any other holds them in an `OPL` folder. Loadout Bay never creates the partition, which OPL makes the first time it lists games from the hard disk. It creates a folder when a file is first written there.

The partition is mounted for the first file command and unmounted when the connection ends, or after an error of the disk's (since 0.12.0-dev.333; see "One read error is one command's" below). While an install is open, every file command gets `-EBUSY`.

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
- `-EIO`: the disk couldn't be read or written, or which partition OPL uses couldn't be read (above).
- `-ENOTDIR`: `conf_hdd.cfg` names a partition Loadout Bay won't use.
- `-ENOSPC`: OPL's partition is full.
- `-EBUSY`: an install is open.
- `-ENODEV`: there is no usable hard disk.

### 13: FILE_LIST

Request payload, 8 bytes: the folder, and the number of the first file to send, starting at 0.

Reply payload: the total number of files (4 bytes), the number in this reply (4 bytes), then up to 512 entries of 72 bytes: the name field as above, then the size in bytes (4 bytes). Only regular files with names that keep the rules are listed. A folder that does not exist yet has no files. A read of the folder that the disk's driver fails part-way is the reply's status, such as `-EIO` (since 0.12.0-dev.257; before, it was taken for the folder's end).

### 14: FILE_READ

Request payload, 80 bytes: the 72 bytes above, the offset to read from (4 bytes), and the number of bytes wanted (4 bytes, at most 65536).

Reply payload: the bytes read. Fewer than asked means the file ends there, or that the read failed partway, as `PATH_READ` says. Loadout asks for 64 KiB at a time, for `PATH_READ` too. Before 0.12.0-dev.196 it asked for 16 KiB, as in PCSX2 a reply of three full frames or more could wait for lwIP's retransmission, and every one of 16 KiB or more did: PCSX2's network adapter never raises TXDNV after a send, which ps2sdk's driver waited for to send the frame its 4 KiB transmit FIFO had no room for. Loadout Bay's own copy of the driver sends it once the PC acknowledges the frames before it (`ps2/third_party/ps2sdk-smap`).

### 15: FILE_WRITE

Request payload: the 72 bytes above, the offset (4 bytes), then 1 to 65536 bytes of the file. No reply payload.

The bytes go into `<name>.part`, never into the file itself. The offset must be the `.part` file's size so far, so a missing chunk is noticed; offset 0 starts the `.part` file again. Another offset gets `-EINVAL`. That, and a write that fails, also delete the `.part` file, so the transfer starts again at offset 0.

### 16: FILE_COMMIT

Request payload, 76 bytes: the 72 bytes above and the file's size (4 bytes). No reply payload.

When `<name>.part` holds exactly that many bytes, Loadout Bay deletes the file, if there is one, and renames `<name>.part` to it, then flushes the partition. Until the commit the old file stays whole, so a transfer that stops early leaves only a `.part` file, which the next transfer of that name starts again. Another size gets `-EPIPE`: the `.part` file is deleted and the old file stays as it was. Without a `.part` file the status is `-ENOENT`. A PS2 switched off between the delete and the rename has no file of that name, only the whole `.part` beside it; sending the file again puts it right.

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

When the whole ELF is there and ps2sdk's loader can place it (`elf_loader_is_elf_valid_for_loading`), the status is 0. After the reply, Loadout Bay closes the connection, waits a second, resets the IOP, and starts the ELF from memory with ps2sdk's `elf-loader2`. Its `argv[0]` is the running copy's own, so it reads `loadout-bay.cfg` from the same place, and its `argv[1]` is `--run-tag=<tag>`, which its `HELLO` then names. Without an ELF sent the status is `-ENOENT`; a partial ELF or a bad tag gets `-EINVAL`; a file the loader cannot place gets `-ENOEXEC`, and the running copy carries on. Since 0.12.0-dev.353 an `argv[0]` that the loader's 256 bytes can't hold beside the run tag (over 228 characters with a tag of 16) gets `-ENAMETOOLONG`, and the running copy carries on too; before, the status was 0 and Loadout Bay stopped until the PS2 was started again.

#### The way back

Since 0.12.0-dev.259, a copy started with `ELF_RUN` (it has a run tag) gives back the file in its `argv[0]`, the saved Loadout Bay, from where the copy that sent it was started, by itself, with no button pressed:

- **When no PC has greeted it within 3 minutes of its own start.** So a new Loadout Bay whose network never comes up, or whose driver never returns from its start or takes the IOP's memory in a group of modules after the one that holds the saved file's device (the USB stick's for a Bay saved on the hard disk; the network adapter's and the hard disk's for one saved on the stick), gives the saved one back; the drivers the saved file is read with are below, in what it can't undo.
- **Since 0.12.0-dev.260, once greeted, when a request has made no progress for 10 minutes** (the watchdog), until `ELF_SAVE` saves the copy: so one whose driver call never returns in a command after the greeting, such as a read of the USB stick, gives the saved one back too. Since 0.12.0-dev.261 it times no progress, not a request's length: the work that may legitimately take longer stamps its progress at each step, the walk through a folder of `PATH_DELETE` (judging, then deleting what is in it), of `PATH_RENAME` and `PATH_SETINFO` (judging) and of `PATH_TREE`, `CARD_FORMAT`'s look through the card, `INSTALL_END`'s check of the game, and since 0.12.0-dev.262 `CHECKSUM_SECTORS`' read; a step counts only when it moves on to another entry or chunk, so a driver that answers a delete it didn't make can't keep the watchdog quiet for good (`PATH_DELETE` ends with `-EIO` there); every other request's work is bounded, and its longest single call, `CARD_FORMAT`'s format itself, which Loadout waits up to 5 minutes for, ends well within the time. (In 0.12.0-dev.260 a request open 10 minutes was cut, such as the delete of a folder of many files on a slow stick.) The watchdog times each request's work, and the work at a connection's end (where a `.part` left on the stick is deleted); not a speed test run, nor the rest of an install's check, which goes on after its connection ends. An `ELF_SAVE` that saves the copy turns it off for good: the saved file is this copy then, and starting the old one would undo the update.

Since 0.12.0-dev.260 the saved copy is read into memory and checked once, as the new copy starts, while nothing new runs; since 0.12.0-dev.261 right after the group of modules that holds its file's device, before the groups after it, so none of their drivers can keep it unread: from the hard disk after the hard disk's modules and before the USB stick's; from the stick after the stick's, once the stick is there (within 5 seconds), and before the network adapter's and the hard disk's; from PCSX2's `host:` before them all. (In 0.12.0-dev.260 a copy started from the stick read it only after the network adapter's and the hard disk's modules.) ps2sdk's loader takes only the parts it places in memory, about 0.8 MB of a file of 4 to 5 MB, which takes about half a second from the hard disk and about a second from the stick. Starting it is then the IOP's reset and the start from memory, with no file read, so a main thread stuck in a driver or a file read can't stop it. A thread of its own, above the main thread's priority, keeps the time from the copy's first moment. (In 0.12.0-dev.259 the saved file was read only when the 3 minutes were up.)

- **The greeting** is a `HELLO` on the control port, whatever its version. A TCP speed test run and settings saved on the PS2's screen count as one too. With the saved copy held, each starts the watchdog; without it, each turns the way back off for good. Exit turns it off for good. Every command that changes something needs a `HELLO` first, so nothing that changes the PS2 is under way when the 3 minutes are up. Loadout's update greets the new copy well within the time: it looks for it for 90 seconds from the end of the `ELF_RUN` connection, from 5 seconds on, every 2 seconds, and its last try connects within 5 seconds.
- **The places** it starts again: a hard disk partition, in OPL's form (`hdd0:+OPL:pfs0:APPS/Loadout-Bay/loadout-bay.elf`) or wLaunchELF's (`hdd0:__commonpfs0:/loadout-bay.elf`), whose partition it mounts and whose copy then gets `hdd0:<partition>:pfs:/<path>` as its `argv[0]`; a memory card (`mc0:`, `mc1:`), the USB stick (`mass:`, `mass0:`) and PCSX2's `host:`, as they are. Anywhere else (a disc, a partition's raw path, `pfs0:`), there is no way back.
- **A saved copy that can't be read or checked**, as the new copy starts, turns the way back off: the copy stays as it is, as without a way back. Nothing is reset until the whole copy is in memory and checked.
- **A Bay saved on a memory card** is read only when the 3 minutes are up, as the card's 45 to 70 KB/s would hold the new copy's network up by its seconds (about 12 to 18). So it has no watchdog: a greeting turns its way back off. While it reads, a `HELLO` gets no reply (Loadout Bay closes the connection), a speed test run is closed, a settings save is refused and Exit waits, for at most 3 minutes: past them they work again, and a read that ends later starts nothing.
- **What it can't undo:** a driver that never returns from its start in the group of modules that holds the saved file's device, or in a group before it, as the saved copy isn't read then: for a Bay saved on the hard disk, the network adapter's and the hard disk's drivers; for one saved on the USB stick, its USB drivers, with which the saved copy is read (one that fails, or a stick that doesn't appear within 5 seconds, turns the way back off). Nor an IOP crash, or an EE crash, which stops the way back with the rest; and should the IOP never come back from the way back's reset (an IOP thread that never yields might keep it so), the way back's thread waits for it for good, above every other thread, so the PS2 stays as it is until it is switched off. The way back's thread can't keep the time without a free semaphore or alarm (`DelayThread` fails): it then turns off for good, rather than try again in a loop above the main thread.
- The copy it starts gets no run tag, and has no way back of its own. Since 0.12.0-dev.341 its `argv[1]` is `--restarted`.

#### How Loadout Bay was started

`CONSOLE_INFO`'s `bay_start` goes by the arguments first, then by the form of `argv[0]`. It is there to tell a start that may be the PS2's own start-up menu's from every other one: within 128 GiB that proves that the menu can read the partition, past it only with the person's word, as wLaunchELF's builds of 2018 to 2026 start a program the same way.

| `argv[0]` or argument | From | `bay_start` |
|---|---|---|
| `--run-tag=<tag>` | Loadout (`ELF_RUN`), and the restart from OPL's new partition with a PC that watches | `tag` |
| `--restarted` | every other start of a Loadout Bay by a Loadout Bay since 0.12.0-dev.341; `--moved` beside it, or beside the tag, says that OPL's partition was just changed, so the TV tells how that ended. An older Loadout Bay ignores both | `restarted` |
| `hdd0:<partition>:pfs0:<path>`, no `/` after the last colon | OPL's Apps tab | `opl` |
| `hdd0:<partition>:pfs:/<path>` | a launcher that hands on its menu's own line. The menus of FreeMcBoot, Free HDBoot, PS2BBL and OSDMenu name a program on the hard disk so (their settings files); the loaders themselves aren't in the sources at hand, and Free HDBoot's is closed, so what each hands on is still to be seen on a PS2. A Loadout Bay before 0.12.0-dev.341 starts its `exit=` program and its saved copy in this form too, without the mark. So do wLaunchELF's builds from 17 June 2018 (its commit 459c53c) to 25 May 2026 (6b0a703), among them the v4.43a that FreeMcBoot 1.966 installs as `BOOT.ELF`, with a hard disk driver of their own that reads the whole disk | `launcher` |
| `hdd0:<partition>pfs0:/<path>`, no colon after the partition | wLaunchELF's builds before and after those, and others with ps2sdk's own loader | `unknown` |
| `mass:`, `mc0:`, `mc1:`, `host:`, `cdrom0:` and anything else | the USB stick, a memory card, PCSX2, a disc | `unknown` |

A launcher that uses another form only gives no proof: nothing is offered or removed on its account.

### 21: ELF_SAVE

No request or reply payload. Writes the ELF received over the file in this copy's `argv[0]`, which must be on a USB drive (`mass`) or on the hard disk; otherwise the status is `-EPERM`. OPL starts an app on the hard disk with an `argv[0]` such as `hdd0:+OPL:pfs0:APPS/Loadout-Bay/loadout-bay.elf`: the partition, then the path on it. wLaunchELF's ELFs on the hard disk start through ps2sdk's loader, which puts the partition and the path together with no colon between: `hdd0:__commonpfs0:/loadout-bay.elf`, where `pfs` and its digits end the partition's name. Loadout Bay mounts that partition to save there, and to read `loadout-bay.cfg` beside the ELF when it starts. The ELF goes to `<file>.part` first and is read back and compared (`-EIO` when it differs). Then the old file becomes `<file>.bak`, replacing an older `.bak`, and `<file>.part` takes the file's name. If that last rename fails, the old file gets its name back. Where there is no room for the new file beside the two others, the older `.bak` goes first, since 0.12.0-dev.353 only where the free room and the `.bak`'s own, in whole clusters or zones, hold the new file: where they don't, the status is `-ENOSPC` and the `.bak` stays (before, it went for nothing); where either can't be read, it stays too and the status is that error, such as `-ENODEV` with the stick out. Since 0.12.0-dev.353 a `.bak` is deleted only while the file itself is there to take its place: where a save cut between the two renames left only the `.bak`, it stays until, and after, the new file has its name. An older `.part` or `.bak` that can't be deleted ends the save with nothing changed. Without an ELF sent the status is `-ENOENT`; a partial one gets `-EINVAL`, one the loader cannot place `-ENOEXEC`. A save on a full stick whose FAT is big may take minutes, as the stick's driver reads the whole FAT for a free place and to count the free room: Loadout waits up to 10 minutes for the reply (since 0.12.0-dev.353; before, 30 seconds, after which it said that the save had failed while the PS2 went on with it).

Since 0.12.0 the file must also be Loadout Bay's own, and the guard (see [Paths and the guard](#paths-and-the-guard)) must not call it Never; otherwise the status is `-EPERM` and nothing is written:

- Its name is `loadout-bay.elf`, in any case, or it is directly in Loadout Bay's folder in OPL's partition (`APPS/Loadout-Bay`, or `OPL/APPS/Loadout-Bay` in a partition whose name doesn't start with `+`). On a USB drive, `argv[0]` must start with `mass:` or `mass0:`, and is judged as the `mass0:/…` path.
- The guard's boot rules don't call it Never: it is not in a place a PS2 starts from, and no launcher's settings load it as a driver. Confirm needs no yes here: a launcher may start Loadout Bay's own file (as its own launcher entry does), and every ELF is Confirm when Loadout Bay couldn't read a launcher's settings file, but the new copy has already started and the old file stays as its `.bak`. The rules of the PATH commands alone don't apply here: an APA-Jail disk's other partitions, Loadout Bay's own folder in OPL's partition (which only `ELF_SAVE` writes), the question about Loadout Bay's own file and the `loadout-bay.cfg` beside it, and the question while OPL's partition can't be known. Since 0.12.0-dev.255 a Loadout Bay in a partition whose name starts with `__`, but `__common` (in that very case since 0.12.0-dev.256), gets `-EPERM`: the guard calls those partitions Never.

The console's setup is found for this as for a PATH command, so `ELF_SAVE` gets `-EBUSY` while an install is open, which a copy just started never has; on the USB stick `-EBUSY` tells the two names a cut rename leaves (see [the stick's driver](#paths-and-the-guard)), nothing written, and Loadout says so. A Loadout Bay started from `__common` gets `-EBUSY`, nothing written, while a cut change of [OPL's partition](#opls-partition) isn't settled, and so does one started from the partition that settle would remove, or may (since 0.12.0-dev.353). On a USB drive it looks at the stick's mark first (since 0.12.0-dev.265; see [The USB stick's mark](#paths-and-the-guard)): a stick swapped since the connection's first look at it gets `-ESTALE`, and none `-ENODEV`, nothing written. Since 0.12.0-dev.353 a failure there is told by the stick's driver's own error as the PATH commands tell theirs, so one that refuses writes gets `-EIO` (before, FatFs's own number, `-1` of a failed write, which reads as `-EPERM`), a folder that takes no more names `-ENOSPC`, and a `.bak` marked read-only `-EACCES`, without a reason.

### Paths and the guard

Commands 27 to 36 and 39 to 46, and 47 to 50 ([OPL's partition](#opls-partition)), new in 0.12.0 without a new protocol version, read and change files on the console by path (36, `PATH_TREE`, since 0.12.0-dev.132; 39, `PATH_SETINFO`, since 0.12.0-dev.136; 40, `PATH_BROWSE`, and 41, `PATH_CLASSES`, since 0.12.0-dev.257; 42, `PLACE_SPACE`, since 0.12.0-dev.265; 43, `PART_LIST`, since 0.12.0-dev.274; 44, `PART_MAKE`, and 45, `PART_REMOVE`, since 0.12.0-dev.276; 46, `PART_REPAIR`, since 0.12.0-dev.280). An older Loadout Bay answers them `-ENOSYS`, which tells Loadout it needs a newer one. The never-brick guard lives in Loadout Bay, so no client, old, broken or hand-made, can get past it.

**Paths** are text: `hdd0:<partition>/<path>`, such as `hdd0:+OPL/APPS/wLaunchELF/BOOT.ELF`, `mc0:/<path>` and `mc1:/<path>` on the memory cards in slots 1 and 2, and `mass0:/<path>` on the USB stick. The device may be in any case. Each segment between the `/` is 1 to 64 letters, digits, spaces, `_`, `.`, `-`, `+`, `(` or `)`, never `.` or `..`, and never ends in `.` or a space: a USB stick's FAT drops those, so `mass0:/RESCUE.ELF.` would make `RESCUE.ELF` (a name on a memory card may end so, below). Empty segments (`//`, a trailing `/`) are dropped; the whole path is at most 255 bytes. `hdd0:<partition>` alone is the partition's root, and `mc0:/` or `mass0:/` the device's. A partition's name is 1 to 32 bytes and never starts with a space, raw or as `%20` (since 0.12.0-dev.256; before, taken): the disk's driver skips the spaces before a name and ends it at a `,`, so `hdd0: __system` would be `__system` under another name. Anything else gets `-EINVAL`. The guard matches names in any case, but PFS and memory cards tell cases apart, so what a path in another case than a protected file's goes to is under "The spelling" below; OPL's partition is used by its own name in any case.

**Every name usable** (since 0.12.0-dev.130; an older Loadout Bay answers a path with a `%` `-EINVAL`). A segment may also carry any byte of a name already on the console as `%XX`, two hex digits in either case. Loadout sends every byte outside letters, digits, space and `_ . - + ( )` that way, `%` itself included, with upper-case hex, so `BASLUS-21005KINGDOM#2` is `BASLUS-21005KINGDOM%232`. No path inside the rules above holds a `%`, so each means what it meant.

- **Existing names.** In `PATH_LIST`, `PATH_CLASS`, `PATH_READ`, `PATH_DELETE`, `PATH_TREE`, `PATH_SETINFO`, `PATH_RENAME`'s old path, and the folders above the last segment of `PATH_WRITE`, `PATH_COMMIT`, `PATH_MKDIR` and `PATH_RENAME`'s new path, a segment decodes to 1 to 255 bytes (a partition's to at most 32, without a `,`, which the disk's driver reads as the start of a password, and without a space first, which it skips, either naming another partition; a name on a memory card still has at most 31, `-ENAMETOOLONG`), with no NUL (`%00`) and no `/` (`%2F`), never `.` or `..`, and never ending in `.` or a space. Only on a memory card may it end in a `.` or a space, escaped or not, such as `mc0:/BASLUS-20062GTA30000/1 %27THE EXCHANGE%27...`, as GTA III's saves do: the card's driver keeps a name's bytes, where a USB stick's FAT drops its end (since 0.12.0-dev.142; before, `-EINVAL`). There too a name of nothing but dots and spaces, such as `...`, `. ` or `.. ` (escaped or not), gets `-EINVAL`, as it would be `.` or `..`, or no name, if the card's driver dropped what a name ends in (since 0.12.0-dev.146; dev.142 to dev.145 refused only `.` and `..`). On a memory card or the USB stick it also holds none of `? * " < > | \` and no byte below 0x20, which their drivers read as patterns or refuse. A `:` (`%3A`) is refused on the USB stick, whose FAT can't hold it, but taken inside a name on a memory card, such as `mc0:/BESLES-54135GTA30001/1%3A The Sicilian Gambit`: the card's driver keeps it, as games make such files, and the device's own `:` comes before the first `/` (since 0.12.0-dev.234; before, `-EINVAL`). Unescaped, a `:` is no part of a name on any device. The whole path, escaped, is at most 255 bytes. Anything else, and a `%` without two hex digits after it, gets `-EINVAL`.
- **Names Loadout Bay makes** keep the rules above: the last segment of `PATH_WRITE`, `PATH_COMMIT`, `PATH_MKDIR` and `PATH_RENAME`'s new path holds no `%` and has at most 64 bytes (`-EINVAL`), so Loadout Bay never makes a name a driver would change. On a memory card, whose driver keeps a name's bytes as they are, the last segment of `PATH_MKDIR` and of `PATH_WRITE` and `PATH_COMMIT` with the new card file flag may also carry `%XX`, as real saves have such names (since 0.12.0-dev.137; before, `-EINVAL`): the name decodes to 1 to 31 bytes (`-ENAMETOOLONG` past that) with none of `? * " < > | \` and no byte below 0x20 (a `:` is taken since 0.12.0-dev.234), never of nothing but dots and spaces (`-EINVAL`: `.` and `..` always, any other since 0.12.0-dev.146); it may end in `.` or a space (since 0.12.0-dev.142). The guard judges such a name as it judges an existing one outside the segment rules, in each of its forms (below), so a protected name with dots or spaces after it is judged as the protected one; another odd name is judged as its bytes, so a launcher's own odd file (FunTuna's `BOOT/POWEROFF,ELF`) is the launcher's. `PATH_WRITE` and `PATH_COMMIT` without the flag, `PATH_RENAME`'s new path, and every other device keep the rules above.
- **The exact entry.** Before `PATH_READ`, `PATH_DELETE`, `PATH_RENAME` or `PATH_TREE` goes through a path whose last segment is escaped, Loadout Bay finds the entry in its folder's listing whose name is exactly those bytes, and answers `-ENOENT` without one, so a driver that finds a name in any case or folds characters (the stick's FAT) can't take the command to another entry. On the USB stick, every command that goes to the stick so finds every escaped segment of its path, the folders above the last one too (since 0.12.0-dev.142): its driver also finds a long name by its FAT short name, so `mass0:/APPS/WLAUNC%7E1/BOOT.ELF` would reach `wLaunchELF/BOOT.ELF`, a launcher's program, under a name the guard doesn't know. A name the listing itself shows as a short one, as the stick's driver does where its code page can't hold the long one, is found by those bytes. `PATH_CLASS` goes to no device, and judges the path as it is written.
- **The spelling.** A command goes to the names its path gives, with an escape or without, but OPL's partition always takes its own name (since 0.12.0-dev.131). The guard matches a launcher's settings file (Confirm even in a folder that is Never) and a file a launcher starts in any case. What that means where the names differ only in case, since 0.12.0-dev.292:
  - **On the hard disk and on a memory card**, which tell cases apart, `boot.elf` is another file than a launcher's `BOOT.ELF`, and `APPS/opl/BOOT.ELF` than its `APPS/OPL/BOOT.ELF`, whether it is there yet or not. It is judged as the launcher's (Confirm), but every command acts on the one named: a write makes it or replaces it beside the launcher's file, which stays, and it is read back under that name. A folder in another case that isn't there gets `-ENOENT`, as any folder.
  - **There, a launcher's settings file's name in another case**, its folder's or its partition's case too, gets `-EINVAL` from every command that makes or changes something (`PATH_CLASS`, `PATH_WRITE`, `PATH_COMMIT`, `PATH_MKDIR`, `PATH_DELETE`, `PATH_RENAME` for either name, `PATH_SETINFO`), whether it is there or not: on an icon-exploit card, whose `BOOT` folder is Never, `mc0:/BOOT/funtuna.cnf` or `mc0:/boot/FUNTUNA.CNF` would otherwise be judged as FunTuna's `BOOT/FUNTUNA.CNF` and make another file. `PATH_CLASSES` answers Never for it, with a reason, and so does `PATH_BROWSE` for one that is there (since 0.12.0-dev.300; before, Confirm, though every change was refused). `PATH_LIST`, `PATH_READ` and `PATH_TREE` read it.
  - **On the USB stick** both are one file. A command that makes what its path names (`PATH_WRITE`, `PATH_COMMIT`, `PATH_MKDIR`) takes the launcher's file's spelling, so the file is replaced under that name and kept as that name's `.bak`; the others keep the name given.
  - Before, `PATH_WRITE`, `PATH_COMMIT` and `PATH_MKDIR` of such a path without an escape went to the launcher's file (until dev.289 every command did; in dev.290 and dev.291 a write went to the file named only where it was there already), so a new `boot.elf` replaced the launcher's `BOOT.ELF`, kept as its `.bak`, and wasn't found under its own name after. A change through a path with an escape that matched any of these files only in another case got `-EINVAL`, on the USB stick too.
- **Upper and lower case.** The hard disk's file system (PFS) compares the bytes of a name, as PCSX2 showed on 0.12.0-dev.290, and so does a memory card's driver (read in ps2sdk's mcman and in the BIOS's own MCMAN, v1.60, which looks a name up with `strncmp`), so `boot.elf` and `BOOT.ELF` are two files there; the USB stick's FAT finds a name in any case, so there they are one. Loadout Bay's commands go by that, while its guard matches a protected name in any case everywhere, which only protects more.

**Memory cards and the USB stick** are read and changed since 0.12.0-dev.37, as the hard disk is, through the drivers Loadout Bay already loads (the BIOS's own memory card driver, and the USB stick's FAT driver); an older Loadout Bay answers `-ENOTSUP` for them. A command on a memory card finds the card first: with no card in the slot, an unformatted one or one that isn't a PS2 memory card, it gets `-ENODEV`, and so does a command on the USB stick when none is plugged in, or when the stick's drivers didn't load. Since 0.12.0-dev.259 Loadout Bay loads them after the network adapter's, the hard disk's and PFS's, unless it was started from the stick, where it reads `loadout-bay.cfg`, and goes on without them when one doesn't load, where it stopped before. The card's driver may tell an unformatted card only at its first look after the card is put in, so Loadout Bay keeps that for each slot while it runs (since 0.12.0-dev.134; before, a later look took such a card as formatted), and a command that meets one through the driver's own "not formatted" gets `-ENODEV` too (since 0.12.0-dev.135; before, `-ENOENT`). A name on a memory card has at most 31 bytes (`-ENAMETOOLONG`): the card keeps 32 and cuts a longer one short.

**The USB stick's driver** is, since 0.12.0-dev.262, ps2sdk's FAT driver with FatFs built by Loadout Bay itself (`ps2/third_party/ps2sdk-bdmfs-fatfs`, whose README lists its changes), in place of ps2sdk's own `bdmfs_fatfs`:

- **Names are UTF-8**, as a PC wrote them: `Pokémon` lists as its bytes, `mass0:/APPS/Pok%C3%A9mon`, where ps2sdk's driver, built for code page 869, gave its FAT short name, such as `POKMO~1`. A letter outside ASCII takes 6 (2 bytes) or 9 (3 bytes) of a path's 255 escaped bytes, so a path at the stick's root holds about 41 Cyrillic or 27 Japanese letters; a longer one is left out of `PATH_BROWSE` and `PATH_TREE`, where the short name listed before worked. A name of more than 255 bytes lists under its short name. A path on the stick whose names aren't valid UTF-8 names nothing there: `-ENOENT`, before anything is read (the driver's own answer would read as no stick).
- **One read error is one command's (since 0.12.0-dev.333).** ps2sdk's PFS driver keeps the first failed read of a folder, of a file's inode or of its list of blocks in the partition's mount, and answers everything there with it until the partition is unmounted: one bad sector made every other file and folder of the partition look bad, for as long as the connection lasted. Loadout Bay now unmounts the partition after a command that answers `-EIO`, and after a read that came short for such an error, and the next command mounts it again. Since 0.12.0-dev.353 also after any other error the partition keeps: a folder entry or list of blocks that points outside the partition answers `-ENXIO`, or `-EINVAL` near its start, and a file whose way can't be read `-ENOENT`. As a wrong request answers the last two as well, Loadout Bay asks the partition: with an error kept, a look at its top folder fails. With an older Loadout Bay only a new connection does that. A bad sector in a file's own bytes was never kept.
- **A read error in a folder is an error.** A folder's listing that fails part-way gives the driver's error (`-EIO` for a disk error), where ps2sdk's driver gave the folder's end, so a listing that failed part-way looked whole. So `PATH_LIST`, `PATH_BROWSE`, `PATH_TREE` and a folder's `PATH_DELETE` answer `-EIO` then (a folder's delete before it deletes anything: it reads the whole folder to judge it first), and the setup found on such a stick is unparsed (`config_unparsed=1`), as a launcher's file may be among what wasn't read. The driver gives a file's read and write errors too, but fileXio turns them into the count done before them: a file's read that fails part-way still answers a shorter read (`PATH_READ`'s status is not negative), which Loadout asks again from where it ended (since 0.12.0-dev.271), ends with a read error when that ask comes short too (since 0.12.0-dev.272), reads once more and never takes for the file. A write that fails reads as one written short, as on a full stick; since 0.12.0-dev.353 the driver then fails the file's close with that error, and Loadout Bay answers a short write by what its close says: `-ENOSPC` only where the close works, else the stick's error (`-EIO`). Before, a stick taken out in the middle of a write was told as a full one.
- **A stick pulled with a file or folder open** no longer keeps one of the driver's 128 file or 16 folder slots taken until Loadout Bay restarts.
- **A rename cut on the stick.** FatFs renames in two writes, the new name first: a PS2 that goes off between them leaves both names on one cluster chain, one content. Deleting either would free the other's clusters, so a `PATH_DELETE` of a file whose first cluster is also that of the same name with or without `.part` or `.bak` gets `-EBUSY` and nothing is deleted; so does a `PATH_WRITE` whose first chunk would delete such an older `.part`, and a `PATH_COMMIT` or a delete that keeps such a file as `.bak`, which would delete its older `.bak` first. Since 0.12.0-dev.263 also: a `PATH_COMMIT` of such a `.part` that isn't this connection's transfer, of 0 bytes (which makes an empty `.part` in its place) or of another size (which deletes it, `-EPIPE`), gets `-EBUSY`, and a commit whose swap is refused so keeps its `.part`; a `PATH_WRITE` chunk that goes on with such a `.part` and fails leaves it as it is; and a folder's `PATH_DELETE` that finds such a pair anywhere inside gets `-EBUSY` before it deletes anything, with or without files it keeps (it would delete one name and keep the other, or delete both, which FatFs's exFAT answers with an error half-way, `-EIO`). A look at a file's chain that fails gives its error, nothing deleted. `ELF_SAVE` on the stick gets `-EBUSY`, nothing written, when the saved Loadout Bay's `.part` or `.bak` is on its chain. Since 0.12.0-dev.264 also: a `PATH_RENAME` of either name of such a pair gets `-EBUSY`, nothing renamed, as the names would no longer tell the pair and a later delete would free the other's clusters; a name that itself ends in `.part` or `.bak` is looked at with its own `.part` and `.bak` too (`save.bak` with `save.bak.part`, a commit of `save.bak` cut), and so is the older `.bak` a keep deletes; and a `PATH_WRITE` chunk past offset 0 goes only into the connection's own `.part` (see `PATH_WRITE`), so no client grows a kept file's chain. A twin whose name would be longer than FatFs's 255 letters can't be there and isn't looked for (dev.262 and dev.263 refused a delete or a keep of a file whose name, not ending in `.part` or `.bak`, has 251 letters or more, as if no stick were there). A file of 0 bytes has no chain, and a pair of two unrelated names, which a `PATH_RENAME` to a name of its own leaves when it is cut the same way, isn't found: Loadout keeps its record of such a rename open and changes neither name until the stick was checked (since 0.12.0-dev.307). Loadout itself, when it puts Loadout Bay on a stick in the PC (since 0.12.0-dev.360), writes to `loadout-bay.elf.tmp`, never to the PS2's `.part`, and copies nothing when the `.bak` or `.tmp` it would replace starts on the cluster of a file that stays.
- **Started from a folder of the stick whose name has letters outside ASCII**, by a launcher whose stick driver gives names in code page 869 (as ps2sdk's own did), Loadout Bay gets its start path in that code page, where its own driver names the folder in UTF-8: once the stick is there and the path converted opens (and the path as given doesn't), the converted one is its start path (since 0.12.0-dev.263), so `loadout-bay.cfg` is read and saved beside it and the way back reads the saved copy by it. The copies it starts, the saved one by the way back and a new one by `ELF_RUN`, get the path as the launcher gave it (since 0.12.0-dev.264; dev.263 gave them the converted one, which a saved Loadout Bay older than 0.12.0-dev.262 can't open, so it came up on its default settings), and a newer one settles it itself. Before, `loadout-bay.cfg` was looked for once more by the path converted and saved there, whatever was there. (`ELF_SAVE` refuses such a path either way: its names aren't the guard's.)
- **A path longer than fileXio carries whole.** libfileXio copies a path into a request of 512 bytes, so the driver gets a longer one cut short, and a cut one may spell another entry's name. A folder walk (a folder's `PATH_DELETE`, `PATH_RENAME`, `PATH_SETINFO` and `PATH_TREE`) refuses a place whose path, with the `.part` or `.bak` the walk's look at twins and a keep add to it, would pass 511 bytes, `-ENAMETOOLONG` (since 0.12.0-dev.265; before, it walked paths of up to 1,023 bytes); a folder's delete and rename judge the whole folder first, so they change nothing then. Such places are past what the PATH commands' 255 bytes name anyway.
- **A launcher's settings that name a stick path in code page 869**, bytes that aren't UTF-8, as tools write them for the launchers' driver, are read with the path converted to UTF-8 (since 0.12.0-dev.263), so a file a launcher starts or a driver it loads from a folder with letters outside ASCII keeps its class; before, such a settings file was unparsed. The guard matches such a path as FatFs finds a name, by each letter's capital (`ff_wtoupper`), Greek letters too, so the launcher's `ΕΛ` is the stick's `ελ` (since 0.12.0-dev.264; dev.263 matched Greek letters only in the stick's own capitals, and left the file in other capitals Free). A launcher's FatFs finds a name by its FAT short name too, whose code page 869 capitals differ in three letters, so the guard also takes `ΐ` as `Ί` and `ΰ` as `Ύ`, and `π`, `Π` and U+0A30, which FatFs reads code page 869's byte 0xC6 as, the byte a short name keeps `π` in, as one letter (since 0.12.0-dev.265): it only matches more. A stick path in valid UTF-8, which the launchers' driver would read as other letters, and a memory card's or the hard disk's path with such bytes still leave the file unparsed.

**The setup.** At the first PATH command or `CONSOLE_INFO` of a connection, Loadout Bay finds how the console starts, reading only: ROMVER, whether the disk is APA-Jail, the launchers' files in `__system` and `__sysconf` (mounted read-only), on both memory cards and on the USB stick, the settings files among them and what those start and load, OPL's partition (found as for the file commands), and the file Loadout Bay was started from (`bay`). OPL's partition can't be known for sure when `__common` is on the disk and doesn't mount, or its `OPL/conf_hdd.cfg` is there and doesn't open, can't be read or is read short (or is longer than the 511 bytes Loadout Bay reads), or the way to it can't be read, which the disk's driver tells as "no such file" (since 0.12.0-dev.357; before, `PART_REMOVE` could take OPL's own partition then), or names a partition Loadout Bay won't use: one whose name it refuses, or one the guard never changes (since 0.12.0-dev.255; the guard then asks first, below); also when the file, read as OPL reads it, names no partition (an empty file too: OPL then uses none), or OPL's own reading of it isn't sure (since 0.12.0-dev.256; see [OPL's files](#opls-files)). A launcher's value on the hard disk is read as the disk's driver reads it when the launcher mounts the partition, without the spaces before the partition's name, so `hdd0: +MEDIA:pfs:/DRV/x.irx` is a driver in `+MEDIA` (since 0.12.0-dev.256). On a memory card a launcher's folder or file is also found under its name with dots or spaces after it, such as `SYS-CONF ` or `BAEXEC-SYSTEM.`, and taken as under the plain name, as the guard judges a card's names in that form too (since 0.12.0-dev.146). It keeps the setup until the connection ends, so a memory card or USB stick changed meanwhile is seen at the next connection (after a `CARD_FORMAT`, at the next command). While an install is open and the setup isn't known yet, the commands get `-EBUSY`.

**The USB stick's mark** (since 0.12.0-dev.265). Loadout Bay notes the stick in the PS2 by its mark, which its driver gives without counting anything (`0x4C02`, `ps2/third_party/ps2sdk-bdmfs-fatfs/include/loadout-fatfs.h`): the FAT's clusters, the bytes in a cluster and the volume's serial number, which a PC's format writes (Windows' `vol` shows it). The connection's first look, as the setup is found, is the baseline; the setup looks again once it is found, every command that changes something on the stick (`PATH_WRITE`, `PATH_COMMIT`, `PATH_MKDIR`, `PATH_DELETE`, a delete that keeps a file as `.bak`, `PATH_RENAME` and its new name, and `ELF_SAVE` of a Loadout Bay started from the stick) looks again before it touches it, and so do `PATH_BROWSE` and `PLACE_SPACE` there, and the connection's end before it deletes a `.part` the connection left. Another mark after the baseline, another stick or a stick where there was none, is the stick's swap sign: every change on the stick gets `-ESTALE` until the connection ends, whatever later looks find, and the `.part` is left; reads go on, with the mark of the stick there. A stick taken out is no swap: every command answers `-ENODEV` then, and the same stick put back is the same mark. A baseline that can't be read sets the sign, as nothing then tells the stick is the one the setup was read from; a later look that fails is that command's error. Loadout reads the stick again on a new connection, and compares the mark `PATH_BROWSE` gives with the one it read.

**A memory card swapped meanwhile** (since 0.12.0-dev.134). Loadout Bay looks at both slots (libmc's `mcGetInfo` through the BIOS's `MCSERV`) when it finds the setup, before it reads the cards and again once the setup is found (since 0.12.0-dev.142), and at each command on a card and at `CARD_INFO`. The card's driver tells that another card was put in once, to whichever look or file operation comes first after it, so Loadout Bay takes it from all of them (since 0.12.0-dev.135): a look that finds a formatted card put in, an unformatted card where a formatted card or none was, or a card where there was none; any read or change on the card, the setup's own reads included, that answers the driver's "another card" (its -1); a read of the setup's inside a card that says no card is there (the driver's -10 to -14), or an open there that says a folder or file the card's listing just showed isn't there (its -4; both since 0.12.0-dev.142); a look that fails as the setup is found, which leaves the slot's card unknown (since 0.12.0-dev.142); and a `CARD_FORMAT` listing that shows the card isn't the unformatted one the slot held. A look that answers "unformatted" again where the slot held an unformatted card is no swap, as the driver may answer so at every look of such a card (two unformatted cards hold nothing to tell apart), and any other look that fails says nothing. Any other answer to the setup's reads of a card gives no sign either: a damaged card's, such as a page that can't be read (-21), the repair of a cut write (-42 to -48) or a bad folder cluster (-70, -71), and "nothing there" from a folder's or a file's read rather than its open, come from the same card, whose read fails as before and leaves the setup unparsed (since 0.12.0-dev.146; dev.142 to dev.145 took every answer from -10 down, and a read's -4, as the sign, so such a card refused every change). That slot then has the swap sign, which `CARD_INFO` shows, and from then until the connection ends every command that would change something on that card (`PATH_WRITE`, `PATH_COMMIT`, `PATH_MKDIR`, `PATH_DELETE`, `PATH_RENAME`, `PATH_SETINFO`, `CARD_FORMAT`) gets `-ESTALE`, as what Loadout read, and the setup, may be the other card's; the operation that met the driver's "another card" gets `-ESTALE` itself, and so does the command that changes something and whose finding of the setup set the sign (a connection's first, since 0.12.0-dev.142; before, it went on). It is checked again before a commit, a delete kept as `.bak` or a rename changes anything there, and a chunk or commit refused so deletes no `.part`, or new card file, either. Loadout reads the card again on a new connection. Reading is never refused, and a card taken out gets `-ENODEV`, as before. The connection's end leaves a `.part`, or a new card file, of this connection's on a swapped card, as the file of that name there is another card's; a new card file is left so whatever ends its transfer, also the start of another one on the other slot, as Loadout Bay looks at the file's own slot first (since 0.12.0-dev.142). What the sign can't see is a swap the driver never tells, such as one whose "another card" an operation of the driver's own took without answering it.

**Classes.** Every change is judged before anything touches the disk. Reading is never refused.

- **Never**, refused with `-EACCES` whatever the flags say: the disk's `__mbr`, `__system` and `__sysconf` (apart from the launcher settings files found there), every other partition whose name starts with `__` but `__common` in that very case (`__net`, `__contents`, `__linux.*` and POPStarter's `__.POPS*` among them; since 0.12.0-dev.255, before those alone; the disk's driver tells `__COMMON` from `__common`, and since 0.12.0-dev.256 it is Never too), and HDD-OSD's games and apps (`PP.*`); `__common/OPL/conf_hdd.cfg`, through which OPL finds its partition, whichever partition OPL uses, and a delete or rename of the `OPL` folder that holds it, or of `__common` itself (since 0.12.0-dev.255); Loadout's record of OPL's partition beside it (`loadout-opl.cfg`, its `.part` and `.bak`; since 0.12.0-dev.344 the lost setting `conf_hdd.cfg.lost` too, since 0.12.0-dev.346 `conf_hdd.cfg.lost2` to `.lost9` and `loadout-opl.cfg.end` at `__common`'s root, and since 0.12.0-dev.350 `conf_hdd.cfg.part`, OPL's setting on its way), and the marks `loadout-move.cfg` (since 0.12.0-dev.341) and `loadout-move-whole.cfg` (since 0.12.0-dev.346) at any partition's root; Loadout Bay's own folder in OPL's partition (`APPS/Loadout-Bay` and `OPL/APPS/Loadout-Bay`), which only `ELF_SAVE` writes; every driver a launcher's settings load. On memory cards: the folders a PS2 starts from (`B?EXEC-SYSTEM`, `B?EXEC-DVDPLAYER`, `B?DATA-SYSTEM`, and the icon-exploit folders `OPENTUNA`, `FORTUNA`, `BXEXEC-OPENTUNA`, `BXEXEC-FUNTUNA`), FreeMcBoot's drivers, programs (`.ELF`) and `.dat` files in `SYS-CONF`, OSDMenu's `SYS-CONF/osdsys.bin`, PS2BBL's drivers (`PS2BBL/*.IRX`), the `BOOT` folder of a card with an icon exploit or with ProtoPwn's `BIEXEC-SYSTEM/OSBROWS`, `BOOT/BOOT.ELF` on a card with a system-update folder (a `B?EXEC-SYSTEM`, from which DEV1 modchips and LoadBOOTer start that file), and a delete of its `BOOT` folder there, `APPS/ULE.ELF` and `APPS/OPNPS2LD.ELF` on a card with the original OpenTuna's `OPENTUNA` folder (its payload starts one of them), and, on a card that holds a FreeMcBoot multi-install (found by its `SYS-CONF/FMCBUINST.dat` or `uninstall.dat`), FreeMcBoot's own folders whole (every `B?EXEC-*`, `B?DATA-SYSTEM`, `SYS-CONF` with its launcher settings file, `BOOT` and `APPS`), the card's root itself and the files there, OPL's settings files in its `OPL` folder, and a delete of that folder; the saves on such a card change as on any card (since 0.12.0-dev.230; before, every change on it was Never). A place at that card's root is judged as a save's folder, which may be made, deleted or get its times set, but for `PATH_RENAME`, as a card renames only files: `PATH_WRITE`, `PATH_COMMIT` and `PATH_CLASS` judge a file there, and `PATH_DELETE`, `PATH_SETINFO` and `PATH_TREE` do once they find one, whatever the flags say; a copy-protected save's folder there is a folder (since 0.12.0-dev.230), which loses its protection and is deleted as on any card. On the USB stick: `RESCUE.ELF`, `PS2BBL/CONFIG.INI`, `FREEMCB.CNF`, `FREEHDB.CNF` and `FUNTUNA.CNF`, unless one is a launcher settings file found there, with the reason "The PS2 would start from this file on a USB stick, so Loadout doesn't make it." for a write, `PATH_MKDIR` or a rename onto one, and "The PS2 can start from this file on a USB stick, so Loadout leaves it as it is." for a delete or a rename of one (since 0.12.0-dev.255; before, the first for all). On an APA-Jail disk also every partition but OPL's, apart from the launcher settings files found, with the reason "This hard disk is shared with a PC's partitions, as PSBBN sets it up, so Loadout changes files only in OPL's partition." Before 0.12.0-dev.255 every partition but OPL's was Never on any disk, with the reason "Loadout can't change this place yet."
- **Confirm**, refused with `-ECANCELED` unless the request carries the confirmed flag: the launcher settings files found, OPL's settings files (`conf_*.cfg`) where OPL keeps them, beside its folders in its partition, in `OPL` on a memory card and at the root of the USB stick (there since 0.12.0-dev.70: an older Loadout Bay takes them as Free), any file a launcher starts, every `.ELF`, `.KELF`, `.XLF` and `.IRX` file when a launcher settings file couldn't be read (the KELFs since 0.12.0-dev.256: PS2BBL's `$RUNKELF:` starts one, and HDD-OSD's own is `OSDSYS_A.XLF`), the file Loadout Bay was started from (`bay`) and the `loadout-bay.cfg` beside it, wherever they are (in Loadout Bay's own folder in OPL's partition they stay Never), and a delete or rename of a folder that holds them (since 0.12.0-dev.255), every change in a partition but OPL's while OPL's partition can't be known for sure (see the setup above), with the reason "Loadout couldn't read which partition OPL uses, so this partition might be OPL's." (since 0.12.0-dev.255), deleting anything in OPL's partition outside an app's folder (`APPS/<name>`, or `OPL/APPS/<name>` in a partition whose name doesn't start with `+`), and every other change on a memory card, with the reason "Loadout asks before it changes a memory card."
- **Free**: everything else on the hard disk (since 0.12.0-dev.255; before, in OPL's partition alone) and on the USB stick.

Deleting or renaming a folder takes the strictest class of everything in it, and renaming one also that of each place its contents would move to; a Never anywhere refuses the command before anything changes. A file a change makes beside another, its `<name>.part` or `<name>.bak`, takes the class a launcher's settings give that name too. A name outside the segment rules, as another tool may leave it, at a path's end (escaped) or inside a folder a change takes along, is judged in each of these forms, and the strictest class wins: as its bytes (a launcher's settings may name a file with a character a FAT long name may hold, as FunTuna's `POWEROFF,ELF`); with `_` for each byte a path can't have, a name over 64 bytes cut to its last 64; and on the USB stick also with each such character (a UTF-8 sequence, or a byte that isn't one) standing for any one character, as the stick's FAT folds case and characters in a long name, so `mass0:/r%C3%A9scue.elf` is judged as `RESCUE.ELF`; and on a memory card, when a name ends in `.` or a space, also without those at each name's end (since 0.12.0-dev.142), so `mc0:/BAEXEC-SYSTEM./x` is judged as `BAEXEC-SYSTEM/x`, though the card's driver takes it for another name. A path too long to judge is Confirm.

Both refusals have a 128-byte reply payload: a short reason in plain English, NUL-padded, such as "The PS2's start-up menu starts this file.", which Loadout shows in its warning. Loadout sets the confirmed flag only after the user said yes to that warning, or to finish a write the user said yes to: the next Connect sets the times of a save written whole before a cut came, on the card that write went to.

**Requests.** Every PATH request starts with these 260 bytes, then the command's own fields; a request of another size gets `-EINVAL`:

| Offset | Size | Field |
|---|---|---|
| 0 | 4 | flags: bit 0, confirmed, is a yes from the user to a Confirm change; bit 1, new card file, is `PATH_WRITE`'s and `PATH_COMMIT`'s own (since 0.12.0-dev.136); bit 2, all names, is `PATH_LIST`'s own (since 0.12.0-dev.130); bits 3 and 4, steps and go on, are `PATH_DELETE`'s own (since 0.12.0-dev.300); bit 5, cut copy, is `PATH_COMMIT`'s own (since 0.12.0-dev.376). A bit the command doesn't take gets `-EINVAL`. |
| 4 | 256 | path, NUL-padded; a field without a NUL gets `-EINVAL` |

**Writing safely.** A write goes to `<name>.part`, never into the file itself; only a new file on a memory card written with the new card file flag (see `PATH_WRITE`) goes straight to its name, and is removed as a `.part` is when its write doesn't end in its commit. The commit checks its size, flushes the partition, keeps the old file as `<name>.bak` (one generation: an older `.bak` goes), renames `<name>.part` to the name, and flushes again. A failed or short write deletes the `.part`. A commit that fails deletes the `.part`, after a failure before anything changed, once the old file got its name back, and for a new file (with no old one) always, so a transfer that can't be committed takes no room. Only when an old file lost its name and even its way back failed, so the name is missing, does the `.part` (the new file) stay beside the `.bak` (the old one), so neither is lost (since 0.12.0-dev.133; before, the `.part` went there too). The connection's end leaves such a `.part`, and the next write of that name starts it again. Deleting a Confirm file keeps it as `<name>.bak` too. A partition stays mounted between commands, and the connection's end unmounts it with everything flushed, so a PS2 switched off between connections leaves a clean file system. The memory cards' driver writes a file's last bytes when it closes it, and the stick's FAT at each close and change of name, so they need no flush.

The `.part` that a connection's last `PATH_WRITE` started is that connection's until its commit: `PATH_DELETE` takes it without the confirmed flag, as the write that made it was judged with it, and Loadout Bay deletes it when the connection ends without the commit (a transfer cancelled or cut short), as it would only take room.

**Memory cards have no rename:** the BIOS's card driver is an older kind of driver, and the I/O manager answers a rename there with its own "not supported". So on a memory card Loadout Bay copies, and checks each copy's size before the original goes:

- A commit first checks that the card has room for the whole change: a copy of the larger of the old file and the new one, in clusters of 1 KiB, and one cluster more for its entry in its folder, with an older `.bak`'s room given back. Without it the commit gets `-ENOSPC`: the file, if there is one, and its `.bak` stay as they were, and the `.part` is deleted. Then the older `.bak` is deleted, the old file is copied to `<name>.bak` and deleted, `<name>.part` is copied to the name, and the `.part` is deleted. If that last copy fails, the `.bak` is copied back to the name and the `.part` is deleted; if the copy back fails too, both the `.part` and the `.bak` stay, as above. A new file whose copy fails leaves no name, and its `.part` is deleted.
- From the old file's delete until the new one's copy is whole, a PS2 switched off leaves the name missing or half-written, with `<name>.part` (the new file) and `<name>.bak` (the old one) whole. Restoring the `.bak` (writing it over the name) puts the old file back. That commit has the cut copy flag where the card has room for it (see `PATH_COMMIT`), as without it what the cut left at the name, often 0 bytes, would be kept as the `.bak` in place of the whole one.
- A Confirm file deleted is copied to its `.bak`, and a file renamed is copied to its new name, each once the card has room for the copy (`-ENOSPC` otherwise, with nothing changed). A folder isn't renamed on a card (`-ENOTSUP`).

Common statuses: `-EINVAL`, `-ENOTSUP`, `-ENODEV` (no usable hard disk, no formatted PS2 memory card in the slot, or no USB stick), `-ESTALE` (a change to a memory card whose slot has the swap sign: another card put in while the setup was found or since, or a look at the slot that failed as it was found; and since 0.12.0-dev.265 a change on a USB stick with the swap sign, above), `-EBUSY` (an install is open, or a change on the USB stick meets a rename cut short there, above, or one in `__common` a cut change of [OPL's partition](#opls-partition) that isn't settled, or, since 0.12.0-dev.353, one in the partition that settle would remove), `-ENOENT` (no such partition, file or folder), `-EACCES` and `-ECANCELED` with their reason, and the file system's own errors, such as `-ENOTDIR`. A file system error that would read as `-EACCES` or `-ECANCELED` comes as `-EIO`. The memory cards' driver and the stick's give their own codes, which Loadout Bay turns into these errnos: a card's -4 and the stick's FatFs -4 and -5 as `-ENOENT`, a full card as `-ENOSPC`, the stick's -8 as `-EEXIST`, a cluster, a check or a card that couldn't be read or written (a card's -21, -42 to -47, -49 and -70 to -79, since 0.12.0-dev.353; the first read as "is a folder" before) as `-EIO`, and so every other code of the card's driver since 0.12.0-dev.353 (before, one such as -52 or -54, which a card taken out in the middle of a write gives, came as it was); no card, one that doesn't answer (a card's -10 to -15), an unformatted card (a card's -2) or no stick as `-ENODEV`, and a card's "another card was put in" (its -1) as `-ESTALE`. The stick's -7, "denied", is told by the command that got it (since 0.12.0-dev.353; `-EIO` before): `-ENOSPC` where a file, a folder or a new name has no room for its entry, and for a delete of what is marked read-only `-EACCES` with the reason (`PATH_DELETE`).

### 27: CONSOLE_INFO

No request payload. Reply payload: the setup, as `key=value` lines that end in LF, without a NUL, at most 64 KiB (32 KiB before 0.12.0-dev.62):

| Key | Value |
|---|---|
| `romver` | ROMVER's first 14 characters: version, region, type and date, such as `0220EC20060210`; empty when they can't be read |
| `hdd_boot` | whether the PS2 starts from the hard disk: `1`, `0`, or `unknown`, which this version always says |
| `opl_partition` | OPL's partition, as OPL finds it (`+OPL` until OPL makes it, and also when `conf_hdd.cfg` can't be read or names none, so that `+OPL` alone doesn't prove that OPL uses it: see `opl_setting`); empty without a usable hard disk, or when `conf_hdd.cfg` names one Loadout Bay won't use |
| `opl_free` | the free bytes in it; `0` also when they can't be read |
| `apa_jail` | `1` on an APA-Jail disk, else `0` |
| `apa_limit` | where new partitions must end, in 512-byte sectors (INSTALL_BEGIN): the APA area's end on an APA-Jail disk, at most `268435456` (128 GiB) on a disk Sony's 28-bit software reads; `0` for anywhere, also when that end is at or past the disk's end (since 0.12.0-dev.68). Also `0` on an APA-Jail disk whose area can't be read, where nothing new can be made (`-EFBIG`), so look at `apa_jail` first. Since 0.12.0-dev.62 |
| `apa_past_limit` | `1` when a partition, empty or not, already ends past `apa_limit` (Loadout 0.11 or another tool can have put it there; Loadout Bay moves nothing), else `0`. Since 0.12.0-dev.62 |
| `config_unparsed` | `1` when a launcher settings file couldn't be read, is over 32 KB, isn't in a form Loadout Bay understands, came shorter than its size (a read its device's driver failed; since 0.12.0-dev.239), or more were found than Loadout Bay keeps, or a partition or folder that may hold one, or the hard disk's partition list, couldn't be read to its end, so any `.ELF`, `.KELF`, `.XLF` or `.IRX` might start the PS2 and each needs a yes; else `0`. Also `1` when the `launch` lines don't fit in the reply and are left out (see below). Since 0.12.0-dev.37 |
| `bay` | the file Loadout Bay was started from (its `argv[0]`), such as `hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf` (OPL's Apps tab), `hdd0:__common/loadout-bay.elf` (wLaunchELF), `mass0:/loadout-bay.elf` or `mc0:/APPS/loadout-bay.elf`; empty when it was started from anywhere else (a disc, a PC) or its path has a name the wire form can't carry. A Loadout Bay that Loadout sent with `ELF_RUN` and that runs from memory tells the file of the copy that started it, as that is its `argv[0]`. Since 0.12.0-dev.43 |
| `console_id` | the console's ID, since 0.12.0-dev.136: the drive controller's i.LINK ID, which every PS2 has (libcdvd's `sceCdRI`), as 16 hex digits, else the network adapter's MAC as 12; an ID of only zeros or only `FF` bytes is passed over. Left out when neither can be read. Loadout keeps only its SHA-256, never the ID itself, and logs neither |
| `iop_free` | the largest free block of the IOP's memory as `CONSOLE_INFO` is asked, in bytes, as sysmem's `QueryMaxFreeMemSize` gives it, nothing taken: asked of the USB stick's FAT driver, Loadout's own module on the IOP (`0x4C03` on `mass0:`, with or without a stick), since 0.12.0-dev.266; dev.265 found it by asking the IOP's heap for blocks by halves as each connection's setup was read, which a driver taking memory meanwhile, such as a stick's as it attaches, could find taken. 360 KB on a PS2 with Loadout Bay running, 104 KB once its 256 KB hard disk buffer is taken; PCSX2 gives more. Left out when not known, as when the stick's drivers didn't load. Since 0.12.0-dev.265 |
| `apa_held` | `1` while the hard disk's driver holds a change of the partition list that the disk took only a part of (`-EINPROGRESS`; see "A header the disk refuses in its own place" under [`PART_REMOVE`](#45-part_remove)), as `CONSOLE_INFO` is asked; the disk isn't read for it. Left out when nothing waits. Since 0.12.0-dev.345 |
| `bay_started` | when Loadout Bay started, by the PS2's clock (libcdvd's `sceCdReadClock`): seconds since 2000-01-01 00:00 as the clock keeps it, in Japan's time, read once as it starts. Opaque, compared only with another: a different one means Loadout Bay was started again. Left out when the clock can't be read or says it stopped. Since 0.12.0-dev.136 |
| `bay_start` | how Loadout Bay was started, since 0.12.0-dev.341: `tag` (by Loadout, with a run tag: `ELF_RUN`, or the restart after `OPL_MOVE`), `restarted` (by a Loadout Bay, with none: the way back, `exit=`, and that restart with no PC there), `opl` (from OPL's Apps tab), `launcher` (in the form of a start-up menu's own line, which wLaunchELF's builds of 2018 to 2026 use too), `unknown` (from the USB stick, a memory card, by another wLaunchELF, or in any other form). See [How Loadout Bay was started](#how-loadout-bay-was-started) |
| `opl_move` | how the last change of OPL's partition stands (see [OPL's partition](#opls-partition)), since 0.12.0-dev.339: `none` without one, else `<now>\|<job>\|<from>\|<to>\|<MiB>\|<date>\|<state>\|<why>\|<status>\|<removed>\|<id>`. `<now>` is what its record and `conf_hdd.cfg` say together: `stopped` (cut before the switch), `switched` (cut after it), `ended`, or `elsewhere` (OPL uses another partition than the record says). `<job>` is `move` or `switch`; the MiB are 0 for a switch; the date may be empty; `<state>` is `moving`, `done`, `cancelled` or `failed`; `<why>`, `<status>` and `<removed>` are `OPL_STATUS`' numbers. `unread`, alone, when `__common`, `conf_hdd.cfg` or the record can't be read for sure: then nothing is to be settled or removed. A new change isn't to be offered either, unless this Loadout Bay has `opl_setting` (since 0.12.0-dev.344) and leaves it out: OPL's setting was read then, and the answer to `OPL_MOVE` or `OPL_SWITCH` decides, with a record it can't read kept as `loadout-opl.cfg.bak` and no partition of it touched. Left out, with the next four, without a usable hard disk |
| `opl_setting` | only when OPL's setting, `__common/OPL/conf_hdd.cfg`, names no partition: `lost` when it can be read and holds none, or is gone though Loadout's files beside it tell of one, so the user can choose OPL's partition again ([OPL_SWITCH](#48-opl_switch)); `unread` when it can't be read. Left out otherwise, also where `opl_move` is `unread` for its record alone, or as a cut job doesn't know the setting's text. Since 0.12.0-dev.344 |
| `opl_whole` | only with `elsewhere`: the partition OPL can be switched to, one that was whole. Since 0.12.0-dev.349 the new partition of a move that was cut once its copy was whole, as OPL may have used that one last; before, the one that move left. Since 0.12.0-dev.339 |
| `opl_left` | `<partition>\|<date>`, one line for each partition OPL left, newest first, up to 8, the date empty where it isn't known. One may be gone from the disk. Since 0.12.0-dev.339 |
| `opl_at` | `<partition>\|<first sector>\|<end sector>`: where OPL's partition, and each one in `opl_left` that is on the disk, lies: its first 512-byte sector and the one after its first piece. Left out while `opl_move` is `unread`. Since 0.12.0-dev.339 |
| `launcher` | `<kind>\|<path>`, the kind and the path with a `\|` between, one line per launcher settings file found. The kinds: `fmcb` (FreeMcBoot's `FREEMCB.CNF`, Free HDBoot's `FREEHDB.CNF` on the disk, a memory card or the USB stick, OSDMenu's `OSDMENU.CNF`), `ps2bbl` (PS2BBL's `CONFIG.INI`, its 1.2.0's `PS2BBL/CONFIG.INI` on a memory card, and `PS2BBL.INI`), `osdmbr` (OSDMenu's `OSDMBR.CNF`, which names what the disk starts) and `funtuna` (FunTuna's `FUNTUNA.CNF`, FreeMcBoot 1.8's format, read by the same rules since 0.12.0-dev.62) |
| `launch` | a file a launcher starts, one line each: one named with `mc?:` is told for each card, and one on the USB stick as `mass0:/…` however the settings name it (`mass:`, `mass0:`, and OSDMenu's `usb:`, `usb0:`, `usb?:` and `mass?:`). A file in a place that is Never whatever else is found isn't told, as nothing changes it anyway: the disk's system and game partitions, a memory card's boot folders (such as `B?DATA-SYSTEM`, which FreeMcBoot's and Free HDBoot's own settings name, with the console's region letter for the `?`) and FreeMcBoot's, OSDMenu's and PS2BBL's files there, and the USB stick's start files |
| `launch_by` | `<settings path>\|<file path>`: a launcher settings file (as in `launcher`) and a file it starts (as in `launch`), one line for each settings file that names each file, so a file two settings files name has two lines, and one named with `mc?:` has a line for each card. Either every pair is told or, when they don't all fit in the reply, none is: then, as with a Loadout Bay before 0.12.0-dev.43, Loadout counts every launcher found for each file in `launch`. When the `launch` lines don't fit either, they are left out too and `config_unparsed` is `1` |
| `marker` | a file or folder that shows how the PS2 starts but holds no settings, one line each: the boot files of Free HDBoot, HDD-OSD, HOSDMenu, PSBBN and SoftDev2 on the disk; a memory card's system-update and icon-exploit folders and FreeMcBoot's multi-install records |

Paths are in the wire form above. The first nine keys, `romver` to `bay`, come once, in this order (`config_unparsed` since 0.12.0-dev.37, `bay` since 0.12.0-dev.43, `apa_limit` and `apa_past_limit` since 0.12.0-dev.62); then `console_id`, `bay_started` (both since 0.12.0-dev.265), `bay_start` (since 0.12.0-dev.341) and `iop_free` (since 0.12.0-dev.265), each once when Loadout Bay knows it, and `apa_held` (since 0.12.0-dev.345) while it is so; then the `launcher` lines, the `opl_` ones from `opl_move` on, and the others in the table's order. Loadout ignores keys it doesn't know.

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

Request payload, 260 bytes: the fields above; the confirmed flag may be set and changes nothing, another flag gets `-EINVAL`. Reply payload, 132 bytes: the class `PATH_WRITE` of the path would get (4 bytes: 0 Free, 1 Confirm, 2 Never), then its reason (128 bytes, NUL-padded, empty for Free). Any device's path is judged; one that `PATH_WRITE` would refuse with `-EINVAL` for its spelling gets that here too. Deleting or renaming may be stricter: `PATH_DELETE` and `PATH_RENAME` answer for themselves with `-EACCES` or `-ECANCELED` and the reason, so Loadout can ask then.

### 30: PATH_READ

Request payload, 268 bytes: the fields above, the offset to read from (4 bytes), and the number of bytes wanted (4 bytes, at most 65536). Reply payload: the bytes read. Fewer than asked means the file ends there, or that the device's driver failed the read partway, as on a memory card's unreadable page or dirty contact, or a USB stick taken out mid-read: fileXio then gives what it had read, with no error. So Loadout asks again at the offset a shorter reply reached, and takes only an empty reply for the file's end, or a shorter one that reaches the size the folder's listing gives where it has it (since 0.12.0-dev.271; before, any shorter reply ended the file, so a stick pulled mid-read could read as a whole, shorter file): after a pulled stick that ask gets `-ENODEV` at once, and with the stick back it reads on. At the file's end that costs one request more. A file's end is a shorter reply and then an empty one, never two shorter ones, so a second shorter reply in a row ends the read with a read error that names the offset it reached, and how far of the listed size it came where Loadout has it (since 0.12.0-dev.272): fileXio reads the first 52 bytes, to the next 64-byte boundary of Loadout Bay's buffer, then 16 KiB at a time, so at a bad spot on a stick, disk or card each ask again would get 52 bytes more, hundreds of failing reads on the device; now it costs two. A memory card's reader takes the bytes before the spot as the file's part, as it takes a file a cut write left short. A driver that fails the read at the same place every time gives an empty reply there, with no error, so Loadout also compares what it read of every file it goes on to write back, keep a copy of or judge, whichever device it is on, with the size its folder's listing gives (before 0.12.0-dev.239, only of a file on a memory card), reads a shorter one once more, and never takes one still shorter for the file. The path must be a file (`-EISDIR` for a partition's root, and for a folder on a memory card or the stick).

**The file kept open on the USB stick** (since 0.12.0-dev.269). The stick's driver (FatFs) follows a file's chain of clusters from its start at every open and every seek back, so a chunk opened at 1 GB of a FAT32 stick with 4 KiB clusters first read about 2,000 sectors of its FAT: seconds a chunk, many hours for a 1 GB file. Loadout Bay now keeps the file open from one `PATH_READ` to the next of the same path (the same text, byte for byte) whose offset is where the last one ended, and reads on with no open and no seek. Such a chunk still looks at the device, an install open (`-EBUSY`) and the stick's mark: a stick taken out gets `-ENODEV`, and another stick than the one the file was opened on `-ESTALE` (a read that opens the file takes a stick swapped since the connection began as it is, as before), the file closed either way; it doesn't look up the path's names in their folders again, nor ask its kind, as the open file is the entry those looks found. A read that gives fewer bytes than asked, or fails, closes the file, as FatFs keeps a failed read's error on the open file and every later read of it would give 0 bytes; so the next read, at any offset, opens it again. Every other command, a read of another path or at another offset, and the connection's end close it first. The hard disk and the memory cards open and close the file at each chunk, as before.

Offsets on the stick and the hard disk are taken 64-bit (`fileXioLseek64`), so a file of up to 4 GiB less a byte reads whole there; before, a chunk from 2 GiB on failed, as the seek took an `int`. A memory card's driver has no 64-bit seek, and its files are far smaller.

### 31: PATH_WRITE

Request payload: the fields above, the offset (4 bytes), then 1 to 65536 bytes of the file. No reply payload, apart from a refusal's reason. No bytes, or more, gets `-EINVAL`.

The bytes go into `<name>.part`. The offset must be the `.part` file's size so far, so a missing chunk is noticed; offset 0 starts it again. A chunk past offset 0 goes only into the `.part` this connection's own last `PATH_WRITE` at offset 0 started, until its commit (since 0.12.0-dev.264): any other `.part`, as one another connection left, gets `-EINVAL` and is left as it is, as on the USB stick one a commit's last rename cut short shares its name's cluster chain, which a chunk would grow; so a file's chunks come in one connection, one file at a time. A chunk at another offset (`-EINVAL`), one written short because the partition, the memory card or the stick is full (`-ENOSPC`), and one that fails otherwise each delete the `.part`, so a transfer cut short takes no room. A stick or card that fails or is taken out in the middle of a chunk gives its own error (`-EIO`, or `-ENODEV` where its driver says so), never `-ENOSPC`, and so does a hard disk whose partition still has room for what wasn't written (since 0.12.0-dev.353, `FILE_WRITE` too). The memory card's driver ends a full card's file as one that failed, so a write that comes short there is `-ENOSPC` only where the card's free room, looked at after it, is less than what was left to write. A `.part` whose delete failed too, as with the stick out, stays the connection's, whose end tries again (since 0.12.0-dev.353 also where the first chunk failed). The file's name is at most 59 bytes, 26 on a memory card, so its `.part` and `.bak` names keep the rules (`-ENAMETOOLONG`); a folder of that name gets `-EISDIR`. Its folder must be there (`PATH_MKDIR`). The guard judges every chunk.

**The `.part` kept open on the USB stick** (since 0.12.0-dev.269), as `PATH_READ`'s file is: a chunk of the same path at the `.part`'s size so far, of this connection's own transfer, writes on with no open and no look at the size. Every 16 MiB written since its open, the `.part` is closed, so FatFs writes its size and first cluster into its folder entry, and the next chunk opens it again: a PS2 that goes off meanwhile leaves at most that much of the stick's room in clusters no folder entry counts, which a PC's check of the stick gives back. A chunk that goes on is judged as every chunk is, and looks at the device, an install open and the stick's mark (`-ENODEV` for no stick, `-ESTALE` for another), but looks up no name again; one refused so closes the `.part` and keeps it, and the next chunk opens it again at its size so far. A short or failed chunk, and a close at a 16 MiB step that fails, delete the `.part` as before. Every other command, a chunk of another path or at another offset, and the connection's end close it first (`PATH_COMMIT` too, below); a close that fails there deletes the `.part` as well, on the stick it was written on only, and the transfer is over: a later chunk gets `-EINVAL`. A `.part` such a close leaves, with no stick in the PS2 or another one, or one that can't be read, stays the connection's (since 0.12.0-dev.270; dev.269 let it go): once the same stick is back, a later chunk finds it shorter than its offset, as FatFs wrote nothing of the failed close, and deletes it with `-EINVAL`, and the connection's end, or a `PATH_DELETE` of it without the confirmed flag, deletes it too; with another stick it stays for Loadout to find, as the swap sign keeps every change off that stick until the connection ends. A chunk goes on with the file kept open only for the same command and path text: a `PATH_READ` and a `PATH_WRITE` at the same offset, or two paths, never share it.

The `.part`'s size so far is read 64-bit on the stick and the hard disk (`fileXioLseek64`), so a file of up to 4 GiB less a byte is written whole (since 0.12.0-dev.269); before, a chunk from 2 GiB on read the size as an error and deleted the `.part`.

**The new card file flag** (bit 1, since 0.12.0-dev.136; an older Loadout Bay answers `-EINVAL`). On a memory card, for a file that isn't there yet, in a place that is only the card's question (not a file a launcher starts, not a launcher's settings file or OPL's, nothing Never, such as a FreeMcBoot multi-install's folders or a file at such a card's root; before 0.12.0-dev.224, nothing on a card that holds one), the chunks go straight to the name: no `.part`, no `.bak`, and no copy at the commit. So the name may have up to 31 bytes, the file needs only its own room on the card, and it is written once. The first chunk (offset 0) makes the file; a file or folder of that name gets `-EEXIST` and is left as it is, unless it is the file this connection's last such write is writing, which starts again. A later chunk must be that file's (`-EINVAL`, nothing of that name touched, when it isn't), at its size so far (`-EINVAL`, and the file goes, when it isn't). A failed or short chunk removes the file, as it removes a `.part`, and so do a `PATH_DELETE` of the name (without the confirmed flag, as Loadout sends after a Cancel), the start of another such file before this one's commit, and the connection's end; one that another means put there since, of another size, stays. Each first looks at the file's own slot, and leaves everything on a card swapped since; a removal that fails otherwise is tried again at the connection's end, unless another transfer started meanwhile (since 0.12.0-dev.142). Another device, the card's root, or another place gets `-EINVAL`; the confirmed flag is still needed, as for every change on a card (`-ECANCELED` with "Loadout asks before it changes a memory card."). The name may be one outside the segment rules, escaped within the card's (see "Names Loadout Bay makes", since 0.12.0-dev.137).

A PS2 that goes off, or a card taken out, while such a file is written leaves it on the card, short. The card's driver writes the file's size in its folder at each write it gets, and it gets a chunk as fileXio passes it on: what stands before the next 64-byte boundary of Loadout Bay's memory, 56 bytes (since 0.12.0-dev.235; before, a multiple of 8 that came out otherwise at each build), then 16 KiB at a time. So such a file has 0 bytes, or ends where one of its chunks or one of those pieces does: 56, 16,440, 32,824, 49,208 and 65,024 in its first chunk (65,400 before 0.12.0-dev.271). Its size may have reached the card before all its bytes and the list of where they are; the driver then reads it only so far, and `PATH_READ` gives fewer bytes than `PATH_LIST` says, with no error. Loadout keeps the SHA-256 of the file up to each of those sizes while it writes it, to know such a file for its own at the next Connect.

Loadout sends a file's first chunk 512 bytes short of 64 KiB, 65,024 bytes, so that its request fits the 65664 bytes a Loadout Bay older than 0.12.0 takes: such a Bay answers `-ENOSYS` instead of closing the connection. It is the most whole 512-byte sectors that fit there, so every chunk, 64 KiB after it, starts on a sector (since 0.12.0-dev.271; before, it was 136 bytes short, and every chunk ended 376 bytes into a sector). A chunk that starts inside a sector makes the hard disk's file system read that sector back to add its bytes, and PCSX2's hard disk answers that read from its image before a write still waiting in its queue, the chunk before's, so up to 376 bytes of that chunk were lost; a PS2's drive reads it right, but still read and wrote the sector once more for each chunk. A transfer the user cancels stops between chunks, and Loadout then asks to delete the `.part` with `PATH_DELETE`, without the confirmed flag, as a yes from the user was for the file; Loadout Bay takes the `.part` of the connection's own write without it, and deletes one the connection leaves when it ends, cancelled, cut short or lost. The file itself stays whole. A Loadout Bay before 0.12.0-dev.37 judged that delete (asking a yes outside an app's folder in OPL's partition) and kept a `.part` a lost connection left, until the next write of the same name started it again.

### 32: PATH_COMMIT

Request payload, 264 bytes: the fields above and the file's size (4 bytes). No reply payload, apart from a refusal's reason.

With the new card file flag (above), the commit takes the file this connection's chunks wrote with the flag (`-ENOENT` without one): each chunk counted only once the card's driver answered its close, which writes a file's last bytes and its folder entry, so the file must now hold exactly that many bytes (`-EPIPE` otherwise, and the file goes); then it stays, and is the connection's no more. A file of 0 bytes has no chunk: its commit with the flag makes it, where nothing has its name (`-EEXIST`). The guard judges such a commit as it judges its chunks.

A file of 0 bytes has no chunk, so without the flag its commit alone makes it (since 0.12.0-dev.257; before, a commit without a `.part` got `-ENOENT`, which a newer Loadout Bay also answers for a folder that isn't there, so Loadout tells them apart by the version `HELLO` gives): with size 0, an empty `<name>.part` is made in place of one another write left, and is committed as below, an old file kept as its `.bak`. The `.part` of this connection's own `PATH_WRITE` is never taken so: a size of 0 then gets `-EPIPE` and deletes it, as any other size does, so a client's slip can't turn a file sent into an empty one. The commit names that file in any case on the stick, whose driver finds a name so, and by its exact bytes on a card and, since 0.12.0-dev.290, on the hard disk (since 0.12.0-dev.258; dev.257 took only the exact bytes, so a commit of 0 bytes to `boot.elf` while `BOOT.ELF` was sent deleted its `.part` and left `BOOT.ELF` empty, the old one kept as its `.bak`). The guard judges such a commit as any other, and on a memory card the empty `.part` is copied to the name as below.

A commit first closes the `.part` a transfer on the USB stick keeps open (see `PATH_WRITE`, since 0.12.0-dev.269), whatever its path, so the size below is read of the closed file, whose folder entry FatFs writes as it closes it; when that close fails, a commit of that file answers the close's error, and its `.part` is deleted on the stick it was written on, as after any close of it that fails (`PATH_WRITE`); with no stick there it stays the connection's.

Without the flag: when `<name>.part` holds exactly that many bytes, Loadout Bay flushes the partition, renames the file, if there is one, to `<name>.bak` (an older `.bak` goes first), renames `<name>.part` to the name, and flushes the partition again. If that last rename fails, the old file gets its name back and the `.part` is deleted; if that fails too, the `.part` and the `.bak` both stay. A new file (with no old one) whose commit fails has its `.part` deleted. On a memory card it copies instead, after checking the card has room for the whole change (`-ENOSPC`, with the file, if there is one, and its `.bak` as they were and the `.part` deleted): see [Paths and the guard](#paths-and-the-guard). Another size gets `-EPIPE` and deletes the `.part`; without a `.part` the status is `-ENOENT`. The guard judges the commit as it judges the write.

**The cut copy flag** (bit 5, `0x20`, since 0.12.0-dev.376; an older Loadout Bay answers `-EINVAL`, with nothing changed). On a memory card it says that what has the name is a copy cut short, as a commit whose last copy was cut leaves it (see "Memory cards have no rename" under [Paths and the guard](#paths-and-the-guard)), and not a file to keep. Once the `.part` was found whole, that copy is deleted, and the commit goes on as for a new file, so the `.bak`, the last whole version, stays as it is. Where nothing has the name, the flag changes nothing. The room is looked at only after the cut copy is deleted, and as for a new file, without the `.bak`'s: `-ENOSPC` then leaves the name missing and the `.bak` whole, and the `.part` is deleted. When the copy can't be deleted, the commit gets that error with nothing changed, and the `.part` stays the connection's. On the hard disk and the USB stick, where a file has its name only once it is whole, and together with the new card file flag, it gets `-EINVAL`. Loadout sets it only where it knows the sizes and the hash of what it was writing there as the cut came, and where `PLACE_SPACE` says that the card has the room; else it commits without the flag, and the cut copy becomes the `.bak`. Where the card has no such room, a restore first commits an empty file (0 bytes) over a cut copy that reads short, with the flag, and at a name that is missing: a commit without the flag can't copy what reads short to the `.bak`, which is deleted by then (`-EIO`), and gives the `.bak`'s room only to a replace. Before a restore's commit to an older Loadout Bay it deletes the cut copy with `PATH_DELETE` instead, by the same rule; there a file Confirm by itself is still kept as its `.bak`.

### 33: PATH_MKDIR

Request payload, 260 bytes: the fields above. No reply payload, apart from a refusal's reason. Makes one folder, whose parent must be there (`-ENOENT`). A folder that is already there gives 0; a file of that name gets `-EEXIST`; a partition's root gets `-EINVAL`. On a memory card the folder's name may be one outside the segment rules, escaped within the card's (see "Names Loadout Bay makes", since 0.12.0-dev.137).

### 34: PATH_DELETE

Request payload, 260 bytes: the fields above, with two flags of its own (in steps, below). No reply payload without them, apart from a refusal's reason. Deletes a file, or a folder with everything in it, which Loadout uses to remove an app:

- A file the guard says is Confirm by itself (a launcher's settings file, a file a launcher starts, OPL's settings, Loadout Bay's own file and its `loadout-bay.cfg`, and any program or driver while a launcher's settings can't be read) is not deleted but kept as `<name>.bak`; an older `.bak` goes. The yes every change on a memory card needs doesn't make a file Confirm by itself: a save deleted with it goes, and so does a folder of saves with everything in it.
- **What is marked read-only on the USB stick stays** (since 0.12.0-dev.353): FatFs deletes no file or folder with the mark, which a PC sets. A delete of one, and of a folder with one anywhere inside, gets `-EACCES` before anything is deleted, with a reason that says so: `It's marked read-only on the USB stick, so the PS2 can't delete it. Take the mark off on a PC, then try again.` for the path itself, `<path in the folder> in it is marked read-only. Take the mark off on a PC, then try again.` for one inside (`Something in it is …` where the path has no room), and `Its older .bak file is marked read-only. …` or `Its older .part file is marked read-only. …` where a delete that keeps, a `PATH_COMMIT` or a `PATH_WRITE` would have to delete that. Loadout knows them by their words; an older Loadout shows them as any reason of the guard. A file that is only renamed to its `.bak` may have the mark. Before, the delete ended with `-EIO`, a folder's half-way.
- The `.part` that this connection's last `PATH_WRITE` started and didn't commit is deleted without the confirmed flag, and so is the file a `PATH_WRITE` with the new card file flag is writing (since 0.12.0-dev.136).
- A folder is judged whole first. When nothing in it is Confirm by itself, as in an ordinary app, everything in it goes, `.bak` files too, and then the folder. When something is, as in the app a launcher starts, those files are kept as `<name>.bak`, every `.bak` file stays, and so do the folders that hold them; the rest goes.
- Anything else in OPL's partition outside an app's folder, such as a memory card in `VMC` or artwork, needs the confirmed flag and then goes for good. An app's folder is one in `APPS` in that very case, the only one OPL reads (since 0.12.0-dev.292; before, `apps` counted too).

Nothing at the path gets `-ENOENT`; a partition's root gets `-EINVAL`, as partitions are never deleted. On the USB stick, a file on one cluster chain with its `.part` or `.bak` gets `-EBUSY`, nothing deleted (since 0.12.0-dev.262; see the stick's driver above), and so does a folder that holds such a pair anywhere inside (since 0.12.0-dev.263). A folder whose listing fails part-way gets the error, `-EIO`, before anything in it is deleted. A delete or a keep as `.bak` that the driver answers but didn't make, the entry still there as the walk looks again, ends the walk with `-EIO` (since 0.12.0-dev.262; before, the walk asked for the same entry for good); what was deleted before stays deleted.

Since 0.12.0-dev.267 a folder's delete reads each folder's entries in batches, each with one listing, which is closed before anything of the batch is deleted: a folder's first batch is one entry, each next one twice as many, up to 1,024 entries or 64 KiB of names. Before, it read the folder again from its start after each file it deleted, and on the USB stick FatFs reads past the places of the entries deleted there too, so a folder of n files cost about n²/2 entries read (2,000 files took 354 s in PCSX2); now about 3n. A listing that fails part-way, whatever was read before, deletes nothing of its batch. A folder inside is a batch of its own; a file kept as `.bak` ends its batch, as the folder is read again from its start after the rename. A file the delete keeps, a `.bak` or one it keeps as `.bak`, is taken only before its batch deletes anything: after a delete the batch ends before it, and the next read reads it again (since 0.12.0-dev.268). A delete the driver answered but didn't make is found as the folder is read again after its batch, from where that batch began: the rest of that batch is deleted first, then the walk ends with `-EIO`. In 0.12.0-dev.267 a `.bak` kept after it in its batch moved the walk's place past it, and the delete could end with 0, the file left. The judging walk before the delete reads in batches too, so the stick's look at each `.part` and `.bak` inside, which closes the listing, doesn't make it read the folder again for each entry. The stick's driver (FatFs) still looks each name up from its folder's start, past the places of those deleted before, as it deletes it, so the time a folder of thousands of files on the stick takes to delete still grows with the square of their number.

**A folder's delete in steps** (since 0.12.0-dev.300; an older Loadout Bay answers `-EINVAL`, nothing deleted). With flag bit 3 (`0x8`, steps) a folder's delete answers after a few seconds with how far it is, and flag bit 4 (`0x10`, go on, only with bit 3) goes on with it, until the reply says done. A file's delete, and a small folder's, is done in the first reply. Without the flags a folder goes in one request, as before. Reply payload with bit 3, 20 bytes, also beside an error once a folder's delete has started (but not `-EACCES` and `-ECANCELED`, whose payload is the reason):

| Offset | Size | Field |
|---|---|---|
| 0 | 4 | files gone |
| 4 | 4 | folders gone, the path itself not counted |
| 8 | 4 | files in the folder as it was judged, those judged so far while nothing is gone yet; 1 for a file |
| 12 | 4 | folders in it, counted so too |
| 16 | 4 | done: 1 once the delete is over, 0 when a "go on" comes next |

A file kept as its `.bak`, a `.bak` that stays and a folder that holds one aren't gone, so a delete that is done may tell fewer than all.

- **Judged once, whole, before the first delete**, as without steps. The judging may take several replies, which tell nothing gone; the guard's refusal then comes in the reply that ends it, with nothing deleted.
- **A "go on" belongs to the delete that paused:** the same path, byte for byte, and the same flags, on the same connection, with no other command between; else it gets `-EINVAL`, nothing deleted, and the delete is over. Each one looks at the device as every change does (`-ESTALE` for another stick or memory card, `-ENODEV` for none, `-EBUSY` while an install is open). When Loadout Bay has to find the launchers' setup again, as once a stick is plugged in that wasn't there, it gets `-ESTALE` too, as the folder was judged by the setup before.
- **Nothing is deleted that wasn't judged.** The judging notes each file and folder it reads (a 64-bit hash of its path, kind and size, 8 bytes each; `-ENOMEM`, with nothing deleted, without the memory for them), and what a step deletes it read, and found among them, in that step. So a stick taken out, changed on a PC and put back between two steps, which its mark doesn't tell, ends the delete with `-ESTALE` at the first new file, new folder or file of another size, before anything of the batch that holds it goes. A file changed in its bytes alone, with its name and size as before, isn't told.
- **Between two steps** what is deleted is on the disk and no folder is open for deleting. A delete that isn't asked to go on (a Cancel, another command, the connection's end) is over: what is left is whole, and can be listed and deleted again.
- **A step's length:** about 3 seconds of judging, then of deleting four times as long as the step's read of the folder before it took, at least 3 seconds and at most 10 (since 0.12.0-dev.301), the file it is at then finished. On the USB stick that read passes the place of each entry deleted there, so a folder of many thousands of files doesn't spend its steps on reading.

### 35: PATH_RENAME

Request payload, 516 bytes: the fields above, then the new path in a second 256-byte field, NUL-padded. No reply payload, apart from a refusal's reason. Renames a file or a folder within its folder; a new path in another folder, partition or device gets `-EXDEV`. The old path is judged as a name renamed away, the new one as a name renamed onto, and a folder's contents at both places. A new name that is taken gets `-EEXIST`. One that differs from the old one only in case is the entry itself on the stick, and renames it; on the hard disk and on a memory card it is another name, and taken when something has it (since 0.12.0-dev.290; before, the hard disk's driver deleted the file that had it, without a word); a partition's or device's root gets `-EINVAL`. On a memory card a file is copied to its new name and then deleted, once the card has room for the copy (`-ENOSPC`), and a folder gets `-ENOTSUP`. On the USB stick, a file on one cluster chain with its `.part` or `.bak` gets `-EBUSY`, nothing renamed (since 0.12.0-dev.264; see the stick's driver above); a folder moves with the pairs inside it, whose names stay.

### 36: PATH_TREE

New in 0.12.0-dev.132; an older Loadout Bay answers `-ENOSYS`. Counts what is under a path, so Loadout can say what a copy or a delete takes before it starts, and Cancel can stop a long count.

Request payload, 264 bytes: the fields above (no flag but the confirmed one, which changes nothing here), then "go on" (4 bytes): 0 starts the count of the path, 1 goes on with the count of the same path, byte for byte. A "go on" without that count, as when the count is done or another command came between, and any other value, get `-EINVAL`, and the count is over: a new one starts with 0. Loadout sends each "go on" right after the reply before it, on the same connection, so it doesn't meet this; it reports any status but 0 as the count's failure. Every command but `PATH_TREE` ends the count first, as the count keeps its place in the folder walks that `PATH_DELETE` and `PATH_RENAME` use.

The path is a file, a folder, or a partition's or device's root, as an existing name (above); nothing there gets `-ENOENT`. Loadout Bay walks it for about a second, then answers with what it has counted so far and whether the count is done. A file is counted at once. It only reads: nothing is changed. Since 0.12.0-dev.267 the folder it reads stays open between replies, so a "go on" reads on from where the reply before paused, after a look at the device and the setup as any command takes (`-ENODEV` for a stick taken out meanwhile, `-EBUSY` while an install is open), but without looking up the path's names again; on the USB stick it also looks at the stick's mark, which the count took as it started (since 0.12.0-dev.268): another stick, or one the mark can't be read from, ends the count (`-ESTALE`, or the look's error), as the next folder it opens would be another stick's; any other command, a count started again and the connection's end close it. Before, each reply read its folder again from its start, which in a folder of thousands of files on the USB stick came to a file a reply (a count of 10,000 small files there would have taken about 4 hours in PCSX2). A folder with many folders in it is still read again from its start, up to its place, after each of them.

Reply payload, 424 bytes:

| Offset | Size | Field |
|---|---|---|
| 0 | 8 | files |
| 8 | 8 | folders, the path itself not counted |
| 16 | 8 | bytes in those files |
| 24 | 4 | names left out: places a path can't name, as their name breaks the rules for existing names (above) or their path is over 255 bytes once escaped; everything in such a folder is left out too. They count in none of the three above. |
| 28 | 4 | files of 4 GiB or more, which count in the files and bytes too |
| 32 | 4 | done: 1 once the count is whole, 0 when a "go on" comes next |
| 36 | 4 | the strictest class a `PATH_DELETE` of the path gets: 0 Free, 1 Confirm, 2 Never. It is the path's own class (as `PATH_DELETE` judges it, a root as everything in it), and, as the walk goes, that of each place inside as a folder's delete takes it along, until one is Never. What is marked read-only on the USB stick is Never too, with `PATH_DELETE`'s reason for it (since 0.12.0-dev.353), but for a file that a delete keeps as its `.bak`. |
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
| 0 | 4 | flags: bit 0, confirmed, is a yes from the user; another bit gets `-EINVAL` |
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

### 40: PATH_BROWSE

New in 0.12.0-dev.257; an older Loadout Bay answers `-ENOSYS`. A folder as PS2 Setup's Files tab shows it: each entry with the class the guard gives a change to it, and the class a new file or folder made there would get, so the tab can show a lock, ask first, or turn an action off with the guard's reason before anything is sent.

Request payload, 264 bytes: the fields above (no flag: another bit gets `-EINVAL`), then the number of the first entry to send (4 bytes), starting at 0. The path is a folder, a partition's root or a device's root, as an existing name; nothing there gets `-ENOENT`, a file `-ENOTDIR` (on a memory card; elsewhere the driver's own error), `-EBUSY` while an install is open, `-ENODEV` without the device. It only reads.

Reply payload, at most 65,536 bytes: a 32-byte header (20 bytes from 0.12.0-dev.257 to dev.264, without the stick's mark, so Loadout since 0.12.0-dev.266 doesn't send `PATH_BROWSE` to a Loadout Bay older than dev.265, told by `HELLO`'s version), the table of reasons, then the entries.

| Offset | Size | Field |
|---|---|---|
| 0 | 4 | total: the folder's entries a path can name |
| 4 | 4 | the entries in this reply |
| 8 | 4 | names left out: entries whose name breaks the rules for existing names (such as one ending in a space off a memory card, or over 31 bytes on one), or whose path is over 255 bytes once escaped; they count in no total, as in `PATH_TREE` |
| 12 | 1 | the class a new file made here would get (0 Free, 1 Confirm, 2 Never): a `PATH_WRITE` of a name no rule names, with its `.part` and `.bak` |
| 13 | 1 | its reason's index in the table, 0 for none |
| 14 | 1 | the class a new folder made here would get (a `PATH_MKDIR`), judged apart: at the top of a memory card that holds a FreeMcBoot multi-install a new folder is a save's (Confirm), a new file FreeMcBoot's (Never) |
| 15 | 1 | its reason's index |
| 16 | 4 | the reasons in the table, at most 15 |
| 20 | 4 | on the USB stick its mark (see [The USB stick's mark](#paths-and-the-guard)), read for this reply with nothing counted: the FAT's clusters; 0 off the stick |
| 24 | 4 | the bytes in a cluster; 0 off the stick |
| 28 | 4 | the volume's serial number; 0 off the stick |
| 32 | 128 each | the table: each reason this reply names once, NUL-padded, never empty; index 1 is the first |

A name's own rule, such as a program's while a launcher's settings can't be read, isn't in the new-entry classes: `PATH_CLASSES` judges each name. A folder whose path leaves no room for a name, where no name makes a path, gets Never for both, with the reason "A name here would make the path too long for the PS2." (since 0.12.0-dev.258; dev.257 gave Confirm with "Loadout can't check a path this long, so it asks first.", a question that could only end in `-EINVAL`, and turned a place that is Never into Confirm).

Each entry, padded with zeros to a multiple of 4 bytes:

| Offset | Size | Field |
|---|---|---|
| 0 | 4 | flags: bit 0 a folder; bits 1 and 2 the class a change to it gets (0 Free, 1 Confirm, 2 Never); bit 3 a delete keeps it as `<name>.bak`, as it is Confirm by itself (a launcher's settings file, a file a launcher starts, OPL's settings, Loadout Bay's own file and its `loadout-bay.cfg`, and any program or driver while a launcher's settings can't be read), never for the memory card's question alone; bits 8 to 15 its reason's index; bits 16 to 31 a memory card entry's mode, as `PATH_LIST` gives it (0 elsewhere) |
| 4 | 4 | size in bytes (`0xFFFFFFFF` from 4 GiB on; 0 for a folder) |
| 8 | 4 | when it was last changed, as `PATH_LIST` gives it (0 on the USB stick) |
| 12 | 2 | the length of its name in the wire form (escaped as Loadout sends it, upper-case hex), 1 to 255 |
| 14 | n | the name in the wire form |

An entry's class is the strictest of replacing it (a `PATH_WRITE`), deleting it (as a file once it is one) and renaming it away; for a folder, of deleting and renaming it, its contents not walked (the guard's lists are, as for a folder's delete); a folder on a memory card, which renames only files, by its delete. Among equal classes the reason is its delete's first, as the entry is there already, then its rename's, then its replacement's. `.` and `..` are left out and not counted.

The entries come in the folder's order. A reply holds at most 512, and ends earlier when it has no room for the next one, or its table no index for the next one's reason; Loadout asks again from the next entry until it has the total. A total or a count of names left out that changes between replies means the folder changed while it was read. A read of the folder the driver fails part-way is the reply's status, never its end.

### 41: PATH_CLASSES

New in 0.12.0-dev.257; an older Loadout Bay answers `-ENOSYS`. The class each of a copy's items would get, so a copy's question is settled before anything is sent.

Request payload: the fields above naming a folder (no flag), then paths under it, each relative to the folder in the wire form (escaped names joined by `/`), each ending in a NUL, a folder's ending in `/` before its NUL; as many as a request holds (66,048 bytes). A file is judged as a `PATH_WRITE` of it, with its `.part` and `.bak`; a folder as a `PATH_MKDIR`. Every path is checked first, with the rules of the command it stands for: the last name one Loadout Bay makes (on a memory card one with escapes within the card's rules, elsewhere no escape and at most 64 bytes, and a file's off a memory card at most 59, as `PATH_WRITE` takes it: since 0.12.0-dev.258, before 64), the names above it existing ones, the whole at most 255 bytes, no name empty, no `.` or `..`. One that breaks them, anywhere in the list, or a list that doesn't end in a NUL, gets `-EINVAL` for the whole request, and nothing is answered. A name that is a launcher's settings file's only in another case, on the hard disk or a memory card, is answered Never with a reason, as its write is refused with `-EINVAL` (since 0.12.0-dev.292; before, Confirm, or `-EINVAL` for the whole request where the path had an escape). `-EBUSY` while an install is open and `-ENODEV` without the device, as for `PATH_BROWSE`; nothing is read or changed.

Reply payload, at most 65,536 bytes: the paths answered (4 bytes), the reasons (4 bytes), the table (128 bytes each, at most 15, as `PATH_BROWSE`'s), then 4 bytes for each path answered, in order: the class in the low byte, its reason's index in the next, the rest 0. The paths are answered in order until the reply has no room for the next one or its table no index for its reason; Loadout sends the rest again.

### 42: PLACE_SPACE

New in 0.12.0-dev.265; an older Loadout Bay answers `-ENOSYS`. A place's free room, for PS2 Setup's Files tab: how much fits on the USB stick, a memory card or a partition before anything is sent.

Request payload, 260 bytes: the fields above (no flag: another bit gets `-EINVAL`) naming a place's root: the USB stick's `mass0:/`, a memory card's `mc0:/` or `mc1:/`, or a partition's `hdd0:<partition>`, the device in any case. Any other path, a folder or a file in a place, gets `-EINVAL`. `-EBUSY` while an install is open, `-ENODEV` without the device (no stick, no formatted PS2 memory card in the slot, no usable hard disk), `-ENOENT` for no such partition. It only reads.

Reply payload, 32 bytes:

| Offset | Size | Field |
|---|---|---|
| 0 | 8 | total bytes: the stick's clusters times the bytes in one, a partition's size with its sub-partitions by the disk's partition table; 0 on a memory card, whose size the BIOS's card driver doesn't tell |
| 8 | 8 | free bytes: the stick's free clusters times the bytes in one, a card's free KB (`mcGetInfo`, 1 KiB clusters) times 1,024, a partition's free zones times the bytes in a zone (PFS's `PDIOC_ZONEFREE` and `PDIOC_ZONESZ`); 0 for a partition that doesn't open |
| 16 | 4 | the unit room is counted in: the stick's cluster, a card's 1,024, a partition's zone; 0 for a partition that doesn't open |
| 20 | 4 | flags: bit 0, the place opens (every stick and card that answered; a partition PFS mounts); the others 0 |
| 24 | 4 | the stick's serial number, as in its mark; 0 elsewhere |
| 28 | 4 | 0 |

A partition's size is read from the hard disk's partition list (`hdd0:`'s listing, its main part and its sub-partitions; since 0.12.0-dev.270, where dev.265 to dev.269 opened the partition for it, which the PS2's own system partitions, such as `__mbr`, refuse without their password, so `PLACE_SPACE` answered `-EIO` there), then the partition is mounted read-only for its free zones, as `PATH_BROWSE` mounts one (OPL's read-write, as the file commands mount it); one that doesn't mount, whatever the reason (no PFS, as one another tool made or a power cut left half made, a broken PFS, or one of the PS2's own system partitions), answers status 0 with its total and bit 0 clear. A partition listed after one without a name is found too (since 0.12.0-dev.274; before, it got `-ENOENT`, or a total without its later sub-partitions). The stick's look at its mark counts as one of the connection's (see [The USB stick's mark](#paths-and-the-guard)).

**The stick's free clusters** come from its driver (`0x4C01`, `ps2/third_party/ps2sdk-bdmfs-fatfs/include/loadout-fatfs.h`): FatFs's own count when it holds one, as a FAT32 stick a PC formatted or wrote keeps in its FSINFO sector, else a count of its FAT (exFAT: its allocation bitmap). Loadout Bay asks for the count in steps of 8,192 of its sectors (4 MiB), about 10 seconds each at the 0.4 MB/s the PS2 reads a stick, the driver reading 16 sectors at a time; each answer must count more sectors than the last, at most a step more, within the most a FAT of the stick's clusters can take, and come from the same stick (else `-EIO`, or `-ESTALE` and the swap sign for another stick), and each that moves on is progress for the watchdog (see [A new Loadout Bay](#a-new-loadout-bay)), so a count that goes on is never taken for a hang. The driver keeps a whole count in FatFs, which keeps it up to date with every change and writes it to the FSINFO sector at its next change on the stick, so every later answer, from any connection, comes at once until the stick is taken out: one made in one call (a FAT that fits one step), and since 0.12.0-dev.266 one made in steps when nothing changed on the stick between them, as the driver's change count tells (each step after the first carries the count its first answered; the count moves with every write, file or folder made, rename, delete, mount and unmount). dev.265 kept a count made in steps for its connection only, so each connection counted it again. Since 0.12.0-dev.266 Loadout Bay also looks before each step whether Loadout still waits: once the connection has closed, as when Loadout stopped waiting, the count stops there, so Loadout Bay serves again within a step, and keeps what it counted with the stick's mark and the change count its first step answered. The next `PLACE_SPACE`, from any connection, goes on from there while both are the same, and starts again from 0 when the change count moved (a second move while it counts is `-EIO`); a look at the stick that doesn't find that stick, and a change on the stick, drop it. A FAT32 stick with no count of its own takes about 20 seconds the first time for 16 GB (8 KB clusters, a FAT of 7.6 MB) and 80 for 256 GB (32 KB clusters, 31 MB); an exFAT stick's bitmap is 32 times smaller than such a FAT. Loadout waits 2 minutes for this reply; on a bigger stick the count ends over several asks.

### 43: PART_LIST

New in 0.12.0-dev.274; an older Loadout Bay answers `-ENOSYS`. The hard disk's partitions, what no partition holds, and the sizes a new partition can have now, for PS2 Setup's Files tab.

No request payload. `-EBUSY` while an install is open, `-ENODEV` without a usable hard disk. It only reads.

Reply payload: `key=value` lines that end in LF, without a NUL, at most 64 KiB, the partitions' lines last. Loadout leaves out a key it doesn't know:

| Key | Value |
|---|---|
| `disk` | the disk's size in 512-byte sectors, as `FREE_SPACE`'s total on a disk without a limit |
| `free` | the sectors no partition holds, in gaps (the driver's empty partitions) and after the partition list's end, those before `limit`; after a list that doesn't end on a 128 MB boundary, where the driver adds nothing, only the gaps. A gap that no new partition can take, under 128 MB or of a length that isn't a power of two, as other tools can leave, counts too, though nothing in `fits` goes there. `0` when no place is known to be safe for a new partition (an APA-Jail mark without an area to read) |
| `limit` | where new partitions must end, in sectors, as `CONSOLE_INFO`'s `apa_limit`; `0` for anywhere |
| `apa_jail` | `1` on an APA-Jail disk, where Loadout makes no partition, else `0` |
| `max_piece` | the largest partition the driver makes in one piece (`HDIOC_MAXSECTOR`), in sectors: 1 GiB on a 40 GB disk, 8 GiB on 500 GB, 32 GiB on 2 TB |
| `fits` | the sizes, in MiB and comma-separated, of `128`, `256`, `512`, `1024`, `2048`, `4096`, `8192`, `16384` and `32768` that fit in one piece now; empty when none does, on an APA-Jail disk, and when no place is known to be safe |
| `games` | the number of games, as `LIST_GAMES` lists them |
| `reason` | why a partition can't be removed, in the guard's words ("What can't be removed" below): each reason once, on a line of its own before the first `part` line it is for. They are numbered from 1 in the order they come (since 0.12.0-dev.277) |
| `part` | one line for each main partition that isn't a game, a gap or `__mbr`, in the disk's order, its fields separated by `\|`: below |

A `part` line's fields, to which a later Loadout Bay may add more:

| Field | Value |
|---|---|
| 1 | the partition's name in the wire form, each byte but letters, digits, space and `_ . - + ( ) /` as `%XX`; empty for a partition without a name |
| 2 | `files` for one made for files (type `0x0100`, PFS), whether it opens or not (`PLACE_SPACE`), else `other`, such as Linux's |
| 3 | its size in MiB, its sub-partitions' with it, as its own header counts them |
| 4 | the pieces it is in: itself and its sub-partitions |
| 5 | `1` when files in it may change, asked first or not: the `PATH` commands can name it, and a new file at its top isn't one the guard never allows, as `PATH_BROWSE` judges it; else `0` |
| 6 | `1` when `PART_REMOVE` removes the partition once the user said yes, else `0`; `0` for every one before 0.12.0-dev.276 |
| 7 | the number of the `reason` line that says why not; `0` when it may. The builds from 0.12.0-dev.274 to dev.276, none of them released, had the words themselves here or nothing, which Loadout doesn't read |

**What fits** goes by the place the driver takes for a new partition (`hddAddPartitionHere` in `ps2/third_party/ps2sdk-apa/src/hdd.c`): the first gap of the smallest length that holds it, at the gap's start, else the end of the list, on the next multiple of the partition's size. Two gaps of 512 MB side by side don't hold 1 GB. When that place ends past `limit` the size doesn't fit, whatever other gap would hold it, as the driver takes no other.

**With a limit, `free` and `FREE_SPACE`'s free sectors differ:** `FREE_SPACE` counts only the room between the list's end and the limit, as an install there counts on nothing else, and `free` the gaps before the limit too. Without one they are the same figure.

Statuses: a read of the partition list that the driver fails part-way is the reply's status, such as `-EIO`, never a shorter list, and so is a list that goes round (its sizes past 2 TiB); `-ENOSPC` when the text has no room in the reply, instead of a list cut short: past some 1,160 partitions with names of 32 letters, or some 580 with names of nothing but escaped bytes, on an APA-Jail disk too.

### 44: PART_MAKE

New in 0.12.0-dev.276; an older Loadout Bay answers `-ENOSYS`. Makes a partition on the hard disk, in one piece and prepared for files.

Request payload, 44 bytes:

| Offset | Size | Field |
|---|---|---|
| 0 | 4 | flags: bit 0, confirmed, is a yes from the user; another bit gets `-EINVAL` |
| 4 | 4 | the size in MiB: `128`, `256`, `512`, `1024`, `2048`, `4096`, `8192`, `16384` or `32768` |
| 8 | 36 | the name, NUL-padded: 1 to 32 letters, digits, `+`, `_`, `.` and `-`, not starting with `__` or `PP.` in any case, not ending in a `.`, and not `LOADOUT.SPEEDTEST` in any case, the disk speed test's own, which a test removes without asking |

No reply payload, apart from a refusal's reason, 128 bytes as the guard's. Loadout Bay answers, in this order:

- `-EINVAL` for a payload of another size, a name field with bytes after its first NUL or without one.
- `-ENODEV` without a usable hard disk, `-EBUSY` while an install is open.
- `-EINVAL` for a flag, a name or a size outside the table. A name with a space first is refused as any with a space is: the disk's driver would skip it and make ` __x` into `__x`.
- `-EACCES` with the reason on an APA-Jail disk.
- By the disk's partition list, read now: the driver's error when it can't be read to its end; `-EEXIST` for a name a partition has in any case, a game's too; `-EFBIG` when no place is known to be safe; `-EINVAL` for a size over `PART_LIST`'s `max_piece`; `-ENOSPC` when it doesn't fit in one piece; `-EFBIG` when the driver would put it past `limit` ("What fits" above: the two commands go by one function).
- `-EBUSY`, with no reason, for a name that the record of OPL's last change has while that change isn't settled, or while which partition OPL uses isn't known (since 0.12.0-dev.357; [OPL's partition](#opls-partition)): the settle would take the new partition, empty as it is, for the change's own and remove it.
- `-ECANCELED` without the confirmed flag, with the reason "Loadout asks before it changes the hard disk's partitions."

Up to there nothing is changed. Then what is mounted is unmounted, the setup is forgotten, so the next command that needs it finds it again, the driver makes the partition (`hdd0:<name>,,,<size>,PFS`, with `FIO_O_EXCL`: `-EEXIST` for a name it finds itself, so only a partition this command made is ever formatted or removed again), where it put it is checked against `limit` again, and it is formatted as OPL formats its own (zones of 8 KiB). In the wrong place (`-EFBIG`) or when the format fails, it is removed again, and that first error is the answer. Loadout waits up to 2 minutes for the reply, and as long for `PART_REMOVE`'s.

**A power cut** leaves nothing, a partition that can't be opened (`PLACE_SPACE`), or the whole one, and never a broken partition list, once Loadout Bay's driver has started again and gone through its journal. Where an older partition lay, one cut before the driver clears its old start opens with the older one's files. `PART_REMOVE` takes any of them.

### 45: PART_REMOVE

New in 0.12.0-dev.276; an older Loadout Bay answers `-ENOSYS`. Removes a partition from the hard disk with its sub-partitions and everything in it.

Request payload, 40 bytes:

| Offset | Size | Field |
|---|---|---|
| 0 | 4 | flags: bit 0, confirmed, is a yes from the user; another bit gets `-EINVAL` |
| 4 | 36 | the name, NUL-padded, its bytes as they are on the disk (not the wire form): 1 to 32, the first not a space, and none a `,` |

No reply payload, apart from a refusal's reason, 128 bytes as the guard's. Loadout Bay answers, in this order:

- `-EINVAL` for a payload of another size, a name field with bytes after its first NUL or without one.
- `-EBUSY` while an install is open, `-ENODEV` without a usable hard disk. The setup is found again first, so the guard goes by the launchers' settings and OPL's partition as they are now.
- `-EINVAL` for a flag it doesn't know, or a name the disk's driver would read as another partition's.
- By the disk's partition list, read now: the driver's error when it can't be read to its end; `-ENOENT` when no main partition has exactly this name, byte for byte (`+opl2` isn't `+OPL2`), or `-EINPROGRESS` instead while the disk waits with a change that may still bring it (since 0.12.0-dev.345, below).
- `-EACCES` with the reason for one that can't be removed (below), whatever the flags say.
- `-EBUSY`, with no reason, for a partition that the record of OPL's last change names while that change isn't settled, or while which partition OPL uses isn't known (since 0.12.0-dev.344; [OPL's partition](#opls-partition)): it may be the way back.
- `-ECANCELED` without the confirmed flag, with the reason "Loadout asks before it changes the hard disk's partitions." Where a start-up menu starts Loadout Bay from this partition, "The PS2's start-up menu starts Loadout Bay from this partition." comes before it (since 0.12.0-dev.343); where a launcher's settings can't be read, Loadout Bay can't tell, and removes none.

Up to there nothing is changed. Then what is mounted is unmounted, the setup is forgotten, and the driver removes the partition. The driver frees the sub-partitions the list shows as this partition's, never what its own header names, and changes nothing in a list it can't read to its end. The list is read again: `-EIO` when the partition is still there. The driver's own `-EACCES` (a partition with a password), `-ECANCELED` and `-EBUSY` come as `-EIO`, never as a refusal of the guard's or as an install's.

**What can't be removed**, the first that holds, names in any case:

| Partition | Reason |
|---|---|
| any, while a launcher's settings couldn't be read whole (`config_unparsed`) or OPL's partition isn't known | "Loadout couldn't read which partitions the PS2 needs, so it removes none." |
| any, when Loadout Bay was started from the hard disk by a path that doesn't say from which partition | "Loadout Bay can't tell which partition it was started from, so Loadout removes none." |
| any on an APA-Jail disk | "This hard disk is shared with a PC's partitions, as PSBBN sets it up, so Loadout doesn't make or remove partitions on it." |
| one without a name (`PART_LIST` only: here `-EINVAL`) | "This partition has no name, so Loadout leaves it as it is." |
| one whose name the driver would read as another's (`PART_LIST` only: here `-EINVAL`) | "The PS2 mixes this partition's name up with another one, so Loadout leaves it as it is." |
| a game (type `0x1337`) | "Games are removed on Installed Games." |
| OPL's, whatever its name | "OPL keeps its apps, artwork, game settings and memory cards in this partition, so Loadout keeps it." |
| `__common` | "OPL and other programs keep settings in __common, so Loadout keeps it." |
| `__mbr` | "The PS2 can start from the disk's boot sector, and nothing may change it." |
| `__system`, `__sysconf` | "The PS2 starts from these files, and changing them can stop it from starting." |
| `__linux.*` | "Another system lives here, and Loadout leaves it alone." |
| `__.POPS*` | "POPStarter keeps PS1 games here, and Loadout leaves them as they are." |
| any other starting with `__` | "The PS2's own system keeps its data here." |
| `PP.*` | "HDD-OSD lists this partition among its games and apps, and Loadout leaves it as it is." |
| one that holds a driver a launcher loads | "A launcher loads a driver from this partition when the PS2 starts, so Loadout keeps it." |
| one that holds a launcher's settings file | "A launcher reads its settings from this partition, so Loadout keeps it." |
| the one Loadout Bay was started from (`bay`) | "Loadout Bay runs from this partition, so Loadout keeps it." |
| one that holds a program a launcher starts (`launch`), while Loadout Bay's start path tells no place at all: there is none, it names no device, or one that is neither the hard disk nor known to be off it (`mass`, `usb`, `mc0`, `mc1`, `host`, `cdrom`, `rom`) | "Loadout Bay can't tell where it was started from, and a launcher starts a program from this partition, so Loadout keeps it." |

Otherwise a partition that holds only programs a launcher starts may be removed: the PC's question names them (`launch_by`). Whether it holds the last way to start Loadout Bay is the PC's check.

**A power cut** leaves a partition of one piece whole or gone. One of several pieces may also be left as a partition that can't be opened. It stays in the list until each of its pieces is free, so `PART_REMOVE` again takes it with all of them (since 0.12.0-dev.277, as `DELETE_GAME` and `REMOVE_INCOMPLETE` do for a game's; before, the pieces stayed as room no partition could use, and once a new partition was written over their old place the list could no longer be read to its end). A whole partition list is whole again after every cut once Loadout Bay's driver has started and gone through its journal, and stays so through the removes after it (before 0.12.0-dev.278, a remove between two free entries, the second the list's last as a cut can leave it, could make the list run on past its end). A list that was already broken there is repaired only by [`PART_REPAIR`](#46-part_repair), once the user said yes: with no header where it runs on to, `PART_LIST`, `PART_MAKE` and `PART_REMOVE` answer `-EIO` and change no partition. With the old header of a partition removed earlier there, that one is listed as a partition, and where it leads on to a place with no header the listing ends in `-EIO` too, while a make and a remove can still answer 0.

**A journal that can't be gone through.** When a read of the journal's replay fails twice, or the write that clears the journal after it does, the driver doesn't start: Loadout Bay comes up with no usable hard disk (the hard disk's commands answer `-ENODEV`), nothing more is written to the disk, and the next start goes through the journal from its beginning. Before 0.12.0-dev.345 the same went for a write of the replay; since then the driver starts, with the change held (below). Before 0.12.0-dev.279 one failed read or write there cleared the journal, and a list the cut had left half changed stayed broken.

**A list that is whole isn't changed at a start** (since 0.12.0-dev.345). Before it goes through a journal, the driver looks at the partition list, writing nothing. Where the list is whole, the change either wasn't begun, and is then not made, or was made, and the driver only clears the journal. Whole means more here than for `PART_REPAIR`: every link both ways and the end `__mbr` names, nothing past the disk's end, every piece a partition's table names in the list, of the size it says and naming that partition, every piece in the list named by its partition, and no name twice where the change was to write one. No part of a change passes for that. Neither does a list that leads to an older header where a new one didn't land: a removed partition's stays on the disk and can fit the new links, and the partition came back so, with data written over since. The journal's index notes, behind the places it names, what lay under each new header of a change of several; older versions of the driver don't look there. What another program added to such a list in between is lost, as the change comes first. So partitions that a program on a PC added in between stay, such as hdl_dump's, which neither reads the journal nor clears it; before, they were taken out of the list again. Any other list is gone through as above, and only with a journal that is right in every header: each with its mark, its checksum and the place it is written to, 126 at most. One that isn't is cleared, and nothing of it written.

**`__mbr` that can't be read** (since 0.12.0-dev.345), as a write its sector refused can leave it: the driver writes it from the journal, where that has it and is right in every header, and goes on. Only where the sector gives an error (asked three times more) or holds a damaged header of the list itself, never where anything else lies; one right in its first sector's sum, as a driver with GPT support takes it, isn't damaged. Before, no start found the disk.

Since 0.12.0-dev.281 there is one exception, so that one bad sector doesn't hide a whole disk: when it is the journal's index (sector 8), which says whether a change was cut short, that fails to read twice, the driver looks at the partition list, writing nothing. If the list is whole, as [`PART_REPAIR`](#46-part_repair) means it, the driver clears the journal, a write that also gives the drive the chance to mend the sector, and starts. A change the cut had stopped is then not finished: the list is the one on the disk, with every partition the change wasn't about, and now and then an entry removed earlier is listed again, where the change was about to write over its old header. If the list isn't whole or can't be read, or the write that clears the journal fails twice, the driver doesn't start, as above: without a journal, the next cut could leave the list broken.

A flush (FLUSH CACHE) that fails at the start doesn't keep the driver from starting since 0.12.0-dev.286; from dev.279 on, a disk that answers every flush with an error was gone at every start that found a change in the journal, or no journal in its sector. The journal is then cleared without a flush that worked. Two flushes that fail one after the other are enough for that, as the driver asks twice, so a drive whose flushes fail only for a time goes this way too. If the list is whole as it is, the change in the journal isn't gone through first: only the one sector that clears it is written, so a power cut then leaves the list whole, as 0.11.2 did, which never went through its journal. (As above, the change isn't finished then.) If the list isn't whole, the change is gone through and then the journal cleared, and a disk with a write cache may put the clearing on the disk before the headers: a power cut in the moments after the start can then leave the list broken, as it was before that start and as 0.11.2 left it every time. The same can happen to a whole list when the flushes only begin to fail after the change was gone through. And the clearing itself can be lost to such a cut, together with only a part of a change made right after the start; if flushes work at the next start, it goes through the old journal and can break the list.

**A journal that can't be cleared after a change.** The driver clears its journal at the end of each change, and since 0.12.0-dev.282 once more when that write fails. If that fails too, the driver keeps in memory what the journal may still hold. The next command that may change the list first writes those headers to their places again, as a start would, and clears the journal; while that fails, the list can still be read, but every change is refused with `-EIO` (`-EINPROGRESS` since 0.12.0-dev.345), or stops where it is with a whole list, and nothing more is written. Before, the driver took the journal for empty, and the next change wrote its headers over the ones the journal on the disk still named: after a power cut at that moment, or with a journal that took no write any more, the next start copied them, or old ones, over other partitions' headers. Since 0.12.0-dev.284, when that first step fails at a command's start, every change of that command is refused, even where the disk takes writes again before it ends, as it may have read headers the journal was still to write. A command that only reads the list answers as before, also where it would have mended a wrong link on its way.

**A journal that can't be written** (since 0.12.0-dev.284). When the disk doesn't take a write of the journal before a change, tried twice, the change is refused with `-EIO` and nothing of it is written. It goes for every command that changes the list: `INSTALL_BEGIN`, `DELETE_GAME`, `REMOVE_INCOMPLETE`, `PART_MAKE`, `PART_REMOVE`, `PART_REPAIR` and the write test's partition. A command of several changes stops where it is, with a whole list. (Its first step can be made after all, by the next command that goes through the list, one that only reads it too, or by the next start: when the write landed though the disk said it didn't and can't be cleared, or when the journal's sector neither takes a write nor reads back; the status is `-EINPROGRESS` then since 0.12.0-dev.345, see below. Only that step is made, not the rest of the command: a game of several pieces whose delete was refused so can stay in the list with none of its pieces, and deleting it again removes it. Where the sector is dead both ways, the step is made with no journal on the disk, so a power cut in it can break the list.) Listing and reading go on, and so does an install already writing its game's data. Before, the change was made without its journal, and a power cut in it could break the list. A disk that doesn't take those writes twice in a row may be failing.

**A header the disk refuses in its own place** (since 0.12.0-dev.345), after the journal took the change: it is written once more. Refused again, the change stops there, and the status says which of two things is so:

- **`-EIO`: nothing more comes of it.** The refused header was the change's first and the disk has nothing of the change: its place reads as it did before, or it is a new header that nothing in the list leads to. The journal is cleared, and the next change goes on. No earlier change waits either.
- **`-EINPROGRESS` (-119): a change is still waiting, and may still be made.** This one, or an earlier one that refuses every other change: so asking again for what was answered -119 gets -119 again, and never `-EIO`, which would promise that nothing comes. The disk has a part of it, or may have, or the journal can't be cleared. Loadout Bay's driver keeps the journal and makes the rest of the change before the next command that changes the list, or when Loadout Bay next starts, if the list isn't whole then (above). So a partition or a game whose removal "failed" so can be gone later, with whatever was put in it meanwhile, and one whose making "failed" can appear, not prepared for files, and with what an older partition or game in that place left there. It goes for one step of a command of several, as for the journal above. `INSTALL_BEGIN`, `DELETE_GAME`, `REMOVE_INCOMPLETE`, `PART_MAKE`, `PART_REMOVE`, `PART_REPAIR` and the write test answer it; so does a change whose journal landed though the disk said it didn't, and can't be cleared. A command that was to make something tries once to take it away again: where that works nothing is held, and the answer is `-EIO`.

While a change is held, the list and every partition can still be read, and a file can be written where the change takes nothing away. A partition it does take away, renames or takes a piece from can't be opened for writing: `UPDATE_GAME` and the commands that write in it (`PATH_WRITE`, `PATH_MKDIR`, `PATH_RENAME`, `PATH_DELETE`, `FILE_WRITE` and the like) answer `-EINPROGRESS`, nothing changed. Every other change of the list first tries to end the held one; while that fails it is refused with `-EINPROGRESS`, nothing of it made. `CONSOLE_INFO` tells `apa_held=1` meanwhile. A sector that never takes the write again, or a place past the end of the disk, as on a copy of the disk on a smaller one, keeps the change waiting for good: the games there list and play, but nothing can be installed or removed on that disk any more. An older Loadout, which doesn't know -119, says that the command failed with that number, and that is true as far as it goes.

**A header lost in the drive's own cache** (since 0.12.0-dev.345). A drive may take a header's write and say only at the flush after it that the sector didn't. The driver flushes before it clears the journal; where that fails it writes the change's headers again, and where they are lost again the change is held. Before, such a change was told as made.

**A disk that answers its flushes with an error** (FLUSH CACHE) isn't refused anything, as some may answer every one so. Its changes are made without the journal's protection, as in ps2sdk's own driver; 0.12.0-dev.282 and dev.283 made only the first one after each start there and answered `-EIO` to the others.

**Without the hard disk's driver, a Loadout Bay started from the hard disk can't read its `loadout-bay.cfg`**, which lies there: it takes an address by DHCP whatever the file says, so on a network without a DHCP server it has none, and the network settings can't be saved. One started from a USB stick or a memory card reads its file as always.

### 46: PART_REPAIR

New in 0.12.0-dev.280; an older Loadout Bay answers `-ENOSYS`. Looks at the hard disk's partition list, and with a yes from the user repairs one that lost its end, or since 0.12.0-dev.283 one that lost an entry, which keeps every game and partition in it. Up to 0.11.2 (and in ps2sdk's own driver), a power cut in an install or a delete, or a later delete, could leave the list's last entry with a link past the list's end, or a link to an entry whose header was never written. OPL still lists and starts the games up to that place (none after a gap in the middle), but every command that reads the list to its end answers `-EIO` (`LIST_GAMES`, `FREE_SPACE`, `INSTALL_BEGIN`, `DELETE_GAME`, `PART_LIST`, `PART_MAKE`, `PART_REMOVE`). They keep doing so: after such an `-EIO` Loadout sends this command without the yes to learn whether a repair can help.

Request payload, 4 bytes: the flags; bit 0, confirmed, is a yes from the user; another bit gets `-EINVAL`.

What is wrong with the list isn't an error of the command, so the status is 0 whether the list is whole, was repaired, or stays as it is, and without the yes too, where the look is the whole answer: `PART_MAKE`'s and `PART_REMOVE`'s `-ECANCELED` carries only a reason, and this answer has the counts too. Reply payload: `key=value` lines that end in LF, without a NUL, at most 1,024 bytes (512 before 0.12.0-dev.283). Loadout leaves out a key it doesn't know:

| Key | Value |
|---|---|
| `list` | what the list is now: `whole`; `repairable`, one a repair with the yes mends; `broken`, any other, which Loadout Bay leaves as it is |
| `repaired` | `1` when this request repaired the list, else `0` |
| `games` | the games in the part of the list that can be read, as `LIST_GAMES` lists them: up to the entry `__mbr` names as the last, or up to where the list stops being right |
| `partitions` | the other partitions there, as `PART_LIST` lists them |
| `kind` | since 0.12.0-dev.283, for a `repairable` list and one repaired now, which repair: `end`, the last entry's link led on; `last`, the last entry isn't there; `gap`, one in the middle isn't. Loadout offers no repair of a kind it doesn't know |
| `games_back`, `partitions_back` | for `gap`, the games and the other partitions after the gap, which `games` and `partitions` leave out before the repair: those it brings, or brought, back |
| `reason` | what is wrong, in words for the user; not there when `list` is `whole` |
| `warning` | for a `repairable` list, what the repair may leave out, in words for the user: to be shown with the question. For kind `end` since 0.12.0-dev.286 |

**What is repairable, kind `end`.** The look goes by the disk's own sectors, not the driver's memory. All of this must hold, where X is the entry `__mbr`'s `prev` names as the last one, which the driver writes with every change of the list's end:

- Every header from `__mbr` to X reads, has its magic, its checksum, its own sector and a length; each link goes up and agrees both ways, nothing overlaps, and each sub-partition's main header can be read, as the listing needs it for the name.
- X is a partition, a sub-partition or a free entry, not `__mbr` itself, and ends within the disk.
- X's `next`, which should be 0, leads past X's own end, to a place that reads and holds no header (or past the disk's end), or through nothing but free entries and sub-partitions whose partition is gone, at most 128. A partition is gone when the list has another entry over its place, a free one there, or a partition there whose table names other sub-partitions; where no entry covers the place, when it reads and holds no header of a main partition. A partition there that names none keeps its sub-partitions, as a remove cut short leaves one so and OPL may still start its game.
- Each sub-partition that the table of a partition in the list names is in the list too, at or before X, used, with that partition as its main one (since 0.12.0-dev.282). OPL plays a game by that table, so one with a piece missing from the list may still play, and its piece's place would be free after a repair.
- No entry that is in use says that it follows the place without a header, or an entry whose `next` leads elsewhere than to its own end (since 0.12.0-dev.285): its `prev` would name that one, at once or behind free entries that follow one another so. `__mbr`'s `prev` can be behind the list, as a cut in 0.11.2's driver before `__mbr`'s own write leaves it, and that entry then was in the list. It is looked for at each length an entry can have, 8 MB to 32 GB, 13 places. A damaged header whose `prev` says so is refused too, and so are 128 free entries or more in a row there (since 0.12.0-dev.286; before, what lay behind them wasn't looked at). A partition whose own `prev` was wrong as well, as an earlier cut can leave it, can't be told, nor one that names another lost one next to it: it would stay out of the list for good, and a later install may write over it, as the `warning` says. No program comes to it before the repair either.

**Kinds `last` and `gap`** (since 0.12.0-dev.283). Here X is the last entry the links come to, with everything up to it right as above, and N the place its `next` names: past X's end, within the disk, and it reads and holds no header. In both, each sub-partition a table names must be in the list, and no sub-partition of the list may have its partition where the list lost one.

- `last`: `__mbr`'s `prev` names N as well, so N is the last entry, and X isn't `__mbr`. N must show no sign of use: no game's header at N + 2,048 sectors and no PFS file system at N + 8,192 or the sector after it. No entry in use may say that it follows N, or X where N isn't at X's end, as for `end` (since 0.12.0-dev.285): N wasn't the last one then, and a repair would give that entry's place away. As for `end`, a partition further on whose `prev` names another one can't be told. The repair writes `__mbr`'s `prev` = X and X's `next` = 0. **A partition that was never prepared for files, or of a type other than a game's or PFS, shows no such sign, so one that was there would stay out of the list for good, and a later install may write over it**: the `warning` says so of both. No program comes to either before the repair.
- `gap`: `__mbr`'s `prev` names an entry past N. From that one, whose `next` is 0, the list is read back, every header right, each link agreeing both ways and nothing overlapping, to an entry Q past N whose `prev` is X or N. Between X and Q, at most 32 GB apart as one entry lay there, there may be no header of another partition or sub-partition whose links lead to X, N or Q (looked for at each 8 MB), nor a damaged header whose links do (since 0.12.0-dev.285). The repair writes Q's `prev` = X and X's `next` = Q. X may be `__mbr`. The place between them is then a hole, which no list names: Loadout Bay counts it as no free room, gives it to no new partition while the list goes on after it, and joins no free entries over it (`apaDeleteFixPrev`, `apaDeleteFixNext`); OPL and `hdl_dump` read past it, but `hdl_dump`'s own install takes a hole for free room. A partition whose own header was lost there stays lost, and its place may be written over later, by `hdl_dump` or once everything after the gap is deleted: the `warning` says so, and since 0.12.0-dev.285 also when N shows a sign of use as `last` looks for it, which may be an older game's.

**The repair** looks again, then writes the header, X's with `next` 0, or the two of a `last` or a `gap` as one change, through the driver's journal: a power cut leaves the list as it was, or repaired at the next start of Loadout Bay. Nothing else changes: no free entry is joined and no left-over sub-partition is freed. Then the list is read again, from the disk and as the other commands read it.

**What is left alone** (`broken`, with its reason), nothing at all written: a sector of the list that doesn't read; a list that stops before the entry `__mbr` names and is of neither kind above, as a game may have been there; one that leads back; a partition or a game past X, or a sub-partition of one that is there; a partition or a game with a piece that isn't in the list; a damaged header, links that don't agree, an overlap, an entry past the disk's end; and any that isn't whole on an APA-Jail disk. Some of these, such as a wrong `prev` in the middle, the other commands still read and use as before, so `broken` alone doesn't mean that the disk can't be used.

Statuses: `-EINVAL` for a payload of another size or a flag it doesn't know; `-ENODEV` without a usable hard disk, as when `__mbr` itself is damaged; `-EBUSY` while an install is open; `-EINPROGRESS` (since 0.12.0-dev.345) when the disk took a part of the repair, which may still be made, or an earlier change still waits; `-EIO` when a write of the repair or of its journal failed twice, or the list can't be read to its end after it. After either the list is as it was or repaired, now or at the next start of Loadout Bay, and the command can be sent again. The console's setup isn't looked for, as that reads the list too; once a repair begins it is forgotten.

One case can't be told apart: a disk whose driver never replayed its journal, cut between the write of a new last partition and `__mbr`'s, whose new partition's header was lost later as well. `__mbr` then never named that partition, and the list ends before it. When what was lost is a new sub-partition that its partition's table names, the table tells, and the list is `broken`.

The answer takes as long as the list is: a check reads up to 6 headers from the disk for each of its entries, a repair up to 14, and for a gap up to 4,096 places in it, each time it looks (once for a check, twice for a repair, whose last look finds the list whole). Loadout waits 15 minutes, enough for about 5,000 entries at 12 ms a read (an estimate, not measured).

### OPL's partition

Commands 47 to 50, new in 0.12.0-dev.339; an older Loadout Bay answers `-ENOSYS`, and so do some numbered 0.12.0-dev.339 to dev.350, which were made on another line. So Loadout asks for 0.12.0-dev.353, the first build of both. They make OPL's partition bigger, or smaller, by a copy: everything in the partition OPL uses goes into a new one, both are compared byte for byte, and one rename of OPL's setting (`hdd0:__common/OPL/conf_hdd.cfg`) switches OPL to the new one. The old partition is only read and stays whole as the way back. `OPL_SWITCH` goes back, with the same rename and no copy.

**The job** belongs to no connection. The command that begins it is answered at once, and Loadout Bay goes on by itself, also when the PC goes away. While it runs, every command but `HELLO`, `OPL_STATUS` and `OPL_CANCEL` gets `-EBUSY`, `ELF_BEGIN` to `ELF_SAVE` too; a speed test over TCP ends at once with that status and one over UDP gets no answer; Exit and Network on the PS2 wait. A connection that sends no request for 30 seconds is closed as ever, and of a request the 12 bytes of the header must be here within 10 seconds, then its payload within 10 more, so a PC that vanished keeps the next one out no longer. When the PS2 is left just as a job begins, the job is stopped, or finished when OPL is being switched, before the PS2's I/O processor is reset.

**In this order**, each a step that a power cut may end: the old partition is listed, the record written, the new partition made (as `PART_MAKE` does), marked with the job's id, and filled, the memory cards first; both are unmounted, opened again only to be read, and compared; since 0.12.0-dev.346 a second mark says that the copy is whole, the new partition's folders are looked through once more after that write, and the record says that the switch comes next (`ready`); OPL's setting with the new name is written beside the old one, read back, and put in its place by one rename. Which partition the setting names when it is read back decides, whatever the rename answered. Until then OPL's partition is the old one, whole; from then on the new one, whole.

**The restart** (since 0.12.0-dev.341). Loadout Bay reads its `loadout-bay.cfg` and saves its updates beside the file it was started from. So once a job is done, one that was started from a partition OPL left, by that very name, starts again from the partition OPL uses now: the file at its own path there, with `argv[0]` `hdd0:<partition>:pfs:/<path>` and `--moved`. The new one reads the copied `loadout-bay.cfg`, so it comes back at the same address. With a PC that began the job or asked `OPL_STATUS` in the last 10 seconds, that PC is told step 6 first; then the connection ends, a second passes, and the copy gets the job's run tag, which its `HELLO` names. Without one, or once it has asked no more for 10 seconds, the copy gets `--restarted` and no tag, as with a tag and nobody to greet it the way back would start it once more after 3 minutes. The file is read and checked whole before anything is reset; when it can't be started, Loadout Bay stays where it is, and the job is done all the same. A Loadout Bay started from the USB stick, a memory card, `__common` or anywhere else stays as well.

**The record** is `hdd0:__common/OPL/loadout-opl.cfg`: `key=value` lines, the last `end=1`: `id`, `job`, `from`, `to`, `size_mb`, `date`, `before` and `after` (the CRC-32 of OPL's setting as the job began, and of the text that switches OPL; since 0.12.0-dev.340), `state`, `why`, `status`, `removed`, `ready=1` once a move's copy was whole and its switch came next (since 0.12.0-dev.346; the line is left out otherwise), and `left=<partition>|<date>` for up to 8 partitions OPL left. A text that isn't exactly what Loadout Bay writes is no record (`opl_move=unread`), and the next job keeps it as `loadout-opl.cfg.bak`. **The mark** is `loadout-move.cfg` at the new partition's root, the job's id its text: it tells the partition a cut move left from any other. `loadout-move-whole.cfg` beside it, the same id its text (since 0.12.0-dev.346), says that the copy was found whole. A move copies neither. `PART_REMOVE` of a partition OPL left takes it out of the record, and since 0.12.0-dev.344 waits for the settle (`-EBUSY`) where the record names the partition.

**A write the hard disk refuses beside OPL's setting** (`why` 10, since 0.12.0-dev.340). In the middle of a rename PFS then forgets what it had begun, so the old file, OPL's setting or the record, may be whole and still lie on room that counts as free, which a later file takes. Since 0.12.0-dev.342 Loadout Bay sees that room come free and makes the same rename once more, which ends it where the disk takes the write now, and nothing is told. Where it doesn't, or where another write in `__common` was refused, `why` is 10 whatever the state: **OPL's setting may not last on this disk, and nobody should be told that all is well**, not after the settle either. A switch that was refused writes nothing more in `__common` and removes neither partition: `OPL_STATUS` says state 2 when the setting names the new partition, else 1, and the record goes on saying `moving`. The settle writes 10 into the record it ends.

**Where the settle can't tell**, `why` is 11 (since 0.12.0-dev.343): the setting's new text, or the record's, lay whole beside the old one, as a refused write leaves it, and as a power cut in the few writes before the rename does, when nothing is wrong. Loadout Bay can't see which it was, so 11 stays in the record until the next job: **Loadout tells it once for each id**, in words that fit a power cut too. What is not known at all: a write refused in a switch that was made all the same, once Loadout Bay was started again before the settle. Until then the settle takes it over from the job, and Loadout Bay doesn't restart by itself after such a job, so that its answer and the TV keep the 10.

**A power cut inside the settle of a refused switch** can lose OPL's setting: the record is written first, and may be given the setting's room, before the settle looks at the setting again and writes it anew. It takes a refused write and a cut. What is left is a setting that is lost or can't be read, below. Each later look at a job that was cut compares the setting's text with the record's `before` or `after`: another text that names one of the job's two partitions is `opl_move=unread`, but for the one line OPL itself writes where the file is missing. A settle reads the setting again after its own writes, and writes it anew when they went over it.

**Nothing is written in `__common` before the settle** (since 0.12.0-dev.344), as any file written there could take the setting's room: while `opl_move` says `stopped` or `switched`, every command that would change something there gets `-EBUSY`, `ELF_SAVE` of a Loadout Bay started from there and the network settings it saves on the TV too. Reading goes on, and so do the other partitions but the one the settle would remove (below). Loadout can't hold back other programs on the PS2, so it settles at the next Connect, before anything else.

Since 0.12.0-dev.346 a delete goes on there all the same, of a file that isn't kept as its `.bak`: it takes no room, and it is the way out of a `__common` that is full. A folder's delete, a rename and every write still wait. And one read that fails doesn't end the hold any more: Loadout Bay looks up to three times, and lets go only where none of them can tell.

**Nor in the partition the settle would remove** (since 0.12.0-dev.353), as a file written there would go with it: the new one of a move that was cut before its copy was whole (`opl_move=stopped`, no `ready`), where it is the job's own as the settle judges it: it doesn't open, holds the job's mark, or holds nothing. The same commands get `-EBUSY` there, `ELF_SAVE` of a Loadout Bay started from there and the network settings it saves on the TV too, and the same go on: reading, and the delete of a file that isn't kept as its `.bak`. The new partition of any other job takes files as ever, as its settle leaves it: of a switch, of a move whose copy was whole or that ended, and one with another mark or with files and no mark.

What can't be read now, a settle may read later, so the hold stays where three looks can't tell (since 0.12.0-dev.357): the partition doesn't mount for want of memory or the like, its mark can't be read or has no id in it, or the disk's list can't be read. It stays for that connection, and the settle ends it whichever way it judges. It also stays while OPL's setting can't be read, names no partition OPL can use or is gone (`opl_move` can say `unread` or `elsewhere` then, or `opl_setting` `lost`), as it may be there again: until the settle, or until the user chooses OPL's partition. Only where the record itself can't be read is there no partition to name: Loadout Bay lets go then, as in `__common`, and asks again the next time it mounts a partition to write. `PART_MAKE` under the name of the unfinished partition gets `-EBUSY` too (since 0.12.0-dev.357), as the settle would take that one for the job's own.

**A settle never removes a partition OPL may have used** (since 0.12.0-dev.346). It removes the new partition of a move only where the record isn't `ready`: OPL's setting then never named it. From `ready` on the partition stays, whatever the setting says, as OPL may have been started from it, lost its setting and written its own `+OPL` since. The settle then says cancelled with `removed` 2 and puts the partition among those OPL left (`opl_left`). **Loadout says that the new partition was kept, as OPL may have used it,** names it, and offers `OPL_SWITCH` to it and `PART_REMOVE` with its question. It is whole as it was copied, but where OPL never went there it lacks what was saved in the old one since.

**A `__common/OPL` that grew over 1,024 bytes** before the settle (since 0.12.0-dev.346): nothing is renamed in such a folder, so the settle writes the record as it ends into a file of its own, `hdd0:__common/loadout-opl.cfg.end`, which stands above a record of the same id that says `moving`. It means nothing any more once another record is in place, and stays there. Only where a write beside OPL's setting was refused, or may have been (`why` 10 or 11), `OPL_CANCEL` still answers `-EOVERFLOW` and the hold stays, as a new file could take the setting's room; deletes are the way out. **PFS makes a folder smaller only from its end:** in the test with the real driver, 60 files removed with the newest first brought it back to 512 bytes, and with the oldest first or mixed it stayed at 1,536 for good. OPL's partition can't be changed then, on that disk, by Loadout: it doesn't make the folder anew, as OPL's setting lies in it.

**A lost setting** (`opl_setting=lost`, since 0.12.0-dev.344). `conf_hdd.cfg` can be read and holds no setting, as another file's bytes lie there, or it is gone though the record names another partition than `+OPL`. OPL then finds none of its files; they are all still there. Loadout says so, and offers the user to choose OPL's partition again: from the partitions `PART_LIST` tells whose names start with `+`, first the one OPL used by what Loadout knows on the PC. It sends the choice with `OPL_SWITCH`'s flag bit 1, first without the yes, which says whether the partition can be chosen and changes nothing. Afterwards it reads `CONSOLE_INFO` again. A job that was cut is over then, cancelled, or done where OPL was to be switched to the very partition chosen, with `why` 10 or 11: the disk may be failing. **No partition is removed**, as nobody can tell any more whether OPL used the new one meanwhile, so Loadout names it and offers `PART_REMOVE` with its question, never by itself. The lost file stays as `conf_hdd.cfg.lost`, which the guard never lets go: its room may be another file's. For the same reason a file lost later goes beside it, as `conf_hdd.cfg.lost2` to `.lost9` (since 0.12.0-dev.346; before, it replaced the first).

**A setting that can't be read** (`opl_setting=unread`) can't be chosen anew, as it may be whole: the disk may read it at the next try. A disk prepared on a PC can have a `__common` that was never formatted, which reads like this for good, and OPL uses `+OPL` there. So where nothing names another partition that may be OPL's, neither the record nor what Loadout knows on the PC nor a name in `PART_LIST` that Loadout gives OPL's partitions, Loadout says nothing of it at a Connect and works as ever. Where something does, Loadout writes nothing into `+OPL`, which Loadout Bay goes by meanwhile and may be the old one; Loadout Bay itself doesn't hold that back, nor while the setting is lost. The user is told that Loadout can't read which partition OPL uses and leaves OPL's partitions as they are, that games and OPL's files are untouched, that turning the PS2 off and on and connecting again can help, and that the hard disk may be failing if it stays so. PFS gives the same error where another file took the room of the setting's own block list, so a loss after a refused write can look like this too. Loadout Bay doesn't tell the two apart.

**What OPL does then**, by its source (`hddFindOPLPartition` in `hddsupport.c`; not tried on a PS2): it never asks for its partition, doesn't look for it, and has no menu for it. Where the setting's file doesn't open, it tries to write a new one that names `+OPL`, and uses `+OPL` whether or not that worked; where the disk has no `+OPL`, it makes one of 128 MB. Whether the new file comes to the disk isn't known: PFS keeps the first error until the partition is unmounted, so it most likely doesn't. Where the file opens and its text can't be read, OPL has no partition. So OPL offers the user no way to put it right, and Loadout promises none: a user whose OPL files are in `+OPL` sees them as before, any other one an OPL without them. Where OPL did write its new file, Loadout reads `+OPL` at the next Connect, and `opl_whole` or `OPL_SWITCH` leads back.

**A change of the partition list that waits** (`-EINPROGRESS`, -119, since 0.12.0-dev.345; "A header the disk refuses in its own place" under [`PART_REMOVE`](#45-part_remove)). The new partition may then still come or go, whatever the list says:

- A job that couldn't make it ends with `why` 7, status -119 and `removed` 0: it may still appear, not prepared for files.
- A move that was stopped, settled, or ended by a choice of OPL's partition, and whose new partition isn't surely gone, says `removed` 0 and status -119 beside `why` 0 or 11. One that failed for another reason keeps that reason's status and says `removed` 0; `apa_held` tells the rest. The -119 stays in the record for good, so it alone says nothing of now. **While `apa_held` is 1 Loadout says that the partition may still go or appear,** never that it is gone or that nothing changed. Once `apa_held` is 0 the list is what it is, and Loadout goes by `PART_LIST`: the partition is there or it is gone. The settle is over with that, so that a disk which never takes the write doesn't keep OPL from its way back.
- `OPL_SWITCH`, a choice too, answers -119 for a partition that such a change takes away, and nothing is changed.

### 47: OPL_MOVE

Request payload, 108 bytes:

| Offset | Size | Field |
|---|---|---|
| 0 | 4 | flags: bit 0, confirmed, is a yes from the user; another bit gets `-EINVAL` |
| 4 | 4 | the new partition's size in MiB: `512`, `1024`, `2048`, `4096` or `8192` |
| 8 | 36 | its name, NUL-padded, by `PART_MAKE`'s rules and starting with `+` |
| 44 | 36 | the partition OPL uses, as the user was told, NUL-padded |
| 80 | 12 | the PC's date, such as `2027-01-04`, NUL-padded; empty when there is none |
| 92 | 16 | the run tag of a restart to come, which is the job's id: 1 to 16 letters and digits, NUL-padded |

No reply payload, apart from a refusal's reason, 128 bytes as the guard's. Loadout Bay answers, in this order, nothing changed:

- `-EINVAL` for a payload that isn't as the table says; `-ENODEV` without a usable hard disk; `-EBUSY` while an install is open or a job runs.
- `-EACCES` with the reason: on an APA-Jail disk; when it can't be known for sure which partition OPL uses; when that one's name doesn't start with `+`; when Loadout Bay can't tell where it was started from.
- `-ESTALE` when OPL uses another partition than the one at 44.
- `-EBUSY` while a job that was cut isn't settled (`opl_move` says `stopped` or `switched`; `OPL_CANCEL` settles it), since 0.12.0-dev.343 whatever job it was; before, only while the unfinished partition of a move was still there. After a refused write a new job's first file could go over OPL's setting. Since 0.12.0-dev.350 it comes here for `OPL_MOVE`, with or without the confirmed flag: the unfinished partition may hold the only free place, or the very name, so another size or name is no way out, and the settle is. `OPL_SWITCH` says it with the yes, after the refusals below, and the one to the partition OPL uses already goes on, as it settles.
- `-EEXIST` for a name a partition has, in any case of its letters (since 0.12.0-dev.349), with or without the confirmed flag (since 0.12.0-dev.350; before, only with it).
- `-EFBIG` with the reason for a size the disk has no place for, with or without the confirmed flag (since 0.12.0-dev.349; before, the job began and ended in step 2 with `why` 7): one over `max_piece` ("This hard disk can't have a partition of that size."), or one that no free place in one piece holds before `limit`. Since 0.12.0-dev.350 with a reason of its own where Loadout Bay couldn't read up to where new partitions are safe, so that no size helps ("Loadout couldn't read where new partitions are safe on this hard disk, so it makes none."). **Loadout offers only the sizes that `PART_LIST`'s `fits` names**, 512 to 8192 of them, which goes by the same function; a list read some time ago can still be out of date.
- `-ECANCELED` without the confirmed flag, with the reason.
- `-EINVAL` for `+OPL` as the new name (since 0.12.0-dev.340): OPL falls back to it without its setting. A new name that doesn't start with `+`, a date in another form and a run tag with anything but letters and digits are found only here too, with the yes.
- `-EOVERFLOW` (-139), with the reason as a refusal has, when `__common/OPL` takes more than 1,024 bytes on the disk, or hasn't room there for the names Loadout puts beside OPL's setting (since 0.12.0-dev.340): PFS replaces a file in one step only where a folder's names lie in one of its blocks. That is about 35 files, where OPL has one. A move asks for 128 bytes more than it needs (since 0.12.0-dev.342), so that its switch back still fits when other programs have added a few files; `OPL_SWITCH` asks only that the folder isn't over 1,024 bytes. Nothing was changed. The reason says which of two it is (since 0.12.0-dev.349): with files of other programs there, that deleting them can help, the newest first, as PFS makes the folder smaller only from its end (above); with only OPL's setting and Loadout's own files left, which the guard keeps, that deleting files there no longer helps. Loadout shows the reason, and never promises that fewer files are enough.
- `-ENOSPC` when the new name doesn't fit in OPL's setting, of which Loadout Bay reads 511 bytes; `-ENOMEM` when the PS2 has no memory for the job's list; the disk's error.

A refused request changes nothing of what `OPL_STATUS` tells: the last job's end stays until it is settled or another begins (since 0.12.0-dev.350).

0: the job runs. What the list of the old partition finds, and whether the new one can be made, comes as the job's end.

### 48: OPL_SWITCH

Request payload, 104 bytes: as `OPL_MOVE`'s without the size, so the names are at 4 (the partition to go to) and 40, the date at 76 and the tag at 88. Flag bit 1, chosen (since 0.12.0-dev.344), gives OPL a lost setting again, below. The answers are `OPL_MOVE`'s, and:

- `-EACCES` with the reason for a partition OPL may not go to. It may go to one it left, to the new one of a move that is done, and since 0.12.0-dev.346 to one a settle kept (`removed` 2); never to one that a cut, cancelled or failed move left before its copy was whole, whatever the record says of its name, as its mark tells.
- `-ENOENT` for a partition that isn't there or holds nothing; the disk's error for one that doesn't open.

These two come only with the yes, so without the confirmed flag such a partition gets `-ECANCELED` like any other; so does a date or a run tag in another form, which gets `-EINVAL` with it.

A switch to the partition OPL uses already is over with its answer: it brings the record of a cut job up to date. Since 0.12.0-dev.341 the restart comes after it where Loadout Bay was started from any partition OPL left, and is then all that is still to do (step 6).

**With bit 1, chosen,** both names are the partition the user chose, and the date and the tag count for nothing. No job begins: it is done with its answer, and no restart follows. In this order, nothing changed up to the yes:

- `-EINVAL` for two different names; `-ENODEV`, `-EBUSY` as above; `-EACCES` with the reason on an APA-Jail disk, and when OPL's setting can't be read; `-EINVAL` for a name that doesn't start with `+`.
- `-ESTALE` when the setting isn't lost: it names a partition, any one, or OPL never had one.
- `-ENOENT` for a partition that isn't there, or holds none of OPL's folders (`CFG`, `ART`, `VMC`, `CD`, `DVD`, `THM`, `LNG`, `CHT`) and no `conf_opl.cfg`; the disk's error for one that doesn't open; `-EACCES` with the reason for the new partition of a move whose copy wasn't whole. Since 0.12.0-dev.346 that holds without the record too: a partition with the mark `loadout-move.cfg` that no record names as one OPL used can be chosen only with `loadout-move-whole.cfg` of the same id beside it; the old partition, or any other without a mark, always can. And the new partition of a move that was cut after its copy was whole can be chosen now, before or after its switch.
- `-ECANCELED` without the confirmed flag, with the reason.
- With the yes, still nothing changed: `-EOVERFLOW` with the reason for a `__common/OPL` over 1,024 bytes; `-EEXIST` when nine lost settings are kept there already (since 0.12.0-dev.346).

Then a record still `moving` is ended, the lost file renamed to `conf_hdd.cfg.lost`, or the first name after it that is free, and `hdd_partition=<name>`, as OPL writes it, written beside, read back and put in place by one rename. 0 once the disk gives it back. After an error or a power cut the setting is lost still, or as chosen; `CONSOLE_INFO` tells which, and the same choice can be made again.

### 49: OPL_STATUS

No request payload. Reply payload, 328 bytes:

| Offset | Size | Field |
|---|---|---|
| 0 | 4 | 1 while a job runs, else 0 |
| 4 | 4 | the job: 1 a move, 2 a switch, 0 none |
| 8 | 4 | its step: 1 the list, 2 the record and the new partition, 3 the copy, 4 the compare, 5 the switch, 6 Loadout Bay's own restart, the job done (since 0.12.0-dev.341) |
| 12 | 4 | 1 while `OPL_CANCEL` can stop it, else 0 |
| 16 | 4 | files done in this step: copied in step 3, compared in step 4 |
| 20 | 4 | the files there are, known once step 1 is over |
| 24 | 8 | bytes done in this step |
| 32 | 8 | the bytes there are |
| 40 | 4 | the state: 1 moving, 2 done, 3 cancelled, 4 failed. A job that is over and still says 1 is one whose end isn't known: OPL's setting couldn't be read back after the rename, and both partitions stay |
| 44 | 4 | why it failed: 1 the old partition, or the new one read back, 2 the new partition's writing, 3 the copy differs, 4 a memory card's copy lies in more than the 10 pieces OPL opens, 5 something can't be copied (a link, a file of 4 GiB or more, a path over 255 bytes, more files than 8 MB of memory list), 6 the new partition is too small, 7 it couldn't be made, 8 OPL's setting, 9 the record, 10 the hard disk refused a write beside OPL's setting, which may not last there (since 0.12.0-dev.340; it stands above any other reason, and with the states done and cancelled too, since dev.342), 11 a settle can't tell whether that happened, or only a power cut (since dev.343; its status is 0); 0 for none. 8 and 9 come with status `-EOVERFLOW` when `__common/OPL` grew too big meanwhile. A job that is done with 9 switched OPL and couldn't write so |
| 48 | 4 | the status that came with it, a negative errno or 0; -119 without a reason of its own: the new partition may still go or appear (since 0.12.0-dev.345). `-ENOSPC` is a partition with no room left, and `-EIO` a read or a write that the disk refused: until 0.12.0-dev.350 a refused write came as `-ENOSPC`, and a file whose last bytes couldn't be read could be copied, and compared, without a word |
| 52 | 4 | `removed`: 1 when a move that didn't end in its switch left no partition behind; 2 when its new partition was kept, whole, as OPL may have used it (since 0.12.0-dev.346, only after a settle or a choice); else 0, also while the disk's list waits with a change (status -119, above) |
| 56 | 16 | the job's id |
| 72 | 256 | the file or folder the reason is about, in the partition, its odd bytes as `%XX`, NUL-padded; empty for none, or where it doesn't fit |

Without a job since Loadout Bay started, and after a settle or a choice, the last one's end by its record, steps, counts and path all 0; all 0 without a record, and `-EIO` when it can't be read, `-ENODEV` without a usable hard disk, `-EBUSY` while an install is open. A job of this start is told whatever the disk does. In step 2 the answer may take as long as the disk's driver does, a few seconds.

### 50: OPL_CANCEL

Request payload, 20 bytes: what to do (4 bytes) and an id (16 bytes, NUL-padded). No reply payload. Another size, or another number than the two below, gets `-EINVAL`.

- **0, stop:** the job ends at its next step, and the new partition is removed. `-EBUSY` from the switch on, and for a switch; `-ESTALE` for another id than the job's (all zeros: whichever runs); `-ENOENT` without a job, and nothing is settled then.
- **1, settle:** ends a job that a power cut stopped, by the id in `opl_move`. One cut before the switch: the new partition is removed when it is the job's (it doesn't open, holds the job's mark, or holds nothing) and its copy wasn't whole yet, and the record says cancelled, with `removed`: 2 for a whole copy, which stays (since 0.12.0-dev.346). One cut after it: the record says done. `-EBUSY` while a job runs or an install is open; `-ENODEV` without a usable hard disk; `-ENOENT` when there is nothing to settle; `-ESTALE` for another id than the record's; `-EIO` when it can't be read which partition OPL uses, nothing changed.

A power cut in a settle leaves it to be settled again.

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
| -2 | `ENOENT` | no game partition, file or folder with that name, no partition `PART_REMOVE` names, no OPL partition, or no install open |
| -20 | `ENOTDIR` | `conf_hdd.cfg` names OPL's partition in a form Loadout Bay won't use: an empty name, or one with anything but letters, digits, `+`, `_`, `.` and `-`; or a folder in a path is a file |
| -5 | `EIO` | the hard disk driver failed, a header read back differs from the one written, or a saved ELF read back differs; also a stick, a memory card or a partition that failed in a read, a write or a delete, a file system error that would read as `-EACCES` or `-ECANCELED`, and a partition that is still there after the driver removed it |
| -8 | `ENOEXEC` | the ELF sent cannot be started |
| -12 | `ENOMEM` | not enough of the PS2's memory: for the ELF sent, for the list of a `PATH_DELETE` in steps, or for `OPL_MOVE`'s |
| -13 | `EACCES` | the guard never allows this change (Never), `CARD_FORMAT`'s rule refuses the card, or `PATH_SETINFO` would set a mode on a place that is more than the card's question, or on a folder holding one, `PART_REMOVE` names a partition that stays, `PART_MAKE` finds an APA-Jail disk, or a delete would take something marked read-only on the USB stick; the reply carries the reason |
| -16 | `EBUSY` | an install is open; for `INSTALL_END` and `INSTALL_FINISH`, its check runs; on the USB stick, a file shares its content with its `.part` or `.bak` after a rename cut short; OPL's partition is being changed (since 0.12.0-dev.339); a change in `__common`, or `PART_REMOVE` of a partition OPL's record names, while a cut change isn't settled (since 0.12.0-dev.344), or a change in the partition that settle would remove (since 0.12.0-dev.353), or `PART_MAKE` under its name (since 0.12.0-dev.357); for `OPL_CANCEL`, the job can't be stopped any more |
| -17 | `EEXIST` | the partition name (for `PART_MAKE` in any case) or the disc ID is already on the disk, a memory card of that name is in `VMC`, a file has the name `PATH_MKDIR` was to give a folder, `PATH_RENAME`'s new name is taken, or a file or folder has the name a `PATH_WRITE` with the new card file flag was to make |
| -18 | `EXDEV` | `PATH_RENAME`'s new path is in another folder |
| -19 | `ENODEV` | no usable hard disk; for a path on a memory card, no formatted PS2 memory card in its slot; for one on the USB stick, no stick; for `CARD_FORMAT`, no PS2 memory card in the slot |
| -21 | `EISDIR` | a folder has the name of the file to read or write |
| -22 | `EINVAL` | the request payload has the wrong size, or cannot be a game; a path that breaks the rules, a change of a launcher's settings file's name in another case on the hard disk or a memory card, a path field without a NUL, or a flag Loadout Bay doesn't know; a `PATH_TREE` or `PATH_DELETE` "go on" without the count or delete of that path; the new card file flag off a memory card or in a place that isn't only the card's question; a `PATH_SETINFO` mode bit other than the permission ones |
| -27 | `EFBIG` | the game or the new partition would end past the APA area of an APA-Jail disk, or past the first 128 GiB of a disk Sony's software reads; for `OPL_MOVE`, a size the disk has no place for, with the reason (since 0.12.0-dev.349) |
| -24 | `EMFILE` | a memory card's or the stick's driver has too many files open |
| -28 | `ENOSPC` | the game's partitions do not fit on the disk, or would need more sub-partitions than APA allows; a new partition doesn't fit in one piece; or a file does not fit in its partition, on its memory card or on the stick |
| -30 | `EROFS` | the USB stick is write-protected |
| -32 | `EPIPE` | the game's data stopped before its last byte, or a file's `.part`, or a new card file, does not have the size its commit names |
| -90 | `ENOTEMPTY` | a memory card's folder to delete still holds something |
| -91 | `ENAMETOOLONG` | a file to write has a name over 59 bytes (26 on a memory card, 31 with the new card file flag), a name on a memory card is over 31 bytes, a folder holds paths longer than PFS allows, or `ELF_RUN` can't give a new Loadout Bay the path this one was started from |
| -133 | `ESTALE` | a change to a memory card whose slot had another card put in, or a card where there was none, while the connection's setup was found or since, or whose look failed as it was found (since 0.12.0-dev.142); until the connection ends (since 0.12.0-dev.134); also an operation on a card that meets its driver's "another card was put in" (since 0.12.0-dev.135); a change on a USB stick swapped since the connection's first look at it, and `PLACE_SPACE` of a stick swapped while it was counted (since 0.12.0-dev.265) |
| -134 | `ENOTSUP` | a folder renamed on a memory card; `PATH_SETINFO` off a memory card; from a Loadout Bay before 0.12.0-dev.37, a path on a memory card or the USB stick, which it doesn't read or change |
| -139 | `EOVERFLOW` | `__common/OPL` has no safe room for `OPL_MOVE` or `OPL_SWITCH`: it holds too many files, or did and stayed big; the reply carries the reason (since 0.12.0-dev.340). For `OPL_CANCEL`, it got them since the job began, and the record stays as it is |
| -138 | `EILSEQ` | the check found that the copy on the disk differs from what the PC sent |
| -140 | `ECANCELED` | the guard allows this change, `CARD_FORMAT`, `PART_MAKE` or `PART_REMOVE` only with a yes from the user (Confirm), and the request has no confirmed flag; the reply carries the reason |
| -119 | `EINPROGRESS` | the hard disk took only a part of a change of its list of games and partitions, so that change may still be made later, by the next change or at the next start of Loadout Bay: the change asked for, or an earlier one that refuses it; or a partition such a change takes away was to be written in (since 0.12.0-dev.345; see "A header the disk refuses in its own place" under `PART_REMOVE`) |
| -71 | `EPROTO` | no successful `HELLO` on this connection yet |
| -88 | `ENOSYS` | unknown command, or one newer than this Loadout Bay |
| -123 | `EPROTONOSUPPORT` | the protocol versions differ |
