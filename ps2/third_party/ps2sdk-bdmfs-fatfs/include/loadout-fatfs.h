// Loadout: the calls Loadout's build of the stick's FAT driver (loadout-fatfs.irx) adds to ps2sdk's bdmfs_fatfs, made
// with fileXioDevctl on "mass0:" (the unit's volume); README.md says why. Shared by the driver and Loadout Bay, and tested
// on the PC (`make -C ps2 test`, tests/fatfs_test.c). Every field is a little-endian u32. Not ps2sdk's: MIT, as Loadout's
// own code.

#ifndef LOADOUT_FATFS_H
#define LOADOUT_FATFS_H

// The volume's room: its clusters, its free clusters, the bytes in a cluster, its serial and the driver's change count, 20
// bytes. Free clusters come from FatFs's own count when it holds one (FAT32's FSINFO, kept since), else from counting the
// FAT (exFAT: its allocation bitmap), which may read megabytes, so it is counted in steps: the argument says how many of
// its sectors one call reads at most (LOADOUT_FATFS_STEP_BYTES), and the call answers 0 once the count is whole, with the
// free clusters in the reply, or the sectors counted so far (more than the call was given), with the free clusters among
// them: the caller calls again with both and the change count the count's first call answered, from the same request or a
// later one. FatFs keeps a whole count, as f_getfree does, and so answers the next ROOM at once, from any connection: one
// made in one call, and one made in steps while the change count didn't move since their first call (loadout_fatfs_keeps).
// A call with no argument counts it all. A volume's sectors are 512 bytes.
#define LOADOUT_FATFS_ROOM 0x4C01
#define LOADOUT_FATFS_ROOM_BYTES 20
// The volume's mark, as a change looks again, with nothing counted: its clusters, the bytes in a cluster and its serial,
// 12 bytes. 0, or an error.
#define LOADOUT_FATFS_MARK 0x4C02
#define LOADOUT_FATFS_MARK_BYTES 12
// ROOM's argument: the most sectors this call counts (0: all), the sectors the calls before counted (0 at the start), the
// free clusters they found, and the change count the count's first call answered (anything at the start).
#define LOADOUT_FATFS_STEP_BYTES 16
// The largest free block of the IOP's memory, 4 bytes: sysmem's QueryMaxFreeMemSize, which takes nothing, so no driver
// that allocates meanwhile, such as a USB stick's as it attaches, can miss it. Asked of this driver as Loadout's own
// module on the IOP; no volume is needed, only the driver loaded. 0, or an error.
#define LOADOUT_FATFS_IOP_FREE 0x4C03
#define LOADOUT_FATFS_IOP_FREE_BYTES 4

// What ROOM and MARK tell of a volume (MARK has no free count).
struct loadout_fatfs_volume
{
    unsigned clusters;      // the data clusters, FatFs's n_fatent less its 2 reserved entries
    unsigned free;          // the free ones among them (so far, while a count goes on)
    unsigned cluster_bytes; // a cluster's bytes: its sectors times 512
    unsigned serial;        // the volume's serial number, as the PC's format wrote it
    unsigned changes;       // the driver's change count (ROOM): it moves with every change on a volume, mount and unmount
};

// ROOM's argument.
struct loadout_fatfs_step
{
    unsigned sectors; // the most to count in this call, 0 for all
    unsigned done;    // the sectors the calls before counted
    unsigned free;    // the free clusters they found
    unsigned since;   // the change count the count's first call answered
};

static inline void loadout_fatfs_put(unsigned char *at, unsigned value)
{
    at[0] = (unsigned char)value;
    at[1] = (unsigned char)(value >> 8);
    at[2] = (unsigned char)(value >> 16);
    at[3] = (unsigned char)(value >> 24);
}

static inline unsigned loadout_fatfs_get(const unsigned char *at)
{
    return (unsigned)at[0] | (unsigned)at[1] << 8 | (unsigned)at[2] << 16 | (unsigned)at[3] << 24;
}

// ROOM's reply: clusters at 0, free at 4, cluster bytes at 8, serial at 12, the driver's change count at 16.
static inline void loadout_fatfs_room_put(unsigned char *out, const struct loadout_fatfs_volume *volume)
{
    loadout_fatfs_put(out, volume->clusters);
    loadout_fatfs_put(out + 4, volume->free);
    loadout_fatfs_put(out + 8, volume->cluster_bytes);
    loadout_fatfs_put(out + 12, volume->serial);
    loadout_fatfs_put(out + 16, volume->changes);
}

static inline void loadout_fatfs_room_get(const unsigned char *in, struct loadout_fatfs_volume *volume)
{
    volume->clusters = loadout_fatfs_get(in);
    volume->free = loadout_fatfs_get(in + 4);
    volume->cluster_bytes = loadout_fatfs_get(in + 8);
    volume->serial = loadout_fatfs_get(in + 12);
    volume->changes = loadout_fatfs_get(in + 16);
}

// MARK's reply: clusters at 0, cluster bytes at 4, serial at 8.
static inline void loadout_fatfs_mark_put(unsigned char *out, const struct loadout_fatfs_volume *volume)
{
    loadout_fatfs_put(out, volume->clusters);
    loadout_fatfs_put(out + 4, volume->cluster_bytes);
    loadout_fatfs_put(out + 8, volume->serial);
}

static inline void loadout_fatfs_mark_get(const unsigned char *in, struct loadout_fatfs_volume *volume)
{
    volume->clusters = loadout_fatfs_get(in);
    volume->free = 0;
    volume->cluster_bytes = loadout_fatfs_get(in + 4);
    volume->serial = loadout_fatfs_get(in + 8);
    volume->changes = 0;
}

// ROOM's argument: sectors at 0, done at 4, free at 8, since at 12.
static inline void loadout_fatfs_step_put(unsigned char *out, const struct loadout_fatfs_step *step)
{
    loadout_fatfs_put(out, step->sectors);
    loadout_fatfs_put(out + 4, step->done);
    loadout_fatfs_put(out + 8, step->free);
    loadout_fatfs_put(out + 12, step->since);
}

static inline void loadout_fatfs_step_get(const unsigned char *in, struct loadout_fatfs_step *step)
{
    step->sectors = loadout_fatfs_get(in);
    step->done = loadout_fatfs_get(in + 4);
    step->free = loadout_fatfs_get(in + 8);
    step->since = loadout_fatfs_get(in + 12);
}

// Whether FatFs keeps the count a ROOM call with step has just ended with status (0: whole, as f_getfree keeps one): one
// made in this one call (done 0 at its start), or one made in steps whose first call answered the change count changes
// the driver has now, as nothing changed on any volume between its steps, which may come from several requests. Else a
// change between two steps may have left the count wrong, which FatFs would then keep up to date from (and FatFs takes a
// count of 0 as a full stick).
int loadout_fatfs_keeps(const struct loadout_fatfs_step *step, unsigned changes, int status);

// The kinds of table a count reads.
#define LOADOUT_FATFS_FAT16 2 // two bytes an entry, 0 free
#define LOADOUT_FATFS_FAT32 4 // four bytes an entry, free when its low 28 bits are 0
#define LOADOUT_FATFS_EXFAT 0 // exFAT's allocation bitmap: one bit a cluster, 0 free

// The table a count reads, as FatFs's f_getfree reads it: a FAT's entries from entry 0 on (its 2 reserved ones are never
// 0, so never free), or the bitmap's bits from cluster 2 on.
struct loadout_fatfs_table
{
    unsigned kind;         // LOADOUT_FATFS_FAT16, LOADOUT_FATFS_FAT32 or LOADOUT_FATFS_EXFAT
    unsigned entries;      // a FAT's entries (FatFs's n_fatent), or the bitmap's bits (n_fatent - 2)
    unsigned sector_bytes; // 512
};

// The sectors the table takes.
unsigned loadout_fatfs_sectors(const struct loadout_fatfs_table *table);

// The most sectors of the table one read of the count takes (LOADOUT_FATFS_BATCH * 512 bytes, 8 KiB): over USB 1.1 a read
// of one sector costs about as much as one of several, so a FAT32 FAT of 64 MiB (a 256 GB stick's with no count of its
// own) is read in 8,192 reads, not 131,072.
#define LOADOUT_FATFS_BATCH 16

// Counts the free clusters of table in sectors from *done on, at most sectors of them (0: all), adding them to *free and
// moving *done on; read puts count sectors of the table from index on (0 its first) into buffer, 0 or a negative errno;
// buffer holds batch sectors (sector_bytes each), so each read takes at most batch, and never past the step's end. Returns
// 0 once *done is the table's end, else *done (more than it was), or read's error, with *done and *free as they were after
// the last read whole. A *done past the table's end, or a batch of 0, is -EINVAL.
int loadout_fatfs_count(const struct loadout_fatfs_table *table, unsigned *done, unsigned *free, unsigned sectors,
                        int (*read)(void *context, unsigned index, unsigned count, unsigned char *buffer), void *context,
                        unsigned char *buffer, unsigned batch);

// A read of count sectors from first into buffer takes the sector FatFs holds in its window (window_sector, its bytes at
// window) in its slot when it lies among them, as it may be newer than the stick's: changed and not yet written.
void loadout_fatfs_window(unsigned char *buffer, unsigned long long first, unsigned count, unsigned long long window_sector,
                          const unsigned char *window, unsigned sector_bytes);

#endif
