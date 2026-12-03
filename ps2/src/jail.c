// APA-Jail detection. See jail.h.
// Reading a raw sector has no POSIX form, so jail_limit calls fileXio directly.
#define NEWLIB_PORT_AWARE

#include "jail.h"

#include <errno.h>
#include <string.h>

#ifdef _EE
#include <tamtypes.h>
#include <fileXio_rpc.h>
#include <hdd-ioctl.h>
#include <io_common.h>
#include <iox_stat.h>
#endif

// PSBBN Definitive's installer writes "APAJ-A2" and a NUL at 0xE0, in the APA header's padding;
// any "APAJ" there is taken for a jail, so a variant we haven't seen is fenced too.
#define MARK_OFFSET 0xE0
#define MARK "APAJ"
#define MARK_BYTES 4

// The PC partition table's first entry: its type at +4, its first sector and its size in sectors
// (little-endian) at +8 and +12. The APA area's type is 0x17.
#define ENTRY_OFFSET 0x1BE
#define ENTRY_TYPE 4
#define ENTRY_START 8
#define ENTRY_SIZE 12
#define APA_AREA_TYPE 0x17

static unsigned long long read_u32(const unsigned char *at)
{
    return (unsigned long long)at[0] | (unsigned long long)at[1] << 8 | (unsigned long long)at[2] << 16
           | (unsigned long long)at[3] << 24;
}

int jail_parse(const unsigned char sector0[JAIL_SECTOR_BYTES], unsigned long long *apa_end)
{
    *apa_end = 0;
    if (memcmp(sector0 + MARK_OFFSET, MARK, MARK_BYTES) != 0)
    {
        return 0;
    }

    const unsigned char *entry = sector0 + ENTRY_OFFSET;
    unsigned long long size = read_u32(entry + ENTRY_SIZE);
    if (entry[ENTRY_TYPE] != APA_AREA_TYPE || size == 0)
    {
        return -EINVAL;
    }

    *apa_end = read_u32(entry + ENTRY_START) + size;
    return 1;
}

unsigned long long jail_append(unsigned long long end, unsigned long long length)
{
    return (end + length - 1) / length * length + length;
}

unsigned long long jail_fence(unsigned long long jail_end, unsigned found, unsigned long long disk_end)
{
    // HOSDMenu swaps a 48-bit driver into HDD-OSD; PSBBN Definitive's HOSDMenu install keeps its APA area past 128 GiB
    // on purpose, and its full install keeps it within. PSBBN's own start still has Sony's driver.
    int hosdmenu_jail = jail_end != 0 && (found & JAIL_HOSDMENU) != 0;
    int sony = (found & (JAIL_SYSTEM_UNREAD | JAIL_PSBBN)) != 0 || ((found & JAIL_HDD_OSD) != 0 && !hosdmenu_jail);
    unsigned long long limit = jail_end;
    if (sony && (jail_end == 0 || jail_end > JAIL_SONY_END))
    {
        limit = JAIL_SONY_END;
    }

    // Nothing ends past the disk's end, so a limit there or past it keeps nothing out: a disk of 128 GiB or less is
    // whole for Sony's driver.
    return disk_end != 0 && limit >= disk_end ? 0 : limit;
}

int jail_fence_cause(unsigned long long limit, int jail)
{
    return limit == 0 ? JAIL_CAUSE_NONE : jail ? JAIL_CAUSE_AREA : JAIL_CAUSE_SONY;
}

// HOSDMenu's README (pcm720/OSDMenu at f0b6989, README.md line 32): "cracked HDD OSD with 48-bit LBA support from
// the Sony Utility Disc Compilation 4 disc". The original 1.10's, on line 31, is Sony's 28-bit copy.
static const unsigned char hdd_osd_48bit[][JAIL_HASH_BYTES] = {
    {0x65, 0x36, 0x0a, 0x6c, 0x21, 0x0b, 0x36, 0xde, 0xf9, 0x24, 0x77, 0x0f, 0x23, 0xd5, 0x56, 0x53,
     0x82, 0xb5, 0xfa, 0x45, 0x19, 0xef, 0x0b, 0xb8, 0xdd, 0xf5, 0xc5, 0x56, 0x53, 0x1e, 0xec, 0x14},
};

int jail_hdd_osd_48bit(const unsigned char hash[JAIL_HASH_BYTES])
{
    for (size_t i = 0; i < sizeof(hdd_osd_48bit) / sizeof(hdd_osd_48bit[0]); i++)
    {
        if (memcmp(hash, hdd_osd_48bit[i], JAIL_HASH_BYTES) == 0)
        {
            return 1;
        }
    }

    return 0;
}

void jail_room_start(struct jail_room *room)
{
    room->end = 0;
    room->room = 0;
    room->past = 0;
}

void jail_room_add(struct jail_room *room, unsigned long long limit, unsigned long long length)
{
    room->end += length;
    if (limit != 0 && room->end > limit)
    {
        room->past = 1;
    }
}

void jail_room_end(struct jail_room *room, unsigned long long limit)
{
    if (limit != 0 && room->end < limit)
    {
        room->room += limit - room->end;
    }
}

#ifdef _EE
int jail_limit(unsigned long long *apa_end)
{
    static hddAtaTransfer_t request;
    static unsigned char sector0[JAIL_SECTOR_BYTES] __attribute__((aligned(64)));
    request.lba = 0;
    request.size = 1;
    *apa_end = 0;
    if (fileXioDevctl("hdd0:", HDIOC_READSECTOR, &request, sizeof(request), sector0, sizeof(sector0)) != 0)
    {
        return -EIO;
    }

    return jail_parse(sector0, apa_end);
}

static int is_driver_error(int result)
{
    return result < 0 && result > -4096;
}

int jail_walk(unsigned long long limit, struct jail_room *room)
{
    jail_room_start(room);
    int dir = fileXioDopen("hdd0:");
    if (dir < 0)
    {
        return dir;
    }

    // The listing runs from __mbr at sector 0 through every partition, sub-partitions and empty ones included, with
    // no gaps. Its read gives the length of a partition's name, 0 for an empty name, and 0 with nothing read at the
    // end: the size tells them apart.
    iox_dirent_t entry;
    int result;
    for (;;)
    {
        entry.stat.size = 0;
        result = fileXioDread(dir, &entry);
        if (result < 0 || entry.stat.size == 0)
        {
            break;
        }

        jail_room_add(room, limit, entry.stat.size);
    }

    fileXioDclose(dir);
    jail_room_end(room, limit);
    return result < 0 ? result : 0;
}

int jail_check_room(unsigned long long length, unsigned long long limit)
{
    if (limit == 0)
    {
        return 0;
    }

    struct jail_room room;
    int status = jail_walk(limit, &room);
    if (status < 0)
    {
        return status;
    }

    return jail_append(room.end, length) > limit ? -EFBIG : 0;
}

int jail_check_partition(int fd, unsigned long long limit)
{
    if (limit == 0)
    {
        return 0;
    }

    int subs = fileXioIoctl2(fd, HIOCNSUB, NULL, 0, NULL, 0);
    if (subs < 0)
    {
        return subs;
    }

    for (u32 i = 0; i <= (u32)subs; i++)
    {
        int start = fileXioIoctl2(fd, HIOCGETPARTSTART, &i, sizeof(i), NULL, 0);
        int length = fileXioIoctl2(fd, HIOCGETSIZE, &i, sizeof(i), NULL, 0);
        if (is_driver_error(start) || is_driver_error(length))
        {
            return -EIO;
        }

        if ((unsigned long long)(u32)start + (u32)length > limit)
        {
            return -EFBIG;
        }
    }

    return 0;
}
#endif
