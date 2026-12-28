// The hard disk as the job that moves OPL's partition asks it (struct oplmove_io, oplmove.h), through fileXio: pfs0: for the
// partition OPL uses and for __common, pfs1: for the new one. Only the PS2 has this; the tests have a disk in memory.

// Mounting and PFS file access have no POSIX form here, so this file calls fileXio directly.
#define NEWLIB_PORT_AWARE

#include "opljob.h"

#include "files.h"
#include "loadout-hdd.h"
#include "parts.h"
#include "paths.h"
#include "paths_internal.h"
#include "setup.h"

#include <errno.h>
#include <hdd-ioctl.h>
#include <io_common.h>
#include <iox_stat.h>
#include <stdio.h>
#include <string.h>

#include <fileXio_rpc.h>

// "pfs0:/", a path, and its NUL.
#define IO_BYTES (6 + OPLMOVE_PATH_BYTES)

static const char *const units[2] = {"pfs0:", "pfs1:"};
// Which are mounted: what settle_disk flushes.
static int mounted[2];
static int folder = -1;
// What a new partition's place goes by, found before the job (opljob_prepare).
static struct parts_disk facts;

static const char *io_path(int at, const char *path, char *text)
{
    snprintf(text, IO_BYTES, "%s/%s", units[at], path);
    return text;
}

static int disk_mount(void *context, int at, const char *partition, int writable)
{
    (void)context;
    char device[48];
    snprintf(device, sizeof(device), "hdd0:%s", partition);
    int status = fileXioMount(units[at], device, writable ? FIO_MT_RDWR : FIO_MT_RDONLY);
    mounted[at] = status >= 0;
    return status;
}

static int disk_unmount(void *context, int at)
{
    (void)context;
    int status = fileXioUmount(units[at]);
    mounted[at] = mounted[at] && status < 0;
    return status;
}

static int disk_first(void *context, int at, const char *path)
{
    (void)context;
    char text[IO_BYTES];
    folder = fileXioDopen(io_path(at, path, text));
    return folder;
}

static int disk_next(void *context, char *name, size_t size, int *kind, u64 *bytes, u8 time[8])
{
    (void)context;
    static iox_dirent_t entry;
    int status = fileXioDread(folder, &entry);
    if (status <= 0)
    {
        return status;
    }

    size_t length = strnlen(entry.name, sizeof(entry.name));
    if (length >= size)
    {
        return -ENAMETOOLONG;
    }

    memcpy(name, entry.name, length);
    name[length] = '\0';
    *kind = FIO_S_ISREG(entry.stat.mode) ? OPLMOVE_FILE : FIO_S_ISDIR(entry.stat.mode) ? OPLMOVE_FOLDER : OPLMOVE_OTHER;
    *bytes = (u64)entry.stat.hisize << 32 | entry.stat.size;
    memcpy(time, entry.stat.mtime, 8);
    return 1;
}

static int disk_shut(void *context)
{
    (void)context;
    int status = fileXioDclose(folder);
    folder = -1;
    return status;
}

static int disk_make_folder(void *context, int at, const char *path)
{
    (void)context;
    char text[IO_BYTES];
    return fileXioMkdir(io_path(at, path, text), 0777);
}

static int disk_open(void *context, int at, const char *path, int writing)
{
    (void)context;
    char text[IO_BYTES];
    return fileXioOpen(io_path(at, path, text), writing ? FIO_O_WRONLY | FIO_O_CREAT | FIO_O_TRUNC : FIO_O_RDONLY, 0666);
}

static int disk_read_bytes(void *context, int handle, u8 *to, u32 length)
{
    (void)context;
    return fileXioRead(handle, to, (int)length);
}

static int disk_write_bytes(void *context, int handle, const u8 *from, u32 length)
{
    (void)context;
    return fileXioWrite(handle, (void *)from, (int)length);
}

static int disk_place(void *context, int handle, u64 *at, u64 *size)
{
    (void)context;
    s64 now = fileXioLseek64(handle, 0, SEEK_CUR);
    s64 end = now < 0 ? now : fileXioLseek64(handle, 0, SEEK_END);
    if (end < 0)
    {
        return (int)end;
    }

    *at = (u64)now;
    *size = (u64)end;
    return 0;
}

static int disk_close(void *context, int handle)
{
    (void)context;
    return fileXioClose(handle);
}

static int disk_set_time(void *context, int at, const char *path, const u8 time[8])
{
    (void)context;
    char text[IO_BYTES];
    iox_stat_t stat;
    memset(&stat, 0, sizeof(stat));
    memcpy(stat.mtime, time, 8);
    return fileXioChStat(io_path(at, path, text), &stat, FIO_CST_MT);
}

// As files_runs: ps2sdk's PFS hands an inode's count of block runs out in the stat's private_3.
static int disk_pieces(void *context, int at, const char *path)
{
    (void)context;
    char text[IO_BYTES];
    iox_stat_t stat;
    int status = fileXioGetStat(io_path(at, path, text), &stat);
    return status < 0 ? status : (int)stat.private_3;
}

static int disk_zones(void *context, int at, u32 *zone_bytes, u32 *free_zones)
{
    (void)context;
    int zone = fileXioDevctl(units[at], PDIOC_ZONESZ, NULL, 0, NULL, 0);
    int zones = fileXioDevctl(units[at], PDIOC_ZONEFREE, NULL, 0, NULL, 0);
    if (zone < 0 || zones < 0)
    {
        return zone < 0 ? zone : zones;
    }

    *zone_bytes = (u32)zone;
    *free_zones = (u32)zones;
    return 0;
}

static int disk_rename(void *context, int at, const char *from, const char *to)
{
    (void)context;
    char old[IO_BYTES];
    char new[IO_BYTES];
    return fileXioRename(io_path(at, from, old), io_path(at, to, new));
}

static int disk_remove_file(void *context, int at, const char *path)
{
    (void)context;
    char text[IO_BYTES];
    return fileXioRemove(io_path(at, path, text));
}

// PFS's own buffers, then the drive's.
static int disk_settle(void *context)
{
    (void)context;
    int status = 0;
    for (int at = 0; at < 2; at++)
    {
        int synced = mounted[at] ? fileXioSync(units[at], FXIO_WAIT) : 0;
        status = status < 0 ? status : synced;
    }

    int flushed = fileXioDevctl("hdd0:", HDIOC_FLUSH, NULL, 0, NULL, 0);
    return status < 0 ? status : flushed < 0 ? flushed : 0;
}

static int disk_make(void *context, const char *name, u32 mib)
{
    (void)context;
    char reason[GUARD_REASON_MAX];
    return parts_make_named(&facts, name, mib, reason);
}

static int disk_remove(void *context, const char *name)
{
    (void)context;
    // conf_hdd.cfg as it is right now: its partition is never the one that goes, nor is any while it can't be read for sure.
    char uses[OPLREC_NAME_BYTES];
    char reason[GUARD_REASON_MAX];
    struct files_opl_read met;
    int found = files_opl_partition(uses, &met);
    int unknown = setup_opl_unknown(1, found, found == 0 ? uses : "", met.mount, met.open, met.read, met.size, met.named);
    return parts_remove_named(name, unknown ? NULL : uses, reason);
}

static int disk_listed(void *context, const char *name)
{
    (void)context;
    struct parts_list list;
    struct parts_entry entry;
    int status = parts_open(&list);
    if (status < 0)
    {
        return status;
    }

    int found = 0;
    while ((status = parts_next(&list, &entry)) > 0)
    {
        found |= !entry.sub && entry.type != PARTS_TYPE_EMPTY && strcmp(entry.name, name) == 0;
    }

    parts_close(&list);
    return status < 0 ? status : found;
}

static int disk_forget(void *context)
{
    (void)context;
    paths_setup_forget();
    return 0;
}

static int disk_waits(void *context)
{
    (void)context;
    return fileXioDevctl("hdd0:", LOADOUT_HDD_WAITS, NULL, 0, NULL, 0) == 1;
}

const struct oplmove_io *opljob_io(void)
{
    static const struct oplmove_io io = {
        NULL,        disk_mount,       disk_unmount, disk_first,       disk_next,  disk_shut,     disk_make_folder,
        disk_open,   disk_read_bytes,  disk_write_bytes, disk_place,   disk_close, disk_set_time, disk_pieces, disk_zones,
        disk_rename, disk_remove_file, disk_settle,  disk_make,        disk_remove, disk_listed,  disk_forget,
        disk_waits};
    return &io;
}

int opljob_prepare(void)
{
    return parts_facts(&facts);
}

int opljob_fits(const char *name, u32 mib, char *reason)
{
    return parts_fits_named(&facts, name, mib, reason);
}
