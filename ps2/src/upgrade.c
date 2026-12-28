// Starting an ELF from memory has no POSIX form, so this file calls ps2sdk's
// ELF loader directly. The file is saved with POSIX calls, which reach USB
// drives and the hard disk's mounted partition through fileXio.
//
// The way back's rules and the start path's forms are pure functions, built for the PC too (tests/upgrade_test.c);
// the rest runs on the PS2 alone.

#include "upgrade.h"

#include "config.h"
#include "modules.h"

#include <errno.h>
#include <stdio.h>
#include <string.h>
#include <strings.h>

#ifdef _EE
#include "files.h"
#include "paths_internal.h"
#include "work.h"

#include <delaythread.h>
#include <elf-loader.h>
#include <elf_loader_common.h>
#include <fcntl.h>
#include <iopcontrol.h>
#include <kernel.h>
#include <loadfile.h>
#include <malloc.h>
#include <sifrpc.h>
#include <timer.h>
#include <unistd.h>
#endif

#define TAG_ARGUMENT "--run-tag="
#define PATH_BYTES UPGRADE_PATH_BYTES

static char start_path[PATH_BYTES];
// argv[0] as this copy was given it, which upgrade_start_settle leaves as it is: the copies this one starts get it.
static char launch_path[PATH_BYTES];
static char start_tag[UPGRADE_TAG_BYTES];
// Whether upgrade_start_settle has found the start path or its converted form, after which it looks no more.
static int start_settled;
// RESTARTED_ARGUMENT and MOVED_ARGUMENT as this copy got them.
static int start_restarted;
static int start_moved;

#ifdef _EE
// The EE timer's count when this copy started (upgrade_init), from which the way back keeps its time.
static u64 started_at;
#endif

void upgrade_init(int argc, char *argv[])
{
    memset(start_path, 0, sizeof(start_path));
    memset(launch_path, 0, sizeof(launch_path));
    memset(start_tag, 0, sizeof(start_tag));
    start_settled = 0;
    start_restarted = 0;
    start_moved = 0;
#ifdef _EE
    started_at = GetTimerSystemTime();
#endif
    if (argc >= 1 && argv[0] != NULL)
    {
        snprintf(start_path, sizeof(start_path), "%s", argv[0]);
        memcpy(launch_path, start_path, sizeof(launch_path));
    }

    for (int i = 1; i < argc; i++)
    {
        if (argv[i] != NULL && strncmp(argv[i], TAG_ARGUMENT, strlen(TAG_ARGUMENT)) == 0)
        {
            const char *tag = argv[i] + strlen(TAG_ARGUMENT);
            memcpy(start_tag, tag, strnlen(tag, sizeof(start_tag)));
        }

        start_restarted |= argv[i] != NULL && strcmp(argv[i], RESTARTED_ARGUMENT) == 0;
        start_moved |= argv[i] != NULL && strcmp(argv[i], MOVED_ARGUMENT) == 0;
    }
}

enum upgrade_started upgrade_started_by(const char *argv0, const char *tag, int restarted)
{
    if (tag != NULL && tag[0] != '\0')
    {
        return UPGRADE_STARTED_TAG;
    }

    if (restarted)
    {
        return UPGRADE_STARTED_RESTARTED;
    }

    char partition[40];
    char inner[PATH_BYTES];
    if (argv0 == NULL || !config_split_hdd_path(argv0, partition, sizeof(partition), inner, sizeof(inner)))
    {
        return UPGRADE_STARTED_UNKNOWN;
    }

    // What stands between the partition and the path: wLaunchELF's starts have no colon there.
    const char *form = argv0 + strlen("hdd0:") + strlen(partition);
    return strncmp(form, ":pfs:/", 6) == 0                      ? UPGRADE_STARTED_LAUNCHER
           : strncmp(form, ":pfs0:", 6) == 0 && form[6] != '/' ? UPGRADE_STARTED_OPL
                                                                : UPGRADE_STARTED_UNKNOWN;
}

const char *upgrade_started_word(enum upgrade_started started)
{
    static const char *const words[] = {"unknown", "tag", "restarted", "opl", "launcher"};
    return words[started];
}

enum upgrade_started upgrade_started_now(void)
{
    return upgrade_started_by(launch_path, start_tag, start_restarted);
}

int upgrade_moved(void)
{
    return start_moved;
}

int upgrade_arguments(const char *tag, int moved, char *text, char *arguments[UPGRADE_ARGUMENTS])
{
    int count = 0;
    if (tag != NULL && tag[0] != '\0')
    {
        snprintf(text, UPGRADE_ARGUMENT_BYTES, TAG_ARGUMENT "%.*s", UPGRADE_TAG_BYTES, tag);
        arguments[count++] = text;
    }
    else
    {
        arguments[count++] = RESTARTED_ARGUMENT;
    }

    if (moved)
    {
        arguments[count++] = MOVED_ARGUMENT;
    }

    return count;
}

int upgrade_is_bay(const char *path)
{
    static const char name[] = "loadout-bay.elf";
    size_t length = strlen(path);
    size_t bare = sizeof(name) - 1;
    return length > bare && strcasecmp(path + length - bare, name) == 0
           && (path[length - bare - 1] == '/' || path[length - bare - 1] == ':');
}

int upgrade_restart_last(int (*way_back_end)(void), int (*leaving)(void))
{
    // The way back would start the saved copy beside this start, or not find its time over: it stands down first.
    if (way_back_end() < 0)
    {
        return -EBUSY;
    }

    // Leave may have been chosen while the file was read, or just now: the PS2 goes to its menu then, as its screen says.
    return leaving() ? -EINTR : 0;
}

int upgrade_restart_place(const char *path, const char *partition, struct upgrade_start *start)
{
    char from[40];
    char inner[PATH_BYTES];
    char there[PATH_BYTES * 2];
    memset(start, 0, sizeof(*start));
    if (!config_split_hdd_path(path, from, sizeof(from), inner, sizeof(inner)))
    {
        return -EINVAL;
    }

    snprintf(there, sizeof(there), "hdd0:%s:pfs:/%s", partition, inner);
    return upgrade_start_place(there, start);
}

const char *upgrade_tag(void)
{
    return start_tag;
}

const char *upgrade_start_path(void)
{
    return start_path;
}

const char *upgrade_launch_path(void)
{
    return launch_path;
}

int upgrade_saved_places(struct upgrade_start *read, struct upgrade_start *run)
{
    // Read by the path that opens; started with the one given, which a saved Loadout Bay older than 0.12.0-dev.262 opens.
    int status = upgrade_start_place(start_path, read);
    if (status == 0)
    {
        status = upgrade_start_place(launch_path, run);
    }

    if (status < 0)
    {
        memset(read, 0, sizeof(*read));
        memset(run, 0, sizeof(*run));
    }

    return status;
}

int upgrade_start_settle(int (*exists)(const char *path))
{
    char converted[PATH_BYTES];
    if (start_settled || config_stick_utf8(start_path, converted, sizeof(converted)) != 1)
    {
        return 0;
    }

    if (exists(start_path))
    {
        start_settled = 1;
        return 0;
    }

    if (!exists(converted))
    {
        return 0;
    }

    memcpy(start_path, converted, sizeof(start_path));
    start_settled = 1;
    return 1;
}

// A remove's status where nothing there is as good as removed.
static int removed(int status)
{
    return status == -ENOENT ? 0 : status;
}

int upgrade_replace(const struct upgrade_files *files, const char *elf_path)
{
    char part[PATH_BYTES + 8];
    char backup[PATH_BYTES + 8];
    snprintf(part, sizeof(part), "%s.part", elf_path);
    snprintf(backup, sizeof(backup), "%s.bak", elf_path);
    // Both may go below, so neither may be on the file's own chain: freeing it would leave the Loadout Bay the stick
    // starts on free clusters, for the next write to take.
    int status = files->twin_busy == NULL ? 0 : files->twin_busy(part);
    if (status == 0 && files->twin_busy != NULL)
    {
        status = files->twin_busy(backup);
    }

    // After a save cut between its renames the .bak is the only Loadout Bay left: it goes only where the file itself is
    // there to take its place.
    int there = status < 0 ? status : files->there(elf_path);
    status = there < 0 ? there : removed(files->remove(part));
    if (status < 0)
    {
        return status;
    }

    status = files->write(part);
    if (status == -ENOSPC && there)
    {
        // The older .bak goes only where its room is what the new file lacks. A look that fails, as with the stick out, is its
        // own error, never no room.
        files->remove(part);
        int fits = files->fits_without(backup);
        if (fits == 1)
        {
            files->remove(backup);
            status = files->write(part);
        }

        status = fits < 0 ? fits : status;
    }

    if (status == 0)
    {
        status = files->check(part);
    }

    if (status == 0 && there)
    {
        status = removed(files->remove(backup));
        status = status < 0 ? status : files->rename(elf_path, backup);
    }

    if (status < 0)
    {
        files->remove(part);
        return status;
    }

    status = files->rename(part, elf_path);
    if (status < 0 && there)
    {
        // Put the old file back under its name; the new one stays as .part.
        files->rename(backup, elf_path);
    }

    return status;
}

int upgrade_save_place(const char *elf_path, const struct upgrade_files *base, int (*stick_twin_busy)(const char *path),
                       struct upgrade_files *files, char *partition, size_t partition_size, char *path, size_t path_size)
{
    *files = *base;
    files->twin_busy = NULL;
    char inner[PATH_BYTES];
    int written;
    int place;
    if (config_split_hdd_path(elf_path, partition, partition_size, inner, sizeof(inner)))
    {
        written = snprintf(path, path_size, "pfs0:%s", inner);
        place = 1;
    }
    else if (strncmp(elf_path, "mass", 4) != 0)
    {
        return -EPERM;
    }
    else
    {
        // On the stick a rename cut short can leave the file and its .part or .bak on one cluster chain.
        files->twin_busy = stick_twin_busy;
        written = snprintf(path, path_size, "%s", elf_path);
        place = 0;
    }

    return written < 0 || (size_t)written >= path_size ? -ENAMETOOLONG : place;
}

// --- The way back's rules ---

// Whether path starts with the device name, in any case, then a unit's digits or none, then a colon.
static int device_is(const char *path, const char *name)
{
    size_t length = strlen(name);
    if (strncasecmp(path, name, length) != 0)
    {
        return 0;
    }

    const char *rest = path + length;
    return rest[strspn(rest, "0123456789")] == ':';
}

// Whether the way back starts the file at path: only places whose file is the same at every start and is read without
// harm, not pfs0:, which reads whatever partition is mounted then, nor a disc or the BIOS.
static int way_back_place(const char *path)
{
    struct upgrade_start start;
    if (upgrade_start_place(path, &start) < 0)
    {
        return 0;
    }

    return start.partition[0] != '\0' || device_is(path, "mc") || modules_from_stick(path) || device_is(path, "host");
}

enum upgrade_way_back upgrade_way_back_first(const char *tag, const char *path)
{
    return tag != NULL && tag[0] != '\0' && way_back_place(path) ? UPGRADE_WAY_BACK_WATCHING : UPGRADE_WAY_BACK_OFF;
}

int upgrade_way_back_early(const char *path)
{
    // A memory card reads at 45 to 70 KB/s: the saved copy's seconds there would hold the new copy's network up.
    return way_back_place(path) && !device_is(path, "mc");
}

int upgrade_way_back_read_after(const char *path)
{
    if (!upgrade_way_back_early(path))
    {
        return UPGRADE_READ_LATER;
    }

    // A place read as the copy starts is a partition, the stick or host: (way_back_place).
    struct upgrade_start start;
    upgrade_start_place(path, &start);
    return start.partition[0] != '\0' ? MODULES_DISK : modules_from_stick(path) ? MODULES_USB : UPGRADE_READ_FIRST;
}

enum upgrade_way_back upgrade_way_back_after(enum upgrade_way_back state, unsigned seconds, unsigned request_seconds)
{
    if (state == UPGRADE_WAY_BACK_WATCHING && seconds >= UPGRADE_WAY_BACK_SECONDS)
    {
        return UPGRADE_WAY_BACK_STARTING;
    }

    return state == UPGRADE_WAY_BACK_GUARDING && request_seconds >= UPGRADE_WATCHDOG_SECONDS ? UPGRADE_WAY_BACK_STARTING
                                                                                             : state;
}

enum upgrade_way_back upgrade_way_back_ready(enum upgrade_way_back state, unsigned starting_seconds)
{
    return state == UPGRADE_WAY_BACK_STARTING && starting_seconds < UPGRADE_WAY_BACK_START_SECONDS ? UPGRADE_WAY_BACK_STARTING
                                                                                                  : UPGRADE_WAY_BACK_OFF;
}

enum upgrade_way_back upgrade_way_back_greeted(enum upgrade_way_back state, int held, unsigned starting_seconds)
{
    switch (state)
    {
    case UPGRADE_WAY_BACK_WATCHING:
        return held ? UPGRADE_WAY_BACK_GUARDING : UPGRADE_WAY_BACK_OFF;
    case UPGRADE_WAY_BACK_STARTING:
        return upgrade_way_back_ready(state, starting_seconds);
    default:
        return state;
    }
}

enum upgrade_way_back upgrade_way_back_ended(enum upgrade_way_back state, unsigned starting_seconds)
{
    return state == UPGRADE_WAY_BACK_STARTING ? upgrade_way_back_ready(state, starting_seconds) : UPGRADE_WAY_BACK_OFF;
}

unsigned upgrade_request_seconds(unsigned since, unsigned seconds)
{
    // since is the start's seconds plus 1: seconds + 1 - since, and never a time from a mark later than now.
    return since == 0 || since - 1 > seconds ? 0 : seconds - (since - 1);
}

unsigned upgrade_request_stamp(unsigned since, unsigned seconds)
{
    return since == 0 ? 0 : seconds + 1;
}

int upgrade_start_place(const char *path, struct upgrade_start *start)
{
    memset(start, 0, sizeof(*start));
    if (path == NULL || path[0] == '\0')
    {
        return -EINVAL;
    }

    char inner[PATH_BYTES];
    int fits;
    if (config_split_hdd_path(path, start->partition, sizeof(start->partition), inner, sizeof(inner)))
    {
        int file = snprintf(start->file, sizeof(start->file), "pfs:/%s", inner);
        int device = snprintf(start->device, sizeof(start->device), "hdd0:%s:", start->partition);
        fits = file >= 0 && (size_t)file < sizeof(start->file) && device >= 0 && (size_t)device < sizeof(start->device);
    }
    else
    {
        // A path on the hard disk in no form above would open a partition raw, which is never an ELF to start.
        int file = device_is(path, "hdd") ? -1 : snprintf(start->file, sizeof(start->file), "%s", path);
        fits = file >= 0 && (size_t)file < sizeof(start->file);
    }

    if (!fits)
    {
        memset(start, 0, sizeof(*start));
        return -EINVAL;
    }

    return 0;
}

#ifdef _EE

#define READ_BACK_BYTES (64 * 1024)

static u8 *elf;
static u32 elf_size;
static u32 elf_received;
static char pending_tag[UPGRADE_TAG_BYTES + 1];
static int pending;
static elf_loader_execinfo_t execinfo;
static u8 read_back[READ_BACK_BYTES] __attribute__((aligned(64)));

static void way_back_saved(void);

static int tag_character(char c)
{
    return (c >= '0' && c <= '9') || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '-';
}


int upgrade_begin(u32 size)
{
    free(elf);
    elf = NULL;
    elf_size = elf_received = 0;
    pending = 0;
    if (size == 0 || size > UPGRADE_MAX_BYTES)
    {
        return -EINVAL;
    }

    elf = memalign(64, size);
    if (elf == NULL)
    {
        return -ENOMEM;
    }

    elf_size = size;
    return 0;
}

int upgrade_data(u32 offset, const u8 *data, u32 length)
{
    if (elf == NULL)
    {
        return -ENOENT;
    }

    if (offset != elf_received || length == 0 || length > elf_size - elf_received)
    {
        return -EINVAL;
    }

    memcpy(elf + offset, data, length);
    elf_received += length;
    return 0;
}

// The whole ELF is here, and ps2sdk's loader can place its segments.
static int check_elf(void)
{
    if (elf == NULL)
    {
        return -ENOENT;
    }

    if (elf_received != elf_size)
    {
        return -EINVAL;
    }

    return elf_loader_is_elf_valid_for_loading(elf, elf_size) == 0 ? 0 : -ENOEXEC;
}

static int prepare_arguments(void)
{
    char argument[sizeof(TAG_ARGUMENT) + UPGRADE_TAG_BYTES];
    snprintf(argument, sizeof(argument), TAG_ARGUMENT "%s", pending_tag);
    char *arguments[] = {argument};
    return elf_loader_exec_elf_prepare_arginfo(&execinfo, launch_path, NULL, 1, arguments);
}

int upgrade_prepare_run(const u8 *tag)
{
    int status = check_elf();
    if (status < 0)
    {
        return status;
    }

    memset(pending_tag, 0, sizeof(pending_tag));
    for (int i = 0; i < UPGRADE_TAG_BYTES && tag[i] != '\0'; i++)
    {
        if (!tag_character((char)tag[i]))
        {
            return -EINVAL;
        }

        pending_tag[i] = (char)tag[i];
    }

    if (pending_tag[0] == '\0' || launch_path[0] == '\0')
    {
        return -EINVAL;
    }

    // The loader has room for 256 bytes of path and arguments: a longer path is told now, as nobody listens in upgrade_run.
    if (prepare_arguments() < 0)
    {
        return -ENAMETOOLONG;
    }

    pending = 1;
    return 0;
}

int upgrade_run_pending(void)
{
    return pending;
}

// Resets the IOP and starts an ELF prepared in memory, as ps2sdk's LoadELFFromFile does once it has read its file. The
// reset also stops the network adapter's driver writing frames into memory that the new ELF takes. No file is read, so
// nothing here waits on fileXio. Returns only when the ELF can't be started, after the reset.
static void reset_and_start(elf_loader_execinfo_t *info)
{
    while (!SifIopReset(NULL, 0))
    {
    }
    while (!SifIopSync())
    {
    }
    sceSifInitRpc(0);
    SifLoadFileInit();
    SifLoadModule("rom0:SIO2MAN", 0, NULL);
    SifLoadModule("rom0:MCMAN", 0, NULL);
    SifLoadModule("rom0:MCSERV", 0, NULL);
    SifLoadFileExit();
    sceSifExitRpc();
    elf_loader_exec_elf(info);
}

void upgrade_run(void)
{
    pending = 0;
    if (elf_loader_exec_elf_prepare_loadinfo(&execinfo, elf, elf_size) < 0 || prepare_arguments() < 0)
    {
        return;
    }

    reset_and_start(&execinfo);
}

// Each call's errno is the driver's own number, on the USB stick FatFs's: paths_error and those beside it tell what it means.

static int write_file(const char *path)
{
    int fd = open(path, O_WRONLY | O_CREAT | O_TRUNC, 0666);
    if (fd < 0)
    {
        return paths_made_error(path, -errno);
    }

    // A short write is a full device or a failed one: the partition's free room tells, or the stick's close.
    int written = (int)write(fd, elf, elf_size);
    int status = written < 0                    ? paths_error(path, -errno)
                 : (u32)written == elf_size     ? 0
                 : strncmp(path, "pfs", 3) == 0 ? files_short_write(elf_size - (u32)written)
                                                : -ENOSPC;
    status = paths_closed(status, close(fd) < 0 ? paths_error(path, -errno) : 0);
    // On the disk before it is read back, and before any name changes.
    return status == 0 && strncmp(path, "pfs", 3) == 0 ? files_sync() : status;
}

static int same_as_elf(const char *path)
{
    int fd = open(path, O_RDONLY);
    if (fd < 0)
    {
        return paths_error(path, -errno);
    }

    int status = 0;
    for (u32 offset = 0; offset < elf_size && status == 0;)
    {
        u32 wanted = elf_size - offset < READ_BACK_BYTES ? elf_size - offset : READ_BACK_BYTES;
        int got = (int)read(fd, read_back, wanted);
        status = got < 0                                                              ? paths_error(path, -errno)
                 : (u32)got != wanted || memcmp(read_back, elf + offset, wanted) != 0 ? -EIO
                                                                                      : 0;
        offset += wanted;
    }

    close(fd);
    return status;
}

static int rename_file(const char *from, const char *to)
{
    return rename(from, to) < 0 ? paths_made_error(from, -errno) : 0;
}

static int remove_file(const char *path)
{
    return remove(path) < 0 ? paths_removed_error(path, -errno) : 0;
}

static int there_file(const char *path)
{
    int fd = open(path, O_RDONLY);
    if (fd < 0)
    {
        int status = paths_error(path, -errno);
        return status == -ENOENT ? 0 : status;
    }

    close(fd);
    return 1;
}

static int elf_fits_without(const char *path)
{
    return paths_fits_without(path, elf_size);
}

int upgrade_save(void)
{
    int status = check_elf();
    if (status < 0)
    {
        return status;
    }

    // Only the ELF file this copy runs from, on a USB drive or the hard disk: Loadout Bay's own file, where the
    // guard's boot rules don't say Never, so this never writes over a boot file or a driver a launcher loads.
    status = paths_save_allowed(start_path);
    if (status < 0)
    {
        return status;
    }

    static const struct upgrade_files io_files = {write_file, same_as_elf, remove_file, rename_file, NULL, there_file,
                                                  elf_fits_without};
    struct upgrade_files files;
    char partition[40];
    char path[PATH_BYTES + 8];
    int place = upgrade_save_place(start_path, &io_files, paths_stick_twin_busy, &files, partition, sizeof(partition), path,
                                   sizeof(path));
    if (place < 0)
    {
        return place;
    }

    if (place == 1)
    {
        status = files_mount_partition(partition, 1);
        if (status < 0)
        {
            return status;
        }

        status = upgrade_replace(&files, path);
        files_close();
    }
    else
    {
        status = upgrade_replace(&files, path);
    }

    // The saved file is this copy now: the way back would start the old one, undoing the update.
    if (status == 0)
    {
        way_back_saved();
    }

    return status;
}

// --- The way back ---

// Its state (enum upgrade_way_back): set by upgrade_way_back_start before the thread runs, then changed only under
// way_back_lock. OFF is final, so it may be read without the lock.
static volatile int way_back = UPGRADE_WAY_BACK_OFF;
static int way_back_lock = -1;
static u8 way_back_stack[16 * 1024] __attribute__((aligned(16)));
extern void *_gp;
// The saved copy, read and prepared to start (read_saved): its loadable bytes, NULL when none is held. Set under the lock
// by upgrade_way_back_read, or by the thread itself for a memory card's copy; freed by the thread alone, as it ends once
// the way back is off for good, so a saved Loadout Bay holds no memory for it.
static void *saved_copy;
static elf_loader_execinfo_t saved_start;
// The seconds since the copy's start at which the way back began to start the saved copy.
static unsigned starting_at;
// The request open (upgrade_request_begin): the seconds at its start or at its last progress (upgrade_progress) plus 1, 0
// for none. One word, which only the main thread writes and the thread reads whole without the lock.
static volatile unsigned request_since;

static unsigned seconds_since_start(void)
{
    return (unsigned)((GetTimerSystemTime() - started_at) / kBUSCLK);
}

// Reads the ELF at read's place, with ps2sdk's loader, and prepares its start in info, its argv[0] run's place, with these
// arguments. 0 with *copy, or a negative status with nothing kept and nothing mounted.
static int read_start(const struct upgrade_start *read, const struct upgrade_start *run, int count, char *arguments[],
                      elf_loader_execinfo_t *info, void **copy)
{
    *copy = NULL;
    int status = 0;
    int mounted = read->partition[0] != '\0';
    if (mounted)
    {
        // An OPL app on the hard disk: its partition is mounted at pfs0:, which "pfs:" names.
        status = files_mount_partition(read->partition, 0);
        mounted = status == 0;
    }

    elf_loader_reader_info_stdio_resultbuf_t buffer;
    memset(&buffer, 0, sizeof(buffer));
    if (status == 0)
    {
        status = elf_loader_reader_read_elf_file_stdio(&buffer, read->file, "rb");
    }

    if (mounted)
    {
        files_close();
    }

    if (status == 0)
    {
        status = buffer.m_buf != NULL ? elf_loader_exec_elf_prepare_loadinfo(info, buffer.m_buf, buffer.m_bufsize) : -ENOMEM;
    }

    if (status == 0)
    {
        status = elf_loader_exec_elf_prepare_arginfo(info, run->file, run->device[0] != '\0' ? run->device : NULL, count,
                                                     arguments);
    }

    if (status != 0)
    {
        free(buffer.m_buf);
        return status < 0 ? status : -ENOEXEC;
    }

    *copy = buffer.m_buf;
    return 0;
}

// Reads the saved copy, the file in this copy's argv[0], with ps2sdk's loader, which takes the parts it places in memory
// (under 1 MB; the rest of the file is debug data), and prepares its start with no run tag, but the
// mark that a Loadout Bay started it (RESTARTED_ARGUMENT): from a partition with hdd0:<partition>:pfs:/<path> as its argv[0],
// which reads the same way again. 0 with *copy, or a
// negative status with nothing kept.
static int read_saved(void **copy)
{
    *copy = NULL;
    // Read by the start path settled, started with argv[0] as it was given (upgrade_saved_places).
    struct upgrade_start start;
    struct upgrade_start run;
    char text[UPGRADE_ARGUMENT_BYTES];
    char *arguments[UPGRADE_ARGUMENTS];
    int status = upgrade_saved_places(&start, &run);
    return status < 0 ? status
                      : read_start(&start, &run, upgrade_arguments(NULL, 0, text, arguments), arguments, &saved_start, copy);
}

// Looks at the time once a second: while watching, the copy's own; while guarding, the time since the open request's
// start or last progress. When either is up, it starts the saved copy: the one held, or a memory card's, read first.
// That returns only when it can't be read in time or started, and then this copy stays as it is. Should the IOP never
// come back from its reset, this thread waits for it for good above every other (reset_and_start's SifIopSync): the IOP
// is gone then, and the EE with it, until the PS2 is switched off.
static void way_back_thread(void *argument)
{
    (void)argument;
    enum upgrade_way_back now = UPGRADE_WAY_BACK_WATCHING;
    while (now == UPGRADE_WAY_BACK_WATCHING || now == UPGRADE_WAY_BACK_GUARDING)
    {
        // DelayThread fails at once without a semaphore or an alarm to wait on: the thread can't keep the time then, so
        // the way back is off for good, rather than count seconds that didn't pass or try again in a loop above main.
        int slept = DelayThread(1000 * 1000);
        WaitSema(way_back_lock);
        unsigned seconds = seconds_since_start();
        way_back = slept != 0 ? UPGRADE_WAY_BACK_OFF
                              : upgrade_way_back_after(way_back, seconds, upgrade_request_seconds(request_since, seconds));
        if (way_back == UPGRADE_WAY_BACK_STARTING)
        {
            starting_at = seconds;
        }

        now = way_back;
        SignalSema(way_back_lock);
    }

    if (now == UPGRADE_WAY_BACK_STARTING)
    {
        // A copy read as this one started is held; a memory card's is read now, a greeting, a speed test run, a settings
        // save and Exit waiting meanwhile, for at most UPGRADE_WAY_BACK_START_SECONDS. A place read as this copy started
        // holds none when that read failed or never ended: nothing to start then.
        int ready = saved_copy != NULL || (!upgrade_way_back_early(start_path) && read_saved(&saved_copy) == 0);
        WaitSema(way_back_lock);
        way_back = ready ? upgrade_way_back_ready(way_back, seconds_since_start() - starting_at) : UPGRADE_WAY_BACK_OFF;
        now = way_back;
        SignalSema(way_back_lock);
        if (now == UPGRADE_WAY_BACK_STARTING)
        {
            reset_and_start(&saved_start);
            WaitSema(way_back_lock);
            way_back = UPGRADE_WAY_BACK_OFF;
            SignalSema(way_back_lock);
        }
    }

    // Off for good: nothing will start the saved copy any more.
    free(saved_copy);
    saved_copy = NULL;
    ExitDeleteThread();
}

void upgrade_way_back_start(void)
{
    if (upgrade_way_back_first(start_tag, start_path) != UPGRADE_WAY_BACK_WATCHING)
    {
        return;
    }

    // ps2sdk's InitThread runs main at priority 1, below its own thread at 0. Were main at 0, it steps down to 1 first,
    // so this thread is always above it: a main thread that never stops can't hold the way back up either.
    ee_thread_status_t self;
    ReferThreadStatus(GetThreadId(), &self);
    int priority = self.current_priority;
    if (priority < 1)
    {
        ChangeThreadPriority(GetThreadId(), 1);
        priority = 1;
    }

    ee_sema_t sema = {.init_count = 1, .max_count = 1};
    way_back_lock = CreateSema(&sema);
    ee_thread_t thread = {
        .func = way_back_thread,
        .stack = way_back_stack,
        .stack_size = sizeof(way_back_stack),
        .gp_reg = &_gp,
        .initial_priority = priority - 1,
    };
    way_back = UPGRADE_WAY_BACK_WATCHING;
    int id = way_back_lock >= 0 ? CreateThread(&thread) : -1;
    if (id < 0 || StartThread(id, NULL) < 0)
    {
        // Without its thread there is no way back, as before there was one.
        way_back = UPGRADE_WAY_BACK_OFF;
    }
}

void upgrade_way_back_read(void (*wait)(const char *start_path))
{
    if (way_back != UPGRADE_WAY_BACK_WATCHING || !upgrade_way_back_early(start_path))
    {
        return;
    }

    if (wait != NULL)
    {
        wait(start_path);
    }

    void *copy;
    int status = read_saved(&copy);
    WaitSema(way_back_lock);
    if (way_back == UPGRADE_WAY_BACK_WATCHING && status == 0)
    {
        saved_copy = copy;
        copy = NULL;
    }
    else if (way_back == UPGRADE_WAY_BACK_WATCHING)
    {
        // A saved copy that can't be read or checked now isn't started later either: never worse than no way back.
        way_back = UPGRADE_WAY_BACK_OFF;
    }

    SignalSema(way_back_lock);
    // Not held: read when the way back had turned off meanwhile, or nothing.
    free(copy);
}

// A greeting (greeting), or ELF_SAVE's save or Exit: 0, or -EBUSY while the saved copy starts.
static int way_back_change(int greeting)
{
    if (way_back == UPGRADE_WAY_BACK_OFF)
    {
        return 0;
    }

    WaitSema(way_back_lock);
    unsigned starting = seconds_since_start() - starting_at;
    way_back = greeting ? upgrade_way_back_greeted(way_back, saved_copy != NULL, starting)
                        : upgrade_way_back_ended(way_back, starting);
    int status = way_back == UPGRADE_WAY_BACK_STARTING ? -EBUSY : 0;
    SignalSema(way_back_lock);
    return status;
}

int upgrade_way_back_greet(void)
{
    return way_back_change(1);
}

int upgrade_way_back_end(void)
{
    return way_back_change(0);
}

// The way back's thread sees it off within a second, and frees the saved copy.
static void way_back_saved(void)
{
    way_back_change(0);
}

void upgrade_request_begin(void)
{
    if (way_back != UPGRADE_WAY_BACK_OFF)
    {
        request_since = seconds_since_start() + 1;
    }
}

void upgrade_request_end(void)
{
    request_since = 0;
}

void upgrade_progress(void)
{
    unsigned since = request_since;
    if (since != 0)
    {
        request_since = upgrade_request_stamp(since, seconds_since_start());
    }
}

int upgrade_restart_from(const char *partition, const char *tag)
{
    struct upgrade_start start;
    char text[UPGRADE_ARGUMENT_BYTES];
    char *arguments[UPGRADE_ARGUMENTS];
    void *copy;
    int status = upgrade_restart_place(launch_path, partition, &start);
    if (status == 0)
    {
        status = read_start(&start, &start, upgrade_arguments(tag, 1, text, arguments), arguments, &execinfo, &copy);
    }

    if (status < 0)
    {
        return status;
    }

    status = upgrade_restart_last(upgrade_way_back_end, work_leaving);
    if (status < 0)
    {
        free(copy);
        return status;
    }

    reset_and_start(&execinfo);
    return 1;
}

int upgrade_start_file(const char *path)
{
    struct upgrade_start start;
    int status = upgrade_start_place(path, &start);
    if (status < 0)
    {
        return status;
    }

    char text[UPGRADE_ARGUMENT_BYTES];
    char *arguments[UPGRADE_ARGUMENTS];
    int count = upgrade_is_bay(path) ? upgrade_arguments(NULL, 0, text, arguments) : 0;
    // ps2sdk's loader reads the whole file and checks it before it resets the IOP, and returns before then when it can't.
    if (start.partition[0] == '\0')
    {
        status = LoadELFFromFile(start.file, count, count > 0 ? arguments : NULL);
        return status < 0 ? status : -ENOEXEC;
    }

    // An OPL app on the hard disk: its partition is mounted at pfs0:, which "pfs:" names, and the ELF gets the partition
    // in its argv[0] as OPL gives it.
    status = files_mount_partition(start.partition, 0);
    if (status == 0)
    {
        status = LoadELFFromFileWithPartition(start.file, start.device, count, count > 0 ? arguments : NULL);
        files_close();
    }

    return status < 0 ? status : -ENOEXEC;
}

#endif
