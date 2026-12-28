// Mounting and PFS file access have no POSIX form here, so this file calls fileXio directly.
#define NEWLIB_PORT_AWARE

#include "files.h"

#include <ctype.h>
#include <errno.h>
#include <stdio.h>
#include <string.h>

static int valid_name(const char *name)
{
    size_t length = strnlen(name, FILES_NAME_MAX + 1);
    if (length == 0 || length > FILES_NAME_MAX || strcmp(name, ".") == 0 || strcmp(name, "..") == 0)
    {
        return 0;
    }

    for (size_t i = 0; i < length; i++)
    {
        unsigned char c = (unsigned char)name[i];
        if (!isalnum(c) && c != '_' && c != '.' && c != '-')
        {
            return 0;
        }
    }

    return 1;
}

int files_page(files_next next, void *context, u32 first, u8 *out, u32 *total, u32 *count)
{
    *total = 0;
    *count = 0;
    char name[FILES_NAME_BYTES + 1];
    int regular = 0;
    u32 size = 0;
    int status;
    while ((status = next(context, name, sizeof(name), &regular, &size)) > 0)
    {
        if (!regular || !valid_name(name))
        {
            continue;
        }

        if (*total >= first && *count < FILES_LIST_PAGE)
        {
            u8 *slot = out + *count * FILES_ENTRY_BYTES;
            memset(slot, 0, FILES_ENTRY_BYTES);
            memcpy(slot, name, strlen(name));
            for (int i = 0; i < 4; i++)
            {
                slot[FILES_NAME_BYTES + i] = (u8)(size >> (8 * i));
            }

            (*count)++;
        }

        (*total)++;
    }

    // An error in the middle of the list is never its end.
    return status < 0 ? status : 0;
}

#ifdef _EE

#include "config.h"
#include "guard.h"
#include "install.h"
#include "opljob.h"
#include "ui.h"
#include "wire.h"

#include <hdd-ioctl.h>
#include <io_common.h>
#include <iox_stat.h>
#include <unistd.h>

#include <fileXio_rpc.h>

#define MOUNT_POINT "pfs0:"
#define PARTITION_NAME_MAX 32
#define CONF_HDD_BYTES 512
#define PATH_BYTES 128

// 1 while OPL's partition is mounted, 2 while files_mount_partition's is.
static int mounted;
// The partition files_mount_partition mounted, and how.
static char other[PARTITION_NAME_MAX + 1];
static enum files_mode other_mode;
// The partition a settle would remove (oplmove_would_remove), "" for none, once this connection asked: only a job changes the
// answer to one that holds, and each ends the connection's files first (paths_close).
static int going_known;
static char going[PARTITION_NAME_MAX + 1];
// Where OPL's folders are: "pfs0:" for a partition named +..., else "pfs0:OPL/".
static const char *prefix;
static u8 conf[CONF_HDD_BYTES] __attribute__((aligned(64)));

// The partition OPL keeps its files in, as hddFindOPLPartition finds it, the
// file read as OPL reads it (config_opl_partition). A value with anything but
// letters, digits, '+', '_', '.' or '-' (a ',' starts an hdd0: password, a space
// first is skipped by the disk's driver) is refused with -ENOTDIR: using another
// partition would put files where OPL does not look. A file that names none, or
// whose reading isn't sure, leaves +OPL, OPL's own fallback. So does a __common
// that doesn't mount in two tries: a disk prepared on a PC can have one that was
// never formatted, and OPL falls back there too. met gets what the
// read met (files_opl_read). Only the reads themselves run on the PS2 alone.
static int opl_partition(char *name, struct files_opl_read *met)
{
    memset(met, 0, sizeof(*met));
    strcpy(name, "+OPL");
    met->mount = fileXioMount(MOUNT_POINT, "hdd0:__common", FIO_MT_RDONLY);
    if (met->mount < 0 && met->mount != -ENOENT)
    {
        met->mount = fileXioMount(MOUNT_POINT, "hdd0:__common", FIO_MT_RDONLY);
    }

    if (met->mount < 0)
    {
        return 0;
    }

    int fd = fileXioOpen(MOUNT_POINT "OPL/conf_hdd.cfg", FIO_O_RDONLY);
    int length = fd >= 0 ? fileXioRead(fd, conf, sizeof(conf) - 1) : -1;
    met->open = fd < 0 ? fd : 0;
    if (fd >= 0)
    {
        met->read = length;
        met->size = fileXioLseek(fd, 0, SEEK_END);
        fileXioClose(fd);
    }

    // PFS says of a file that there is none where it couldn't read the way to it. The mount keeps that error.
    iox_stat_t stat;
    if (fileXioGetStat(MOUNT_POINT "/", &stat) < 0)
    {
        met->open = fd < 0 ? -EIO : 0;
        met->read = length = -EIO;
    }

    fileXioUmount(MOUNT_POINT);
    if (fd < 0 || length < 0)
    {
        return 0;
    }

    char value[PARTITION_NAME_MAX + 1];
    met->named = config_opl_partition((const char *)conf, (size_t)length, value, sizeof(value));
    if (met->named == -ENOTDIR)
    {
        return -ENOTDIR;
    }

    if (met->named == 0)
    {
        memcpy(name, value, strlen(value) + 1);
    }

    return 0;
}

// Whether the setting couldn't be read, so +OPL isn't OPL's fallback but no answer: after a move it is the partition OPL left. A
// file longer than conf counts only where the part read names none.
static int setting_unread(const struct files_opl_read *met)
{
    return (met->open < 0 && met->open != -ENOENT) || met->read < 0 || (met->named < 0 && met->read != met->size);
}

static int mount_opl(void)
{
    if (mounted == 1)
    {
        return 0;
    }

    files_close();

    // An install writes through the same driver; files wait until it is over.
    if (install_busy())
    {
        return -EBUSY;
    }

    char partition[PARTITION_NAME_MAX + 1];
    struct files_opl_read met;
    int status = opl_partition(partition, &met);
    status = status == 0 && setting_unread(&met) ? -EIO : status;
    if (status < 0)
    {
        return status;
    }

    char device[48];
    snprintf(device, sizeof(device), "hdd0:%s", partition);
    status = fileXioMount(MOUNT_POINT, device, FIO_MT_RDWR);
    if (status < 0)
    {
        return status;
    }

    prefix = partition[0] == '+' ? MOUNT_POINT : MOUNT_POINT "OPL/";
    mounted = 1;
    return 0;
}

// Mounts OPL's partition and fills path with the folder, or the file in it when name is given.
static int prepare(u32 folder, const char *name, const char *suffix, char *path)
{
    static const char *const folders[] = {"ART", "CFG", "VMC", "APPS/Loadout-Bay"};
    if (folder != FILES_FOLDER_ART && folder != FILES_FOLDER_CFG && folder != FILES_FOLDER_VMC
        && folder != FILES_FOLDER_APP)
    {
        return -EINVAL;
    }

    size_t length = name != NULL ? strlen(name) : 0;
    if (name != NULL
        && (!valid_name(name) || (folder == FILES_FOLDER_VMC && (length < 5 || strcmp(name + length - 4, ".bin") != 0))))
    {
        return -EPERM;
    }

    if (install_busy())
    {
        return -EBUSY;
    }

    int status = mount_opl();
    if (status < 0)
    {
        return status;
    }

    snprintf(path, PATH_BYTES, "%s%s%s%s%s", prefix, folders[folder], name != NULL ? "/" : "", name != NULL ? name : "",
             suffix);
    return 0;
}

// The folder's next entry (files_next), the folder open at context.
static int list_next(void *context, char *name, size_t name_size, int *regular, u32 *size)
{
    iox_dirent_t entry;
    int result = fileXioDread(*(int *)context, &entry);
    if (result <= 0)
    {
        return result;
    }

    // A name too long for a file name's field is one files_page leaves out.
    snprintf(name, name_size, "%s", strlen(entry.name) < name_size ? entry.name : "");
    *regular = FIO_S_ISREG(entry.stat.mode);
    *size = entry.stat.size;
    return 1;
}

int files_list(u32 folder, u32 first, u8 *out, u32 *total, u32 *count)
{
    *total = 0;
    *count = 0;
    char path[PATH_BYTES];
    int status = prepare(folder, NULL, "", path);
    if (status < 0)
    {
        return status;
    }

    int dir = fileXioDopen(path);
    if (dir == -ENOENT)
    {
        // OPL makes its folders when it first runs; until then there are no files.
        return 0;
    }

    if (dir < 0)
    {
        return dir;
    }

    status = files_page(list_next, &dir, first, out, total, count);
    fileXioDclose(dir);
    return status;
}

int files_read(u32 folder, const char *name, u32 offset, u32 length, u8 *out)
{
    if (length > FILES_CHUNK_MAX)
    {
        return -EINVAL;
    }

    char path[PATH_BYTES];
    int status = prepare(folder, name, "", path);
    if (status < 0)
    {
        return status;
    }

    int fd = fileXioOpen(path, FIO_O_RDONLY);
    if (fd < 0)
    {
        return fd;
    }

    status = fileXioLseek(fd, (int)offset, SEEK_SET);
    if (status >= 0)
    {
        status = fileXioRead(fd, out, (int)length);
    }

    fileXioClose(fd);
    if (status >= 0 && (u32)status < length)
    {
        files_after_short_read();
    }

    return status;
}

// A write that fails ends its transfer, as Loadout sends no more chunks of it:
// the .part would only take room in OPL's partition, as half a memory card once did.
static void remove_part(const char *part)
{
    fileXioRemove(part);
    fileXioSync(MOUNT_POINT, FXIO_WAIT);
}

int files_write(u32 folder, const char *name, u32 offset, const u8 *data, u32 length)
{
    if (length == 0 || length > FILES_CHUNK_MAX)
    {
        return -EINVAL;
    }

    char path[PATH_BYTES];
    int status = prepare(folder, name, ".part", path);
    if (status < 0)
    {
        return status;
    }

    // A card may hold saves, so a new one is refused at its first chunk when the name is taken.
    char target[PATH_BYTES];
    iox_stat_t stat;
    if (folder == FILES_FOLDER_VMC && offset == 0 && prepare(folder, name, "", target) == 0
        && fileXioGetStat(target, &stat) >= 0)
    {
        return -EEXIST;
    }

    // OPL makes its folders when it first runs; a new OPL partition may not have them yet.
    char dir[PATH_BYTES];
    prepare(folder, NULL, "", dir);
    if (strcmp(prefix, MOUNT_POINT) != 0)
    {
        fileXioMkdir(MOUNT_POINT "OPL", 0777);
    }

    if (folder == FILES_FOLDER_APP)
    {
        char apps[PATH_BYTES];
        snprintf(apps, sizeof(apps), "%sAPPS", prefix);
        fileXioMkdir(apps, 0777);
    }

    fileXioMkdir(dir, 0777);

    int fd = fileXioOpen(path, FIO_O_WRONLY | FIO_O_CREAT | (offset == 0 ? FIO_O_TRUNC : 0), 0666);
    if (fd < 0)
    {
        remove_part(path);
        return fd;
    }

    // Chunks come in order, so a gap or an overlap means one went missing.
    int size = fileXioLseek(fd, 0, SEEK_END);
    status = size < 0 ? size : (u32)size != offset ? -EINVAL : fileXioWrite(fd, (void *)data, (int)length);
    fileXioClose(fd);
    status = status < 0 ? status : (u32)status == length ? 0 : files_short_write(length - (u32)status);
    if (status < 0)
    {
        remove_part(path);
    }

    return status;
}

int files_commit(u32 folder, const char *name, u32 size)
{
    char part[PATH_BYTES];
    char path[PATH_BYTES];
    int status = prepare(folder, name, ".part", part);
    if (status == 0)
    {
        status = prepare(folder, name, "", path);
    }

    if (status < 0)
    {
        return status;
    }

    iox_stat_t stat;
    status = fileXioGetStat(part, &stat);
    if (status < 0)
    {
        return status;
    }

    if (stat.size != size)
    {
        remove_part(part);
        return -EPIPE;
    }

    // A card may hold saves: replacing one takes a FILE_DELETE first.
    if (folder == FILES_FOLDER_VMC && fileXioGetStat(path, &stat) >= 0)
    {
        fileXioRemove(part);
        fileXioSync(MOUNT_POINT, FXIO_WAIT);
        return -EEXIST;
    }

    // The old one goes first; until then it stays whole. PFS would rename over it, but its driver doesn't mark the old
    // entry's sector as changed when the new entry lands in another one (pfsFioRename), so both could stay in the folder.
    status = fileXioRemove(path);
    if (status < 0 && status != -ENOENT)
    {
        return status;
    }

    status = fileXioRename(part, path);
    fileXioSync(MOUNT_POINT, FXIO_WAIT);
    return status;
}

int files_delete(u32 folder, const char *name)
{
    char path[PATH_BYTES];
    int status = prepare(folder, name, "", path);
    if (status < 0)
    {
        return status;
    }

    status = fileXioRemove(path);
    fileXioSync(MOUNT_POINT, FXIO_WAIT);
    return status;
}

// OPL's hddGetFileBlockInfo reads the inode's count of block runs from the
// disk; ps2sdk's PFS driver hands the same count out in the stat's private_3.
int files_runs(u32 folder, const char *name, u32 *runs)
{
    char path[PATH_BYTES];
    int status = prepare(folder, name, "", path);
    if (status < 0)
    {
        return status;
    }

    iox_stat_t stat;
    status = fileXioGetStat(path, &stat);
    if (status < 0)
    {
        return status;
    }

    *runs = stat.private_3;
    return 0;
}

int files_mounted_zones(u32 *zone_bytes, u32 *free_zones)
{
    int zone = fileXioDevctl(MOUNT_POINT, PDIOC_ZONESZ, NULL, 0, NULL, 0);
    int zones = fileXioDevctl(MOUNT_POINT, PDIOC_ZONEFREE, NULL, 0, NULL, 0);
    if (zone < 0 || zones < 0)
    {
        return zone < 0 ? zone : zones;
    }

    *zone_bytes = (u32)zone;
    *free_zones = (u32)zones;
    return 0;
}

int files_short_write(u32 left)
{
    u32 zone = 0;
    u32 zones = 0;
    int status = files_mounted_zones(&zone, &zones);
    return status == 0 && (u64)zone * zones < left ? -ENOSPC : -EIO;
}

// PFS counts its space in zones: the free ones times the zone size, as wLaunchELF reads it.
static int mounted_space(u64 *free_bytes)
{
    u32 zone = 0;
    u32 zones = 0;
    int status = files_mounted_zones(&zone, &zones);
    *free_bytes = (u64)zone * (u64)zones;
    return status;
}

int files_space(u64 *free_bytes)
{
    *free_bytes = 0;
    if (install_busy())
    {
        return -EBUSY;
    }

    int status = mount_opl();
    if (status < 0)
    {
        return status;
    }

    return mounted_space(free_bytes);
}

int files_partition_space(const char *partition, u64 *free_bytes)
{
    *free_bytes = 0;
    int status = files_mount_partition(partition, 0);
    if (status < 0)
    {
        return status;
    }

    status = mounted_space(free_bytes);
    files_close();
    return status;
}

int files_sync(void)
{
    return fileXioSync(MOUNT_POINT, FXIO_WAIT);
}

void files_close(void)
{
    if (mounted)
    {
        files_sync();
        fileXioUmount(MOUNT_POINT);
        mounted = 0;
    }
}

int files_error_kept(int status)
{
    iox_stat_t stat;
    return mounted && status < 0 && (status == -EIO || fileXioGetStat(MOUNT_POINT "/", &stat) < 0);
}

void files_after_error(int status)
{
    if (files_error_kept(status))
    {
        files_close();
    }
}

void files_after_short_read(void)
{
    iox_stat_t stat;
    if (mounted && fileXioGetStat(MOUNT_POINT "/", &stat) < 0)
    {
        files_close();
    }
}

// The partition's size from the disk's own partition table: the main part and its
// sub-partitions, in 512-byte sectors, as wLaunchELF's HDD manager counts it.
static int partition_bytes(const char *partition, u64 *bytes)
{
    char device[48];
    snprintf(device, sizeof(device), "hdd0:%s", partition);
    int fd = fileXioOpen(device, FIO_O_RDONLY);
    if (fd < 0)
    {
        return fd;
    }

    *bytes = 0;
    int subs = fileXioIoctl2(fd, HIOCNSUB, NULL, 0, NULL, 0);
    int status = subs < 0 ? subs : 0;
    for (u32 i = 0; status == 0 && i <= (u32)subs; i++)
    {
        // Sector counts come back in an int; the driver's errors are small negative errno values.
        int sectors = fileXioIoctl2(fd, HIOCGETSIZE, &i, sizeof(i), NULL, 0);
        status = sectors < 0 && sectors > -4096 ? sectors : 0;
        *bytes += status == 0 ? (u64)(u32)sectors * 512u : 0;
    }

    fileXioClose(fd);
    return status;
}

void files_show_space(void)
{
    // The partition is opened whole for its size, so nothing of it may be mounted then.
    files_close();
    if (install_busy())
    {
        return;
    }

    char partition[PARTITION_NAME_MAX + 1];
    u64 total = 0;
    u64 free = 0;
    struct files_opl_read met;
    int status = opl_partition(partition, &met);
    if (status == 0)
    {
        status = partition_bytes(partition, &total);
    }

    if (status == -ENOENT)
    {
        ui_set_opl_space(UI_OPL_MISSING, 0, 0);
    }
    else if (status == 0 && files_space(&free) == 0)
    {
        ui_set_opl_space(UI_OPL_KNOWN, free, total);
    }

    files_close();
}

int files_opl_partition(char *name, struct files_opl_read *met)
{
    struct files_opl_read none;
    met = met != NULL ? met : &none;
    memset(met, 0, sizeof(*met));
    // opl_partition mounts __common at pfs0:, so nothing else may be mounted there.
    files_close();
    name[0] = '\0';
    if (install_busy())
    {
        return -EBUSY;
    }

    char partition[PARTITION_NAME_MAX + 1];
    int status = opl_partition(partition, met);
    if (status == 0)
    {
        memcpy(name, partition, sizeof(partition));
    }

    return status;
}

void files_forget(void)
{
    going_known = 0;
}

// Whether a settle would remove the partition, with any file written there now. Asked once a connection: a copy that reads and
// writes there by turns mounts it for each file. Any answer is kept, also that there is no record to go by. Where the record can't
// be read there is none, and no partition to hold: it lets go then, as __common's hold does, and the next mount asks again.
static int will_go(const char *partition)
{
    if (!going_known)
    {
        going_known = oplmove_would_remove(opljob_io(), going) >= 0;
        if (!going_known)
        {
            return 0;
        }
    }

    return strcmp(going, partition) == 0;
}

int files_mount_partition(const char *partition, enum files_mode mode)
{
    // The driver skips a space before a name and ends it at a ',': another partition than the one judged.
    if (!guard_partition_exact(partition))
    {
        return -EINVAL;
    }

    if (install_busy())
    {
        return -EBUSY;
    }

    // The path commands ask for the same partition at each request: it stays mounted between them. A mount for deletes alone
    // isn't one to write by: that asks anew.
    if (mounted == 2 && strcmp(other, partition) == 0
        && (other_mode == mode || (mode == FILES_DELETE && other_mode == FILES_WRITE)))
    {
        return 0;
    }

    files_close();
    // After a write the disk refused, OPL's setting may lie in __common on room that counts as free, which any file written takes.
    // In the new partition of a move that was cut, a file would go with it at the settle.
    if (mode == FILES_WRITE && (strcmp(partition, "__common") == 0 ? oplmove_unsettled(opljob_io()) : will_go(partition)))
    {
        return -EBUSY;
    }

    char device[48];
    snprintf(device, sizeof(device), "hdd0:%s", partition);
    int status = fileXioMount(MOUNT_POINT, device, mode != FILES_READ ? FIO_MT_RDWR : FIO_MT_RDONLY);
    if (status < 0)
    {
        return status;
    }

    // 2 marks a partition other than OPL's, so the next file command mounts OPL's again.
    strcpy(other, partition);
    other_mode = mode;
    mounted = 2;
    return 0;
}

// The text into the file at path, on what is mounted for it, and read back; synced (files_sync) where that is a partition.
static const char *write_and_read(const char *path, const char *text, size_t length, int partition)
{
    FILE *file = fopen(path, "w");
    if (file == NULL)
    {
        return "The drive Loadout Bay started from isn't there.";
    }

    size_t written = fwrite(text, 1, length, file);
    if (fclose(file) != 0 || written != length || (partition && files_sync() < 0))
    {
        return "The file could not be written. Is the drive full?";
    }

    char back[CONFIG_SAVED_BYTES];
    file = fopen(path, "r");
    size_t read = file != NULL ? fread(back, 1, sizeof(back), file) : 0;
    if (file != NULL)
    {
        fclose(file);
    }

    return read == length && memcmp(back, text, length) == 0 ? NULL : "The file did not read back as written.";
}

const char *files_save_settings(const char *partition, const char *path, const char *text, int length)
{
    int mounts = partition[0] != '\0';
    int status = mounts ? files_mount_partition(partition, FILES_WRITE) : 0;
    if (status < 0)
    {
        // Held by an install, or until a change of OPL's partition that was cut is settled.
        return status != -EBUSY  ? "The hard disk partition could not be opened."
               : install_busy() ? "An install is using the hard disk."
                                : "OPL's change isn't over. Connect with Loadout.";
    }

    const char *problem = write_and_read(path, text, (size_t)length, mounts);
    if (mounts)
    {
        files_close();
    }

    return problem;
}

#endif
