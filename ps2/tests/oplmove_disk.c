// The job of oplmove.c on the real drivers: Loadout's hard disk driver (third_party/ps2sdk-apa) and ps2sdk's PFS, built for
// this computer over a disk in memory, with the power cut, or a write refused, at every place. No image is written.
// `make test` doesn't run it, as it needs ps2sdk's sources; how to build it: third_party/ps2sdk-apa/README.md.
//
// A start of the PS2 is a process of its own, as the drivers begin once: it works on its own copy of the disk and notes every
// write and every flush. The process that began it then puts as much of that on the disk as the cut lets through, in the
// order of the writes, with the last one torn, or with some since the last flush held back. (NO_FLUSH=1: as if the disk took no
// flush, to see that what is held back shows.)
//
// After each cut, in new starts: what OPL finds, as OPL looks itself, and every file of it; what oplmove_look and the judge say;
// the partition list and every PFS partition read raw, by this file's own rules and not the driver's; a save made by a game;
// the settle; all of that again; and a move from there to its end.

#include "config.h"
#include "guard.h"
#include "oplmove.h"
#include "parts.h"

#include <errno.h>
#include <fcntl.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/mman.h>
#include <sys/wait.h>
#include <unistd.h>

#include <hdd-ioctl.h>
#include <io_common.h>
#include <iomanX.h>
#include <iox_stat.h>

int apa_start(int argc, char **argv);
int pfs_start(int argc, char **argv);

#define SECTOR 512
#define COUNT(array) ((int)(sizeof(array) / sizeof((array)[0])))
#define MIB_SECTORS 2048u

static void *shared(size_t bytes)
{
    void *at = mmap(NULL, bytes, PROT_READ | PROT_WRITE, MAP_SHARED | MAP_ANONYMOUS | MAP_NORESERVE, -1, 0);
    if (at == MAP_FAILED)
    {
        perror("mmap");
        exit(1);
    }

    return at;
}

// --- The disk ---

#define CHANGES 200000
#define CHANGE_BYTES ((size_t)1 << 30)

struct change
{
    u32 lba;
    u32 sectors; // 0 for a flush
    size_t at;   // its bytes
};

// What a start did to the disk.
struct changes
{
    int count;
    int writes;
    size_t bytes;
    struct change list[CHANGES];
    u8 data[];
};

// What a start says, for the process that began it.
struct said
{
    int began, state, why, status, removed, steps;
    int switched_at; // the changes noted as conf_hdd.cfg's rename came back
    int look, now;
    char uses[40];   // by oplmove_look
    char opl[40];    // by OPL's own look
    char wrong[400]; // the first thing that isn't as it must be
    int listed[4];   // +OPL to +OPL4
    int games;
    int lost; // the partition that must be whole isn't
    u32 setting_lba, setting_inode;
    u32 refused, refused_sectors;
};

static struct said *said;
static u8 *disk; // this process's own copy
static u32 disk_sectors;
static struct changes *noted; // the last start's

// The faults of a start.
static int refuse_write;       // the write that is refused, by its number from 1; 0 for none
static int refuse_from_switch; // counted from the rename of conf_hdd.cfg
static int refuse_for_good;    // and every later one of its sectors
static u32 refused_lba, refused_sectors;
static u32 unreadable_lba, unreadable_sectors;

typedef struct _ata_devinfo
{
    u32 exists;
    u32 has_packet;
    u32 total_sectors;
    u32 security_status;
} ata_devinfo_t;

ata_devinfo_t *ata_get_devinfo(int device)
{
    static ata_devinfo_t info;
    info.exists = device == 0;
    info.total_sectors = device == 0 ? disk_sectors : 0;
    return &info;
}

static int overlaps(u32 lba, u32 sectors, u32 other, u32 others)
{
    return sectors > 0 && others > 0 && lba < other + others && other < lba + sectors;
}

int ata_device_sector_io(int device, void *buffer, u32 lba, u32 sectors, int writing)
{
    if (device != 0 || (u64)lba + sectors > disk_sectors)
    {
        return -1;
    }

    u8 *at = disk + (size_t)lba * SECTOR;
    size_t bytes = (size_t)sectors * SECTOR;
    if (!writing)
    {
        if (overlaps(lba, sectors, unreadable_lba, unreadable_sectors))
        {
            return -1;
        }

        memcpy(buffer, at, bytes);
        return 0;
    }

    if (noted->count == CHANGES || noted->bytes + bytes > CHANGE_BYTES)
    {
        fprintf(stderr, "no room for the disk's writes\n");
        _exit(9);
    }

    if (refuse_write > 0 && !refuse_from_switch && --refuse_write == 0)
    {
        said->refused = refused_lba = lba;
        said->refused_sectors = refused_sectors = sectors;
        return -1;
    }

    if (refuse_for_good && overlaps(lba, sectors, refused_lba, refused_sectors))
    {
        return -1;
    }

    memcpy(at, buffer, bytes);
    noted->list[noted->count++] = (struct change){lba, sectors, noted->bytes};
    noted->writes++;
    memcpy(noted->data + noted->bytes, buffer, bytes);
    noted->bytes += bytes;
    return 0;
}

int ata_device_flush_cache(int device)
{
    (void)device;
    if (getenv("NO_FLUSH") == NULL && noted->count > 0 && noted->list[noted->count - 1].sectors != 0 && noted->count < CHANGES)
    {
        noted->list[noted->count++] = (struct change){0, 0, noted->bytes};
    }

    return 0;
}

static void apply(const struct changes *from, int index)
{
    const struct change *change = &from->list[index];
    memcpy(disk + (size_t)change->lba * SECTOR, from->data + change->at, (size_t)change->sectors * SECTOR);
}

// --- A start ---

static int failed_all; // what was wrong so far, in all trials
static int loud;

static void wrong(const char *format, ...)
{
    if (said->wrong[0] == '\0')
    {
        va_list values;
        va_start(values, format);
        vsnprintf(said->wrong, sizeof(said->wrong), format, values);
        va_end(values);
    }
}

// Runs one start of the PS2 with what run does; its writes are noted, and not yet on this process's disk.
static void start(void (*run)(const void *), const void *argument)
{
    noted->count = noted->writes = 0;
    noted->bytes = 0;
    memset(said, 0, sizeof(*said));
    fflush(NULL);
    pid_t child = fork();
    if (child == 0)
    {
        alarm(300);
        if (!loud)
        {
            dup2(open("/dev/null", O_WRONLY), 1);
        }

        // As main.c loads them.
        char *apa[] = {"loadout-hdd", "-o", "4", NULL};
        char *pfs[] = {"ps2fs", "-m", "2", "-o", "4", "-n", "20", NULL};
        if (apa_start(3, apa) < 0 || pfs_start(7, pfs) < 0)
        {
            wrong("the drivers don't start");
            _exit(0);
        }

        run(argument);
        fflush(NULL);
        _exit(0);
    }

    int status = 0;
    waitpid(child, &status, 0);
    if (status != 0)
    {
        wrong("the start crashed or hung: status %x", status);
    }
}

// Puts the first count changes on the disk.
static void keep_some(int count)
{
    for (int i = 0; i < count; i++)
    {
        apply(noted, i);
    }
}

static void keep(void)
{
    keep_some(noted->count);
}

// --- The disk as the job asks it: iomanX's calls, as fileXio makes them on the PS2 ---

static int folder_open = -1;
static int mounted[2];

static const char *path_at(int at, const char *path)
{
    static char full[OPLMOVE_PATH_BYTES + 16];
    snprintf(full, sizeof(full), "pfs%d:/%s", at, path);
    return full;
}

static const char *mount_at(int at)
{
    return at == 0 ? "pfs0:" : "pfs1:";
}

static const char *hdd_path(const char *name)
{
    static char path[64];
    snprintf(path, sizeof(path), "hdd0:%s", name);
    return path;
}

static int io_mount(void *context, int at, const char *partition, int writable)
{
    (void)context;
    int status = iomanX_mount(mount_at(at), hdd_path(partition), writable ? FIO_MT_RDWR : FIO_MT_RDONLY, NULL, 0);
    mounted[at] = mounted[at] || status >= 0;
    return status;
}

static int io_unmount(void *context, int at)
{
    (void)context;
    int status = iomanX_umount(mount_at(at));
    mounted[at] = status < 0 && mounted[at];
    return status;
}

static int io_first(void *context, int at, const char *folder)
{
    (void)context;
    folder_open = iomanX_dopen(path_at(at, folder));
    return folder_open;
}

static int io_next(void *context, char *name, size_t size, int *kind, u64 *bytes, u8 time[8])
{
    (void)context;
    iox_dirent_t entry;
    memset(&entry, 0, sizeof(entry));
    int status = iomanX_dread(folder_open, &entry);
    if (status <= 0)
    {
        return status;
    }

    if (strlen(entry.name) >= size)
    {
        return -ENAMETOOLONG;
    }

    strcpy(name, entry.name);
    *kind = FIO_S_ISDIR(entry.stat.mode) ? OPLMOVE_FOLDER : FIO_S_ISREG(entry.stat.mode) ? OPLMOVE_FILE : OPLMOVE_OTHER;
    *bytes = ((u64)entry.stat.hisize << 32) | entry.stat.size;
    memcpy(time, entry.stat.mtime, 8);
    return 1;
}

static int io_shut(void *context)
{
    (void)context;
    int status = iomanX_close(folder_open);
    folder_open = -1;
    return status;
}

static int io_make_folder(void *context, int at, const char *path)
{
    (void)context;
    return iomanX_mkdir(path_at(at, path), 0777);
}

static int io_open(void *context, int at, const char *path, int writing)
{
    (void)context;
    return iomanX_open(path_at(at, path), writing ? FIO_O_WRONLY | FIO_O_CREAT | FIO_O_TRUNC : FIO_O_RDONLY, 0666);
}

// As ps2sdk's fileXio_iop.c asks (fileXio_Read_RPC and fileXio_Write_RPC): up to a cache line's start first, then 16 KB at a
// time, and for a read what is left past the last whole line. It answers the bytes of the pieces that went well, never the error
// of the one that didn't.
static int by_pieces(int handle, u8 *bytes, int length, int writing)
{
    int head = (int)(-(size_t)bytes & 63);
    head = head > length || (!writing && length < 64) ? length : head;
    int tail = writing ? 0 : (int)((size_t)(bytes + length) & 63);
    int done = 0;
    while (done < length)
    {
        int left = length - done;
        int piece = done == 0 && head > 0 ? head : left > tail ? left - tail : left;
        piece = piece < 16384 ? piece : 16384;
        int status = writing ? iomanX_write(handle, bytes + done, piece) : iomanX_read(handle, bytes + done, piece);
        done += status > 0 ? status : 0;
        if (status != piece)
        {
            break;
        }
    }

    return done;
}

static int io_read(void *context, int handle, u8 *to, u32 length)
{
    (void)context;
    return by_pieces(handle, to, (int)length, 0);
}

static int io_write(void *context, int handle, const u8 *from, u32 length)
{
    (void)context;
    return by_pieces(handle, (u8 *)from, (int)length, 1);
}

static int io_place(void *context, int handle, u64 *at, u64 *size)
{
    (void)context;
    s64 now = iomanX_lseek64(handle, 0, FIO_SEEK_CUR);
    s64 end = now < 0 ? now : iomanX_lseek64(handle, 0, FIO_SEEK_END);
    *at = (u64)now;
    *size = (u64)end;
    return end < 0 ? (int)end : 0;
}

static int io_close(void *context, int handle)
{
    (void)context;
    return iomanX_close(handle);
}

static int io_set_time(void *context, int at, const char *path, const u8 time[8])
{
    (void)context;
    iox_stat_t stat;
    memset(&stat, 0, sizeof(stat));
    memcpy(stat.mtime, time, 8);
    return iomanX_chstat(path_at(at, path), &stat, FIO_CST_MT);
}

static int io_pieces(void *context, int at, const char *path)
{
    (void)context;
    iox_stat_t stat;
    int status = iomanX_getstat(path_at(at, path), &stat);
    return status < 0 ? status : (int)stat.private_3;
}

static int io_room(void *context, int at, u32 *zone_bytes, u32 *free_zones)
{
    (void)context;
    int zone = iomanX_devctl(mount_at(at), PDIOC_ZONESZ, NULL, 0, NULL, 0);
    int zones = iomanX_devctl(mount_at(at), PDIOC_ZONEFREE, NULL, 0, NULL, 0);
    *zone_bytes = (u32)zone;
    *free_zones = (u32)zones;
    return zone < 0 ? zone : zones < 0 ? zones : 0;
}

static int io_rename(void *context, int at, const char *from, const char *to)
{
    (void)context;
    int setting = strcmp(to, OPLMOVE_SETTING) == 0;
    if (setting)
    {
        refuse_from_switch = 0;
    }

    char old[OPLMOVE_PATH_BYTES + 16];
    snprintf(old, sizeof(old), "%s", path_at(at, from));
    int status = iomanX_rename(old, path_at(at, to));
    if (setting)
    {
        said->switched_at = noted->count;
    }

    return status;
}

static int io_remove_file(void *context, int at, const char *path)
{
    (void)context;
    return iomanX_remove(path_at(at, path));
}

static int io_settle_disk(void *context)
{
    (void)context;
    int status = 0;
    for (int at = 0; at < 2; at++)
    {
        int synced = mounted[at] ? iomanX_sync(mount_at(at), 0) : 0;
        status = status < 0 ? status : synced;
    }

    int flushed = iomanX_devctl("hdd0:", HDIOC_FLUSH, NULL, 0, NULL, 0);
    return status < 0 ? status : flushed;
}

// parts.c asks the disk's driver through these, as its own console part does.
static u64 fence; // where new partitions must end, 0 for anywhere

void upgrade_progress(void)
{
}

static int parts_read(void *context, struct parts_entry *entry)
{
    iox_dirent_t found;
    found.stat.size = 0;
    int result = iomanX_dread(((struct parts_list *)context)->dir, &found);
    if (result < 0 || found.stat.size == 0)
    {
        return result;
    }

    const u32 more[PARTS_MORE] = {found.stat.private_0, found.stat.private_1, found.stat.private_2,
                                  found.stat.private_3, found.stat.private_4, found.stat.private_5};
    parts_entry_from(entry, found.name, found.stat.mode, found.stat.size, found.stat.attr, more);
    return result;
}

static int parts_list_open(void *context, struct parts_list *list)
{
    (void)context;
    memset(list, 0, sizeof(*list));
    list->dread = parts_read;
    list->context = list;
    list->dir = iomanX_dopen("hdd0:");
    return list->dir < 0 ? list->dir : 0;
}

static void parts_list_close(void *context, struct parts_list *list)
{
    (void)context;
    if (list->dir >= 0)
    {
        iomanX_close(list->dir);
        list->dir = -1;
    }
}

static void parts_begin(void *context)
{
    (void)context;
}

static int parts_create(void *context, const char *path)
{
    (void)context;
    return iomanX_open(path, FIO_O_RDWR | FIO_O_CREAT | FIO_O_EXCL);
}

static int parts_placed(void *context, int fd, unsigned long long limit)
{
    (void)context;
    int main_part = 0;
    u32 first = (u32)iomanX_ioctl2(fd, HIOCGETPARTSTART, &main_part, sizeof(main_part), NULL, 0);
    u32 size = (u32)iomanX_ioctl2(fd, HIOCGETSIZE, &main_part, sizeof(main_part), NULL, 0);
    return limit != 0 && (u64)first + size > limit ? -EFBIG : 0;
}

static void parts_shut(void *context, int fd)
{
    (void)context;
    iomanX_close(fd);
}

static int parts_format(void *context, const char *path)
{
    (void)context;
    int arguments[3] = {8192, 0x2d66, 0};
    return iomanX_format("pfs:", path, arguments, sizeof(arguments));
}

static int parts_take(void *context, const char *path)
{
    (void)context;
    return iomanX_remove(path);
}

static const struct parts_driver driver = {.open = parts_list_open, .close = parts_list_close, .begin = parts_begin,
                                           .create = parts_create, .placed = parts_placed, .shut = parts_shut,
                                           .format = parts_format, .remove = parts_take};

static int io_make_partition(void *context, const char *name, u32 mib)
{
    (void)context;
    char reason[GUARD_REASON_MAX];
    struct parts_disk facts = {.disk = disk_sectors, .limit = fence, .limit_known = 1};
    facts.max_piece = (u32)iomanX_devctl("hdd0:", HDIOC_MAXSECTOR, NULL, 0, NULL, 0);
    return parts_make(&driver, &facts, PARTS_FLAG_CONFIRMED, mib, name, reason);
}

static int io_remove_partition(void *context, const char *name)
{
    (void)context;
    return iomanX_remove(hdd_path(name));
}

static int io_listed(void *context, const char *name)
{
    struct parts_list list;
    struct parts_entry entry;
    int found = 0;
    int status = parts_list_open(context, &list);
    if (status == 0)
    {
        while ((status = parts_next(&list, &entry)) > 0)
        {
            found = found || (!entry.sub && entry.type != PARTS_TYPE_EMPTY && strcmp(entry.name, name) == 0);
        }
    }

    parts_list_close(context, &list);
    return status < 0 ? status : found;
}

static int io_forget(void *context)
{
    (void)context;
    return 0;
}

static int io_waits(void *context)
{
    (void)context;
    return iomanX_devctl("hdd0:", LOADOUT_HDD_WAITS, NULL, 0, NULL, 0) == 1;
}

static const struct oplmove_io io = {
    .mount = io_mount, .unmount = io_unmount, .first = io_first, .next = io_next, .shut = io_shut,
    .make_folder = io_make_folder, .open = io_open, .read = io_read, .write = io_write, .place = io_place,
    .close = io_close,
    .set_time = io_set_time, .pieces = io_pieces, .room = io_room, .rename = io_rename, .remove_file = io_remove_file,
    .settle_disk = io_settle_disk, .make_partition = io_make_partition, .remove_partition = io_remove_partition,
    .listed = io_listed, .forget = io_forget, .waits = io_waits};

// --- OPL's files ---

struct file
{
    char path[80];
    u32 size;
    int folder;
};

#define FILES 400
static struct file files[FILES];
static int file_count;
#define CARD "VMC/SLUS_200.01_0.bin"
// Where a game saves on its card, and how much.
#define SAVE_AT 40960
#define SAVE_BYTES 1024
#define BUFFER (256 * 1024)

static void file(int folder, u32 size, const char *format, ...)
{
    struct file *added = &files[file_count++];
    va_list values;
    va_start(values, format);
    vsnprintf(added->path, sizeof(added->path), format, values);
    va_end(values);
    added->folder = folder;
    added->size = size;
}

// The bytes of a file go by its path.
static void bytes_of(const struct file *item, u32 offset, u8 *to, u32 length)
{
    u64 seed = 1469598103934665603ull;
    for (const char *c = item->path; *c != '\0'; c++)
    {
        seed = (seed ^ (u8)*c) * 1099511628211ull;
    }

    for (u32 i = 0; i < length; i += 8)
    {
        u64 word = (seed + (offset + i) / 8) * 0x9E3779B97F4A7C15ull;
        word ^= word >> 29;
        memcpy(to + i, &word, length - i < 8 ? length - i : 8);
    }
}

static void small_files(int more)
{
    file_count = 0;
    file(1, 0, "ART");
    file(0, 70001, "ART/SLUS_200.01_COV.png");
    file(1, 0, "VMC");
    file(0, 700000, "OPNPS2LD.ELF");
    file(0, 1024 * 1024, CARD);
    file(1, 0, "APPS");
    file(1, 0, "APPS/Loadout-Bay");
    file(0, 262144, "APPS/Loadout-Bay/loadout-bay.elf");
    file(0, 262145, "APPS/Loadout-Bay/loadout-bay.elf.bak");
    file(1, 0, "CFG");
    file(0, 1, "CFG/SLUS_200.01.cfg");
    file(0, 0, "CFG/empty.cfg");
    file(0, 511, "CFG/caf\xE9 #1.cfg.part");
    file(1, 0, "THM");
    for (int i = 0; i < more; i++)
    {
        file(0, 100 + (u32)i, "CFG/more%d.cfg", i);
    }
}

// As the study's console: ten cards of 8 MB in 253 files that nearly fill 128 MB.
static void full_files(void)
{
    static const char *const folders[] = {"VMC", "ART", "CFG", "THM", "THM/dark", "APPS", "APPS/Loadout-Bay", "LNG", "CHT"};
    file_count = 0;
    for (int i = 0; i < COUNT(folders); i++)
    {
        file(1, 0, "%s", folders[i]);
    }

    for (int i = 0; i < 10; i++)
    {
        file(0, 8 * 1024 * 1024, "VMC/SLUS_200.%02d_0.bin", i + 1);
    }

    file(0, 2900000, "OPNPS2LD.ELF");
    file(0, 4366580, "APPS/Loadout-Bay/loadout-bay.elf");
    file(0, 4300000, "APPS/Loadout-Bay/loadout-bay.elf.bak");
    for (int i = 0; i < 180; i++)
    {
        file(0, 60000 + (u32)(i * 7919) % 180000, "ART/SLUS_2%02d.%02d_COV.png", i / 100, i % 100);
    }

    for (int i = 0; i < 60; i++)
    {
        file(0, (u32)(i * 37), "CFG/SLUS_200.%02d.cfg", i);
    }
}

static u8 buffer[2][BUFFER];

static void write_file(int at, const struct file *item)
{
    if (item->folder)
    {
        int status = io_make_folder(NULL, at, item->path);
        if (status < 0)
        {
            wrong("%s can't be made: %d", item->path, status);
        }

        return;
    }

    int handle = io_open(NULL, at, item->path, 1);
    if (handle < 0)
    {
        wrong("%s can't be opened to be written: %d", item->path, handle);
        return;
    }

    for (u32 done = 0; done < item->size;)
    {
        u32 length = item->size - done < BUFFER ? item->size - done : BUFFER;
        bytes_of(item, done, buffer[0], length);
        int status = io_write(NULL, handle, buffer[0], length);
        if (status != (int)length)
        {
            wrong("%s can't be written: %d", item->path, status);
            break;
        }

        done += length;
    }

    io_close(NULL, handle);
}

// Whether what is mounted at at holds every file, whole; its card with the save where saved.
static void check_files(int at, const char *partition, int saved)
{
    for (int i = 0; i < file_count; i++)
    {
        const struct file *item = &files[i];
        if (item->folder)
        {
            continue;
        }

        int handle = io_open(NULL, at, item->path, 0);
        if (handle < 0)
        {
            wrong("%s: %s doesn't open: %d", partition, item->path, handle);
            return;
        }

        u32 done = 0;
        int got;
        while ((got = io_read(NULL, handle, buffer[0], BUFFER)) > 0)
        {
            bytes_of(item, done, buffer[1], (u32)got);
            if (saved && strcmp(item->path, CARD) == 0 && done == 0)
            {
                memset(buffer[1] + SAVE_AT, 'S', SAVE_BYTES);
            }

            if (done + (u32)got > item->size || memcmp(buffer[0], buffer[1], (size_t)got) != 0)
            {
                wrong("%s: %s isn't whole near %u", partition, item->path, done);
                break;
            }

            done += (u32)got;
        }

        io_close(NULL, handle);
        if (got < 0 || (got == 0 && done != item->size))
        {
            wrong("%s: %s ends at %u of %u: %d", partition, item->path, done, item->size, got);
            return;
        }
    }
}

// --- What a start does ---

struct job
{
    enum
    {
        MOVE,
        SWITCH,
        SETTLE,
        CHOOSE, // OPL's partition again, from, where its setting is lost
        LOST,   // whether it is
        REMOVE,
        TWO_MOUNTS,
    } what;
    const char *id;
    const char *from, *to;
    u32 mib;          // 0 for 512
    int cancel_at;    // enum oplmove_at, or 0
    int cancel_after; // the steps there before
};

static void run_job(const void *argument)
{
    static struct oplmove move;
    const struct job *job = argument;
    struct oplrec record;
    memset(&record, 0, sizeof(record));
    if (job->what == SETTLE)
    {
        char uses[OPLREC_NAME_BYTES];
        said->look = oplmove_look(&io, &record, uses);
        said->began = oplmove_settle(&io, record.id, &record);
        said->state = record.state;
        said->removed = record.removed;
        return;
    }

    if (job->what == CHOOSE || job->what == LOST)
    {
        said->began = job->what == LOST ? oplmove_lost(&io) : oplmove_choose(&io, job->from, 1);
        return;
    }

    if (job->what == REMOVE)
    {
        said->began = io_remove_partition(NULL, job->from);
        return;
    }

    snprintf(record.id, sizeof(record.id), "%s", job->id);
    snprintf(record.from, sizeof(record.from), "%s", job->from);
    snprintf(record.to, sizeof(record.to), "%s", job->to);
    snprintf(record.date, sizeof(record.date), "2027-01-04");
    record.mib = job->mib != 0 ? job->mib : 512;
    said->began = job->what == MOVE ? oplmove_start(&move, &io, &record) : oplmove_switch(&move, &io, &record);
    int waited = 0;
    while (said->began == 0)
    {
        if (job->cancel_at != 0 && move.at == job->cancel_at && waited++ == job->cancel_after)
        {
            oplmove_cancel(&move);
        }

        if (!oplmove_step(&move))
        {
            break;
        }

        said->steps++;
    }

    said->state = move.record.state;
    said->why = move.record.why;
    said->status = move.record.status;
    said->removed = move.record.removed;
    if (mounted[0] || mounted[1])
    {
        wrong("the job left something mounted");
    }

    if (said->status == -ENOSPC && said->refused != 0)
    {
        wrong("a refused write is told as a full partition, why %d", said->why);
    }
}

// Both mounts written in turn, more than the job does.
static void run_two(const void *argument)
{
    const struct job *job = argument;
    if (io_mount(NULL, 0, job->from, 1) < 0 || io_mount(NULL, 1, job->to, 1) < 0)
    {
        wrong("the two don't mount");
        return;
    }

    for (int i = 0; i < 6; i++)
    {
        for (int at = 0; at < 2; at++)
        {
            struct file item = {.size = 30000 + (u32)i * 7000};
            snprintf(item.path, sizeof(item.path), "two%d", i);
            write_file(at, &item);
            if (i % 2 == 1)
            {
                io_rename(NULL, at, item.path, "two0");
            }
        }
    }

    io_remove_file(NULL, 0, "two2");
    io_remove_file(NULL, 1, "two4");
    io_settle_disk(NULL);
    int again = io_mount(NULL, 1, job->from, 0);
    if (again != -EBUSY)
    {
        wrong("a mount over another answers %d", again);
    }

    io_unmount(NULL, 0);
    io_unmount(NULL, 1);
}

static const char *const opl_names[] = {"+OPL", "+OPL2", "+OPL3", "+OPL4"};

struct look
{
    const char *saved; // the partition a game saved in, or NULL
    const char *whole; // one more that must be whole, or NULL
    int half_changed;  // the list may still wait for the end of a change
};

// OPL's own look (hddFindOPLPartition).
static void find_opl(void)
{
    char text[600];
    int status = io_mount(NULL, 0, "__common", 1);
    strcpy(said->opl, "+OPL");
    if (status < 0)
    {
        wrong("__common doesn't mount: %d", status);
        return;
    }

    int handle = iomanX_open("pfs0:OPL/conf_hdd.cfg", FIO_O_RDONLY);
    if (handle < 0)
    {
        wrong("OPL can't open its setting (%d), and writes one with +OPL", handle);
    }
    else
    {
        int length = iomanX_read(handle, text, sizeof(text) - 1);
        iomanX_close(handle);
        text[length > 0 ? length : 0] = '\0';
        char *name = strstr(text, "hdd_partition=");
        if (name == NULL)
        {
            wrong("OPL's setting names no partition");
        }
        else
        {
            name += strlen("hdd_partition=");
            name[strcspn(name, "\r\n")] = '\0';
            snprintf(said->opl, sizeof(said->opl), "%.39s", name);
        }
    }

    io_unmount(NULL, 0);
}

static int games_there; // on the disk the trials begin with

// The games in the list, to its end or as far as it can be read.
static int games_listed(void)
{
    struct parts_list list;
    struct parts_entry entry;
    int games = 0;
    if (parts_list_open(NULL, &list) == 0)
    {
        while (parts_next(&list, &entry) > 0)
        {
            games += entry.type == PARTS_TYPE_GAME && !entry.sub;
        }
    }

    parts_list_close(NULL, &list);
    return games;
}

static void check_partition(int at, const char *name, int writable, const char *saved)
{
    int status = io_mount(NULL, at, name, writable);
    if (status < 0)
    {
        wrong("%s doesn't mount: %d", name, status);
        return;
    }

    check_files(at, name, saved != NULL && strcmp(saved, name) == 0);
    io_unmount(NULL, at);
}

// What OPL finds, and its files; then the other partition's; then what Loadout Bay finds.
static void run_look(const void *argument)
{
    const struct look *look = argument;
    find_opl();
    if (said->wrong[0] == '\0')
    {
        check_partition(0, said->opl, 1, look->saved);
    }

    if (look->whole != NULL && strcmp(look->whole, said->opl) != 0)
    {
        // Looked at whatever OPL found.
        char before[sizeof(said->wrong)];
        strcpy(before, said->wrong);
        said->wrong[0] = '\0';
        check_partition(1, look->whole, 0, look->saved);
        said->lost = said->wrong[0] != '\0';
        if (before[0] != '\0')
        {
            strcpy(said->wrong, before);
        }
    }

    said->games = games_listed();
    if (said->games < games_there)
    {
        wrong("%d of %d games in the list", said->games, games_there);
    }

    struct oplrec record;
    said->look = oplmove_look(&io, &record, said->uses);
    said->now = oplrec_judge(said->look == 1 ? &record : NULL, said->look < 0 ? NULL : said->uses, NULL);
    for (int i = 0; i < COUNT(opl_names); i++)
    {
        said->listed[i] = io_listed(NULL, opl_names[i]);
        if (said->listed[i] < 0)
        {
            wrong("the partition list: %d", said->listed[i]);
        }

        // A mount puts what its log holds in its place, before the disk is read raw.
        if (said->listed[i] == 1 && io_mount(NULL, 1, opl_names[i], 1) == 0)
        {
            io_unmount(NULL, 1);
        }
    }

    if (look->half_changed)
    {
        return;
    }

    // The driver's own look at its list.
    struct loadout_hdd_list found;
    memset(&found, 0, sizeof(found));
    int status = iomanX_devctl("hdd0:", LOADOUT_HDD_LIST_CHECK, NULL, 0, &found, sizeof(found));
    if (status < 0 || found.state != LOADOUT_LIST_WHOLE)
    {
        wrong("the driver calls the list not whole: %d, %d", status, (int)found.state);
    }
}

// A game saves on its card in the partition OPL uses.
static void run_save(const void *argument)
{
    (void)argument;
    find_opl();
    io_mount(NULL, 0, said->opl, 1);
    int handle = iomanX_open(path_at(0, CARD), FIO_O_RDWR);
    memset(buffer[0], 'S', SAVE_BYTES);
    if (handle < 0 || iomanX_lseek(handle, SAVE_AT, FIO_SEEK_SET) != SAVE_AT
        || iomanX_write(handle, buffer[0], SAVE_BYTES) != SAVE_BYTES)
    {
        wrong("a save can't be made in %s", said->opl);
    }

    iomanX_close(handle);
    io_unmount(NULL, 0);
}

// Other programs write in __common, and somebody opens OPL's folder there.
static void run_others(const void *argument)
{
    (void)argument;
    io_mount(NULL, 0, "__common", 1);
    for (int i = 0; i < 6; i++)
    {
        struct file item = {.size = 9000};
        snprintf(item.path, sizeof(item.path), "%sother%d", i % 2 == 0 ? "" : "OPL/", i);
        write_file(0, &item);
    }

    char name[OPLMOVE_PATH_BYTES];
    int kind;
    u64 bytes;
    u8 time[8];
    int status = io_first(NULL, 0, "OPL");
    while (status >= 0 && (status = io_next(NULL, name, sizeof(name), &kind, &bytes, time)) > 0)
    {
    }

    if (status < 0)
    {
        wrong("__common/OPL can't be listed: %d", status);
    }

    io_shut(NULL);
    io_unmount(NULL, 0);
}

static void run_repair(const void *argument)
{
    (void)argument;
    struct loadout_hdd_list found;
    memset(&found, 0, sizeof(found));
    said->began = iomanX_devctl("hdd0:", LOADOUT_HDD_LIST_REPAIR, NULL, 0, &found, sizeof(found));
    said->state = (int)found.state;
}

// --- The disk read raw ---

static u32 word(const u8 *at)
{
    u32 value;
    memcpy(&value, at, 4);
    return value;
}

static u32 half(const u8 *at)
{
    return (u32)at[0] | (u32)at[1] << 8;
}

static const u8 *sector_at(u64 lba)
{
    return disk + lba * SECTOR;
}

static u32 sum_of(const u8 *block)
{
    u32 sum = 0;
    for (int i = 1; i < 256; i++)
    {
        sum += word(block + i * 4);
    }

    return sum;
}

struct place
{
    char name[33];
    u32 first, sectors, type, pieces;
};

static struct place places[400];
static int place_count;

// The partition list by its headers alone: every link both ways, no hole, no overlap, each checksum.
static void check_list(void)
{
    u32 at = 0;
    u32 last = 0;
    place_count = 0;
    do
    {
        const u8 *header = sector_at(at);
        if (sum_of(header) != word(header) || word(header + 4) != 0x00415041 || word(header + 64) != at
            || place_count == COUNT(places))
        {
            wrong("raw: no partition header at %u", at);
            return;
        }

        struct place *place = &places[place_count++];
        memcpy(place->name, header + 16, 32);
        place->name[32] = '\0';
        place->first = at;
        place->sectors = word(header + 68);
        place->type = half(header + 72);
        place->pieces = word(header + 76);
        if (at != 0 && word(header + 12) != last)
        {
            wrong("raw: %u's prev is %u, not %u", at, word(header + 12), last);
        }

        u32 next = word(header + 8);
        if (next != 0 && next != at + place->sectors)
        {
            wrong("raw: a hole or an overlap after %u", at);
            return;
        }

        last = at;
        at = next;
    } while (at != 0);

    if (word(sector_at(0) + 12) != last)
    {
        wrong("raw: __mbr's prev is %u, not %u", word(sector_at(0) + 12), last);
    }
}

static const struct place *place_of(const char *name)
{
    for (int i = 0; i < place_count; i++)
    {
        if (places[i].type != 0 && strcmp(places[i].name, name) == 0)
        {
            return &places[i];
        }
    }

    return NULL;
}

#define ZONE_SECTORS 16
#define SUPER 0x2000

struct walk
{
    const struct place *place;
    u32 zones;
    u8 *used;                        // a byte a zone
    u32 lost, twice, leaked, names; // zones used but marked free, used by two, marked used by nothing; names twice in a folder
};

static int marked_used(const struct place *place, u32 zone)
{
    const u8 *map = sector_at((u64)place->first + SUPER + ZONE_SECTORS + zone / 4096);
    return map[zone % 4096 / 8] >> (zone % 8) & 1;
}

static void use(struct walk *walk, u32 zone, u32 count)
{
    for (u32 i = zone; i < zone + count; i++)
    {
        if (i >= walk->zones)
        {
            wrong("raw: %s: a zone past its end", walk->place->name);
            return;
        }

        walk->lost += !marked_used(walk->place, i);
        walk->twice += walk->used[i];
        walk->used[i] = 1;
    }
}

static const u8 *zone_at(const struct walk *walk, u32 zone)
{
    return sector_at((u64)walk->place->first + (u64)zone * ZONE_SECTORS);
}

// A file, or a folder with what is in it, from its inode; one longer than an inode's own 114 pieces isn't made here.
static void walk_inode(struct walk *walk, u32 zone, int depth)
{
    static char seen[8][600][40];
    const u8 *inode = zone_at(walk, zone);
    const u8 *pieces = inode + 40;
    u32 entries = word(inode + 996);
    if (sum_of(inode) != word(inode) || word(inode + 4) != 0x53454744 || depth >= COUNT(seen) || entries > 114)
    {
        wrong("raw: %s: no file at zone %u", walk->place->name, zone);
        return;
    }

    for (u32 i = 0; i < entries; i++)
    {
        use(walk, word(pieces + i * 8), half(pieces + i * 8 + 6));
    }

    if ((half(inode + 952) & 0xF000) != 0x1000)
    {
        return;
    }

    u32 left = word(inode + 984);
    int count = 0;
    for (u32 i = 1; i < entries && left > 0; i++)
    {
        const u8 *sector = zone_at(walk, word(pieces + i * 8));
        const u8 *end = sector + half(pieces + i * 8 + 6) * ZONE_SECTORS * SECTOR;
        for (; sector < end && left > 0; sector += SECTOR, left -= SECTOR)
        {
            for (u32 at = 0; at < SECTOR;)
            {
                const u8 *entry = sector + at;
                u32 room = half(entry + 6) & 0xFFF;
                if (room < 8 || at + room > SECTOR)
                {
                    wrong("raw: %s: a folder's entry of %u bytes", walk->place->name, room);
                    return;
                }

                char name[256];
                memcpy(name, entry + 8, entry[5]);
                name[entry[5]] = '\0';
                at += room;
                if (name[0] == '\0' || strcmp(name, ".") == 0 || strcmp(name, "..") == 0)
                {
                    continue;
                }

                int twice = 0;
                for (int j = 0; j < count; j++)
                {
                    twice = twice || strncmp(seen[depth][j], name, 39) == 0;
                }

                walk->names += (u32)twice;
                if (count < COUNT(seen[0]))
                {
                    snprintf(seen[depth][count++], sizeof(seen[0][0]), "%.39s", name);
                }

                if (strcmp(name, "conf_hdd.cfg") == 0 && !twice)
                {
                    const u8 *setting = zone_at(walk, word(entry));
                    said->setting_inode = (u32)((setting - disk) / SECTOR);
                    said->setting_lba = (u32)((zone_at(walk, word(setting + 48)) - disk) / SECTOR);
                }

                walk_inode(walk, word(entry), depth + 1);
            }
        }
    }
}

// A partition by its own structures, its log in place: every file's zones marked used, and used once. Zones marked used by
// nothing are only lost room, which PFS leaves where a write is cut before its file's length: that is no fault in a new
// partition the job was still filling, as it is removed.
static int older_there; // struct trial's older: cut in its format, that partition is half the older one and half the new

static void check_pfs(const char *name, int stays)
{
    const struct place *place = place_of(name);
    const u8 *super = place != NULL ? sector_at((u64)place->first + SUPER) : NULL;
    if (super == NULL || word(super) != 0x50465300 || (!stays && older_there))
    {
        return;
    }

    struct walk walk = {.place = place, .zones = place->sectors / ZONE_SECTORS};
    walk.used = calloc(walk.zones, 1);
    if (place->pieces != 0)
    {
        wrong("raw: %s has a second piece", name);
    }

    walk_inode(&walk, word(super + 32), 0);
    for (u32 i = word(super + 24) + half(super + 30); i < walk.zones; i++) // past the log
    {
        walk.leaked += marked_used(place, i) && !walk.used[i];
    }

    free(walk.used);
    walk.leaked = stays ? walk.leaked : 0;
    if (walk.lost + walk.twice + walk.leaked + walk.names > 0)
    {
        wrong("raw: %s: %u zones used but free, %u used twice, %u used by nothing, %u names twice", name, walk.lost, walk.twice,
              walk.leaked, walk.names);
    }
}

// whole is a partition that must stay whole beside the one OPL uses, or NULL.
static void check_raw(const char *whole)
{
    static const char *const names[] = {"__common", "+OPL", "+OPL2", "+OPL3", "+OPL4"};
    check_list();
    for (int i = 0; i < COUNT(names); i++)
    {
        check_pfs(names[i], i == 0 || strcmp(names[i], said->opl) == 0 || (whole != NULL && strcmp(names[i], whole) == 0));
    }
}

// The old partition is only read: of what the job wrote, its log alone lies in it, and its header where the list goes on from
// it to the new one.
static void check_untouched(const struct changes *list, const char *name)
{
    check_list();
    const struct place *place = place_of(name);
    const u8 *super = sector_at((u64)place->first + SUPER);
    u32 log = place->first + word(super + 24) * ZONE_SECTORS;
    u32 log_end = log + half(super + 30) * ZONE_SECTORS;
    int headers = 0;
    int others = 0;
    for (int i = 0; i < list->count; i++)
    {
        const struct change *change = &list->list[i];
        int header = change->lba == place->first && change->sectors == 2;
        headers += header;
        others += !header && overlaps(change->lba, change->sectors, place->first, place->sectors)
                  && (change->lba < log || change->lba + change->sectors > log_end);
    }

    printf(" %s, only read: %d writes of its header, %d others outside its log%s\n", name, headers, others,
           others > 0 ? ": WRONG" : "");
    failed_all += others > 0;
}

// --- What is told ---

#define ROWS 200
struct row
{
    char key[300];
    int count, first, last;
};

struct told
{
    struct row rows[ROWS];
    int count, runs, failed;
};

static struct told *told; // one a worker
static int worker;
static int workers = 16;

static void add_row(struct told *to, const char *key, int count, int first, int last)
{
    int i = 0;
    while (i < to->count && strcmp(to->rows[i].key, key) != 0)
    {
        i++;
    }

    if (i == ROWS)
    {
        return;
    }

    struct row *at = &to->rows[i];
    if (i == to->count)
    {
        to->count++;
        snprintf(at->key, sizeof(at->key), "%s", key);
        at->first = first;
    }

    at->count += count;
    at->first = first < at->first ? first : at->first;
    at->last = last > at->last ? last : at->last;
}

static void row(int number, const char *format, ...)
{
    char key[300];
    va_list values;
    va_start(values, format);
    vsnprintf(key, sizeof(key), format, values);
    va_end(values);
    add_row(&told[worker], key, 1, number, number);
}

// The workers' rows as one table, by where each begins.
static void finish(void)
{
    struct told *all = calloc(1, sizeof(*all));
    for (int w = 0; w < workers; w++)
    {
        all->runs += told[w].runs;
        all->failed += told[w].failed;
        for (int i = 0; i < told[w].count; i++)
        {
            const struct row *from = &told[w].rows[i];
            add_row(all, from->key, from->count, from->first, from->last);
        }
    }

    for (int done = 0; done < all->count; done++)
    {
        int next = done;
        for (int i = done; i < all->count; i++)
        {
            next = all->rows[i].first < all->rows[next].first ? i : next;
        }

        struct row swap = all->rows[done];
        all->rows[done] = all->rows[next];
        all->rows[next] = swap;
        printf("  %5d x, %d to %d: %s\n", all->rows[done].count, all->rows[done].first, all->rows[done].last, all->rows[done].key);
    }

    printf("  %d runs, %d wrong\n", all->runs, all->failed);
    fflush(stdout);
    failed_all += all->failed;
    free(all);
    memset(told, 0, sizeof(*told) * (size_t)workers);
}

// Every worker has its own notes: what is shared between a start and who began it.
static void own_notes(int number)
{
    worker = number;
    noted = shared(sizeof(struct changes) + CHANGE_BYTES);
    said = shared(sizeof(*said));
}

static void wait_all(void)
{
    int status;
    while (wait(&status) > 0)
    {
        if (status != 0)
        {
            printf("WRONG a worker ended with %x\n", status);
            failed_all++;
        }
    }
}

// --- After a cut ---

static const char *const now_names[] = {"none", "stopped", "switched", "ended", "elsewhere", "unread"};
static const char *const state_names[] = {"-", "moving", "done", "cancelled", "failed"};

struct trial
{
    const char *name;
    int number;
    int again;         // the move after it too
    const char *whole; // the partition that must stay whole all along, or NULL
    int older;         // the new partition may open with the files of an older one that lay there: it isn't known as the job's
};

// Tells what the last start, or the raw look, found wrong: 1, or 0 when nothing was.
static int ends(const struct trial *trial, const char *when)
{
    if (said->wrong[0] == '\0')
    {
        return 0;
    }

    if (told[worker].failed++ < 2)
    {
        fprintf(stderr, "WRONG %s %d, %s: %s\n", trial->name, trial->number, when, said->wrong);
    }

    // Without its numbers, so that they gather in one row.
    char kind[140];
    size_t used = 0;
    for (const char *c = said->wrong; *c != '\0' && used < sizeof(kind) - 1; c++)
    {
        int digit = *c >= '0' && *c <= '9';
        if (!digit || used == 0 || kind[used - 1] != '#')
        {
            kind[used++] = digit ? '#' : *c;
        }
    }

    kind[used] = '\0';
    row(trial->number, "WRONG %s: %s", when, kind);
    return 1;
}

static int looked(const struct trial *trial, const char *when, const char *saved)
{
    older_there = trial->older;
    struct look look = {.saved = saved, .whole = trial->whole};
    start(run_look, &look);
    keep();
    check_raw(trial->whole);
    return ends(trial, when);
}

static int there_before[COUNT(opl_names)]; // as the job began

static int unsettled(void)
{
    return said->now == OPLREC_NOW_STOPPED || said->now == OPLREC_NOW_SWITCHED;
}

static int settled(const struct trial *trial, const char *when)
{
    struct job job = {.what = SETTLE};
    start(run_job, &job);
    keep();
    if (said->began != 0)
    {
        wrong("the settle answers %d", said->began);
    }

    return !ends(trial, when);
}

// The choice of OPL's partition where its setting is lost (oplmove_choose): what after_cut then looks at, and how the runs with a
// refused write went.
static int choosing, refused_runs, refused_wrong;
static const struct job choice = {.what = CHOOSE, .from = "+OPL2"};
static const struct job lost_job = {.what = LOST};

// The setting stands on the partition chosen, whatever is written in __common after it.
static int chosen_stands(const struct trial *trial, const char *when)
{
    struct look look = {.whole = trial->whole};
    for (int i = 0; i < 3; i++)
    {
        start(run_look, &look);
        keep();
        if (said->wrong[0] == '\0' && (strcmp(said->opl, "+OPL2") != 0 || said->lost || unsettled()))
        {
            wrong("OPL uses %s, %s, +OPL %d", said->opl, now_names[said->now], said->lost);
        }

        if (ends(trial, when))
        {
            return 0;
        }

        if (i < 2)
        {
            start(run_others, NULL);
            keep();
            if (ends(trial, when))
            {
                return 0;
            }
        }
    }

    return 1;
}

static void after_choice(const struct trial *trial)
{
    start(run_job, &lost_job);
    keep();
    int lost = said->began;
    if (lost == 1)
    {
        start(run_job, &choice);
        keep();
    }

    if (lost < 0 || said->began != 0)
    {
        wrong("lost %d, the choice again answers %d", lost, said->began);
        ends(trial, "after the cut");
        return;
    }

    if (chosen_stands(trial, "after the choice"))
    {
        row(trial->number, "%s after the cut, then as chosen, [%s]", lost ? "lost" : "chosen", now_names[said->now]);
    }
}

static void after_cut(const struct trial *trial)
{
    if (choosing)
    {
        told[worker].runs++;
        after_choice(trial);
        return;
    }

    told[worker].runs++;
    if (looked(trial, "after the cut", NULL))
    {
        return;
    }

    char uses[40];
    char settle[60] = "";
    int listed[4];
    snprintf(uses, sizeof(uses), "%s", said->opl);
    const char *now = now_names[said->now];
    int waits = unsettled();
    memcpy(listed, said->listed, sizeof(listed));
    start(run_save, NULL);
    keep();
    if (ends(trial, "a save"))
    {
        return;
    }

    if (waits)
    {
        if (!settled(trial, "the settle"))
        {
            return;
        }

        snprintf(settle, sizeof(settle), " -> %s, removed %d", state_names[said->state], said->removed);
    }

    int kept = waits && said->removed == OPLREC_KEPT;
    if (looked(trial, "after the settle", uses))
    {
        return;
    }

    // One that OPL may have used stays, whole.
    if (kept)
    {
        const char *name = strcmp(uses, "+OPL2") == 0 ? "+OPL3" : "+OPL2";
        struct look look = {.saved = uses, .whole = name};
        start(run_look, &look);
        keep();
        if (said->lost || strcmp(uses, name) == 0)
        {
            wrong("%s is kept and isn't whole", name);
        }

        if (ends(trial, "after the settle"))
        {
            return;
        }
    }

    for (int i = 0; i < COUNT(opl_names); i++)
    {
        if (said->listed[i] && !there_before[i] && strcmp(opl_names[i], uses) != 0 && !trial->older && !kept)
        {
            wrong("the unfinished %s stays", opl_names[i]);
            ends(trial, "after the settle");
            return;
        }
    }

    if (strcmp(said->opl, uses) != 0 || unsettled())
    {
        wrong("OPL went from %s to %s, now %s", uses, said->opl, now_names[said->now]);
        ends(trial, "after the settle");
        return;
    }

    row(trial->number, "OPL uses %s, [%s]%s; +OPL %d>%d, +OPL2 %d>%d, +OPL3 %d>%d", uses, now, settle, listed[0],
        said->listed[0], listed[1], said->listed[1], listed[2], said->listed[2]);
    if (!trial->again)
    {
        return;
    }

    struct job job = {.what = MOVE, .id = "again", .from = uses, .to = "+OPL4"};
    start(run_job, &job);
    keep();
    if (said->began != 0 || said->state != OPLREC_DONE)
    {
        wrong("begins %d, state %d, why %d, status %d", said->began, said->state, said->why, said->status);
    }

    if (ends(trial, "the move after it"))
    {
        return;
    }

    // The save went along.
    struct look look = {.saved = "+OPL4"};
    start(run_look, &look);
    keep();
    check_raw(NULL);
    if (strcmp(said->opl, "+OPL4") != 0)
    {
        wrong("OPL uses %s", said->opl);
    }

    ends(trial, "after the move after it");
}

// Whether a trial's process, on its own copy of the disk, ended well.
static void wait_for(pid_t child, const struct trial *trial)
{
    int status = 0;
    waitpid(child, &status, 0);
    if (status != 0)
    {
        told[worker].failed++;
        fprintf(stderr, "WRONG %s %d: the trial ended with %x\n", trial->name, trial->number, status);
    }
}

// --- The cuts ---

enum cut
{
    CUT_BETWEEN, // before a write, and after the last
    CUT_HALF,    // half of a write's sectors written
    CUT_SECTOR,  // and one torn in its middle
    CUT_HELD,    // a write on the disk, and some before it since the last flush not
    CUTS,
};

static const char *const cut_names[CUTS] = {"before each write", "half of each write's sectors", "each write torn inside a sector",
                                            "writes since the last flush held back"};
#define ALL_CUTS ((1 << CUTS) - 1)
// The most writes held back.
#define WINDOW 8

static int spread; // of the writes between a job's first ones and its last ones, one in this many is tried; 0 for all
#define FIRST_WRITES 200 // the record, the partition, its folders, and the first card whole
#define LAST_WRITES 80

static u32 chance(u32 *seed)
{
    *seed = *seed * 1664525 + 1013904223;
    return *seed >> 8;
}

// The first of the writes that may still be missing as the one at index reaches the disk.
static int window_of(const struct changes *list, int index)
{
    int from = index;
    while (from > 0 && list->list[from - 1].sectors != 0 && index - from < WINDOW)
    {
        from--;
    }

    return from;
}

static void cut_held(const struct changes *list, int index, const struct trial *trial)
{
    int from = window_of(list, index);
    int before = index - from;
    u32 every = (1u << before) - 1;
    u32 seed = (u32)index * 2654435761u + 7;
    u32 tried[5] = {0};
    for (int way = 0; before > 0 && way < 5; way++)
    {
        // All of them missing; the last alone; the first alone; two by chance.
        u32 missing = way == 0 ? every : way == 1 ? 1u << (before - 1) : way == 2 ? 1u : chance(&seed) & every;
        int again = missing == 0;
        for (int i = 0; i < way; i++)
        {
            again = again || tried[i] == missing;
        }

        tried[way] = missing;
        if (again)
        {
            continue;
        }

        pid_t child = fork();
        if (child == 0)
        {
            for (int i = 0; i <= before; i++)
            {
                if (i == before || (missing >> i & 1) == 0)
                {
                    apply(list, from + i);
                }
            }

            after_cut(trial);
            _exit(0);
        }

        wait_for(child, trial);
    }
}

// One worker's share of the cuts of a kind. The disk goes forward with the writes, and each cut has a copy of it.
static void cut_all(const struct changes *list, const struct trial *given, enum cut cut)
{
    struct trial trial = *given;
    int reached = 0;
    int last = list->writes - LAST_WRITES;
    for (int i = 0, number = 0; i <= list->count; i++)
    {
        int end = i == list->count;
        if ((!end && list->list[i].sectors == 0) || (end && cut != CUT_BETWEEN))
        {
            continue;
        }

        number++;
        int tried = spread == 0 || number <= FIRST_WRITES || number > last || number / workers % spread == 0;
        if (number % workers != worker || !tried)
        {
            continue;
        }

        trial.number = number;
        for (int upto = cut == CUT_HELD ? window_of(list, i) : i; reached < upto; reached++)
        {
            apply(list, reached);
        }

        if (cut == CUT_HELD)
        {
            cut_held(list, i, &trial);
            continue;
        }

        pid_t child = fork();
        if (child == 0)
        {
            if (!end && cut != CUT_BETWEEN)
            {
                const struct change *change = &list->list[i];
                size_t bytes = (size_t)(change->sectors / 2) * SECTOR + (cut == CUT_SECTOR ? SECTOR / 2 : 0);
                memcpy(disk + (size_t)change->lba * SECTOR, list->data + change->at, bytes);
            }

            after_cut(&trial);
            _exit(0);
        }

        wait_for(child, &trial);
    }
}

static void cuts(const struct trial *trial, const struct job *job, int kinds)
{
    start(run_look, &(struct look){0});
    memcpy(there_before, said->listed, sizeof(there_before));
    there_before[1] = there_before[1] && !(job->what == SETTLE && said->now == OPLREC_NOW_STOPPED);
    start(job->what == TWO_MOUNTS ? run_two : run_job, job);
    printf("%s: %d writes; begins %d, %s, why %d, status %d, removed %d %s\n", trial->name, noted->writes, said->began,
           state_names[said->state], said->why, said->status, said->removed, said->wrong);
    struct changes *list = noted;
    if (job->what == MOVE)
    {
        check_untouched(list, job->from);
    }

    for (int cut = 0; cut < CUTS; cut++)
    {
        if ((kinds >> cut & 1) == 0)
        {
            continue;
        }

        printf(" %s\n", cut_names[cut]);
        fflush(NULL);
        for (int w = 0; w < workers; w++)
        {
            if (fork() == 0)
            {
                own_notes(w);
                cut_all(list, trial, (enum cut)cut);
                _exit(0);
            }
        }

        wait_all();
        finish();
    }
}

// --- The disks the trials begin with ---

struct base
{
    u32 sectors;       // 0 for 64 GiB, as the driver makes no partition of more than a 64th
    int names;         // in __common/OPL before conf_hdd.cfg, four of the first ones removed after
    int gap;           // room between two partitions, larger than the new one
    int before;        // a partition with OPL's files lay there
    int broken_record; // a record that isn't one
    int full;          // full_files
    int more;          // files in OPL's partition besides
    const char *headers; // a file of partition headers the disk begins with, or NULL
};

static void make_named(const char *name, const char *size, const char *type)
{
    char path[80];
    snprintf(path, sizeof(path), "hdd0:%s,,,%s,%s", name, size, type);
    int fd = iomanX_open(path, FIO_O_RDWR | FIO_O_CREAT);
    if (fd < 0)
    {
        wrong("%s can't be made: %d", name, fd);
        return;
    }

    iomanX_close(fd);
    if (strcmp(type, "PFS") == 0)
    {
        parts_format(NULL, hdd_path(name));
    }
}

static void put_all(const char *partition)
{
    io_mount(NULL, 0, partition, 1);
    for (int i = 0; i < file_count; i++)
    {
        write_file(0, &files[i]);
    }

    io_settle_disk(NULL);
    io_unmount(NULL, 0);
}

static void write_plain(const char *path, const char *text)
{
    int handle = io_open(NULL, 0, path, 1);
    io_write(NULL, handle, (const u8 *)text, (u32)strlen(text));
    io_close(NULL, handle);
}

static void run_format(const void *argument)
{
    (void)argument;
    int status = iomanX_format("hdd0:", NULL, NULL, 0);
    if (status < 0)
    {
        wrong("the disk can't be formatted: %d", status);
    }
}

static void run_base(const void *argument)
{
    static const char *const own[] = {"__net", "__system", "__sysconf", "__common"};
    const struct base *base = argument;
    for (int i = 0; i < COUNT(own); i++)
    {
        parts_format(NULL, hdd_path(own[i]));
    }

    if (base->headers != NULL)
    {
        parts_format(NULL, "hdd0:+OPL");
    }
    else
    {
        make_named("+OPL", "128M", "PFS");
        make_named("PP.SLUS-20001..GAME", "128M", "HDL");
    }

    if (base->gap)
    {
        // Of the new one's own size where that one is to lie on it: the driver takes the smallest room that fits.
        make_named("+GAP", base->before ? "512M" : "1G", "PFS");
        make_named("PP.SLUS-20002..GAME", "128M", "HDL");
        if (base->before)
        {
            put_all("+GAP");
        }

        iomanX_remove("hdd0:+GAP");
    }

    put_all("+OPL");
    io_mount(NULL, 0, "__common", 1);
    io_make_folder(NULL, 0, "Your Saves");
    io_make_folder(NULL, 0, "OPL");
    char path[40];
    for (int i = 0; i < base->names; i++)
    {
        snprintf(path, sizeof(path), "OPL/f%03dname.cfg", i);
        write_plain(path, "a=1\n");
    }

    write_plain(OPLMOVE_SETTING, "hdd_partition=+OPL\r\n");
    for (int i = 1; i <= 4 && i < base->names; i++)
    {
        snprintf(path, sizeof(path), "OPL/f%03dname.cfg", i);
        io_remove_file(NULL, 0, path);
    }

    if (base->broken_record)
    {
        write_plain(OPLMOVE_RECORD, "id=job\nsomething=else\n");
    }

    io_settle_disk(NULL);
    io_unmount(NULL, 0);
}

static void new_disk(const struct base *base)
{
    if (disk != NULL)
    {
        munmap(disk, (size_t)disk_sectors * SECTOR);
    }

    games_there = 0;
    disk_sectors = base->sectors != 0 ? base->sectors : 64u * 1024 * MIB_SECTORS;
    disk = mmap(NULL, (size_t)disk_sectors * SECTOR, PROT_READ | PROT_WRITE, MAP_PRIVATE | MAP_ANONYMOUS | MAP_NORESERVE, -1, 0);
    if (disk == MAP_FAILED)
    {
        perror("the disk");
        exit(1);
    }

    if (base->full)
    {
        full_files();
    }
    else
    {
        small_files(base->more);
    }

    start(run_format, NULL);
    keep();
    if (base->headers != NULL)
    {
        // Each: its sector in 4 bytes, then its 1024.
        FILE *from = fopen(base->headers, "rb");
        u32 lba;
        if (from == NULL)
        {
            perror(base->headers);
            exit(1);
        }

        while (fread(&lba, sizeof(lba), 1, from) == 1 && lba < disk_sectors - 2
               && fread(disk + (size_t)lba * SECTOR, 1024, 1, from) == 1)
        {
        }

        fclose(from);
    }

    start(run_base, base);
    keep();
    struct trial trial = {.name = "the disk to begin with", .whole = "+OPL"};
    if (said->wrong[0] == '\0')
    {
        looked(&trial, "as made", NULL);
    }

    if (said->wrong[0] != '\0')
    {
        printf("WRONG the disk to begin with: %s\n", said->wrong);
        exit(1);
    }

    games_there = said->games;
}

// Runs a job that must end done.
static void whole_job(const struct job *job)
{
    start(run_job, job);
    keep();
    if (said->began != 0 || said->state != OPLREC_DONE || said->wrong[0] != '\0')
    {
        printf("WRONG the job before the trial: begins %d, %s, why %d, status %d %s\n", said->began, state_names[said->state],
               said->why, said->status, said->wrong);
        exit(1);
    }
}

// --- A write refused ---

// What lies at a sector, for a row; places is the list as it is now.
static const char *what_at(u32 lba, char *text, size_t size)
{
    for (int i = 0; i < place_count; i++)
    {
        const struct place *place = &places[i];
        const u8 *super = sector_at((u64)place->first + SUPER);
        u32 log = place->first + word(super + 24) * ZONE_SECTORS;
        if (lba < place->first || lba - place->first >= place->sectors)
        {
            continue;
        }

        const char *what = lba == place->first            ? "header"
                           : place->first == 0            ? "log of the list"
                           : lba - place->first < SUPER   ? "room for a program"
                           : lba == place->first + SUPER  ? "superblock"
                           : word(super) != 0x50465300    ? "inside"
                           : lba < log                    ? "bitmap"
                           : lba < log + half(super + 30) * ZONE_SECTORS ? "log"
                                                          : "files";
        snprintf(text, size, "%s's %s", place->type == 0 ? "free room" : place->name, what);
        return text;
    }

    snprintf(text, size, "past the list");
    return text;
}

// Where something is wrong: what is left of OPL's files all the same.
static void tell_found(const struct trial *trial, const struct look *look)
{
    start(run_look, look);
    keep();
    row(trial->number, "  there %s is %s, OPL finds: %s", trial->whole, said->lost ? "LOST" : "whole",
        said->wrong[0] == '\0' ? "all its files" : said->wrong);
}

// others: whether something else is written in __common before the next Connect settles the job, or after it.
static void after_refusal(const struct trial *trial, const struct job *refused, int others)
{
    told[worker].runs++;
    start(run_job, refused);
    keep();
    char end[120];
    char at[60];
    char bad[200];
    snprintf(end, sizeof(end), "begins %d, %s, why %d, removed %d", said->began, state_names[said->state], said->why,
             said->removed);
    u32 lba = said->refused;
    int status = said->status;
    int gone = refused->what == MOVE && said->began == 0 && said->state != OPLREC_DONE && said->removed;
    if (ends(trial, "the job"))
    {
        return;
    }

    // A sector that stays bad where a partition's header lies: the disk is read as before all the same, by a new start too.
    int header = refuse_for_good && lba % (128 * MIB_SECTORS) == 0 && said->refused_sectors == 2;
    refuse_write = refuse_from_switch = 0;
    if (header)
    {
        refused_lba = lba;
        refused_sectors = 2;
        start(run_look, &(struct look){.whole = trial->whole, .half_changed = 1});
        keep();
        if (ends(trial, "with a header's sector still bad"))
        {
            return;
        }

        // Asked for again, as people do, while the disk still waits with the first one's partition.
        if (refused->what == MOVE && status == LOADOUT_HDD_CHANGE_HELD)
        {
            struct job again = *refused;
            again.id = "twice";
            start(run_job, &again);
            keep();
            gone |= said->began == 0 && said->state != OPLREC_DONE && said->removed;
            row(trial->number, "  asked again: begins %d, %s, why %d, status %d, removed %d", said->began, state_names[said->state],
                said->why, said->status, said->removed);
        }
    }

    refuse_for_good = 0;
    struct look look = {.whole = trial->whole};
    start(run_look, &look);
    keep();
    char found[sizeof(said->wrong)];
    strcpy(found, said->wrong);
    check_list();
    snprintf(bad, sizeof(bad), "at %s: %s", what_at(lba, at, sizeof(at)), end);
    strcpy(said->wrong, found);
    if (ends(trial, bad))
    {
        // What a list that isn't whole does to the next partition made, once Loadout's repair had its go.
        if (strstr(found, " list") != NULL)
        {
            char from[40];
            snprintf(from, sizeof(from), "%s", said->opl);
            start(run_repair, NULL);
            keep();
            int repaired = said->began;
            int list = said->state;
            struct job next = {.what = MOVE, .id = "next", .from = from, .to = "+OPL4"};
            start(run_job, &next);
            keep();
            int began = said->began;
            int state = said->state;
            start(run_look, &look);
            keep();
            row(trial->number, "  then a repair answers %d (list %d), a move begins %d, %s, +OPL4 %d, %d of %d games; OPL uses %s; %s",
                repaired, list, began, state_names[state], said->listed[3], said->games, games_there, said->opl, said->wrong);
        }

        return;
    }

    char uses[40];
    snprintf(uses, sizeof(uses), "%s", said->opl);
    const char *now = now_names[said->now];
    int waits = unsettled();
    check_raw(trial->whole);
    const char *raw = said->wrong[0] != '\0' ? ", the disk not clean" : "";

    // What isn't clean shows once something else is written there.
    char when[280];
    snprintf(when, sizeof(when), "%s, [%s]%s; %s", bad, now, raw,
             others ? "then other files in __common, and the settle" : "then the settle, and other files in __common");
    for (int step = 0; step < 2; step++)
    {
        if (step == !others)
        {
            start(run_others, NULL);
            keep();
            if (ends(trial, when))
            {
                tell_found(trial, &look);
                return;
            }
        }
        else if (waits && !settled(trial, when))
        {
            tell_found(trial, &look);
            return;
        }
    }

    start(run_look, &look);
    keep();
    if (said->wrong[0] == '\0' && strcmp(said->opl, uses) != 0)
    {
        wrong("OPL went from %s to %s", uses, said->opl);
    }

    if (said->lost)
    {
        wrong("%s isn't whole", trial->whole);
    }

    if (gone && said->listed[1] && !there_before[1])
    {
        wrong("+OPL2 is there, and was said to be gone");
    }

    if (!ends(trial, when))
    {
        row(trial->number, "%s; OPL uses %s, [%s]%s; whole at the end, [%s], +OPL2 %d, +OPL3 %d", end, uses, now, raw,
            now_names[said->now], said->listed[1], said->listed[2]);
    }
}

// The writes from the rename on that a job has at most.
#define SWITCH_WRITES 12

// Each write of the job refused once, or its sectors for good; or only those from the rename on.
static void refuse_each(const char *name, const struct job *job, const char *whole, int for_good, int from_switch, int others)
{
    start(run_look, &(struct look){0});
    memcpy(there_before, said->listed, sizeof(there_before));
    start(run_job, job);
    int writes = from_switch ? SWITCH_WRITES : noted->writes;
    printf("%s: each of %d writes%s refused %s, other files %s the settle\n", name, writes,
           from_switch ? " from the rename on" : "", for_good ? "for good" : "once", others ? "before" : "after");
    fflush(NULL);
    for (int w = 0; w < workers; w++)
    {
        if (fork() != 0)
        {
            continue;
        }

        own_notes(w);
        for (int i = 1; i <= writes; i++)
        {
            struct trial trial = {.name = name, .number = i, .whole = whole};
            pid_t child = i % workers == w ? fork() : -1;
            if (child == 0)
            {
                refuse_write = i;
                refuse_for_good = for_good;
                refuse_from_switch = from_switch;
                after_refusal(&trial, job, others);
                _exit(0);
            }

            if (child > 0)
            {
                wait_for(child, &trial);
            }
        }

        _exit(0);
    }

    wait_all();
    finish();
}

static void refusals(const char *name, const struct job *job, const char *whole, int for_good, int from_switch)
{
    refuse_each(name, job, whole, for_good, from_switch, 0);
    refuse_each(name, job, whole, for_good, from_switch, 1);
}

// --- The trials ---

static const struct job first_move = {.what = MOVE, .id = "job1", .from = "+OPL", .to = "+OPL2"};
static const struct job second_move = {.what = MOVE, .id = "job2", .from = "+OPL2", .to = "+OPL3"};
static const struct job back = {.what = SWITCH, .id = "job2", .from = "+OPL2", .to = "+OPL"};
static const struct job settle_job = {.what = SETTLE};

static void test_moves(void)
{
    struct trial trial = {.name = "a first move, at the disk's end", .again = 1, .whole = "+OPL"};
    new_disk(&(struct base){0});
    cuts(&trial, &first_move, ALL_CUTS);

    trial.name = "a first move, into a gap";
    new_disk(&(struct base){.gap = 1});
    cuts(&trial, &first_move, ALL_CUTS);

    trial.name = "a move to where an older partition lay, over a record that isn't one";
    trial.older = 1;
    new_disk(&(struct base){.gap = 1, .before = 1, .broken_record = 1});
    cuts(&trial, &first_move, ALL_CUTS);

    trial = (struct trial){.name = "a second move", .again = 1, .whole = "+OPL2"};
    new_disk(&(struct base){0});
    whole_job(&first_move);
    cuts(&trial, &second_move, ALL_CUTS);
}

static void test_switches(void)
{
    struct job on = {.what = SWITCH, .id = "job3", .from = "+OPL", .to = "+OPL2"};
    struct job removal = {.what = REMOVE, .from = "+OPL"};
    new_disk(&(struct base){0});
    whole_job(&first_move);
    cuts(&(struct trial){.name = "a switch back", .again = 1, .whole = "+OPL"}, &back, ALL_CUTS);
    cuts(&(struct trial){.name = "the old partition removed", .again = 1, .whole = "+OPL2"}, &removal, ALL_CUTS);
    whole_job(&back);
    cuts(&(struct trial){.name = "a switch on again", .again = 1, .whole = "+OPL2"}, &on, ALL_CUTS);
}

static void test_ends(void)
{
    static const struct
    {
        const char *name;
        int at, after, gap;
    } cancels[] = {
        {"a move cancelled as its copy begins", OPLMOVE_AT_COPY, 0, 0},
        {"a move cancelled in its copy, in a gap", OPLMOVE_AT_COPY, 9, 1},
        {"a move cancelled in its compare", OPLMOVE_AT_COMPARE, 3, 0},
    };
    for (int i = 0; i < COUNT(cancels); i++)
    {
        struct job job = first_move;
        job.cancel_at = cancels[i].at;
        job.cancel_after = cancels[i].after;
        new_disk(&(struct base){.gap = cancels[i].gap});
        cuts(&(struct trial){.name = cancels[i].name, .again = 1, .whole = "+OPL"}, &job, ALL_CUTS);
    }

    // Shares of the job's changes, the last one just past its rename.
    static const int shares[] = {20, 45, 75, 100};
    for (int i = 0; i < COUNT(shares); i++)
    {
        char name[80];
        new_disk(&(struct base){.gap = i == 1});
        start(run_job, &first_move);
        keep_some(shares[i] == 100 ? said->switched_at : said->switched_at * shares[i] / 100);
        snprintf(name, sizeof(name), "the settle of a move cut at %d of 100 of the way to its switch", shares[i]);
        cuts(&(struct trial){.name = name, .again = 1, .whole = "+OPL"}, &settle_job, ALL_CUTS);
    }
}

static void run_drop(const void *argument);

// --- __common/OPL past the size a rename is safe in ---

#define GROWN 60

static const char *grown_name(int i)
{
    static char path[40];
    snprintf(path, sizeof(path), "OPL/g%03dname.cfg", i);
    return path;
}

static void run_grow(const void *argument)
{
    (void)argument;
    io_mount(NULL, 0, "__common", 1);
    for (int i = 0; i < GROWN; i++)
    {
        write_plain(grown_name(i), "a=1\n");
    }

    io_settle_disk(NULL);
    io_unmount(NULL, 0);
}

// Another program's files, removed again; order: 0 the first one first, 1 the last one first, 2 every other one.
static void run_shrink(const void *argument)
{
    int order = *(const int *)argument;
    char name[OPLMOVE_PATH_BYTES];
    int kind;
    u64 bytes;
    u8 time[8];
    io_mount(NULL, 0, "__common", 1);
    for (int i = 0; i < GROWN; i++)
    {
        io_remove_file(NULL, 0, grown_name(order == 0 ? i : order == 1 ? GROWN - 1 - i : i * 7 % GROWN));
    }

    io_settle_disk(NULL);
    io_unmount(NULL, 0);
    io_mount(NULL, 0, "__common", 0);
    io_first(NULL, 0, "OPL");
    while (io_next(NULL, name, sizeof(name), &kind, &bytes, time) > 0)
    {
        said->steps = strcmp(name, ".") == 0 ? (int)bytes : said->steps;
    }

    io_shut(NULL);
    io_unmount(NULL, 0);
}

static void run_own(const void *argument)
{
    (void)argument;
    io_mount(NULL, 0, "__common", 1);
    write_plain(OPLMOVE_SETTING, "hdd_partition=+OPL\r\n");
    io_settle_disk(NULL);
    io_unmount(NULL, 0);
}

static void test_grown(void)
{
    for (int switched_already = 0; switched_already <= 1; switched_already++)
    {
        new_disk(&(struct base){0});
        start(run_job, &first_move);
        keep_some(switched_already ? said->switched_at : said->switched_at / 2);
        start(run_grow, NULL);
        keep();
        struct trial trial = {.name = switched_already ? "a settle in a folder that grew, after the switch"
                                                       : "a settle in a folder that grew, before the switch",
                              .whole = "+OPL"};
        cuts(&trial, &settle_job, ALL_CUTS);
        start(run_job, &settle_job);
        keep();
        looked(&trial, "after the settle", NULL);
        for (int order = 0; order < 3; order++)
        {
            fflush(NULL);
            if (fork() == 0)
            {
                start(run_shrink, &order);
                keep();
                printf("  its files removed again, order %d: the folder takes %d bytes\n", order, said->steps);
                struct job next = {.what = MOVE, .id = "next", .from = switched_already ? "+OPL2" : "+OPL", .to = "+OPL4"};
                start(run_job, &next);
                keep();
                printf("  a move then begins %d\n", said->began);
                _exit(looked(&trial, "after the files were removed", NULL));
            }

            int status;
            wait(&status);
            failed_all += status != 0;
        }
    }

    // OPL used the new partition, lost its setting and wrote its own: the settle leaves the partition there, with what was saved.
    new_disk(&(struct base){0});
    start(run_job, &first_move);
    keep_some(said->switched_at);
    start(run_save, NULL);
    keep();
    start(run_drop, NULL);
    keep();
    start(run_own, NULL);
    keep();
    start(run_job, &settle_job);
    keep();
    int settle = said->began;
    int removed = said->removed;
    start(run_look, &(struct look){.whole = "+OPL2", .saved = "+OPL2"});
    keep();
    int right = settle == 0 && removed == OPLREC_KEPT && said->listed[1] == 1 && !said->lost && said->wrong[0] == '\0'
                && !unsettled();
    printf("OPL's own setting after its new partition was used: the settle answers %d, removed %d, +OPL2 there %d, whole %d: %s %s\n",
           settle, removed, said->listed[1], !said->lost, right ? "right" : "WRONG", said->wrong);
    failed_all += !right;
}

static void test_two(void)
{
    struct job two = {.what = TWO_MOUNTS, .from = "+OPL", .to = "+OPL2"};
    new_disk(&(struct base){0});
    whole_job(&first_move);
    cuts(&(struct trial){.name = "two mounts written in turn", .whole = "+OPL"}, &two, ALL_CUTS);
}

// How many names __common/OPL may hold before a rename there leaves the old entry.
static void test_names(void)
{
    static const int names[] = {0, 20, 40, 44, 45, 46, 48, 49, 60, 100};
    for (int i = 0; i < COUNT(names); i++)
    {
        new_disk(&(struct base){.names = names[i]});
        for (int job = 0; job < 2; job++)
        {
            struct trial trial = {.name = job == 0 ? "a move" : "a switch back", .number = names[i], .whole = "+OPL"};
            start(run_job, job == 0 ? &first_move : &back);
            keep();
            if (job == 1 && said->began == -ESTALE)
            {
                continue; // the move was refused
            }

            printf("%d names, %s: begins %d, %s, why %d", names[i], trial.name, said->began, state_names[said->state], said->why);
            fflush(NULL);
            told[0].runs++;
            int bad = looked(&trial, "after the job", NULL);
            start(run_others, NULL);
            keep();
            bad |= ends(&trial, "then other files in __common");
            printf("; %s\n", bad ? "WRONG" : "whole, each name once");
        }
    }

    finish();
}

static void test_refused(void)
{
    new_disk(&(struct base){0});
    refusals("a first move", &first_move, "+OPL", 0, 0);
    refusals("a first move", &first_move, "+OPL", 1, 0);
    whole_job(&first_move);
    refusals("a switch back", &back, "+OPL", 0, 0);
    refusals("a switch back", &back, "+OPL", 1, 0);

    new_disk(&(struct base){.gap = 1});
    refusals("a first move, into a gap", &first_move, "+OPL", 0, 0);
    refusals("a first move, into a gap", &first_move, "+OPL", 1, 0);
    start(run_job, &first_move);
    keep_some(said->switched_at * 3 / 4);
    refusals("the settle of a move cut in its copy", &settle_job, "+OPL", 0, 0);
    refusals("the settle of a move cut in its copy", &settle_job, "+OPL", 1, 0);
}

// The rename's own writes go in the order of PFS's 20 buffers, which the files read before it move on.
static void test_refused_switch(void)
{
    for (int more = 0; more < 20; more++)
    {
        char name[60];
        new_disk(&(struct base){.more = more});
        whole_job(&first_move);
        snprintf(name, sizeof(name), "a second move, %d more files", more);
        refusals(name, &second_move, "+OPL2", 0, 1);
        refusals(name, &second_move, "+OPL2", 1, 1);
    }
}

// OPL's setting lost, made by hand, as few refused writes leave it so: the choice of the partition OPL used, cut and refused at each
// of its writes, and made again.
static void run_drop(const void *argument)
{
    (void)argument;
    io_mount(NULL, 0, "__common", 1);
    iomanX_remove(path_at(0, OPLMOVE_SETTING));
    io_settle_disk(NULL);
    io_unmount(NULL, 0);
}

static void run_garbage(const void *argument)
{
    (void)argument;
    io_mount(NULL, 0, "__common", 1);
    write_plain(OPLMOVE_SETTING, "id=x\n");
    io_settle_disk(NULL);
    io_unmount(NULL, 0);
}

// The setting is lost. state: 0 another text on room of its own, 1 on room that counts as free, 2 the file is gone
static void by_hand(int state, int cut_job)
{
    static u8 was[70000];
    char name[80];
    if (cut_job)
    {
        start(run_job, cut_job == 1 ? &back : &second_move);
        keep_some(cut_job == 1 ? said->switched_at - 1 : said->switched_at * 3 / 4);
    }

    start(run_drop, NULL);
    keep();
    check_list();
    const struct place *place = place_of("__common");
    u32 zones = place->sectors / ZONE_SECTORS;
    for (u32 i = 0; i < zones; i++)
    {
        was[i] = (u8)marked_used(place, i);
    }

    if (state < 2)
    {
        start(run_garbage, NULL);
        keep();
    }

    int freed = 0;
    for (u32 i = 0; state == 1 && i < zones; i++)
    {
        if (marked_used(place, i) && !was[i])
        {
            u8 *map = disk + ((size_t)place->first + SUPER + ZONE_SECTORS + i / 4096) * SECTOR;
            map[i % 4096 / 8] &= (u8)~(1 << i % 8);
            freed++;
        }
    }

    snprintf(name, sizeof(name), "lost by hand, %d, after job %d, %d zones freed", state, cut_job, freed);
    struct trial trial = {.name = name, .whole = "+OPL"};
    start(run_job, &lost_job);
    keep();
    if (said->began != 1)
    {
        printf("WRONG %s: lost %d\n", name, said->began);
        failed_all++;
        return;
    }

    choosing = 1;
    cuts(&trial, &choice, ALL_CUTS);
    // Each write of the choice refused, then the choice again.
    start(run_job, &choice);
    int writes = noted->writes;
    for (int for_good = 0; for_good < 2; for_good++)
    {
        for (int i = 1; i <= writes; i++)
        {
            fflush(NULL);
            pid_t child = fork();
            if (child == 0)
            {
                refuse_write = i;
                refuse_for_good = for_good;
                start(run_job, &choice);
                keep();
                refuse_write = refuse_for_good = 0;
                said->wrong[0] = '\0';
                trial.number = 1000 * for_good + i;
                told[0].failed = 0;
                after_choice(&trial);
                _exit(told[0].failed > 0);
            }

            int status;
            waitpid(child, &status, 0);
            refused_runs++;
            refused_wrong += status != 0;
        }
    }

    printf("  refused: %d runs, %d wrong\n", refused_runs, refused_wrong);
    choosing = 0;
    refused_runs = refused_wrong = 0;
}

static void test_lost(void)
{
    for (int i = 0; i < 9; i++)
    {
        new_disk(&(struct base){0});
        whole_job(&first_move);
        by_hand(i % 3, i / 3);
    }
}

// conf_hdd.cfg's sectors can't be read at the start after a cut in the copy, and after one just past the rename.
// The one sector of a partition that begins with these bytes, or 0 without one, or with more.
static u32 sector_of(const char *partition, const void *bytes, u32 length)
{
    u32 found = 0;
    int count = 0;
    check_list();
    const struct place *place = place_of(partition);
    for (u32 lba = place->first; lba < place->first + place->sectors; lba++)
    {
        if (memcmp(disk + (size_t)lba * SECTOR, bytes, length) == 0)
        {
            found = lba;
            count++;
        }
    }

    return count == 1 ? found : 0;
}

static void run_tail(const void *argument)
{
    io_mount(NULL, 0, "+OPL", 1);
    write_file(0, argument);
    io_settle_disk(NULL);
    io_unmount(NULL, 0);
}

// The last sector of one of OPL's files can't be read. PFS answers a second read of it with a buffer that was never filled, so a
// job that asks twice copies and compares that.
static void test_sector(void)
{
    static const u32 sizes[] = {300, 512, 16384 + 64, 16384 + 300, 16384 + 511, 32768, 32768 + 65, 40000, 262144, 262144 + 300, 262144 + 16384 + 64,
                                1048576 + 3 * 16384 + 200};
    for (int i = 0; i < COUNT(sizes); i++)
    {
        u8 bytes[SECTOR];
        new_disk(&(struct base){0});
        small_files(0);
        file(0, sizes[i], "ART/tail.png");
        const struct file *tail = &files[file_count - 1];
        start(run_tail, tail);
        keep();
        u32 last = (tail->size - 1) / SECTOR * SECTOR;
        bytes_of(tail, last, bytes, tail->size - last);
        unreadable_lba = sector_of("+OPL", bytes, tail->size - last);
        unreadable_sectors = 1;
        start(run_job, &first_move);
        keep();
        int state = said->state;
        int why = said->why;
        int status = said->status;
        int gone = said->removed;
        unreadable_sectors = 0;
        start(run_look, &(struct look){.whole = "+OPL"});
        keep();
        int right = unreadable_lba != 0 && state == OPLREC_FAILED && why == OPLMOVE_WHY_READ && status == -EIO && gone == 1
                    && said->wrong[0] == '\0' && strcmp(said->opl, "+OPL") == 0 && said->listed[1] == 0;
        printf("%u bytes, the last sector unreadable: %s, why %d, status %d, removed %d; OPL uses %s: %s %s\n", sizes[i],
               state_names[state], why, status, gone, said->opl, right ? "right" : "WRONG", said->wrong);
        failed_all += !right;
    }
}

// The texts beside each other in __common/OPL, one at a time on a sector that can't be read: an error, not a file that is empty.
static void unreadable_texts(void)
{
    new_disk(&(struct base){0});
    start(run_job, &first_move);
    keep_some(said->switched_at / 2);
    start(run_look, &(struct look){.whole = "+OPL"});
    keep();
    int half = said->listed[1] == 1 && unsettled();
    check_raw("+OPL");
    half = half && said->setting_lba != 0;
    unreadable_lba = said->setting_lba;
    unreadable_sectors = 1;
    start(run_job, &lost_job);
    keep();
    int lost = said->began;
    static const char record[] = "id=job1\njob=";
    unreadable_lba = sector_of("__common", record, sizeof(record) - 1);
    int found = unreadable_lba != 0;
    start(run_job, &(struct job){.what = MOVE, .id = "job2", .from = "+OPL", .to = "+OPL3"});
    keep();
    int began = said->began;
    start(run_job, &settle_job);
    keep();
    int settle = said->began;
    unreadable_sectors = 0;
    start(run_look, &(struct look){.whole = "+OPL"});
    keep();
    int right = half && found && lost == -EIO && began == -EIO && settle == -EIO && said->wrong[0] == '\0' && said->listed[1] == 1
                && said->listed[2] == 0 && unsettled();
    printf("a cut move, its setting unreadable: lost answers %d; its record (found %d): a new move %d, the settle %d; read again: [%s], "
           "+OPL2 there: %d, +OPL3: %d: %s %s\n",
           lost, found, began, settle, now_names[said->now], said->listed[1], said->listed[2], right ? "right" : "WRONG", said->wrong);
    failed_all += !right;
}

static void test_unreadable(void)
{
    unreadable_texts();
    for (int i = 0; i < 4; i++)
    {
        int switched_already = i / 2;
        int inode = i % 2;
        struct look look = {.whole = "+OPL2"};
        struct job stay = {.what = SWITCH, .id = "job9", .from = "+OPL2", .to = "+OPL2"};
        stay.from = stay.to = switched_already ? "+OPL3" : "+OPL2";
        new_disk(&(struct base){0});
        whole_job(&first_move);
        start(run_job, &second_move);
        keep_some(switched_already ? said->switched_at : said->switched_at / 2);
        start(run_look, &look);
        keep();
        const char *now = now_names[said->now];
        check_raw(look.whole);
        unreadable_lba = inode ? said->setting_inode : said->setting_lba;
        unreadable_sectors = 2;
        start(run_job, &settle_job);
        keep();
        int settle = said->began;
        start(run_job, &stay);
        keep();
        int stays = said->began;
        int right = unreadable_lba != 0 && settle == -EIO && stays == -EACCES;
        unreadable_sectors = 0;
        start(run_look, &look);
        keep();
        right = right && said->wrong[0] == '\0' && said->listed[2] == 1 && unsettled();
        printf("the setting's %s unreadable, [%s]: the settle answers %d, a job %d; read again: [%s], +OPL3 there: %d: %s %s\n",
               inode ? "inode" : "bytes", now, settle, stays, now_names[said->now], said->listed[2], right ? "right" : "WRONG",
               said->wrong);
        failed_all += !right;
    }
}

static void test_full(void)
{
    new_disk(&(struct base){.full = 1});
    spread = 12;
    cuts(&(struct trial){.name = "a move of a nearly full partition", .whole = "+OPL"}, &first_move, ALL_CUTS);
    spread = 0;
}

// A disk with the partition list of a file: where the new partition lies on it, and that one past a fence is refused.
static void test_layout(const char *headers, u32 gib)
{
    static const u32 sizes[] = {512, 1024, 2048, 4096, 8192};
    for (int i = 0; i < 2 * COUNT(sizes); i++)
    {
        struct job job = first_move;
        job.mib = sizes[i / 2];
        new_disk(&(struct base){.sectors = gib * 1024 * MIB_SECTORS, .headers = headers, .full = 1});
        fence = i % 2 == 1 ? 128ull * 1024 * MIB_SECTORS : 0;
        start(run_job, &job);
        keep();
        printf("%u MB, %s: begins %d, %s, why %d, status %d, removed %d", job.mib, fence != 0 ? "ends by 128 GiB" : "no fence",
               said->began, state_names[said->state], said->why, said->status, said->removed);
        struct trial trial = {.name = "a layout", .number = (int)job.mib, .whole = "+OPL"};
        fflush(NULL);
        told[0].runs++;
        int bad = looked(&trial, "after the job", NULL);
        const struct place *made = place_of("+OPL2");
        if (made != NULL)
        {
            printf("; +OPL2 from %.2f to %.2f GiB", made->first / 2097152.0, ((double)made->first + made->sectors) / 2097152.0);
        }

        printf("; OPL uses %s: %s\n", said->opl, bad ? "WRONG" : "whole");
    }

    fence = 0;
    finish();
}

int main(int argc, char **argv)
{
    static const struct
    {
        const char *name;
        void (*run)(void);
    } tests[] = {
        {"moves", test_moves},       {"switches", test_switches}, {"ends", test_ends},
        {"two", test_two},           {"names", test_names},       {"refused", test_refused},
        {"switch", test_refused_switch}, {"unreadable", test_unreadable}, {"full", test_full}, {"lost", test_lost},
        {"grown", test_grown},       {"sector", test_sector},
    };
    setvbuf(stdout, NULL, _IOLBF, 0);
    loud = getenv("LOUD") != NULL;
    workers = getenv("WORKERS") != NULL ? atoi(getenv("WORKERS")) : workers;
    told = shared(sizeof(*told) * (size_t)workers);
    own_notes(0);
    if (argc == 4 && strcmp(argv[1], "layout") == 0)
    {
        test_layout(argv[2], (u32)atoi(argv[3]));
        printf("%d wrong\n", failed_all);
        return failed_all > 0;
    }

    for (int i = 0; i < COUNT(tests); i++)
    {
        if (argc == 2 && strcmp(argv[1], tests[i].name) == 0)
        {
            tests[i].run();
            printf("%s: %d wrong\n", tests[i].name, failed_all);
            return failed_all > 0;
        }
    }

    fprintf(stderr, "oplmove_disk layout <headers> <GiB>, or one of:");
    for (int i = 0; i < COUNT(tests); i++)
    {
        fprintf(stderr, " %s", tests[i].name);
    }

    fprintf(stderr, "\n");
    return 2;
}
