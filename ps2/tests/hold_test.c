// What a cut change of OPL's partition holds, by the console's own code: files.c, paths.c and upgrade.c (ELF_SAVE) over
// oplio.c, oplmove.c, oplrec.c and parts.c, on a hard disk in memory (`make -C ps2 test`). The partition the settle would
// remove takes no file before it, as the file would go with it; nor does __common, and no partition is made under its name. Every
// other partition does. What the settle removes, the settle itself says here. And what a read that fails of OPL's setting does once
// OPL has moved: nothing goes into the partition it left, and the one it uses isn't removed.

#define NEWLIB_PORT_AWARE
#define _GNU_SOURCE

#include "bench.h"
#include "config.h"
#include "disk.h"
#include "files.h"
#include "font.h"
#include "install.h"
#include "loadout-hdd.h"
#include "opljob.h"
#include "parts.h"
#include "paths.h"
#include "paths_internal.h"
#include "setup.h"
#include "upgrade.h"
#include "widgets.h"
#include "wire.h"

#include <errno.h>
#include <fcntl.h>
#include <math.h>
#include <stdarg.h>
#include <stdint.h>
#include <stdio.h>
#include <string.h>

#include <elf_loader_common.h>
#include <fileXio_rpc.h>
#include <hdd-ioctl.h>
#include <io_common.h>
#include <iox_stat.h>
#include <libmc.h>

static int failures;
static char scene[200];
static int nth; // the driver call that fails, 0 for none

static void fail(const char *what)
{
    if (failures++ < 60)
    {
        printf("FAIL %s, call %d: %s\n", scene, nth, what);
    }
}

static void expect(const char *name, int got, int expected)
{
    if (got != expected && failures++ < 60)
    {
        printf("FAIL %s, call %d: %s: %d, expected %d\n", scene, nth, name, got, expected);
    }
}

// --- The hard disk ---

enum part
{
    COMMON,
    OPL,
    NEW, // the partition a move makes
    MEDIA,
    PARTS,
    THE_LIST = -1 // no partition: the disk's own list, "hdd0:"
};
static const char *const part_names[PARTS] = {"__common", "+OPL", "+OPL2", "+MEDIA"};

#define MOST_ENTRIES 24
#define MOST_BYTES 1200
#define PATH_BYTES 200

struct entry
{
    char path[PATH_BYTES];
    int folder;
    int size;
    int on_its_way; // written, and not on the disk yet (fileXioSync)
    char bytes[MOST_BYTES];
};

struct contents
{
    int there;
    int opens; // its file system was made
    int count;
    struct entry entries[MOST_ENTRIES];
};

static struct contents held[PARTS];
static struct contents before[PARTS];

// pfs0: and pfs1:. PFS answers every call of a mount with the first error it met there.
static struct
{
    int part; // -1 for none
    int writable;
    int error;
} mounts[2] = {{-1, 0, 0}, {-1, 0, 0}};

#define MOST_FILES 16
static struct
{
    int open;
    int unit; // -1 for the disk's own list
    int writing;
    int error;
    int at;
    char path[PATH_BYTES];
} files[MOST_FILES];

// What fails, and how often before the disk is well again.
enum fault
{
    NO_FAULT,
    A_MOUNT,  // the partition's, with an error of its own
    AN_OPEN,  // of the file
    A_READ,   // of the file: fileXio then gives no bytes and no error
    ITS_DATA, // the same, and the mount keeps no error either, as PFS keeps only those of its own blocks
    A_LISTING, // of the partition's top folder
    A_SYNC     // of the partition
};
static struct
{
    enum fault kind;
    int part;
    const char *path;
    int error;
    int times;
} bad;

static int calls;
static int looks;          // how often __common was mounted
static int common_fails;   // no file of __common can be read
static int waits;          // the disk's driver holds a change of its list
static int settling;       // the settle's own changes, which the hold isn't for
static int removals;       // partitions removed
static int held_part = -1; // the one that takes no file, nor does __common then

static int step(void)
{
    calls++;
    return calls == nth;
}

// Whether this is what fails now.
static int fails_here(enum fault kind, int part, const char *path)
{
    if (bad.kind != kind || bad.part != part || bad.times == 0 || (path != NULL && strcmp(path, bad.path) != 0))
    {
        return 0;
    }

    bad.times--;
    return 1;
}

static int find(int part, const char *path)
{
    for (int i = 0; i < held[part].count; i++)
    {
        if (strcmp(held[part].entries[i].path, path) == 0)
        {
            return i;
        }
    }

    return -1;
}

static void add(int part, const char *path, int folder, const char *text)
{
    struct entry *entry = &held[part].entries[held[part].count++];
    memset(entry, 0, sizeof(*entry));
    snprintf(entry->path, sizeof(entry->path), "%s", path);
    entry->folder = folder;
    entry->size = (int)strlen(text);
    memcpy(entry->bytes, text, strlen(text));
}

static void drop(int part, int at)
{
    held[part].entries[at] = held[part].entries[--held[part].count];
}

// The name of what is directly in folder, or NULL.
static const char *name_in(const char *path, const char *folder)
{
    size_t length = strlen(folder);
    if (length > 0 && (strncmp(path, folder, length) != 0 || path[length] != '/'))
    {
        return NULL;
    }

    const char *name = length > 0 ? path + length + 1 : path;
    return strchr(name, '/') == NULL ? name : NULL;
}

static int folder_there(int part, const char *path)
{
    const char *slash = strrchr(path, '/');
    char folder[PATH_BYTES];
    snprintf(folder, sizeof(folder), "%.*s", slash != NULL ? (int)(slash - path) : 0, path);
    int i = find(part, folder);
    return slash == NULL || (i >= 0 && held[part].entries[i].folder);
}

// The unit of a "pfs0:" or "pfs1:" path, with its path there: -1 for another device, or where nothing is mounted.
static int unit_of(const char *io, char *path)
{
    if (strncmp(io, "pfs", 3) != 0 || mounts[io[3] == '1'].part < 0)
    {
        return -1;
    }

    snprintf(path, PATH_BYTES, "%s", io + 5 + strspn(io + 5, "/"));
    size_t length = strlen(path);
    while (length > 0 && path[length - 1] == '/')
    {
        path[--length] = '\0';
    }

    return io[3] == '1';
}

// A call on a path begins: 0 with its unit, or what it answers instead.
static int begin(const char *io, char *path, int *unit)
{
    int fails = step();
    *unit = unit_of(io, path);
    if (*unit < 0)
    {
        return -ENODEV;
    }

    mounts[*unit].error |= fails || (common_fails && mounts[*unit].part == COMMON);
    return mounts[*unit].error ? -EIO : 0;
}

// A change: only in a partition mounted for it, and what takes room never where the settle has yet to come.
static void change(int unit, int takes_room)
{
    if (!mounts[unit].writable)
    {
        fail("a change in a partition mounted to be read");
    }

    if (takes_room && !settling && held_part >= 0 && (mounts[unit].part == held_part || mounts[unit].part == COMMON))
    {
        fail("room taken where the settle has yet to come");
    }
}

int fileXioMount(const char *mountpoint, const char *blockdev, int flag)
{
    int unit = mountpoint[3] == '1';
    int fails = step();
    if (mounts[unit].part >= 0)
    {
        fail("a mount where one is");
        return -EBUSY;
    }

    for (int part = 0; part < PARTS; part++)
    {
        if (!held[part].there || strcmp(blockdev, "hdd0:") == 0 || strcmp(blockdev + 5, part_names[part]) != 0)
        {
            continue;
        }

        looks += part == COMMON;
        if (mounts[!unit].part == part)
        {
            fail("a partition mounted twice");
            return -EBUSY;
        }

        if (fails_here(A_MOUNT, part, NULL))
        {
            return bad.error;
        }

        if (fails || !held[part].opens)
        {
            return -EIO;
        }

        mounts[unit].part = part;
        mounts[unit].writable = flag == FIO_MT_RDWR;
        mounts[unit].error = 0;
        return 0;
    }

    return -ENOENT;
}

int fileXioUmount(const char *mountpoint)
{
    int unit = mountpoint[3] == '1';
    for (int file = 2; file < MOST_FILES; file++)
    {
        if (files[file].open && files[file].unit == unit)
        {
            fail("an unmount with a file open");
            return -EBUSY;
        }
    }

    fileXioSync(mountpoint, FXIO_WAIT);
    mounts[unit].part = -1;
    return 0;
}

static int take_file(int unit, const char *path, int writing)
{
    for (int file = 2; file < MOST_FILES; file++)
    {
        if (!files[file].open)
        {
            memset(&files[file], 0, sizeof(files[file]));
            files[file].open = 1;
            files[file].unit = unit;
            files[file].writing = writing;
            snprintf(files[file].path, sizeof(files[file].path), "%s", path);
            return file;
        }
    }

    fail("too many files open");
    return -EMFILE;
}

// "hdd0:<name>,,,<size>,PFS" makes that partition, not prepared for files.
static int make_partition(const char *name)
{
    for (int part = 0; part < PARTS; part++)
    {
        size_t length = strlen(part_names[part]);
        if (strncmp(name, part_names[part], length) == 0 && name[length] == ',')
        {
            memset(&held[part], 0, sizeof(held[part]));
            held[part].there = 1;
            return take_file(-1, "", 0);
        }
    }

    return -ENOENT;
}

int fileXioOpen(const char *io, int flags, ...)
{
    char path[PATH_BYTES];
    int unit;
    if (strncmp(io, "hdd0:", 5) == 0)
    {
        return step() ? -EIO : make_partition(io + 5);
    }

    int status = begin(io, path, &unit);
    if (status == 0 && fails_here(AN_OPEN, mounts[unit].part, path))
    {
        mounts[unit].error = 1;
        status = -EIO;
    }

    if (status < 0)
    {
        // A folder on the way that PFS couldn't read is one that isn't there. The mount keeps the error.
        return status == -EIO && strchr(path, '/') != NULL ? -ENOENT : status;
    }

    int part = mounts[unit].part;
    int i = find(part, path);
    int writing = (flags & FIO_O_WRONLY) != 0;
    if (writing)
    {
        change(unit, 1);
    }

    if (i < 0 && ((flags & FIO_O_CREAT) == 0 || !folder_there(part, path)))
    {
        return -ENOENT;
    }

    if (i >= 0 && held[part].entries[i].folder)
    {
        return -EISDIR;
    }

    if (i < 0)
    {
        add(part, path, 0, "");
    }
    else if ((flags & FIO_O_TRUNC) != 0)
    {
        held[part].entries[i].size = 0;
    }

    return take_file(unit, path, writing);
}

// PFS answers a close with 0 whatever the disk did.
int fileXioClose(int file)
{
    if (!files[file].open)
    {
        fail("a close of a file that isn't open");
    }

    files[file].open = 0;
    return 0;
}

// The open file's entry, or NULL after an error, which the file and its mount keep.
static struct entry *entry_of(int file)
{
    int unit = files[file].unit;
    int fails = step();
    if (fails || mounts[unit].error)
    {
        files[file].error = mounts[unit].error = 1;
        return NULL;
    }

    int i = find(mounts[unit].part, files[file].path);
    return i < 0 ? NULL : &held[mounts[unit].part].entries[i];
}

s64 fileXioLseek64(int file, s64 offset, int whence)
{
    struct entry *entry = entry_of(file);
    if (entry == NULL)
    {
        return files[file].error ? files[file].at : -EIO;
    }

    files[file].at = (int)offset + (whence == SEEK_END ? entry->size : whence == SEEK_CUR ? files[file].at : 0);
    return files[file].at;
}

int fileXioLseek(int file, int offset, int whence)
{
    return (int)fileXioLseek64(file, offset, whence);
}

// fileXio answers a read or a write with the bytes before an error, and never tells the error.
int fileXioRead(int file, void *to, int size)
{
    static const char older[MOST_BYTES];
    mounts[files[file].unit].error |= fails_here(A_READ, mounts[files[file].unit].part, files[file].path);
    if (fails_here(ITS_DATA, mounts[files[file].unit].part, files[file].path))
    {
        return 0;
    }

    struct entry *entry = entry_of(file);
    int left = entry == NULL ? 0 : entry->size - files[file].at;
    int count = size < left ? size : left > 0 ? left : 0;
    if (count > 0)
    {
        // A read before the sync may give what the disk held there before, with the file's new size.
        memcpy(to, entry->on_its_way ? older : entry->bytes + files[file].at, (size_t)count);
        files[file].at += count;
    }

    return count;
}

int fileXioWrite(int file, const void *from, int size)
{
    struct entry *entry = entry_of(file);
    if (!files[file].writing)
    {
        fail("a write of a file opened to read");
    }

    if (entry == NULL || files[file].at + size > MOST_BYTES)
    {
        return 0;
    }

    memcpy(entry->bytes + files[file].at, from, (size_t)size);
    files[file].at += size;
    entry->size = files[file].at;
    entry->on_its_way = 1;
    return size;
}

int fileXioFormat(const char *dev, const char *blockdev, const void *args, int arglen)
{
    (void)dev, (void)args, (void)arglen;
    for (int part = 0; part < PARTS; part++)
    {
        held[part].opens |= held[part].there && strcmp(blockdev + 5, part_names[part]) == 0;
    }

    return step() ? -EIO : 0;
}

static int remove_partition(const char *name)
{
    for (int part = 0; part < PARTS; part++)
    {
        if (held[part].there && strcmp(name, part_names[part]) == 0)
        {
            memset(&held[part], 0, sizeof(held[part]));
            removals++;
            return 0;
        }
    }

    return -ENOENT;
}

static int remove_entry(const char *io, int folder)
{
    char path[PATH_BYTES];
    int unit;
    int status = begin(io, path, &unit);
    if (status < 0)
    {
        return status;
    }

    change(unit, 0);
    int part = mounts[unit].part;
    int i = find(part, path);
    if (i < 0 || held[part].entries[i].folder != folder)
    {
        return i < 0 ? -ENOENT : -EISDIR;
    }

    drop(part, i);
    return 0;
}

int fileXioRemove(const char *io)
{
    return strncmp(io, "hdd0:", 5) == 0 ? remove_partition(io + 5) : remove_entry(io, 0);
}

int fileXioRmdir(const char *io)
{
    return remove_entry(io, 1);
}

// PFS takes the file of the new name away and says nothing. No scene renames a folder.
int fileXioRename(const char *io, const char *to)
{
    char path[PATH_BYTES];
    char target[PATH_BYTES];
    int unit;
    int status = begin(io, path, &unit);
    if (status < 0)
    {
        return status;
    }

    change(unit, 1);
    unit_of(to, target);
    int part = mounts[unit].part;
    if (find(part, path) < 0)
    {
        return -ENOENT;
    }

    int taken = find(part, target);
    if (taken >= 0)
    {
        drop(part, taken);
    }

    snprintf(held[part].entries[find(part, path)].path, PATH_BYTES, "%s", target);
    return 0;
}

int fileXioMkdir(const char *io, int mode)
{
    (void)mode;
    char path[PATH_BYTES];
    int unit;
    int status = begin(io, path, &unit);
    if (status < 0)
    {
        return status;
    }

    change(unit, 1);
    if (find(mounts[unit].part, path) >= 0)
    {
        return -EEXIST;
    }

    add(mounts[unit].part, path, 1, "");
    return 0;
}

static void entry_stat(const struct entry *entry, iox_stat_t *stat)
{
    memset(stat, 0, sizeof(*stat));
    stat->mode = (entry == NULL || entry->folder ? FIO_S_IFDIR : FIO_S_IFREG) | FIO_S_IROTH | FIO_S_IWOTH | FIO_S_IXOTH;
    stat->size = entry == NULL ? 512 : (unsigned)entry->size;
}

int fileXioGetStat(const char *io, iox_stat_t *stat)
{
    char path[PATH_BYTES];
    int unit;
    int status = begin(io, path, &unit);
    if (status < 0)
    {
        return status;
    }

    int i = find(mounts[unit].part, path);
    if (i < 0 && path[0] != '\0')
    {
        return -ENOENT;
    }

    entry_stat(i < 0 ? NULL : &held[mounts[unit].part].entries[i], stat);
    return 0;
}

int fileXioDopen(const char *io)
{
    char path[PATH_BYTES];
    int unit;
    if (strcmp(io, "hdd0:") == 0)
    {
        return step() || fails_here(AN_OPEN, THE_LIST, io) ? -EIO : take_file(-1, "", 0);
    }

    int status = begin(io, path, &unit);
    if (status < 0)
    {
        return status;
    }

    int i = find(mounts[unit].part, path);
    return path[0] == '\0' || (i >= 0 && held[mounts[unit].part].entries[i].folder) ? take_file(unit, path, 0) : -ENOENT;
}

int fileXioDclose(int file)
{
    return fileXioClose(file);
}

// The disk's own list: its partitions.
static int next_partition(int file, iox_dirent_t *found)
{
    memset(found, 0, sizeof(*found));
    while (files[file].at < PARTS && !held[files[file].at].there)
    {
        files[file].at++;
    }

    if (files[file].at == PARTS)
    {
        return 0;
    }

    found->stat.mode = PARTS_TYPE_FILES;
    found->stat.size = 262144;
    snprintf(found->name, sizeof(found->name), "%s", part_names[files[file].at++]);
    return 1;
}

// A folder's list begins with the folder itself, by whose size __common/OPL is judged.
int fileXioDread(int file, iox_dirent_t *found)
{
    int unit = files[file].unit;
    int fails = step();
    if (unit < 0)
    {
        return fails ? -EIO : next_partition(file, found);
    }

    mounts[unit].error |= fails || (files[file].path[0] == '\0' && fails_here(A_LISTING, mounts[unit].part, NULL));
    if (mounts[unit].error)
    {
        return -EIO;
    }

    const struct contents *here = &held[mounts[unit].part];
    if (files[file].at++ == 0)
    {
        entry_stat(NULL, &found->stat);
        strcpy(found->name, ".");
        return 1;
    }

    for (; files[file].at - 2 < here->count; files[file].at++)
    {
        const struct entry *entry = &here->entries[files[file].at - 2];
        const char *name = name_in(entry->path, files[file].path);
        if (name != NULL)
        {
            entry_stat(entry, &found->stat);
            snprintf(found->name, sizeof(found->name), "%s", name);
            return 1;
        }
    }

    return 0;
}

// PFS flushes the drive only here and as it unmounts, not as a file is closed. It answers with the first error of the mount, and with
// -ENODEV where nothing is mounted, as for a file on a stick or a memory card.
int fileXioSync(const char *devname, int flag)
{
    (void)flag;
    int unit = devname[3] == '1';
    int part = mounts[unit].part;
    if (part < 0)
    {
        return -ENODEV;
    }

    mounts[unit].error |= fails_here(A_SYNC, part, NULL);
    for (int i = 0; i < held[part].count; i++)
    {
        held[part].entries[i].on_its_way = 0;
    }

    return mounts[unit].error ? -EIO : 0;
}

// There is always room.
int fileXioDevctl(const char *name, int command, void *argument, unsigned int argument_bytes, void *to, unsigned int to_bytes)
{
    (void)argument, (void)argument_bytes, (void)to, (void)to_bytes;
    return strncmp(name, "hdd0:", 5) == 0 ? command == (int)LOADOUT_HDD_WAITS && waits : strncmp(name, "pfs", 3) != 0 ? -ENXIO : command == PDIOC_ZONESZ ? 8192 : 900;
}

// --- The rest of Loadout Bay, with no memory card, and a USB stick only for the settings saved on the TV ---

int fileXioChStat(const char *name, iox_stat_t *stat, int mask)
{
    (void)name, (void)stat, (void)mask;
    return 0;
}

int mcInit(int type)
{
    (void)type;
    return -1;
}

u64 bench_now_microseconds(void)
{
    static u64 microseconds;
    return microseconds += 1000;
}

// Newlib's calls reach fileXio, and errno is the driver's own number (the Makefile's --wrap).
static int newlib(int status)
{
    errno = status < 0 ? -status : errno;
    return status < 0 ? -1 : status;
}

int __wrap_open(const char *path, int flags, ...)
{
    return newlib(fileXioOpen(path, (flags & O_ACCMODE) == O_RDONLY ? FIO_O_RDONLY : FIO_O_WRONLY | FIO_O_CREAT | FIO_O_TRUNC));
}

int __wrap_close(int file) { return newlib(fileXioClose(file)); }
long __wrap_read(int file, void *to, unsigned long size) { return newlib(fileXioRead(file, to, (int)size)); }
long __wrap_write(int file, const void *from, unsigned long size) { return newlib(fileXioWrite(file, from, (int)size)); }
int __wrap_remove(const char *path) { return newlib(fileXioRemove(path)); }
int __wrap_rename(const char *path, const char *to) { return newlib(fileXioRename(path, to)); }

// The C library's files, for the settings saved on the TV.
static ssize_t cookie_read(void *cookie, char *to, size_t size) { return fileXioRead((int)(intptr_t)cookie, to, (int)size); }
static ssize_t cookie_write(void *cookie, const char *from, size_t size) { return fileXioWrite((int)(intptr_t)cookie, from, (int)size); }
static int cookie_close(void *cookie) { return fileXioClose((int)(intptr_t)cookie); }

// What the one file on the USB stick holds; NULL while there is no stick.
static char *on_stick;
static char stick_file[MOST_BYTES];

FILE *__wrap_fopen(const char *path, const char *mode)
{
    if (on_stick != NULL && strncmp(path, "mass", 4) == 0)
    {
        return fmemopen(on_stick, mode[0] == 'w' ? sizeof(stick_file) : strlen(on_stick), mode);
    }

    static const cookie_io_functions_t functions = {cookie_read, cookie_write, NULL, cookie_close};
    int file = fileXioOpen(path, mode[0] == 'w' ? FIO_O_WRONLY | FIO_O_CREAT | FIO_O_TRUNC : FIO_O_RDONLY);
    return file < 0 ? NULL : fopencookie((void *)(intptr_t)file, mode, functions);
}

int elf_loader_is_elf_valid_for_loading(const void *elf, size_t size)
{
    (void)elf, (void)size;
    return 0;
}

u64 GetTimerSystemTime(void) { return 0; }
int WaitSema(int semaphore) { return semaphore; }
int SignalSema(int semaphore) { return semaphore; }
static int installing;
int install_busy(void) { return installing; }
int disk_ready(void) { return 1; }
void setup_forget(void) {}

int disk_total(u64 *total_sectors)
{
    *total_sectors = 80ull << 21;
    return 0;
}

int disk_max_piece(u32 *sectors)
{
    *sectors = 8u << 21;
    return 0;
}

int setup_apa_limit(unsigned long long *limit, int *jail)
{
    *limit = 0;
    *jail = 0;
    return 0;
}

int setup_card_changed(int port)
{
    (void)port;
    return 0;
}

u32 wire_read_u32(const u8 *bytes)
{
    return (u32)bytes[0] | (u32)bytes[1] << 8 | (u32)bytes[2] << 16 | (u32)bytes[3] << 24;
}

void wire_write_u32(u8 *at, u32 value)
{
    for (int i = 0; i < 4; i++)
    {
        at[i] = (u8)(value >> (8 * i));
    }
}

// setup.c's rule, but for the names the guard never lets OPL use.
int setup_opl_unknown(int listed, int found, const char *partition, int mount, int open, int read, int size, int named)
{
    (void)partition;
    return found < 0 || (mount < 0 ? listed : open < 0 ? open != -ENOENT : read < 0 || read != size || named < 0);
}

static int reads_setting; // setup_detect asks the disk for OPL's partition, as setup.c does, and Loadout Bay is on a memory card

// OPL's partition by its setting. A launcher starts a keep.elf in each partition, which a delete keeps as its .bak.
int setup_detect(struct guard_setup *setup, char *info, size_t info_size)
{
    memset(setup, 0, sizeof(*setup));
    if (reads_setting)
    {
        struct files_opl_read met;
        int found = files_opl_partition(setup->opl_partition, &met);
        setup->opl_unknown = setup_opl_unknown(1, found, setup->opl_partition, met.mount, met.open, met.read, met.size, met.named);
        files_close();
        guard_parse("mc0:/APPS/loadout-bay.elf", &setup->bay);
        setup->bay_known = 1;
        snprintf(info, info_size, "bay=0\n");
        return 0;
    }

    int i = find(COMMON, "OPL/conf_hdd.cfg");
    strcpy(setup->opl_partition, i >= 0 && strstr(held[COMMON].entries[i].bytes, "+OPL2") != NULL ? "+OPL2" : "+OPL");
    snprintf(info, info_size, "bay=0\n");
    for (int part = 0; part < PARTS; part++)
    {
        char path[PATH_BYTES];
        snprintf(path, sizeof(path), "hdd0:%s/T/keep.elf", part_names[part]);
        guard_parse(path, &setup->confirm[setup->confirm_count++]);
    }

    return 0;
}

// --- The scenes ---

#define ID "0123456789abcdef"
#define BAY "loadout-bay.elf"
#define OLD "old file, whole"
#define FILE_BYTES 300

static u8 new_bytes[FILE_BYTES];
static u8 reply[PATHS_CHUNK_MAX];
static u32 reply_length;
static char reason[GUARD_REASON_MAX];

// What the change of OPL's partition left on the disk. The settle removes the new partition after the first three alone, and
// brings the record up to date after those up to WAS_SWITCHED.
enum left
{
    IN_THE_COPY,   // the mark, and a part of the files
    BEFORE_FORMAT, // the new partition doesn't open
    BEFORE_MARK,   // it is empty
    TORN_MARK,     // files, with a mark that isn't the job's id
    OTHERS_FILES,  // an older partition lay there: files, and no mark
    OTHERS_MARK,   // another move's
    NOT_MADE,      // it isn't there
    WAS_WHOLE,     // the copy was whole and the switch came next: OPL may have used it since
    A_SWITCH,      // no copy: the partition was there before, with files of its own
    BY_HAND,       // cut in the copy, and OPL's setting then names the new one, by somebody's hand
    WAS_SWITCHED,  // OPL's setting names the new one
    IS_DONE,
    IS_CANCELLED, // and the new partition couldn't be removed
    ENDED_BESIDE, // the same, told by a file of its own beside a record that still says moving
    HAS_FAILED,   // the same
    NO_RECORD,
    TORN_RECORD,   // no text of Loadout's
    OTHER_SETTING, // OPL uses a third partition since
    LEFTS
};
static const char *const left_names[LEFTS] = {"cut in the copy", "cut before the format", "cut before the mark", "a torn mark", "another's files",
                                              "another's mark", "cut before the partition was made", "cut after a whole copy", "a cut switch", "switched by hand",
                                              "cut after the switch", "done", "cancelled", "cancelled beside the record", "failed", "no record", "a torn record", "another setting"};

static int goes(int left)
{
    return left <= BEFORE_MARK;
}

static const char *moved_from = "+OPL";

static void put_record(int left)
{
    char was[40];
    snprintf(was, sizeof(was), "hdd_partition=%s\r\n", moved_from);
    struct oplrec record;
    char text[OPLREC_BYTES];
    char after[OPLREC_SETTING_BYTES];
    size_t length;
    memset(&record, 0, sizeof(record));
    expect("the setting", oplrec_setting(was, strlen(was), "+OPL2", after, sizeof(after), &length), 0);
    int switched = left == BY_HAND || left == WAS_SWITCHED || left == IS_DONE;
    add(COMMON, "OPL/conf_hdd.cfg", 0, left == OTHER_SETTING ? "hdd_partition=+MEDIA\r\n" : switched ? after : was);
    if (left == NO_RECORD)
    {
        return;
    }

    strcpy(record.id, ID);
    strcpy(record.from, moved_from);
    strcpy(record.to, "+OPL2");
    strcpy(record.date, "2026-12-25");
    record.job = left == A_SWITCH ? OPLREC_SWITCH : OPLREC_MOVE;
    record.mib = left == A_SWITCH ? 0 : 1024;
    record.before = oplrec_sum(was, strlen(was));
    record.after = oplrec_sum(after, length);
    record.state = left == IS_DONE        ? OPLREC_DONE
                   : left == IS_CANCELLED ? OPLREC_CANCELLED
                   : left == HAS_FAILED   ? OPLREC_FAILED
                                          : OPLREC_MOVING;
    record.why = left == HAS_FAILED ? OPLMOVE_WHY_READ : OPLMOVE_WHY_NONE;
    record.status = left == HAS_FAILED ? -EIO : 0;
    record.ready = left == WAS_WHOLE || left == WAS_SWITCHED;
    expect("the record", oplrec_format(&record, text, sizeof(text)) > 0, 1);
    add(COMMON, "OPL/loadout-opl.cfg", 0, left == TORN_RECORD ? "id=01234" : text);
    if (left == ENDED_BESIDE)
    {
        record.state = OPLREC_CANCELLED;
        expect("the record's end", oplrec_format(&record, text, sizeof(text)) > 0, 1);
        add(COMMON, OPLMOVE_ENDED, 0, text);
    }
}

// Each partition with the folder T, files, and Loadout Bay; the new one as the change left it.
static void put_disk(int left)
{
    memset(held, 0, sizeof(held));
    memset(files, 0, sizeof(files));
    mounts[0].part = mounts[1].part = -1;
    memset(&bad, 0, sizeof(bad));
    calls = looks = removals = nth = common_fails = settling = waits = 0;
    for (int part = 0; part < PARTS; part++)
    {
        held[part].there = part != NEW || left != NOT_MADE;
        held[part].opens = part != NEW || left != BEFORE_FORMAT;
        if (part == NEW && (left == NOT_MADE || left == BEFORE_FORMAT || left == BEFORE_MARK))
        {
            continue;
        }

        add(part, "T", 1, "");
        add(part, "T/sub", 1, "");
        add(part, "T/a.bin", 0, OLD);
        add(part, "T/keep.elf", 0, "a launcher starts it");
        add(part, BAY, 0, "the old Loadout Bay");
    }

    add(COMMON, "OPL", 1, "");
    put_record(left);
    if (held[NEW].count > 0 && left != OTHERS_FILES && left != A_SWITCH)
    {
        add(NEW, OPLMOVE_MARK, 0, left == TORN_MARK ? "0123" : left == OTHERS_MARK ? "fedcba9876543210" : ID);
    }

    if (left == WAS_WHOLE || left == WAS_SWITCHED || left == IS_DONE)
    {
        add(NEW, OPLMOVE_WHOLE, 0, ID);
    }

    held_part = goes(left) ? NEW : -1;
    memcpy(before, held, sizeof(held));
}

// Whether each partition holds what put_disk put there, in any order.
static void expect_as_before(void)
{
    for (int part = 0; part < PARTS; part++)
    {
        int same = held[part].count == before[part].count;
        for (int i = 0; same && i < before[part].count; i++)
        {
            const struct entry *old = &before[part].entries[i];
            int j = find(part, old->path);
            same = j >= 0 && held[part].entries[j].size == old->size
                   && memcmp(held[part].entries[j].bytes, old->bytes, (size_t)old->size) == 0;
        }

        if (!same)
        {
            fail(part_names[part]);
        }
    }
}

static void close_connection(void)
{
    nth = 0;
    paths_close();
    for (int file = 2; file < MOST_FILES; file++)
    {
        if (files[file].open)
        {
            fail("a file left open as the connection ended");
        }
    }

    expect("something left mounted", mounts[0].part >= 0 || mounts[1].part >= 0, 0);
}

static const char *in(int part, const char *path)
{
    static char texts[4][PATH_BYTES];
    static int turn;
    char *text = texts[turn++ % 4];
    snprintf(text, PATH_BYTES, "hdd0:%s/%s", part_names[part], path);
    return text;
}

static int delete_at(const char *path)
{
    return paths_delete(path, PATHS_FLAG_CONFIRMED, reason, reply, &reply_length);
}

static int save_from(int part)
{
    char started[PATH_BYTES];
    snprintf(started, sizeof(started), "hdd0:%s:pfs:/" BAY, part_names[part]);
    char *arguments[] = {started};
    upgrade_init(1, arguments);
    expect("the new ELF's room", upgrade_begin(FILE_BYTES), 0);
    expect("the new ELF", upgrade_data(0, new_bytes, FILE_BYTES), 0);
    return upgrade_save();
}

static int send_file(int part, const char *name)
{
    int status = paths_write(in(part, name), PATHS_FLAG_CONFIRMED, 0, new_bytes, FILE_BYTES, reason);
    return status < 0 ? status : paths_commit(in(part, name), PATHS_FLAG_CONFIRMED, FILE_BYTES, reason);
}

// Each command that takes room in a partition.
#define WRITES 7
static const char *const write_names[WRITES] = {"PATH_WRITE", "PATH_COMMIT", "PATH_MKDIR", "PATH_RENAME", "a folder's PATH_DELETE",
                                                "a PATH_DELETE that keeps a .bak", "ELF_SAVE"};

static int write_in(int part, int which)
{
    const u32 yes = PATHS_FLAG_CONFIRMED;
    switch (which)
    {
    case 0:
        return paths_write(in(part, "T/b.bin"), yes, 0, new_bytes, FILE_BYTES, reason);
    case 1:
        return paths_commit(in(part, "T/empty.bin"), yes, 0, reason);
    case 2:
        return paths_mkdir(in(part, "T/new"), yes, reason);
    case 3:
        return paths_rename(in(part, "T/a.bin"), in(part, "T/c.bin"), yes, reason);
    case 4:
        return delete_at(in(part, "T/sub"));
    case 5:
        return delete_at(in(part, "T/keep.elf"));
    default:
        return save_from(part);
    }
}

static int settle(void)
{
    struct oplrec record;
    settling = 1;
    int status = oplmove_settle(opljob_io(), ID, &record);
    settling = 0;
    held_part = -1;
    return status;
}

// The new partition takes no file where the settle removes it, and nowhere else.
static void test_only_what_the_settle_removes(void)
{
    for (int left = 0; left < LEFTS; left++)
    {
        snprintf(scene, sizeof(scene), "%s", left_names[left]);
        put_disk(left);
        int stays = held[NEW].there && !goes(left);
        expect("a file into the new partition", send_file(NEW, "mine.bin"), goes(left) ? -EBUSY : stays ? 0 : -ENOENT);
        close_connection();
        expect("the settle", settle(), left <= WAS_SWITCHED ? 0 : left == TORN_RECORD ? -EIO : -ENOENT);
        expect("the new partition removed", removals, goes(left));
        expect("the file is there after it", find(NEW, "mine.bin") >= 0, stays);
        expect("a file after the settle", send_file(NEW, "again.bin"), stays ? 0 : -ENOENT);
        expect("one in __common", send_file(COMMON, "T/again.bin"), 0);
        close_connection();
    }
}

// Each command, in the partition that would go and in the others. A read, a list and a delete go on there, and a partition
// mounted for one of them isn't one to write in.
static void test_commands(void)
{
    static const char *const firsts[] = {"at once", "after a read", "after a delete"};
    for (int which = 0; which < WRITES; which++)
    {
        for (int first = 0; first < 3; first++)
        {
            snprintf(scene, sizeof(scene), "%s %s", write_names[which], firsts[first]);
            put_disk(IN_THE_COPY);
            if (first == 1)
            {
                expect("a read", paths_read(in(NEW, "T/a.bin"), 0, FILE_BYTES, reply), (int)strlen(OLD));
            }
            else if (first == 2)
            {
                add(NEW, "T/more.bin", 0, OLD);
                expect("the mark's delete", delete_at(in(NEW, OPLMOVE_MARK)), -EACCES);
                expect("a delete", delete_at(in(NEW, "T/more.bin")), 0);
            }

            u32 total;
            expect("where the settle removes", write_in(NEW, which), -EBUSY);
            expect("a list there", paths_list(in(NEW, "T"), 0, 0, reply, &total, &reply_length), 0);
            expect("a read there", paths_read(in(NEW, "T/a.bin"), 0, FILE_BYTES, reply), (int)strlen(OLD));
            expect("where the settle removes, again", write_in(NEW, which), -EBUSY);
            expect("in __common", write_in(COMMON, which), -EBUSY);
            close_connection();
            expect_as_before();
            expect("in OPL's partition", write_in(OPL, which), 0);
            expect("in another", write_in(MEDIA, which), 0);
            close_connection();
        }
    }
}

// One driver call that fails, wherever it is, lets no command go on: the look is made again.
static void test_each_call(void)
{
    for (int left = 0; goes(left); left++)
    {
        for (int which = 0; which < WRITES; which++)
        {
            int most = 0;
            for (int call = 0; call <= most; call++)
            {
                snprintf(scene, sizeof(scene), "%s, %s", left_names[left], write_names[which]);
                put_disk(left);
                nth = call;
                int status = write_in(NEW, which);
                most = call == 0 ? calls : most;
                if (status >= 0)
                {
                    fail("it went on");
                }

                paths_after_error(status);
                close_connection();
                expect_as_before();
            }
        }
    }
}

static void fail_at(enum fault kind, int part, const char *path, int error, int times)
{
    bad.kind = kind;
    bad.part = part;
    bad.path = path;
    bad.error = error;
    bad.times = times;
}

// What can't be read of the new partition is no word on whose it is: it takes no file for as long as this connection lasts, and
// the settle, once the disk is well, takes none away.
static void test_unread_partition(void)
{
    static const struct
    {
        const char *name;
        int left;
        enum fault kind;
        int part;
        const char *path;
        int error;
    } faults[] = {
        {"a mark that doesn't open", IN_THE_COPY, AN_OPEN, NEW, OPLMOVE_MARK, 0},
        {"a mark that reads as an empty file", IN_THE_COPY, A_READ, NEW, OPLMOVE_MARK, 0},
        {"a mount that is busy", IN_THE_COPY, A_MOUNT, NEW, NULL, -EBUSY},
        {"a mount without memory", IN_THE_COPY, A_MOUNT, NEW, NULL, -ENOMEM},
        {"a mount without a file", IN_THE_COPY, A_MOUNT, NEW, NULL, -EMFILE},
        {"a mount without its device", IN_THE_COPY, A_MOUNT, NEW, NULL, -ENODEV},
        {"an empty partition that doesn't list", BEFORE_MARK, A_LISTING, NEW, NULL, 0},
        {"a disk whose list doesn't open", IN_THE_COPY, AN_OPEN, THE_LIST, "hdd0:", 0},
    };
    for (int i = 0; i < (int)(sizeof(faults) / sizeof(faults[0])); i++)
    {
        for (int times = 1; times <= 3; times++)
        {
            snprintf(scene, sizeof(scene), "%s, %d times", faults[i].name, times);
            put_disk(faults[i].left);
            fail_at(faults[i].kind, faults[i].part, faults[i].path, faults[i].error, times);
            expect("a file", send_file(NEW, "mine.bin"), -EBUSY);
            expect("all of it failed", bad.times, 0);
            expect("the next one, the disk well again", send_file(NEW, "more.bin"), -EBUSY);
            expect("one elsewhere", send_file(MEDIA, "more.bin"), 0);
            close_connection();
            expect("the settle", settle(), 0);
            expect("the new partition removed", removals, 1);
        }
    }

    // Once a look can tell, what the one before couldn't read holds nothing: the record's end, or whose the partition is.
    for (int i = 0; i < 2; i++)
    {
        snprintf(scene, sizeof(scene), "%s, read at the second look", i == 0 ? "the record's end" : "another's mark");
        put_disk(i == 0 ? ENDED_BESIDE : OTHERS_MARK);
        fail_at(i == 0 ? AN_OPEN : A_READ, i == 0 ? COMMON : NEW, i == 0 ? OPLMOVE_ENDED : OPLMOVE_MARK, 0, i == 0 ? 2 : 1);
        expect("a file", send_file(NEW, "mine.bin"), 0);
        expect("the first look failed", bad.times, 0);
        close_connection();
    }

    // Another's is held as well while nobody can tell, and free once somebody can.
    for (int i = 0; i < 2; i++)
    {
        snprintf(scene, sizeof(scene), "another's partition that can't be read, %s", i == 0 ? "the next connection" : "the settle");
        put_disk(i == 0 ? OTHERS_MARK : OTHERS_FILES);
        fail_at(i == 0 ? A_READ : A_LISTING, NEW, OPLMOVE_MARK, 0, 3);
        expect("a file", send_file(NEW, "mine.bin"), -EBUSY);
        close_connection();
        expect("settled", i == 0 ? 0 : settle(), 0);
        expect("a file then", send_file(NEW, "mine.bin"), 0);
        close_connection();
        expect("nothing removed", removals, 0);
    }

    // Where the record tells that nothing goes, the partition isn't asked.
    for (int left = WAS_WHOLE; left < LEFTS; left++)
    {
        snprintf(scene, sizeof(scene), "%s, its mark unread", left_names[left]);
        put_disk(left);
        fail_at(AN_OPEN, NEW, OPLMOVE_MARK, 0, 3);
        expect("a file", send_file(NEW, "mine.bin"), 0);
        close_connection();
    }

    // Nor with OPL's setting gone: a job that ended is not settled, whatever the setting says since.
    moved_from = "+MEDIA";
    for (int left = IS_DONE; left <= HAS_FAILED; left++)
    {
        snprintf(scene, sizeof(scene), "%s, its mark unread and OPL's setting gone", left_names[left]);
        put_disk(left);
        drop(COMMON, find(COMMON, "OPL/conf_hdd.cfg"));
        fail_at(AN_OPEN, NEW, OPLMOVE_MARK, 0, 3);
        expect("a file", send_file(NEW, "mine.bin"), 0);
        close_connection();
        expect("nothing to settle", settle(), -ENOENT);
        expect("nothing removed", removals, 0);
    }

    moved_from = "+OPL";

    // A mark with nothing in it, as a write that never came to the disk leaves one: the settle leaves that partition.
    strcpy(scene, "an empty mark");
    put_disk(TORN_MARK);
    held[NEW].entries[find(NEW, OPLMOVE_MARK)].size = 0;
    expect("a file", send_file(NEW, "mine.bin"), -EBUSY);
    close_connection();
    expect("the settle", settle(), 0);
    expect("a file after it", send_file(NEW, "mine.bin"), 0);
    close_connection();
    expect("nothing removed", removals, 0);
}

// Whatever fails, once or in all three looks: no file goes into the new partition that the settle then takes away. Only while
// the record itself can't be read does one get in, as nobody knows of a partition then, and none after it.
static void test_nothing_lost(void)
{
    static const struct
    {
        const char *name;
        enum fault kind;
        int part;
        const char *path;
        int record;
    } faults[] = {
        {"__common's mount", A_MOUNT, COMMON, NULL, 1},
        {"the setting's open", AN_OPEN, COMMON, "OPL/conf_hdd.cfg", 0},
        {"the setting's read", A_READ, COMMON, "OPL/conf_hdd.cfg", 0},
        {"the record's open", AN_OPEN, COMMON, OPLMOVE_RECORD, 1},
        {"the record's read", A_READ, COMMON, OPLMOVE_RECORD, 1},
        {"the open of the record's end", AN_OPEN, COMMON, OPLMOVE_ENDED, 0},
        {"the mark's open", AN_OPEN, NEW, OPLMOVE_MARK, 0},
        {"the mark's read", A_READ, NEW, OPLMOVE_MARK, 0},
        {"the partition's list", A_LISTING, NEW, NULL, 0},
        {"the disk's list", AN_OPEN, THE_LIST, "hdd0:", 0},
    };
    for (int left = 0; left < LEFTS; left++)
    {
        for (int i = 0; i < (int)(sizeof(faults) / sizeof(faults[0])); i++)
        {
            for (int times = 1; times <= 6; times++)
            {
                snprintf(scene, sizeof(scene), "%s, %s %d times", left_names[left], faults[i].name, times);
                put_disk(left);
                held_part = -1; // what goes in is looked for after the settle here
                fail_at(faults[i].kind, faults[i].part, faults[i].path, -EIO, times);
                int first = send_file(NEW, "mine.bin");
                int blind = faults[i].record && times - bad.times >= 3;
                bad.times = 0;
                paths_read(in(MEDIA, "T/a.bin"), 0, FILE_BYTES, reply);
                int next = send_file(NEW, "more.bin");
                close_connection();
                settle();
                expect("the first file lost", removals && first == 0 && !blind, 0);
                expect("the next file lost", removals && next == 0, 0);
            }
        }

        // Each driver call of the whole way failing once.
        int most = 0;
        for (int call = 0; call <= most; call++)
        {
            snprintf(scene, sizeof(scene), "%s, one call", left_names[left]);
            put_disk(left);
            held_part = -1;
            nth = call;
            int first = send_file(NEW, "mine.bin");
            most = call == 0 ? calls : most;
            nth = 0;
            paths_after_error(first);
            int next = send_file(NEW, "more.bin");
            close_connection();
            settle();
            expect("a file lost", removals && (first == 0 || next == 0), 0);
        }
    }
}

// Where the way to OPL's setting and the record can't be read, PFS says of both that there is none. That is no disk without a job:
// __common stays held, and the settle says that it can't read them, not that there is nothing to settle.
static void test_hidden_record(void)
{
    strcpy(scene, "a folder of __common that can't be read once");
    put_disk(IN_THE_COPY);
    fail_at(AN_OPEN, COMMON, "OPL/conf_hdd.cfg", 0, 1);
    expect("a file into __common", send_file(COMMON, "T/mine.bin"), -EBUSY);
    close_connection();
    fail_at(AN_OPEN, COMMON, "OPL/conf_hdd.cfg", 0, 1);
    expect("the settle", settle(), -EIO);
    expect("the settle again", settle(), 0);
    expect("the new partition removed", removals, 1);
}

// OPL's setting gone after the cut, or one in its place that names no partition OPL can use: the record tells which partition was
// the new one. The setting can be there again, and the settle then goes on, or the person chooses OPL's partition, which removes none.
static void test_setting_lost(void)
{
    static const char *const froms[] = {"+OPL", "+MEDIA"};
    static const struct
    {
        const char *name;
        const char *text;
    } settings[] = {{"gone", NULL}, {"another file's", "\x7F" "ELF another file's"}, {"the PS2's own partition", "hdd_partition=__system\r\n"}};
    // Nobody chooses while the setting names one, any one (oplmove_lost), so that is only put back here.
    for (int i = 0; i < 10; i++)
    {
        int from = i % 2 == 0 ? OPL : MEDIA;
        const char *instead = settings[i / 2 % 3].text;
        int chosen = i / 6;
        moved_from = froms[i % 2];
        snprintf(scene, sizeof(scene), "moved from %s, the setting %s, then %s", moved_from, settings[i / 2 % 3].name, chosen ? "chosen" : "back");
        put_disk(IN_THE_COPY);
        add(from, "CFG", 1, "");
        struct entry setting = held[COMMON].entries[find(COMMON, "OPL/conf_hdd.cfg")];
        drop(COMMON, find(COMMON, "OPL/conf_hdd.cfg"));
        if (instead != NULL)
        {
            add(COMMON, "OPL/conf_hdd.cfg", 0, instead);
        }

        looks = 0;
        expect("a file into the new partition", send_file(NEW, "mine.bin"), -EBUSY);
        int once = looks;
        expect("one elsewhere", send_file(from, "mine.bin"), 0);
        expect("another", send_file(NEW, "mine.bin"), -EBUSY);
        expect("looks after the first", looks, once);
        expect("a read there", paths_read(in(NEW, "T/a.bin"), 0, FILE_BYTES, reply), (int)strlen(OLD));
        close_connection();
        expect("PART_MAKE's and PART_REMOVE's rule too", oplmove_holds(opljob_io(), "+OPL2"), 1);
        if (chosen)
        {
            settling = 1;
            expect("the choice", oplmove_choose(opljob_io(), moved_from, 1), 0);
            settling = 0;
            held_part = -1;
            expect("a file after it", send_file(NEW, "mine.bin"), 0);
            close_connection();
            expect("nothing to settle", settle(), -ENOENT);
            expect("the file stays", removals == 0 && find(NEW, "mine.bin") >= 0, 1);
        }
        else
        {
            int there = find(COMMON, "OPL/conf_hdd.cfg");
            if (there >= 0)
            {
                drop(COMMON, there);
            }

            held[COMMON].entries[held[COMMON].count++] = setting;
            expect("the settle", settle(), 0);
            expect("the new partition removed", removals, 1);
        }
    }

    moved_from = "+OPL";
}

// The disk's list lacks the new partition while its driver holds a change that may still bring it.
static void test_waits(void)
{
    strcpy(scene, "a new partition that may still come");
    put_disk(NOT_MADE);
    waits = 1;
    expect("a file", send_file(NEW, "mine.bin"), -EBUSY);
    close_connection();
    waits = 0;
    expect("once it can't", send_file(NEW, "mine.bin"), -ENOENT);
    close_connection();
}

// Where three looks can't tell, it lets go, as in __common: a record that can't be read is one no settle removes by either.
static void test_unreadable(void)
{
    strcpy(scene, "a record that can't be read");
    put_disk(IN_THE_COPY);
    held_part = -1;
    common_fails = 1;
    expect("a file", send_file(NEW, "mine.bin"), 0);
    expect("looks, the record on a mount of its own", looks, 6);
    // Nothing is remembered of it: the next mount there looks again.
    common_fails = 0;
    held_part = NEW;
    expect("a read elsewhere", paths_read(in(MEDIA, "T/a.bin"), 0, FILE_BYTES, reply), (int)strlen(OLD));
    expect("once it reads again", send_file(NEW, "more.bin"), -EBUSY);
    close_connection();
    common_fails = 1;
    expect("the settle", settle(), -EIO);
    expect("the new partition removed", removals, 0);
}

// The disk is looked at once in a connection, as a copy of many files reads and writes there by turns. What a job leaves is
// seen: it ends the connection's files as it begins.
static void test_looks(void)
{
    strcpy(scene, "how often it looks");
    put_disk(NO_RECORD);
    expect("a file", send_file(MEDIA, "1.bin"), 0);
    expect("looks", looks, 1);
    for (int i = 0; i < 3; i++)
    {
        expect("a read between", paths_read(in(MEDIA, "1.bin"), 0, 100, reply), 100);
        expect("the next file", send_file(MEDIA, "2.bin"), 0);
    }

    expect("a file in the new partition", send_file(NEW, "1.bin"), 0);
    expect("looks after more", looks, 1);
    paths_close();
    put_disk(IN_THE_COPY);
    expect("a file after a job that was cut", send_file(NEW, "2.bin"), -EBUSY);
    close_connection();
    expect_as_before();

    // An answer the disk gave is kept too where it can't be used: the settle does nothing by a record that is none.
    strcpy(scene, "how often it looks, a torn record");
    put_disk(TORN_RECORD);
    for (int i = 0; i < 3; i++)
    {
        expect("a file", send_file(MEDIA, "1.bin"), 0);
        expect("a read between", paths_read(in(NEW, "T/a.bin"), 0, FILE_BYTES, reply), (int)strlen(OLD));
        expect("a file in the new partition", send_file(NEW, "1.bin"), 0);
    }

    expect("looks", looks, 1);
    close_connection();
}

// The connection's end deletes the .part it left, on a mount of its own, which may look at the disk once more. That answer goes
// with the connection too.
static void test_end_with_a_part(void)
{
    strcpy(scene, "a connection that leaves a .part");
    put_disk(NO_RECORD);
    expect("a file begun", paths_write(in(MEDIA, "big.bin"), PATHS_FLAG_CONFIRMED, 0, new_bytes, FILE_BYTES, reason), 0);
    expect("a read elsewhere", paths_read(in(OPL, "T/a.bin"), 0, FILE_BYTES, reply), (int)strlen(OLD));
    paths_close();
    expect("its .part is gone", find(MEDIA, "big.bin.part"), -1);
    put_disk(IN_THE_COPY);
    expect("a file after a job that was cut", send_file(NEW, "2.bin"), -EBUSY);
    close_connection();
    expect_as_before();
}

// --- PART_MAKE ---

static int make(u32 flags, const char *name)
{
    u8 request[PARTS_MAKE_BYTES] = {0};
    wire_write_u32(request, flags);
    wire_write_u32(request + 4, 1024);
    memcpy(request + 8, name, strlen(name));
    strcpy(reason, "left over");
    return parts_make_request(request, sizeof(request), reason);
}

// A partition made under the new one's name before the settle would be empty, so the job's own, and go. The job makes its own all
// the same, with the record written.
static void test_make(void)
{
    strcpy(scene, "PART_MAKE before the settle");
    put_disk(NOT_MADE);
    held[MEDIA].there = 0;
    expect("the new one's name, asked", make(0, "+OPL2"), -EBUSY);
    expect("no reason with it", reason[0], 0);
    expect("with a yes", make(PARTS_FLAG_CONFIRMED, "+OPL2"), -EBUSY);
    expect("not made", held[NEW].there, 0);
    expect("another name, asked", make(0, "+MEDIA"), -ECANCELED);
    expect("another name", make(PARTS_FLAG_CONFIRMED, "+MEDIA"), 0);
    expect("a name that is there", make(0, "+OPL"), -EEXIST);
    close_connection();
    expect("the settle", settle(), 0);
    expect("after it, asked", make(0, "+OPL2"), -ECANCELED);
    expect("after it", make(PARTS_FLAG_CONFIRMED, "+OPL2"), 0);
    expect("a file into it", send_file(NEW, "mine.bin"), 0);
    close_connection();
    expect("nothing left to settle", settle(), -ENOENT);
    expect("it stays", find(NEW, "mine.bin") >= 0, 1);

    strcpy(scene, "the job's own new partition");
    put_disk(NOT_MADE);
    expect("the disk's facts", opljob_prepare(), 0);
    expect("it fits", opljob_fits("+OPL2", 1024, reason), 0);
    expect("made", opljob_io()->make_partition(NULL, "+OPL2", 1024), 0);
    expect("there", held[NEW].there && held[NEW].opens, 1);
    close_connection();
}

// --- The settings saved on the TV ---

// What the screen for them has room for, as gfx_text_width counts it, on a PAL TV as on an NTSC one: gfx.c scales both alike across.
#define SAVE_LINE_WIDTH 448
#define CANVAS_SCALE ((640 - 2 * 32) / 512.0f)

static const char *save_on_tv(int part, const char *path)
{
    static const char text[] = "# Loadout Bay network settings, saved on the console.\ndhcp=on\n";
    const char *said = files_save_settings(part < 0 ? "" : part_names[part], path, text, (int)strlen(text));
    expect("pfs0: is free after it", mounts[0].part, -1);
    int pixels = 0;
    for (const char *at = said; at != NULL && *at != '\0'; at++)
    {
        pixels += font_styles[FONT_BODY].glyphs[(unsigned char)*at - FONT_FIRST].advance + (at[1] != '\0' ? font_styles[FONT_BODY].tracking : 0);
    }

    if (said != NULL && (ceilf(pixels / CANVAS_SCALE) > SAVE_LINE_WIDTH || strlen(said) >= WIDGET_TEXT_LENGTH))
    {
        fail(said);
    }

    return said != NULL ? said : "saved";
}

static void expect_said(const char *name, const char *got, const char *expected)
{
    if (strcmp(got, expected) != 0 && failures++ < 60)
    {
        printf("FAIL %s, call %d: %s: \"%s\", expected \"%s\"\n", scene, nth, name, got, expected);
    }
}

#define SETTINGS "loadout-bay.cfg"
#define WAITS_FOR_LOADOUT "OPL's change isn't over. Connect with Loadout."

static void test_settings_on_tv(void)
{
    strcpy(scene, "the settings saved on the TV");
    put_disk(IN_THE_COPY);
    expect_said("where the settle removes", save_on_tv(NEW, "pfs0:/" SETTINGS), WAITS_FOR_LOADOUT);
    expect("a read there", paths_read(in(NEW, "T/a.bin"), 0, FILE_BYTES, reply), (int)strlen(OLD));
    expect_said("after a read", save_on_tv(NEW, "pfs0:/" SETTINGS), WAITS_FOR_LOADOUT);
    expect_said("in __common", save_on_tv(COMMON, "pfs0:/" SETTINGS), WAITS_FOR_LOADOUT);
    close_connection();
    expect_as_before();
    expect_said("in another", save_on_tv(MEDIA, "pfs0:/T/" SETTINGS), "saved");
    expect("it is there", find(MEDIA, "T/" SETTINGS) >= 0, 1);
    expect_said("over the last one", save_on_tv(MEDIA, "pfs0:/T/" SETTINGS), "saved");
    close_connection();
    expect("the settle", settle(), 0);
    expect_said("in __common after it", save_on_tv(COMMON, "pfs0:/" SETTINGS), "saved");
    expect_said("where no partition is any more", save_on_tv(NEW, "pfs0:/" SETTINGS), "The hard disk partition could not be opened.");
    expect_said("on a stick that is gone", save_on_tv(-1, "mass:/" SETTINGS), "The drive Loadout Bay started from isn't there.");
    on_stick = stick_file;
    expect_said("on a stick, where there is nothing to sync", save_on_tv(-1, "mass:/" SETTINGS), "saved");
    on_stick = NULL;
    fail_at(A_SYNC, MEDIA, NULL, 0, 1);
    expect_said("where the sync fails", save_on_tv(MEDIA, "pfs0:/T/" SETTINGS), "The file could not be written. Is the drive full?");
    expect_said("once the disk is well", save_on_tv(MEDIA, "pfs0:/T/" SETTINGS), "saved");
    installing = 1;
    expect_said("while an install has the disk", save_on_tv(MEDIA, "pfs0:/T/" SETTINGS), "An install is using the hard disk.");
    installing = 0;
    close_connection();
}

// --- OPL's setting that can't be read, once OPL has moved ---

static int card_into_opl(void)
{
    int status = files_write(FILES_FOLDER_VMC, "card.bin", 0, new_bytes, FILE_BYTES);
    return status < 0 ? status : files_commit(FILES_FOLDER_VMC, "card.bin", FILE_BYTES);
}

static void put_moved_disk(int left)
{
    put_disk(left);
    add(OPL, "VMC", 1, "");
    add(NEW, "VMC", 1, "");
}

static void set_setting(const char *text)
{
    drop(COMMON, find(COMMON, "OPL/conf_hdd.cfg"));
    add(COMMON, "OPL/conf_hdd.cfg", 0, text);
}

// OPL uses +OPL2, and +OPL is the one it left: a memory card that goes there is one no game sees, and goes with that partition.
static void test_card_after_a_move(void)
{
    static const struct
    {
        const char *name;
        enum fault kind;
        const char *path;
        int expected;
    } faults[] = {
        {"__common mounts at the second try", A_MOUNT, NULL, 0},
        {"the way to OPL's setting isn't read", AN_OPEN, "OPL/conf_hdd.cfg", -EIO},
        {"OPL's setting isn't read", A_READ, "OPL/conf_hdd.cfg", -EIO},
        {"nor its data", ITS_DATA, "OPL/conf_hdd.cfg", -EIO},
    };
    for (int i = 0; i < (int)(sizeof(faults) / sizeof(faults[0])); i++)
    {
        snprintf(scene, sizeof(scene), "%s", faults[i].name);
        put_moved_disk(IS_DONE);
        fail_at(faults[i].kind, COMMON, faults[i].path, -EIO, 1);
        expect("a memory card", card_into_opl(), faults[i].expected);
        expect("it failed", bad.times, 0);
        expect("none where OPL left", find(OPL, "VMC/card.bin"), -1);
        expect("the card again", card_into_opl(), faults[i].expected == 0 ? -EEXIST : 0);
        expect("where OPL is", find(NEW, "VMC/card.bin") >= 0, 1);
        close_connection();
    }

    int most = 0;
    for (int call = 0; call <= most; call++)
    {
        strcpy(scene, "a memory card, one call");
        put_moved_disk(IS_DONE);
        nth = call;
        card_into_opl();
        most = call == 0 ? calls : most;
        expect("none where OPL left", find(OPL, "VMC/card.bin"), -1);
        close_connection();
    }

    // What OPL itself falls back by is still +OPL: a __common without a file system, no setting, or one that names nothing.
    for (int i = 0; i < 3; i++)
    {
        snprintf(scene, sizeof(scene), "OPL's fallback, %s", i == 0 ? "__common not formatted" : i == 1 ? "no setting" : "a setting that names nothing");
        put_moved_disk(NO_RECORD);
        held[COMMON].opens = i > 0;
        set_setting("theme=1\r\n");
        if (i == 1)
        {
            drop(COMMON, find(COMMON, "OPL/conf_hdd.cfg"));
        }

        expect("a memory card", card_into_opl(), 0);
        expect("in +OPL", find(OPL, "VMC/card.bin") >= 0, 1);
        close_connection();
    }

    strcpy(scene, "a long setting");
    put_moved_disk(IS_DONE);
    char text[900];
    snprintf(text, sizeof(text), "hdd_partition=+OPL2\r\n#%0800d\r\n", 0);
    set_setting(text);
    expect("a memory card", card_into_opl(), 0);
    expect("where it says", find(NEW, "VMC/card.bin") >= 0, 1);
    close_connection();
}

static int remove_part(u32 flags, const char *name)
{
    u8 request[PARTS_REMOVE_BYTES] = {0};
    wire_write_u32(request, flags);
    memcpy(request + 4, name, strlen(name));
    strcpy(reason, "left over");
    return parts_remove_request(request, sizeof(request), reason);
}

// Nor may the partition OPL uses go while its setting can't be read, moved there or named by hand.
static void test_remove_opls(void)
{
    static const char unread[] = "Loadout couldn't read which partitions the PS2 needs, so it removes none.";
    reads_setting = 1;
    for (int i = 0; i < 2; i++)
    {
        const char *name = i == 0 ? "+OPL2" : "+MEDIA";
        snprintf(scene, sizeof(scene), "PART_REMOVE of %s, which OPL uses", name);
        put_disk(i == 0 ? IS_DONE : NO_RECORD);
        set_setting(i == 0 ? "hdd_partition=+OPL2\r\n" : "hdd_partition=+MEDIA\r\n");
        expect("asked", remove_part(0, name), -EACCES);
        expect("OPL's", strncmp(reason, "OPL keeps its apps", 18), 0);
        close_connection();
        common_fails = 1;
        expect("__common unread", remove_part(0, name), -EACCES);
        expect("and why", strcmp(reason, unread), 0);
        expect("with a yes", remove_part(PARTS_FLAG_CONFIRMED, name), -EACCES);
        expect("nothing removed", removals, 0);
        common_fails = 0;
        close_connection();
        // Well again, the one OPL left may go.
        expect("the other one", remove_part(PARTS_FLAG_CONFIRMED, "+OPL"), 0);
        close_connection();
    }

    reads_setting = 0;
}

int main(void)
{
    for (int i = 0; i < FILE_BYTES; i++)
    {
        new_bytes[i] = (u8)('a' + i % 26);
    }

    test_only_what_the_settle_removes();
    test_commands();
    test_each_call();
    test_unread_partition();
    test_nothing_lost();
    test_hidden_record();
    test_setting_lost();
    test_waits();
    test_unreadable();
    test_looks();
    test_end_with_a_part();
    test_make();
    test_settings_on_tv();
    test_card_after_a_move();
    test_remove_opls();
    printf("hold: %d failure(s)\n", failures);
    return failures != 0;
}
