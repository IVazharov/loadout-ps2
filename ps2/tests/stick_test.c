// Tests of the USB stick's driver Loadout Bay loads (third_party/ps2sdk-bdmfs-fatfs), its own fs_driver.c with FatFs, over a
// small FAT16 stick in memory: `make -C ps2 test`. What its changes marked "Loadout:" are for, and the codes Loadout Bay's
// own code goes by (paths_stick_status, and the stick of tests/console_test.c).

#include <stdio.h>
#include <string.h>

#include <bdm.h>
#include <iomanX.h>
#include <thsemap.h>
#include <usbhdfsd-common.h>

#include "iop_fcntl.h"
#include "loadout-fatfs.h"

extern int InitFS(void);
extern int connect_bd(struct block_device *bd);
extern void disconnect_bd(struct block_device *bd);

static int failures;

static void check(const char *name, int condition)
{
    if (!condition && failures++ < 40)
    {
        printf("FAIL %s\n", name);
    }
}

static void expect(const char *name, int got, int expected)
{
    if (got != expected && failures++ < 40)
    {
        printf("FAIL %s: %d, expected %d\n", name, got, expected);
    }
}

// --- The stick ---

#define SECTOR 512
#define FAT_SECTORS 17
#define ROOT_SECTORS 1 // 16 entries
#define DATA_START (1 + FAT_SECTORS + ROOT_SECTORS)
#define CLUSTERS 4200 // of one sector, just enough for FAT16
#define SECTORS (DATA_START + CLUSTERS)

static unsigned char stick[SECTORS][SECTOR];
static int reads;
static int bad_read; // this read fails, 0 for none
static int writes;
static int bad_write; // so for writes
static int refuses;   // every write fails

static int stick_read(struct block_device *bd, u64 sector, void *buffer, u16 count)
{
    (void)bd;
    if (++reads == bad_read || sector + count > SECTORS)
    {
        return -1;
    }

    memcpy(buffer, stick[sector], (size_t)count * SECTOR);
    return count;
}

static int stick_write(struct block_device *bd, u64 sector, const void *buffer, u16 count)
{
    (void)bd;
    if (++writes == bad_write || refuses || sector + count > SECTORS)
    {
        return -1;
    }

    memcpy(stick[sector], buffer, (size_t)count * SECTOR);
    return count;
}

static void stick_flush(struct block_device *bd)
{
    (void)bd;
}

static int stick_stop(struct block_device *bd)
{
    (void)bd;
    return 0;
}

static struct block_device device = {.name = "usb", .path = "usb", .sectorSize = SECTOR, .sectorCount = SECTORS,
                                     .read = stick_read, .write = stick_write, .flush = stick_flush, .stop = stick_stop};

static void put(int at, int bytes, unsigned value)
{
    for (int i = 0; i < bytes; i++)
    {
        stick[0][at + i] = (unsigned char)(value >> (8 * i));
    }
}

// An empty FAT16 stick, with no partition table.
static void format(void)
{
    memset(stick, 0, sizeof(stick));
    memcpy(stick[0], "\xEB\x3C\x90MSDOS5.0", 11);
    put(11, 2, SECTOR);
    put(13, 1, 1); // sectors in a cluster
    put(14, 2, 1); // before the FAT
    put(16, 1, 1); // FATs
    put(17, 2, ROOT_SECTORS * SECTOR / 32);
    put(19, 2, SECTORS);
    put(21, 1, 0xF8);
    put(22, 2, FAT_SECTORS);
    put(38, 1, 0x29);
    put(39, 4, 0x1234ABCD);
    memcpy(stick[0] + 43, "NO NAME    FAT16   ", 19);
    put(510, 2, 0xAA55);
    memcpy(stick[1], "\xF8\xFF\xFF\xFF", 4);
}

// The clusters its FAT has free.
static unsigned free_clusters(void)
{
    unsigned count = 0;
    for (int i = 2; i < CLUSTERS + 2; i++)
    {
        const unsigned char *entry = stick[1 + i * 2 / SECTOR] + i * 2 % SECTOR;
        count += entry[0] == 0 && entry[1] == 0;
    }

    return count;
}

// --- The IOP ---

static iomanX_iop_device_t *driver;

int iomanX_AddDrv(iomanX_iop_device_t *added)
{
    driver = strcmp(added->name, "mass") == 0 ? added : driver;
    return 0;
}

int iomanX_DelDrv(const char *name)
{
    (void)name;
    return 0;
}

int CreateSema(iop_sema_t *sema)
{
    (void)sema;
    return 1;
}

int DeleteSema(int sema)
{
    return sema < 0;
}

int WaitSema(int sema)
{
    return sema < 0;
}

int SignalSema(int sema)
{
    return sema < 0;
}

int QueryMaxFreeMemSize(void)
{
    return 1 << 20;
}

int sceCdReadClock(void *clock)
{
    (void)clock;
    return 0;
}

// --- The driver's calls, as iomanX makes them ---

static iomanX_iop_file_t file_of(void)
{
    iomanX_iop_file_t file = {.unit = 0, .device = driver};
    return file;
}

static int make(const char *path)
{
    iomanX_iop_file_t file = file_of();
    return driver->ops->mkdir(&file, path, 0777);
}

static int drop(const char *path)
{
    iomanX_iop_file_t file = file_of();
    return driver->ops->remove(&file, path);
}

static int move(const char *from, const char *to)
{
    iomanX_iop_file_t file = file_of();
    return driver->ops->rename(&file, from, to);
}

static int look(const char *path, unsigned *mode)
{
    iomanX_iop_file_t file = file_of();
    iox_stat_t stat = {0};
    int status = driver->ops->getstat(&file, path, &stat);
    *mode = stat.mode;
    return status;
}

// A file of size bytes: its open's error, or its write's bytes or error in *written and its close's status.
static int save(const char *path, int size, int *written)
{
    static unsigned char bytes[64 * 1024];
    iomanX_iop_file_t file = file_of();
    int status = driver->ops->open(&file, path, O_WRONLY | O_CREAT, 0666);
    if (status < 0)
    {
        return status;
    }

    *written = driver->ops->write(&file, bytes, size);
    return driver->ops->close(&file);
}

static void whole(const char *path, int size)
{
    int written = 0;
    expect(path, save(path, size, &written), 0);
    expect(path, written, size);
}

// The entries a listing gives before its end or its error, which is in *status.
static int list(const char *path, int *status)
{
    iomanX_iop_file_t folder = file_of();
    iox_dirent_t entry;
    int count = 0;
    *status = driver->ops->dopen(&folder, path);
    if (*status < 0)
    {
        return 0;
    }

    while ((*status = driver->ops->dread(&folder, &entry)) > 0)
    {
        count++;
    }

    driver->ops->dclose(&folder);
    return count;
}

static int room(unsigned sectors, struct loadout_fatfs_step *step, struct loadout_fatfs_volume *volume)
{
    unsigned char argument[LOADOUT_FATFS_STEP_BYTES];
    unsigned char reply[LOADOUT_FATFS_ROOM_BYTES] = {0};
    iomanX_iop_file_t file = file_of();
    step->sectors = sectors;
    loadout_fatfs_step_put(argument, step);
    int status = driver->ops->devctl(&file, "", LOADOUT_FATFS_ROOM, argument, sizeof(argument), reply, sizeof(reply));
    loadout_fatfs_room_get(reply, volume);
    return status;
}

static void fresh(void)
{
    disconnect_bd(&device);
    format();
    bad_read = bad_write = refuses = 0;
    expect("the stick mounts", connect_bd(&device), 0);
}

// --- The tests ---

// A listing with a read error, wherever it is, says so: never a shorter one with a good end.
static void test_listing_errors(void)
{
    fresh();
    expect("a folder", make("/D"), 0);
    char path[40];
    for (int i = 0; i < 60; i++)
    {
        snprintf(path, sizeof(path), "/D/a file with a long name %d", i);
        whole(path, 1);
    }

    int status;
    reads = 0;
    expect("the listing", list("/D", &status), 60);
    expect("the listing's end", status, 0);
    int made = reads;
    check("it takes several reads", made > 3);
    for (int n = 1; n <= made; n++)
    {
        reads = 0;
        bad_read = n;
        int count = list("/D", &status);
        bad_read = 0;
        check("a listing with a read error says so", status < 0 && count < 60);
    }

    expect("and the next is whole", list("/D", &status), 60);
}

// The stick out with a file and a folder open: their closes fail, and take no slot along. More of them than there are slots.
static void test_closes(void)
{
    fresh();
    whole("/a.bin", 10);
    expect("a folder", make("/D"), 0);
    for (int i = 0; i < 300; i++)
    {
        iomanX_iop_file_t file = file_of();
        iomanX_iop_file_t folder = file_of();
        expect("an open", driver->ops->open(&file, "/a.bin", O_WRONLY, 0666) < 0, 0);
        expect("a folder's open", driver->ops->dopen(&folder, "/D"), 0);
        disconnect_bd(&device);
        check("a close with the stick out fails", driver->ops->close(&file) < 0);
        check("a folder's too", driver->ops->dclose(&folder) < 0);
        expect("the stick in again", connect_bd(&device), 0);
    }
}

// A write that fails makes the close fail, wherever it fails and though the stick works again by then; on a full stick the
// write is short and the close works.
static void test_writes(void)
{
    fresh();
    whole("/a.bin", 10);
    int written;
    writes = 0;
    whole("/b.bin", 40000);
    int made = writes;
    check("it takes several writes", made > 3);
    for (int n = 1; n <= made; n++)
    {
        drop("/b.bin");
        writes = 0;
        bad_write = n;
        written = 40000;
        int status = save("/b.bin", 40000, &written);
        bad_write = 0;
        check("a write that failed fails the open, the write's close or the close", status < 0);
        check("and is never counted whole with a good close", status < 0 || written == 40000);
    }

    refuses = 1;
    check("a stick that refuses writes fails the close", save("/a.bin", 1000, &written) < 0);
    refuses = 0;

    fresh();
    expect("a folder", make("/D"), 0);
    char path[20];
    int i = 0;
    do
    {
        snprintf(path, sizeof(path), "/D/big%d", i++);
        expect("the close of a file on a full stick", save(path, 64 * 1024, &written), 0);
    } while (written == 64 * 1024 && i < 40);
    expect("no cluster is free", (int)free_clusters(), 0);
    check("and the last write came short", written < 64 * 1024);
}

// A change between two steps of a count keeps FatFs from taking the count for its own.
static void test_changes(void)
{
    static const char *const names[] = {"nothing", "a delete", "a folder made", "a write"};
    for (int change = 0; change < 4; change++)
    {
        fresh();
        whole("/a.bin", 30000);
        struct loadout_fatfs_step step = {0};
        struct loadout_fatfs_volume volume = {0};
        int done = room(8, &step, &volume);
        check(names[change], done > 0);
        step = (struct loadout_fatfs_step){0, (unsigned)done, volume.free, volume.changes};
        int written;
        int status = change == 1 ? drop("/a.bin") : change == 2 ? make("/D") : change == 3 ? save("/b.bin", 5000, &written) : 0;
        expect(names[change], status, 0);
        expect(names[change], room(0, &step, &volume), 0);
        step = (struct loadout_fatfs_step){0};
        expect(names[change], room(0, &step, &volume), 0);
        expect(names[change], (int)volume.free, (int)free_clusters());
    }
}

static unsigned changes_now(void)
{
    struct loadout_fatfs_step step = {0};
    struct loadout_fatfs_volume volume = {0};
    expect("the stick's room", room(0, &step, &volume), 0);
    return volume.changes;
}

// Every call that may change the stick moves the change count, and none that only reads.
static void test_change_count(void)
{
    static const char *const names[] = {"an open to write", "a write", "a seek of it", "its close", "a rename", "a folder made", "a delete",
                                        "an open to read", "a read", "its close", "a listing"};
    fresh();
    unsigned char bytes[600] = {0};
    iomanX_iop_file_t file = file_of();
    for (int call = 0; call < 11; call++)
    {
        unsigned before = changes_now();
        int listed;
        int status = call == 0   ? driver->ops->open(&file, "/a.bin", O_WRONLY | O_CREAT, 0666)
                     : call == 1 ? driver->ops->write(&file, bytes, sizeof(bytes))
                     : call == 2 ? driver->ops->lseek(&file, 0, SEEK_SET)
                     : call == 4 ? move("/a.bin", "/b.bin")
                     : call == 5 ? make("/D")
                     : call == 6 ? drop("/D")
                     : call == 7 ? driver->ops->open(&file, "/b.bin", O_RDONLY, 0)
                     : call == 8 ? driver->ops->read(&file, bytes, sizeof(bytes))
                     : call == 10 ? list("/", &listed)
                                  : driver->ops->close(&file);
        expect(names[call], status, call == 1 || call == 8 ? (int)sizeof(bytes) : call == 0 || call == 7 || call == 10);
        expect(names[call], changes_now() != before, call < 7);
    }
}

// A read or a write that fails tells the disk's error, not 0 bytes.
static void test_errors(void)
{
    fresh();
    whole("/a.bin", 10000);
    unsigned char bytes[2000];
    iomanX_iop_file_t file = file_of();
    expect("an open to read", driver->ops->open(&file, "/a.bin", O_RDONLY, 0), 1);
    reads = 0;
    bad_read = 1;
    expect("a read that fails", driver->ops->read(&file, bytes, sizeof(bytes)), -1);
    expect("its close", driver->ops->close(&file), 0);
    file = file_of();
    expect("an open to write", driver->ops->open(&file, "/a.bin", O_WRONLY, 0666), 1);
    refuses = 1;
    expect("a write that fails", driver->ops->write(&file, bytes, sizeof(bytes)), -1);
    expect("its close, the stick working again", (refuses = 0, driver->ops->close(&file)), -1);
}

// A name of 255 bytes, 85 letters of 3, comes whole and with its end, whatever the entry held.
static void test_long_name(void)
{
    fresh();
    expect("a folder", make("/D"), 0);
    char path[300] = "/D/";
    for (int i = 0; i < 85; i++)
    {
        strcat(path, "\xE3\x81\x82");
    }

    whole(path, 1);
    iomanX_iop_file_t folder = file_of();
    static iox_dirent_t entry;
    memset(&entry, 'x', sizeof(entry));
    expect("its folder", driver->ops->dopen(&folder, "/D"), 0);
    expect("its entry", driver->ops->dread(&folder, &entry), 1);
    check("the name whole, with its end", entry.name[255] == '\0' && strcmp(entry.name, path + 3) == 0);
    driver->ops->dclose(&folder);
}

// FatFs's one "denied" (-7) and its other codes, as Loadout Bay tells them apart.
static void test_codes(void)
{
    fresh();
    unsigned mode;
    whole("/a.bin", 10);
    expect("a folder", make("/D"), 0);
    expect("a folder in it", make("/D/E"), 0);
    expect("a remove takes an empty folder for a file", drop("/D/E"), 0);
    whole("/D/x", 1);
    expect("a folder that isn't empty", drop("/D"), -7);
    expect("nothing there", drop("/none"), -4);
    expect("no folder for it", make("/none/D"), -5);
    expect("a folder that is there", make("/D"), -8);
    expect("a rename onto a name", move("/a.bin", "/D"), -8);

    // Marked read-only on a PC: the first entry of the root.
    expect("a file's look", look("/a.bin", &mode), 0);
    check("has its write bit", (mode & FIO_S_IWOTH) != 0);
    disconnect_bd(&device);
    stick[1 + FAT_SECTORS][11] |= 1;
    expect("the stick in again", connect_bd(&device), 0);
    expect("a marked file's look", look("/a.bin", &mode), 0);
    check("has none", (mode & FIO_S_IWOTH) == 0);
    expect("a marked file's delete", drop("/a.bin"), -7);
    expect("its rename", move("/a.bin", "/b.bin"), 0);

    // The root holds 16 entries.
    int written;
    char path[20];
    int status = 0;
    for (int i = 0; i < 16 && status == 0; i++)
    {
        snprintf(path, sizeof(path), "/F%d", i);
        status = save(path, 0, &written);
    }

    expect("a new file in a full folder", status, -7);
    expect("a new folder there", make("/G"), -7);
    expect("a longer name there", move("/F0", "/a much longer name"), -7);
    refuses = 1;
    check("a stick that refuses writes is another code", make("/D/G") == -1);
}

int main(void)
{
    expect("the driver starts", InitFS(), 0);
    test_listing_errors();
    test_closes();
    test_writes();
    test_changes();
    test_change_count();
    test_errors();
    test_long_name();
    test_codes();
    printf("stick: %d failure(s)\n", failures);
    return failures != 0;
}
