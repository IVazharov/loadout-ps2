/*
 * fat_driver.c - USB Mass storage driver for PS2
 *
 * (C) 2004, Marek Olejnik (ole00@post.cz)
 * (C) 2004  Hermes (support for sector sizes from 512 to 4096 bytes)
 * (C) 2004  raipsu (fs_dopen, fs_dclose, fs_dread, fs_getstat implementation)
 *
 * FAT filesystem layer
 *
 * See the file LICENSE included with this distribution for licensing terms.
 */
//---------------------------------------------------------------------------
#include <errno.h>
#include <iomanX.h>
#include <stdio.h>

#include <sysclib.h>
#include <sysmem.h>
#include <thbase.h>
#include <thsemap.h>

#include <bdm.h>

#include <usbhdfsd-common.h>

#include "fs_driver.h"

// Loadout: the volume's room and mark (LOADOUT_FATFS_ROOM, LOADOUT_FATFS_MARK), counted from the FAT's sectors.
#include "diskio.h"
#include "loadout-fatfs.h"

//#define DEBUG  //comment out this line when not debugging
#include "module_debug.h"

fatfs_fs_driver_mount_info fs_driver_mount_info[FF_VOLUMES];

// Loadout: the driver's change count (LOADOUT_FATFS_ROOM's reply): it moves with every call that may change a volume (a
// file opened to write, a write, a seek or a close of such a file, a remove, a folder made, a rename) and with every mount
// and unmount, so a count of free clusters made in steps is kept only when nothing changed between its steps
// (loadout_fatfs_keeps). Changed and read under _fs_lock.
static unsigned loadout_changes;

static void loadout_changed(void)
{
    loadout_changes++;
}

// Loadout: the module's own heap calls (main.c), which keep interrupts off around sysmem's.
extern void *malloc(int size);
extern void free(void *ptr);

#define FATFS_FS_DRIVER_MOUNT_INFO_MAX ((int)(sizeof(fs_driver_mount_info) / sizeof(fs_driver_mount_info[0])))

// Macros for defining the modified path on stack.
#define FATFS_FS_DRIVER_NAME_ALLOC_ON_STACK_DEFINITIONS(varname) \
    const char *modified_##varname;

#define FATFS_FS_DRIVER_NAME_ALLOC_ON_STACK_IMPLEMENTATION(varname, vol) \
    { \
        if ((vol) != 0) \
        { \
            int strlen_##varname; \
            char *modified_scope_##varname; \
            \
            strlen_##varname = strlen(varname); \
            modified_scope_##varname = __builtin_alloca(3 + strlen_##varname + 1); \
            modified_scope_##varname[0] = '0' + (vol); \
            modified_scope_##varname[1] = ':'; \
            modified_scope_##varname[2] = '/'; \
            memcpy((modified_scope_##varname) + 3, varname, strlen_##varname); \
            modified_scope_##varname[3 + strlen_##varname] = '\x00'; \
            modified_##varname = modified_scope_##varname; \
        } \
        else \
        { \
            modified_##varname = varname; \
        } \
    }



//---------------------------------------------------------------------------
static int _fs_lock_sema_id = -1;

//---------------------------------------------------------------------------
static int _fs_init_lock(void)
{
    iop_sema_t sp;

    M_DEBUG("%s\n", __func__);

    sp.initial = 1;
    sp.max     = 1;
    sp.option  = 0;
    sp.attr    = 0;
    if ((_fs_lock_sema_id = CreateSema(&sp)) < 0) {
        return (-1);
    }

    return (0);
}

//---------------------------------------------------------------------------
static void _fs_lock(void)
{
    //M_DEBUG("%s\n", __func__);

    WaitSema(_fs_lock_sema_id);
}

//---------------------------------------------------------------------------
static void _fs_unlock(void)
{
    //M_DEBUG("%s\n", __func__);

    SignalSema(_fs_lock_sema_id);
}

//---------------------------------------------------------------------------
static void fs_reset(void)
{
    M_DEBUG("%s\n", __func__);

    if (_fs_lock_sema_id >= 0)
        DeleteSema(_fs_lock_sema_id);

    _fs_init_lock();
}

static void fatfs_fs_driver_initialize_all_mount_info(void)
{
    int i;
    for (i = 0; i < FATFS_FS_DRIVER_MOUNT_INFO_MAX; i += 1) {
        memset(&(fs_driver_mount_info[i].fatfs), 0, sizeof(fs_driver_mount_info[i].fatfs));
        fs_driver_mount_info[i].mounted_bd = NULL;
    }
}

static int fatfs_fs_driver_find_mount_info_index_from_block_device(const struct block_device *bd)
{
    int i;
    for (i = 0; i < FATFS_FS_DRIVER_MOUNT_INFO_MAX; i += 1) {
        if (fs_driver_mount_info[i].mounted_bd == bd) {
            return i;
        }
    }
    return -1;
}

static int fatfs_fs_driver_find_mount_info_index_free(void)
{
    return fatfs_fs_driver_find_mount_info_index_from_block_device(NULL);
}

struct block_device *fatfs_fs_driver_get_mounted_bd_from_index(int mount_info_index)
{
    struct block_device *mounted_bd;
    if (mount_info_index < 0 || mount_info_index >= FATFS_FS_DRIVER_MOUNT_INFO_MAX) {
        return NULL;
    }
    mounted_bd = fs_driver_mount_info[mount_info_index].mounted_bd;
    return mounted_bd;
}

static FRESULT fatfs_fs_driver_mount_bd(int mount_info_index, struct block_device *bd)
{
    int ret;
    char mount_point[3];

    M_DEBUG("%s\n", __func__);

    mount_point[0] = '0' + mount_info_index;
    mount_point[1] = ':';
    mount_point[2] = '\x00';

    fs_driver_mount_info[mount_info_index].mounted_bd = bd;
    // Loadout: a volume mounted, maybe another, or the same one changed elsewhere.
    loadout_changed();
    ret = f_mount(&(fs_driver_mount_info[mount_info_index].fatfs), mount_point, 1);
    if (ret != FR_OK) {
        fs_driver_mount_info[mount_info_index].mounted_bd = NULL;
    }
    return ret;
}

static void fatfs_fs_driver_unmount_bd(int mount_info_index)
{
    char mount_point[3];
    mount_point[0] = '0' + mount_info_index;
    mount_point[1] = ':';
    mount_point[2] = '\x00';

    f_unmount(mount_point);
    fs_driver_mount_info[mount_info_index].mounted_bd = NULL;
    // Loadout: a volume gone.
    loadout_changed();
}

static void fatfs_fs_driver_stop_single_bd(int mount_info_index)
{
    struct block_device *mounted_bd;

    mounted_bd = fatfs_fs_driver_get_mounted_bd_from_index(mount_info_index);
    if (mounted_bd != NULL) {
        fatfs_fs_driver_unmount_bd(mount_info_index);
        mounted_bd->stop(mounted_bd);
    }
}

static void fatfs_fs_driver_stop_all_bd(void)
{
    int i;
    for (i = 0; i < FATFS_FS_DRIVER_MOUNT_INFO_MAX; i += 1) {
        fatfs_fs_driver_stop_single_bd(i);
    }
}

// Pool of dynamically-registered iop_device_t instances, one per unique bd->path value.
// "mass" is always registered separately; this pool handles all other path values.
#define FS_MAX_TYPED_DRIVERS 8
static iop_device_t fs_typed_drivers[FS_MAX_TYPED_DRIVERS];
static char         fs_typed_driver_names[FS_MAX_TYPED_DRIVERS][16];
static int          fs_typed_driver_count = 0;

// Forward declaration for the shared ops table used by all typed drivers.
static iop_device_ops_t fs_functarray;

// Ensures an iop_device_t named `path` is registered with iomanX.
// No-op if already registered or if the pool is exhausted.
static void fs_ensure_typed_driver(const char *path)
{
    int i;

    if (path == NULL || strcmp(path, "mass") == 0)
        return;

    for (i = 0; i < fs_typed_driver_count; i++) {
        if (strcmp(fs_typed_driver_names[i], path) == 0)
            return; // already registered
    }

    if (fs_typed_driver_count >= FS_MAX_TYPED_DRIVERS) {
        M_DEBUG("fs_ensure_typed_driver: pool exhausted, cannot register '%s'\n", path);
        return;
    }

    i = fs_typed_driver_count;
    strncpy(fs_typed_driver_names[i], path, sizeof(fs_typed_driver_names[i]) - 1);
    fs_typed_driver_names[i][sizeof(fs_typed_driver_names[i]) - 1] = '\0';

    fs_typed_drivers[i].name    = fs_typed_driver_names[i];
    fs_typed_drivers[i].type    = IOP_DT_FS | IOP_DT_FSEXT;
    fs_typed_drivers[i].version = 2;
    fs_typed_drivers[i].desc    = "FATFS driver";
    fs_typed_drivers[i].ops     = &fs_functarray;

    DelDrv(fs_typed_driver_names[i]);
    if (AddDrv(&fs_typed_drivers[i]) == 0) {
        M_DEBUG("fs_ensure_typed_driver: registered '%s'\n", path);
        fs_typed_driver_count++;
    }
}

// Maps (iomanX driver name, unit) to a FatFs volume index (mount_info_index).
// "mass" uses global connection order for full backward compatibility.
// Any other name matches bd->path of mounted devices.
// Returns -1 if no matching mounted volume is found.
static int fs_driver_resolve_volume(const char *driver_name, int unit)
{
    int i, count;

    if (strcmp(driver_name, "mass") == 0) {
        if (unit >= 0 && unit < FATFS_FS_DRIVER_MOUNT_INFO_MAX)
            return unit;
        return -1;
    }

    count = 0;
    for (i = 0; i < FATFS_FS_DRIVER_MOUNT_INFO_MAX; i++) {
        struct block_device *bd = fs_driver_mount_info[i].mounted_bd;
        if (bd != NULL && bd->path != NULL && strcmp(bd->path, driver_name) == 0) {
            if (count == unit)
                return i;
            count++;
        }
    }
    return -1;
}

int connect_bd(struct block_device *bd)
{
    int mount_info_index;

    M_DEBUG("%s\n", __func__);

    // Dynamically register a typed iop_device_t for this device's path prefix.
    fs_ensure_typed_driver(bd->path);

    _fs_lock();
    mount_info_index = fatfs_fs_driver_find_mount_info_index_free();
    if (mount_info_index != -1) {
        M_DEBUG("connect_bd: trying to mount to index %d\n", mount_info_index);
        if (fatfs_fs_driver_mount_bd(mount_info_index, bd) == FR_OK) {
            _fs_unlock();
            return 0;
        }
    }
    _fs_unlock();
    M_DEBUG("connect_bd: failed to mount device\n");
    return -1;
}

void disconnect_bd(struct block_device *bd)
{
    int mount_info_index;

    _fs_lock();
    mount_info_index = fatfs_fs_driver_find_mount_info_index_from_block_device(bd);
    if (mount_info_index != -1) {
        fatfs_fs_driver_unmount_bd(mount_info_index);
    }
    _fs_unlock();
}

//---------------------------------------------------------------------------

#define MAX_FILES 128
static FIL fil_structures[MAX_FILES];

#define MAX_DIRS 16
static DIR dir_structures[MAX_DIRS];

static FIL *fs_find_free_fil_structure(void)
{
    int i;

    M_DEBUG("%s\n", __func__);

    for (i = 0; i < MAX_FILES; i++) {
        if (fil_structures[i].obj.fs == NULL) {
            return &fil_structures[i];
        }
    }
    return NULL;
}

static DIR *fs_find_free_dir_structure(void)
{
    int i;

    M_DEBUG("%s\n", __func__);

    for (i = 0; i < MAX_DIRS; i++) {
        if (dir_structures[i].obj.fs == NULL) {
            return &dir_structures[i];
        }
    }
    return NULL;
}

//---------------------------------------------------------------------------
static int fs_open(iop_file_t *fd, const char *name, int flags, int mode)
{
    M_DEBUG("%s: %s flags=%X mode=%X\n", __func__, name, flags, mode);

    int ret;
    int vol;
    BYTE f_mode = FA_OPEN_EXISTING;
    FATFS_FS_DRIVER_NAME_ALLOC_ON_STACK_DEFINITIONS(name);

    (void)mode;

    vol = fs_driver_resolve_volume(fd->device->name, fd->unit);
    if (vol < 0)
        return -ENXIO;

    FATFS_FS_DRIVER_NAME_ALLOC_ON_STACK_IMPLEMENTATION(name, vol);

    _fs_lock();

    // check if the slot is free
    fd->privdata = fs_find_free_fil_structure();
    if (fd->privdata == NULL) {
        _fs_unlock();
        return -EMFILE;
    }

    // translate mode
    if (flags & O_RDONLY)
        f_mode |= FA_READ;
    if (flags & O_WRONLY)
        f_mode |= FA_WRITE;
    if (flags & O_CREAT)
        f_mode |= FA_OPEN_ALWAYS;
    if (flags & O_TRUNC)
        f_mode |= FA_CREATE_ALWAYS;
    if (flags & O_APPEND)
        f_mode |= FA_OPEN_APPEND;

    // Loadout: an open to write may make or empty the file.
    if (f_mode & ~FA_READ)
        loadout_changed();

    ret = f_open(fd->privdata, modified_name, f_mode);

    if (ret != FR_OK) {
        fd->privdata = NULL;
        ret          = -ret;
    } else {
        ret = 1;
    }

    _fs_unlock();
    return ret;
}

//---------------------------------------------------------------------------
static int fs_close(iop_file_t *fd)
{
    M_DEBUG("%s\n", __func__);

    int ret = FR_OK;

    _fs_lock();

    if (fd->privdata) {
        // Loadout: the close of a file opened to write writes its entry. It gives the error a write of the file had, which
        // FatFs's own close doesn't, as fileXio tells a write only by its bytes.
        int failed = FR_OK;
        if (((FIL *)fd->privdata)->flag & FA_WRITE) {
            loadout_changed();
            failed = f_error((FIL *)fd->privdata);
        }
        ret = f_close(fd->privdata);
        if (ret == FR_OK)
            ret = failed;
        // Loadout: the slot is free also when FatFs answers an error (a stick pulled with the file open), as iomanX
        // forgets the file anyway; else each such close would keep one of the MAX_FILES for good.
        ((FIL *)fd->privdata)->obj.fs = NULL;
        fd->privdata = NULL;
    }

    _fs_unlock();
    return -ret;
}

//---------------------------------------------------------------------------

s64 fs_lseek64(iop_file_t *fd, s64 offset, int whence)
{
    M_DEBUG("%s\n", __func__);

    int res;

    if (fd->privdata == NULL)
        return -ENOENT;

    _fs_lock();

    FIL *file = (FIL *)(fd->privdata);

    // Loadout: a seek past the end of a file opened to write makes it longer.
    if (file->flag & FA_WRITE)
        loadout_changed();

    FSIZE_t off = offset;

    switch (whence) {
        case SEEK_CUR:
            off += file->fptr;
            break;
        case SEEK_END:
            off = file->obj.objsize + offset;
            break;
    }

    res = f_lseek(file, off);

    _fs_unlock();
    return (res == FR_OK) ? (s64)(file->fptr) : -res;
}

static int fs_lseek(iop_file_t *fd, int offset, int whence)
{
    return fs_lseek64(fd, (s64)offset, whence);
}

//---------------------------------------------------------------------------
static int fs_write(iop_file_t *fd, void *buffer, int size)
{
    M_DEBUG("%s\n", __func__);

    int ret;
    UINT bw;

    if (fd->privdata == NULL)
        return -ENOENT;

    _fs_lock();

    // Loadout: a write.
    loadout_changed();
    ret = f_write(fd->privdata, buffer, size, &bw);

    _fs_unlock();
    // Loadout: FatFs's error, negated as the other calls give it, where ps2sdk's gave 0 bytes written.
    return (ret == FR_OK) ? (int)bw : -ret;
}

//---------------------------------------------------------------------------
static int fs_read(iop_file_t *fd, void *buffer, int size)
{
    M_DEBUG("%s\n", __func__);

    int ret;
    UINT br;

    if (fd->privdata == NULL)
        return -ENOENT;

    _fs_lock();

    ret = f_read(fd->privdata, buffer, size, &br);

    _fs_unlock();
    // Loadout: FatFs's error, negated as the other calls give it, where ps2sdk's gave 0 bytes, the file's end.
    return (ret == FR_OK) ? (int)br : -ret;
}

//---------------------------------------------------------------------------
static int fs_remove(iop_file_t *fd, const char *name)
{
    M_DEBUG("%s\n", __func__);

    int ret;
    int vol;
    FATFS_FS_DRIVER_NAME_ALLOC_ON_STACK_DEFINITIONS(name);

    vol = fs_driver_resolve_volume(fd->device->name, fd->unit);
    if (vol < 0)
        return -ENXIO;

    FATFS_FS_DRIVER_NAME_ALLOC_ON_STACK_IMPLEMENTATION(name, vol);

    _fs_lock();

    // Loadout: a file or folder removed.
    loadout_changed();
    ret = f_unlink(modified_name);

    _fs_unlock();
    return -ret;
}

//---------------------------------------------------------------------------
static int fs_mkdir(iop_file_t *fd, const char *name, int mode)
{
    M_DEBUG("%s\n", __func__);

    int ret;
    int vol;
    FATFS_FS_DRIVER_NAME_ALLOC_ON_STACK_DEFINITIONS(name);

    (void)mode;

    vol = fs_driver_resolve_volume(fd->device->name, fd->unit);
    if (vol < 0)
        return -ENXIO;

    FATFS_FS_DRIVER_NAME_ALLOC_ON_STACK_IMPLEMENTATION(name, vol);

    _fs_lock();

    // Loadout: a folder made.
    loadout_changed();
    ret = f_mkdir(modified_name);

    _fs_unlock();
    return -ret;
}

//---------------------------------------------------------------------------
static int fs_dopen(iop_file_t *fd, const char *name)
{
    M_DEBUG("%s: unit %d name %s\n", __func__, fd->unit, name);

    int ret;
    int vol;
    FATFS_FS_DRIVER_NAME_ALLOC_ON_STACK_DEFINITIONS(name);

    vol = fs_driver_resolve_volume(fd->device->name, fd->unit);
    if (vol < 0)
        return -ENXIO;

    FATFS_FS_DRIVER_NAME_ALLOC_ON_STACK_IMPLEMENTATION(name, vol);

    _fs_lock();

    // check if the slot is free
    fd->privdata = fs_find_free_dir_structure();
    if (fd->privdata == NULL) {
        _fs_unlock();
        return -EMFILE;
    }

    ret = f_opendir(fd->privdata, modified_name);

    if (ret != FR_OK) {
        fd->privdata = NULL;
        ret          = -ret;
    }

    _fs_unlock();
    return ret;
}

//---------------------------------------------------------------------------
static int fs_dclose(iop_file_t *fd)
{
    M_DEBUG("%s\n", __func__);

    int ret = ENOENT;

    _fs_lock();

    if (fd->privdata) {
        ret = f_closedir(fd->privdata);
        // Loadout: the slot is free also when FatFs answers an error (a stick pulled with the folder open), as iomanX
        // forgets the folder anyway; else each such close would keep one of the MAX_DIRS for good.
        ((DIR *)fd->privdata)->obj.fs = NULL;
        fd->privdata = NULL;
    }

    _fs_unlock();
    return -ret;
}

//--------------------------------------------------------------------------

static void fileInfoToStat(FILINFO *fno, iox_stat_t *stat)
{
    WORD fdate = fno->fdate;
    WORD ftime = fno->ftime;
    unsigned char stime[8];
    u16 year;

    stat->attr           = 0777;
    stat->size           = (unsigned int)(fno->fsize);
    stat->hisize         = (unsigned int)(fno->fsize>>32);

    stat->mode = FIO_S_IROTH | FIO_S_IXOTH;
    if (fno->fattrib & AM_DIR) {
        stat->mode |= FIO_S_IFDIR;
    } else {
        stat->mode |= FIO_S_IFREG;
    }
    if (!(fno->fattrib & AM_RDO)) {
        stat->mode |= FIO_S_IWOTH;
    }

    // Since the VFAT file system does not support timezones, the timezone offset will not be applied.
    // exFAT does support timezones, but the feature is not used/exposed in the FatFs library.
    // Thus, conversion to/from JST may be incorrect.
    // For simplicity's sake, the timezone is not read from the system configuration and timezone conversion is not done.

    stime[0] = 0; // Padding

    stime[4] = (fdate & 31); // Day
    stime[5] = (fdate >> 5) & 15; // Month

    year = (fdate >> 9) + 1980;
    stime[6] = year & 0xff; // Year (low bits)
    stime[7] = (year >> 8) & 0xff; // Year (high bits)

    stime[3] = (ftime >> 11); // Hours
    stime[2] = (ftime >> 5) & 63; // Minutes
    stime[1] = (ftime << 1) & 31; // Seconds (multiplied by 2)

    memcpy(stat->ctime, stime, sizeof(stime));
    memcpy(stat->atime, stime, sizeof(stime));
    memcpy(stat->mtime, stime, sizeof(stime));
}

//---------------------------------------------------------------------------
static int fs_dread(iop_file_t *fd, iox_dirent_t *buffer)
{
    M_DEBUG("%s\n", __func__);

    int ret;
    FILINFO fno;

    if (fd->privdata == NULL)
        return -ENOENT;

    _fs_lock();

    ret = f_readdir(fd->privdata, &fno);

    // Loadout: FatFs's error, negated as the other calls give it, where ps2sdk's gave 0, the folder's end, so a listing
    // that fails part-way read as a whole one.
    if (ret != FR_OK) {
        ret = -ret;
    } else if (fno.fname[0]) {
        strncpy(buffer->name, fno.fname, 255);
        // Loadout: the name's end, which strncpy leaves out for a name of 255 bytes (85 letters of 3 bytes in UTF-8).
        buffer->name[255] = '\0';
        fileInfoToStat(&fno, &(buffer->stat));
        ret = 1;
    } else {
        ret = 0;
    }

    _fs_unlock();
    return ret;
}

//---------------------------------------------------------------------------
static int fs_getstat(iop_file_t *fd, const char *name, iox_stat_t *stat)
{
    M_DEBUG("%s: unit %d name %s\n", __func__, fd->unit, name);

    int ret;
    int vol;
    FILINFO fno;
    FATFS_FS_DRIVER_NAME_ALLOC_ON_STACK_DEFINITIONS(name);

    vol = fs_driver_resolve_volume(fd->device->name, fd->unit);
    if (vol < 0)
        return -ENXIO;

    // FatFs f_stat doesn't handle the root directory, so we'll handle this case ourselves.
    {
        const char *name_no_leading_slash = name;
        while (*name_no_leading_slash == '/') {
            name_no_leading_slash += 1;
        }
        if ((strcmp(name_no_leading_slash, "") == 0) || (strcmp(name_no_leading_slash, ".") == 0)) {
            if (fatfs_fs_driver_get_mounted_bd_from_index(vol) == NULL) {
                return -ENXIO;
            }
            // Return data indicating that it is a directory.
            memset(stat, 0, sizeof(*stat));
            stat->mode = FIO_S_IROTH | FIO_S_IWOTH | FIO_S_IXOTH | FIO_S_IFDIR;
            return 0;
        }
    }

    FATFS_FS_DRIVER_NAME_ALLOC_ON_STACK_IMPLEMENTATION(name, vol);

    _fs_lock();

    ret = f_stat(modified_name, &fno);

    if (ret == FR_OK) {
        fileInfoToStat(&fno, stat);
    } else {
        ret = -ret;
    }

    _fs_unlock();
    return ret;
}

static int get_frag_list(FIL *file, void *rdata, unsigned int rdatalen)
{
    bd_fragment_t *f = (bd_fragment_t*)rdata;
    int iMaxFragments = rdatalen / sizeof(bd_fragment_t);
    int iFragCount = 0;

    // Get the block device backing the file so we can get the starting LBA of the file system.
    struct block_device* bd = fatfs_fs_driver_get_mounted_bd_from_index(file->obj.fs->pdrv);
    if (bd == NULL)
        return -ENXIO;

    DWORD iClusterStart = file->obj.sclust;
    DWORD iClusterCurrent = iClusterStart;

    do {
        DWORD iClusterNext = get_fat(&file->obj, iClusterCurrent);
        if (iClusterNext != (iClusterCurrent + 1)) {
            // Fragment or file end
            M_DEBUG("fragment: %uc - %uc + 1\n", iClusterStart, iClusterCurrent + 1);
            if (iFragCount < iMaxFragments) {
                u64 sector = clst2sect(file->obj.fs, iClusterStart) + bd->sectorOffset;
                f[iFragCount].sector = sector;
                f[iFragCount].count  = clst2sect(file->obj.fs, iClusterCurrent) - clst2sect(file->obj.fs, iClusterStart) + file->obj.fs->csize;
                DEBUG_U64_2XU32(sector);
                M_DEBUG(" - sectors: 0x%08x%08x count %u\n", sector_u32[1], sector_u32[0], f[iFragCount].count);
            }
            iFragCount++;
            iClusterStart = iClusterNext;
        }
        iClusterCurrent = iClusterNext;
    } while(iClusterCurrent < file->obj.fs->n_fatent);

    return iFragCount;
}

//---------------------------------------------------------------------------
int fs_ioctl2(iop_file_t *fd, int cmd, void *data, unsigned int datalen, void *rdata, unsigned int rdatalen)
{
    M_DEBUG("%s cmd=%d\n", __func__, cmd);

    int ret   = 0;
    FIL *file = ((FIL *)(fd->privdata));

    (void)data;
    (void)datalen;

    if (file == NULL)
        return -ENXIO;

    _fs_lock();

    switch (cmd) {
        case USBMASS_IOCTL_RENAME:
            // TODO
            // f_rename() requires two string parameters (newpath, oldpath)
            // figure out how to get the path from the current entry object
            ret = -ENOENT;
            break;
        case USBMASS_IOCTL_GET_CLUSTER:
            ret = file->obj.sclust;
            break;
        case USBMASS_IOCTL_GET_LBA:
            // Check for a return buffer and copy the 64bit LBA. If no buffer is provided return an error.
            if (rdata == NULL || rdatalen < sizeof(u64))
            {
                ret = -EINVAL;
                break;
            }

            // Get the block device backing the file so we can get the starting LBA of the file system.
            struct block_device* bd = fatfs_fs_driver_get_mounted_bd_from_index(file->obj.fs->pdrv);
            if (bd == NULL)
            {
                ret = -ENXIO;
                break;
            }
            
            *(u64*)rdata = clst2sect(file->obj.fs, file->obj.sclust) + bd->sectorOffset;
            ret = 0;
            break;
        case USBMASS_IOCTL_GET_DRIVERNAME: {
            struct block_device *mounted_bd = fatfs_fs_driver_get_mounted_bd_from_index(file->obj.fs->pdrv);
            if (mounted_bd == NULL) {
                ret = -ENXIO;
                break;
            }
            ret = *(int *)(mounted_bd->name);

            // Check for a return buffer and copy the whole name.
            if (rdata != NULL)
                strncpy(rdata, mounted_bd->name, rdatalen);
            break;
        }
        case USBMASS_IOCTL_CHECK_CHAIN:
            ret = get_frag_list(file, NULL, 0) == 1 ? 1 : 0;
            break;
        case USBMASS_IOCTL_GET_FRAGLIST:
            ret = get_frag_list(file, rdata, rdatalen);
            break;
        case USBMASS_IOCTL_GET_DEVICE_NUMBER:
        {
            // Check for a return buffer and copy the device number. If no buffer is provided return an error.
            if (rdata == NULL || rdatalen < sizeof(u32))
            {
                ret = -EINVAL;
                break;
            }

            struct block_device* bd = fatfs_fs_driver_get_mounted_bd_from_index(file->obj.fs->pdrv);
            if (bd == NULL)
                ret = -ENXIO;
            else
            {
                *(u32*)rdata = bd->devNr;
                ret = 0;
            }
            break;
        }
        default:
            break;
    }

    _fs_unlock();
    return ret;
}

//---------------------------------------------------------------------------
int fs_ioctl(iop_file_t *fd, int cmd, void *data)
{
    return fs_ioctl2(fd, cmd, data, 1024, NULL, 0);
}

int fs_rename(iop_file_t *fd, const char *path, const char *newpath)
{
    M_DEBUG("%s\n", __func__);

    int ret;
    int vol;
    FATFS_FS_DRIVER_NAME_ALLOC_ON_STACK_DEFINITIONS(path);
    FATFS_FS_DRIVER_NAME_ALLOC_ON_STACK_DEFINITIONS(newpath);

    vol = fs_driver_resolve_volume(fd->device->name, fd->unit);
    if (vol < 0)
        return -ENXIO;

    FATFS_FS_DRIVER_NAME_ALLOC_ON_STACK_IMPLEMENTATION(path, vol);
    FATFS_FS_DRIVER_NAME_ALLOC_ON_STACK_IMPLEMENTATION(newpath, vol);

    // If old and new path are the same, no need to do anything
    if (strcmp(modified_path, modified_newpath) == 0) {
        return 0;
    }

    _fs_lock();

    // Loadout: a rename.
    loadout_changed();
    ret = f_rename(modified_path, modified_newpath);

    _fs_unlock();
    return -ret;
}

// Loadout: a sector of the FAT (or of exFAT's allocation bitmap) for the count, a FatFs volume's and the place it starts.
static unsigned char loadout_sector[FF_MAX_SS];

struct loadout_table_place
{
    FATFS *fs;
    LBA_t first;
};

// Loadout: the count's read of count sectors (loadout_fatfs_count). The sector FatFs holds in its window may be newer than
// the stick's, so it is taken from there when it lies among them (loadout_fatfs_window).
static int loadout_read_sectors(void *context, unsigned index, unsigned count, unsigned char *buffer)
{
    struct loadout_table_place *place = context;
    LBA_t sector = place->first + index;
    if (disk_read(place->fs->pdrv, buffer, sector, count) != RES_OK)
        return -FR_DISK_ERR;

    loadout_fatfs_window(buffer, sector, count, place->fs->winsect, place->fs->win, FF_MAX_SS);
    return 0;
}

// Loadout: LOADOUT_FATFS_ROOM (count) or LOADOUT_FATFS_MARK of the volume vol (include/loadout-fatfs.h). Its serial comes
// from f_getlabel, which also checks that the volume is there (and writes back a sector FatFs held changed, so the FAT's
// sectors read from the stick are as FatFs has them); the free clusters from FatFs's own count when it holds one, else
// from the FAT's sectors in steps, as f_getfree counts them; a whole count is then kept as f_getfree keeps it when it was
// made in one call, or in steps with no change since their first (loadout_fatfs_keeps), so FatFs keeps it up to date and
// writes it to the FSINFO sector at its next change there.
static int loadout_volume(int vol, int count, const void *arg, unsigned int arglen, void *buf, unsigned int buflen)
{
    char drive[3] = {(char)('0' + vol), ':', '\0'};
    struct loadout_fatfs_volume volume;
    struct loadout_fatfs_step step = {0, 0, 0};
    DWORD serial = 0;
    FATFS *fs;
    FRESULT res;
    int status = 0;

    if (fatfs_fs_driver_get_mounted_bd_from_index(vol) == NULL)
        return -ENXIO;
    if (buf == NULL || buflen < (count ? LOADOUT_FATFS_ROOM_BYTES : LOADOUT_FATFS_MARK_BYTES))
        return -EINVAL;
    if (count && arglen != 0 && (arg == NULL || arglen < LOADOUT_FATFS_STEP_BYTES))
        return -EINVAL;
    if (count && arglen != 0)
        loadout_fatfs_step_get(arg, &step);

    res = f_getlabel(drive, NULL, &serial);
    if (res != FR_OK)
        return -res;

    fs = &fs_driver_mount_info[vol].fatfs;
    volume.clusters = fs->n_fatent - 2;
    volume.free = 0;
    volume.cluster_bytes = (unsigned)fs->csize * FF_MAX_SS;
    volume.serial = serial;
    volume.changes = loadout_changes;
    if (!count) {
        loadout_fatfs_mark_put(buf, &volume);
        return 0;
    }

    if (fs->free_clst <= fs->n_fatent - 2) {
        volume.free = fs->free_clst;
    } else if (fs->fs_type == FS_FAT12) {
        // A FAT12 volume's FAT has at most 12 sectors: f_getfree counts it whole.
        DWORD free_clusters = 0;
        FATFS *counted;
        res = f_getfree(drive, &free_clusters, &counted);
        if (res != FR_OK)
            return -res;
        volume.free = free_clusters;
    } else {
        struct loadout_fatfs_table table;
        struct loadout_table_place place;
        unsigned done = step.done;
        unsigned free_clusters = step.free;
        table.kind = fs->fs_type == FS_EXFAT ? LOADOUT_FATFS_EXFAT : fs->fs_type == FS_FAT16 ? LOADOUT_FATFS_FAT16 : LOADOUT_FATFS_FAT32;
        table.entries = fs->fs_type == FS_EXFAT ? fs->n_fatent - 2 : fs->n_fatent;
        table.sector_bytes = FF_MAX_SS;
        place.fs = fs;
        place.first = fs->fs_type == FS_EXFAT ? fs->bitbase : fs->fatbase;
        // Several sectors a read, in a block taken for this call only, so the module keeps no more memory; one a read into
        // its own sector when the IOP has no such block free. Through the module's malloc and free, which keep interrupts
        // off around sysmem's calls, as a driver woken by an interrupt may take memory meanwhile.
        unsigned char *batch = malloc(LOADOUT_FATFS_BATCH * FF_MAX_SS);
        status = loadout_fatfs_count(&table, &done, &free_clusters, step.sectors, loadout_read_sectors, &place,
                                     batch != NULL ? batch : loadout_sector, batch != NULL ? LOADOUT_FATFS_BATCH : 1);
        if (batch != NULL)
            free(batch);
        if (status < 0)
            return status;
        volume.free = free_clusters;
        // FatFs keeps a whole count made in this one call, as nothing could change the volume during it, or in steps
        // with no change since their first; else a change between two steps may have left it wrong (FatFs takes 0 as
        // full), and the caller counts again.
        if (loadout_fatfs_keeps(&step, loadout_changes, status)) {
            fs->free_clst = free_clusters;
            fs->fsi_flag |= 1;
        }
    }

    loadout_fatfs_room_put(buf, &volume);
    return status;
}

// Loadout: LOADOUT_FATFS_IOP_FREE, the largest free block of the IOP's memory, which sysmem tells without taking it.
static int loadout_iop_free(void *buf, unsigned int buflen)
{
    if (buf == NULL || buflen < LOADOUT_FATFS_IOP_FREE_BYTES)
        return -EINVAL;

    loadout_fatfs_put(buf, QueryMaxFreeMemSize());
    return 0;
}

static int fs_devctl(iop_file_t *fd, const char *name, int cmd, void *arg, unsigned int arglen, void *buf, unsigned int buflen)
{
    int ret;

    (void)name;
    (void)arg;
    (void)arglen;
    (void)buf;
    (void)buflen;

    _fs_lock();


    switch (cmd) {
        // Loadout: the volume's room and mark.
        case LOADOUT_FATFS_ROOM:
        case LOADOUT_FATFS_MARK: {
            int vol = fs_driver_resolve_volume(fd->device->name, fd->unit);
            ret = vol < 0 ? -ENXIO : loadout_volume(vol, cmd == LOADOUT_FATFS_ROOM, arg, arglen, buf, buflen);
            break;
        }
        // Loadout: the IOP's free memory, with or without a stick.
        case LOADOUT_FATFS_IOP_FREE:
            ret = loadout_iop_free(buf, buflen);
            break;
        case USBMASS_DEVCTL_STOP_UNIT: {
            fatfs_fs_driver_stop_all_bd();
            ret        = FR_OK;
            break;
        }
        case USBMASS_DEVCTL_STOP_ALL: {
            int vol = fs_driver_resolve_volume(fd->device->name, fd->unit);
            if (vol >= 0)
                fatfs_fs_driver_stop_single_bd(vol);
            ret = FR_OK;
            break;
        }
        default: {
            ret = -ENXIO;
            break;
        }
    }

    _fs_unlock();

    return ret;
}

IOMANX_RETURN_VALUE_IMPL(0);
IOMANX_RETURN_VALUE_IMPL(EIO);

static iop_device_ops_t fs_functarray = {
    IOMANX_RETURN_VALUE(0), // init
    IOMANX_RETURN_VALUE(0), // deinit
    IOMANX_RETURN_VALUE(EIO), // format
    &fs_open, // open
    &fs_close, // close
    &fs_read, // read
    &fs_write, // write
    &fs_lseek, // lseek
    &fs_ioctl, // ioctl
    &fs_remove, // remove
    &fs_mkdir, // mkdir
    &fs_remove, // rmdir
    &fs_dopen, // dopen
    &fs_dclose, // dclose
    &fs_dread, // dread
    &fs_getstat, // getstat
    IOMANX_RETURN_VALUE(EIO), // chstat
    &fs_rename, // rename
    IOMANX_RETURN_VALUE(EIO), // chdir
    IOMANX_RETURN_VALUE(EIO), // sync
    IOMANX_RETURN_VALUE(EIO), // mount
    IOMANX_RETURN_VALUE(EIO), // umount
    &fs_lseek64, // lseek64
    &fs_devctl, // devctl
    IOMANX_RETURN_VALUE(EIO), // symlink
    IOMANX_RETURN_VALUE(EIO), // readlink
    &fs_ioctl2, // ioctl2
};
static iop_device_t fs_driver = {
    "mass",
    IOP_DT_FS | IOP_DT_FSEXT,
    2,
    "FATFS driver",
    &fs_functarray,
};

/* init file system driver */
int InitFS(void)
{
    M_DEBUG("%s\n", __func__);

    fs_reset();
    fatfs_fs_driver_initialize_all_mount_info();
    fs_typed_driver_count = 0;

    DelDrv(fs_driver.name);
    return (AddDrv(&fs_driver) == 0 ? 0 : -1);
}
