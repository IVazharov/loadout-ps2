// Tests of the console's part of paths.c, files.c, browse.c and upgrade.c (ELF_SAVE) built for the PC: `make -C ps2 test`. fileXio and libmc are a
// partition, a USB stick and two memory cards in memory, each with its own driver's codes and ways, and a second stick and
// card to put in. A command runs once for each driver call it makes, with that call failing in one way (enum way), and then
// what the devices hold is looked at.

#define NEWLIB_PORT_AWARE

#include "bench.h"
#include "browse.h"
#include "disk.h"
#include "files.h"
#include "install.h"
#include "loadout-fatfs.h"
#include "oplmove.h"
#include "paths.h"
#include "paths_internal.h"
#include "setup.h"
#include "ui.h"
#include "upgrade.h"
#include "wire.h"

#include <errno.h>
#include <fcntl.h>
#include <stdarg.h>
#include <stdio.h>
#include <string.h>
#include <strings.h>

#include <elf_loader_common.h>
#include <fileXio_rpc.h>
#include <hdd-ioctl.h>
#include <io_common.h>
#include <iox_stat.h>
#include <libmc.h>

static int failures;
// The scene, and the driver call that fails in it.
static char scene[200];
static int nth;

static void fail(const char *what)
{
    if (failures++ < 60)
    {
        printf("FAIL %s, call %d: %s\n", scene, nth, what);
    }
}

static void expect(const char *name, int got, int expected)
{
    if (got != expected)
    {
        printf("FAIL %s: %d, expected %d\n", name, got, expected);
        failures++;
    }
}

static void expect_text(const char *name, const char *got, const char *expected)
{
    if (strcmp(got, expected) != 0)
    {
        printf("FAIL %s: \"%s\", expected \"%s\"\n", name, got, expected);
        failures++;
    }
}

// --- The devices ---

enum device
{
    DISK, // the partition +OPL, or __common (disk_partition)
    STICK,
    CARD,
    CARD_2,
    OTHER_STICK,
    OTHER_CARD,
    DEVICES
};

#define MOST_ENTRIES 40
#define MOST_BYTES 1200
#define PATH_BYTES 200

// Everything on a device in one list, by its path there.
struct entry
{
    char path[PATH_BYTES];
    int folder;
    int size;
    int cluster;
    int marked; // read-only, as Windows marks a file or folder
    unsigned char bytes[MOST_BYTES];
};

struct contents
{
    struct entry entries[MOST_ENTRIES];
    int count;
};

static struct contents held[DEVICES];
static struct contents fresh_held[DEVICES];
static int stick_in;
static int card_in[2];
static int card_news[2]; // MCMAN tells another card once, to the call that comes first
static int next_cluster;
static const char *disk_partition = "hdd0:+OPL";
static int mounted_partition;
static int mounted_to_write;
static int unsettled; // a job of OPL's partition is cut, and OPL's setting in __common may lie on room that counts as free
static int folders_full; // no folder of the stick takes another entry, nor a longer name

enum way
{
    FAILS,
    FAILS_AFTER, // it does its work, and answers an error
    CUT,         // the power goes: it and every call after it
    PULLED,      // the device comes out, or the disk stops answering
    SWAPPED,     // so, and another one is in before the next command
    FULL,        // a write finds the device full, and so does every one after it
    WAYS
};
static const char *const way_names[] = {"a call fails", "a call fails after its work", "a power cut", "pulled", "swapped", "full"};
static enum way way;
static int calls;
static int gone;
static int is_full;
static int full_units;     // the units a full stick or partition still has free, UNIT bytes each
static int bak_gives_room; // a .bak's delete makes room on a full device
static int card_kb;        // the KB a memory card holds, 0 for as many as asked
static int denied_at;      // the call that last refused a delete for the read-only mark
static int full_look;      // MCSERV gives a full card's look MCMAN's "full" (-3), as one that counts no free cluster may
static int swaps_by_look;  // a card pulled out has another in its place by the next look at its slot
static int look_failed;    // a look at the free room of the stick or the partition failed
#define UNIT 128

// Counts a driver call: whether it fails.
static int step(void)
{
    calls++;
    gone |= nth > 0 && calls >= nth && (way == PULLED || way == SWAPPED);
    return gone || (nth > 0 && ((way == FAILS && calls == nth) || (way == CUT && calls >= nth)));
}

static int fails_after(void)
{
    return way == FAILS_AFTER && calls == nth;
}

static int is_stick(int device)
{
    return device == STICK || device == OTHER_STICK;
}

static int is_card(int device)
{
    return device == CARD || device == CARD_2 || device == OTHER_CARD;
}

// The driver's own code: an errno, FatFs's or MCMAN's.
static int code(int device, int disk, int stick, int card)
{
    return -(device == DISK ? disk : is_stick(device) ? stick : card);
}

static int broken(int device)
{
    return code(device, EIO, 1, 12);
}

static int find(int device, const char *path)
{
    for (int i = 0; i < held[device].count; i++)
    {
        const char *there = held[device].entries[i].path;
        if ((is_stick(device) ? strcasecmp(there, path) : strcmp(there, path)) == 0)
        {
            return i;
        }
    }

    return -1;
}

static void fill(unsigned char *bytes, const char *text, int size)
{
    for (int i = 0; i < size; i++)
    {
        bytes[i] = (unsigned char)text[(size_t)i % strlen(text)];
    }
}

static int add(int device, const char *path, int folder, const char *text, int size)
{
    struct entry *entry = &held[device].entries[held[device].count];
    memset(entry, 0, sizeof(*entry));
    snprintf(entry->path, sizeof(entry->path), "%s", path);
    entry->folder = folder;
    entry->size = size;
    entry->cluster = size > 0 ? next_cluster++ : 0;
    fill(entry->bytes, text, size);
    return held[device].count++;
}

static void drop(int device, int at)
{
    struct contents *on = &held[device];
    const char *path = on->entries[at].path;
    is_full &= !(bak_gives_room && strcmp(path + strlen(path) - 4, ".bak") == 0);
    memmove(&on->entries[at], &on->entries[at + 1], (size_t)(on->count - at - 1) * sizeof(struct entry));
    on->count--;
}

// The KB the entries on a memory card take, a KB each at least, as a folder's first cluster.
static int card_used(int device)
{
    int used = 0;
    for (int i = 0; i < held[device].count; i++)
    {
        int size = held[device].entries[i].size;
        used += size > 0 || held[device].entries[i].folder ? (size + 1023) / 1024 + held[device].entries[i].folder : 0;
    }

    return used;
}

// Whether path under folder ("" for the root) is an entry of it: its name, or NULL.
static const char *name_in(const char *path, const char *folder)
{
    size_t length = strlen(folder);
    const char *name = length == 0 ? path : strncmp(path, folder, length) == 0 && path[length] == '/' ? path + length + 1 : NULL;
    return name != NULL && strchr(name, '/') == NULL ? name : NULL;
}

static int has_entries(int device, const char *folder)
{
    for (int i = 0; i < held[device].count; i++)
    {
        if (name_in(held[device].entries[i].path, folder) != NULL)
        {
            return 1;
        }
    }

    return 0;
}

static int folder_there(int device, const char *path)
{
    char folder[PATH_BYTES];
    snprintf(folder, sizeof(folder), "%s", path);
    char *slash = strrchr(folder, '/');
    if (slash == NULL)
    {
        return 1;
    }

    *slash = '\0';
    int i = find(device, folder);
    return i >= 0 && held[device].entries[i].folder;
}

// --- fileXio ---

struct place
{
    int device;
    int slot; // a memory card's, else -1
    char path[PATH_BYTES];
};

static struct
{
    int open;
    int folder;
    int writing;
    int error; // the driver's own, which it keeps once a read or write of the file failed
    int at;
    int next;
    struct place place;
} files[64];

static int place_of(const char *io, struct place *place)
{
    const char *path = strchr(io, ':');
    path += path != NULL;
    path += strspn(path, "/");
    snprintf(place->path, sizeof(place->path), "%s", path);
    size_t length = strlen(place->path);
    while (length > 0 && place->path[length - 1] == '/')
    {
        place->path[--length] = '\0';
    }

    place->slot = strncmp(io, "mc", 2) == 0 ? io[2] == '1' : -1;
    place->device = place->slot >= 0 ? card_in[place->slot] : strncmp(io, "mass", 4) == 0 ? stick_in : DISK;
    return place->device != DISK || mounted_partition;
}

// A call on a path begins: 0, or what it answers instead.
static int begin(const char *io, struct place *place)
{
    int fails = step();
    if (!place_of(io, place))
    {
        return -ENODEV;
    }

    if (fails)
    {
        return broken(place->device);
    }

    int swapped = place->slot >= 0 && card_news[place->slot];
    if (swapped)
    {
        card_news[place->slot] = 0;
    }

    return swapped ? -1 : 0;
}

static int still_in(int file)
{
    const struct place *place = &files[file].place;
    return !gone && place->device == (place->slot >= 0 ? card_in[place->slot] : place->device == DISK ? DISK : stick_in);
}

static int take_file(const struct place *place, int folder, int writing)
{
    for (int file = 2; file < 64; file++)
    {
        if (!files[file].open)
        {
            memset(&files[file], 0, sizeof(files[file]));
            files[file].open = 1;
            files[file].folder = folder;
            files[file].writing = writing;
            files[file].place = *place;
            return file;
        }
    }

    return -EMFILE;
}

// The hard disk's partition is changed only where it is mounted for that, and no file is written in __common before the settle.
static void mount_check(const struct place *place, int takes_room)
{
    if (place->device == DISK && !mounted_to_write)
    {
        fail("a change in a partition mounted to be read");
    }

    if (place->device == DISK && takes_room && unsettled && strcmp(disk_partition, "hdd0:__common") == 0)
    {
        fail("room taken in __common before the settle");
    }
}

// FatFs locks no file: a change of one that is open would let its close write over another's entry.
static void busy_check(const struct place *place)
{
    for (int file = 2; file < 64; file++)
    {
        if (files[file].open && !files[file].folder && files[file].place.device == place->device
            && strcasecmp(files[file].place.path, place->path) == 0)
        {
            fail("a change of a file still open");
        }
    }
}

int fileXioMount(const char *mountpoint, const char *blockdev, int flag)
{
    (void)mountpoint;
    if (step())
    {
        return -EIO;
    }

    mounted_partition = strcmp(blockdev, disk_partition) == 0;
    mounted_to_write = mounted_partition && flag == FIO_MT_RDWR;
    return mounted_partition ? 0 : -ENOENT;
}

int fileXioUmount(const char *mountpoint)
{
    (void)mountpoint;
    for (int file = 2; file < 64; file++)
    {
        if (files[file].open && files[file].place.device == DISK)
        {
            fail("an unmount with a file open");
        }
    }

    mounted_partition = 0;
    mounted_to_write = 0;
    return 0;
}

const struct oplmove_io *opljob_io(void) { return NULL; }

int oplmove_unsettled(const struct oplmove_io *io)
{
    (void)io;
    return unsettled;
}

// What a cut move's new partition takes is hold_test's.
int oplmove_would_remove(const struct oplmove_io *io, char *name)
{
    (void)io;
    name[0] = '\0';
    return 0;
}

int fileXioOpen(const char *io, int flags, ...)
{
    struct place place;
    int status = begin(io, &place);
    if (status < 0)
    {
        return status;
    }

    int device = place.device;
    int i = find(device, place.path);
    int create = (flags & FIO_O_CREAT) != 0;
    if (create || (flags & FIO_O_WRONLY) != 0)
    {
        mount_check(&place, 1);
    }

    if (i < 0 && (!create || !folder_there(device, place.path)))
    {
        return code(device, ENOENT, create ? 5 : 4, 4);
    }

    if (i >= 0 && held[device].entries[i].folder && !is_card(device))
    {
        return code(device, EISDIR, 4, 4);
    }

    if (is_stick(device) && (i < 0 ? folders_full : (flags & FIO_O_WRONLY) && held[device].entries[i].marked))
    {
        return -7;
    }

    if (i < 0)
    {
        add(device, place.path, 0, "", 0);
    }
    else if (create && (is_card(device) || (flags & FIO_O_TRUNC)))
    {
        held[device].entries[i].size = 0;
    }

    return fails_after() ? broken(device) : take_file(&place, 0, (flags & FIO_O_WRONLY) != 0);
}

// PFS answers a close with 0 whatever the disk did; the stick's driver gives a write's error then, and MCMAN forgets a file
// whose write failed.
int fileXioClose(int file)
{
    int fails = step();
    if (!files[file].open)
    {
        fail("a close of a file that isn't open");
        return -EBADF;
    }

    files[file].open = 0;
    int device = files[file].place.device;
    return device == DISK                                 ? 0
           : fails || fails_after() || !still_in(file)    ? broken(device)
           : files[file].writing && files[file].error     ? code(device, 0, 1, 5)
                                                          : 0;
}

s64 fileXioLseek64(int file, s64 offset, int whence)
{
    int fails = step();
    int device = files[file].place.device;
    int i = find(device, files[file].place.path);
    if (fails || i < 0 || !still_in(file))
    {
        return broken(device);
    }

    if (files[file].error)
    {
        return device == DISK ? files[file].at : code(device, 0, 1, 5);
    }

    files[file].at = (int)offset + (whence == SEEK_END ? held[device].entries[i].size : whence == SEEK_CUR ? files[file].at : 0);
    return files[file].at;
}

int fileXioLseek(int file, int offset, int whence)
{
    return (int)fileXioLseek64(file, offset, whence);
}

// fileXio answers a read or a write with the bytes before an error, and never tells the error.
int fileXioRead(int file, void *bytes, int size)
{
    int fails = step();
    int device = files[file].place.device;
    int i = find(device, files[file].place.path);
    if (fails || i < 0 || !still_in(file))
    {
        files[file].error = 1;
        return 0;
    }

    int left = held[device].entries[i].size - files[file].at;
    int count = size < left ? size : left > 0 ? left : 0;
    memcpy(bytes, held[device].entries[i].bytes + files[file].at, (size_t)count);
    files[file].at += count;
    return count;
}

int fileXioWrite(int file, const void *bytes, int size)
{
    int fails = step();
    int device = files[file].place.device;
    int i = find(device, files[file].place.path);
    if (!files[file].writing)
    {
        fail("a write of a file opened to read");
    }

    if (fails || files[file].error || i < 0 || !still_in(file) || files[file].at + size > MOST_BYTES)
    {
        files[file].error = 1;
        return 0;
    }

    struct entry *entry = &held[device].entries[i];
    is_full |= (way == FULL && calls == nth)
               || (is_card(device) && card_kb > 0
                   && card_used(device) + (files[file].at + size + 1023) / 1024 - (entry->size + 1023) / 1024 > card_kb);
    size = is_full ? size / 2 : size;
    memcpy(entry->bytes + files[file].at, bytes, (size_t)size);
    files[file].at += size;
    entry->size = entry->size > files[file].at ? entry->size : files[file].at;
    entry->cluster = entry->cluster > 0 ? entry->cluster : next_cluster++;
    // MCMAN ends a file's handle at any write that fails, a full card's too, so its close fails as after an error.
    files[file].error = fails_after() || (is_full && is_card(device));
    return fails_after() ? 0 : size;
}

// FatFs and MCMAN take an empty folder for a file; FatFs says "denied" of one that isn't empty and of a read-only entry.
static int remove_entry(const char *io, int folders)
{
    struct place place;
    int status = begin(io, &place);
    if (status < 0)
    {
        return status;
    }

    int device = place.device;
    int i = find(device, place.path);
    mount_check(&place, 0);
    busy_check(&place);
    if (i < 0)
    {
        return code(device, ENOENT, 4, 4);
    }

    if (has_entries(device, place.path))
    {
        return code(device, ENOTEMPTY, 7, 6);
    }

    if (held[device].entries[i].marked)
    {
        denied_at = calls;
        return -7;
    }

    if (device == DISK && held[device].entries[i].folder != folders)
    {
        return folders ? -ENOTDIR : -EISDIR;
    }

    drop(device, i);
    return fails_after() ? broken(device) : 0;
}

int fileXioRemove(const char *io)
{
    return remove_entry(io, 0);
}

int fileXioRmdir(const char *io)
{
    return remove_entry(io, 1);
}

int fileXioRename(const char *io, const char *to)
{
    struct place place;
    struct place target;
    int status = begin(io, &place);
    if (status < 0)
    {
        return status;
    }

    place_of(to, &target);
    mount_check(&place, 1);
    busy_check(&place);
    busy_check(&target);
    int device = place.device;
    if (is_card(device))
    {
        fail("a rename asked of a memory card");
        return -48;
    }

    int i = find(device, place.path);
    int taken = find(device, target.path);
    if (i < 0 || (taken >= 0 && taken != i && is_stick(device)))
    {
        return i < 0 ? code(device, ENOENT, 4, 4) : -8;
    }

    if (is_stick(device) && folders_full && strlen(target.path) > strlen(place.path))
    {
        return -7;
    }

    if (taken >= 0 && taken != i)
    {
        // PFS takes the file of the new name away and says nothing.
        drop(device, taken);
        i = find(device, place.path);
    }

    size_t length = strlen(place.path);
    for (int j = 0; j < held[device].count; j++)
    {
        char *path = held[device].entries[j].path;
        if (j == i || (strncmp(path, place.path, length) == 0 && path[length] == '/'))
        {
            char moved[2 * PATH_BYTES];
            snprintf(moved, sizeof(moved), "%s%s", target.path, path + length);
            snprintf(path, PATH_BYTES, "%.*s", PATH_BYTES - 1, moved);
        }
    }

    return fails_after() ? broken(device) : 0;
}

int fileXioMkdir(const char *io, int mode)
{
    (void)mode;
    struct place place;
    int status = begin(io, &place);
    if (status < 0)
    {
        return status;
    }

    int device = place.device;
    mount_check(&place, 1);
    if (find(device, place.path) >= 0)
    {
        return code(device, EEXIST, 8, 4);
    }

    if (!folder_there(device, place.path))
    {
        return code(device, ENOENT, 5, 4);
    }

    if (is_stick(device) && folders_full)
    {
        return -7;
    }

    add(device, place.path, 1, "", 0);
    return 0;
}

static void entry_stat(int device, int i, iox_stat_t *stat)
{
    memset(stat, 0, sizeof(*stat));
    const struct entry *entry = i < 0 ? NULL : &held[device].entries[i];
    stat->mode = (entry == NULL || entry->folder ? FIO_S_IFDIR : FIO_S_IFREG) | FIO_S_IROTH | FIO_S_IXOTH
                 | (entry != NULL && entry->marked ? 0 : FIO_S_IWOTH);
    stat->size = entry == NULL ? 0 : (unsigned)entry->size;
}

int fileXioGetStat(const char *io, iox_stat_t *stat)
{
    struct place place;
    int status = begin(io, &place);
    if (status < 0)
    {
        return status;
    }

    if (is_card(place.device))
    {
        fail("a stat asked of a memory card");
        return 0;
    }

    int i = place.path[0] == '\0' ? -1 : find(place.device, place.path);
    if (i < 0 && place.path[0] != '\0')
    {
        return code(place.device, ENOENT, 4, 4);
    }

    entry_stat(place.device, i, stat);
    return 0;
}

int fileXioDopen(const char *io)
{
    struct place place;
    int status = begin(io, &place);
    if (status < 0)
    {
        return status;
    }

    int i = place.path[0] == '\0' ? -1 : find(place.device, place.path);
    if (place.path[0] != '\0' && (i < 0 || !held[place.device].entries[i].folder))
    {
        return code(place.device, ENOENT, 4, 4);
    }

    return take_file(&place, 1, 0);
}

int fileXioDclose(int file)
{
    return fileXioClose(file);
}

int fileXioDread(int file, iox_dirent_t *found)
{
    int fails = step();
    int device = files[file].place.device;
    if (fails || !still_in(file))
    {
        return broken(device);
    }

    while (files[file].next < held[device].count)
    {
        int i = files[file].next++;
        const char *name = name_in(held[device].entries[i].path, files[file].place.path);
        if (name != NULL)
        {
            entry_stat(device, i, &found->stat);
            snprintf(found->name, sizeof(found->name), "%s", name);
            return 1;
        }
    }

    return 0;
}

int fileXioSync(const char *devname, int flag)
{
    (void)devname;
    (void)flag;
    return 0;
}

// The first cluster of a file on the stick, by its driver.
int fileXioIoctl(int file, int command, void *argument)
{
    (void)command;
    (void)argument;
    int fails = step();
    int i = find(files[file].place.device, files[file].place.path);
    return fails || i < 0 || !still_in(file) ? broken(files[file].place.device) : held[files[file].place.device].entries[i].cluster;
}

int fileXioDevctl(const char *name, int command, void *argument, unsigned int argument_bytes, void *reply, unsigned int reply_bytes)
{
    (void)argument;
    (void)argument_bytes;
    (void)reply_bytes;
    int fails = step();
    look_failed |= fails && command != LOADOUT_FATFS_MARK;
    if (strncmp(name, "pfs0:", 5) == 0 && (command == PDIOC_ZONESZ || command == PDIOC_ZONEFREE))
    {
        return fails ? -EIO : command == PDIOC_ZONESZ ? UNIT : is_full ? full_units : 900;
    }

    if (fails || strncmp(name, "mass", 4) != 0 || (command != LOADOUT_FATFS_MARK && command != LOADOUT_FATFS_ROOM))
    {
        return -ENXIO;
    }

    struct loadout_fatfs_volume volume = {0};
    volume.clusters = 1000;
    volume.cluster_bytes = UNIT;
    volume.serial = stick_in == STICK ? 11 : 22;
    volume.free = is_full ? full_units : 900;
    if (command == LOADOUT_FATFS_MARK)
    {
        loadout_fatfs_mark_put(reply, &volume);
    }
    else
    {
        loadout_fatfs_room_put(reply, &volume);
    }

    return 0;
}

// --- libmc ---

static int card_result;

int mcInit(int type)
{
    (void)type;
    return 0;
}

int mcGetInfo(int port, int slot, int *type, int *free_kb, int *format)
{
    (void)slot;
    if (gone && swaps_by_look)
    {
        gone = 0;
        nth = 0;
        card_in[port] = OTHER_CARD;
        card_news[port] = 1;
    }

    if (type != NULL)
    {
        *type = 2;
    }

    if (free_kb != NULL)
    {
        *free_kb = is_full ? 0 : card_kb > 0 ? card_kb - card_used(card_in[port]) : 4000;
    }

    if (format != NULL)
    {
        *format = 1;
    }

    card_result = step() ? -10 : card_news[port] ? -1 : full_look && is_full && free_kb != NULL ? -3 : 0;
    card_news[port] = 0;
    return 0;
}

int mcSync(int mode, int *command, int *result)
{
    (void)mode;
    (void)command;
    if (result != NULL)
    {
        *result = card_result;
    }

    return 1;
}

int mcGetDir(int port, int slot, const char *name, unsigned mode, int most, sceMcTblGetDir *table)
{
    (void)port; (void)slot; (void)name; (void)mode; (void)most; (void)table;
    card_result = 0;
    return 0;
}

int mcSetFileInfo(int port, int slot, const char *name, const sceMcTblGetDir *info, unsigned flags)
{
    (void)port; (void)slot; (void)name; (void)info; (void)flags;
    card_result = 0;
    return 0;
}

int mcFormat(int port, int slot)
{
    (void)port; (void)slot;
    card_result = 0;
    return 0;
}

// --- The rest of Loadout Bay ---

static u64 microseconds;
// No launcher loads the driver in a folder a scene deletes.
static int no_driver;

u64 bench_now_microseconds(void)
{
    return microseconds += 1000;
}

// --- newlib and the loader, for upgrade.c ---

// Newlib's calls reach fileXio, and errno is the driver's own number (the Makefile's --wrap).
static int newlib(int status)
{
    if (status >= 0)
    {
        return status;
    }

    errno = -status;
    return -1;
}

int __wrap_open(const char *path, int flags, ...)
{
    return newlib(fileXioOpen(path, (flags & O_ACCMODE) == O_RDONLY ? FIO_O_RDONLY
                                                                    : FIO_O_WRONLY | ((flags & O_CREAT) != 0 ? FIO_O_CREAT : 0)
                                                                          | ((flags & O_TRUNC) != 0 ? FIO_O_TRUNC : 0)));
}

int __wrap_close(int file) { return newlib(fileXioClose(file)); }
long __wrap_read(int file, void *bytes, unsigned long size) { return newlib(fileXioRead(file, bytes, (int)size)); }
long __wrap_write(int file, const void *bytes, unsigned long size) { return newlib(fileXioWrite(file, bytes, (int)size)); }
int __wrap_remove(const char *path) { return newlib(fileXioRemove(path)); }
int __wrap_rename(const char *path, const char *to) { return newlib(fileXioRename(path, to)); }

int elf_loader_is_elf_valid_for_loading(const void *bytes, size_t size)
{
    (void)bytes, (void)size;
    return 0;
}

int elf_loader_exec_elf_prepare_loadinfo(elf_loader_execinfo_t *start, const void *bytes, size_t size)
{
    (void)start, (void)bytes, (void)size;
    return 0;
}

// The loader's room for the path and the arguments, each with its NUL, is payload's.
int elf_loader_exec_elf_prepare_arginfo(elf_loader_execinfo_t *start, const char *path, const char *partition, int argc, char *argv[])
{
    size_t bytes = strlen(path) + 1 + (partition != NULL ? strlen(partition) : 0);
    for (int i = 0; i < argc; i++)
    {
        bytes += strlen(argv[i]) + 1;
    }

    return bytes <= sizeof(start->arginfo.payload) ? 0 : -40;
}

u64 GetTimerSystemTime(void) { return 0; }
int WaitSema(int semaphore) { return semaphore; }
int SignalSema(int semaphore) { return semaphore; }

int install_busy(void) { return 0; }
int disk_ready(void) { return 1; }
void setup_forget(void) {}

void ui_set_opl_space(enum ui_opl state, unsigned long long free_bytes, unsigned long long total_bytes)
{
    (void)state; (void)free_bytes; (void)total_bytes;
}

void wire_write_u32(u8 *at, u32 value)
{
    for (int i = 0; i < 4; i++)
    {
        at[i] = (u8)(value >> (8 * i));
    }
}

// On each device a launcher starts keep.elf and loads usb.irx.
int setup_detect(struct guard_setup *setup, char *info, size_t info_size)
{
    static const char *const starts[] = {"hdd0:+OPL/T/keep.elf", "mass0:/T/keep.elf", "mc0:/T/keep.elf"};
    static const char *const drivers[] = {"hdd0:+OPL/T/usb.irx", "mass0:/T/usb.irx", "mc0:/T/usb.irx"};
    memset(setup, 0, sizeof(*setup));
    strcpy(setup->opl_partition, "+OPL");
    snprintf(info, info_size, "bay=0\n");
    guard_parse("hdd0:__common/T/keep.elf", &setup->confirm[setup->confirm_count++]);
    for (int i = 0; i < 3; i++)
    {
        guard_parse(starts[i], &setup->confirm[setup->confirm_count++]);
        if (!no_driver)
        {
            guard_parse(drivers[i], &setup->never[setup->never_count++]);
        }
    }

    return 0;
}

int setup_card_changed(int port)
{
    (void)port;
    return 0;
}

int setup_console_info(char *info, size_t info_size)
{
    snprintf(info, info_size, "bay=0\n");
    return 0;
}

// --- The scenes ---

static const struct
{
    const char *path;  // as the PATH commands name the folder
    enum device device;
} places[] = {{"hdd0:+OPL/T", DISK}, {"mass0:/T", STICK}, {"mc0:/T", CARD}};
#define PLACES 3

#define OLD "old file, whole. "
#define OLDER "the .bak before it. "
#define NEW "NEW FILE'S BYTES! "
#define FILE_BYTES 300
#define BAK_BYTES 150
// The first of a file's two chunks: NEW whole so many times, so the second begins as a file does.
#define FIRST_BYTES 180

static u8 new_bytes[FILE_BYTES];
static u8 reply[BROWSE_REPLY_MAX];
static u32 reply_length;
static char reason[GUARD_REASON_MAX];

static const char *at(int place, const char *name)
{
    static char paths[4][PATH_BYTES];
    static int turn;
    char *path = paths[turn++ % 4];
    snprintf(path, PATH_BYTES, "%s/%s", places[place].path, name);
    return path;
}

static void put_in(int slot, int device)
{
    card_in[slot] = device;
    card_news[slot] = 1;
}

// Each device with the folder T: keep.elf, a.bin and usb.irx in it, their .bak files with with_bak, and on the stick and card
// to put in later files of their own under every name a command makes.
static void fresh(int with_bak)
{
    memset(files, 0, sizeof(files));
    memset(held, 0, sizeof(held));
    stick_in = STICK;
    card_in[0] = CARD;
    card_in[1] = CARD_2;
    card_news[0] = card_news[1] = 0;
    calls = gone = is_full = folders_full = no_driver = unsettled = 0;
    full_units = bak_gives_room = card_kb = denied_at = look_failed = swaps_by_look = 0;
    disk_partition = "hdd0:+OPL";
    next_cluster = 10;
    static const enum device all[] = {DISK, STICK, CARD, OTHER_STICK, OTHER_CARD};
    for (int i = 0; i < 5; i++)
    {
        int other = all[i] == OTHER_STICK || all[i] == OTHER_CARD;
        add(all[i], "T", 1, "", 0);
        add(all[i], "T/keep.elf", 0, other ? "ANOTHER'S " : OLD, FILE_BYTES);
        add(all[i], "T/a.bin", 0, other ? "ANOTHER'S " : OLD, FILE_BYTES);
        add(all[i], "T/usb.irx", 0, "driver ", 40);
        if (with_bak || other)
        {
            add(all[i], "T/keep.elf.bak", 0, other ? "ANOTHER'S .bak " : OLDER, BAK_BYTES);
            add(all[i], "T/a.bin.bak", 0, other ? "ANOTHER'S .bak " : OLDER, BAK_BYTES);
        }

        if (other)
        {
            add(all[i], "T/keep.elf.part", 0, "ANOTHER'S .part ", 200);
            add(all[i], "T/a.bin.part", 0, "ANOTHER'S .part ", 200);
        }
    }

    memcpy(fresh_held, held, sizeof(held));
}

// Whether a device holds what fresh put there, in any order.
static int as_before(int device)
{
    const struct contents *before = &fresh_held[device];
    int same = held[device].count == before->count;
    for (int i = 0; same && i < before->count; i++)
    {
        int j = find(device, before->entries[i].path);
        same = j >= 0 && held[device].entries[j].folder == before->entries[i].folder
               && held[device].entries[j].size == before->entries[i].size
               && memcmp(held[device].entries[j].bytes, before->entries[i].bytes, (size_t)before->entries[i].size) == 0;
    }

    return same;
}

static void expect_as_before(const char *name)
{
    for (int device = 0; device < DEVICES; device++)
    {
        if (!as_before(device))
        {
            printf("FAIL %s: device %d changed\n", name, device);
            failures++;
        }
    }
}

// Whether the place has T/<name><suffix> with these bytes.
static int whole(int place, const char *name, const char *suffix, const char *text, int size)
{
    char path[PATH_BYTES];
    static unsigned char bytes[MOST_BYTES];
    snprintf(path, sizeof(path), "T/%s%s", name, suffix);
    int i = find(places[place].device, path);
    fill(bytes, text, size);
    return i >= 0 && held[places[place].device].entries[i].size == size
           && memcmp(held[places[place].device].entries[i].bytes, bytes, (size_t)size) == 0;
}

static int there(int place, const char *name)
{
    char path[PATH_BYTES];
    snprintf(path, sizeof(path), "T/%s", name);
    return find(places[place].device, path) >= 0;
}

static struct entry *entry_at(int place, const char *path)
{
    return &held[places[place].device].entries[find(places[place].device, path)];
}

// Another device is in before the next command.
static void between(void)
{
    if (gone && way == SWAPPED)
    {
        gone = 0;
        nth = 0;
        stick_in = OTHER_STICK;
        put_in(0, OTHER_CARD);
    }
}

// What a device that failed or went told: never that there is no room, which only a full one says.
static void told(int status)
{
    if (status == -ENOSPC && !is_full)
    {
        fail("told as no room");
    }

    if (is_full && status != -ENOSPC)
    {
        fail("a full device isn't told as one");
    }
}

// Whether the card's slot has the swap sign, also after a look that found no card there: what is on it is left as it is.
static int card_left_alone(int place)
{
    int failed_call = nth;
    nth = 0;
    int swapped = place == CARD && paths_card_info(reply, &reply_length) == 0 && (reply[12] & PATHS_CARD_SWAPPED) != 0;
    nth = failed_call;
    return swapped;
}

// The connection ends, whatever failed over. What no command may ever touch is as it was.
static void close_connection(void)
{
    int failed_call = nth;
    if (way == FAILS || way == FAILS_AFTER || way == FULL)
    {
        nth = 0;
    }

    paths_close();
    nth = failed_call;
    for (int file = 2; file < 64; file++)
    {
        if (files[file].open)
        {
            fail("a file left open as the connection ended");
        }
    }

    if (!as_before(OTHER_STICK) || !as_before(OTHER_CARD))
    {
        fail("another stick or card was changed");
    }

    for (int place = 0; place < PLACES; place++)
    {
        if (!no_driver && !whole(place, "usb.irx", "", "driver ", 40))
        {
            fail("a driver a launcher loads is gone");
        }
    }
}

static void begin_scene(const char *what, int place, enum way how, int call)
{
    snprintf(scene, sizeof(scene), "%s %s, %s", what, places[place].path, way_names[how]);
    way = how;
    nth = call;
}

// A file sent in two chunks and committed; *committed says its commit was asked for.
static int send_file(const char *path, u32 flags, int *committed)
{
    *committed = 0;
    int status = paths_write(path, flags, 0, new_bytes, FIRST_BYTES, reason);
    between();
    if (status == 0)
    {
        status = paths_write(path, flags, FIRST_BYTES, new_bytes, FILE_BYTES - FIRST_BYTES, reason);
        between();
    }

    if (status == 0)
    {
        *committed = 1;
        status = paths_commit(path, flags, FILE_BYTES, reason);
        between();
    }

    return status;
}

// Each scene returns how many driver calls its command made, and is run again until each of them has failed.
typedef int (*scene_run)(int place, const char *name, int call);

static void each_call(scene_run run, int place, const char *name)
{
    for (int call = 0; call <= run(place, name, call); call++)
    {
    }
}

static int with_older_bak;

static int replace(int place, const char *name, int call)
{
    fresh(with_older_bak);
    begin_scene(with_older_bak ? "replace, with a .bak, in" : "replace in", place, way, call);
    int committed;
    int status = send_file(at(place, name), PATHS_FLAG_CONFIRMED, &committed);
    int made = calls;
    told(status);
    close_connection();
    int stays = whole(place, name, "", OLD, FILE_BYTES);
    int kept = whole(place, name, ".bak", OLD, FILE_BYTES);
    int new = whole(place, name, "", NEW, FILE_BYTES);
    if (!stays && !kept)
    {
        fail("the old file is whole under no name");
    }

    if (status == 0 ? !new || !kept : call == 0)
    {
        fail(status == 0 ? "done, but the new file or its .bak isn't there" : "it failed with nothing wrong");
    }

    if (status < 0 && way < CUT && !stays && !new && !(kept && whole(place, name, ".part", NEW, FILE_BYTES)))
    {
        fail("failed, with no file of the name and no way back");
    }

    if (with_older_bak && !committed && !whole(place, name, ".bak", OLDER, BAK_BYTES))
    {
        fail("the older .bak went before the commit");
    }

    return made;
}

// A commit cut in its last copy left a part of the new file under the name, 0 bytes at first, and the old one as its .bak.
// The old file, NEW's bytes here, sent again with the flag: whatever fails or is cut on the way, that .bak stays whole.
static int cut_bytes;

static int over_a_cut(int place, const char *name, int call)
{
    char path[PATH_BYTES];
    fresh(1);
    snprintf(path, sizeof(path), "T/%s", name);
    struct entry *file = entry_at(place, path);
    fill(file->bytes, "part of the other ", cut_bytes);
    file->size = cut_bytes;
    begin_scene("over a cut copy in", place, way, call);
    const u32 yes = PATHS_FLAG_CONFIRMED;
    int status = paths_write(at(place, name), yes, 0, new_bytes, FIRST_BYTES, reason);
    between();
    if (status == 0)
    {
        status = paths_write(at(place, name), yes, FIRST_BYTES, new_bytes, FILE_BYTES - FIRST_BYTES, reason);
        between();
    }

    if (status == 0)
    {
        status = paths_commit(at(place, name), yes | PATHS_FLAG_CUT, FILE_BYTES, reason);
        between();
    }

    int made = calls;
    told(status);
    close_connection();
    if (!whole(place, name, ".bak", OLDER, BAK_BYTES))
    {
        fail("the whole .bak is gone");
    }

    if (status == 0 ? !whole(place, name, "", NEW, FILE_BYTES) : call == 0)
    {
        fail(status == 0 ? "done, but the file isn't there" : "it failed with nothing wrong");
    }

    return made;
}

static int keep(int place, const char *name, int call)
{
    fresh(1);
    begin_scene("delete a launcher's file in", place, way, call);
    int status = paths_delete(at(place, name), PATHS_FLAG_CONFIRMED, reason, reply, &reply_length);
    int made = calls;
    told(status);
    between();
    close_connection();
    int kept = whole(place, name, ".bak", OLD, FILE_BYTES);
    if (!kept && (status == 0 || !whole(place, name, "", OLD, FILE_BYTES)))
    {
        fail(status == 0 ? "done, but no .bak" : "the file is whole under no name");
    }

    if (call == 0 && status != 0)
    {
        fail("it failed with nothing wrong");
    }

    return made;
}

static int rename_to(int place, const char *name, int call)
{
    fresh(1);
    begin_scene("rename a.bin in", place, way, call);
    int status = paths_rename(at(place, "a.bin"), at(place, name), PATHS_FLAG_CONFIRMED, reason);
    int made = calls;
    told(status);
    between();
    close_connection();
    int is_free = strcmp(name, "free.bin") == 0;
    if (!whole(place, "a.bin", "", OLD, FILE_BYTES) && !(is_free && whole(place, name, "", OLD, FILE_BYTES)))
    {
        fail("the file is whole under no name");
    }

    if (!is_free && !(strcmp(name, "keep.elf") == 0 ? whole(place, name, "", OLD, FILE_BYTES) : whole(place, name, "", OLDER, BAK_BYTES)))
    {
        fail("the file that had the name is gone");
    }

    if (call == 0 && status != (is_free ? 0 : -EEXIST))
    {
        fail("another answer than expected with nothing wrong");
    }

    return made;
}

// The folder in steps: a launcher's file, which is kept, a plain one and a folder in it.
static int delete_folder(int place, const char *name, int call)
{
    (void)name;
    fresh(0);
    begin_scene("delete the folder", place, way, call);
    no_driver = 1;
    int device = places[place].device;
    drop(device, find(device, "T/usb.irx"));
    add(device, "T/sub", 1, "", 0);
    add(device, "T/sub/x.txt", 0, OLD, 60);
    int status = 0;
    int done = 0;
    for (int steps = 0; status == 0 && !done && steps < 50; steps++)
    {
        reply_length = 0;
        status = paths_delete(places[place].path, PATHS_FLAG_CONFIRMED | PATHS_FLAG_STEPS | (steps > 0 ? PATHS_FLAG_GO_ON : 0),
                              reason, reply, &reply_length);
        done = reply_length == PATHS_DELETE_REPLY_BYTES && reply[16] == 1;
        between();
    }

    int made = calls;
    told(status);
    close_connection();
    int gone_now = !there(place, "a.bin") && !there(place, "sub/x.txt") && !there(place, "sub");
    int kept = whole(place, "keep.elf", ".bak", OLD, FILE_BYTES);
    if (status == 0 && way < CUT && (!done || !gone_now || !kept))
    {
        fail("done, but something is left, or the file kept isn't");
    }

    if (!kept && !whole(place, "keep.elf", "", OLD, FILE_BYTES))
    {
        fail("a launcher's file is whole under no name");
    }

    if (call == 0 && status != 0)
    {
        fail("it failed with nothing wrong");
    }

    return made;
}

static int commits_new_file;

static int new_card_file(int place, const char *name, int call)
{
    fresh(1);
    begin_scene(commits_new_file ? "a new file in" : "a new file left without its commit in", place, way, call);
    const u32 flags = PATHS_FLAG_CONFIRMED | PATHS_FLAG_NEW_CARD_FILE;
    int status = paths_write(at(place, name), flags, 0, new_bytes, FIRST_BYTES, reason);
    between();
    if (status == 0)
    {
        status = paths_write(at(place, name), flags, FIRST_BYTES, new_bytes, FILE_BYTES - FIRST_BYTES, reason);
        between();
    }

    int sent = status == 0;
    if (sent && commits_new_file)
    {
        status = paths_commit(at(place, name), flags, FILE_BYTES, reason);
        between();
    }

    int made = calls;
    told(status);
    int left_alone = card_left_alone(place);
    close_connection();
    if (sent && commits_new_file && status == 0 && way != SWAPPED && !whole(place, name, "", NEW, FILE_BYTES))
    {
        fail("done, but it isn't there whole");
    }

    if (!commits_new_file && way < CUT && !left_alone && there(place, name))
    {
        fail("it is still there after the connection's end");
    }

    return made;
}

// PATH_BROWSE never gives a folder whose listing failed as a shorter one.
static int browse(int place, const char *name, int call)
{
    (void)name;
    fresh(1);
    begin_scene("browse", place, way, call);
    int status = browse_list(places[place].path, 0, reply, &reply_length);
    int made = calls;
    close_connection();
    u32 total = reply[0] | (u32)reply[1] << 8;
    if (status == 0 ? total != 5 : call == 0)
    {
        fail(status == 0 ? "a listing cut short" : "it failed with nothing wrong");
    }

    expect_as_before("browsed");
    return made;
}

// FILE_WRITE of OPL's files.
static int write_opl_file(int place, const char *name, int call)
{
    fresh(0);
    begin_scene("FILE_WRITE in", place, way, call);
    int status = files_write(FILES_FOLDER_CFG, name, 0, new_bytes, FIRST_BYTES);
    if (status == 0)
    {
        status = files_write(FILES_FOLDER_CFG, name, FIRST_BYTES, new_bytes, FILE_BYTES - FIRST_BYTES);
    }

    int made = calls;
    told(status);
    close_connection();
    if (status == 0 && (find(DISK, "CFG/one.cfg.part") < 0 || entry_at(DISK, "CFG/one.cfg.part")->size != FILE_BYTES))
    {
        fail("done, but it isn't there whole");
    }

    if (call == 0 && status != 0)
    {
        fail("it failed with nothing wrong");
    }

    return made;
}

// ELF_SAVE over T/loadout-bay.elf: which of it (1) and its .bak (2) are there before.
#define BAY "loadout-bay.elf"
static const char *const bays[] = {"hdd0:+OPL:pfs0:T/" BAY, "mass0:/T/" BAY};
static int bay_there;

static void put_bay(int place)
{
    fresh(0);
    if (bay_there & 1)
    {
        add(places[place].device, "T/" BAY, 0, OLD, FILE_BYTES);
    }

    if (bay_there & 2)
    {
        add(places[place].device, "T/" BAY ".bak", 0, OLDER, BAK_BYTES);
    }

    memcpy(fresh_held, held, sizeof(held));
}

static int save_from(const char *start)
{
    char started[PATH_BYTES];
    snprintf(started, sizeof(started), "%s", start);
    char *arguments[] = {started};
    upgrade_init(1, arguments);
    expect("the new ELF's room", upgrade_begin(FILE_BYTES), 0);
    expect("the new ELF", upgrade_data(0, new_bytes, FILE_BYTES), 0);
    return upgrade_save();
}

static int save_now(int place)
{
    return save_from(bays[place]);
}

static int save(int place, const char *name, int call)
{
    put_bay(place);
    begin_scene("ELF_SAVE over", place, way, call);
    int status = save_now(place);
    int made = calls;
    told(status);
    close_connection();
    int is_new = whole(place, name, "", NEW, FILE_BYTES);
    int kept = whole(place, name, ".bak", OLD, FILE_BYTES);
    int older = whole(place, name, ".bak", OLDER, BAK_BYTES);
    if (status == 0 && (!is_new || ((bay_there & 1) && !kept) || (bay_there == 2 && !older)))
    {
        fail("saved, but the new one or the one before it isn't there");
    }

    if (bay_there != 0 && !is_new && !kept && !older && !whole(place, name, "", OLD, FILE_BYTES))
    {
        fail("no Loadout Bay is left whole");
    }

    // An update a full device has no room for, also without the .bak, leaves the .bak.
    if (status == -ENOSPC && (bay_there & 2) && !older)
    {
        fail("no room, and the .bak is gone");
    }

    // A look at the stick that fails counts as another stick.
    if (status != 0 && status != -EIO && status != -ENODEV && status != -ENOSPC && (status != -ESTALE || place != STICK))
    {
        printf("FAIL %s, call %d: told as %d\n", scene, call, status);
        failures++;
    }

    if (call == 0 && status != 0)
    {
        fail("it failed with nothing wrong");
    }

    return made;
}

static void test_each_call(void)
{
    for (int how = 0; how < WAYS; how++)
    {
        way = (enum way)how;
        for (int place = 0; place < PLACES; place++)
        {
            for (with_older_bak = 0; with_older_bak < 2; with_older_bak++)
            {
                each_call(replace, place, "a.bin");
                each_call(replace, place, "keep.elf");
            }

            each_call(keep, place, "keep.elf");
            each_call(rename_to, place, "free.bin");
            each_call(rename_to, place, "keep.elf");
            each_call(rename_to, place, "a.bin.bak");
            each_call(delete_folder, place, NULL);
            each_call(browse, place, NULL);
        }

        for (commits_new_file = 0; commits_new_file < 2; commits_new_file++)
        {
            each_call(new_card_file, CARD, "n.bin");
        }

        for (cut_bytes = 0; cut_bytes < FILE_BYTES; cut_bytes += 200)
        {
            each_call(over_a_cut, CARD, "a.bin");
            each_call(over_a_cut, CARD, "keep.elf");
        }

        each_call(write_opl_file, DISK, "one.cfg");
        for (bay_there = 0; bay_there < 4; bay_there++)
        {
            each_call(save, DISK, BAY);
            each_call(save, STICK, BAY);
        }
    }
}

// --- One at a time ---

static void nothing_fails(int with_bak)
{
    fresh(with_bak);
    way = FAILS;
    nth = 0;
}

static int delete_at(const char *path, u32 flags)
{
    return paths_delete(path, flags, reason, reply, &reply_length);
}

static void test_guarded(void)
{
    const u32 yes = PATHS_FLAG_CONFIRMED;
    for (int place = 0; place < PLACES; place++)
    {
        nothing_fails(1);
        strcpy(scene, places[place].path);
        const char *driver = at(place, "usb.irx");
        expect("a rename onto a driver's name", paths_rename(at(place, "a.bin"), driver, yes, reason), -EACCES);
        expect("a driver renamed", paths_rename(driver, at(place, "free.irx"), yes, reason), -EACCES);
        expect("a driver deleted", delete_at(driver, yes), -EACCES);
        expect("a driver written", paths_write(driver, yes, 0, new_bytes, 10, reason), -EACCES);
        expect("a driver committed", paths_commit(driver, yes, 0, reason), -EACCES);
        expect("a folder over a driver", paths_mkdir(driver, yes, reason), -EACCES);
        driver = at(place, "keep.elf");
        expect("a launcher's file deleted without a yes", delete_at(driver, 0), -ECANCELED);
        expect("a rename onto it without a yes", paths_rename(at(place, "a.bin"), driver, 0, reason), -ECANCELED);
        expect("it written without a yes", paths_write(driver, 0, 0, new_bytes, 10, reason), -ECANCELED);
        expect("a rename to another folder",
               paths_rename(at(place, "a.bin"), place == 0 ? "hdd0:+OPL/a.bin" : place == 1 ? "mass0:/a.bin" : "mc0:/a.bin", yes, reason),
               -EXDEV);
        close_connection();
        expect_as_before("refused");
    }
}

// Another stick or card put in between two commands of a connection gets none of its changes.
static void test_swapped(void)
{
    const u32 yes = PATHS_FLAG_CONFIRMED;
    for (int place = STICK; place <= CARD; place++)
    {
        for (int command = 0; command < 6; command++)
        {
            nothing_fails(1);
            const char *path = at(place, "a.bin");
            strcpy(scene, places[place].path);
            expect("a read", paths_read(path, 0, 100, reply), 100);
            if (command == 5)
            {
                expect("a chunk", paths_write(path, yes, 0, new_bytes, FIRST_BYTES, reason), 0);
            }

            stick_in = OTHER_STICK;
            put_in(0, OTHER_CARD);
            int status = command == 0   ? delete_at(path, yes)
                         : command == 1 ? paths_rename(path, at(place, "free.bin"), yes, reason)
                         : command == 2 ? paths_write(path, yes, 0, new_bytes, 10, reason)
                         : command == 3 ? paths_commit(path, yes, 0, reason)
                         : command == 4 ? paths_mkdir(at(place, "sub"), yes, reason)
                                        : paths_write(path, yes, FIRST_BYTES, new_bytes, 10, reason);
            expect("a change on another stick or card", status, -ESTALE);
            close_connection();
        }
    }
}

// A transfer left without its commit, one cancelled, one whose next chunk failed and one of another size leave no .part once
// the connection ends, also where the .part's own delete failed, as with the device out for a moment (CUT, then in again);
// nor does a transfer whose first chunk failed.
static int left_how;

static int part_left_over(int place, const char *name, int call)
{
    static const char *const names[] = {"left without a commit:", "cancelled:", "a chunk that failed:", "a commit of another size:",
                                        "a first chunk that failed:"};
    const u32 yes = PATHS_FLAG_CONFIRMED;
    char path[PATH_BYTES];
    char part[PATH_BYTES + 5];
    snprintf(path, sizeof(path), "%s", at(place, name));
    snprintf(part, sizeof(part), "%s.part", path);
    enum way how = way;
    nothing_fails(1);
    begin_scene(names[left_how], place, how, 0);
    if (left_how == 4)
    {
        expect("a read", paths_read(path, 0, 10, reply), 10);
    }
    else
    {
        expect("a chunk", paths_write(path, yes, 0, new_bytes, FIRST_BYTES, reason), 0);
    }

    calls = 0;
    nth = call;
    if (left_how == 1)
    {
        paths_end_transfer();
        delete_at(part, 0);
    }
    else if (left_how == 2)
    {
        paths_write(path, yes, FIRST_BYTES, new_bytes, 100, reason);
    }
    else if (left_how == 3)
    {
        paths_commit(path, yes, FIRST_BYTES + 1, reason);
    }
    else if (left_how == 4)
    {
        paths_write(path, yes, 0, new_bytes, FIRST_BYTES, reason);
    }

    int made = calls;
    int left_alone = card_left_alone(place);
    nth = 0;
    close_connection();
    nth = call;
    snprintf(part, sizeof(part), "%s.part", name);
    if (left_how == 4 && left_alone ? 0 : there(place, part) != left_alone)
    {
        fail(left_alone ? "its .part went from a card that may be another" : "its .part is left");
    }

    if (!left_alone && !as_before(places[place].device))
    {
        fail("something changed");
    }

    return made;
}

static void test_parts_left(void)
{
    static const enum way ways[] = {FAILS, CUT};
    for (int place = 0; place < PLACES; place++)
    {
        for (left_how = 0; left_how < 5; left_how++)
        {
            for (int i = 0; i < 2; i++)
            {
                way = ways[i];
                each_call(part_left_over, place, "a.bin");
            }
        }
    }
}

// What is marked read-only on the stick: FatFs deletes none of it, so nothing in a folder that holds one is deleted, and its
// name is told. A rename goes, and so does a delete that only renames.
static void test_marked(void)
{
    static const char itself[] = "It's marked read-only on the USB stick, so the PS2 can't delete it. Take the mark off on a PC, then try again.";
    const u32 yes = PATHS_FLAG_CONFIRMED;
    strcpy(scene, "read-only");
    nothing_fails(1);
    entry_at(STICK, "T/a.bin")->marked = 1;
    expect("a file", delete_at("mass0:/T/a.bin", yes), -EACCES);
    expect_text("a file's reason", reason, itself);
    expect("its count", paths_tree("mass0:/T/a.bin", 0, reply, &reply_length), 0);
    expect("its count's class", reply[36], GUARD_NEVER);
    expect_text("its count's reason", (const char *)reply + 40, itself);
    close_connection();
    expect_as_before("a read-only file");

    // The folder as a launcher's settings name nothing in it.
    nothing_fails(0);
    no_driver = 1;
    drop(STICK, find(STICK, "T/usb.irx"));
    entry_at(STICK, "T/a.bin")->marked = 1;
    memcpy(fresh_held, held, sizeof(held));
    static const char inside[] = "a.bin in it is marked read-only. Take the mark off on a PC, then try again.";
    expect("a folder that holds one", delete_at("mass0:/T", yes), -EACCES);
    expect_text("the folder's reason", reason, inside);
    expect("the folder's count", paths_tree("mass0:/T", 0, reply, &reply_length), 0);
    expect("the folder's class", reply[36], GUARD_NEVER);
    expect_text("the folder's count's reason", (const char *)reply + 40, inside);
    expect("a rename", paths_rename("mass0:/T/a.bin", "mass0:/T/free.bin", yes, reason), 0);
    expect("and back", paths_rename("mass0:/T/free.bin", "mass0:/T/a.bin", yes, reason), 0);
    close_connection();
    expect_as_before("a folder that holds a read-only file");

    // Windows marks a folder with an icon of its own.
    nothing_fails(0);
    add(STICK, "T/icons", 1, "", 0);
    entry_at(STICK, "T/icons")->marked = 1;
    memcpy(fresh_held, held, sizeof(held));
    expect("an empty folder", delete_at("mass0:/T/icons", yes), -EACCES);
    expect_text("the empty folder's reason", reason, itself);
    close_connection();
    expect_as_before("a read-only folder");

    // A launcher's file is only renamed, but over an older .bak, which must go.
    nothing_fails(0);
    entry_at(STICK, "T/keep.elf")->marked = 1;
    expect("a launcher's file, kept", delete_at("mass0:/T/keep.elf", yes), 0);
    expect("its .bak", whole(STICK, "keep.elf", ".bak", OLD, FILE_BYTES), 1);
    close_connection();
    static const char bak[] = "Its older .bak file is marked read-only. Take the mark off on a PC, then try again.";
    int committed;
    for (int command = 0; command < 2; command++)
    {
        nothing_fails(1);
        entry_at(STICK, "T/keep.elf.bak")->marked = 1;
        expect("a .bak that must go", command == 0 ? delete_at("mass0:/T/keep.elf", yes) : send_file("mass0:/T/keep.elf", yes, &committed), -EACCES);
        expect_text("the .bak's reason", reason, bak);
        close_connection();
        expect_as_before("a read-only .bak");
    }

    // An older .part goes before a new one.
    static const char part[] = "Its older .part file is marked read-only. Take the mark off on a PC, then try again.";
    for (int command = 0; command < 2; command++)
    {
        nothing_fails(0);
        add(STICK, "T/a.bin.part", 0, OLDER, BAK_BYTES);
        entry_at(STICK, "T/a.bin.part")->marked = 1;
        memcpy(fresh_held, held, sizeof(held));
        expect("a .part that must go", command == 0 ? paths_write("mass0:/T/a.bin", yes, 0, new_bytes, 10, reason)
                                                    : paths_commit("mass0:/T/a.bin", yes, 0, reason), -EACCES);
        expect_text("the .part's reason", reason, part);
        close_connection();
        expect_as_before("a read-only .part");
    }

    // Another's .part that can't be deleted isn't this connection's, whatever transfer it began before: its end leaves it.
    nothing_fails(0);
    add(STICK, "T/a.bin.part", 0, OLDER, BAK_BYTES);
    entry_at(STICK, "T/a.bin.part")->marked = 1;
    memcpy(fresh_held, held, sizeof(held));
    expect("a new file's chunk", paths_write("mass0:/T/n.bin", yes, 0, new_bytes, 10, reason), 0);
    expect("a file whose .part stays", paths_write("mass0:/T/a.bin", yes, 0, new_bytes, 10, reason), -EACCES);
    entry_at(STICK, "T/a.bin.part")->marked = 0;
    close_connection();
    expect_as_before("another's .part");

    // The look for the mark fails: nothing tells that the .part has it.
    int looks = 0;
    for (int call = 1; call <= calls || call == 1; call++)
    {
        nothing_fails(0);
        add(STICK, "T/a.bin.part", 0, OLDER, BAK_BYTES);
        entry_at(STICK, "T/a.bin.part")->marked = 1;
        nth = call;
        int status = paths_write("mass0:/T/a.bin", yes, 0, new_bytes, 10, reason);
        int made = calls;
        if (denied_at > 0 && call == denied_at + 1)
        {
            looks++;
            expect("a look for the mark that fails", status, -EIO);
            expect_text("its reason", reason, "");
        }

        close_connection();
        calls = made < call ? 0 : call + 1;
    }

    expect("the looks that failed", looks, 1);
}

// A card pulled out in a write or a commit, another in its place by the next look at the slot: nothing on that one is changed.
static int swapped_by_the_look(int place, const char *name, int call)
{
    nothing_fails(1);
    begin_scene("another card by the next look,", place, PULLED, 0);
    expect("a read", paths_read(at(place, name), 0, 10, reply), 10);
    calls = 0;
    nth = call;
    swaps_by_look = 1;
    int committed;
    int status = send_file(at(place, name), PATHS_FLAG_CONFIRMED, &committed);
    int made = calls;
    told(status);
    close_connection();
    return made;
}

// A copy to a memory card that holds the .part of an earlier copy: that one goes first, so its room is the new copy's. A
// card has no rename, so a file needs its size twice there, and a KB for its name, while it is committed.
static void test_room_of_an_older_part(void)
{
    strcpy(scene, "a memory card");
    for (int with_part = 0; with_part < 2; with_part++)
    {
        for (int short_of = 0; short_of < 2; short_of++)
        {
            nothing_fails(0);
            card_kb = card_used(CARD) + 3 - short_of;
            if (with_part)
            {
                // In an earlier connection.
                expect("an earlier copy", paths_write("mc0:/T/n.bin", PATHS_FLAG_CONFIRMED, 0, new_bytes, FIRST_BYTES, reason), 0);
                entry_at(CARD, "T/n.bin.part")->size = MOST_BYTES;
                static struct contents left;
                left = held[CARD];
                close_connection();
                held[CARD] = left;
            }

            int committed;
            int status = send_file("mc0:/T/n.bin", PATHS_FLAG_CONFIRMED, &committed);
            expect("sent whole", committed, 1);
            expect(with_part ? "a copy after an earlier one's .part" : "a copy", status, short_of ? -ENOSPC : 0);
            expect("the file", whole(CARD, "n.bin", "", NEW, FILE_BYTES), !short_of);
            expect("its .part", there(CARD, "n.bin.part"), 0);
            close_connection();
        }
    }
}

// Only on a memory card can a name hold a copy cut short, and only a commit is told of one.
static void test_cut_flag(void)
{
    const u32 cut = PATHS_FLAG_CONFIRMED | PATHS_FLAG_CUT;
    for (int place = 0; place < CARD; place++)
    {
        nothing_fails(1);
        strcpy(scene, places[place].path);
        expect("a write", paths_write(at(place, "a.bin"), PATHS_FLAG_CONFIRMED, 0, new_bytes, FIRST_BYTES, reason), 0);
        expect("a commit over a cut copy", paths_commit(at(place, "a.bin"), cut, FIRST_BYTES, reason), -EINVAL);
        close_connection();
        expect_as_before(places[place].path);
    }

    nothing_fails(1);
    strcpy(scene, places[CARD].path);
    expect("a new file over a cut copy", paths_commit("mc0:/T/a.bin", cut | PATHS_FLAG_NEW_CARD_FILE, 0, reason), -EINVAL);
    close_connection();
    expect_as_before(places[CARD].path);
}

// The stick has no room for one more name.
static void test_no_new_entry(void)
{
    strcpy(scene, "a full stick");
    nothing_fails(0);
    folders_full = 1;
    expect("a new file", paths_write("mass0:/T/n.bin", 0, 0, new_bytes, 10, reason), -ENOSPC);
    expect("a new folder", paths_mkdir("mass0:/T/new", 0, reason), -ENOSPC);
    expect("a new file of 0 bytes", paths_commit("mass0:/T/n.bin", 0, 0, reason), -ENOSPC);
    expect("a longer name", paths_rename("mass0:/T/a.bin", "mass0:/T/a-longer-name.bin", 0, reason), -ENOSPC);
    close_connection();
    expect_as_before("a full stick");
}

// A folder that has a .part's or a .bak's name is never taken for the file.
static void test_folders_in_the_way(void)
{
    for (int place = 0; place < PLACES; place++)
    {
        nothing_fails(0);
        strcpy(scene, places[place].path);
        add(places[place].device, "T/a.bin.part", 1, "", 0);
        add(places[place].device, "T/keep.elf.bak", 1, "", 0);
        memcpy(fresh_held, held, sizeof(held));
        expect("a chunk", paths_write(at(place, "a.bin"), PATHS_FLAG_CONFIRMED, 0, new_bytes, 10, reason), -EISDIR);
        expect("a file kept as .bak", delete_at(at(place, "keep.elf"), PATHS_FLAG_CONFIRMED), -EISDIR);
        close_connection();
        expect_as_before("a folder in the way");
    }
}

// ELF_SAVE where the stick keeps the .bak for its read-only mark, or its folder takes no more names: nothing changes.
static void test_save_refused(void)
{
    strcpy(scene, "ELF_SAVE");
    way = FAILS;
    nth = 0;
    bay_there = 3;
    put_bay(STICK);
    entry_at(STICK, "T/" BAY ".bak")->marked = 1;
    expect("its .bak marked read-only", save_now(STICK), -EACCES);
    close_connection();
    expect_as_before("its .bak marked read-only");

    bay_there = 1;
    put_bay(STICK);
    folders_full = 1;
    expect("a folder without room for a name", save_now(STICK), -ENOSPC);
    close_connection();
    expect_as_before("a folder without room for a name");

    // Its older .part can't go: nothing is written.
    bay_there = 3;
    put_bay(STICK);
    add(STICK, "T/" BAY ".part", 1, "", 0);
    add(STICK, "T/" BAY ".part/x", 0, OLD, 10);
    memcpy(fresh_held, held, sizeof(held));
    expect("a .part that can't be deleted", save_now(STICK), -EIO);
    close_connection();
    expect_as_before("a .part that can't be deleted");
}

// ELF_SAVE on a full stick or partition, of an ELF of 3 units over one whose .bak takes 2: the .bak goes only where that
// makes the room, and stays where the free room can't be read.
static int save_when_full(int place, const char *name, int call)
{
    bay_there = 3;
    put_bay(place);
    begin_scene("ELF_SAVE, full, over", place, FAILS, call);
    is_full = 1;
    full_units = 1;
    bak_gives_room = 1;
    int status = save_now(place);
    int made = calls;
    close_connection();
    int older = whole(place, name, ".bak", OLDER, BAK_BYTES);
    if (call == 0 && status != 0)
    {
        fail("no room, though the .bak's makes it");
    }

    if (status == 0 ? !whole(place, name, "", NEW, FILE_BYTES) || !whole(place, name, ".bak", OLD, FILE_BYTES)
                    : !whole(place, name, "", OLD, FILE_BYTES) && !whole(place, name, ".bak", OLD, FILE_BYTES))
    {
        fail(status == 0 ? "saved, but the new one or the one before it isn't there" : "the old one is whole under no name");
    }

    if (look_failed && (status == 0 || status == -ENOSPC || !older))
    {
        fail(status == -ENOSPC ? "told as no room with the free room not known" : "the .bak went with the free room not known");
    }

    return made;
}

static void test_save_when_full(void)
{
    for (int place = DISK; place <= STICK; place++)
    {
        way = FAILS;
        each_call(save_when_full, place, BAY);
        bay_there = 3;
        put_bay(place);
        begin_scene("ELF_SAVE, full, over", place, FAILS, 0);
        is_full = 1;
        bak_gives_room = 1;
        expect("no room, also without the .bak", save_now(place), -ENOSPC);
        close_connection();
        expect_as_before("no room, also without the .bak");
    }
}

// __common while a cut change of OPL's partition waits for its settle: what would take room there answers -EBUSY and changes
// nothing, ELF_SAVE of a Loadout Bay started from there too; reading and a delete that keeps no .bak go on, and so does
// +OPL. After the settle everything goes on, within the same connection.
static void test_unsettled(void)
{
    const u32 yes = PATHS_FLAG_CONFIRMED;
    static const char file[] = "hdd0:__common/T/a.bin";
    static const char started[] = "hdd0:__common:pfs:/T/" BAY;
    int committed;
    strcpy(scene, "__common before the settle");
    way = FAILS;
    nth = 0;
    bay_there = 3;
    for (int read_first = 0; read_first < 2; read_first++)
    {
        put_bay(0);
        add(DISK, "T/sub", 1, "", 0);
        add(DISK, "T/sub/x.txt", 0, OLD, 60);
        memcpy(fresh_held, held, sizeof(held));
        disk_partition = "hdd0:__common";
        unsettled = 1;
        if (read_first)
        {
            expect("a file read", paths_read(file, 0, FILE_BYTES, reply), FILE_BYTES);
        }

        expect("a file written", paths_write(file, yes, 0, new_bytes, 10, reason), -EBUSY);
        expect("a file of 0 bytes", paths_commit("hdd0:__common/T/n.bin", yes, 0, reason), -EBUSY);
        expect("a folder made", paths_mkdir("hdd0:__common/T/new", yes, reason), -EBUSY);
        expect("a rename", paths_rename(file, "hdd0:__common/T/free.bin", yes, reason), -EBUSY);
        expect("a folder's delete", delete_at("hdd0:__common/T/sub", yes), -EBUSY);
        expect("a delete that keeps a .bak", delete_at("hdd0:__common/T/keep.elf", yes), -EBUSY);
        expect("a file read between them", paths_read(file, 0, FILE_BYTES, reply), FILE_BYTES);
        expect("ELF_SAVE", save_from(started), -EBUSY);
        expect("a file's count", paths_tree(file, 0, reply, &reply_length), 0);
        close_connection();
        expect_as_before("__common before the settle");
    }

    expect("a delete", delete_at(file, yes), 0);
    expect("the file", there(0, "a.bin"), 0);
    expect("a file written after a delete", paths_write(file, yes, 0, new_bytes, 10, reason), -EBUSY);
    disk_partition = "hdd0:+OPL";
    expect("a file in +OPL", send_file("hdd0:+OPL/T/keep.elf", yes, &committed), 0);
    expect("its .bak", whole(0, "keep.elf", ".bak", OLD, FILE_BYTES), 1);

    disk_partition = "hdd0:__common";
    unsettled = 0;
    expect("a file written after the settle", send_file(file, yes, &committed), 0);
    expect("ELF_SAVE after the settle", save_from(started), 0);
    expect("the new Loadout Bay", whole(0, BAY, "", NEW, FILE_BYTES), 1);
    expect("the one before it", whole(0, BAY, ".bak", OLD, FILE_BYTES), 1);
    expect("a folder deleted after the settle", delete_at("hdd0:__common/T/sub", yes), 0);
    expect("the folder", there(0, "sub"), 0);
    expect("a launcher's folder", delete_at("hdd0:__common/T", yes), 0);
    expect("a file in it", there(0, "a.bin"), 0);
    expect("a launcher's file in it", whole(0, "keep.elf", ".bak", NEW, FILE_BYTES), 1);
    no_driver = 1; // it went with its folder
    close_connection();
}

// ELF_SAVE of a Loadout Bay whose partition OPL left and Loadout removed since, where its restart from the new one couldn't be
// made: the disk has no such partition, and nothing else is written.
static void test_partition_gone(void)
{
    strcpy(scene, "ELF_SAVE, its partition gone");
    way = FAILS;
    nth = 0;
    bay_there = 3;
    put_bay(0);
    disk_partition = "hdd0:+OPL2";
    expect("its partition gone", save_now(0), -ENOENT);
    close_connection();
    expect_as_before("its partition gone");
}

// ELF_RUN of a start path as long as the loader's room holds with the run tag, and of one a letter longer.
static void test_start_path(void)
{
    for (int longer = 0; longer < 2; longer++)
    {
        char started[300];
        int most = 256 - 1 - (int)sizeof("--run-tag=0123456789abcdef") + longer;
        snprintf(started, sizeof(started), "mass0:/%0*d/" BAY, most - (int)strlen("mass0://" BAY), 0);
        char *arguments[] = {started};
        upgrade_init(1, arguments);
        upgrade_begin(FILE_BYTES);
        upgrade_data(0, new_bytes, FILE_BYTES);
        expect("the start path's length", (int)strlen(upgrade_launch_path()), most);
        expect(longer ? "a start path too long to pass on" : "the longest start path",
               upgrade_prepare_run((const u8 *)"0123456789abcdef"), longer ? -ENAMETOOLONG : 0);
        expect("an ELF to start", upgrade_run_pending(), !longer);
    }
}

int main(void)
{
    fill(new_bytes, NEW, FILE_BYTES);
    test_guarded();
    test_swapped();
    test_parts_left();
    test_marked();
    each_call(swapped_by_the_look, CARD, "a.bin");
    way = FULL;
    full_look = 1;
    each_call(replace, CARD, "a.bin");
    full_look = 0;
    test_room_of_an_older_part();
    test_cut_flag();
    test_no_new_entry();
    test_folders_in_the_way();
    test_save_refused();
    test_save_when_full();
    test_unsettled();
    test_partition_gone();
    test_start_path();
    test_each_call();
    printf("console: %d failure(s)\n", failures);
    return failures != 0;
}
