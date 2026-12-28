// Tests of the partition files.c keeps mounted between commands, built for the PC: `make -C ps2 test`. fileXio is one PFS
// partition in memory that keeps its first error, as ps2sdk's does (libpfs cache.c's lastError, pfs_fio.c's
// pfsFioCheckForLastError): from then on each open, listing, stat and read there fails with it, until it is unmounted.

#define NEWLIB_PORT_AWARE

#include "files.h"

#include "config.h"
#include "guard.h"
#include "install.h"
#include "opljob.h"
#include "ui.h"

#include <errno.h>
#include <stdio.h>
#include <string.h>

#include <fileXio_rpc.h>
#include <io_common.h>
#include <iox_stat.h>

static int failures;

static void expect(const char *name, int got, int expected)
{
    if (got != expected)
    {
        printf("FAIL %s: %d, expected %d\n", name, got, expected);
        failures++;
    }
}

// --- The disk ---

enum bad
{
    GOOD,
    BAD_BYTES, // a sector of its bytes, from 100 on: the read fails, and nothing is kept
    BAD_BLOCKS, // its block list's second part: the same, and PFS keeps the error
    BAD_ENTRY,  // its inode's place is outside the partition, on the main part: -ENXIO, kept
    BAD_START,  // the same near its start: -EINVAL, kept
    BAD_LIST,   // its block list points outside the partition: a read comes short, and -ENXIO is kept
    BAD_WAY     // a folder on its way can't be read: the open says -ENOENT, and the error is kept
};

static const struct
{
    const char *path;
    enum bad bad;
} disk_files[] = {
    {"pfs0:/VMC/a.bin", BAD_BLOCKS}, {"pfs0:/VMC/b.bin", GOOD}, {"pfs0:/c.txt", BAD_BYTES}, {"pfs0:CFG/one.cfg", BAD_BLOCKS}, {"pfs0:CFG/two.cfg", GOOD},
    {"pfs0:/VMC/entry.bin", BAD_ENTRY}, {"pfs0:/VMC/start.bin", BAD_START}, {"pfs0:/lost/x.bin", BAD_WAY}, {"pfs0:/VMC/blocks.bin", BAD_LIST},
};
#define FILE_BYTES 300
#define DISK_FILES (sizeof(disk_files) / sizeof(disk_files[0]))

static int is_mounted;
static int has_common; // __common mounts
static int writing;    // the last mount's way
static int unsettled;
static int looks;
static const char *going = ""; // the partition a settle would remove
static int going_status;        // the error where the disk can't tell
static int asked;
static int last_error;
static int mounts;
static int busy_unmounts;
static int stats;
static struct
{
    int open;
    int file; // -1 for a folder
    int at;
} slots[4];

static int kept(int status)
{
    return last_error != 0 ? last_error : status;
}

static int slot_for(int file)
{
    for (int i = 0; i < 4; i++)
    {
        if (!slots[i].open)
        {
            slots[i].open = 1;
            slots[i].file = file;
            slots[i].at = 0;
            return i;
        }
    }

    return -EMFILE;
}

static int find(const char *path)
{
    for (size_t i = 0; i < DISK_FILES; i++)
    {
        if (strcmp(disk_files[i].path, path) == 0)
        {
            return (int)i;
        }
    }

    return -ENOENT;
}

int fileXioMount(const char *mountpoint, const char *blockdev, int flag)
{
    (void)mountpoint;
    writing = flag == FIO_MT_RDWR;
    if (is_mounted)
    {
        return -EBUSY;
    }

    if (strcmp(blockdev, "hdd0:__common") == 0 && !has_common)
    {
        return -ENOENT;
    }

    is_mounted = 1;
    last_error = 0;
    mounts++;
    return 0;
}

int fileXioUmount(const char *mountpoint)
{
    (void)mountpoint;
    for (int i = 0; i < 4; i++)
    {
        if (slots[i].open)
        {
            busy_unmounts++;
            return -EBUSY;
        }
    }

    is_mounted = 0;
    return 0;
}

const struct oplmove_io *opljob_io(void)
{
    return NULL;
}

int oplmove_unsettled(const struct oplmove_io *io)
{
    (void)io;
    expect("nothing mounted for the look", is_mounted, 0);
    looks++;
    return unsettled;
}

int oplmove_would_remove(const struct oplmove_io *io, char *name)
{
    (void)io;
    expect("nothing mounted as it is asked", is_mounted, 0);
    asked++;
    strcpy(name, going);
    return going_status < 0 ? going_status : name[0] != '\0';
}

int fileXioOpen(const char *source, int flags, ...)
{
    (void)flags;
    int file = is_mounted ? kept(find(source)) : -ENODEV;
    enum bad bad = file < 0 ? GOOD : disk_files[file].bad;
    if (bad == BAD_ENTRY || bad == BAD_START || bad == BAD_WAY)
    {
        last_error = bad == BAD_ENTRY ? -ENXIO : bad == BAD_START ? -EINVAL : -EIO;
        return bad == BAD_WAY ? -ENOENT : last_error;
    }

    return file < 0 ? file : slot_for(file);
}

int fileXioClose(int fd)
{
    slots[fd].open = 0;
    return 0;
}

int fileXioLseek(int fd, int offset, int whence)
{
    slots[fd].at = whence == SEEK_END ? FILE_BYTES + offset : offset;
    return slots[fd].at;
}

// fileXio reads a file in pieces, and gives the bytes before the one that failed with no error.
int fileXioRead(int fd, void *buf, int size)
{
    enum bad bad = disk_files[slots[fd].file].bad;
    int end = bad == GOOD ? FILE_BYTES : 100;
    int left = end - slots[fd].at;
    int count = size < left ? size : left > 0 ? left : 0;
    if ((bad == BAD_BLOCKS || bad == BAD_LIST) && slots[fd].at + size > end)
    {
        last_error = bad == BAD_LIST ? -ENXIO : -EIO;
    }

    memset(buf, 1, (size_t)count);
    slots[fd].at += count;
    return count;
}

int fileXioGetStat(const char *name, iox_stat_t *stat)
{
    memset(stat, 0, sizeof(*stat));
    int file = !is_mounted ? -ENODEV : strcmp(name, "pfs0:/") == 0 ? 0 : find(name);
    stats++;
    stat->size = FILE_BYTES;
    return kept(file < 0 ? file : 0);
}

int fileXioDopen(const char *name)
{
    (void)name;
    int status = is_mounted ? kept(0) : -ENODEV;
    return status < 0 ? status : slot_for(-1);
}

int fileXioDclose(int fd)
{
    return fileXioClose(fd);
}

// A folder whose first entry has an inode that can't be read.
int fileXioDread(int fd, iox_dirent_t *dirent)
{
    (void)fd;
    (void)dirent;
    last_error = -EIO;
    return kept(0);
}

int fileXioSync(const char *devname, int flag)
{
    (void)devname;
    (void)flag;
    return 0;
}

// What files.c calls besides, none of it reached here.
int fileXioWrite(int fd, const void *buf, int size) { (void)fd; (void)buf; return size; }
int fileXioMkdir(const char *pathname, int mode) { (void)pathname; (void)mode; return 0; }
int fileXioRemove(const char *pathname) { (void)pathname; return 0; }
int fileXioRename(const char *source, const char *dest) { (void)source; (void)dest; return 0; }
int fileXioDevctl(const char *name, int cmd, void *arg, unsigned int arglen, void *buf, unsigned int buflen)
{
    (void)name; (void)cmd; (void)arg; (void)arglen; (void)buf; (void)buflen;
    return 0;
}
int fileXioIoctl2(int fd, int command, void *arg, unsigned int arglen, void *buf, unsigned int buflen)
{
    (void)fd; (void)command; (void)arg; (void)arglen; (void)buf; (void)buflen;
    return 0;
}
int install_busy(void) { return 0; }
int config_opl_partition(const char *text, size_t length, char *name, size_t size)
{
    (void)text; (void)length; (void)name; (void)size;
    return -ENOENT;
}
int guard_partition_exact(const char *partition) { return partition[0] != '\0'; }
void ui_set_opl_space(enum ui_opl state, unsigned long long free_bytes, unsigned long long total_bytes)
{
    (void)state; (void)free_bytes; (void)total_bytes;
}

// --- The commands, as paths.c and browse.c make them ---

static int read_at(const char *path, int offset)
{
    static u8 bytes[FILE_BYTES + 1];
    int status = files_mount_partition("+OPL2", 0);
    int fd = status < 0 ? status : fileXioOpen(path, 0);
    if (fd < 0)
    {
        return fd;
    }

    fileXioLseek(fd, offset, SEEK_SET);
    int got = fileXioRead(fd, bytes, sizeof(bytes));
    fileXioClose(fd);
    return got;
}

static int list_root(void)
{
    int status = files_mount_partition("+OPL2", 0);
    int dir = status < 0 ? status : fileXioDopen("pfs0:/");
    if (dir < 0)
    {
        return dir;
    }

    iox_dirent_t entry;
    status = fileXioDread(dir, &entry);
    fileXioDclose(dir);
    return status;
}

static void fresh(void)
{
    files_close();
    mounts = 0;
}

int main(void)
{
    // The fake is as ps2fs: after a folder that fails, a good file fails too.
    fresh();
    expect("a bad folder fails", list_root(), -EIO);
    expect("then a good file fails too", read_at("pfs0:/VMC/b.bin", 0), -EIO);

    // The next command mounts afresh, once.
    fresh();
    expect("a bad folder fails again", list_root(), -EIO);
    files_after_error(-EIO);
    expect("the good file reads after it", read_at("pfs0:/VMC/b.bin", 0), FILE_BYTES);
    expect("and again", read_at("pfs0:/VMC/b.bin", 0), FILE_BYTES);
    expect("on one mount more", mounts, 2);

    // An error that isn't the disk's, but kept all the same: whatever the command answered, the partition says it.
    static const struct
    {
        const char *path;
        int status;
    } others[] = {{"pfs0:/VMC/entry.bin", -ENXIO}, {"pfs0:/VMC/start.bin", -EINVAL}, {"pfs0:/lost/x.bin", -ENOENT}};
    for (int i = 0; i < 3; i++)
    {
        fresh();
        expect(others[i].path, read_at(others[i].path, 0), others[i].status);
        expect("its error is kept", files_error_kept(others[i].status), 1);
        files_after_error(others[i].status);
        expect("the good file reads after it", read_at("pfs0:/VMC/b.bin", 0), FILE_BYTES);
        expect("on one mount more", mounts, 2);
    }

    fresh();
    expect("a card with a wrong list comes short", read_at("pfs0:/VMC/blocks.bin", 0), 100);
    files_after_short_read();
    expect("the next one reads whole after it", read_at("pfs0:/VMC/b.bin", 0), FILE_BYTES);

    // The same statuses for a request that was wrong, or of a file that isn't there, keep nothing, and cost no mount; one that went
    // well isn't asked about.
    fresh();
    expect("a good file", read_at("pfs0:/VMC/b.bin", 0), FILE_BYTES);
    stats = 0;
    files_after_error(0);
    expect("nothing is asked", stats, 0);
    expect("no file of that name", read_at("pfs0:/VMC/none", 0), -ENOENT);
    files_after_error(-ENOENT);
    files_after_error(-EINVAL);
    files_after_error(-ENXIO);
    files_after_error(-ENOSPC);
    expect("nothing is kept", files_error_kept(-EINVAL), 0);
    expect("its partition stays mounted", read_at("pfs0:/VMC/b.bin", 0), FILE_BYTES);
    expect("on the same mount", mounts, 1);

    // A block list's error, hidden behind the bytes before it.
    fresh();
    expect("a card comes short", read_at("pfs0:/VMC/a.bin", 0), 100);
    files_after_short_read();
    expect("the next one reads whole", read_at("pfs0:/VMC/b.bin", 0), FILE_BYTES);
    expect("on a fresh mount", mounts, 2);

    // A bad sector of a file's bytes, and a file's end, keep nothing in the mount.
    fresh();
    expect("a file with a bad sector comes short", read_at("pfs0:/c.txt", 0), 100);
    files_after_short_read();
    expect("a good file's end", read_at("pfs0:/VMC/b.bin", 200), 100);
    files_after_short_read();
    expect("the mount stays", (expect("a file after them", read_at("pfs0:/VMC/b.bin", 0), FILE_BYTES), mounts), 1);

    // OPL's own files, which FILE_READ reads itself.
    fresh();
    static u8 bytes[FILE_BYTES + 1];
    expect("one of OPL's files comes short", files_read(FILES_FOLDER_CFG, "one.cfg", 0, sizeof(bytes), bytes), 100);
    expect("the next one reads whole", files_read(FILES_FOLDER_CFG, "two.cfg", 0, sizeof(bytes), bytes), FILE_BYTES);
    expect("on a fresh mount of OPL's", mounts, 2);

    // Nothing mounted: nothing to do.
    fresh();
    stats = 0;
    files_after_error(-EIO);
    files_after_error(-EINVAL);
    files_after_short_read();
    expect("nothing was mounted", mounts, 0);
    expect("nor asked", stats, 0);
    expect("nothing was open at an unmount", busy_unmounts, 0);

    // __common, to be written only once OPL's last change is settled; read as ever.
    fresh();
    has_common = 1;
    unsettled = 1;
    expect("not to be written", files_mount_partition("__common", 1), -EBUSY);
    expect("nothing mounted", is_mounted, 0);
    expect("to be read", files_mount_partition("__common", 0), 0);
    expect("not from there either", files_mount_partition("__common", 1), -EBUSY);
    expect("another", files_mount_partition("+MEDIA", 1), 0);
    expect("two looks", looks, 2);
    // A delete takes no room there, so it goes on. What is written next is asked about all the same.
    int looked = looks;
    expect("a delete", files_mount_partition("__common", FILES_DELETE), 0);
    expect("asks nothing", looks, looked);
    expect("but not to be written after it", files_mount_partition("__common", 1), -EBUSY);
    unsettled = 0;
    expect("settled", files_mount_partition("__common", 1), 0);
    expect("written", writing, 1);
    expect("again", files_mount_partition("__common", 1), 0);
    expect("on the same mount, with no look more", looks, 4);
    expect("a delete there too", files_mount_partition("__common", FILES_DELETE), 0);
    expect("and written again", files_mount_partition("__common", 1), 0);
    expect("still on it", looks, 4);
    has_common = 0;

    // The partition the settle would remove, not to be written before it. What only reads or deletes asks nothing.
    fresh();
    files_forget();
    asked = 0;
    going = "+OPL2";
    expect("the new one read", files_mount_partition("+OPL2", FILES_READ), 0);
    expect("a delete in it", files_mount_partition("+OPL2", FILES_DELETE), 0);
    expect("mounted for it", writing, 1);
    expect("nothing asked", asked, 0);
    expect("not to be written after it", files_mount_partition("+OPL2", FILES_WRITE), -EBUSY);
    expect("nothing mounted", is_mounted, 0);
    expect("nor after a read", files_mount_partition("+OPL2", FILES_READ) | files_mount_partition("+OPL2", FILES_WRITE), -EBUSY);
    expect("another", files_mount_partition("+MEDIA", FILES_WRITE), 0);
    expect("one its name begins", files_mount_partition("+OPL", FILES_WRITE), 0);
    expect("asked once", asked, 1);
    // A job, which may have settled it, ends the connection's files first.
    files_close();
    going = "";
    files_forget();
    expect("settled, it is written", files_mount_partition("+OPL2", FILES_WRITE), 0);
    expect("and read and written by turns", files_mount_partition("+OPL2", FILES_READ) | files_mount_partition("+OPL2", FILES_WRITE), 0);
    expect("asked once more", asked, 2);
    // Where the disk can't tell it lets go, and asks again.
    fresh();
    files_forget();
    going_status = -EIO;
    expect("a disk that can't tell", files_mount_partition("+OPL2", FILES_WRITE), 0);
    files_close();
    going = "+OPL2";
    going_status = 0;
    expect("and one that can", files_mount_partition("+OPL2", FILES_WRITE), -EBUSY);
    expect("asked each time", asked, 4);

    printf("mount: %d failure(s)\n", failures);
    return failures != 0;
}
