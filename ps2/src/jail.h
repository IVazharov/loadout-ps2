// APA-Jail: a hard disk set up by PSBBN Definitive keeps its APA partitions in the first part of the
// disk and puts a PC partition table in sector 0 beside the APA header, so the rest of the disk can
// hold other partitions (RECOVERY, and an exFAT one for OPL's games). The APA driver doesn't know
// where its part ends, so Loadout Bay reads it here and refuses a game that would end past it.
//
// The fence: Sony's own hard disk driver addresses 28 bits of sectors, so Sony's HDD-OSD (the HDD Browser) and the
// original PSBBN hang once the partition list reaches past 128 GiB. On a disk they read, new partitions end within
// it too (jail_fence).
//
// jail_parse, jail_append, jail_fence, jail_fence_cause, jail_hdd_osd_48bit and the jail_room functions are pure C,
// tested on the PC (`make -C ps2 test`).

#ifndef JAIL_H
#define JAIL_H

#define JAIL_SECTOR_BYTES 512

// 128 GiB in 512-byte sectors: past it, Sony's 28-bit driver wraps to the disk's start.
#define JAIL_SONY_END 268435456ull

// What jail_fence weighs beside the APA-Jail area's end, found in the disk's __system partition.
#define JAIL_SYSTEM_UNREAD 1u // __system is there but couldn't be read, so what starts the PS2 isn't known
#define JAIL_PSBBN 2u         // p2lboot/osdboot.elf: PSBBN's own start, with Sony's 28-bit driver
#define JAIL_HDD_OSD 4u       // osd/hosdsys.elf, osd100/hosdsys.elf or osd100/OSDSYS_A.XLF not known to be 48-bit
#define JAIL_HOSDMENU 8u      // osdmenu/hosdmenu.elf, which gives HDD-OSD a 48-bit driver

// The bytes of a SHA-256.
#define JAIL_HASH_BYTES 32

// Reads sector 0: 0 and *apa_end = 0 when the disk isn't APA-Jail; 1 and *apa_end = the first
// partition-table entry's start + size (512-byte sectors), where the APA area ends, when it is;
// -EINVAL for the APA-Jail mark without a usable first entry (type 0x17, a size).
int jail_parse(const unsigned char sector0[JAIL_SECTOR_BYTES], unsigned long long *apa_end);

// Reads sector 0 of the hard disk (read only), then jail_parse. -EIO when the read fails.
int jail_limit(unsigned long long *apa_end);

// Where a partition list that ends at `end` would end after a part of `length` sectors (a power of
// two) is added at its end: the driver starts the part on the next multiple of its length, filling
// the space before it with empty partitions, when no empty partition is big enough for it.
unsigned long long jail_append(unsigned long long end, unsigned long long length);

// Where new partitions must end on a disk, in sectors, 0 for anywhere: the APA-Jail area's end (jail_end, 0 when
// the disk isn't APA-Jail), and at most JAIL_SONY_END when Sony's 28-bit software reads the disk: PSBBN's start, an
// HDD-OSD copy not known to be 48-bit (but not on an APA-Jail disk with HOSDMenu and no PSBBN, as PSBBN Definitive's
// HOSDMenu install sets it up), or a __system that can't be read. found holds the JAIL_ flags. disk_end is the disk's
// size in sectors, 0 when it couldn't be read: a limit at or past it is none, as nothing ends past the disk (Sony's
// 40 GB disk is whole for its driver), and an unknown size keeps the limit.
unsigned long long jail_fence(unsigned long long jail_end, unsigned found, unsigned long long disk_end);

// What a limit from jail_fence keeps new partitions within, as Loadout words it: nothing (no limit), the first 128 GiB
// of a disk Sony's software reads, or an APA-Jail disk's area (jail set), also where 128 GiB ends it, as PSBBN
// Definitive's area is what PSBBN reads.
#define JAIL_CAUSE_NONE 0
#define JAIL_CAUSE_SONY 1
#define JAIL_CAUSE_AREA 2
int jail_fence_cause(unsigned long long limit, int jail);

// 1 when hash is the SHA-256 of an HDD-OSD copy known to use a 48-bit driver, else 0. HOSDMenu's README names one:
// the cracked HDD-OSD from the Sony Utility Disc Compilation 4.
int jail_hdd_osd_48bit(const unsigned char hash[JAIL_HASH_BYTES]);

// The room a fence leaves, counted over the partition list in disk order (hdd0:'s listing): the list's end, the
// sectors between it and limit, and whether a partition, empty or not, already ends past limit (Loadout 0.11 or
// another tool could have put one there, and Sony's software walks every one). Only the room after the list's end
// counts, as the check before a partition is made (jail_check_room) counts on that alone: a game that would fit only
// in an empty partition below it is refused all the same. A limit of 0 is no fence.
struct jail_room
{
    unsigned long long end;
    unsigned long long room;
    int past;
};

void jail_room_start(struct jail_room *room);
// One partition of the list, main or sub, empty or not, after the ones before it: its length in sectors.
void jail_room_add(struct jail_room *room, unsigned long long limit, unsigned long long length);
// After the last: the room between the list's end and limit.
void jail_room_end(struct jail_room *room, unsigned long long limit);

// Walks the disk's partition list (read only) into room. 0, or a negative errno when it can't be read.
int jail_walk(unsigned long long limit, struct jail_room *room);

// 0 when a partition of length sectors added at the list's end would end within limit (or limit is 0), -EFBIG when
// it would end past it: checked before the partition is made, as the driver writes its header and the empty
// partitions that align it at once. A negative errno when the list can't be read.
int jail_check_room(unsigned long long length, unsigned long long limit);

// 0 when every part of the open partition fd ends within limit (or limit is 0), -EFBIG when one ends past it, -EIO
// when the driver can't say.
int jail_check_partition(int fd, unsigned long long limit);

#endif
