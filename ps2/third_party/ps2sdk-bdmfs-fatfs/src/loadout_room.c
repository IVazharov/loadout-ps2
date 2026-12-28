// Loadout: the count of a volume's free clusters in steps (include/loadout-fatfs.h), for the driver's LOADOUT_FATFS_ROOM.
// It counts as FatFs's f_getfree does, over the same entries or bits, a sector at a time. Not ps2sdk's: MIT, as Loadout's
// own code.

#include "loadout-fatfs.h"

#include <errno.h>

// The entries (or bits) a sector of the table holds.
static unsigned per_sector(const struct loadout_fatfs_table *table)
{
    return table->kind == LOADOUT_FATFS_EXFAT ? table->sector_bytes * 8 : table->sector_bytes / table->kind;
}

unsigned loadout_fatfs_sectors(const struct loadout_fatfs_table *table)
{
    unsigned each = per_sector(table);
    return table->entries / each + (table->entries % each != 0 ? 1 : 0);
}

// The free clusters among the first entries of a sector of the table.
static unsigned free_in(const struct loadout_fatfs_table *table, const unsigned char *sector, unsigned entries)
{
    unsigned free = 0;
    for (unsigned i = 0; i < entries; i++)
    {
        switch (table->kind)
        {
        case LOADOUT_FATFS_FAT16:
            free += (sector[2 * i] | sector[2 * i + 1]) == 0 ? 1 : 0;
            break;
        case LOADOUT_FATFS_FAT32:
            free += (loadout_fatfs_get(sector + 4 * i) & 0x0FFFFFFFu) == 0 ? 1 : 0;
            break;
        default:
            free += (sector[i / 8] >> (i % 8) & 1) == 0 ? 1 : 0;
            break;
        }
    }

    return free;
}

void loadout_fatfs_window(unsigned char *buffer, unsigned long long first, unsigned count, unsigned long long window_sector,
                          const unsigned char *window, unsigned sector_bytes)
{
    if (window_sector >= first && window_sector - first < count)
    {
        unsigned char *slot = buffer + (window_sector - first) * sector_bytes;
        for (unsigned i = 0; i < sector_bytes; i++)
        {
            slot[i] = window[i];
        }
    }
}

int loadout_fatfs_count(const struct loadout_fatfs_table *table, unsigned *done, unsigned *free, unsigned sectors,
                        int (*read)(void *context, unsigned index, unsigned count, unsigned char *buffer), void *context,
                        unsigned char *buffer, unsigned batch)
{
    unsigned total = loadout_fatfs_sectors(table);
    if (*done > total || batch == 0)
    {
        return -EINVAL;
    }

    unsigned each = per_sector(table);
    unsigned end = sectors == 0 || total - *done <= sectors ? total : *done + sectors;
    while (*done < end)
    {
        // As many sectors as the buffer holds, never past the step's end: a read of several costs about as much as one.
        unsigned count = end - *done < batch ? end - *done : batch;
        int status = read(context, *done, count, buffer);
        if (status < 0)
        {
            return status;
        }

        unsigned counted = 0;
        for (unsigned i = 0; i < count; i++)
        {
            unsigned left = table->entries - (*done + i) * each;
            counted += free_in(table, buffer + i * table->sector_bytes, left < each ? left : each);
        }

        *free += counted;
        *done += count;
    }

    return *done == total ? 0 : (int)*done;
}

int loadout_fatfs_keeps(const struct loadout_fatfs_step *step, unsigned changes, int status)
{
    return status == 0 && (step->done == 0 || step->since == changes);
}
