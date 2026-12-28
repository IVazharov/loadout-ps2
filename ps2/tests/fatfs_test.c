// Tests of the calls Loadout's build of the stick's FAT driver adds (third_party/ps2sdk-bdmfs-fatfs/include/loadout-fatfs.h)
// built for the PC: `make -C ps2 test`. The layouts are the ones Loadout Bay reads (PLACE_SPACE, the stick's mark), and the
// count is the driver's own, run here over tables in memory.

#include "loadout-fatfs.h"

#include <errno.h>
#include <stdio.h>
#include <string.h>

static int failures;

static void check(const char *name, int condition)
{
    if (!condition)
    {
        printf("FAIL %s\n", name);
        failures++;
    }
}

static void expect_status(const char *name, int got, int expected)
{
    if (got != expected)
    {
        printf("FAIL %s: %d, expected %d\n", name, got, expected);
        failures++;
    }
}

static void test_layouts(void)
{
    const struct loadout_fatfs_volume volume = {0x01020304u, 0x05060708u, 0x8000u, 0xA1B2C3D4u, 0x0000BEEFu};
    unsigned char room[24];
    memset(room, 0xEE, sizeof(room));
    loadout_fatfs_room_put(room, &volume);
    static const unsigned char room_bytes[20] = {0x04, 0x03, 0x02, 0x01, 0x08, 0x07, 0x06, 0x05, 0x00, 0x80,
                                                 0x00, 0x00, 0xD4, 0xC3, 0xB2, 0xA1, 0xEF, 0xBE, 0x00, 0x00};
    check("ROOM's reply: clusters, free, cluster bytes, serial, the driver's changes, little-endian",
          LOADOUT_FATFS_ROOM_BYTES == 20 && memcmp(room, room_bytes, 20) == 0 && room[20] == 0xEE);
    struct loadout_fatfs_volume read;
    loadout_fatfs_room_get(room, &read);
    check("ROOM read back", memcmp(&read, &volume, sizeof(read)) == 0);

    unsigned char mark[LOADOUT_FATFS_MARK_BYTES + 1];
    memset(mark, 0xEE, sizeof(mark));
    loadout_fatfs_mark_put(mark, &volume);
    static const unsigned char mark_bytes[LOADOUT_FATFS_MARK_BYTES] = {0x04, 0x03, 0x02, 0x01, 0x00, 0x80,
                                                                       0x00, 0x00, 0xD4, 0xC3, 0xB2, 0xA1};
    check("MARK's reply: clusters, cluster bytes, serial, with no free count",
          LOADOUT_FATFS_MARK_BYTES == 12 && memcmp(mark, mark_bytes, 12) == 0 && mark[12] == 0xEE);
    loadout_fatfs_mark_get(mark, &read);
    check("MARK read back", read.clusters == volume.clusters && read.free == 0 && read.cluster_bytes == volume.cluster_bytes
                                && read.serial == volume.serial && read.changes == 0);

    const struct loadout_fatfs_step step = {2048, 7, 0x10203, 0x0000BEEFu};
    unsigned char arg[20];
    memset(arg, 0xEE, sizeof(arg));
    loadout_fatfs_step_put(arg, &step);
    static const unsigned char arg_bytes[16] = {0x00, 0x08, 0x00, 0x00, 0x07, 0x00, 0x00, 0x00,
                                                0x03, 0x02, 0x01, 0x00, 0xEF, 0xBE, 0x00, 0x00};
    check("ROOM's argument: sectors, done, free, the changes its first call answered",
          LOADOUT_FATFS_STEP_BYTES == 16 && memcmp(arg, arg_bytes, 16) == 0 && arg[16] == 0xEE);
    struct loadout_fatfs_step back;
    loadout_fatfs_step_get(arg, &back);
    check("the argument read back", back.sectors == 2048 && back.done == 7 && back.free == 0x10203 && back.since == 0xBEEF);
    check("the calls' numbers", LOADOUT_FATFS_ROOM == 0x4C01 && LOADOUT_FATFS_MARK == 0x4C02 && LOADOUT_FATFS_IOP_FREE == 0x4C03
                                    && LOADOUT_FATFS_IOP_FREE_BYTES == 4);
}

// FatFs keeps a whole count as f_getfree keeps it: one made in one call, and one made in steps only while nothing changed on
// a volume since its first step, as the driver's change count tells; else the free count it would keep may be wrong, and
// FatFs takes a count of 0 as a full stick.
static void test_keeps(void)
{
    const struct loadout_fatfs_step first = {8192, 0, 0, 0};
    const struct loadout_fatfs_step later = {8192, 16384, 300, 41};
    check("a count in one call", loadout_fatfs_keeps(&first, 41, 0));
    check("a count in one call, whatever the changes", loadout_fatfs_keeps(&first, 7, 0));
    check("the last step of a count with no change since its first", loadout_fatfs_keeps(&later, 41, 0));
    check("not the last step of a count with a change since its first", !loadout_fatfs_keeps(&later, 42, 0));
    check("not a count that goes on", !loadout_fatfs_keeps(&first, 41, 8192) && !loadout_fatfs_keeps(&later, 41, 24576));
    check("not a count that failed", !loadout_fatfs_keeps(&first, 41, -5) && !loadout_fatfs_keeps(&later, 41, -5));
}

// A table in memory: 6 sectors of 512 bytes, the reads asked for, the most sectors one of them asked, the sector whose read
// fails (-1 none), and the buffer's room in sectors, which no read may pass.
static unsigned char table_bytes[6 * 512];
static int reads;
static unsigned most_read;
static int failing_sector;
static unsigned buffer_sectors;

static int read_table(void *context, unsigned index, unsigned count, unsigned char *buffer)
{
    (void)context;
    reads++;
    most_read = count > most_read ? count : most_read;
    if (count == 0 || count > buffer_sectors)
        return -E2BIG;
    if (failing_sector >= 0 && (unsigned)failing_sector >= index && (unsigned)failing_sector < index + count)
        return -EIO;
    if (index + count > 6)
        return -ERANGE;
    memcpy(buffer, table_bytes + index * 512, count * 512);
    return 0;
}

static void put_fat32(unsigned entry, unsigned value)
{
    loadout_fatfs_put(table_bytes + entry * 4, value);
}

// Counts table in steps of step sectors (0: in one call), batch sectors a read, as Loadout Bay's PLACE_SPACE calls the
// driver: each call's answer is more than the last until 0.
static int count_batched(const struct loadout_fatfs_table *table, unsigned step, unsigned batch, unsigned *free, int *calls)
{
    static unsigned char buffer[16 * 512];
    unsigned done = 0;
    *free = 0;
    *calls = 0;
    buffer_sectors = batch;
    int status;
    unsigned last = 0;
    while ((status = loadout_fatfs_count(table, &done, free, step, read_table, NULL, buffer, batch)) > 0)
    {
        if ((unsigned)status <= last || (unsigned)status != done || ++*calls > 100)
            return -EPROTO;
        last = (unsigned)status;
    }

    ++*calls;
    return status;
}

static int count_all(const struct loadout_fatfs_table *table, unsigned step, unsigned *free, int *calls)
{
    return count_batched(table, step, 1, free, calls);
}

static void test_count(void)
{
    // FAT32: 300 entries over 3 sectors (128 a sector), entries 0 and 1 reserved; free ones here and there, the top 4 bits
    // of an entry not counted, and the bytes past the last entry not looked at.
    memset(table_bytes, 0xFF, sizeof(table_bytes));
    for (unsigned entry = 0; entry < 300; entry++)
        put_fat32(entry, 0x0FFFFFFFu);
    put_fat32(0, 0x0FFFFFF8u);
    put_fat32(5, 0);
    put_fat32(127, 0);
    put_fat32(128, 0xF0000000u); // free: only the low 28 bits count
    put_fat32(200, 0);
    put_fat32(299, 0);
    put_fat32(300, 0); // past the table
    const struct loadout_fatfs_table fat32 = {LOADOUT_FATFS_FAT32, 300, 512};
    check("FAT32's sectors", loadout_fatfs_sectors(&fat32) == 3);
    unsigned free = 0;
    int calls = 0;
    failing_sector = -1;
    reads = 0;
    expect_status("FAT32 in one call", count_all(&fat32, 0, &free, &calls), 0);
    check("FAT32's free clusters, in one call", free == 5 && calls == 1 && reads == 3);
    reads = 0;
    expect_status("FAT32 a sector a call", count_all(&fat32, 1, &free, &calls), 0);
    check("FAT32 a sector a call: the same count, each call moving on", free == 5 && calls == 3 && reads == 3);
    expect_status("FAT32 two sectors a call", count_all(&fat32, 2, &free, &calls), 0);
    check("FAT32 two sectors a call", free == 5 && calls == 2);

    // Several sectors a read (m9): one read for the whole table, and within a step, never past its end.
    reads = 0;
    most_read = 0;
    expect_status("FAT32 16 sectors a read", count_batched(&fat32, 0, 16, &free, &calls), 0);
    check("FAT32 16 sectors a read: one read of the 3", free == 5 && calls == 1 && reads == 1 && most_read == 3);
    reads = 0;
    most_read = 0;
    expect_status("FAT32 2 sectors a read", count_batched(&fat32, 0, 2, &free, &calls), 0);
    check("FAT32 2 sectors a read: 2 reads", free == 5 && calls == 1 && reads == 2 && most_read == 2);
    reads = 0;
    most_read = 0;
    expect_status("FAT32 a sector a step, 16 a read", count_batched(&fat32, 1, 16, &free, &calls), 0);
    check("a step's end holds the read: a sector each", free == 5 && calls == 3 && reads == 3 && most_read == 1);
    reads = 0;
    most_read = 0;
    expect_status("FAT32 two sectors a step, 16 a read", count_batched(&fat32, 2, 16, &free, &calls), 0);
    check("two sectors a step, 16 a read", free == 5 && calls == 2 && reads == 2 && most_read == 2);

    // A read that fails: its error, with what was counted before it kept.
    unsigned char buffer[16 * 512];
    unsigned done = 0;
    free = 0;
    failing_sector = 1;
    buffer_sectors = 1;
    expect_status("a sector that can't be read", loadout_fatfs_count(&fat32, &done, &free, 0, read_table, NULL, buffer, 1),
                  -EIO);
    check("the count before it kept", done == 1 && free == 2);
    failing_sector = -1;
    expect_status("then counted on", loadout_fatfs_count(&fat32, &done, &free, 0, read_table, NULL, buffer, 1), 0);
    check("to the same count", done == 3 && free == 5);
    done = 4;
    expect_status("a place past the end", loadout_fatfs_count(&fat32, &done, &free, 1, read_table, NULL, buffer, 1),
                  -EINVAL);
    done = 3;
    expect_status("a place at the end", loadout_fatfs_count(&fat32, &done, &free, 1, read_table, NULL, buffer, 1), 0);
    // Several sectors a read, one of them failing: the count before that read kept, none of it counted.
    done = 0;
    free = 0;
    failing_sector = 2;
    buffer_sectors = 2;
    expect_status("a read of two that fails", loadout_fatfs_count(&fat32, &done, &free, 0, read_table, NULL, buffer, 2), -EIO);
    check("the count before that read kept: two sectors, entries 5, 127, 128 and 200", done == 2 && free == 4);
    failing_sector = -1;
    expect_status("a batch of none", loadout_fatfs_count(&fat32, &done, &free, 0, read_table, NULL, buffer, 0), -EINVAL);

    // FAT16: 600 entries over 3 sectors (256 a sector).
    memset(table_bytes, 0xFF, sizeof(table_bytes));
    table_bytes[2 * 10] = 0;
    table_bytes[2 * 10 + 1] = 0;
    table_bytes[2 * 599] = 0;
    table_bytes[2 * 599 + 1] = 0;
    table_bytes[2 * 600] = 0; // past the table
    table_bytes[2 * 600 + 1] = 0;
    const struct loadout_fatfs_table fat16 = {LOADOUT_FATFS_FAT16, 600, 512};
    check("FAT16's sectors", loadout_fatfs_sectors(&fat16) == 3);
    expect_status("FAT16", count_all(&fat16, 1, &free, &calls), 0);
    check("FAT16's free clusters", free == 2 && calls == 3);

    // exFAT's bitmap: 5004 clusters over 2 sectors (4096 bits a sector), the lowest bit of a byte first; 0 is free, the
    // bits past the last not counted.
    memset(table_bytes, 0xFF, sizeof(table_bytes));
    table_bytes[0] = 0xFE;    // cluster 2 free
    table_bytes[511] = 0x7F;  // the last bit of the first sector
    table_bytes[512] = 0x00;  // 8 more
    table_bytes[625] = 0x0F;  // 5004 = 4096 + 908: byte 113 of the second sector holds bits 904 to 911, the 4 free past
    const struct loadout_fatfs_table exfat = {LOADOUT_FATFS_EXFAT, 5004, 512};
    check("exFAT's sectors", loadout_fatfs_sectors(&exfat) == 2);
    expect_status("exFAT", count_all(&exfat, 1, &free, &calls), 0);
    check("exFAT's free clusters", free == 1 + 1 + 8 && calls == 2);
}

// FatFs's window holds a sector of the table newer than the stick's when it was changed and not yet written: a read of
// several sectors takes it in its slot when it lies among them, and only then.
static void test_window(void)
{
    unsigned char sectors[4 * 512]; // 3 read, and one past them that nothing may touch
    unsigned char window[512];
    memset(window, 0xAB, sizeof(window));
    for (unsigned long long at = 98; at <= 104; at++)
    {
        memset(sectors, 0, sizeof(sectors));
        loadout_fatfs_window(sectors, 100, 3, at, window, 512);
        for (unsigned slot = 0; slot < 4; slot++)
        {
            int taken = sectors[slot * 512] == 0xAB && sectors[slot * 512 + 511] == 0xAB;
            int untouched = sectors[slot * 512] == 0 && sectors[slot * 512 + 511] == 0;
            char what[96];
            snprintf(what, sizeof(what), "the window at sector %llu, slot %u", at, slot);
            check(what, slot < 3 && at == 100 + slot ? taken : untouched);
        }
    }
    check("a batch of at most 16 sectors", LOADOUT_FATFS_BATCH == 16);
}

int main(void)
{
    test_layouts();
    test_keeps();
    test_count();
    test_window();
    if (failures)
    {
        printf("%d failure(s)\n", failures);
        return 1;
    }

    printf("fatfs: all passed\n");
    return 0;
}
