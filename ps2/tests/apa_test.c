// Tests of the hard disk driver Loadout Bay loads (third_party/ps2sdk-apa), what its changes marked "Loadout:" are for, run
// on the PC over a disk in memory: `make -C ps2 test`. Each partition is made, given its sub-partitions and removed by the
// driver's own calls, as Loadout Bay asks them for a game and for PART_MAKE and PART_REMOVE; the power goes before each
// write in turn, and the list is then read by this file's own reader.

#include <errno.h>
#include <setjmp.h>
#include <signal.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>

#include <iomanX.h>
#include <hdd-ioctl.h>
#include <thsemap.h>

#include "libapa.h"
#include "hdd.h"
#include "hdd_blkio.h"
#include "hdd_fio.h"
#include "loadout-hdd.h"

extern hdd_file_slot_t *hddFileSlots;
extern apa_device_t hddDevices[];
extern int apa_start(int argc, char *argv[]);

#define MIB 2048u
#define PIECE (128 * MIB)
#define DISK (8192 * MIB)
#define MAX_PIECE (1024 * MIB)
#define SLOTS 4
#define COUNT(a) ((int)(sizeof(a) / sizeof((a)[0])))

static int failures;
static char about[96];

static void check(const char *name, int condition)
{
    if (!condition)
    {
        if (failures++ < 60)
        {
            printf("FAIL %s: %s\n", about, name);
        }
    }
}

static void expect(const char *name, long got, long expected)
{
    if (got != expected)
    {
        if (failures++ < 60)
        {
            printf("FAIL %s: %s: %ld, expected %ld\n", about, name, got, expected);
        }
    }
}

// --- The disk: the sectors written, the others zeros ---

#define SECTORS_MAX 1024
struct disk
{
    int count;
    u32 lba[SECTORS_MAX];
    unsigned char data[SECTORS_MAX][512];
};

static struct disk disk;
static u32 disk_size = DISK;
static sigjmp_buf power;
static int writes;
static int cut_at;      // the power goes before this write, 0 for never
static int torn;        // with the write's first half on the disk
static int reads;       // one command's
static int bad_read;    // this read fails, 0 for none
static u32 bad_read_at; // the sector it read
#define NO_SECTOR 0xFFFFFFFFu
static u32 bad_sector = NO_SECTOR; // this one never reads
static int bad_times;              // or only so many times, 0 for never
static int read_only;   // writes answer an error
static int bad_write;   // this write fails, 0 for none, with its first half on the disk where torn is set
static int bad_writes;  // and so many after it
static u32 bad_write_sector = NO_SECTOR; // this one never takes a write
#define WROTE_MAX 512
static u32 wrote_at[WROTE_MAX]; // where one command's writes went, from 1
static int cleared_at[WROTE_MAX]; // whether each cleared the journal
static u32 bad_after = 0xFFFFFFFFu, bad_after_at; // once a write to the first was refused, the second doesn't read
static int mends_unread;  // a write that lands on bad_sector makes it read again
static int keep_cut;      // a new start keeps cut_at
static int gone_openings;
static u32 lost_sector = 0xFFFFFFFFu; // with caching: a write to it is taken, and the flush after it fails
static int lost_again;    // each time
static int lost_write;  // this write answers 0 and nothing of it lands, 0 for none
static int flushes;
static int bad_flush;   // this flush fails, 0 for none
static int lasting;     // the sector of bad_read or bad_write fails from then on
static int clears;      // the writes that clear the journal
static int bad_clear;   // from this one on they fail, 0 for none
static int bad_clears;  // so many of them, 0 for every write of the journal's index from then on
static int bad_unread;  // and every read of it
static int logs;        // the writes of a change's journal: its headers, then its index
static int bad_log;     // from this one on they fail, 0 for none
static int bad_logs;    // so many of them, 0 for every write of the journal from then on, its clearing too
static int log_lands;   // though the write lands
static int unlogged;    // the writes elsewhere after bad_log failed
static int outage;      // from this write on all fail, 0 for none
static int outage_ends; // up to this one, 0 for good
static int no_flushing; // from this flush on all fail, 0 for none
static int caching;     // the disk has a write cache: a cut may lose any write since the last flush that worked (lose_writes)
enum { INDEX_READS, UNTIL_WRITTEN, FOR_GOOD };
static int index_unread; // the journal's index doesn't read: until a write of it lands, or even then

enum { RAN, CUT, ENDLESS };

static void too_long(int signal)
{
    (void)signal;
    siglongjmp(power, ENDLESS);
}

// Only the sectors written: the rest of dst stays.
static void copy_disk(struct disk *dst, const struct disk *src)
{
    dst->count = src->count;
    memcpy(dst->lba, src->lba, (size_t)src->count * sizeof(src->lba[0]));
    memcpy(dst->data, src->data, (size_t)src->count * sizeof(src->data[0]));
}

static unsigned char *sector_at(u32 lba, int make)
{
    for (int i = 0; i < disk.count; i++)
    {
        if (disk.lba[i] == lba)
        {
            return disk.data[i];
        }
    }

    if (!make)
    {
        return NULL;
    }

    if (disk.count == SECTORS_MAX)
    {
        printf("FAIL the test's disk is full\n");
        exit(1);
    }

    disk.lba[disk.count] = lba;
    memset(disk.data[disk.count], 0, 512);
    return disk.data[disk.count++];
}

// The disk as its last good flush left it, and the writes since.
#define UNFLUSHED_MAX 128
static struct disk flushed;
static struct
{
    u32 lba;
    u32 count;
    unsigned char data[1024];
} unflushed[UNFLUSHED_MAX];
static int unflushed_count;

static void cache_writes(void)
{
    copy_disk(&flushed, &disk);
    unflushed_count = 0;
    caching = 1;
}

static void cache_write(u32 lba, const unsigned char *bytes, u32 nsectors)
{
    if (unflushed_count == UNFLUSHED_MAX || nsectors > 2)
    {
        printf("FAIL the test's write cache is full\n");
        exit(1);
    }

    unflushed[unflushed_count].lba = lba;
    unflushed[unflushed_count].count = nsectors;
    memcpy(unflushed[unflushed_count++].data, bytes, 512 * nsectors);
}

// The power goes: the writes whose bit is set reached the disk, the others didn't.
static void lose_writes(u32 landed)
{
    copy_disk(&disk, &flushed);
    for (int i = 0; i < unflushed_count; i++)
    {
        for (u32 j = 0; (landed >> i & 1) && j < unflushed[i].count; j++)
        {
            memcpy(sector_at(unflushed[i].lba + j, 1), unflushed[i].data + 512 * j, 512);
        }
    }
}

int sceAtaDmaTransfer(int device, void *buf, u32 lba, u32 nsectors, int dir)
{
    (void)device;
    unsigned char *bytes = buf;
    if (dir == BLKIO_DIR_READ)
    {
        reads++;
        if (reads == bad_read || lba == bad_sector || (index_unread && lba == APA_SECTOR_APAL) || lba >= disk_size
            || nsectors > disk_size - lba)
        {
            bad_read_at = reads == bad_read ? lba : bad_read_at;
            bad_sector = lasting && reads == bad_read ? lba : bad_sector;
            if (lba == bad_sector && bad_times != 0 && --bad_times == 0)
            {
                bad_sector = NO_SECTOR;
            }

            return -1;
        }

        for (u32 i = 0; i < nsectors; i++)
        {
            const unsigned char *found = sector_at(lba + i, 0);
            found != NULL ? memcpy(bytes + 512 * i, found, 512) : memset(bytes + 512 * i, 0, 512);
        }

        return 0;
    }

    if (read_only)
    {
        return -1;
    }

    writes++;
    int clearing = lba == APA_SECTOR_APAL && ((const apa_journal_t *)buf)->num == 0;
    wrote_at[writes < WROTE_MAX ? writes : 0] = lba;
    cleared_at[writes < WROTE_MAX ? writes : 0] = clearing;
    clears += clearing;
    int journal = lba >= APA_SECTOR_APAL && lba < APA_SECTOR_MIN_OSDSTART;
    logs += journal && !clearing;
    int not_logged = bad_log != 0 && logs >= bad_log && (bad_logs == 0 ? journal : journal && !clearing && logs < bad_log + bad_logs);
    int out = outage != 0 && writes >= outage && (outage_ends == 0 || writes < outage_ends);
    unlogged += bad_log != 0 && logs >= bad_log && !journal && lba != APA_SECTOR_SECTOR_ERROR;
    int bad = clearing && bad_clear != 0 && clears >= bad_clear && (bad_clears == 0 || clears < bad_clear + bad_clears);
    bad_write_sector = bad && bad_clears == 0 ? lba : bad_write_sector;
    bad_sector = bad && bad_unread ? lba : bad_sector;
    int cut = writes == cut_at;
    int fails = (bad_write != 0 && writes >= bad_write && writes <= bad_write + bad_writes) || lba == bad_write_sector || bad || not_logged || out;
    u32 lands = writes == lost_write ? 0 : !cut && (!fails || (not_logged && !clearing && log_lands)) ? nsectors : torn ? nsectors / 2 : 0;
    for (u32 i = 0; i < lands; i++)
    {
        memcpy(sector_at(lba + i, 1), bytes + 512 * i, 512);
    }

    if (caching && lands > 0)
    {
        cache_write(lba, bytes, lands);
    }

    if (cut)
    {
        siglongjmp(power, CUT);
    }

    if (fails)
    {
        bad_sector = lba == bad_after ? bad_after_at : bad_sector;
        bad_write_sector = lasting ? lba : bad_write_sector;
        return -1;
    }

    bad_sector = mends_unread && lba == bad_sector ? NO_SECTOR : bad_sector;
    index_unread = index_unread == UNTIL_WRITTEN && lba == APA_SECTOR_APAL ? INDEX_READS : index_unread;
    return 0;
}

// One hard disk, the first of the two the driver asks for.
ata_devinfo_t *sceAtaInit(int device)
{
    static ata_devinfo_t disks[2] = {{.exists = 1}, {.exists = 0}};
    disks[0].total_sectors = disk_size;
    return &disks[device];
}

int sceAtaSecurityUnLock(int device, void *password) { (void)device; (void)password; return 0; }
int sceAtaFlushCache(int device)
{
    (void)device;
    flushes++;
    // A sector that takes no write tells so only now: it holds what it held.
    int lost = 0;
    for (int i = 0; caching && lost_sector != NO_SECTOR && i < unflushed_count; i++)
    {
        lost |= unflushed[i].lba == lost_sector;
    }

    if (lost)
    {
        static struct disk now;
        apa_header_t held;
        copy_disk(&now, &disk);
        copy_disk(&disk, &flushed);
        for (u32 i = 0; i < 2; i++)
        {
            memcpy((unsigned char *)&held + 512 * i, sector_at(lost_sector + i, 1), 512);
        }

        copy_disk(&disk, &now);
        for (u32 i = 0; i < 2; i++)
        {
            memcpy(sector_at(lost_sector + i, 1), (unsigned char *)&held + 512 * i, 512);
        }

        cache_writes();
        lost_sector = lost_again ? lost_sector : NO_SECTOR;
        return -1;
    }

    if (flushes == bad_flush || (no_flushing != 0 && flushes >= no_flushing))
    {
        return -1;
    }

    if (caching)
    {
        cache_writes();
    }

    return 0;
}

int sceAtaIdle(int device, int period) { (void)device; (void)period; return 0; }
int sceAtaGetSceId(int device, void *data) { (void)device; (void)data; return 0; }
int sceAtaSmartReturnStatus(int device) { (void)device; return 0; }
int sceAtaSmartSaveAttr(int device) { (void)device; return 0; }
int sceAtaIdleImmediate(int device) { (void)device; return 0; }

// --- What misc.c gives the driver, and iomanX ---

void *apaAllocMem(int size) { return calloc(1, (size_t)size); }
void apaFreeMem(void *ptr) { free(ptr); }
static int year; // the PS2's clock
int apaGetTime(apa_ps2time_t *tm) { memset(tm, 0, sizeof(*tm)); tm->year = (u16)year; return 0; }
int apaGetIlinkID(u8 *idbuf) { memset(idbuf, 0, 32); return 0; }
int WaitSema(int id) { (void)id; return 0; }
int SignalSema(int id) { (void)id; return 0; }
int CreateSema(iop_sema_t *sema) { (void)sema; return 1; }
int DeleteSema(int id) { (void)id; return 0; }
int iomanX_AddDrv(iomanX_iop_device_t *device) { (void)device; return 0; }
int iomanX_DelDrv(const char *name) { (void)name; return 0; }

// --- The driver ---

static int cache_size;

static void no_faults(void)
{
    cut_at = keep_cut ? cut_at : 0;
    bad_read = bad_write = lost_write = bad_flush = read_only = lasting = index_unread = bad_clear = bad_clears = bad_unread = 0;
    bad_writes = 0;
    bad_log = bad_logs = log_lands = outage = outage_ends = no_flushing = caching = 0;
    bad_sector = bad_write_sector = lost_sector = NO_SECTOR;
    lost_again = 0;
    bad_times = 0;
}

// The driver's own start (hdd.c), as Loadout Bay loads it, with the faults that are set. Whether the disk can be used then:
// the driver stays loaded and its status is 0, what disk_init asks (src/disk.c).
static int start_driver(void)
{
    static int started;
    if (started++)
    {
        apaCacheDeinit();
        free(hddFileSlots);
    }

    char open_files[8];
    char headers[8];
    snprintf(open_files, sizeof(open_files), "%d", SLOTS);
    snprintf(headers, sizeof(headers), "%d", cache_size);
    char *arguments[] = {"loadout-hdd.irx", "-o", open_files, "-n", headers, NULL};
    reads = writes = flushes = 0;
    int loaded = apa_start(5, arguments) == MODULE_RESIDENT_END;
    hddDevices[0].partitionMaxSize = MAX_PIECE;
    return loaded && hddDevices[0].status == 0;
}

static void start(void)
{
    no_faults();
    check("the driver starts", start_driver());
    reads = 0;
}

// Every header the driver took from its cache is back in it.
static void check_cache(void)
{
    apa_cache_t *taken[64];
    int count = 0;
    while (count < COUNT(taken) && (taken[count] = apaCacheAlloc()) != NULL)
    {
        count++;
    }

    expect("the driver's cache has all its headers back", count, cache_size);
    for (int i = 0; i < count; i++)
    {
        apaCacheFree(taken[i]);
    }
}

static int make(const char *name, const char *size, const char *type, int flags)
{
    static iomanX_iop_file_t file;
    char path[64];
    snprintf(path, sizeof(path), "%s,,,%s,%s", name, size, type);
    memset(&file, 0, sizeof(file));
    file.mode = FIO_O_RDWR | flags;
    int result = hddOpen(&file, path, FIO_O_RDWR | flags, 0);
    if (result >= 0)
    {
        hddClose(&file);
    }

    return result;
}

static int add(const char *name, const char *size)
{
    static iomanX_iop_file_t file;
    memset(&file, 0, sizeof(file));
    file.mode = FIO_O_RDWR;
    int result = hddOpen(&file, name, FIO_O_RDWR, 0);
    if (result >= 0)
    {
        result = hddIoctl2(&file, HIOCADDSUB, (void *)size, (unsigned)strlen(size) + 1, NULL, 0);
        hddClose(&file);
    }

    return result;
}

static int take_away(const char *name)
{
    static iomanX_iop_file_t file;
    memset(&file, 0, sizeof(file));
    return hddRemove(&file, name);
}

// The driver's own listing: its entries, or its error.
static int list(void)
{
    static iomanX_iop_file_t file;
    memset(&file, 0, sizeof(file));
    file.mode = FIO_O_DIROPEN;
    int result = hddDopen(&file, "");
    int count = 0;
    u32 end = 0;
    while (result >= 0)
    {
        iox_dirent_t entry;
        entry.stat.size = 0;
        result = hddDread(&file, &entry);
        if (result < 0 || entry.stat.size == 0)
        {
            break;
        }

        // Loadout Bay counts the holes between entries by where each starts (src/parts.c).
        check("the listing says where an entry starts", entry.stat.private_5 >= end);
        end = entry.stat.private_5 + entry.stat.size;
        count++;
    }

    hddClose(&file);
    return result < 0 ? result : count;
}

// --- The list by this file's own reader ---

static apa_header_t header_at(u32 sector)
{
    apa_header_t header;
    memset(&header, 0, sizeof(header));
    for (u32 i = 0; i < 2; i++)
    {
        const unsigned char *found = sector_at(sector + i, 0);
        if (found != NULL)
        {
            memcpy((unsigned char *)&header + 512 * i, found, 512);
        }
    }

    return header;
}

static void put_header(u32 sector, apa_header_t *header)
{
    header->checksum = (u32)apaCheckSum(header, 1);
    memcpy(sector_at(sector, 1), header, 512);
    memcpy(sector_at(sector + 1, 1), (unsigned char *)header + 512, 512);
}

// The sector of the main partition name, 0 for none.
static u32 find(const char *name)
{
    u32 at = 0;
    for (int i = 0; i < 100; i++)
    {
        apa_header_t header = header_at(at);
        if (!(header.flags & APA_FLAG_SUB) && header.type != 0 && strcmp(header.id, name) == 0)
        {
            return at;
        }

        if (header.next == 0)
        {
            return 0;
        }

        at = header.next;
    }

    return 0;
}

struct shape
{
    const char *problem; // the first, NULL for a whole list
    int entries;
    int held;            // those that aren't free
    int loose;           // sub-partitions no main partition's table names
};

static int hole; // the list may go on past a hole, as a repair can leave it

static struct shape look(void)
{
    struct shape shape = {NULL, 0, 0, 0};
    u32 at = 0;
    u32 before = 0;
    for (;;)
    {
        apa_header_t header = header_at(at);
        if (header.magic != APA_MAGIC || header.checksum != (u32)apaCheckSum(&header, 1))
        {
            shape.problem = "a header that isn't one";
            return shape;
        }

        shape.entries++;
        shape.held += header.type != 0;
        if (header.start != at || header.length == 0 || (at != 0 && header.prev != before)
            || (header.next != 0 && header.next != at + header.length && !(hole && header.next > at + header.length))
            || shape.entries > 100)
        {
            shape.problem = "a wrong link";
            return shape;
        }

        for (u32 i = 0; header.type != 0 && !(header.flags & APA_FLAG_SUB) && i < header.nsub && i < APA_MAXSUB; i++)
        {
            apa_header_t piece = header_at(header.subs[i].start);
            if (piece.start != header.subs[i].start || piece.type == 0 || !(piece.flags & APA_FLAG_SUB) || piece.main != at)
            {
                shape.problem = "a partition that opens without all its pieces";
                return shape;
            }
        }

        if (header.type != 0 && header.flags & APA_FLAG_SUB)
        {
            apa_header_t owner = header_at(header.main);
            int named = 0;
            for (u32 i = 0; owner.magic == APA_MAGIC && !(owner.flags & APA_FLAG_SUB) && i < owner.nsub; i++)
            {
                named |= owner.subs[i].start == at;
            }

            shape.loose += !named;
        }

        before = at;
        if (header.next == 0)
        {
            apa_header_t mbr = header_at(0);
            shape.problem = mbr.prev != at ? "__mbr doesn't name the last one" : NULL;
            return shape;
        }

        at = header.next;
    }
}

static void check_whole(int loose)
{
    struct shape shape = look();
    if (shape.problem != NULL)
    {
        check(shape.problem, 0);
        return;
    }

    expect("sub-partitions without their partition", shape.loose, loose);
    expect("the driver lists every entry", list(), shape.entries);
}

// --- The disks ---

static void empty_disk(void)
{
    memset(&disk, 0, sizeof(disk));
    apa_header_t mbr;
    memset(&mbr, 0, sizeof(mbr));
    mbr.magic = APA_MAGIC;
    mbr.length = PIECE;
    mbr.type = APA_TYPE_MBR;
    strcpy(mbr.id, "__mbr");
    memcpy(mbr.mbr.magic, "Sony Computer Entertainment Inc.", 32);
    mbr.mbr.version = APA_MBR_VERSION;
    put_header(0, &mbr);
    start();
    expect("a new disk's partition", make("__common", "128M", "PFS", FIO_O_CREAT), 0);
}

static void made(const char *name, const char *size, const char *type)
{
    expect(name, make(name, size, type, FIO_O_CREAT), 0);
}

static void added(const char *name, const char *size)
{
    expect(name, add(name, size), 0);
}

// Pieces between other partitions, one of them before its main partition on the disk.
static void disk_between(void)
{
    made("+GAP", "128M", "PFS");
    made("PP.A", "128M", "HDL");
    made("+VICT", "128M", "PFS");
    expect("a gap", take_away("+GAP"), 0);
    added("+VICT", "128M");
    made("PP.B", "128M", "HDL");
    added("+VICT", "256M");
    made("+KEEP", "128M", "PFS");
    added("+KEEP", "128M");
    added("+VICT", "128M");
    made("PP.C", "256M", "HDL");
}

static void disk_last(void)
{
    made("+KEEP", "128M", "PFS");
    added("+KEEP", "128M");
    made("+VICT", "512M", "PFS");
    added("+VICT", "512M");
    added("+VICT", "512M");
}

static void disk_one(void)
{
    made("+GAP", "128M", "PFS");
    made("+VICT", "128M", "PFS");
    made("+KEEP", "256M", "PFS");
    added("+KEEP", "128M");
    expect("a gap", take_away("+GAP"), 0);
}

static void disk_game(void)
{
    made("+KEEP", "128M", "PFS");
    added("+KEEP", "128M");
    made("+VICT", "1G", "HDL");
    added("+VICT", "1G");
    added("+VICT", "512M");
    added("+VICT", "128M");
    made("PP.D", "128M", "HDL");
}

// Pieces behind free partitions that don't join: of 128 and 256 MB.
static void disk_behind(void)
{
    made("+KEEP", "128M", "PFS");
    added("+KEEP", "128M");
    made("+VICT", "128M", "PFS");
    added("+VICT", "1G");
    made("PP.E", "128M", "HDL");
    added("+VICT", "1G");
}

// Pieces that join the free partitions before them, more than one.
static void disk_joined(void)
{
    made("+VICT", "128M", "PFS");
    made("+KEEP", "128M", "PFS");
    made("+GAP", "256M", "PFS");
    made("+GAP2", "128M", "PFS");
    added("+VICT", "128M");
    made("PP.F", "128M", "HDL");
    added("+VICT", "128M");
    added("+KEEP", "128M");
    expect("a gap", take_away("+GAP"), 0);
    expect("a gap", take_away("+GAP2"), 0);
}

static const struct
{
    const char *name;
    void (*fill)(void);
} disks[] = {{"pieces behind free ones", disk_behind}, {"pieces that join", disk_joined}, {"pieces between", disk_between}, {"pieces last", disk_last}, {"one piece", disk_one}, {"a game", disk_game}};

// Files in every sector a header could be read at, from after start's own header on, and in place of any older header.
static void write_over(u32 at, u32 length)
{
    for (int i = 0; i < disk.count; i++)
    {
        if (disk.lba[i] >= at + 8 && disk.lba[i] < at + length)
        {
            memset(disk.data[i], 0xA5, 512);
        }
    }
}

// --- The tests ---

// The cut remove: whatever write the power goes before, the list is whole at the next
// start, the next remove leaves no piece of the partition, and new partitions over the place, written, don't break it.
static void test_cut_remove(void)
{
    static struct disk whole;
    static struct disk base;
    for (int d = 0; d < COUNT(disks); d++)
    {
        snprintf(about, sizeof(about), "%s", disks[d].name);
        empty_disk();
        disks[d].fill();
        check_whole(0);
        base = disk;

        start();
        writes = 0;
        expect("the remove", take_away("+VICT"), 0);
        int count = writes;
        check_cache();
        check("the partition is gone", find("+VICT") == 0);
        check_whole(0);
        whole = disk;
        int held = look().held;
        check("the other stays", find("+KEEP") != 0 && header_at(find("+KEEP")).nsub == 1);

        for (int k = 1; k <= 2 * count; k++)
        {
            torn = k > count;
            int at = torn ? k - count : k;
            snprintf(about, sizeof(about), "%s, cut before write %d%s", disks[d].name, at, torn ? ", torn" : "");
            disk = base;
            start();
            writes = 0;
            cut_at = at;
            int ended = sigsetjmp(power, 1);
            if (ended == RAN)
            {
                take_away("+VICT");
                check("the power went", 0);
                continue;
            }

            start();
            expect("ended by the cut", ended, CUT);
            struct shape shape = look();
            check("the list is whole at the next start", shape.problem == NULL);
            expect("the driver lists every entry", list(), shape.entries);
            if (find("+VICT") != 0)
            {
                expect("the next remove", take_away("+VICT"), 0);
            }

            check("no partition left", find("+VICT") == 0);
            check_whole(0);
            expect("what is left, but for free ones", look().held, held);
            check_cache();

            // New partitions over every place the removed one had, each written.
            char name[8];
            for (int i = 0; i < 40; i++)
            {
                snprintf(name, sizeof(name), "+N%d", i);
                if (make(name, i < 6 ? "512M" : "128M", "PFS", FIO_O_CREAT) != 0)
                {
                    break;
                }

                u32 here = find(name);
                write_over(here, header_at(here).length);
            }

            start();
            check_whole(0);
        }

        disk = whole;
    }

    torn = 0;
}

// A game's install cut or cancelled as its sub-partitions are made: what is there goes whole.
static void test_cut_install(void)
{
    static struct disk base;
    empty_disk();
    made("+KEEP", "128M", "PFS");
    made("+VICT", "1G", "HDL");
    added("+VICT", "1G");
    base = disk;
    writes = 0;
    added("+VICT", "512M");
    int count = writes;
    expect("a cancelled install", take_away("+VICT"), 0);
    check_whole(0);
    int held = look().held;

    for (int k = 1; k <= count; k++)
    {
        snprintf(about, sizeof(about), "an install, cut before write %d", k);
        disk = base;
        start();
        writes = 0;
        cut_at = k;
        if (sigsetjmp(power, 1) == RAN)
        {
            add("+VICT", "512M");
            check("the power went", 0);
            continue;
        }

        start();
        check("the list is whole at the next start", look().problem == NULL);
        expect("the remove", take_away("+VICT"), 0);
        check_whole(0);
        expect("what is left, but for free ones", look().held, held);
        check_cache();
    }
}

// I2: a table that names another partition, or a sub-partition of another, takes neither with it.
static void test_wrong_table(void)
{
    snprintf(about, sizeof(about), "a wrong table");
    empty_disk();
    disk_between();
    u32 victim = find("+VICT");
    apa_header_t header = header_at(victim);
    apa_header_t keep = header_at(find("+KEEP"));
    header.subs[0].start = keep.start;
    header.subs[1].start = keep.subs[0].start;
    header.subs[2].start = 5000 * PIECE; // past the disk
    put_header(victim, &header);
    start();
    expect("the remove", take_away("+VICT"), 0);
    check("the other partition and its sub-partition stay",
          find("+KEEP") != 0 && header_at(keep.subs[0].start).main == keep.start);
    check_whole(0);
    check_cache();

    // Nor a partition of its own whose header says, by a sub-partition's field, that it is this one's.
    snprintf(about, sizeof(about), "a main partition that names another");
    empty_disk();
    disk_last();
    keep = header_at(find("+KEEP"));
    keep.main = find("+VICT");
    put_header(keep.start, &keep);
    start();
    expect("the remove", take_away("+VICT"), 0);
    check("it stays", find("+KEEP") != 0);
    check_whole(0);

    snprintf(about, sizeof(about), "a table of more than its room");
    empty_disk();
    disk_last();
    header = header_at(find("+VICT"));
    header.nsub = 4000;
    put_header(header.start, &header);
    start();
    expect("the remove", take_away("+VICT"), 0);
    check("the other stays", find("+KEEP") != 0);
    check_whole(0);
}

// Runs one call that a damaged list may keep going round for ever, for 2 s at most.
#define ENDS(result, call)                                                                                             \
    do                                                                                                                 \
    {                                                                                                                  \
        reads = 0;                                                                                                     \
        alarm(2);                                                                                                      \
        if (sigsetjmp(power, 1) == RAN)                                                                                      \
        {                                                                                                              \
            result = call;                                                                                             \
        }                                                                                                              \
        else                                                                                                           \
        {                                                                                                              \
            result = -9999;                                                                                            \
        }                                                                                                              \
        alarm(0);                                                                                                      \
    } while (0)

// I1, L1 and L2: a header the list can't go on from is an error for the listing and for every search, and nothing is
// written past it or because of it.
static void test_bad_headers(void)
{
    static struct disk base;
    static const char *const names[] = {"a length of 0", "a next of its own", "a next before it"};
    for (int kind = 0; kind < COUNT(names); kind++)
    {
        snprintf(about, sizeof(about), "%s", names[kind]);
        empty_disk();
        made("+FIRST", "128M", "PFS");
        made("+BAD", "128M", "PFS");
        made("+KEEP", "128M", "PFS");
        u32 at = find("+BAD");
        apa_header_t header = header_at(at);
        if (kind == 0)
        {
            header.length = 0;
        }
        else
        {
            header.next = kind == 1 ? at : find("+FIRST");
        }

        header.prev = 5 * PIECE; // a link every search repairs, but not on the way to an error
        put_header(at, &header);
        start();
        base = disk;
        writes = 0;
        volatile int result;
        ENDS(result, list());
        expect("the listing", result, -EIO);
        check_cache();
        start();
        ENDS(result, make("+KEEP", "128M", "PFS", FIO_O_CREAT));
        expect("a create of the one past it", result, -EIO);
        check_cache();
        start();
        ENDS(result, make("+NEW", "128M", "PFS", FIO_O_CREAT));
        expect("a create", result, -EIO);
        check_cache();
        start();
        ENDS(result, add("+FIRST", "128M"));
        expect("a sub-partition", result, -EIO);
        check_cache();
        start();
        ENDS(result, take_away("+KEEP"));
        expect("a remove of the one past it", result, -EIO);
        check_cache();
        start();
        ENDS(result, take_away("+FIRST"));
        expect("a remove of one before it", result, -EIO);
        check_cache();
        start();
        ENDS(result, make("+FIRST", "128M", "PFS", 0));
        expect("one before it opens", result, 0);
        check_cache();
        expect("writes", writes, 0);
        check("nothing is written", memcmp(&base, &disk, sizeof(disk)) == 0);
    }

    // What other tools leave and OPL reads: still a list.
    snprintf(about, sizeof(about), "a list with a wrong prev and a hole");
    empty_disk();
    made("+FIRST", "128M", "PFS");
    made("+HOLE", "128M", "PFS");
    made("+KEEP", "128M", "PFS");
    u32 first = find("+FIRST");
    u32 last = find("+KEEP");
    apa_header_t header = header_at(first);
    header.next = last;
    put_header(first, &header);
    start();
    expect("the listing", list(), 4);
    expect("one past the hole opens", make("+KEEP", "128M", "PFS", 0), 0);
}

// --- The list's end ---

// Partitions by hand, one after another from sector 0 on: a letter each, 'f' for a free one, with its size in 128 MB; '-' is
// a hole, which no header tells of. Only the driver's joins look at the sizes, so they needn't be on their own boundaries.
static void lay_out(const char *kinds, const int *sizes, int count)
{
    empty_disk();
    u32 at = PIECE;
    u32 before = 0;
    apa_header_t header = header_at(0);
    for (int i = 0; i < count; i++)
    {
        if (kinds[i] != '-')
        {
            header.next = at;
            put_header(before, &header);
            memset(&header, 0, sizeof(header));
            header.magic = APA_MAGIC;
            header.start = at;
            header.prev = before;
            header.length = (u32)sizes[i] * PIECE;
            header.type = kinds[i] == 'f' ? APA_TYPE_FREE : APA_TYPE_PFS;
            snprintf(header.id, sizeof(header.id), kinds[i] == 'f' ? "__empty" : "+%c", kinds[i]);
            before = at;
        }

        at += (u32)sizes[i] * PIECE;
    }

    put_header(before, &header);
    header = header_at(0);
    header.prev = before;
    put_header(0, &header);
    start();
}

// The list read to its end as the driver reads it, holes and all, which stay holes: each entry's prev is the one before it,
// __mbr's the last, and each partition of kinds but the one removed is where it was. The listing answers as many.
static void check_links(const char *kinds, const int *sizes, int count, char removed)
{
    u32 at = 0;
    u32 before = 0;
    int entries = 0;
    int found = 0;
    apa_header_t last;
    memset(&last, 0, sizeof(last));
    int last_here = 0;
    for (;;)
    {
        apa_header_t header = header_at(at);
        if (header.magic != APA_MAGIC || header.start != at || header.checksum != (u32)apaCheckSum(&header, 1)
            || (at != 0 && header.prev != before) || (header.next != 0 && header.next < at + header.length))
        {
            check("the list goes on to a header that isn't one", 0);
            return;
        }

        entries++;
        // A joined entry is one a partition could take whole, and no free one beside it is left that would join it.
        u32 place = PIECE;
        u32 gone = 0;
        int as_laid = 0;
        for (int i = 0; i < count; place += (u32)sizes[i++] * PIECE)
        {
            as_laid |= at == place && header.length == (u32)sizes[i] * PIECE;
            check("no entry takes a hole's place", kinds[i] != '-' || at >= place + (u32)sizes[i] * PIECE || at + header.length <= place);
            gone = kinds[i] == removed ? place : gone;
        }

        int here = removed != 0 && header.type == 0 && at <= gone && gone < at + header.length;
        check("a joined entry is on its own boundary, and no longer than the driver joins",
              as_laid || at == 0 || (at % header.length == 0 && header.length <= 512 * MIB));
        if (last.magic != 0 && last.type == 0 && header.type == 0 && (here || last_here))
        {
            u32 both = last.length + header.length;
            check("the free ones beside it are joined", both > 512 * MIB || (both & (both - 1)) != 0 || last.start % both != 0
                                                             || last.start + last.length != at);
        }

        last = header;
        last_here = here;
        place = PIECE;
        for (int i = 0; i < count; place += (u32)sizes[i++] * PIECE)
        {
            char name[4] = {'+', kinds[i], 0, 0};
            found += kinds[i] != 'f' && kinds[i] != '-' && kinds[i] != removed && at == place && header.type != 0
                     && header.length == (u32)sizes[i] * PIECE && strcmp(header.id, name) == 0;
        }

        before = at;
        if (header.next == 0)
        {
            break;
        }

        at = header.next;
    }

    check("a last one's delete takes the free ones before it", removed == 0 || kinds[count - 1] != removed || last.type != 0);
    int expected = 0;
    for (int i = 0; i < count; i++)
    {
        expected += kinds[i] != 'f' && kinds[i] != '-' && kinds[i] != removed;
    }

    expect("the others are where they were", found, expected);
    check("__mbr names the last one", header_at(0).prev == before);
    expect("the driver lists every entry", list(), entries);
    check("the one removed is gone", removed == 0 || find((char[]){'+', removed, 0}) == 0);
}

// The shapes a delete meets, each by its name, and then every list of up to five entries of 128, 256 and 512 MB, free or
// not, with each of its partitions deleted: the first after __mbr, the last, one before a free last entry or two of them,
// between free ones that join and that don't, and ends that are not on the next one's boundary.
static void test_delete_shapes(void)
{
    static const struct
    {
        const char *name;
        const char *kinds;
        int sizes[6];
    } shapes[] = {
        {"the last partition", "aV", {3, 4}},
        {"the last partition, two free ones before it", "affV", {1, 2, 4, 4}},
        {"before a free last entry that joins", "aVf", {1, 1, 1}},
        {"between a free one and a free last entry that all join", "afVf", {3, 2, 1, 1}},
        {"two free ones before it that join, and a free last entry that doesn't", "affVf", {3, 2, 1, 1, 1}},
        {"before two free last entries that join", "aVff", {3, 1, 1, 2}},
        {"between a free one and two free last entries", "afVff", {3, 4, 1, 1, 2}},
        {"a free last entry that doesn't join", "afVf", {1, 1, 1, 4}},
        {"the first after __mbr, before a free last entry", "Vf", {1, 1}},
        {"the only one", "V", {1}},
        {"two of 512 MB, which stay two", "abcfVd", {1, 2, 4, 4, 4, 1}},
        {"an end off 512 MB", "afVf", {1, 1, 1, 1}},
        {"behind a hole", "a-V", {1, 2, 4}},
        {"a hole after it", "afV-b", {1, 1, 1, 1, 1}},
        {"a hole before it, and a free one before that", "af-Vb", {1, 1, 1, 1, 1}},
        {"a hole between it and a free last entry", "afV-f", {3, 2, 1, 2, 1}},
    };
    for (int i = 0; i < COUNT(shapes); i++)
    {
        snprintf(about, sizeof(about), "%s", shapes[i].name);
        int count = (int)strlen(shapes[i].kinds);
        lay_out(shapes[i].kinds, shapes[i].sizes, count);
        check_links(shapes[i].kinds, shapes[i].sizes, count, 0);
        expect("the delete", take_away("+V"), 0);
        check_links(shapes[i].kinds, shapes[i].sizes, count, 'V');
        check_cache();
    }

    for (int count = 1; count <= 5; count++)
    {
        int all = 1;
        for (int i = 0; i < count; i++)
        {
            all *= 6;
        }

        for (int code = 0; code < all; code++)
        {
            char kinds[6] = "";
            int sizes[5];
            char text[24] = "";
            for (int i = 0, rest = code; i < count; i++, rest /= 6)
            {
                kinds[i] = rest % 6 < 3 ? 'f' : (char)('a' + i);
                sizes[i] = 1 << rest % 3;
                snprintf(text + strlen(text), sizeof(text) - strlen(text), " %c%d", kinds[i], sizes[i]);
            }

            for (int i = 0; i < count; i++)
            {
                if (kinds[i] != 'f')
                {
                    snprintf(about, sizeof(about), "the list%s, +%c deleted", text, kinds[i]);
                    lay_out(kinds, sizes, count);
                    expect("the delete", take_away((char[]){'+', kinds[i], 0}), 0);
                    check_links(kinds, sizes, count, kinds[i]);
                }
            }
        }
    }
}

// A free 256 MB, then the last game: an install after it starts with a free entry that aligns it.
static void end_game(void)
{
    made("PP.PREV", "256M", "HDL");
    made("+GAP", "256M", "PFS");
    made("PP.LAST", "128M", "HDL");
    expect("a gap", take_away("+GAP"), 0);
}

static void end_install(void)
{
    make("+VICT", "1G", "HDL", FIO_O_CREAT);
    add("+VICT", "512M");
}

// As end_game, but no free one before the last game.
static void end_plain(void)
{
    made("PP.PREV", "128M", "HDL");
    made("PP.LAST", "128M", "HDL");
}

// A gap before the partition and one between it and its piece, the list's last.
static void end_pieces(void)
{
    made("PP.PREV", "256M", "HDL");
    made("+GAP", "256M", "PFS");
    made("+VICT", "128M", "PFS");
    made("+GAP2", "128M", "PFS");
    added("+VICT", "128M");
    expect("a gap", take_away("+GAP"), 0);
    expect("a gap", take_away("+GAP2"), 0);
}

static void end_remove(void)
{
    take_away("+VICT");
}

// A command cut before each of its writes, the next start, and then deletes from the list's end: it stays whole after each.
static void test_cut_then_deletes(void)
{
    static const struct
    {
        const char *name;
        void (*fill)(void);
        void (*change)(void);
        const char *deletes[3];
    } cases[] = {
        {"an install after a gap and a game", end_game, end_install, {"PP.LAST", "PP.PREV", "+VICT"}},
        {"an install after a gap and a game, itself first", end_game, end_install, {"+VICT", "PP.LAST", "PP.PREV"}},
        {"an install after a game", end_plain, end_install, {"PP.LAST", "PP.PREV", "+VICT"}},
        {"a remove between gaps", end_pieces, end_remove, {"+VICT", "PP.PREV", "__common"}},
    };
    static struct disk base;
    for (int c = 0; c < COUNT(cases); c++)
    {
        snprintf(about, sizeof(about), "%s", cases[c].name);
        empty_disk();
        cases[c].fill();
        check_whole(0);
        base = disk;
        start();
        writes = 0;
        cases[c].change();
        int count = writes;
        for (int k = 1; k <= 2 * count; k++)
        {
            torn = k > count;
            int at = torn ? k - count : k;
            snprintf(about, sizeof(about), "%s, cut before write %d%s", cases[c].name, at, torn ? ", torn" : "");
            disk = base;
            start();
            writes = 0;
            cut_at = at;
            if (sigsetjmp(power, 1) == RAN)
            {
                cases[c].change();
                check("the power went", 0);
                continue;
            }

            start();
            check("the list is whole at the next start", look().problem == NULL);
            for (int i = 0; i < COUNT(cases[c].deletes); i++)
            {
                const char *name = cases[c].deletes[i];
                if (find(name) != 0)
                {
                    int held = look().held;
                    expect(name, take_away(name), name[0] == '_' ? -EACCES : 0);
                    struct shape after = look();
                    check(after.problem != NULL ? after.problem : "whole", after.problem == NULL);
                    check("it is gone", name[0] == '_' || (find(name) == 0 && after.held < held));
                    expect("the driver lists every entry", list(), after.entries);
                }
            }

            check_whole(0);
            expect("what is left: __mbr and __common", look().held, 2);
            check_cache();
        }
    }

    torn = 0;
}

// Makes, installs, deletes and removes in an order of chance, always the same one: a quarter cut at any write, plain or
// torn, a quarter with a read that fails. After each the list is whole, and every partition the command didn't name has
// the header it had.
// After a cut, a start that can't read the journal's index: it goes on exactly when the list is whole, with every partition
// and piece of before but target's in it as it was. An entry removed earlier may be listed again, where the cut change was
// about to write over its old header. The disk is then as the cut left it.
static int unread_after_cut(const struct disk *before, u32 target)
{
    static struct disk cut;
    static apa_header_t olds[70];
    copy_disk(&cut, &disk);
    struct shape shape = look();
    copy_disk(&disk, before);
    int count = 0;
    for (u32 at = 0; count < COUNT(olds); at = olds[count++].next)
    {
        olds[count] = header_at(at);
        if (olds[count].next == 0)
        {
            count++;
            break;
        }
    }

    copy_disk(&disk, &cut);
    index_unread = UNTIL_WRITTEN;
    int usable = start_driver();
    expect("a start without the journal's index", usable, shape.problem == NULL);
    if (usable)
    {
        expect("the driver lists every entry then", list(), shape.entries);
        for (int i = 1; i < count; i++)
        {
            int listed = 0;
            for (u32 at = header_at(0).next; at != 0; at = header_at(at).next)
            {
                listed |= at == olds[i].start;
            }

            apa_header_t header = header_at(olds[i].start);
            check("another partition is there still, as it was",
                  olds[i].type == 0 || (olds[i].flags & APA_FLAG_SUB ? olds[i].main : olds[i].start) == target
                      || (listed && header.type == olds[i].type && header.length == olds[i].length && header.main == olds[i].main
                          && memcmp(header.id, olds[i].id, APA_IDMAX) == 0
                          && memcmp(header.subs, olds[i].subs, sizeof(header.subs)) == 0));
        }
    }

    check_cache();
    copy_disk(&disk, &cut);
    return usable;
}

#define RANDOM_RUN 40000

static unsigned long long chance_state;

static u32 chance(u32 below)
{
    chance_state = chance_state * 6364136223846793005ull + 1442695040888963407ull;
    return (u32)(chance_state >> 33) % below;
}

static void test_random_run(void)
{
    static const char *const sizes[] = {"128M", "128M", "128M", "256M", "256M", "512M", "1G"};
    static struct disk before;
    static struct disk after;
    chance_state = 20261222;
    snprintf(about, sizeof(about), "a run of chance");
    empty_disk();
    int counts[5] = {0, 0, 0, 0, 0}; // whole removes, cuts, failed reads, full disks, starts without the journal
    for (int i = 1; i <= RANDOM_RUN; i++)
    {
        char name[8];
        snprintf(name, sizeof(name), "+R%u", chance(12));
        const char *size = sizes[chance(COUNT(sizes))];
        // More makes for some hundred operations, then more removes, so the list's end comes and goes.
        u32 make_share = i / 300 % 2 ? 3 : 6;
        u32 kind = chance(10);
        u32 trouble = chance(4);
        torn = (int)chance(2);
        snprintf(about, sizeof(about), "operation %d: %s %s %s%s", i, kind < make_share ? "a make or a piece" : "a remove", name,
                 size, trouble == 0 ? torn ? ", cut, torn" : ", cut" : trouble == 1 ? ", a read fails" : "");
        u32 target = find(name);
        copy_disk(&before, &disk);
        writes = reads = 0;
        cut_at = trouble == 0 ? 1 + (int)chance(24) : 0;
        bad_read = trouble == 1 ? 1 + (int)chance(30) : 0;
        volatile int result = 0;
        int ended = sigsetjmp(power, 1);
        if (ended == RAN)
        {
            result = kind >= make_share ? take_away(name)
                     : target == 0      ? make(name, size, chance(2) ? "HDL" : "PFS", FIO_O_CREAT | FIO_O_EXCL)
                                        : add(name, size);
        }

        cut_at = 0;
        counts[2] += bad_read != 0 && reads >= bad_read;
        int failed = bad_read != 0 && reads >= bad_read;
        bad_read = 0;
        counts[1] += ended == CUT;
        if (ended == CUT)
        {
            counts[4] += unread_after_cut(&before, target);
        }

        if (ended != RAN || chance(8) == 0)
        {
            start();
        }

        struct shape shape = look();
        if (shape.problem != NULL)
        {
            check(shape.problem, 0);
            return; // each operation after it would say so again
        }

        expect("the driver lists every entry", list(), shape.entries);
        check_cache();
        if (ended == RAN && !failed)
        {
            int full = result == -ENOSPC;
            counts[3] += full;
            check("a make that says no room, or 0", kind >= make_share ? result == (target ? 0 : -ENOENT) : result == 0 || full);
            if (kind >= make_share && target != 0)
            {
                counts[0]++;
            }
        }

        if (ended == RAN && kind >= make_share && result == 0)
        {
            check("the one removed is gone", find(name) == 0);
        }

        // Every other partition and piece is as it was, and none is left of one that isn't there.
        for (u32 at = 0;;)
        {
            apa_header_t header = header_at(at);
            if (header.flags & APA_FLAG_SUB && header.type != 0)
            {
                apa_header_t owner = header_at(header.main);
                check("a piece has its partition", owner.magic == APA_MAGIC && owner.type != 0 && !(owner.flags & APA_FLAG_SUB)
                                                      && find(owner.id) == header.main);
            }

            if (header.next == 0)
            {
                break;
            }

            at = header.next;
        }

        apa_header_t olds[70];
        int count = 0;
        copy_disk(&after, &disk);
        copy_disk(&disk, &before);
        for (u32 at = 0;; at = olds[count++].next)
        {
            olds[count] = header_at(at);
            if (olds[count].next == 0)
            {
                break;
            }
        }

        copy_disk(&disk, &after);
        for (int j = 1; j <= count; j++)
        {
            apa_header_t old = olds[j];
            u32 at = old.start;
            u32 owner = old.flags & APA_FLAG_SUB ? old.main : at;
            if (old.type != 0 && owner != target)
            {
                apa_header_t header = header_at(at);
                check("another partition stays as it was",
                      header.magic == APA_MAGIC && header.type == old.type && header.length == old.length && header.main == old.main
                          && header.nsub == old.nsub && memcmp(header.id, old.id, APA_IDMAX) == 0
                          && memcmp(header.subs, old.subs, sizeof(old.subs)) == 0);
            }
        }
    }

    torn = 0;
    snprintf(about, sizeof(about), "a run of chance");
    check("it removed, cut and failed often", counts[0] > RANDOM_RUN / 20 && counts[1] > RANDOM_RUN / 40 && counts[2] > RANDOM_RUN / 40
                                                 && counts[4] > RANDOM_RUN / 40);
    if (getenv("APA_TEST_COUNTS") != NULL)
    {
        printf("chance: %d whole removes, %d cuts, %d failed reads, %d times no room, %d starts without the journal\n", counts[0],
               counts[1], counts[2], counts[3], counts[4]);
    }
}

// I1's second lock: a create that must make the partition.
static void test_exclusive(void)
{
    snprintf(about, sizeof(about), "FIO_O_EXCL");
    empty_disk();
    disk_last();
    static struct disk base;
    base = disk;
    expect("a name the disk has", make("+KEEP", "128M", "PFS", FIO_O_CREAT | FIO_O_EXCL), -EEXIST);
    check("nothing written", memcmp(&base, &disk, sizeof(disk)) == 0);
    expect("without it the one there opens, as before", make("+KEEP", "128M", "PFS", FIO_O_CREAT), 0);
    expect("without a create it means nothing", make("+KEEP", "128M", "PFS", FIO_O_EXCL), 0);
    expect("a new name", make("+NEW", "128M", "PFS", FIO_O_CREAT | FIO_O_EXCL), 0);
    check("made", find("+NEW") != 0);
    check_cache();
    check_whole(0);
}

// A read that fails, at each of a remove's reads in turn: an error or a whole remove, never a broken list, and the next
// one ends it. The read that only notes a header's place before its write doesn't matter: the remove is the same without it.
static int same_but_journal(const struct disk *one, const struct disk *other);
static void without_journal(struct disk *d);
static void test_read_errors(void)
{
    static struct disk base;
    static struct disk removed;
    for (int d = 0; d < COUNT(disks); d++)
    {
        empty_disk();
        disks[d].fill();
        base = disk;
        start();
        reads = 0;
        expect("the remove", take_away("+VICT"), 0);
        int count = reads;
        copy_disk(&removed, &disk);
        int failed = 0;
        for (int k = 1; k <= count; k++)
        {
            snprintf(about, sizeof(about), "%s, read %d fails", disks[d].name, k);
            disk = base;
            start();
            bad_read = k;
            volatile int result;
            ENDS(result, take_away("+VICT"));
            check("the remove fails, or is whole", result == -EIO || (result == 0 && same_but_journal(&disk, &removed)));
            failed += result == -EIO;
            check_cache();
            start();
            check("the list is whole", look().problem == NULL);
            if (find("+VICT") != 0)
            {
                expect("the next remove", take_away("+VICT"), 0);
            }

            check_whole(0);
        }

        check("most reads matter", failed > count / 2);

        // One past the partition that never reads: nothing is changed.
        snprintf(about, sizeof(about), "%s, the last header never reads", disks[d].name);
        disk = base;
        start();
        bad_sector = header_at(0).prev;
        u32 victim = find("+VICT");
        u32 nsub = header_at(victim).nsub;
        volatile int result;
        ENDS(result, take_away("+VICT"));
        expect("the remove", result, -EIO);
        check("the partition is as it was", find("+VICT") == victim && header_at(victim).nsub == nsub);
        check_cache();
    }
}

static int same_disk(const struct disk *one, const struct disk *other)
{
    static const unsigned char zeros[512];
    for (int swap = 0; swap < 2; swap++)
    {
        const struct disk *a = swap ? other : one;
        const struct disk *b = swap ? one : other;
        for (int i = 0; i < a->count; i++)
        {
            const unsigned char *found = zeros;
            for (int j = 0; j < b->count; j++)
            {
                if (b->lba[j] == a->lba[i])
                {
                    found = b->data[j];
                    break;
                }
            }

            if (memcmp(a->data[i], found, 512) != 0)
            {
                return 0;
            }
        }
    }

    return 1;
}

// The journal's own sectors: its index and the headers it holds.
static int same_journal(const struct disk *was)
{
    static struct disk now;
    copy_disk(&now, &disk);
    int same = 1;
    for (u32 lba = APA_SECTOR_APAL; lba < APA_SECTOR_MIN_OSDSTART; lba++)
    {
        unsigned char before[512] = {0};
        copy_disk(&disk, was);
        const unsigned char *found = sector_at(lba, 0);
        if (found != NULL)
        {
            memcpy(before, found, 512);
        }

        copy_disk(&disk, &now);
        found = sector_at(lba, 0);
        static const unsigned char zeros[512];
        same &= memcmp(before, found != NULL ? found : zeros, 512) == 0;
    }

    return same;
}

// But for the sector where the driver notes a read that failed.
static int same_but_note(const struct disk *one, const struct disk *other)
{
    static struct disk a;
    static struct disk b;
    copy_disk(&a, one);
    copy_disk(&b, other);
    for (int i = 0; i < a.count + b.count; i++)
    {
        struct disk *d = i < a.count ? &a : &b;
        int at = i < a.count ? i : i - a.count;
        if (d->lba[at] == APA_SECTOR_SECTOR_ERROR)
        {
            memset(d->data[at], 0, 512);
        }
    }

    return same_disk(&a, &b);
}

// The disk as it is, with the headers its journal holds in their places: the change made whole.
static void make_change(void)
{
    apa_journal_t index;
    memcpy(&index, sector_at(APA_SECTOR_APAL, 1), sizeof(index));
    for (int i = 0; index.magic == APAL_MAGIC && i < index.num; i++)
    {
        apa_header_t header = header_at(APA_SECTOR_APAL_HEADERS + 2 * (u32)i);
        put_header(index.sectors[i], &header);
    }
}

// Whether the disk is, after a start, as a cut left it (cut), where the list was whole then, or with the whole change; but for
// the journal and the note of a read that failed.
static int old_or_new(const struct disk *cut)
{
    static struct disk now;
    static struct disk was;
    static struct disk with;
    copy_disk(&now, &disk);
    copy_disk(&disk, cut);
    struct shape before = look();
    copy_disk(&was, &disk);
    make_change();
    copy_disk(&with, &disk);
    copy_disk(&disk, &now);
    without_journal(&now);
    without_journal(&was);
    without_journal(&with);
    return (before.problem == NULL && same_but_note(&now, &was)) || same_but_note(&now, &with);
}

// A change cut before each of its writes, then a start whose journal replay meets one fault, at each of its reads, writes
// and flushes in turn. The list ends as it was before the change, where the cut left it so, or with the whole change. A fault
// that passes once: read or written again, at that start. A journal that never reads: the driver doesn't come up, so nothing
// more is written, the journal is as it was, and the next start ends the change (but for the journal's index:
// test_index_unread). A header of the list that never reads: the journal is gone through, as nothing says that the list is
// whole. Where it is a header's own place that takes no write, the disk can be read all the
// same: the driver comes up, holds the journal, and refuses every change.
enum { BAD_READ, BAD_WRITE, BAD_FLUSH, POWER, FAULTS };
static void test_start_faults(void)
{
    static const struct
    {
        const char *name;
        void (*fill)(void);
        void (*change)(void);
    } cases[] = {
        {"an install after a gap", end_game, end_install},
        {"a remove between gaps", end_pieces, end_remove},
        {"a remove of pieces that join", disk_joined, end_remove},
    };
    static const char *const faults[] = {"read", "write", "flush", "power cut at write"};
    static struct disk base;
    static struct disk cut;
    static struct disk mended;
    static struct disk holding;
    int replays = 0;
    int kept = 0;
    for (int c = 0; c < COUNT(cases); c++)
    {
        snprintf(about, sizeof(about), "%s", cases[c].name);
        empty_disk();
        cases[c].fill();
        copy_disk(&base, &disk);
        start();
        writes = 0;
        cases[c].change();
        int count = writes;
        for (int k = 1; k <= 2 * count; k++)
        {
            int half = k > count;
            int at = half ? k - count : k;
            snprintf(about, sizeof(about), "%s, cut before write %d%s", cases[c].name, at, half ? ", torn" : "");
            copy_disk(&disk, &base);
            start();
            writes = 0;
            cut_at = at;
            torn = half;
            if (sigsetjmp(power, 1) == RAN)
            {
                cases[c].change();
                check("the power went", 0);
                continue;
            }

            copy_disk(&cut, &disk);
            start();
            int counts[FAULTS] = {0, writes, flushes, writes};
            no_faults();
            copy_disk(&disk, &cut);
            start_driver();
            counts[BAD_READ] = reads;
            copy_disk(&mended, &disk);
            check("the list is whole", look().problem == NULL && old_or_new(&cut));
            replays += counts[BAD_WRITE] > 0;

            for (int fault = 0; fault < FAULTS; fault++)
            {
                // A read, a write: once, then lasting. A flush and a cut have no second kind but the torn cut.
                for (int i = 0; i < 2 * counts[fault]; i++)
                {
                    int n = i / 2 + 1;
                    int second = i % 2;
                    // The journal's index that never reads (the start's third read) has a rule of its own: test_index_unread.
                    if (second && (fault == BAD_FLUSH || (fault == BAD_READ && n == 3)))
                    {
                        continue;
                    }

                    snprintf(about, sizeof(about), "%.28s, cut %d%s, the start's %s %d%s", cases[c].name, at, half ? " torn" : "",
                             faults[fault], n, !second ? "" : fault == POWER ? ", torn" : ", lasting");
                    no_faults();
                    copy_disk(&disk, &cut);
                    bad_read = fault == BAD_READ ? n : 0;
                    bad_write = fault == BAD_WRITE ? n : 0;
                    bad_flush = fault == BAD_FLUSH ? n : 0;
                    cut_at = fault == POWER ? n : 0;
                    lasting = second && fault != POWER;
                    torn = second;
                    volatile int usable = 0;
                    alarm(2);
                    int ended = sigsetjmp(power, 1);
                    if (ended == RAN)
                    {
                        usable = start_driver();
                    }

                    alarm(0);
                    expect("the start ends", ended, fault == POWER ? CUT : RAN);
                    // Any read is made again, also the two before the replay, whether the disk is formatted.
                    int again = !second;
                    int held = second && fault == BAD_WRITE && bad_write_sector != APA_SECTOR_APAL;
                    int in_journal = bad_sector >= APA_SECTOR_APAL && bad_sector < APA_SECTOR_MIN_OSDSTART;
                    again |= fault == BAD_READ && n > 3 && !in_journal;
                    if (fault != POWER)
                    {
                        expect("the disk can be used", usable, again || held);
                    }

                    if (usable && held)
                    {
                        kept++;
                        check("the journal is kept", same_journal(&cut));
                        copy_disk(&holding, &disk);
                        expect("a change is refused", make("PP.THEN", "128M", "HDL", FIO_O_CREAT | FIO_O_EXCL), LOADOUT_HDD_CHANGE_HELD);
                        check("nothing is changed", same_but_note(&disk, &holding));
                        if (look().problem == NULL)
                        {
                            expect("the driver goes by the disk", list(), look().entries);
                        }
                    }
                    else if (usable)
                    {
                        check("the old list or the new one at once", old_or_new(&cut));
                    }
                    else if (fault != POWER)
                    {
                        kept++;
                        check("the journal is kept", same_journal(&cut));
                    }

                    if (second && fault == BAD_READ && n <= 2)
                    {
                        // But __mbr's header from the journal, where the disk's own can't be read (test_unread_mbr).
                        copy_disk(&holding, &disk);
                        apa_header_t mbr = header_at(0);
                        copy_disk(&disk, &cut);
                        put_header(0, &mbr);
                        check("nothing else is written", same_disk(&disk, &holding));
                        copy_disk(&disk, &holding);
                    }

                    start();
                    check("the old list or the new one at the next start", old_or_new(&cut));
                    check_cache();
                }
            }

            check_whole(look().loose);
        }
    }

    no_faults();
    torn = 0;
    snprintf(about, sizeof(about), "faults at the start");
    check("journals were replayed and kept", replays > 20 && kept > 200);
    if (getenv("APA_TEST_COUNTS") != NULL)
    {
        printf("start: %d journals replayed, %d kept after a fault\n", replays, kept);
    }
}

// A disk that takes no more writes: the remove ends.
static void test_no_writes(void)
{
    static struct disk base;
    for (int d = 0; d < COUNT(disks); d++)
    {
        snprintf(about, sizeof(about), "%s, no write lands", disks[d].name);
        empty_disk();
        disks[d].fill();
        base = disk;
        start();
        read_only = 1;
        volatile int result;
        ENDS(result, take_away("+VICT"));
        check("the remove ends", result != -9999);
        check_cache();
        check("nothing written", memcmp(&base, &disk, sizeof(disk)) == 0);
    }
}

// --- The repair of a list that lost its end (loadout_list.c) ---

static struct loadout_hdd_list told;

static int ask(int command)
{
    static iomanX_iop_file_t file;
    memset(&file, 0, sizeof(file));
    memset(&told, 0xA5, sizeof(told));
    return hddDevctl(&file, "hdd0:", command, NULL, 0, &told, sizeof(told));
}

static const char *const states[LOADOUT_LIST_STATES] = {"whole", "repairable", "unreadable", "short", "round", "more", "damaged", "piece lost", "no last", "a gap"};

static void expect_state(const char *name, unsigned expected)
{
    if (told.state != expected)
    {
        char text[96];
        snprintf(text, sizeof(text), "%s: %s, expected %s", name, told.state < LOADOUT_LIST_STATES ? states[told.state] : "?",
                 states[expected]);
        check(text, 0);
    }
}

// An entry by hand at sector at: a sub-partition of the one at owner, unless that is 0.
static void put_entry(u32 at, u32 prev, u32 next, u32 length, u16 type, u32 owner)
{
    apa_header_t header;
    memset(&header, 0, sizeof(header));
    header.magic = APA_MAGIC;
    header.start = at;
    header.prev = prev;
    header.next = next;
    header.length = length;
    header.type = type;
    header.flags = owner != 0 ? APA_FLAG_SUB : 0;
    header.main = owner;
    strcpy(header.id, type == 0 ? "__empty" : owner != 0 ? "" : "PP.OLD");
    put_header(at, &header);
}

static void put_junk(u32 at)
{
    memset(sector_at(at, 1), 0xA5, 512);
    memset(sector_at(at + 1, 1), 0xA5, 512);
}

static void link_from(u32 at, u32 next)
{
    apa_header_t header = header_at(at);
    header.next = next;
    put_header(at, &header);
}

static void name_last(u32 at)
{
    apa_header_t mbr = header_at(0);
    mbr.prev = at;
    put_header(0, &mbr);
}

// The list the broken ones start from, in 128 MB: __mbr at 0, __common 1, PP.G 2, +F 3 with pieces at 4 and 5, PP.H 6, a free
// one at 7, and the last at 8, of 256 MB: PP.L, a piece of +F's, or a free one.
enum { LAST_GAME, LAST_PIECE, LAST_FREE };
#define END (10 * PIECE)
static u32 fill_list(int last)
{
    empty_disk();
    made("PP.G", "128M", "HDL");
    made("+F", "128M", "PFS");
    added("+F", "128M");
    added("+F", "128M");
    made("PP.H", "128M", "HDL");
    made("+GAP", "128M", "PFS");
    if (last == LAST_PIECE)
    {
        added("+F", "256M");
    }
    else
    {
        made("PP.L", "256M", "HDL");
    }

    expect("a gap", take_away("+GAP"), 0);
    u32 at = header_at(0).prev;
    if (last == LAST_FREE)
    {
        put_entry(at, header_at(at).prev, 0, 2 * PIECE, 0, 0);
    }

    check("the test's list", at == 8 * PIECE && look().problem == NULL);
    return at;
}

// Where the last entry's link leads: each is what an old driver's fault, or a power cut with it, left.
static void past_nothing(u32 x)
{
    link_from(x, END);
}

static void past_files(u32 x)
{
    link_from(x, END);
    put_junk(END);
}

static void past_hole(u32 x)
{
    link_from(x, 16 * PIECE);
}

static void past_disk(u32 x)
{
    link_from(x, DISK);
}

static void past_far(u32 x)
{
    link_from(x, 0xFFFC0000u);
}

static void past_free(u32 x)
{
    link_from(x, END);
    put_entry(END, x, 0, 2 * PIECE, 0, 0);
}

static void past_frees(u32 x)
{
    link_from(x, END);
    put_entry(END, 3 * PIECE, 12 * PIECE, 2 * PIECE, 0, 0);
    put_entry(12 * PIECE, END, 16 * PIECE, 4 * PIECE, 0, 0);
}

// A piece whose partition lay where the last entry is now, written over.
static void past_piece(u32 x)
{
    link_from(x, END);
    put_entry(END, x, 0, PIECE, APA_TYPE_HDL, x + PIECE);
    put_junk(x + PIECE);
}

static void past_piece_runs_on(u32 x)
{
    link_from(x, END);
    put_entry(END, x, 11 * PIECE, PIECE, APA_TYPE_HDL, x + PIECE);
}

// The same, and its partition's old header is still there, within the last entry.
static void past_piece_old(u32 x)
{
    past_piece(x);
    put_entry(x + PIECE, x, END, PIECE, APA_TYPE_HDL, 0);
}

static void past_piece_free(u32 x)
{
    link_from(x, END);
    put_entry(END, x, 0, PIECE, APA_TYPE_PFS, 7 * PIECE);
}

// The last ones of older lists: after X where the link leads elsewhere, and past the place it leads to.
static void past_old_ones(u32 x)
{
    link_from(x, 12 * PIECE);
    put_entry(END, 7 * PIECE, 0, PIECE, APA_TYPE_HDL, 0);
    put_entry(13 * PIECE, x, 0, PIECE, APA_TYPE_HDL, 0);
    put_entry(14 * PIECE, 12 * PIECE, 0, 2 * PIECE, 0, 0);
    put_entry(16 * PIECE, 15 * PIECE, 0, PIECE, APA_TYPE_PFS, 0);
}

// Pieces whose partition's place is another's piece now, another partition with pieces of its own, and nothing.
static void past_piece_other(u32 x)
{
    link_from(x, END);
    put_entry(END, x, 11 * PIECE, PIECE, APA_TYPE_PFS, 4 * PIECE);
    put_entry(11 * PIECE, END, 12 * PIECE, PIECE, APA_TYPE_PFS, 3 * PIECE);
    put_entry(12 * PIECE, 11 * PIECE, 13 * PIECE, PIECE, 0, 0);
    put_entry(13 * PIECE, 11 * PIECE, 14 * PIECE, PIECE, APA_TYPE_HDL, 30 * PIECE);
}

static const struct
{
    const char *name;
    void (*put)(u32 x);
    int lists; // the driver's own listing still ends
} pasts[] = {
    {"nothing there", past_nothing, 0},
    {"files' bytes there", past_files, 0},
    {"nothing after a hole", past_hole, 0},
    {"the disk's end", past_disk, 0},
    {"far past the disk's end", past_far, 0},
    {"an old free entry", past_free, 1},
    {"old free entries, then nothing", past_frees, 0},
    {"a piece whose partition is written over", past_piece, 0},
    {"a piece, then nothing", past_piece_runs_on, 0},
    {"a piece whose partition's old header is there", past_piece_old, 1},
    {"a piece whose partition is free", past_piece_free, 1},
    {"pieces of others, then nothing", past_piece_other, 0},
    {"nothing, and old ones around it", past_old_ones, 0},
};

static void without_journal(struct disk *d)
{
    for (int i = 0; i < d->count; i++)
    {
        if (d->lba[i] >= APA_SECTOR_APAL && d->lba[i] < APA_SECTOR_MIN_OSDSTART)
        {
            memset(d->data[i], 0, 512);
        }
    }
}

// Both disks are the same but for the journal's sectors, which the driver writes with every change.
static int same_but_journal(const struct disk *one, const struct disk *other)
{
    static struct disk a;
    static struct disk b;
    copy_disk(&a, one);
    copy_disk(&b, other);
    without_journal(&a);
    without_journal(&b);
    return same_disk(&a, &b);
}

// An install, a delete and removes on the list as it is now: it is whole after each.
static void use_list(void)
{
    expect("an install", make("PP.NEW", "256M", "HDL", FIO_O_CREAT | FIO_O_EXCL), 0);
    expect("its piece", add("PP.NEW", "512M"), 0);
    check_whole(0);
    static const char *const names[] = {"PP.H", "PP.NEW", "PP.G", "+F", "PP.L", "PP.OLD"};
    for (int i = 0; i < COUNT(names); i++)
    {
        if (find(names[i]) != 0)
        {
            expect(names[i], take_away(names[i]), 0);
            check_whole(0);
        }
    }

    expect("what is left: __mbr and __common", look().held, 2);
}

static const char *const lasts[] = {"a game", "a piece", "a free entry"};

// The repair of the list in broken, cut before each of its writes, then the next start: as it was, or repaired; and a repair
// then ends it.
static void repair_cuts(const char *name, const struct disk *broken, const struct disk *mended, unsigned state, int count, int *landed, int *as_was)
{
    for (int k = 1; k <= 2 * count; k++)
    {
        int at = k > count ? k - count : k;
        snprintf(about, sizeof(about), "%.60s, cut before write %d%s", name, at, k > count ? ", torn" : "");
        copy_disk(&disk, broken);
        start();
        writes = 0;
        cut_at = at;
        torn = k > count;
        if (sigsetjmp(power, 1) == RAN)
        {
            ask(LOADOUT_HDD_LIST_REPAIR);
            check("the power went", 0);
            continue;
        }

        torn = 0;
        start();
        expect("the look", ask(LOADOUT_HDD_LIST_CHECK), 0);
        int whole = told.state == LOADOUT_LIST_WHOLE;
        *landed += whole;
        *as_was += !whole;
        check("as it was, or repaired", same_but_journal(&disk, whole ? mended : broken));
        expect("the repair again", ask(LOADOUT_HDD_LIST_REPAIR), 0);
        expect("repaired", told.repaired, whole ? 0 : state);
        check("repaired in the end", same_but_journal(&disk, mended));
        use_list();
    }
}

// The same with a read, a write or a flush that fails, once or from then on: an error, or a list that can't be read with
// nothing written; at the next start as it was, or repaired.
static void repair_faults(const char *name, const struct disk *broken, const struct disk *mended, unsigned state, int lists)
{
    // The writes: the journal's headers, its index, the headers' own, the journal's clearing.
    int headers = state == LOADOUT_LIST_REPAIRABLE ? 1 : 2;
    int clearing = 2 * headers + 2;
    static const char *const kinds[] = {"read", "write", "flush"};
    copy_disk(&disk, broken);
    start();
    ask(LOADOUT_HDD_LIST_CHECK);
    u32 gap = state == LOADOUT_LIST_GAP ? header_at(told.last).next : NO_SECTOR; // its signs of use are only for the user
    flushes = writes = reads = 0;
    ask(LOADOUT_HDD_LIST_REPAIR);
    int counts[3] = {reads, writes, flushes};
    for (int fault = BAD_READ; fault <= BAD_FLUSH; fault++)
    {
        for (int i = 0; i < 2 * counts[fault]; i++)
        {
            int n = i / 2 + 1;
            snprintf(about, sizeof(about), "%.60s, %s %d fails%s", name, kinds[fault], n, i % 2 ? " for good" : "");
            copy_disk(&disk, broken);
            start();
            writes = flushes = reads = 0;
            bad_read = fault == BAD_READ ? n : 0;
            bad_write = fault == BAD_WRITE ? n : 0;
            bad_flush = fault == BAD_FLUSH ? n : 0;
            lasting = i % 2;
            torn = fault == BAD_WRITE && !lasting;
            int result = ask(LOADOUT_HDD_LIST_REPAIR);
            torn = 0;
            if (result != 0)
            {
                // Past its first header it may still be made.
                int waits = fault == BAD_WRITE && lasting && n > headers + 2;
                expect("the repair", result, waits ? LOADOUT_HDD_CHANGE_HELD : -EIO);
            }
            else if (told.state == LOADOUT_LIST_UNREADABLE)
            {
                expect("writes", writes, 0);
                check("the disk is as it was", same_disk(&disk, broken));
            }
            else
            {
                expect_state("the repair", LOADOUT_LIST_WHOLE);
                int sign = fault == BAD_READ && gap != NO_SECTOR && (bad_read_at == gap + 2048 || bad_read_at == gap + 8192);
                // The first header's place is read before it is written, to know later whether a refused write changed it.
                int note = fault == BAD_READ && writes > 0 && bad_read_at == wrote_at[headers + 2];
                check("every write is tried again, and a flush, a gap's sign or the note of a place doesn't matter",
                      (fault == BAD_WRITE && !lasting) || fault == BAD_FLUSH || sign || note);
            }

            // An entry's own write: tried again, and one that lasts is left to the journal and the next start.
            int entry = fault == BAD_WRITE && n >= headers + 2 && n < clearing;
            check("the entry's write is tried again", !entry || lasting || (result == 0 && told.repaired == state));
            check("the journal's writes are tried again, and no flush stops the repair",
                  !((fault == BAD_WRITE && !lasting) || fault == BAD_FLUSH) || (result == 0 && told.repaired == state));
            int left = lasting;
            no_faults();
            if (fault == BAD_WRITE && n < headers + 2 && left)
            {
                int listed = list();
                check("the driver goes by the list that is on the disk", lists ? listed > 0 : listed == -EIO);
                check_cache();
                continue;
            }

            check_cache();
            start();
            expect("the look", ask(LOADOUT_HDD_LIST_CHECK), 0);
            check("as it was, or repaired", same_but_journal(&disk, told.state == LOADOUT_LIST_WHOLE ? mended : broken));
            // Not where it was the repair's first write: that one isn't made then.
            check("the next start ends the repair, or there is none", !(entry && left) || (told.state == LOADOUT_LIST_WHOLE) == (n > headers + 2));
            expect("the repair again", ask(LOADOUT_HDD_LIST_REPAIR), 0);
            check("repaired in the end", same_but_journal(&disk, mended));
            check_whole(0);
        }
    }
}

static void test_repair(void)
{
    static struct disk broken;
    static struct disk mended;
    static struct disk ended;
    int landed = 0;
    int as_was = 0;
    for (int last = 0; last < COUNT(lasts); last++)
    {
        for (int p = 0; p < COUNT(pasts); p++)
        {
            char name[80];
            snprintf(name, sizeof(name), "%s last, then %s", lasts[last], pasts[p].name);
            snprintf(about, sizeof(about), "%s", name);
            u32 x = fill_list(last);
            pasts[p].put(x);
            start();
            copy_disk(&broken, &disk);

            // Looked at: nothing is written.
            writes = 0;
            expect("the look", ask(LOADOUT_HDD_LIST_CHECK), 0);
            expect_state("the look", LOADOUT_LIST_REPAIRABLE);
            expect("not repaired", told.repaired, 0);
            expect("the games", told.games, last == LAST_GAME ? 3 : 2);
            expect("the partitions", told.partitions, 2);
            expect("the last entry", told.last, x);
            expect("writes", writes, 0);
            check("the disk is as it was", same_disk(&disk, &broken));
            check_cache();
            int listed = list();
            check("the listing before it", pasts[p].lists ? listed > 0 : listed == -EIO);

            // Repaired: the last entry's link, and nothing else.
            copy_disk(&disk, &broken);
            start();
            writes = 0;
            expect("the repair", ask(LOADOUT_HDD_LIST_REPAIR), 0);
            int count = writes;
            expect("the writes: the journal's three and the entry's", count, 4);
            expect_state("the repair", LOADOUT_LIST_WHOLE);
            expect("repaired", told.repaired, 1);
            expect("the games after it", told.games, last == LAST_GAME ? 3 : 2);
            check_cache();
            check_whole(0);
            copy_disk(&mended, &disk);
            copy_disk(&disk, &broken);
            link_from(x, 0);
            copy_disk(&ended, &disk);
            check("only the last entry's link changed", same_but_journal(&mended, &ended));
            copy_disk(&disk, &mended);
            writes = 0;
            expect("a second repair", ask(LOADOUT_HDD_LIST_REPAIR), 0);
            expect_state("a second repair", LOADOUT_LIST_WHOLE);
            expect("nothing left to repair", told.repaired, 0);
            expect("writes", writes, 0);
            use_list();
            copy_disk(&disk, &mended);
            start();
            use_list();

            repair_cuts(name, &broken, &mended, LOADOUT_LIST_REPAIRABLE, count, &landed, &as_was);
            repair_faults(name, &broken, &mended, LOADOUT_LIST_REPAIRABLE, pasts[p].lists);
        }
    }

    snprintf(about, sizeof(about), "the repair's cuts");
    check("they left it both ways", landed > 40 && as_was > 40);
    if (getenv("APA_TEST_COUNTS") != NULL)
    {
        printf("repair: %d cuts left it as it was, %d repaired at the next start\n", as_was, landed);
    }
}

// --- The repair of a list that lost an entry, its last one or one in the middle ---

static void put_nothing(u32 at)
{
    memset(sector_at(at, 1), 0, 512);
    memset(sector_at(at + 1, 1), 0, 512);
}

static void prev_from(u32 at, u32 prev)
{
    apa_header_t header = header_at(at);
    header.prev = prev;
    put_header(at, &header);
}

static void put_mark(u32 at, u32 mark)
{
    memcpy(sector_at(at, 1), &mark, 4);
}

// The last entry the list and __mbr name was never written: at place, after x.
static void lose_last(u32 x, u32 place)
{
    link_from(x, place);
    name_last(place);
}

// The entry at place is lost in the middle of the list; the next one still names it, or the one before it.
static void lose_middle(u32 place, int to_before)
{
    u32 before = header_at(place).prev;
    u32 after = header_at(place).next;
    put_nothing(place);
    if (to_before)
    {
        prev_from(after, before);
    }
}

// PP.OLD after the last entry, so that one can be lost too.
static void add_last(u32 x)
{
    link_from(x, END);
    put_entry(END, x, 0, PIECE, APA_TYPE_HDL, 0);
    name_last(END);
}

static void last_never_written(void) { lose_last(fill_list(LAST_GAME), END); }
static void last_after_a_piece(void) { lose_last(fill_list(LAST_PIECE), END); }
static void last_after_a_free_one(void) { lose_last(fill_list(LAST_FREE), END); }

static void last_files(void)
{
    last_never_written();
    put_junk(END);
    put_junk(END + 2048);
    put_junk(END + 8192);
}

// The rest of older partitions there, past the place itself: one that was the last once, after the same X, one that followed
// another, and a free one after the place with nothing in use behind it.
static void last_old_ones(void)
{
    u32 x = fill_list(LAST_FREE);
    lose_last(x, 12 * PIECE);
    put_entry(13 * PIECE, x, 0, PIECE, APA_TYPE_HDL, 0);
    put_entry(14 * PIECE, 12 * PIECE, 0, 2 * PIECE, 0, 0);
    put_entry(16 * PIECE, 15 * PIECE, 0, PIECE, APA_TYPE_PFS, 0);
}

static void last_right_before_the_end(void) { lose_last(fill_list(LAST_GAME), DISK - 1); }

static void last_at_the_disks_end(void) { lose_last(fill_list(LAST_GAME), DISK - 8193); }

static void middle_game(void)
{
    fill_list(LAST_GAME);
    lose_middle(6 * PIECE, 0);
}

static void middle_game_both(void)
{
    fill_list(LAST_PIECE);
    lose_middle(6 * PIECE, 1);
}

static void middle_free(void)
{
    fill_list(LAST_GAME);
    lose_middle(7 * PIECE, 1);
    put_junk(7 * PIECE);
}

static void middle_first(void)
{
    fill_list(LAST_GAME);
    lose_middle(PIECE, 0);
}

static void middle_after_a_free_one(void)
{
    add_last(fill_list(LAST_GAME));
    lose_middle(8 * PIECE, 1);
}

// The one after the lost one is the last, and free.
static void middle_before_a_free_last(void)
{
    fill_list(LAST_FREE);
    lose_middle(7 * PIECE, 0);
}

// A cut while a free entry of 1 GB is halved: X has its new length and link, the new half isn't there; older headers are.
static void middle_split(void)
{
    u32 x = fill_list(LAST_GAME);
    link_from(x, 16 * PIECE);
    put_entry(16 * PIECE, x, 20 * PIECE, 4 * PIECE, 0, 0);
    put_entry(24 * PIECE, 16 * PIECE, 0, PIECE, APA_TYPE_HDL, 0);
    name_last(24 * PIECE);
    put_entry(21 * PIECE, 17 * PIECE, 22 * PIECE, PIECE, APA_TYPE_HDL, 0);
    put_entry(22 * PIECE, 21 * PIECE, 24 * PIECE, PIECE, 0, 0);
}

static const struct
{
    const char *name;
    void (*put)(void);
    unsigned state;
    u32 last;  // X, in 128 MB
    u32 after; // Q
    int games, partitions, games_back, partitions_back;
} losts[] = {
    {"the last never written, after a game", last_never_written, LOADOUT_LIST_NO_LAST, 8, 0, 3, 2, 0, 0},
    {"the last never written, after a piece", last_after_a_piece, LOADOUT_LIST_NO_LAST, 8, 0, 2, 2, 0, 0},
    {"the last never written, after a free one", last_after_a_free_one, LOADOUT_LIST_NO_LAST, 8, 0, 2, 2, 0, 0},
    {"files' bytes in the last one's place", last_files, LOADOUT_LIST_NO_LAST, 8, 0, 3, 2, 0, 0},
    {"older ones past the last one's place", last_old_ones, LOADOUT_LIST_NO_LAST, 8, 0, 2, 2, 0, 0},
    {"the last one's place where none fits", last_at_the_disks_end, LOADOUT_LIST_NO_LAST, 8, 0, 3, 2, 0, 0},
    {"the last one's place in the last sector", last_right_before_the_end, LOADOUT_LIST_NO_LAST, 8, 0, 3, 2, 0, 0},
    {"a game lost in the middle", middle_game, LOADOUT_LIST_GAP, 5, 7, 1, 2, 1, 0},
    {"a game lost before a free one and a piece", middle_game_both, LOADOUT_LIST_GAP, 5, 7, 1, 2, 0, 0},
    {"a free one lost in the middle", middle_free, LOADOUT_LIST_GAP, 6, 8, 2, 2, 1, 0},
    {"the first one lost", middle_first, LOADOUT_LIST_GAP, 0, 2, 0, 0, 3, 1},
    {"one lost after a free one", middle_after_a_free_one, LOADOUT_LIST_GAP, 7, 10, 2, 2, 1, 0},
    {"one lost before a free last one", middle_before_a_free_last, LOADOUT_LIST_GAP, 6, 8, 2, 2, 0, 0},
    {"a free one cut while it was halved", middle_split, LOADOUT_LIST_GAP, 16, 24, 3, 2, 1, 0},
};

static int within_list(u32 from, u32 to)
{
    for (u32 at = 0;;)
    {
        apa_header_t header = header_at(at);
        if (at < to && at + header.length > from)
        {
            return 1;
        }

        if (header.next <= at)
        {
            return 0;
        }

        at = header.next;
    }
}

// The hole a repair leaves, whatever is installed and removed beside it while a list goes on after it: no entry takes its
// place, and the list stays whole.
static void check_hole(u32 from, u32 to)
{
    char name[16];
    int result = 0;
    int count = -1;
    while (result == 0)
    {
        count++;
        snprintf(name, sizeof(name), "+N%d", count);
        result = make(name, count % 3 ? "128M" : "512M", "PFS", FIO_O_CREAT);
        check("no new one in the hole", !within_list(from, to));
    }

    expect("the disk is full", result, -ENOSPC);
    check_whole(0);
    for (int i = 0; i < count - 1; i += 2) // the last one keeps the end where it is
    {
        snprintf(name, sizeof(name), "+N%d", i);
        expect(name, take_away(name), 0);
        check_whole(0);
        check("no free one in the hole", !within_list(from, to));
    }

    static const char *const names[] = {"PP.H", "PP.L", "PP.G", "PP.OLD", "+F"};
    for (int i = 0; i < COUNT(names); i++)
    {
        if (find(names[i]) != 0)
        {
            expect(names[i], take_away(names[i]), 0);
            check_whole(0);
            check("nor once its neighbours are gone", !within_list(from, to));
        }
    }

    expect("an install again", make("PP.NEW", "256M", "HDL", FIO_O_CREAT | FIO_O_EXCL), 0);
    check("nor then", !within_list(from, to));
    check_whole(0);
}

static void test_repair_lost_entry(void)
{
    static struct disk broken;
    static struct disk mended;
    static struct disk linked;
    int landed = 0;
    int as_was = 0;
    for (int i = 0; i < COUNT(losts); i++)
    {
        unsigned state = losts[i].state;
        u32 x = losts[i].last * PIECE;
        u32 q = losts[i].after * PIECE;
        snprintf(about, sizeof(about), "%s", losts[i].name);
        losts[i].put();
        hole = state == LOADOUT_LIST_GAP;
        start();
        copy_disk(&broken, &disk);

        writes = 0;
        expect("the look", ask(LOADOUT_HDD_LIST_CHECK), 0);
        expect_state("the look", state);
        expect("not repaired", told.repaired, 0);
        expect("the games", told.games, losts[i].games);
        expect("the partitions", told.partitions, losts[i].partitions);
        expect("the games to come back", told.games_back, losts[i].games_back);
        expect("the partitions to come back", told.partitions_back, losts[i].partitions_back);
        expect("a sign of use", told.signs, 0);
        expect("the last entry", told.last, x);
        expect("the one after the hole", told.after, q);
        expect("writes", writes, 0);
        check("the disk is as it was", same_disk(&disk, &broken));
        check_cache();
        expect("the listing before it", list(), -EIO);

        copy_disk(&disk, &broken);
        start();
        writes = 0;
        expect("the repair", ask(LOADOUT_HDD_LIST_REPAIR), 0);
        int count = writes;
        expect("the writes: the journal's four and the two headers", count, 6);
        expect_state("the repair", LOADOUT_LIST_WHOLE);
        expect("repaired", told.repaired, state);
        expect("the games after it", told.games, losts[i].games + losts[i].games_back);
        expect("the partitions after it", told.partitions, losts[i].partitions + losts[i].partitions_back);
        expect("the games that came back", told.games_back, losts[i].games_back);
        expect("the partitions that came back", told.partitions_back, losts[i].partitions_back);
        check_cache();
        check_whole(0);
        copy_disk(&mended, &disk);
        copy_disk(&disk, &broken);
        link_from(x, q);
        state == LOADOUT_LIST_GAP ? prev_from(q, x) : name_last(x);
        copy_disk(&linked, &disk);
        check("only the two links changed", same_but_journal(&mended, &linked));
        copy_disk(&disk, &mended);
        writes = 0;
        expect("a second repair", ask(LOADOUT_HDD_LIST_REPAIR), 0);
        expect_state("a second repair", LOADOUT_LIST_WHOLE);
        expect("nothing left to repair", told.repaired, 0);
        expect("writes", writes, 0);
        if (losts[i].put != middle_first) // __common was the one lost
        {
            use_list();
            repair_cuts(losts[i].name, &broken, &mended, state, count, &landed, &as_was);
        }

        repair_faults(losts[i].name, &broken, &mended, state, 0);

        // With one of the two headers written and no journal to go by, a repair still mends the list.
        snprintf(about, sizeof(about), "%s: half a repair, the journal lost", losts[i].name);
        copy_disk(&disk, &broken);
        start();
        writes = 0;
        cut_at = 5;
        if (sigsetjmp(power, 1) == RAN)
        {
            ask(LOADOUT_HDD_LIST_REPAIR);
        }

        without_journal(&disk);
        start();
        expect("the repair", ask(LOADOUT_HDD_LIST_REPAIR), 0);
        check("one it knows", told.repaired == (unsigned)(state == LOADOUT_LIST_GAP ? LOADOUT_LIST_GAP : LOADOUT_LIST_REPAIRABLE));
        check("the same in the end", same_but_journal(&disk, &mended));
        if (state == LOADOUT_LIST_GAP)
        {
            snprintf(about, sizeof(about), "%s: the hole", losts[i].name);
            copy_disk(&disk, &mended);
            start();
            check_hole(x + header_at(x).length, q);
        }
    }

    hole = 0;
    snprintf(about, sizeof(about), "the cuts of a repair of two headers");
    check("they left it both ways", landed > 60 && as_was > 60);
    if (getenv("APA_TEST_COUNTS") != NULL)
    {
        printf("repair: of two headers, %d cuts left it as it was, %d repaired at the next start\n", as_was, landed);
    }
}

// A list no repair touches, looked at and then asked for: the answer, nothing repaired, no write, the disk byte for byte.
static void refuse(const char *name, unsigned state)
{
    static struct disk was;
    snprintf(about, sizeof(about), "%s", name);
    u32 sector = bad_sector;
    no_faults();
    start_driver(); // with a damaged __mbr it says that the disk can't be used
    bad_sector = sector;
    copy_disk(&was, &disk);
    writes = 0;
    for (int i = 0; i < 2; i++)
    {
        volatile int result;
        ENDS(result, ask(i ? LOADOUT_HDD_LIST_REPAIR : LOADOUT_HDD_LIST_CHECK));
        expect("the answer", result, 0);
        expect_state(i ? "the repair" : "the look", state);
        expect("repaired", told.repaired, 0);
        check("nothing said to come back", told.after == 0 && told.games_back == 0 && told.partitions_back == 0 && told.signs == 0);
    }

    expect("writes", writes, 0);
    check("the disk is as it was", same_disk(&disk, &was));
    check_cache();
    bad_sector = NO_SECTOR;
}

static void test_refuse_short(void)
{
    // __mbr names an entry the list doesn't come to: a game may have been there.
    fill_list(LAST_GAME);
    name_last(END);
    refuse("the list ends before the entry __mbr names", LOADOUT_LIST_SHORT);
    fill_list(LAST_GAME);
    name_last(DISK + PIECE);
    refuse("__mbr names a place past the disk", LOADOUT_LIST_SHORT);
    fill_list(LAST_GAME);
    name_last(9 * PIECE);
    refuse("__mbr names a place within the last game", LOADOUT_LIST_SHORT);
    fill_list(LAST_GAME);
    name_last(0);
    refuse("__mbr names none, and there are some", LOADOUT_LIST_DAMAGED);
    link_from(0, END);
    refuse("__mbr names none, and leads to nothing", LOADOUT_LIST_DAMAGED);
}

// A sector that doesn't read: every one the look needs.
static void test_refuse_unread(void)
{
    for (u32 at = 0; at <= 8; at++)
    {
        past_nothing(fill_list(LAST_GAME));
        bad_sector = at * PIECE;
        refuse("a header that doesn't read", LOADOUT_LIST_UNREADABLE);
    }

    static void (*const puts[])(u32) = {past_nothing, past_free, past_piece};
    for (int i = 0; i < COUNT(puts); i++)
    {
        puts[i](fill_list(LAST_GAME));
        bad_sector = END;
        refuse("what lies past the end doesn't read", LOADOUT_LIST_UNREADABLE);
    }

    past_piece_other(fill_list(LAST_GAME));
    bad_sector = 30 * PIECE;
    refuse("where a piece's partition was doesn't read", LOADOUT_LIST_UNREADABLE);
    past_nothing(fill_list(LAST_PIECE));
    name_last(7 * PIECE);
    link_from(7 * PIECE, END);
    bad_sector = 8 * PIECE;
    refuse("a piece off the list that doesn't read", LOADOUT_LIST_UNREADABLE);
}

// +F names a piece that isn't on the list up to the last one, or isn't its own there: its place would be free after a repair,
// and the next install would lie over it.
static void test_refuse_lost_piece(void)
{
    static const char *const names[] = {"its header lost", "its header free", "its header right, but past the link",
                                        "a header with a wrong sum", "the piece of another", "a partition there"};
    for (int i = 0; i < COUNT(names); i++)
    {
        fill_list(LAST_PIECE);
        name_last(7 * PIECE);
        apa_header_t piece = header_at(8 * PIECE);
        link_from(7 * PIECE, i == 0 || i == 1 ? 8 * PIECE : END);
        switch (i)
        {
        case 0: put_junk(8 * PIECE); break;
        case 1: put_entry(8 * PIECE, 7 * PIECE, 0, 2 * PIECE, 0, 0); break;
        case 2: break;
        case 3: sector_at(8 * PIECE, 0)[88] ^= 1; break;
        case 4: piece.main = 2 * PIECE; put_header(8 * PIECE, &piece); break;
        default: put_entry(8 * PIECE, 7 * PIECE, 0, 2 * PIECE, APA_TYPE_PFS, 0); break;
        }

        char name[80];
        snprintf(name, sizeof(name), "a piece past the end, %s", names[i]);
        refuse(name, LOADOUT_LIST_PIECE_LOST);
    }

    // On the list, but not +F's own; or a table that names no piece at all.
    static const u32 wrong[] = {0, 2, 3, 6, 7, 20, DISK / PIECE, DISK / PIECE + 5};
    for (int i = 0; i < COUNT(wrong); i++)
    {
        past_nothing(fill_list(LAST_GAME));
        apa_header_t owner = header_at(3 * PIECE);
        owner.subs[1].start = wrong[i] * PIECE;
        put_header(3 * PIECE, &owner);
        refuse("a table that names what isn't its piece", LOADOUT_LIST_PIECE_LOST);
    }

    past_nothing(fill_list(LAST_GAME));
    apa_header_t owner = header_at(3 * PIECE);
    owner.subs[1].start = 5 * PIECE + 8;
    put_header(3 * PIECE, &owner);
    put_entry(5 * PIECE + 8, 0, 0, PIECE, APA_TYPE_PFS, 3 * PIECE);
    refuse("a piece within another", LOADOUT_LIST_PIECE_LOST);

    // The game's piece at 5 in a hole of the list, its header right.
    past_nothing(fill_list(LAST_GAME));
    link_from(4 * PIECE, 6 * PIECE);
    apa_header_t next = header_at(6 * PIECE);
    next.prev = 4 * PIECE;
    put_header(6 * PIECE, &next);
    refuse("a piece in a hole of the list", LOADOUT_LIST_PIECE_LOST);

    past_nothing(fill_list(LAST_GAME));
    owner = header_at(3 * PIECE);
    owner.nsub = 4000;
    put_header(3 * PIECE, &owner);
    refuse("a table of more than its room", LOADOUT_LIST_DAMAGED);

    // A piece no table names is no reason: a remove cut short leaves them.
    past_nothing(fill_list(LAST_GAME));
    owner = header_at(3 * PIECE);
    owner.nsub = 0;
    put_header(3 * PIECE, &owner);
    start();
    expect("the look", ask(LOADOUT_HDD_LIST_CHECK), 0);
    expect_state("a table without its pieces", LOADOUT_LIST_REPAIRABLE);
}

// A partition or a game past the end, at once or after free entries and pieces, and pieces of one that is there.
static void test_refuse_more(void)
{
    static const u16 types[] = {APA_TYPE_HDL, APA_TYPE_PFS, APA_TYPE_MBR, 0x0083};
    for (int i = 0; i < COUNT(types); i++)
    {
        u32 x = fill_list(i % 3);
        link_from(x, END);
        put_entry(END, x, 0, PIECE, types[i], 0);
        refuse("a partition past the end", LOADOUT_LIST_MORE);
        past_frees(fill_list(i % 3));
        put_entry(16 * PIECE, 12 * PIECE, 20 * PIECE, PIECE, types[i], 0);
        refuse("a partition after free entries", LOADOUT_LIST_MORE);
    }

    past_piece_runs_on(fill_list(LAST_FREE));
    put_entry(11 * PIECE, END, 0, PIECE, APA_TYPE_HDL, 0);
    refuse("a partition after a piece", LOADOUT_LIST_MORE);

    fill_list(LAST_PIECE);
    name_last(7 * PIECE);
    refuse("a piece its partition names", LOADOUT_LIST_MORE);
    link_from(8 * PIECE, END);
    refuse("a piece its partition names, then nothing", LOADOUT_LIST_MORE);
    apa_header_t owner = header_at(3 * PIECE);
    owner.nsub = 0;
    memset(owner.subs, 0, sizeof(owner.subs));
    put_header(3 * PIECE, &owner);
    refuse("a piece of a partition whose remove was cut", LOADOUT_LIST_MORE);
    owner.nsub = 4000;
    put_header(3 * PIECE, &owner);
    refuse("a piece of a partition with a damaged table", LOADOUT_LIST_MORE);

    u32 x = fill_list(LAST_GAME);
    link_from(x, END);
    put_entry(END, x, 0, PIECE, APA_TYPE_HDL, 20 * PIECE);
    put_entry(20 * PIECE, END, 0, PIECE, APA_TYPE_HDL, 0);
    refuse("a piece whose partition lies past it, off the list", LOADOUT_LIST_MORE);
    x = fill_list(LAST_GAME);
    link_from(5 * PIECE, 7 * PIECE);
    apa_header_t gap = header_at(7 * PIECE);
    gap.prev = 5 * PIECE;
    put_header(7 * PIECE, &gap);
    link_from(x, END);
    put_entry(END, x, 0, PIECE, APA_TYPE_HDL, 6 * PIECE);
    refuse("a piece whose partition is in a hole of the list", LOADOUT_LIST_MORE);
}

// Where a piece's partition lay there is a header, but not a right one: it may be the partition's.
static void refuse_bad_owner(void)
{
    past_piece_other(fill_list(LAST_GAME));
    put_entry(30 * PIECE, 0, 0, PIECE, APA_TYPE_HDL, 0);
    sector_at(30 * PIECE, 0)[88] ^= 1;
    refuse("where a piece's partition was is a damaged header", LOADOUT_LIST_DAMAGED);
}

// __mbr's own header right by its sum, but marked free or a sub-partition.
static void refuse_mbr(void)
{
    for (int i = 0; i < 2; i++)
    {
        past_nothing(fill_list(LAST_GAME));
        apa_header_t mbr = header_at(0);
        mbr.type = i == 0 ? APA_TYPE_FREE : mbr.type;
        mbr.flags |= i == 0 ? 0 : APA_FLAG_SUB;
        put_header(0, &mbr);
        refuse(i == 0 ? "__mbr marked free" : "__mbr marked a piece", LOADOUT_LIST_DAMAGED);
    }
}

static void test_refuse_round(void)
{
    for (u32 back = 1; back <= 8; back++)
    {
        link_from(fill_list(LAST_GAME), back * PIECE);
        refuse("the last one leads back", LOADOUT_LIST_ROUND);
    }

    fill_list(LAST_GAME);
    link_from(6 * PIECE, 2 * PIECE);
    refuse("one before it leads back", LOADOUT_LIST_ROUND);
    past_frees(fill_list(LAST_GAME));
    link_from(12 * PIECE, END);
    refuse("what lies past the end goes round", LOADOUT_LIST_ROUND);
}

static void test_refuse_damaged(void)
{
    link_from(fill_list(LAST_GAME), 9 * PIECE);
    refuse("the last one leads into itself", LOADOUT_LIST_DAMAGED);
    static const u32 entries[] = {0, 1, 2, 3, 4, 5, 6, 7, 8, 10};
    for (int i = 0; i < COUNT(entries); i++)
    {
        u32 at = entries[i] * PIECE;
        past_free(fill_list(LAST_GAME));
        sector_at(at + 1, 1)[300] ^= 1;
        refuse("a header with a wrong sum", LOADOUT_LIST_DAMAGED);
        if (at == 0)
        {
            continue;
        }

        past_free(fill_list(LAST_GAME));
        apa_header_t header = header_at(at);
        header.start += PIECE;
        put_header(at, &header);
        refuse("a header of another place", LOADOUT_LIST_DAMAGED);
        header.start = at;
        header.length = 0;
        put_header(at, &header);
        refuse("a length of 0", LOADOUT_LIST_DAMAGED);
        if (at < END)
        {
            past_nothing(fill_list(LAST_GAME));
            header = header_at(at);
            header.prev += PIECE;
            put_header(at, &header);
            refuse("a link that doesn't agree", LOADOUT_LIST_DAMAGED);
        }
    }

    past_nothing(fill_list(LAST_GAME));
    apa_header_t wide = header_at(5 * PIECE);
    wide.length = 2 * PIECE;
    put_header(5 * PIECE, &wide);
    refuse("two that overlap", LOADOUT_LIST_DAMAGED);
    past_frees(fill_list(LAST_GAME));
    put_entry(END, 8 * PIECE, 11 * PIECE, 2 * PIECE, 0, 0);
    put_entry(11 * PIECE, END, 0, PIECE, 0, 0);
    refuse("two past the end that overlap", LOADOUT_LIST_DAMAGED);

    u32 x = fill_list(LAST_GAME);
    wide = header_at(x);
    wide.length = DISK;
    wide.next = x + DISK;
    put_header(x, &wide);
    refuse("a last one that ends past the disk", LOADOUT_LIST_DAMAGED);
    wide.length = 0xFFFFFFFFu;
    put_header(x, &wide);
    refuse("a last one of the longest length", LOADOUT_LIST_DAMAGED);

    x = fill_list(LAST_GAME);
    link_from(x, END);
    for (u32 i = 0; i < 129; i++)
    {
        put_entry(END + i * 8, x, END + (i + 1) * 8, 8, 0, 0);
    }

    refuse("more past the end than a cut leaves", LOADOUT_LIST_DAMAGED);

    // A piece in the list whose partition is gone and written over: the listing would stop there after a repair too.
    past_nothing(fill_list(LAST_PIECE));
    apa_header_t loose = header_at(4 * PIECE);
    loose.main = 20 * PIECE;
    put_header(4 * PIECE, &loose);
    put_junk(20 * PIECE);
    refuse("a piece in the list without its partition", LOADOUT_LIST_DAMAGED);
    bad_sector = 20 * PIECE;
    refuse("a piece in the list whose partition doesn't read", LOADOUT_LIST_UNREADABLE);
}

// An entry in use that says it follows the place where the list stops, or one whose link leads elsewhere: __mbr was behind,
// and a repair would give that entry's place away. Both kinds: X's link to N, which __mbr names too (last), or doesn't.
static void test_refuse_followed(void)
{
    static const struct
    {
        const char *name;
        u16 type;
        u32 main;
    } kinds[] = {{"a game", APA_TYPE_HDL, 0}, {"files", APA_TYPE_PFS, 0}, {"one of another kind", 0x0083, 0}, {"a piece", APA_TYPE_PFS, 3}};
    char name[80];
    disk_size = 0x8000000;
    for (int last = 0; last < 2; last++)
    {
        unsigned state = last ? LOADOUT_LIST_SHORT : LOADOUT_LIST_MORE;
        const char *which = last ? "the last one lost" : "a link past the end";
        void (*const break_it)(u32, u32) = last ? lose_last : link_from;
        for (int i = 0; i < COUNT(kinds); i++)
        {
            for (u32 length = 0x4000; length <= 0x4000000; length <<= 1) // 8 MB to 32 GB
            {
                break_it(fill_list(LAST_GAME), END);
                put_entry(END + length, END, 0, PIECE, kinds[i].type, kinds[i].main * PIECE);
                snprintf(name, sizeof(name), "%s, %s that follows it by %u MB", which, kinds[i].name, (unsigned)(length / MIB));
                refuse(name, state);
            }

            // Behind free ones; and right after X, whose link is the wrong one.
            break_it(fill_list(LAST_FREE), END);
            put_entry(12 * PIECE, END, 0, 4 * PIECE, 0, 0);
            put_entry(16 * PIECE, 12 * PIECE, 20 * PIECE, PIECE, 0, 0);
            put_entry(17 * PIECE, 16 * PIECE, 0, PIECE, kinds[i].type, kinds[i].main * PIECE);
            snprintf(name, sizeof(name), "%s, %s behind free ones after it", which, kinds[i].name);
            refuse(name, state);
            u32 x = fill_list(LAST_GAME);
            break_it(x, 16 * PIECE);
            put_entry(END, x, 0, PIECE, kinds[i].type, kinds[i].main * PIECE);
            snprintf(name, sizeof(name), "%s, %s right after the one before", which, kinds[i].name);
            refuse(name, state);
        }

        break_it(fill_list(LAST_GAME), END);
        put_entry(END + PIECE, END, 0, PIECE, APA_TYPE_HDL, 0);
        sector_at(END + PIECE, 0)[88] ^= 1;
        snprintf(name, sizeof(name), "%s, a damaged one that follows it", which);
        refuse(name, LOADOUT_LIST_DAMAGED);
        break_it(fill_list(LAST_GAME), END);
        bad_sector = END + 2 * PIECE;
        snprintf(name, sizeof(name), "%s, and a place after it that doesn't read", which);
        refuse(name, LOADOUT_LIST_UNREADABLE);
    }

    // More free ones after it than are looked through, a game behind them; one fewer, with the game and without it.
    for (int last = 0; last < 2; last++)
    {
        for (int i = 0; i < 3; i++)
        {
            (last ? lose_last : link_from)(fill_list(LAST_GAME), END);
            u32 at = END;
            for (int count = i == 0 ? 128 : 127; count > 0; count--, at += 0x4000)
            {
                put_entry(at + 0x4000, at, 0, 0x4000, 0, 0);
            }

            if (i < 2)
            {
                put_entry(at + 0x4000, at, 0, PIECE, APA_TYPE_HDL, 0);
            }

            snprintf(name, sizeof(name), "%s, %d free ones after it%s", last ? "the last one lost" : "a link past the end", i == 0 ? 128 : 127,
                     i < 2 ? ", then a game" : "");
            if (i < 2)
            {
                refuse(name, i == 0 ? LOADOUT_LIST_DAMAGED : last ? LOADOUT_LIST_SHORT : LOADOUT_LIST_MORE);
                continue;
            }

            snprintf(about, sizeof(about), "%s", name);
            start();
            expect("the repair", ask(LOADOUT_HDD_LIST_REPAIR), 0);
            expect_state("the repair", LOADOUT_LIST_WHOLE);
        }
    }

    // Free ones past the end: the link of one is the wrong one, or it has none.
    static const u32 nexts[] = {0, 24};
    for (int i = 0; i < COUNT(nexts); i++)
    {
        u32 x = fill_list(LAST_GAME);
        link_from(x, END);
        put_entry(END, x, nexts[i] * PIECE, 2 * PIECE, 0, 0);
        put_entry(12 * PIECE, END, 0, PIECE, APA_TYPE_HDL, 0);
        refuse("a game after a free one past the end that leads elsewhere", LOADOUT_LIST_MORE);
    }

    disk_size = DISK;
}

static void test_refuse_lost_last(void)
{
    static const struct
    {
        const char *name;
        u32 at;
        u32 mark;
    } signs[] = {{"a game's header there", 2048, 0xDEADFEED}, {"a file system there", 8192, 0x50465300}, {"a file system's copy there", 8193, 0x50465300}};
    for (int i = 0; i < COUNT(signs); i++)
    {
        last_never_written();
        put_mark(END + signs[i].at, signs[i].mark);
        refuse(signs[i].name, LOADOUT_LIST_SHORT);
        bad_sector = END + (signs[i].at & ~1u);
        refuse("a sign that doesn't read", LOADOUT_LIST_UNREADABLE);
    }

    // The signs count at the place the link names, not where the one before ends.
    for (int i = 0; i < COUNT(signs); i++)
    {
        lose_last(fill_list(LAST_GAME), 12 * PIECE);
        put_mark(12 * PIECE + signs[i].at, signs[i].mark);
        refuse(signs[i].name, LOADOUT_LIST_SHORT);
        lose_last(fill_list(LAST_GAME), 12 * PIECE);
        put_mark(END + signs[i].at, signs[i].mark);
        snprintf(about, sizeof(about), "%s, but right after the one before", signs[i].name);
        start();
        expect("the look", ask(LOADOUT_HDD_LIST_CHECK), 0);
        expect_state("the look", LOADOUT_LIST_NO_LAST);
    }

    last_never_written();
    bad_sector = END;
    refuse("the last one's place doesn't read", LOADOUT_LIST_UNREADABLE);
    last_never_written();
    put_entry(END, 8 * PIECE, 0, PIECE, APA_TYPE_HDL, 0);
    sector_at(END, 0)[88] ^= 1;
    refuse("a last one with a wrong sum", LOADOUT_LIST_DAMAGED);
    lose_last(fill_list(LAST_GAME), DISK);
    refuse("a last one at the disk's end", LOADOUT_LIST_SHORT);
    fill_list(LAST_GAME);
    name_last(END);
    refuse("the list ends before the last one", LOADOUT_LIST_SHORT);
    fill_list(LAST_GAME);
    link_from(7 * PIECE, END);
    refuse("a link past the last one, which is there", LOADOUT_LIST_SHORT);
    lose_last(fill_list(LAST_GAME), 9 * PIECE);
    refuse("a last one within the one before", LOADOUT_LIST_DAMAGED);
    empty_disk();
    put_nothing(PIECE);
    refuse("the only one lost", LOADOUT_LIST_SHORT);

    // +F's own piece is the one lost; a piece whose partition lay there, or past it.
    fill_list(LAST_PIECE);
    put_nothing(8 * PIECE);
    refuse("a last piece its partition names", LOADOUT_LIST_PIECE_LOST);
    static const u32 owners[] = {10, 14};
    for (int i = 0; i < COUNT(owners); i++)
    {
        last_never_written();
        put_entry(7 * PIECE, 6 * PIECE, 8 * PIECE, PIECE, APA_TYPE_PFS, owners[i] * PIECE);
        if (owners[i] != 10)
        {
            put_entry(owners[i] * PIECE, 8 * PIECE, 0, PIECE, APA_TYPE_PFS, 0);
        }

        refuse("a piece of one past the end", owners[i] == 10 ? LOADOUT_LIST_DAMAGED : LOADOUT_LIST_SHORT);
    }

    last_never_written();
    apa_header_t wide = header_at(5 * PIECE);
    wide.length = 2 * PIECE;
    put_header(5 * PIECE, &wide);
    refuse("two that overlap before a lost last one", LOADOUT_LIST_DAMAGED);
}

static void test_refuse_gap(void)
{
    // The end the walk back starts from.
    middle_game();
    link_from(8 * PIECE, END);
    refuse("a gap, and an end that goes on", LOADOUT_LIST_DAMAGED);
    middle_game();
    name_last(END);
    refuse("a gap, and no last one", LOADOUT_LIST_SHORT);
    middle_game();
    name_last(7 * PIECE);
    refuse("a gap, and __mbr names one before the last", LOADOUT_LIST_DAMAGED);
    middle_game();
    apa_header_t wide = header_at(8 * PIECE);
    wide.length = DISK;
    put_header(8 * PIECE, &wide);
    refuse("a gap, and an end past the disk", LOADOUT_LIST_DAMAGED);

    // The way back.
    add_last(fill_list(LAST_GAME));
    lose_middle(2 * PIECE, 0);
    put_nothing(7 * PIECE);
    refuse("two gaps", LOADOUT_LIST_SHORT);
    for (u32 at = 7; at <= 8; at++)
    {
        middle_game();
        sector_at(at * PIECE, 0)[88] ^= 1;
        refuse("a gap, and a wrong sum after it", LOADOUT_LIST_DAMAGED);
        middle_game();
        bad_sector = at * PIECE;
        refuse("a gap, and one after it that doesn't read", LOADOUT_LIST_UNREADABLE);
    }

    middle_game();
    link_from(7 * PIECE, END);
    refuse("a gap, and links after it that don't agree", LOADOUT_LIST_DAMAGED);
    middle_game();
    wide = header_at(7 * PIECE);
    wide.length = 2 * PIECE;
    put_header(7 * PIECE, &wide);
    refuse("a gap, and two after it that overlap", LOADOUT_LIST_DAMAGED);
    static const u32 prevs[] = {0, 1, 4};
    for (int i = 0; i < COUNT(prevs); i++)
    {
        middle_game();
        prev_from(7 * PIECE, prevs[i] * PIECE);
        refuse("a gap, and the one after it names neither side", LOADOUT_LIST_DAMAGED);
    }

    for (u32 back = 8; back <= 10; back++)
    {
        middle_game();
        prev_from(8 * PIECE, back * PIECE);
        refuse("a gap, and a way back that goes round", LOADOUT_LIST_ROUND);
    }

    // What was lost was in use: a piece its partition names, and a partition whose pieces are there.
    fill_list(LAST_GAME);
    lose_middle(4 * PIECE, 1);
    refuse("a gap where a piece was", LOADOUT_LIST_PIECE_LOST);
    fill_list(LAST_GAME);
    lose_middle(3 * PIECE, 1);
    refuse("a gap where a partition with pieces was", LOADOUT_LIST_DAMAGED);
    add_last(fill_list(LAST_GAME));
    lose_middle(8 * PIECE, 0);
    put_entry(9 * PIECE, 1, 1, PIECE, APA_TYPE_PFS, 0);
    put_entry(END, 8 * PIECE, 0, PIECE, APA_TYPE_PFS, 9 * PIECE);
    put_mark(8 * PIECE + 2048, 0xDEADFEED);
    refuse("a piece after the gap whose partition lies in it", LOADOUT_LIST_SHORT);
    middle_free();
    put_entry(8 * PIECE, 7 * PIECE, 0, 2 * PIECE, APA_TYPE_PFS, 0);
    apa_header_t owner = header_at(8 * PIECE);
    owner.nsub = 1;
    owner.subs[0].start = 7 * PIECE;
    put_header(8 * PIECE, &owner);
    refuse("one after the gap that names a piece in it", LOADOUT_LIST_PIECE_LOST);

    // Another partition's header in the gap that one side's link fits: X is at 7, N at 8, Q at 10.
    static const struct
    {
        const char *name;
        u32 prev, next, main;
        u16 type;
        unsigned state;
    } others[] = {
        {"it names the lost one", 8, 1, 0, APA_TYPE_HDL, LOADOUT_LIST_SHORT},
        {"it names the one before", 7, 1, 0, APA_TYPE_PFS, LOADOUT_LIST_SHORT},
        {"it names the one after", 1, 10, 0, 0x0083, LOADOUT_LIST_SHORT},
        {"a piece that names the one after", 1, 10, 3, APA_TYPE_PFS, LOADOUT_LIST_SHORT},
        {"a free one", 7, 10, 0, 0, LOADOUT_LIST_GAP},
        {"an old one that names neither side", 5, 6, 0, APA_TYPE_HDL, LOADOUT_LIST_GAP},
    };
    for (int i = 0; i < COUNT(others); i++)
    {
        middle_after_a_free_one();
        put_entry(9 * PIECE, others[i].prev * PIECE, others[i].next * PIECE, PIECE, others[i].type, others[i].main * PIECE);
        if (others[i].state == LOADOUT_LIST_SHORT)
        {
            char name[80];
            snprintf(name, sizeof(name), "another in the gap: %s", others[i].name);
            refuse(name, LOADOUT_LIST_SHORT);
            continue;
        }

        snprintf(about, sizeof(about), "in the gap: %s", others[i].name);
        start();
        expect("the look", ask(LOADOUT_HDD_LIST_CHECK), 0);
        expect_state("the look", LOADOUT_LIST_GAP);
    }

    // A damaged one there, in use or free by what it says: refused where its links fit, passed over where they don't.
    for (int i = 0; i < COUNT(others); i++)
    {
        int fits = others[i].prev == 7 || others[i].prev == 8 || others[i].next == 10;
        middle_after_a_free_one();
        put_entry(9 * PIECE, others[i].prev * PIECE, others[i].next * PIECE, PIECE, others[i].type, others[i].main * PIECE);
        sector_at(9 * PIECE, 0)[200] ^= 1;
        if (fits)
        {
            char name[80];
            snprintf(name, sizeof(name), "a damaged one in the gap: %s", others[i].name);
            refuse(name, LOADOUT_LIST_DAMAGED);
            continue;
        }

        snprintf(about, sizeof(about), "a damaged one in the gap: %s", others[i].name);
        start();
        expect("the look", ask(LOADOUT_HDD_LIST_CHECK), 0);
        expect_state("the look", LOADOUT_LIST_GAP);
    }

    // The link leads past a space: the gap begins at X's end, not where the link leads.
    u32 before = fill_list(LAST_GAME);
    link_from(before, 12 * PIECE);
    put_entry(14 * PIECE, 12 * PIECE, 0, PIECE, APA_TYPE_HDL, 0);
    name_last(14 * PIECE);
    put_entry(END, before, 1, PIECE, APA_TYPE_PFS, 0);
    refuse("another in the space before the lost one", LOADOUT_LIST_SHORT);

    middle_after_a_free_one();
    put_entry(8 * PIECE + 0x4000, 8 * PIECE, 1, 0x4000, APA_TYPE_PFS, 0);
    refuse("one of 8 MB in the gap", LOADOUT_LIST_SHORT);
    middle_after_a_free_one();
    bad_sector = 9 * PIECE;
    refuse("a place in the gap that doesn't read", LOADOUT_LIST_UNREADABLE);

    // The longest gap one lost entry can leave, and a longer one.
    disk_size = 0x8000000;
    u32 far = fill_list(LAST_GAME);
    link_from(far, END + PIECE);
    put_entry(END + PIECE + 0x4000000, END + PIECE, 0, PIECE, APA_TYPE_HDL, 0);
    name_last(END + PIECE + 0x4000000);
    refuse("a gap longer than any entry by the space before the lost one", LOADOUT_LIST_SHORT);
    for (int longer = 0; longer < 2; longer++)
    {
        u32 x = fill_list(LAST_GAME);
        u32 q = END + 0x4000000 + (u32)longer * PIECE;
        link_from(x, END);
        put_entry(q, x, 0, PIECE, APA_TYPE_HDL, 0);
        name_last(q);
        if (longer)
        {
            refuse("a gap longer than any entry", LOADOUT_LIST_SHORT);
            continue;
        }

        snprintf(about, sizeof(about), "a gap as long as the longest entry");
        start();
        expect("the look", ask(LOADOUT_HDD_LIST_CHECK), 0);
        expect_state("the look", LOADOUT_LIST_GAP);
        // 9 entries before it and 1 after, +F's header again, the lost one; again for the tables, with +F's 2 pieces; the gap, and
        // the two signs in it.
        expect("the reads", reads, 9 + 1 + 1 + 1 + 9 + 1 + 2 + 4096 + 2);
    }

    disk_size = DISK;
}

// A gap that shows a game's or a file system's start is repaired as any other, and both answers tell of the sign: before and
// after the repair. One that doesn't read, or that lies past the gap, is none.
static void test_gap_signs(void)
{
    static const struct
    {
        const char *name;
        u32 at, mark;
        int unread;
        unsigned signs;
    } marks[] = {
        {"a game's header", 2048, 0xDEADFEED, 0, 1},
        {"a file system", 8192, 0x50465300, 0, 1},
        {"a file system's copy", 8193, 0x50465300, 0, 1},
        {"other bytes", 2048, 0x12345678, 0, 0},
        {"a sector that doesn't read", 2048, 0xDEADFEED, 1, 0},
    };
    for (int i = 0; i < COUNT(marks); i++)
    {
        snprintf(about, sizeof(about), "in the gap: %s", marks[i].name);
        middle_game();
        put_mark(6 * PIECE + marks[i].at, marks[i].mark);
        start();
        bad_sector = marks[i].unread ? 6 * PIECE + marks[i].at : NO_SECTOR;
        expect("the look", ask(LOADOUT_HDD_LIST_CHECK), 0);
        expect_state("the look", LOADOUT_LIST_GAP);
        expect("the sign", told.signs, marks[i].signs);
        hole = 1;
        expect("the repair", ask(LOADOUT_HDD_LIST_REPAIR), 0);
        expect_state("the repair", LOADOUT_LIST_WHOLE);
        expect("the sign, after it", told.signs, marks[i].signs);
        check_whole(0);
        hole = 0;
        bad_sector = NO_SECTOR;
    }

    // The place the link names lies further on than where the one before ends.
    for (int i = 0; i < 2 * 3; i++)
    {
        snprintf(about, sizeof(about), "in the gap, %s: %s", i % 2 ? "at the place named" : "right after the one before", marks[i / 2].name);
        u32 before = fill_list(LAST_GAME);
        link_from(before, 12 * PIECE);
        put_entry(16 * PIECE, 12 * PIECE, 0, PIECE, APA_TYPE_HDL, 0);
        name_last(16 * PIECE);
        put_mark((i % 2 ? 12 * PIECE : END) + marks[i / 2].at, marks[i / 2].mark);
        start();
        expect("the look", ask(LOADOUT_HDD_LIST_CHECK), 0);
        expect_state("the look", LOADOUT_LIST_GAP);
        expect("the sign", told.signs, i % 2);
    }

    // A gap of 512 KB: what lies 1 MB after its start is the next one's.
    snprintf(about, sizeof(about), "a sign past the gap");
    u32 x = fill_list(LAST_GAME);
    link_from(x, END - 1024);
    apa_header_t header = header_at(x);
    header.length -= 1024;
    put_header(x, &header);
    put_entry(END, x, 0, PIECE, APA_TYPE_HDL, 0);
    name_last(END);
    put_mark(END - 1024 + 2048, 0xDEADFEED);
    start();
    expect("the look", ask(LOADOUT_HDD_LIST_CHECK), 0);
    expect_state("the look", LOADOUT_LIST_GAP);
    expect("the sign", told.signs, 0);
}

static void test_refusals(void)
{
    for (int last = 0; last < COUNT(lasts); last++)
    {
        fill_list(last);
        refuse("a whole list", LOADOUT_LIST_WHOLE);
    }

    empty_disk();
    link_from(0, 0);
    name_last(0);
    refuse("a disk without partitions", LOADOUT_LIST_WHOLE);
    test_refuse_short();
    test_refuse_unread();
    test_refuse_more();
    test_refuse_round();
    test_refuse_damaged();
    test_refuse_lost_piece();
    refuse_bad_owner();
    refuse_mbr();
    test_refuse_lost_last();
    test_refuse_followed();
    test_refuse_gap();
    test_gap_signs();

    // The reads of a look: an entry's header once, and a partition's once for the pieces that follow one another. A look to
    // repair reads the list once more, and each piece a table names.
    snprintf(about, sizeof(about), "the reads of a look");
    fill_list(LAST_PIECE);
    start();
    expect("the look", ask(LOADOUT_HDD_LIST_CHECK), 0);
    expect("9 entries and +F's header again", reads, 10);
    past_nothing(fill_list(LAST_PIECE));
    start();
    expect("the look", ask(LOADOUT_HDD_LIST_CHECK), 0);
    expect_state("the look", LOADOUT_LIST_REPAIRABLE);
    expect("twice 9 entries, +F's header, its 3 pieces, the place past the end and the 10 after it to the disk's", reads, 33);

    // A header the driver has in memory as it was before: what is on the disk counts, and is written back.
    snprintf(about, sizeof(about), "a last header changed behind the driver");
    u32 x = fill_list(LAST_GAME);
    start();
    list();
    apa_header_t header = header_at(x);
    header.next = END;
    header.modver++;
    put_header(x, &header);
    expect("the repair", ask(LOADOUT_HDD_LIST_REPAIR), 0);
    expect("repaired", told.repaired, 1);
    check("the disk's own header, ended", header_at(x).next == 0 && header_at(x).modver == header.modver);

    // A write the disk says it took, and didn't: the look after the repair finds it.
    snprintf(about, sizeof(about), "a write that never lands");
    past_nothing(fill_list(LAST_GAME));
    start();
    writes = 0;
    lost_write = 3;
    expect("the repair", ask(LOADOUT_HDD_LIST_REPAIR), -EIO);
    no_faults();

    // A game without a name counts in no list of games.
    snprintf(about, sizeof(about), "a game without a name");
    past_nothing(fill_list(LAST_GAME));
    header = header_at(2 * PIECE);
    memset(header.id, 0, sizeof(header.id));
    put_header(2 * PIECE, &header);
    start();
    expect("the look", ask(LOADOUT_HDD_LIST_CHECK), 0);
    expect("the games", told.games, 2);
    expect("the partitions", told.partitions, 2);

    static iomanX_iop_file_t file;
    expect("a reply without room", hddDevctl(&file, "hdd0:", LOADOUT_HDD_LIST_REPAIR, NULL, 0, &told, sizeof(told) - 1), -EINVAL);
    expect("no reply", hddDevctl(&file, "hdd0:", LOADOUT_HDD_LIST_CHECK, NULL, 0, NULL, 0), -EINVAL);
}

// A partition the list comes to by its links alone, as OPL reads it, with every piece its table names, wherever it is: OPL
// plays a game by that table.
struct seen
{
    u32 at;
    u32 pieces[8];
    apa_header_t header;
};

static int on_list(u32 sector)
{
    u32 at = 0;
    for (int i = 0; i < 200 && at < sector; i++)
    {
        apa_header_t header = header_at(at);
        if (header.magic != APA_MAGIC || header.next <= at)
        {
            return 0;
        }

        at = header.next;
    }

    return at == sector && header_at(at).magic == APA_MAGIC;
}

static int see(struct seen *seen, int max)
{
    int count = 0;
    u32 at = 0;
    for (int i = 0; i < 200; i++)
    {
        apa_header_t header = header_at(at);
        if (header.magic != APA_MAGIC || header.checksum != (u32)apaCheckSum(&header, 1))
        {
            break;
        }

        if (header.type != 0 && !(header.flags & APA_FLAG_SUB) && count < max)
        {
            struct seen *one = &seen[count++];
            memset(one, 0, sizeof(*one));
            one->at = at;
            one->header = header;
            for (u32 j = 0; j < header.nsub && j < 8; j++)
            {
                one->pieces[j] = header.subs[j].start;
            }
        }

        if (header.next <= at)
        {
            break;
        }

        at = header.next;
    }

    return count;
}

// The partitions a walk back from the one __mbr names comes to, while its links agree: those after a gap, which no program
// can list before a repair.
static int see_back(struct seen *seen, int max)
{
    int count = 0;
    u32 after = 0;
    for (u32 at = header_at(0).prev; at != 0 && !on_list(at) && count < max;)
    {
        apa_header_t header = header_at(at);
        if (header.magic != APA_MAGIC || header.checksum != (u32)apaCheckSum(&header, 1) || header.next != after || header.prev >= at)
        {
            break;
        }

        if (header.type != 0 && !(header.flags & APA_FLAG_SUB))
        {
            struct seen *one = &seen[count++];
            memset(one, 0, sizeof(*one));
            one->at = at;
            one->header = header;
            for (u32 j = 0; j < header.nsub && j < 8; j++)
            {
                one->pieces[j] = header.subs[j].start;
            }
        }

        after = at;
        at = header.prev;
    }

    return count;
}

static void random_list(void)
{
    static const char *const sizes[] = {"128M", "128M", "256M", "512M"};
    empty_disk();
    for (int i = 0; i < 30; i++)
    {
        char name[8];
        snprintf(name, sizeof(name), "+R%u", chance(9));
        const char *size = sizes[chance(COUNT(sizes))];
        if (chance(3) == 0)
        {
            take_away(name);
        }
        else if (find(name) == 0)
        {
            make(name, size, chance(2) ? "HDL" : "PFS", FIO_O_CREAT);
        }
        else
        {
            add(name, size);
        }
    }
}

// The end lost in half of them, with an entry there in a third of these; then up to two more changes anywhere.
static void random_damage(void)
{
    u32 entries[64];
    int count = 0;
    do
    {
        entries[count] = count == 0 ? 0 : header_at(entries[count - 1]).next;
        count++;
    } while (header_at(entries[count - 1]).next != 0 && count < COUNT(entries));

    u32 last = entries[count - 1];
    u32 end = last + header_at(last).length;
    u32 shape = chance(4);
    if (shape == 0 && count > 1)
    {
        // An entry's header lost, or one more at the end whose header never landed.
        int lost = 1 + (int)chance((u32)count);
        if (lost == count)
        {
            link_from(last, end);
            name_last(end);
        }
        else
        {
            put_nothing(entries[lost]);
            if (lost + 1 < count && chance(2))
            {
                prev_from(entries[lost + 1], entries[lost - 1]);
            }
        }
    }
    else if (chance(2))
    {
        link_from(last, chance(4) ? end : end + chance(8) * PIECE);
        if (chance(3) == 0 && end + PIECE < DISK)
        {
            u32 owner = chance(4) ? PIECE * chance(end / PIECE) : 0;
            put_entry(end, last, chance(2) ? 0 : end + PIECE, PIECE, chance(3) ? APA_TYPE_PFS : 0, owner);
        }
    }

    for (u32 more = chance(3); more > 0; more--)
    {
        u32 at = entries[chance((u32)count)];
        u32 other = chance(2) ? entries[chance((u32)count)] : PIECE * chance(end / PIECE + 4);
        apa_header_t header = header_at(at);
        u32 kind = chance(9);
        switch (kind)
        {
        case 0: header.next = other; break;
        case 1: header.prev = other; break;
        case 2: header.length = PIECE << chance(4); break;
        case 3: header.type = chance(2) ? 0 : APA_TYPE_HDL; break;
        case 4: header.main = other; break;
        case 5: header.flags ^= APA_FLAG_SUB; break;
        case 6: header.nsub = chance(4); break;
        case 7: name_last(other); break;
        default: put_junk(at); break;
        }

        if (kind < 7)
        {
            put_header(at, &header);
        }
    }
}

// Lists of chance, damaged in places of chance: whatever the repair takes for its own shape, every partition that could be
// read before is there after it, with its pieces, and every other list stays byte for byte as it was.
#define RANDOM_BREAKS 30000
static void test_random_breaks(void)
{
    static struct disk base;
    static struct disk was;
    static struct seen before[128];
    int tally[LOADOUT_LIST_STATES] = {0};
    chance_state = 20261223;
    for (int i = 0; i < RANDOM_BREAKS; i++)
    {
        snprintf(about, sizeof(about), "break %d", i);
        if (i % 100 == 0)
        {
            random_list();
            copy_disk(&base, &disk);
        }

        copy_disk(&disk, &base);
        random_damage();
        no_faults();
        start_driver(); // with a damaged __mbr it says that the disk can't be used
        copy_disk(&was, &disk);
        int seen = see(before, 64);
        seen += see_back(before + seen, 64);
        writes = 0;
        volatile int result;
        ENDS(result, ask(LOADOUT_HDD_LIST_REPAIR));
        expect("the repair", result, 0);
        if (told.state >= LOADOUT_LIST_STATES)
        {
            check("a state it knows", 0);
            return;
        }

        tally[told.repaired ? told.repaired : told.state]++;
        if (!told.repaired)
        {
            check("repairable is repaired", !loadout_list_repairable(told.state));
            check("nothing written", writes == 0 && same_disk(&disk, &was));
            check("a whole list is listed", told.state != LOADOUT_LIST_WHOLE || list() > 0);
            check_cache();
            continue;
        }

        expect_state("after it", LOADOUT_LIST_WHOLE);
        int changed = 0;
        for (int j = 0; j < seen; j++)
        {
            apa_header_t now = header_at(before[j].at);
            check("a partition is there still", on_list(before[j].at));
            changed += now.next != before[j].header.next || now.prev != before[j].header.prev;
            now.next = before[j].header.next;
            now.prev = before[j].header.prev;
            now.checksum = before[j].header.checksum;

            check("it is as it was", memcmp(&now, &before[j].header, sizeof(now)) == 0);
            for (u32 k = 0; k < before[j].header.nsub && k < 8; k++)
            {
                apa_header_t piece = header_at(before[j].pieces[k]);
                check("its piece is on the list", on_list(before[j].pieces[k]));
                check("it is its own", piece.type != 0 && piece.flags & APA_FLAG_SUB && piece.main == before[j].at);
            }
        }

        check("no more links changed than it has to", changed <= (told.repaired == LOADOUT_LIST_REPAIRABLE ? 1 : 2));
        check("the listing ends", list() > 0);
        check("the last one is __mbr's", header_at(told.last).next == 0 && header_at(0).prev == told.last);
        check_cache();
    }

    snprintf(about, sizeof(about), "breaks of chance");
    for (int i = 0; i < LOADOUT_LIST_STATES; i++)
    {
        check("each kind came up", tally[i] > RANDOM_BREAKS / 200 || i == LOADOUT_LIST_UNREADABLE);
        if (getenv("APA_TEST_COUNTS") != NULL)
        {
            printf("breaks: %d %s\n", tally[i], i == LOADOUT_LIST_REPAIRABLE ? "repaired" : states[i]);
        }
    }
}

// --- A start that can't read the journal's index ---

static void install_piece(void)
{
    make("+NEW", "256M", "PFS", FIO_O_CREAT);
    add("+NEW", "128M");
}

// A start with the index unread and the faults set before it, on the disk in from. The disk can be used, or not and nothing
// is written then.
static int start_unread(const struct disk *from, int unread, int usable)
{
    copy_disk(&disk, from);
    index_unread = unread;
    volatile int came = 0;
    alarm(2);
    int ended = sigsetjmp(power, 1);
    if (ended == RAN)
    {
        came = start_driver();
    }

    alarm(0);
    expect("the start ends", ended, RAN);
    expect("the disk can be used", came, usable);
    if (!came)
    {
        check("nothing is written", same_disk(&disk, from));
    }

    check_cache();
    return came;
}

static int journal_empty(void)
{
    apa_journal_t index;
    memcpy(&index, sector_at(APA_SECTOR_APAL, 1), sizeof(index));
    return index.magic == APAL_MAGIC && index.num == 0;
}

// The disk after a start that went on: the list as it was before it, the journal empty; and it is whole after an install, a
// remove and one more start without a fault.
static void went_on(const struct disk *from)
{
    check("the list is as it was", same_but_journal(&disk, from));
    check("the journal is empty", journal_empty());
    int unread = index_unread;
    expect("an install", make("PP.NEXT", "256M", "HDL", FIO_O_CREAT | FIO_O_EXCL), 0);
    check("whole after an install", look().problem == NULL && list() > 0);
    if (find("+VICT") != 0)
    {
        expect("a remove", take_away("+VICT"), 0);
        check("whole after a remove", look().problem == NULL && list() > 0);
    }

    static struct disk after;
    copy_disk(&after, &disk);
    start_unread(&after, unread, 1);
    start();
    check("whole after the next start", same_but_journal(&disk, &after));
}

// The disk as it is now, which may hold a journal, at a start that can't read its index: it goes on exactly when the list is
// whole, and otherwise leaves the disk to the next start.
static int pending_journals, unread_whole, unread_broken;
static void index_starts(void)
{
    static struct disk was;
    static struct disk mended;
    char name[sizeof(about)];
    memcpy(name, about, sizeof(name));
    copy_disk(&was, &disk);
    int whole = look().problem == NULL;
    apa_journal_t index;
    memcpy(&index, sector_at(APA_SECTOR_APAL, 1), sizeof(index));
    pending_journals += index.magic == APAL_MAGIC && index.num > 0;
    unread_whole += whole;
    unread_broken += !whole;
    start();
    copy_disk(&mended, &disk);

    // Once: read again, as if nothing was wrong.
    copy_disk(&disk, &was);
    no_faults();
    bad_read = 3;
    expect("the disk can be used after one failed read", start_driver(), 1);
    check("the journal is gone through after one failed read", same_disk(&disk, &mended));

    for (int unread = UNTIL_WRITTEN; unread <= FOR_GOOD; unread++)
    {
        snprintf(about, sizeof(about), "%.70s, unread %s", name, unread == FOR_GOOD ? "for good" : "until written");
        no_faults();
        if (start_unread(&was, unread, whole))
        {
            went_on(&was);
        }
    }

    // One more fault at each read of the walk: once, it is read again; lasting, the list can't be known to be whole.
    no_faults();
    start_unread(&was, UNTIL_WRITTEN, whole);
    int count = reads;
    for (int i = 0; i < 2 * (count - 4); i++)
    {
        int n = 5 + i / 2;
        snprintf(about, sizeof(about), "%.60s, unread, read %d%s", name, n, i % 2 ? ", lasting" : "");
        no_faults();
        bad_read = n;
        lasting = i % 2;
        start_unread(&was, UNTIL_WRITTEN, whole && !lasting);
    }

    // The clearing's write or a flush fails, or the power goes at it. Only where it can't be written the disk can't be used, as
    // without a journal nothing may change. The next start finds what this one found, or the list as it was with the journal
    // cleared.
    for (int fault = 0; whole && fault < 7; fault++)
    {
        static const char *const faults[] = {"every write", "a cut", "a torn cut", "the write", "the first flush", "the second flush",
                                             "every flush"};
        snprintf(about, sizeof(about), "%.55s, unread, clearing: %s", name, faults[fault]);
        no_faults();
        copy_disk(&disk, &was);
        index_unread = UNTIL_WRITTEN;
        bad_write_sector = fault == 0 ? APA_SECTOR_APAL : NO_SECTOR;
        cut_at = fault == 1 || fault == 2;
        torn = fault == 2;
        bad_write = fault == 3;
        bad_flush = fault == 4 ? 1 : fault == 5 ? 2 : 0;
        no_flushing = fault == 6;
        volatile int came = 0;
        int ended = sigsetjmp(power, 1);
        if (ended == RAN)
        {
            came = start_driver();
        }

        torn = 0;
        expect("the clearing", ended, fault == 1 || fault == 2 ? CUT : RAN);
        expect("the disk can be used", came, fault >= 3);
        check("the list is as it was", same_but_journal(&disk, &was));
        check("the journal is kept, or empty", came ? journal_empty() : same_disk(&disk, &was));
        start();
        check("the next start", came ? same_but_journal(&disk, &was) : same_disk(&disk, &mended));
    }

    // The sector reads again at the next start: the journal this start kept is replayed.
    if (!whole)
    {
        snprintf(about, sizeof(about), "%.70s, unread, then read", name);
        no_faults();
        start_unread(&was, UNTIL_WRITTEN, 0);
        start();
        check("the next start mends the list", same_disk(&disk, &mended));
    }

    no_faults();
}

static void test_index_unread(void)
{
    static const struct
    {
        const char *name;
        void (*fill)(void);
        void (*change)(void);
    } cases[] = {
        {"an install after a gap", end_game, end_install},
        {"an install at the end", end_plain, end_install},
        {"a remove between gaps", end_pieces, end_remove},
        {"a remove behind gaps", disk_behind, end_remove},
        {"a remove of pieces that join", disk_joined, end_remove},
        {"a remove of pieces between", disk_between, end_remove},
        {"a remove of the last", disk_last, end_remove},
        {"a remove of one piece", disk_one, end_remove},
        {"a remove of a game", disk_game, end_remove},
        {"a new one in a gap", disk_one, install_piece},
        {"a new one in joined gaps", disk_joined, install_piece},
    };
    static struct disk base;
    pending_journals = unread_whole = unread_broken = 0;
    for (int c = 0; c < COUNT(cases); c++)
    {
        snprintf(about, sizeof(about), "%s", cases[c].name);
        empty_disk();
        cases[c].fill();
        copy_disk(&base, &disk);
        snprintf(about, sizeof(about), "%s, no change", cases[c].name);
        index_starts();
        copy_disk(&disk, &base);
        start();
        writes = 0;
        cases[c].change();
        int count = writes;
        for (int k = 1; k <= 2 * count; k++)
        {
            int half = k > count;
            int at = half ? k - count : k;
            snprintf(about, sizeof(about), "%s, cut %d%s", cases[c].name, at, half ? ", torn" : "");
            copy_disk(&disk, &base);
            start();
            writes = 0;
            cut_at = at;
            torn = half;
            if (sigsetjmp(power, 1) == RAN)
            {
                cases[c].change();
                check("the power went", 0);
                continue;
            }

            torn = 0;
            no_faults();
            index_starts();
        }
    }

    snprintf(about, sizeof(about), "starts without the journal's index");
    check("journals were pending, lists whole and broken", pending_journals > 100 && unread_whole > 100 && unread_broken > 20);
    if (getenv("APA_TEST_COUNTS") != NULL)
    {
        printf("index: %d journals pending, %d lists whole, %d broken\n", pending_journals, unread_whole, unread_broken);
    }
}

// One list with damage of each kind, and no change pending: refused, and nothing is written.
static void refuse_start(const char *name)
{
    static struct disk was;
    snprintf(about, sizeof(about), "the index unread, %s", name);
    copy_disk(&was, &disk);
    no_faults();
    start_unread(&was, UNTIL_WRITTEN, 0);
    start_unread(&was, FOR_GOOD, 0);
    no_faults();
}

static void go_on(const char *name)
{
    static struct disk was;
    snprintf(about, sizeof(about), "the index unread, %s", name);
    copy_disk(&was, &disk);
    no_faults();
    if (start_unread(&was, UNTIL_WRITTEN, 1))
    {
        check("the list is as it was", same_but_journal(&disk, &was));
        check("it is listed", list() > 0);
    }

    no_faults();
}

static void test_index_unread_damage(void)
{
    empty_disk();
    go_on("a new disk");
    for (int last = LAST_GAME; last <= LAST_FREE; last++)
    {
        fill_list(last);
        go_on("a whole list");
    }

    // A hole is no damage: the driver reads such a list.
    u32 x = fill_list(LAST_GAME);
    link_from(x, 12 * PIECE);
    put_entry(12 * PIECE, x, 0, PIECE, APA_TYPE_HDL, 0);
    name_last(12 * PIECE);
    go_on("a hole");

    for (int i = 0; i < COUNT(pasts); i++)
    {
        pasts[i].put(fill_list(LAST_GAME));
        refuse_start(pasts[i].name);
    }

    static const char *const fields[] = {"start", "length 0", "an overlap", "prev", "next leads back", "the checksum", "the magic",
                                         "no next"};
    for (u32 at = 1; at <= 8; at++)
    {
        for (int i = 0; i < COUNT(fields); i++)
        {
            x = fill_list(LAST_GAME);
            if (at * PIECE == x && (i == 2 || i == 7))
            {
                continue; // nothing after the last one to overlap, and its next is 0
            }

            apa_header_t header = header_at(at * PIECE);
            header.start += i == 0 ? 8 : 0;
            header.length = i == 1 ? 0 : i == 2 ? 3 * PIECE : header.length;
            header.prev += i == 3 ? 8 : 0;
            header.next = i == 4 ? (at - 1) * PIECE + (at == 1 ? PIECE : 0) : i == 7 ? 0 : header.next;
            header.magic ^= i == 6;
            put_header(at * PIECE, &header);
            sector_at(at * PIECE, 0)[88] ^= i == 5;
            char name[48];
            snprintf(name, sizeof(name), "entry %u, %s", (unsigned)at, fields[i]);
            refuse_start(name);
        }
    }

    for (u32 at = 0; at <= 12; at++)
    {
        x = fill_list(LAST_GAME);
        if (at * PIECE != x)
        {
            name_last(at * PIECE);
            refuse_start("__mbr names another");
        }
    }

    // A piece whose partition is gone and written over: the driver can't list such a disk either.
    x = fill_list(LAST_PIECE);
    put_entry(x, header_at(x).prev, 0, 2 * PIECE, APA_TYPE_PFS, 20 * PIECE);
    put_junk(20 * PIECE);
    start();
    check("a piece without its partition ends the listing", list() < 0);
    refuse_start("a piece without its partition");
}

// --- A journal that can't be cleared (apaJournalEnd, apaJournalSettle in journal.c) ---

static int install_new(void)
{
    int result = make("PP.NEW", "256M", "HDL", FIO_O_CREAT | FIO_O_EXCL);
    return result == 0 ? add("PP.NEW", "512M") : result;
}

static int install_more(void)
{
    int result = make("PP.MORE", "128M", "HDL", FIO_O_CREAT | FIO_O_EXCL);
    return result == 0 ? add("PP.MORE", "256M") : result;
}

static int remove_victim(void) { return take_away("+VICT"); }
static int remove_keep(void) { return take_away("+KEEP"); }
static int remove_game(void) { return take_away("PP.L"); }
static int remove_middle(void) { return take_away("PP.H"); }
static int rename_keep(void)
{
    static iomanX_iop_file_t file;
    static const char from[APA_IDMAX] = "+KEEP";
    static const char to[APA_IDMAX] = "+KEPT";
    memset(&file, 0, sizeof(file));
    return hddReName(&file, from, to);
}

static int install_plain(void) { return make("PP.NEW", "256M", "HDL", FIO_O_CREAT | FIO_O_EXCL); }
static int remove_b(void) { return take_away("PP.B"); }
static int rename_last(void)
{
    static iomanX_iop_file_t file;
    static const char from[APA_IDMAX] = "PP.LAST";
    static const char to[APA_IDMAX] = "PP.ZZ";
    memset(&file, 0, sizeof(file));
    return hddReName(&file, from, to);
}

static int repair_list(void) { return ask(LOADOUT_HDD_LIST_REPAIR); }

static void lost_end(void) { past_nothing(fill_list(LAST_GAME)); }
static void lost_end_free(void) { past_free(fill_list(LAST_GAME)); }
static void lost_end_piece(void) { past_piece(fill_list(LAST_PIECE)); }

// How the first change of a session goes wrong. The journal's clearing number n fails: once, twice, or from then on every write
// of the index, until the next change or for good, and the same where the index doesn't read either. And three for a repair alone: the entry's own write fails, half of it landing
// (with none, the repair isn't made: test_refused_place), until the next change; and the journal lands but the disk says it didn't, and it can't be cleared.
enum { ONCE, TWICE, HEALS, STAYS, UNREAD_HEALS, UNREAD_STAYS, ENTRY_HEALS, SAID_NOT_HEALS, SAID_NOT_STAYS, CLEAR_FAULTS };
static const char *const clear_faults[] = {"once", "twice", "until the next change", "for good", "unread until the next change",
                                           "unread for good", "but the entry's write",
                                           "but the index",
                                           "but the index, for good"};

struct pair
{
    const char *name;
    void (*fill)(void);
    int (*first)(void);
    int (*second)(void);
    int repair; // the first is a repair, 2 with the list read before and after it, as Loadout Bay does
    int headers; // the headers a repair changes
    const char *stay[3]; // what neither change touches
};

static const struct pair pairs[] = {
    {"install, install", disk_between, install_new, install_more, 0, 0, {"+KEEP", "+VICT", "PP.C"}},
    {"install at the end, install", end_plain, install_new, install_more, 0, 0, {"PP.PREV", "PP.LAST"}},
    {"install after a gap, install", end_game, install_new, install_more, 0, 0, {"PP.PREV", "PP.LAST"}},
    {"install, remove", disk_joined, install_new, remove_victim, 0, 0, {"+KEEP", "PP.F"}},
    {"remove, install", disk_between, remove_victim, install_new, 0, 0, {"+KEEP", "PP.A", "PP.C"}},
    {"remove at the end, install", disk_last, remove_victim, install_new, 0, 0, {"+KEEP"}},
    {"remove, remove", disk_joined, remove_victim, remove_keep, 0, 0, {"PP.F"}},
    {"rename, remove", disk_between, rename_keep, remove_victim, 0, 0, {"+KEPT", "PP.A", "PP.C"}},
    {"repair, install", lost_end, repair_list, install_new, 1, 1, {"PP.L", "+F", "PP.H"}},
    {"repair, listed, install", lost_end, repair_list, install_new, 2, 1, {"PP.L", "+F", "PP.H"}},
    {"repair, listed, remove", lost_end, repair_list, remove_middle, 2, 1, {"PP.L", "+F", "PP.G"}},
    {"repair, remove of the last", lost_end_free, repair_list, remove_game, 1, 1, {"PP.H", "+F", "PP.G"}},
    {"repair, repair", lost_end, repair_list, repair_list, 2, 1, {"PP.L", "+F", "PP.H"}},
    {"repair before a piece, install", lost_end_piece, repair_list, install_new, 2, 1, {"PP.H", "+F", "PP.G"}},
    {"no last one, repair, install", last_never_written, repair_list, install_new, 2, 2, {"PP.L", "+F", "PP.H"}},
    {"a gap, repair, install", middle_game, repair_list, install_new, 2, 2, {"PP.L", "+F", "PP.G"}},
    {"a gap, repair, remove beside it", middle_after_a_free_one, repair_list, remove_middle, 1, 2, {"PP.OLD", "+F", "PP.G"}},
};

// The disk in base, the driver's start and the first change with its fault: its answer.
static int first_change(const struct pair *pair, const struct disk *base, int fault, int n)
{
    no_faults();
    torn = 0;
    copy_disk(&disk, base);
    start();
    if (pair->repair == 2)
    {
        list();
    }

    writes = flushes = clears = 0;
    bad_clear = fault <= UNREAD_STAYS || fault >= SAID_NOT_HEALS ? n : 0;
    bad_clears = fault == ONCE ? 1 : fault == TWICE ? 2 : 0;
    bad_unread = fault == UNREAD_HEALS || fault == UNREAD_STAYS;
    logs = 0;
    bad_log = fault >= SAID_NOT_HEALS ? pair->headers + 1 : 0;
    bad_logs = 2;
    log_lands = 1;
    bad_write = fault == ENTRY_HEALS ? 2 * pair->headers + 1 : 0; // the last one's
    lasting = bad_write != 0;
    torn = fault == ENTRY_HEALS;
    int result = pair->first();
    bad_write = bad_log = torn = 0;
    if (pair->repair == 2)
    {
        list();
    }

    if (fault != STAYS && fault != UNREAD_STAYS && fault != SAID_NOT_STAYS)
    {
        no_faults();
    }

    return result;
}

static int not_made; // the first change wasn't

static void check_stay(const struct pair *pair)
{
    check("the list is whole", look().problem == NULL);
    for (int i = 0; i < COUNT(pair->stay) && pair->stay[i] != NULL; i++)
    {
        int not_renamed = not_made && strcmp(pair->stay[i], "+KEPT") == 0;
        check(pair->stay[i], find(not_renamed ? "+KEEP" : pair->stay[i]) != 0);
    }
}

// A change whose journal couldn't be cleared, then another one in the same session, cut before each of its writes: at the next
// start the list is whole, with no old header over a newer one. While the journal can't be cleared nothing more is changed.
static void test_clear_fails(void)
{
    static struct disk base;
    static struct disk between;
    int cuts = 0;
    int refused = 0;
    for (int p = 0; p < COUNT(pairs); p++)
    {
        const struct pair *pair = &pairs[p];
        snprintf(about, sizeof(about), "%s", pair->name);
        empty_disk();
        pair->fill();
        hole = pair->fill == middle_game || pair->fill == middle_after_a_free_one;
        copy_disk(&base, &disk);
        start();
        clears = 0;
        expect("the first change", pair->first(), 0);
        int count = clears;
        check("it clears the journal", count > 0);
        for (int fault = 0; fault < (pair->repair ? CLEAR_FAULTS : ENTRY_HEALS); fault++)
        {
            for (int n = 1; n <= count; n++)
            {
                snprintf(about, sizeof(about), "%.40s: clearing %d fails %s", pair->name, n, clear_faults[fault]);
                int first = first_change(pair, &base, fault, n);
                int stays = fault == STAYS || fault == UNREAD_STAYS || fault == SAID_NOT_STAYS;
                // One that is cleared by the next change within the first one's own, or tried again, isn't an error of it.
                if (fault == ONCE || (fault == TWICE && n < count))
                {
                    expect("the first change", first, 0);
                }
                else if (n < count || pair->repair)
                {
                    // Its own journal still waits.
                    expect("the first change", first, LOADOUT_HDD_CHANGE_HELD);
                }

                copy_disk(&between, &disk);
                writes = 0;
                volatile int second;
                ENDS(second, pair->second());
                int seconds = writes;
                check_cache();
                if (stays)
                {
                    refused++;
                    expect("the second change is refused", second, LOADOUT_HDD_CHANGE_HELD);
                    // The repair the journal holds is ended even so.
                    check("nothing is changed", fault == SAID_NOT_STAYS ? header_at(0).prev >= 8 * PIECE && header_at(0).prev <= END && look().problem == NULL
                                                                        : same_but_journal(&disk, &between));
                    check("no write but the journal's clearing", seconds < 200);
                    if (look().problem == NULL)
                    {
                        expect("the driver goes by the disk", list(), look().entries);
                    }

                    start();
                    check_stay(pair);
                    expect("then it is made", pair->second(), 0);
                    check_stay(pair);
                    continue;
                }

                // Unless the first change stopped before what the second one is about.
                check("the second change", second == 0 || (first != 0 && !pair->repair));
                check_stay(pair);
                start();
                check_stay(pair);

                for (int k = 1; k <= 2 * seconds; k++)
                {
                    int half = k > seconds;
                    int at = half ? k - seconds : k;
                    snprintf(about, sizeof(about), "%.32s: clearing %d fails %s, cut %d%s", pair->name, n, clear_faults[fault], at,
                             half ? ", torn" : "");
                    first_change(pair, &base, fault, n);
                    writes = 0;
                    cut_at = at;
                    torn = half;
                    if (sigsetjmp(power, 1) == RAN)
                    {
                        pair->second();
                        check("the power went", 0);
                        continue;
                    }

                    cuts++;
                    torn = 0;
                    start();
                    check_stay(pair);
                    expect("the driver lists every entry", list(), look().entries);
                }
            }
        }
    }

    no_faults();
    torn = hole = 0;
    snprintf(about, sizeof(about), "a journal that isn't cleared");
    check("changes were cut and refused", cuts > 2000 && refused > 30);
    if (getenv("APA_TEST_COUNTS") != NULL)
    {
        printf("clear: %d cuts, %d changes refused\n", cuts, refused);
    }
}

// A piece made, but refused in its partition's table: the open partition doesn't count it, and no install goes on with it.
static void test_refused_piece(void)
{
    snprintf(about, sizeof(about), "a piece its partition's table doesn't take");
    empty_disk();
    disk_last();
    static iomanX_iop_file_t file;
    memset(&file, 0, sizeof(file));
    file.mode = FIO_O_RDWR;
    expect("the open", hddOpen(&file, "+KEEP", FIO_O_RDWR, 0), 0);
    clears = 0;
    bad_clear = 1;
    expect("the piece", hddIoctl2(&file, HIOCADDSUB, "128M", 5, NULL, 0), LOADOUT_HDD_CHANGE_HELD);
    expect("the pieces it counts", hddIoctl2(&file, HIOCNSUB, NULL, 0, NULL, 0), 1);
    hddClose(&file);
    check_cache();
    no_faults();
    expect("a remove", take_away("+KEEP"), 0);
    check_whole(0);
}

static int open_game(void) { return make("PP.C", "256M", "HDL", 0); }

static int open_as(const char *name, int mode)
{
    static iomanX_iop_file_t file;
    memset(&file, 0, sizeof(file));
    file.mode = mode;
    int result = hddOpen(&file, name, mode, 0);
    if (result >= 0)
    {
        hddClose(&file);
    }

    return result;
}

// Both, but for the journal and the note.
static int same_but_journal_note(const struct disk *one, const struct disk *other)
{
    static struct disk a;
    static struct disk b;
    copy_disk(&a, one);
    copy_disk(&b, other);
    without_journal(&a);
    without_journal(&b);
    return same_but_note(&a, &b);
}

// The driver's own word whether a change is held.
static int waits(void)
{
    static iomanX_iop_file_t file;
    memset(&file, 0, sizeof(file));
    int before = reads + writes;
    int result = hddDevctl(&file, "hdd0:", LOADOUT_HDD_WAITS, NULL, 0, NULL, 0);
    check("the disk isn't asked", reads + writes == before);
    return result;
}

// Whether both disks have the same list: each entry of it, byte for byte.
static int same_list(const struct disk *one, const struct disk *other)
{
    static struct disk now;
    u32 at = 0;
    int same = 1;
    copy_disk(&now, &disk);
    for (int i = 0; same && i < 100; i++)
    {
        copy_disk(&disk, one);
        apa_header_t first = header_at(at);
        copy_disk(&disk, other);
        apa_header_t second = header_at(at);
        same = memcmp(&first, &second, sizeof(first)) == 0;
        at = first.next;
        if (at == 0)
        {
            break;
        }
    }

    copy_disk(&disk, &now);
    return same;
}

static int stat_of(const char *name)
{
    static iomanX_iop_file_t file;
    iox_stat_t stat;
    memset(&file, 0, sizeof(file));
    return hddGetStat(&file, name, &stat);
}

static int free_room(void)
{
    static iomanX_iop_file_t file;
    u32 room = 0;
    memset(&file, 0, sizeof(file));
    return hddDevctl(&file, "hdd0:", HDIOC_FREESECTOR, NULL, 0, &room, sizeof(room));
}

// Commands that only read mend two wrong links on their way. While the journal can't be cleared after the first, or can't be
// written at all, they answer as on any disk; a new partition is refused, and leaves none of the driver's open files taken.
static void test_refused_mend(void)
{
    static const char *const names[] = {"PP.A", "PP.B"};
    for (int journal = 0; journal < 2; journal++)
    {
        snprintf(about, sizeof(about), "wrong links that can't be mended, the journal not %s", journal ? "written" : "cleared");
        empty_disk();
        disk_between();
        for (int i = 0; i < COUNT(names); i++)
        {
            apa_header_t header = header_at(find(names[i]));
            header.prev += 8;
            put_header(find(names[i]), &header);
        }

        start();
        clears = logs = 0;
        bad_clear = !journal;
        bad_log = journal;
        for (int i = 0; i < 2 * SLOTS; i++)
        {
            expect("the open", open_game(), 0);
            expect("its stat", stat_of("PP.C"), 0);
            expect("the free room", free_room(), 0);
            check("the listing", list() > 0);
            check_cache();
            int answer = journal ? -EIO : LOADOUT_HDD_CHANGE_HELD;
            expect("a new one", make("PP.NEW", "128M", "HDL", FIO_O_CREAT | FIO_O_EXCL), answer);
            check_cache();
            expect("a remove", take_away("PP.C"), answer);
            check_cache();
        }

        check("nothing made", find("PP.NEW") == 0 && (!journal || header_at(find("PP.A")).prev % PIECE == 8));
        expect("the open", open_game(), 0);
        no_faults();
        expect("the open once the journal takes writes", open_game(), 0);
        check("which mends the links on the disk", look().problem == NULL);
        expect("a new one then", make("PP.NEW", "128M", "HDL", FIO_O_CREAT | FIO_O_EXCL), 0);
        start();
        check_whole(0);
    }
}

// A disk that answers every flush with an error: each change is made as on any other, one after another.
static void test_no_flush(void)
{
    static struct disk base;
    static struct disk once;
    static struct disk twice;
    for (int p = 0; p < COUNT(pairs); p++)
    {
        const struct pair *pair = &pairs[p];
        snprintf(about, sizeof(about), "%.60s, no flush works", pair->name);
        empty_disk();
        pair->fill();
        hole = pair->fill == middle_game || pair->fill == middle_after_a_free_one;
        copy_disk(&base, &disk);
        start();
        flushes = 0;
        expect("the first change", pair->first(), 0);
        int count = flushes;
        copy_disk(&once, &disk);
        expect("the second change", pair->second(), 0);
        copy_disk(&twice, &disk);

        copy_disk(&disk, &base);
        no_faults();
        no_flushing = 1;
        check("the driver starts", start_driver());
        expect("the first change without flushes", pair->first(), 0);
        check("the same as with them", same_but_journal(&disk, &once));
        expect("the second change without flushes", pair->second(), 0);
        check("the same as with them", same_but_journal(&disk, &twice));
        check_cache();
        check_whole(0);
        expect("the journal is empty", ((apa_journal_t *)sector_at(APA_SECTOR_APAL, 1))->num, 0);

        // From one of them on: a journal that landed before it is kept, and ended by the next start.
        for (int n = 1; n <= count; n++)
        {
            snprintf(about, sizeof(about), "%.40s, no flush works from %d on", pair->name, n);
            copy_disk(&disk, &base);
            start();
            flushes = 0;
            no_flushing = n;
            int first = pair->first();
            check("the change is made, or stops", first == 0 || first == -EIO || first == LOADOUT_HDD_CHANGE_HELD);
            check_cache();
            copy_disk(&twice, &disk);
            no_flushing = 1;
            int came = start_driver();
            check("the driver starts without flushes", came);
            if (came)
            {
                check_whole(look().loose);
                expect("a change then", make("PP.THEN", "128M", "HDL", FIO_O_CREAT | FIO_O_EXCL), 0);
                check_cache();
                check_whole(look().loose);
            }

            copy_disk(&disk, &twice);
            start();
            check("the list is whole", look().problem == NULL);
            check("all of a repair", !pair->repair || same_but_journal(&disk, &once));
        }
    }

    hole = 0;
}

// The start with a change's journal pending, or with no journal in sector 8, and flushes that fail from each of the start's on:
// the driver starts, with a whole list. And a power cut soon after, on a disk with a write cache, which may keep any of the
// start's writes and lose the others: a list that was whole before the start still is, at a next start with or without flushes.
static void test_start_no_flush(void)
{
    static struct disk base;
    static struct disk cut;
    static struct disk mended;
    int whole = 0;
    int broken = 0;
    int stay_broken = 0;
    int losses = 0;
    chance_state = 20261225;
    for (int p = 0; p < COUNT(pairs); p++)
    {
        const struct pair *pair = &pairs[p];
        snprintf(about, sizeof(about), "%s", pair->name);
        no_faults();
        empty_disk();
        pair->fill();
        hole = pair->fill == middle_game || pair->fill == middle_after_a_free_one;
        copy_disk(&base, &disk);
        start();
        writes = 0;
        expect("the change", pair->first(), 0);
        int count = writes;
        for (int k = 1; k <= 2 * count; k++)
        {
            int half = k > count;
            int at = half ? k - count : k;
            copy_disk(&disk, &base);
            start();
            writes = 0;
            cut_at = at;
            torn = half;
            if (sigsetjmp(power, 1) == RAN)
            {
                pair->first();
            }

            torn = 0;
            if (journal_empty())
            {
                continue;
            }

            copy_disk(&cut, &disk);
            int was_whole = look().problem == NULL;
            whole += was_whole;
            broken += !was_whole;
            start();
            copy_disk(&mended, &disk);
            int count_flushes = flushes;
            for (int n = 1; n <= count_flushes; n++)
            {
                snprintf(about, sizeof(about), "%.32s, cut %d%s, the start's flushes fail from %d on", pair->name, at, half ? " torn" : "", n);
                no_faults();
                copy_disk(&disk, &cut);
                no_flushing = n;
                int came = start_driver();
                check("the driver starts", came);
                if (came)
                {
                    check("the list is whole", same_but_journal(&disk, n == 1 && was_whole ? &cut : &mended));
                    check("the journal is empty", journal_empty());
                    expect("the driver lists every entry", list(), look().entries);
                    expect("a change", make("PP.THEN", "128M", "HDL", FIO_O_CREAT | FIO_O_EXCL), 0);
                    check_cache();
                    check_whole(look().loose);
                }

                // The index can't be written either: the driver doesn't start, and the journal is kept.
                no_faults();
                copy_disk(&disk, &cut);
                no_flushing = n;
                bad_write_sector = APA_SECTOR_APAL;
                check("the driver doesn't start", !start_driver());
                check("the journal is kept", same_journal(&cut));
                start();
                check("the next start mends the list", same_disk(&disk, &mended));
            }

            for (int i = 0; i < 24; i++)
            {
                snprintf(about, sizeof(about), "%.32s, cut %d%s, writes of the start lost, %d", pair->name, at, half ? " torn" : "", i);
                no_faults();
                copy_disk(&disk, &cut);
                cache_writes();
                no_flushing = 1;
                check("the driver starts", start_driver());
                caching = 0;
                lose_writes(chance(1u << 16));
                no_flushing = i % 2;
                check("the driver starts again", start_driver());
                losses++;
                int now = look().problem == NULL;
                check("a list that was whole is whole", now || !was_whole);
                stay_broken += !now;
            }
        }
    }

    // No journal in sector 8: nothing, or something else.
    no_faults();
    hole = 0;
    for (int other = 0; other < 2; other++)
    {
        snprintf(about, sizeof(about), "no journal in its sector, %s, no flush works", other ? "something else" : "zeros");
        empty_disk();
        disk_between();
        memset(sector_at(APA_SECTOR_APAL, 1), other ? 0x5A : 0, 512);
        copy_disk(&base, &disk);
        no_flushing = 1;
        int came = start_driver();
        check("the driver starts", came);
        if (came)
        {
            check("the list is as it was", same_but_journal(&disk, &base));
            check("the journal is empty", journal_empty());
            expect("a change", make("PP.THEN", "128M", "HDL", FIO_O_CREAT | FIO_O_EXCL), 0);
            check_whole(0);
        }

        no_faults();
        copy_disk(&disk, &base);
        no_flushing = 1;
        bad_write = 1;
        check("the driver starts where the clearing is written the second time", start_driver() && journal_empty());
        no_faults();
        copy_disk(&disk, &base);
        no_flushing = 1;
        read_only = 1;
        check("the driver doesn't start where no write lands", !start_driver());
        no_faults();
    }

    snprintf(about, sizeof(about), "starts without flushes");
    check("lists were whole and broken, and most mended", whole > 50 && broken > 40 && stay_broken < losses / 4);
    if (getenv("APA_TEST_COUNTS") != NULL)
    {
        printf("start: no flushes: %d lists whole, %d broken, %d of %d broken after a cut\n", whole, broken, stay_broken, losses);
    }
}

// The journal of a change can't be written: tried once more, then the change is refused, nothing of it written and nothing
// after it in the same command, and the list is read as before. Once the journal takes writes again, changes are made.
enum { LOG_ONCE, LOG_TWICE, LOG_DEAD, LOG_DEAD_LANDS, LOG_FAULTS };
static const char *const log_faults[] = {"once", "twice", "and all after it", "but lands, and none after it"};

static void test_unwritten_journal(void)
{
    static struct disk base;
    static struct disk made_once;
    static struct disk after;
    int refused = 0;
    for (int p = 0; p < COUNT(pairs); p++)
    {
        const struct pair *pair = &pairs[p];
        snprintf(about, sizeof(about), "%s", pair->name);
        empty_disk();
        pair->fill();
        hole = pair->fill == middle_game || pair->fill == middle_after_a_free_one;
        start();
        int listed = list(); // which notes the sector of a list's end that doesn't read
        copy_disk(&base, &disk);
        logs = 0;
        expect("the first change", pair->first(), 0);
        int count = logs;
        copy_disk(&made_once, &disk);
        for (int fault = 0; fault < LOG_FAULTS; fault++)
        {
            for (int n = 1; n <= count; n++)
            {
                snprintf(about, sizeof(about), "%.40s: journal write %d fails %s", pair->name, n, log_faults[fault]);
                copy_disk(&disk, &base);
                start();
                logs = unlogged = 0;
                bad_log = n;
                bad_logs = fault == LOG_ONCE ? 1 : fault == LOG_TWICE ? 2 : 0;
                log_lands = fault == LOG_DEAD_LANDS;
                int first = pair->first();
                check_cache();
                if (fault == LOG_ONCE)
                {
                    expect("the change", first, 0);
                    check("the same as on any disk", same_but_journal(&disk, &made_once));
                    continue;
                }

                refused++;
                // A journal that landed and can't be cleared may still make it.
                expect("the change", first, journal_empty() ? -EIO : LOADOUT_HDD_CHANGE_HELD);
                expect("the writes after it", unlogged, 0);
                check("the list as it was", pair->repair ? same_but_journal(&disk, &base) : look().problem == NULL);
                int now = list(); // a journal that landed all the same may be gone through first, as at the next start
                expect("the driver goes by the disk", now, look().problem == NULL ? look().entries : listed);
                copy_disk(&after, &disk);
                if (fault != LOG_TWICE)
                {
                    unlogged = 0;
                    expect("the next change", pair->second(), journal_empty() ? -EIO : LOADOUT_HDD_CHANGE_HELD);
                    check_cache();
                    // A journal that landed names whole headers, so it may be gone through.
                    check("nothing written", fault == LOG_DEAD_LANDS || (unlogged == 0 && same_but_journal(&disk, &after)));
                    now = list();
                    expect("listed", now, look().problem == NULL ? look().entries : listed);
                }

                copy_disk(&after, &disk);
                for (int again = 0; again < 2; again++)
                {
                    copy_disk(&disk, &after);
                    if (again)
                    {
                        start();
                    }
                    else if (fault == LOG_DEAD_LANDS)
                    {
                        continue; // the driver's memory isn't of this disk
                    }

                    no_faults();
                    if (pair->repair)
                    {
                        expect("then it is made", pair->first(), 0);
                        check("the same as on any disk", same_but_journal(&disk, &made_once));
                    }

                    expect("and the next one", pair->second(), 0);
                    check_cache();
                    check("the list is whole", look().problem == NULL);
                    expect("the driver lists every entry", list(), look().entries);
                }
            }
        }
    }

    no_faults();
    hole = 0;
    snprintf(about, sizeof(about), "a journal that isn't written");
    check("changes were refused", refused > 100);
}

// No write lands from one of a change's on, its journal's index on the disk: until it can be ended, a command goes by the
// headers on the disk, not by those the change left in memory.
static void test_unsettled(void)
{
    static const struct
    {
        const char *name;
        void (*fill)(void);
        int (*change)(void);
        const char *asked;
    } cases[] = {
        {"a remove", disk_between, remove_victim, "+VICT"},
        {"a remove at the end", disk_last, remove_victim, "+VICT"},
        {"a rename", disk_between, rename_keep, "+KEEP"},
        {"an install", end_plain, install_new, "PP.NEW"},
    };
    static struct disk base;
    int asked = 0;
    for (int c = 0; c < COUNT(cases); c++)
    {
        snprintf(about, sizeof(about), "%s", cases[c].name);
        empty_disk();
        cases[c].fill();
        copy_disk(&base, &disk);
        start();
        writes = 0;
        expect("the change", cases[c].change(), 0);
        int count = writes;
        for (int from = 1; from <= count; from++)
        {
            snprintf(about, sizeof(about), "%s, no write from %d on", cases[c].name, from);
            no_faults();
            copy_disk(&disk, &base);
            start();
            writes = 0;
            outage = from;
            cases[c].change();
            if (look().problem != NULL)
            {
                continue;
            }

            asked++;
            expect("what is asked for", stat_of(cases[c].asked), find(cases[c].asked) != 0 ? 0 : -ENOENT);
            check_cache();
            expect("the driver lists the disk", list(), look().entries);
        }
    }

    no_faults();
    snprintf(about, sizeof(about), "a journal that can't be ended");
    check("lists were asked", asked > 20);
}

// A header the disk doesn't take in its own place, after the journal took it: written once more. Refused again, the change is
// an error. Where it was the change's first header and the disk has nothing of it, the change isn't made: the journal is empty
// and the next change goes on. Else the journal stays, the answer is LOADOUT_HDD_CHANGE_HELD, and nothing else is changed until
// the change could be ended, by the next command that changes something or at the next start. The list on the disk is read
// meanwhile as it is, without another write. All of it with none, and with half, of a refused write on the disk.
enum { PLACE_ONCE, PLACE_TWICE, PLACE_STAYS, PLACE_UNCLEARED, PLACE_FAULTS };
static const char *const place_faults[] = {"once", "twice", "for good", "twice, and the journal isn't cleared"};

// The first change on the disk in base, with the header at write n refused so: its answer.
static int refused_earlier; // the times it clears its journal before that write
static int refused_change(const struct pair *pair, const struct disk *base, int n, int fault, int half)
{
    no_faults();
    torn = 0;
    copy_disk(&disk, base);
    start();
    writes = clears = 0;
    bad_write = n;
    bad_writes = fault == PLACE_TWICE || fault == PLACE_UNCLEARED;
    lasting = fault == PLACE_STAYS;
    bad_clear = fault == PLACE_UNCLEARED ? refused_earlier + 1 : 0;
    torn = half;
    int result = pair->first();
    bad_write = bad_writes = bad_clear = 0;
    torn = 0;
    return result;
}

// The main partitions of the list on the disk that may not be opened for writing: each the change that is held takes away.
static struct
{
    char name[APA_IDMAX + 1];
    u32 at;
    u32 pieces;
    int opened;
} openings[64];
static int opening_count;

static void open_all(void)
{
    opening_count = 0;
    u32 at = 0;
    for (int i = 0; i < 100; i++)
    {
        apa_header_t header = header_at(at);
        if (header.magic != APA_MAGIC)
        {
            break;
        }

        if (header.type != 0 && !(header.flags & APA_FLAG_SUB) && at != 0 && header.id[0] != '\0')
        {
            memset(&openings[opening_count], 0, sizeof(openings[0]));
            memcpy(openings[opening_count].name, header.id, APA_IDMAX);
            openings[opening_count].at = at;
            openings[opening_count].pieces = header.nsub;
            openings[opening_count].opened = open_as(openings[opening_count].name, FIO_O_RDWR);
            expect("opened to be read", open_as(openings[opening_count].name, FIO_O_RDONLY), 0);
            opening_count++;
        }

        if (header.next <= at)
        {
            break;
        }

        at = header.next;
    }
}

// Once the change is made: those that are still what they were are the ones that opened.
static void check_openings(void)
{
    for (int i = 0; i < opening_count; i++)
    {
        apa_header_t header = header_at(openings[i].at);
        int stays = on_list(openings[i].at) && strncmp(header.id, openings[i].name, APA_IDMAX) == 0 && header.type != 0
                    && header.nsub >= openings[i].pieces;
        expect(openings[i].name, openings[i].opened, stays ? 0 : LOADOUT_HDD_CHANGE_HELD);
        gone_openings += !stays;
    }
}

static void test_refused_place(void)
{
    static struct disk base;
    static struct disk made_once;
    static struct disk as_was;
    static struct disk after;
    static struct disk mended;
    int dropped_changes = 0;
    int held_changes = 0;
    int cuts = 0;
    int apart = 0;
    gone_openings = 0;
    for (int p = 0; p < COUNT(pairs); p++)
    {
        const struct pair *pair = &pairs[p];
        snprintf(about, sizeof(about), "%s", pair->name);
        empty_disk();
        pair->fill();
        hole = pair->fill == middle_game || pair->fill == middle_after_a_free_one;
        start();
        int listed = list();
        copy_disk(&base, &disk);
        start(); // the order of a change's headers goes by the driver's memory
        writes = 0;
        expect("the first change", pair->first(), 0);
        int count = writes;
        static u32 places[WROTE_MAX];
        static int clearings[WROTE_MAX];
        memcpy(places, wrote_at, sizeof(places));
        memcpy(clearings, cleared_at, sizeof(clearings));
        copy_disk(&made_once, &disk);
        for (int run = 0; run < 2 * PLACE_FAULTS * count; run++)
        {
            int n = run / (2 * PLACE_FAULTS) + 1;
            int fault = run / 2 % PLACE_FAULTS;
            int half = run % 2;
            // A header's own place: not the journal's, nor the two sectors a new partition gets wiped, which no list names.
            if ((places[n] >= APA_SECTOR_APAL && places[n] < APA_SECTOR_MIN_OSDSTART) || places[n] % PIECE != 0)
            {
                continue;
            }

            snprintf(about, sizeof(about), "%.36s: the header at write %d refused %s%s", pair->name, n, place_faults[fault],
                     half ? ", torn" : "");
            // The disk before this header's write: with the change's journal, and what the command did before.
            no_faults();
            copy_disk(&disk, &base);
            start();
            writes = 0;
            cut_at = n;
            if (sigsetjmp(power, 1) == RAN)
            {
                pair->first();
            }

            copy_disk(&as_was, &disk);
            // The first header of its change comes right after the journal's index, and nothing of it is on the disk unless half
            // of it landed where the list leads.
            int first = places[n - 1] == APA_SECTOR_APAL && !clearings[n - 1];
            int linked = on_list(places[n]) || pair->repair;
            refused_earlier = 0;
            for (int i = 1; i < n; i++)
            {
                refused_earlier += clearings[i];
            }

            int result = refused_change(pair, &base, n, fault, half);
            int ended = writes;
            apa_header_t now_there = header_at(places[n]);
            copy_disk(&after, &disk);
            copy_disk(&disk, &as_was);
            apa_header_t was_there = header_at(places[n]);
            copy_disk(&disk, &after);
            int untouched = memcmp(&now_there, &was_there, sizeof(was_there)) == 0;
            // Surely not made where the place is as it was; where it isn't but nothing leads to it, only a new header is known
            // to be one.
            int may_drop = first && fault != PLACE_UNCLEARED;
            int dropped = may_drop && (untouched || (!linked && result == -EIO));
            apart += dropped && !untouched;
            check_cache();
            if (fault == PLACE_ONCE)
            {
                expect("the change", result, 0);
                check("the same as on any disk", same_but_journal(&disk, &made_once));
                check("the journal is empty", journal_empty());
                continue;
            }

            expect("the change", result, dropped ? -EIO : LOADOUT_HDD_CHANGE_HELD);
            expect("whether the journal is empty", journal_empty(), dropped);
            check("no header is written after it", ended <= n + 1 + (first ? 2 : 0));
            dropped_changes += dropped;
            not_made = dropped;
            held_changes += !dropped;
            if (dropped && !half)
            {
                check("nothing of the change is on the disk", same_but_journal(&disk, &as_was));
            }

            // Reading goes on, on what the disk has, and tries no write.
            copy_disk(&after, &disk);
            int readable = untouched || !linked;
            writes = 0;
            int now = list();
            check("the list can be read as before", now > 0 || listed < 0 || !readable);
            if (now > 0)
            {
                expect("a partition the change isn't about", stat_of(pair->stay[1] != NULL ? pair->stay[1] : pair->stay[0]), 0);
                expect("the free room", free_room(), 0);
                open_all();
            }

            expect("writes for reading, but the note of a list's end that doesn't read", writes > 0, now < 0);
            check_cache();
            if (!dropped && fault == PLACE_STAYS)
            {
                // Each one after it, and the same one tried again, as long as it waits: none is told that nothing more comes.
                expect("the next change", pair->second(), LOADOUT_HDD_CHANGE_HELD);
                int again = pair->first(); // a new partition may be in the list already
                check("the same one again", again == LOADOUT_HDD_CHANGE_HELD || again == -EEXIST);
                check_cache();
                check("nothing is changed", same_but_note(&disk, &after));
                int whole = look().problem == NULL && look().loose == 0;
                check("the driver starts all the same", start_driver());
                // Where nothing of it was in the list it isn't made any more.
                check("the journal is kept by it, or the list is whole", whole ? journal_empty() && same_but_journal_note(&disk, &after)
                                                                             : same_but_note(&disk, &after));
                expect("the list then", list(), now);
                writes = 0;
                list();
                expect("writes for reading then", writes > 0, now < 0);
                if (!whole)
                {
                    expect("a change then", pair->second(), LOADOUT_HDD_CHANGE_HELD);
                    check("nothing is changed then", same_but_note(&disk, &after));
                }

                check_cache();
            }

            if (dropped && fault == PLACE_STAYS && !pair->repair)
            {
                // The next change on the same disk: made, or refused as truly, or held where its own first header landed.
                int second = pair->second();
                check("the next change", second == 0 || second == -EIO || second == -ENOENT || second == LOADOUT_HDD_CHANGE_HELD);
                expect("whether something waits", journal_empty(), second != LOADOUT_HDD_CHANGE_HELD);
                check("the list is whole, or waits", look().problem == NULL || second == LOADOUT_HDD_CHANGE_HELD);
                check_cache();
                copy_disk(&disk, &after);
            }

            // Once the disk takes it: the start ends the change, or finds nothing to do.
            start();
            check("the next start leaves a whole list", look().problem == NULL || (dropped && pair->repair));
            check("and an empty journal", journal_empty());
            if (dropped)
            {
                check("nothing comes later", same_but_note(&disk, &after));
            }
            else if (now > 0)
            {
                copy_disk(&mended, &disk);
                copy_disk(&disk, &after);
                make_change();
                check_openings();
                copy_disk(&disk, &mended);
            }

            copy_disk(&mended, &disk);
            not_made = dropped || find("+KEEP") != 0; // a rename the start didn't make, as the list was whole without it
            if (!(dropped && pair->repair))
            {
                check_stay(pair);
            }

            // The power off at every write of the refusal and after it: the list from before the change, or with it.
            for (int k = n; k <= ended; k++)
            {
                no_faults();
                copy_disk(&disk, &base);
                cut_at = k;
                if (sigsetjmp(power, 1) == RAN)
                {
                    keep_cut = 1;
                    refused_change(pair, &base, n, fault, half);
                }

                keep_cut = 0;
                cuts++;
                start();
                check("whole after a cut in it", look().problem == NULL || (pair->repair && same_but_note(&disk, &mended)));
                check("empty after a cut in it", journal_empty());
            }

            if (fault != PLACE_TWICE)
            {
                continue;
            }

            // Or the next change ends it, in the same session, wherever that one is cut.
            refused_change(pair, &base, n, fault, half);
            no_faults();
            writes = 0;
            int second = pair->second();
            int seconds = writes;
            check("the next change ends it first", (second != -EIO && second != LOADOUT_HDD_CHANGE_HELD) || (dropped && pair->repair));
            check_cache();
            check("an empty journal after it", journal_empty());
            if (dropped && pair->repair)
            {
                continue;
            }

            check_stay(pair);
            for (int k = 1; k <= 2 * seconds; k++)
            {
                refused_change(pair, &base, n, fault, half);
                no_faults();
                writes = 0;
                cut_at = k > seconds ? k - seconds : k;
                torn = k > seconds;
                if (sigsetjmp(power, 1) == RAN)
                {
                    pair->second();
                    check("the power went", 0);
                }

                cuts++;
                torn = 0;
                start();
                check_stay(pair);
                expect("the driver lists every entry", list(), look().entries);
            }
        }
    }

    no_faults();
    torn = hole = not_made = 0;
    snprintf(about, sizeof(about), "headers refused");
    check("changes were dropped, held and cut", dropped_changes > 80 && held_changes > 100 && cuts > 2000);
    check("new headers' places changed", apart > 10);
    check("partitions weren't opened for writing", gone_openings > 5);
    if (getenv("APA_TEST_COUNTS") != NULL)
    {
        printf("places: %d changes not made, %d held, %d cuts, %d partitions not opened, %d with half a new header\n", dropped_changes, held_changes, cuts, gone_openings,
               apart);
    }
}

// A place at the list's end that never takes a write: an install there isn't made, a removal is, and the next install goes to
// the room it left.
static void test_other_place(void)
{
    static struct disk before;
    snprintf(about, sizeof(about), "a bad place at the list's end");
    empty_disk();
    made("+KEEP", "256M", "PFS");
    made("+VICT", "256M", "PFS");
    made("PP.LAST", "256M", "HDL");
    start();
    bad_write_sector = header_at(0).prev + 256 * MIB;
    for (int i = 0; i < 2; i++)
    {
        copy_disk(&before, &disk);
        expect("an install there", make("PP.NEW", "256M", "HDL", FIO_O_CREAT | FIO_O_EXCL), -EIO);
        check("nothing is changed", same_but_journal(&disk, &before) && journal_empty());
        expect("it isn't there", stat_of("PP.NEW"), -ENOENT);
        check_cache();
    }

    expect("a removal", take_away("+VICT"), 0);
    expect("an install in its place", make("PP.NEW", "256M", "HDL", FIO_O_CREAT | FIO_O_EXCL), 0);
    check("there", find("PP.NEW") != 0);
    start();
    check_whole(0);
}

// The new header of a change is only without a link where the whole list says so: one that something leads to, or a list that
// can't be read to its end, is no proof, and the change is held.
static void test_not_apart(void)
{
    static struct disk base;
    for (int way = 0; way < 3; way++)
    {
        static const char *const ways[] = {"a link back to it", "a piece named there", "a header that doesn't read"};
        snprintf(about, sizeof(about), "a new header's place with %s", ways[way]);
        empty_disk();
        made("+KEEP", "256M", "PFS");
        made("PP.LAST", "256M", "HDL");
        u32 end = header_at(0).prev + 256 * MIB;
        apa_header_t header = header_at(way == 0 ? 0 : find("+KEEP"));
        if (way == 0)
        {
            header.prev = end;
            put_header(0, &header);
        }
        else if (way == 1)
        {
            header.nsub = 1;
            header.subs[0].start = end;
            header.subs[0].length = 256 * MIB;
            put_header(find("+KEEP"), &header);
        }

        copy_disk(&base, &disk);
        start();
        bad_write_sector = end;
        torn = 1; // so its place doesn't read as before
        bad_after = way == 2 ? end : NO_SECTOR;
        bad_after_at = find("+KEEP");
        expect("the install", make("PP.NEW", "256M", "HDL", FIO_O_CREAT | FIO_O_EXCL), LOADOUT_HDD_CHANGE_HELD);
        check("the journal is kept", !journal_empty());
        bad_after = NO_SECTOR;
        torn = 0;
        check_cache();
        copy_disk(&base, &disk);
        start();
        check("the old list or the new one at the next start", old_or_new(&base));
    }
}

// A wrong link that can't be mended as its header takes no write: reading isn't refused for it, a change is, and a disk that
// takes it again is mended.
static void test_refused_mend_place(void)
{
    snprintf(about, sizeof(about), "a wrong link whose header takes no write");
    empty_disk();
    disk_between();
    u32 at = find("PP.B");
    apa_header_t header = header_at(at);
    header.prev += 8;
    put_header(at, &header);
    start();
    int listed = look().entries;
    bad_write_sector = at;
    for (int i = 0; i < 2 * SLOTS; i++)
    {
        writes = 0;
        expect("the open", open_game(), 0);
        check("which tries the write once a session", (writes > 0) == (i == 0));
        writes = 0;
        expect("its stat", stat_of("PP.C"), 0);
        expect("the free room", free_room(), 0);
        check("the listing", list() > 0);
        expect("their writes", writes, 0);
        check_cache();
        expect("a new one", make("PP.NEW", "128M", "HDL", FIO_O_CREAT | FIO_O_EXCL), -EIO);
        check_cache();
    }

    check("the link is as it was", header_at(at).prev % PIECE == 8 && find("PP.NEW") == 0);
    no_faults();
    expect("a new one once it takes it", make("PP.NEW", "128M", "HDL", FIO_O_CREAT | FIO_O_EXCL), 0);
    check("which mends the link", look().problem == NULL && look().entries >= listed);
    // A journal that only wasn't cleared is ended by reading too, as before.
    clears = 0;
    bad_clear = 1;
    expect("a change whose journal isn't cleared", take_away("PP.NEW"), LOADOUT_HDD_CHANGE_HELD);
    no_faults();
    check("the journal is kept", !journal_empty());
    expect("the open", open_game(), 0);
    check("which ends it", journal_empty());
    start();
    check_whole(0);
}

// A header the disk refuses is still one to be written.
static void test_refused_header(void)
{
    snprintf(about, sizeof(about), "a header refused");
    empty_disk();
    disk_between();
    start();
    int err;
    apa_cache_t *clink = apaCacheGetHeader(0, find("PP.A"), APA_IO_MODE_READ, &err);
    clink->flags |= APA_CACHE_FLAG_DIRTY;
    bad_write_sector = clink->sector;
    writes = 0;
    expect("its write", apaCacheFlushDirty(clink), -EIO);
    expect("the tries", writes, 2);
    check("it isn't on the disk", (clink->flags & APA_CACHE_FLAG_DIRTY) != 0);
    no_faults();
    expect("its write once the disk takes it", apaCacheFlushDirty(clink), 0);
    check("it is on the disk", (clink->flags & APA_CACHE_FLAG_DIRTY) == 0);
    apaCacheFree(clink);
    check_cache();
}

// A disk that doesn't take __mbr's header isn't formatted.
static void test_refused_format(void)
{
    static iomanX_iop_file_t file;
    memset(&file, 0, sizeof(file));
    snprintf(about, sizeof(about), "a format whose first header is refused");
    empty_disk();
    disk_between();
    start();
    bad_write_sector = APA_SECTOR_MBR;
    expect("the format", hddFormat(&file, "hdd0:", NULL, NULL, 0), -EIO);
    check_cache();
    no_faults();
    expect("the format of a disk that takes it", hddFormat(&file, "hdd0:", NULL, NULL, 0), 0);
    check_cache();
    check("a new list", look().problem == NULL && find("__common") != 0 && find("PP.A") == 0);
    expect("a stat after it", stat_of("__common"), 0);
}

static void disk_swap(void)
{
    made("+GAP", "128M", "PFS");
    made("+VICT", "128M", "PFS");
    made("_tmp", "128M", "PFS");
    made("PP.B", "128M", "HDL");
    expect("a gap", take_away("+GAP"), 0);
}

static int swap_names(void)
{
    static iomanX_iop_file_t file;
    char name[] = "PP.B";
    memset(&file, 0, sizeof(file));
    return hddDevctl(&file, "hdd0:", HDIOC_SWAPTMP, name, sizeof(name), NULL, 0);
}

// Every part of a change's headers on the disk, in any order, with the journal there: what a cut leaves, also with a write cache.
// The start ends in the list from before the change or in the whole one, and never takes one with a part of it for either.
// under is what lies where the change makes a header: removed partitions' own, which a removal leaves on the disk, with the
// links that make each fit the list best.
enum { NOTHING_UNDER, REMOVED_UNDER, PIECE_UNDER, SAME_NAME_UNDER, FREE_UNDER, UNDERS };
static const char *const unders[] = {"", ", over a removed one", ", over a removed piece", ", over one of its name", ", over a free one"};
static int parts_tried[UNDERS];
static int parts_wrong[UNDERS];

// The headers a journal on the disk has for places that no list of base has: under's there, in base.
static void put_under(struct disk *base, int under)
{
    static struct disk now;
    apa_journal_t index;
    copy_disk(&now, &disk);
    memcpy(&index, sector_at(APA_SECTOR_APAL, 1), sizeof(index));
    for (int i = 0; i < index.num; i++)
    {
        copy_disk(&disk, &now);
        apa_header_t header = header_at(APA_SECTOR_APAL_HEADERS + 2 * (u32)i);
        copy_disk(&disk, base);
        if (on_list(header.start) || header_at(header.start).magic == APA_MAGIC)
        {
            continue;
        }

        header.created.year = 1999;
        if (under != SAME_NAME_UNDER)
        {
            memset(header.id, 0, sizeof(header.id));
            strcpy(header.id, under == FREE_UNDER ? "__empty" : "PP.OLD");
            header.type = under == FREE_UNDER ? 0 : APA_TYPE_HDL;
            header.flags = under == PIECE_UNDER ? APA_FLAG_SUB : 0;
            header.main = under == PIECE_UNDER ? PIECE : 0;
            header.number = under == PIECE_UNDER;
            header.nsub = 0;
        }

        put_header(header.start, &header);
        copy_disk(base, &disk);
    }

    copy_disk(&disk, &now);
}

static int parts_of_changes_over(const char *name, void (*fill)(void), int (*change)(void), int under)
{
    static struct disk base;
    static struct disk old;
    static struct disk whole;
    static struct disk part;
    static struct disk bare;
    int tried = 0;
    snprintf(about, sizeof(about), "%s", name);
    year = 0;
    empty_disk();
    fill();
    copy_disk(&base, &disk);
    start();
    writes = 0;
    change();
    int count = writes;
    static u32 places[WROTE_MAX];
    static int clearings[WROTE_MAX];
    memcpy(places, wrote_at, sizeof(places));
    memcpy(clearings, cleared_at, sizeof(clearings));
    copy_disk(&bare, &base);
    for (int run = 1 - (under != NOTHING_UNDER) * count; run < count; run++)
    {
        // Below 1 only for what lies under the change.
        int planting = run <= 0;
        run += planting * count;
        if (run >= count || places[run] != APA_SECTOR_APAL || clearings[run])
        {
            run -= planting * count;
            continue;
        }

        // Cut right after the journal's index.
        no_faults();
        copy_disk(&disk, planting ? &bare : &base);
        start();
        writes = 0;
        cut_at = run + 1;
        if (sigsetjmp(power, 1) == RAN)
        {
            change();
        }

        if (planting)
        {
            put_under(&base, under);
            run -= count;
            continue;
        }

        copy_disk(&old, &disk);
        apa_journal_t index;
        memcpy(&index, sector_at(APA_SECTOR_APAL, 1), sizeof(index));
        make_change();
        copy_disk(&whole, &disk);
        int states = 1;
        for (int i = 0; i < index.num; i++)
        {
            states *= 3;
        }

        // Each header not written, written, or half written.
        for (int state = 0; state < states; state++)
        {
            snprintf(about, sizeof(about), "%.40s, change at %d, part %d%s", name, run, state, unders[under]);
            copy_disk(&disk, &old);
            int left = state;
            for (int i = 0; i < index.num; i++, left /= 3)
            {
                apa_header_t header = header_at(APA_SECTOR_APAL_HEADERS + 2 * (u32)i);
                for (int j = 0; j < (left % 3 == 0 ? 0 : left % 3 == 1 ? 2 : 1); j++)
                {
                    memcpy(sector_at(index.sectors[i] + (u32)j, 1), (unsigned char *)&header + 512 * j, 512);
                }
            }

            copy_disk(&part, &disk);
            start();
            tried++;
            int is_old = same_but_journal_note(&disk, &old);
            // New headers that nothing leads to may lie there.
            int hidden = !is_old && same_but_journal_note(&disk, &part) && same_list(&disk, &old);
            int right = is_old || hidden || same_but_journal_note(&disk, &whole);
            check("the old list or the new one", right);
            parts_tried[under]++;
            parts_wrong[under] += !right;
            check("an empty journal", journal_empty());
        }
    }

    return tried;
}

static int parts_of_changes(const char *name, void (*fill)(void), int (*change)(void))
{
    int tried = 0;
    for (int under = 0; under < UNDERS; under++)
    {
        tried += parts_of_changes_over(name, fill, change, under);
    }

    return tried;
}

// Removed partitions as this driver itself leaves them, with an older clock.
static void end_removed(void)
{
    end_plain();
    made("+FILL", "256M", "PFS");
    made("PP.OLD", "256M", "HDL");
    expect("a removal", take_away("PP.OLD"), 0);
    year = 2026;
}

static void end_removed_same(void)
{
    end_plain();
    made("+FILL", "256M", "PFS");
    made("PP.NEW", "256M", "HDL");
    expect("a removal", take_away("PP.NEW"), 0);
    year = 2026;
}

static void halves_removed(void)
{
    made("+KEEP", "512M", "PFS");
    made("PP.B", "512M", "HDL");
    while (find("PP.B") % (1024 * MIB) != 0)
    {
        empty_disk();
        made("+FIRST", "512M", "PFS");
        made("PP.B", "512M", "HDL");
    }

    expect("a removal", take_away("PP.B"), 0);
    made("+HALF", "256M", "PFS");
    made("PP.OLD", "256M", "HDL");
    made("PP.LAST", "256M", "HDL");
    expect("a removal", take_away("+HALF"), 0);
    expect("a removal", take_away("PP.OLD"), 0);
    year = 2026;
}

static void test_parts_of_changes(void)
{
    int tried = parts_of_changes("two names swapped", disk_swap, swap_names);
    check("a swap was tried", tried >= 9);
    for (int p = 0; p < COUNT(pairs); p++)
    {
        if (!pairs[p].repair)
        {
            tried += parts_of_changes(pairs[p].name, pairs[p].fill, pairs[p].first);
            tried += parts_of_changes(pairs[p].name, pairs[p].fill, pairs[p].second);
        }
    }

    for (int d = 0; d < COUNT(disks); d++)
    {
        tried += parts_of_changes(disks[d].name, disks[d].fill, remove_victim);
    }

    static const struct
    {
        const char *name;
        void (*fill)(void);
    } removed[] = {{"over one removed at the end", end_removed}, {"over one of its name", end_removed_same}, {"over a removed half", halves_removed}};
    for (int r = 0; r < COUNT(removed); r++)
    {
        tried += parts_of_changes_over(removed[r].name, removed[r].fill, install_plain, NOTHING_UNDER);
        tried += parts_of_changes_over(removed[r].name, removed[r].fill, install_new, NOTHING_UNDER);
        tried += parts_of_changes_over(removed[r].name, removed[r].fill, install_more, NOTHING_UNDER);
    }

    year = 0;
    snprintf(about, sizeof(about), "parts of changes");
    check("many", tried > 2500);
    if (getenv("APA_TEST_COUNTS") != NULL)
    {
        for (int under = 0; under < UNDERS; under++)
        {
            printf("parts%s: %d starts, %d wrong\n", unders[under], parts_tried[under], parts_wrong[under]);
        }
    }
}

// What loadoutListClean takes for a list no change is half done in.
static void test_clean(void)
{
    static struct disk base;
    static const char *const ways[] = {"as made", "a piece with its partition's name", "a piece with another name",
                                       "a piece nothing names", "a piece its table doesn't name whole", "a piece named twice",
                                       "a piece that isn't in the list", "a piece of another partition", "two of one name",
                                       "a last one past the disk's end", "__mbr with another last one"};
    for (int way = 0; way < COUNT(ways); way++)
    {
        snprintf(about, sizeof(about), "a clean list: %s", ways[way]);
        no_faults();
        empty_disk();
        made("+KEEP", "256M", "PFS");
        made("+VICT", "256M", "PFS");
        added("+VICT", "128M");
        added("+VICT", "128M");
        made("PP.LAST", "256M", "HDL");
        start();
        u32 main_at = find("+VICT");
        apa_header_t main_part = header_at(main_at);
        u32 piece_at = main_part.subs[0].start;
        apa_header_t piece = header_at(piece_at);
        apa_header_t last = header_at(find("PP.LAST"));
        apa_header_t mbr = header_at(0);
        u32 changed[1] = {main_at};
        switch (way)
        {
        case 1:
        case 2:
            strcpy(piece.id, way == 1 ? "+VICT" : "+OLD");
            break;
        case 3:
            main_part.nsub = 1;
            break;
        case 4:
            main_part.subs[0].length /= 2;
            break;
        case 5:
            main_part.subs[main_part.nsub++] = main_part.subs[0];
            break;
        case 6:
            piece.start = 6 * 1024 * MIB;
            main_part.subs[main_part.nsub] = main_part.subs[0];
            main_part.subs[main_part.nsub++].start = piece.start;
            put_header(piece.start, &piece);
            piece = header_at(piece_at);
            break;
        case 7:
            piece.main = find("+KEEP");
            break;
        case 8:
            memcpy(last.id, main_part.id, APA_IDMAX);
            break;
        case 9:
            disk_size = last.start + last.length - 8;
            break;
        case 10:
            mbr.prev = main_at;
            break;
        }

        put_header(main_at, &main_part);
        put_header(piece_at, &piece);
        put_header(last.start, &last);
        put_header(0, &mbr);
        copy_disk(&base, &disk);
        hddDevices[0].totalLBA = disk_size;
        expect("clean", loadoutListClean(0, changed, NULL, 1), way <= 1);
        check("nothing is written", same_disk(&disk, &base));
        check_cache();
        disk_size = DISK;
        hddDevices[0].totalLBA = disk_size;
    }
}

// A change that waits, held or cut, then partitions made by a program on a PC that neither reads the journal nor clears it: the
// start leaves them in the list.
static void test_other_program(void)
{
    static struct disk journal;
    for (int run = 0; run < 30; run++)
    {
        int how = run % 3; // held, cut before its headers, or cut after them, before the journal's clearing
        int cut = how != 0;
        int over = run / 15; // where a removed partition's header lies
        int kind = run / 3 % 5; // an install or a removal at the end, a rename, an install into a gap, one that splits a gap
        static const char *const kinds[] = {"an install at the end", "a removal at the end", "a rename", "an install into a gap", "a split gap"};
        static const char *const hows[] = {"held", "cut", "done"};
        snprintf(about, sizeof(about), "%s %s%s, then another program", kinds[kind], hows[how], over ? " over a removed one" : "");
        no_faults();
        empty_disk();
        if (kind == 4)
        {
            halves_removed();
            year = 0;
        }

        if (kind != 4)
        {
            made("+KEEP", "256M", "PFS");
        }

        if (kind == 3)
        {
            made("+GAP", "256M", "PFS");
        }

        made("PP.B", "256M", "HDL");
        if (kind == 3)
        {
            expect("a gap", take_away("+GAP"), 0);
        }

        if (over)
        {
            made("PP.OLD", "256M", "HDL");
            expect("a removal", take_away("PP.OLD"), 0);
        }

        start();
        // Held at its second header, a rename at its only one, whose journal isn't cleared; or cut right after its last journal.
        int (*change)(void) = kind == 1 ? remove_b : kind == 2 ? rename_keep : install_plain;
        copy_disk(&journal, &disk);
        writes = 0;
        change();
        int last = 0;
        for (int i = 1; i <= writes; i++)
        {
            last = wrote_at[i] == APA_SECTOR_APAL && !cleared_at[i] && (kind != 4 || last == 0) ? i : last;
        }

        copy_disk(&disk, &journal);
        start();
        writes = 0;
        if (cut)
        {
            cut_at = last + 1;
            while (how == 2 && !cleared_at[cut_at])
            {
                cut_at++;
            }

            if (sigsetjmp(power, 1) == RAN)
            {
                change();
            }
        }
        else
        {
            bad_write = kind == 2 ? last + 1 : last + (kind == 3 ? 1 : 2);
            bad_writes = 1;
            clears = 0;
            bad_clear = 1;
            change();
        }

        check("it waits", !journal_empty());
        no_faults();
        copy_disk(&journal, &disk);
        // The other program's own: it goes by the list, and here by this driver without that journal.
        without_journal(&disk);
        start();
        // In the gap itself, and once both behind it.
        expect("one of its games", make("PP.PC1", kind == 3 && over ? "512M" : "256M", "HDL", FIO_O_CREAT | FIO_O_EXCL), 0);
        expect("and another", make("PP.PC2", kind == 3 && over ? "512M" : "256M", "HDL", FIO_O_CREAT | FIO_O_EXCL), 0);
        int whole = look().problem == NULL;
        for (int i = 0; i < journal.count; i++)
        {
            if (journal.lba[i] >= APA_SECTOR_APAL && journal.lba[i] < APA_SECTOR_MIN_OSDSTART)
            {
                memcpy(sector_at(journal.lba[i], 1), journal.data[i], 512);
            }
        }

        start();
        check("its list was whole", whole);
        check("both are there still", find("PP.PC1") != 0 && find("PP.PC2") != 0);
        check("an install that wasn't begun isn't made", kind != 3 || !over || how != 1 || find("PP.NEW") == 0);
        check("the journal is empty", journal_empty());
        check_whole(0);
        expect("the next change", take_away("PP.PC1"), 0);
        check_whole(0);
    }
}

// The notes of what lay under a change's headers count only with their mark, which is for the journal's own places: behind
// another driver's index anything may lie.
static void test_notes_of_another_driver(void)
{
    // Last, another program added a game behind the removed one that had come back: the change comes first, and that is lost.
    for (int way = 0; way < 3; way++)
    {
        int marked = way != 0;
        snprintf(about, sizeof(about), "the notes under a change, %s%s", marked ? "marked" : "the mark another one's", way == 2 ? ", then another program" : "");
        no_faults();
        empty_disk();
        end_plain();
        made("+FILL", "256M", "PFS");
        made("PP.OLD", "256M", "HDL");
        u32 at = find("PP.OLD");
        apa_header_t before = header_at(header_at(at).prev);
        apa_header_t mbr = header_at(0);
        expect("a removal", take_away("PP.OLD"), 0);
        start();
        writes = 0;
        cut_at = 5; // after three headers in the journal and its index
        if (sigsetjmp(power, 1) == RAN)
        {
            install_plain();
        }

        no_faults();
        put_header(before.start, &before);
        put_header(0, &mbr);
        apa_journal_t index;
        memcpy(&index, sector_at(APA_SECTOR_APAL, 1), sizeof(index));
        expect("the journal's headers", index.num, 3);
        index.sectors[COUNT(index.sectors) - 1] += !marked;
        if (way == 2)
        {
            memset(sector_at(APA_SECTOR_APAL, 1) + 4, 0, 4); // no change waits for that program
            apa_header_t more = header_at(APA_SECTOR_APAL_HEADERS);
            check("the new header comes first in the journal", more.start == at);
            apa_header_t old = header_at(at);
            strcpy(more.id, "PP.PC1");
            more.start = at + old.length;
            more.prev = at;
            old.next = more.start;
            mbr.prev = more.start;
            put_header(more.start, &more);
            put_header(at, &old);
            put_header(0, &mbr);
            check("its list is whole", look().problem == NULL && find("PP.PC1") != 0 && find("PP.OLD") == at);
        }

        memcpy(sector_at(APA_SECTOR_APAL, 1), &index, sizeof(index));
        start();
        check("the change is made where they say so", (find("PP.NEW") == at) == marked && (find("PP.OLD") == at) == !marked);
        check("the journal is empty", journal_empty());
        check_whole(0);
    }
}

// A journal that isn't one of this list, beside a list that isn't whole: nothing of it is written, and it is cleared.
static void test_wrong_journal(void)
{
    static struct disk was;
    static const char *const ways[] = {"a header of another place", "a header with a wrong sum", "something else for a header", "too many",
                                       "fewer than none", "far too many"};
    for (int way = 0; way < COUNT(ways); way++)
    {
        snprintf(about, sizeof(about), "a journal with %s", ways[way]);
        no_faults();
        empty_disk();
        end_plain();
        start();
        writes = 0;
        cut_at = 6; // one of the change's headers there, the next not
        if (sigsetjmp(power, 1) == RAN)
        {
            install_new();
        }

        no_faults();
        apa_journal_t index;
        memcpy(&index, sector_at(APA_SECTOR_APAL, 1), sizeof(index));
        check("a change waits, and the list isn't whole", index.num > 1);
        u32 at = APA_SECTOR_APAL_HEADERS + 2 * (u32)(index.num - 1);
        apa_header_t header = header_at(at);
        if (way == 0)
        {
            header.start += PIECE;
            put_header(at, &header);
        }
        else if (way == 1)
        {
            sector_at(at, 1)[700 % 512] ^= 1;
        }
        else if (way == 2)
        {
            memset(sector_at(at, 1), 0x5A, 512);
        }

        // All the index has room for are right, and what lies behind it in memory may well name __mbr's place.
        for (int i = 0; way == 3 && i <= COUNT(index.sectors); i++)
        {
            apa_header_t each = i < COUNT(index.sectors) ? header : header_at(0);
            put_header(APA_SECTOR_APAL_HEADERS + 2 * (u32)i, &each);
            if (i < COUNT(index.sectors))
            {
                index.sectors[i] = header.start;
            }
        }

        index.num = way == 3 ? COUNT(index.sectors) + 1 : way == 4 ? -3 : way == 5 ? 0x7FFFFFFF : index.num;
        memcpy(sector_at(APA_SECTOR_APAL, 1), &index, sizeof(index));
        // So that the list isn't whole whatever was written.
        apa_header_t mbr = header_at(0);
        mbr.prev = 0;
        put_header(0, &mbr);
        copy_disk(&was, &disk);
        volatile int came = 0;
        alarm(2);
        if (sigsetjmp(power, 1) == RAN)
        {
            came = start_driver();
        }

        alarm(0);
        check("the driver starts", came);
        check("nothing of it is written", same_but_journal(&disk, &was));
        check("it is cleared", journal_empty());
        check_cache();
    }
}

// __mbr's own sector refused, and unread or half written then: the start writes it from the journal and ends the change, on a
// disk where that is surely what lies there, and on no other.
static void test_unread_mbr(void)
{
    static struct disk was;
    static const char *const ways[] = {"unread until it is written", "half written", "of something else", "unread, a header of the journal wrong",
                                       "unread, no __mbr in the journal", "unread for good",
                                       "right in its first sector's sum, as ps2sdk's driver with GPT takes it"};
    for (int way = 0; way < COUNT(ways); way++)
    {
        snprintf(about, sizeof(about), "__mbr %s", ways[way]);
        no_faults();
        empty_disk();
        end_plain();
        start();
        if (way == 4)
        {
            writes = 0;
            cut_at = 3;
            if (sigsetjmp(power, 1) == RAN)
            {
                rename_last();
            }
        }
        else
        {
            bad_write_sector = APA_SECTOR_MBR;
            expect("the install", make("PP.NEW", "256M", "HDL", FIO_O_CREAT | FIO_O_EXCL), LOADOUT_HDD_CHANGE_HELD);
        }

        no_faults();
        apa_journal_t index;
        memcpy(&index, sector_at(APA_SECTOR_APAL, 1), sizeof(index));
        if (way == 1)
        {
            sector_at(APA_SECTOR_MBR, 1)[12] ^= 0xFF;
        }
        else if (way == 2)
        {
            memset(sector_at(APA_SECTOR_MBR, 1), 0xEE, 512);
        }
        else if (way == 3)
        {
            sector_at(APA_SECTOR_APAL_HEADERS, 1)[40] ^= 1;
        }

        else if (way == 6)
        {
            apa_header_t mbr = header_at(0);
            mbr.subs[60].length = 7;
            put_header(0, &mbr);
            mbr.checksum -= 7;
            memcpy(sector_at(APA_SECTOR_MBR, 1), &mbr, 512);
        }

        copy_disk(&was, &disk);
        writes = 0;
        bad_sector = way == 1 || way == 2 || way == 6 ? NO_SECTOR : APA_SECTOR_MBR;
        mends_unread = way != 5;
        int came = start_driver();
        mends_unread = 0;
        expect("the disk can be used", came, way <= 1);
        if (came)
        {
            check("the change is made", find("PP.NEW") != 0 && journal_empty());
            check_whole(0);
        }
        else if (way != 5)
        {
            check("nothing is written", same_disk(&disk, &was));
        }

        check_cache();
    }
}

// __mbr that fails a few reads and then reads isn't written: another program changed the list since the journal's change was
// done, and what it added stays. The driver's first look reads it once.
static void test_mbr_reads_late(void)
{
    static struct disk journal;
    for (int fails = 1; fails <= 4; fails++)
    {
        snprintf(about, sizeof(about), "__mbr unread %d times", fails);
        no_faults();
        empty_disk();
        end_plain();
        start();
        bad_clear = 1;
        clears = 0;
        expect("the install", install_plain(), 0);
        check("its journal is there", !journal_empty());
        no_faults();
        copy_disk(&journal, &disk);
        without_journal(&disk);
        start();
        expect("another program's game", make("PP.PC1", "256M", "HDL", FIO_O_CREAT | FIO_O_EXCL), 0);
        for (int i = 0; i < journal.count; i++)
        {
            if (journal.lba[i] >= APA_SECTOR_APAL && journal.lba[i] < APA_SECTOR_MIN_OSDSTART)
            {
                memcpy(sector_at(journal.lba[i], 1), journal.data[i], 512);
            }
        }

        bad_sector = APA_SECTOR_MBR;
        bad_times = fails;
        writes = 0;
        int came = start_driver();
        check("the disk can be used", came);
        if (!came)
        {
            continue;
        }

        // From the fourth on it counts as unread.
        check("the other program's game stays", fails == 4 || find("PP.PC1") != 0);
        check("__mbr isn't written", fails == 4 || wrote_at[1] != APA_SECTOR_MBR);
        check("the journal is empty", journal_empty());
        check_whole(0);
    }
}

// A drive with a write cache takes a header, and only the flush after it says that the sector didn't: written again, or, where
// it is lost each time, the change is held; never told as made.
static void test_lost_in_flush(void)
{
    static const char *const cases[] = {"an install's new header", "the link to it", "__mbr with it", "a removal's next one", "a removal's own"};
    for (int run = 0; run < 2 * COUNT(cases); run++)
    {
        int again = run % 2;
        int what = run / 2;
        snprintf(about, sizeof(about), "%s lost in the flush%s", cases[what], again ? ", each time" : "");
        no_faults();
        empty_disk();
        made("PP.A", "256M", "HDL");
        made("PP.B", "256M", "HDL");
        made("PP.C", "256M", "HDL");
        if (what == 3)
        {
            // Free room before the one removed, so that the next one gets another link.
            empty_disk();
            made("+GAP", "128M", "PFS");
            made("PP.B", "128M", "HDL");
            made("PP.C", "128M", "HDL");
            while (find("PP.B") % (256 * MIB) == 0)
            {
                empty_disk();
                made("+FIRST", "128M", "PFS");
                made("+GAP", "128M", "PFS");
                made("PP.B", "128M", "HDL");
                made("PP.C", "128M", "HDL");
            }

            expect("a gap", take_away("+GAP"), 0);
        }

        start();
        u32 at = what == 0 ? header_at(0).prev + 256 * MIB : what == 1 ? header_at(0).prev : what == 2 ? 0 : find(what == 3 ? "PP.C" : "PP.B");
        cache_writes();
        lost_sector = at;
        lost_again = again;
        int result = what < 3 ? make("PP.NEW", "256M", "HDL", FIO_O_CREAT | FIO_O_EXCL) : remove_b();
        expect("the change", result, again ? LOADOUT_HDD_CHANGE_HELD : 0);
        expect("whether it waits", !journal_empty(), again);
        check("the list", again || look().problem == NULL);
        check_cache();
        if (again)
        {
            // The start meets the same: it holds the change too, and the disk can be read.
            cache_writes();
            check("the driver starts", start_driver());
            check("it waits, or the list is whole", !journal_empty() || look().problem == NULL);
        }

        start();
        check("the list in the end", look().problem == NULL && journal_empty());
        if (!again)
        {
            check("the change is there", (find("PP.NEW") != 0) == (what < 3) && (find("PP.B") != 0) == (what < 3));
        }
    }
}

// While a change is held, or a link can't be mended, commands that only read keep the headers they have in memory; and the
// driver tells whether one is held.
static void test_reading_meanwhile(void)
{
    for (int mend = 0; mend < 2; mend++)
    {
        snprintf(about, sizeof(about), "reading while %s", mend ? "a link can't be mended" : "a change is held");
        empty_disk();
        disk_between();
        u32 at = find(mend ? "PP.B" : "PP.C");
        if (mend)
        {
            apa_header_t header = header_at(at);
            header.prev += 8;
            put_header(at, &header);
        }

        start();
        expect("nothing waits", waits(), 0);
        if (mend)
        {
            bad_write_sector = at;
        }
        else
        {
            bad_write_sector = 0;
            expect("an install", make("PP.NEW", "1G", "HDL", FIO_O_CREAT | FIO_O_EXCL), LOADOUT_HDD_CHANGE_HELD);
        }

        expect("a stat", stat_of("PP.C"), 0);
        expect("a stat", stat_of("PP.C"), 0);
        reads = 0;
        expect("the next stat", stat_of("PP.C"), 0);
        expect("an open", open_as("PP.C", FIO_O_RDONLY), 0);
        check("which read nothing again", cache_size < 48 || reads == 0);
        expect("whether one waits", waits(), !mend);
        check_cache();
        no_faults();
        expect("a change", take_away("PP.C"), 0);
        expect("nothing waits after it", waits(), 0);
        check_whole(0);
    }

    // A mend refused with half of it on the disk is held, and no read's error.
    snprintf(about, sizeof(about), "a mend half written");
    empty_disk();
    disk_between();
    u32 at = find("PP.B");
    apa_header_t header = header_at(at);
    header.prev += 8;
    header.subs[63].length = 1; // so that its second half isn't what lies there
    put_header(at, &header);
    start();
    bad_write_sector = at;
    torn = 1;
    int before = stat_of("PP.A");
    expect("a stat of one before it", before, 0);
    expect("a stat of one after it", stat_of("PP.C"), 0);
    torn = 0;
    expect("it waits", waits(), 1);
    no_faults();
    start();
    check("the list in the end", look().problem == NULL);
}

// Whether the headers the driver has in memory are the disk's.
static int memory_is_disk(void)
{
    int right = 1;
    int count = disk.count;
    for (int i = 0; i < count; i++)
    {
        u32 at = disk.lba[i];
        apa_header_t header = header_at(at);
        int error;
        if (at % PIECE != 0 || header.magic != APA_MAGIC || header.start != at || (u32)apaCheckSum(&header, 1) != header.checksum)
        {
            continue;
        }

        apa_cache_t *cached = apaCacheGetHeader(0, at, APA_IO_MODE_READ, &error);
        right &= cached != NULL && memcmp(cached->header, &header, sizeof(header)) == 0;
        if (cached != NULL)
        {
            apaCacheFree(cached);
        }
    }

    return right;
}

// What the driver has in memory after a change it didn't make, or only a part of, is what the disk has: a command that reads
// goes by it.
static void test_memory(void)
{
    static struct disk before_start;
    snprintf(about, sizeof(about), "a repair held");
    empty_disk();
    last_never_written();
    copy_disk(&before_start, &disk);
    start();
    writes = 0;
    expect("a repair", repair_list(), 0);
    u32 last = wrote_at[5]; // after two headers in the journal, its index and __mbr
    check("its second header is a partition's", last != 0 && last % PIECE == 0);
    no_faults();
    copy_disk(&disk, &before_start);
    start();
    bad_write_sector = last;
    expect("the repair", repair_list(), LOADOUT_HDD_CHANGE_HELD);
    check("the memory", memory_is_disk());

    snprintf(about, sizeof(about), "a header changed while nothing may be");
    expect("nothing may be changed", apaCacheSettle(0, 0) != 0, 1);
    int error;
    apa_cache_t *clink = apaCacheGetHeader(0, 0, APA_IO_MODE_READ, &error);
    clink->header->nsub ^= 1;
    clink->flags |= APA_CACHE_FLAG_DIRTY;
    apaCacheFree(clink);
    apaCacheEnd();
    check("the memory", memory_is_disk());
    check_cache();
    no_faults();

    // A change that isn't made, as its first header was refused twice, isn't made by a flush that fails just then either.
    empty_disk();
    disk_last();
    copy_disk(&before_start, &disk);
    for (int flush = 1; flush <= 8; flush++)
    {
        snprintf(about, sizeof(about), "a rename not made, flush %d fails", flush);
        no_faults();
        copy_disk(&disk, &before_start);
        start();
        writes = flushes = 0;
        bad_write = flush == 1 ? 2 : 3; // after one header in the journal and, where the flush before it works, its index
        bad_writes = 1;
        bad_flush = flush;
        expect("the rename", rename_keep(), -EIO);
        no_faults();
        check("the disk", same_but_journal_note(&disk, &before_start));
        check("nothing waits", journal_empty());
        check_cache();
    }
}

// Every write fails from one of a change's on, and works again from one of the next change's on: that one read the list
// before the headers the first one's journal still held were on the disk, so it is refused whole unless the journal was
// ended at its start.
static void test_outage(void)
{
    static const struct pair outages[] = {
        {"rename, remove", disk_between, rename_keep, remove_victim, 0, 0, {"PP.A", "PP.C"}},
        {"rename, install", disk_last, rename_keep, install_new, 0, 0, {"+VICT"}},
        {"remove, remove", disk_joined, remove_victim, remove_keep, 0, 0, {"PP.F"}},
        {"remove, install", disk_between, remove_victim, install_new, 0, 0, {"+KEEP", "PP.A", "PP.C"}},
        {"install, remove", disk_joined, install_new, remove_victim, 0, 0, {"+KEEP", "PP.F"}},
        {"remove, names swapped", disk_swap, remove_victim, swap_names, 0, 0, {"_tmp", "PP.B"}},
    };
    static struct disk base;
    int within = 0;
    for (int p = 0; p < COUNT(outages); p++)
    {
        const struct pair *pair = &outages[p];
        snprintf(about, sizeof(about), "%s", pair->name);
        empty_disk();
        pair->fill();
        copy_disk(&base, &disk);
        start();
        writes = 0;
        expect("the first change", pair->first(), 0);
        int count = writes;
        for (int from = 1; from <= count; from++)
        {
            for (int more = 1; more <= 30; more++)
            {
                snprintf(about, sizeof(about), "%.40s: no write from %d on, up to %d of the next", pair->name, from, more);
                copy_disk(&disk, &base);
                start();
                writes = 0;
                outage = from;
                int first = pair->first();
                outage_ends = writes + more;
                int pending = ((apa_journal_t *)sector_at(APA_SECTOR_APAL, 1))->num != 0;
                volatile int second;
                ENDS(second, pair->second());
                check_cache();
                within += pending && second == LOADOUT_HDD_CHANGE_HELD;
                no_faults();
                start();
                check_stay(pair);
                // One that answered an error is made all the same later where the journal had it.
                check("the new name stays", pair->first != rename_keep || find("+KEPT") != 0 || (first != 0 && find("+KEEP") != 0));
                check("a partition removed stays so", first != 0 || pair->first != remove_victim || find("+VICT") == 0);
            }
        }
    }

    snprintf(about, sizeof(about), "writes that work again");
    check("commands were refused whole", within > 20);
}

// A piece to be removed from a partition whose header on the disk has none any more, or more than there can be.
static void test_remove_piece(void)
{
    static struct disk before;
    static const u32 counts[] = {0, APA_MAXSUB + 1};
    for (int i = 0; i < COUNT(counts); i++)
    {
        snprintf(about, sizeof(about), "a piece removed where the header has %u", counts[i]);
        empty_disk();
        disk_last();
        static iomanX_iop_file_t file;
        memset(&file, 0, sizeof(file));
        file.mode = FIO_O_RDWR;
        expect("the open", hddOpen(&file, "+VICT", FIO_O_RDWR, 0), 0);
        check_cache(); // which leaves no header in memory
        apa_header_t header = header_at(find("+VICT"));
        header.nsub = counts[i];
        put_header(find("+VICT"), &header);
        copy_disk(&before, &disk);
        expect("the remove", hddIoctl2(&file, HIOCDELSUB, NULL, 0, NULL, 0), -EIO);
        check("nothing written", same_disk(&disk, &before));
        hddClose(&file);
        check_cache();
    }

    snprintf(about, sizeof(about), "a piece removed");
    empty_disk();
    disk_last();
    static iomanX_iop_file_t file;
    memset(&file, 0, sizeof(file));
    file.mode = FIO_O_RDWR;
    expect("the open", hddOpen(&file, "+VICT", FIO_O_RDWR, 0), 0);
    expect("the remove", hddIoctl2(&file, HIOCDELSUB, NULL, 0, NULL, 0), 0);
    expect("the pieces left", hddIoctl2(&file, HIOCNSUB, NULL, 0, NULL, 0), 1);
    hddClose(&file);
    check_cache();
    check_whole(0);
}

// The same by chance: a few changes, the journal's index taking no write from one of the clearings on, for a while; the last one
// cut. No partition the last one isn't about is lost. With journal set, the same where it is the journal's own writes.
#define CLEAR_RUNS 6000
static void test_random_clears(int journal)
{
    static const char *const sizes[] = {"128M", "256M", "512M"};
    static struct disk base;
    chance_state = 20261224 + (unsigned)journal;
    int cut = 0;
    int pending = 0;
    for (int i = 0; i < CLEAR_RUNS; i++)
    {
        snprintf(about, sizeof(about), "%s of chance %d", journal ? "journals" : "clearings", i);
        if (i % 50 == 0)
        {
            no_faults();
            random_list();
            copy_disk(&base, &disk);
        }

        copy_disk(&disk, &base);
        start();
        int changes = 2 + (int)chance(4);
        for (int c = 0; c < changes; c++)
        {
            char name[8];
            snprintf(name, sizeof(name), "+R%u", chance(9));
            if (chance(2))
            {
                no_faults();
            }

            if (journal && chance(2))
            {
                logs = 0;
                bad_log = 1 + (int)chance(8);
                bad_logs = (int)chance(4);
                log_lands = (int)chance(2);
            }
            else if (!journal && chance(2) && c < changes - 1)
            {
                clears = 0;
                bad_clear = 1 + (int)chance(4);
                bad_clears = (int)chance(4);
            }

            u32 there[9];
            for (int j = 0; j < COUNT(there); j++)
            {
                char other[8];
                snprintf(other, sizeof(other), "+R%d", j);
                there[j] = strcmp(other, name) != 0 ? find(other) : 0;
            }

            int last = c == changes - 1;
            int left = ((apa_journal_t *)sector_at(APA_SECTOR_APAL, 1))->num > 0;
            pending += last && left;
            writes = 0;
            cut_at = last ? 1 + (int)chance(24) : 0;
            torn = last && chance(2);
            const char *size = sizes[chance(COUNT(sizes))];
            u32 what = chance(3);
            alarm(2);
            int ended = sigsetjmp(power, 1);
            if (ended == RAN)
            {
                what == 0 ? take_away(name) : find(name) == 0 ? make(name, size, "PFS", FIO_O_CREAT) : add(name, size);
            }

            alarm(0);
            check("the change ends", ended != ENDLESS);
            cut += ended == CUT;
            if (last)
            {
                torn = 0;
                start();
                check("the list is whole", look().problem == NULL);
                expect("the driver lists every entry", list(), look().entries);
                for (int j = 0; j < COUNT(there); j++)
                {
                    char other[8];
                    snprintf(other, sizeof(other), "+R%d", j);
                    // A refused change whose journal landed and can't be cleared is made with the next one, or at the next start.
                    check("another partition is there still", there[j] == 0 || find(other) == there[j] || (journal && left));
                }
            }
        }
    }

    no_faults();
    snprintf(about, sizeof(about), "clearings of chance");
    check("journals were left and changes cut", (journal || pending > CLEAR_RUNS / 20) && cut > CLEAR_RUNS / 5);
    if (getenv("APA_TEST_COUNTS") != NULL)
    {
        printf("clear: of %d runs %d cut, %d with a journal left before the last change\n", CLEAR_RUNS, cut, pending);
    }
}

int main(void)
{
    signal(SIGALRM, too_long);
    // ps2sdk's least, and more than a test's list, as Loadout Bay's (modules.c).
    static const int sizes[] = {3, 48};
    for (int i = 0; i < COUNT(sizes); i++)
    {
        cache_size = sizes[i];
        test_cut_remove();
        test_cut_install();
        test_wrong_table();
        test_bad_headers();
        test_exclusive();
        test_read_errors();
        test_no_writes();
        test_delete_shapes();
        test_cut_then_deletes();
        test_start_faults();
        test_index_unread();
        test_index_unread_damage();
        test_random_run();
        test_repair();
        test_repair_lost_entry();
        test_refusals();
        test_random_breaks();
        test_clear_fails();
        test_refused_mend();
        test_refused_piece();
        test_remove_piece();
        test_no_flush();
        test_start_no_flush();
        test_unsettled();
        test_unwritten_journal();
        test_outage();
        test_refused_place();
        test_parts_of_changes();
        test_clean();
        test_other_program();
        test_wrong_journal();
        test_notes_of_another_driver();
        test_unread_mbr();
        test_mbr_reads_late();
        test_lost_in_flush();
        test_reading_meanwhile();
        test_memory();
        test_other_place();
        test_not_apart();
        test_refused_mend_place();
        test_refused_header();
        test_refused_format();
        test_random_clears(0);
        test_random_clears(1);
    }

    if (failures > 0)
    {
        printf("%d failure(s)\n", failures);
        return 1;
    }

    printf("apa: all passed\n");
    return 0;
}
