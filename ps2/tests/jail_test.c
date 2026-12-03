// Tests of jail.c built for the PC: `make -C ps2 test`.

#include "jail.h"

#include <errno.h>
#include <stdio.h>
#include <string.h>

static int failures;

// Where PSBBN Definitive's installer writes the mark ("APAJ-A2" and a NUL, 8 bytes at 0xE0) and
// where a PC partition table keeps its first entry.
#define MARK_OFFSET 0xE0
#define TABLE_OFFSET 0x1BE

static void put_u32(unsigned char *at, unsigned long value)
{
    at[0] = (unsigned char)value;
    at[1] = (unsigned char)(value >> 8);
    at[2] = (unsigned char)(value >> 16);
    at[3] = (unsigned char)(value >> 24);
}

static void put_entry(unsigned char *sector, int index, unsigned char type, unsigned long start, unsigned long size)
{
    unsigned char *entry = sector + TABLE_OFFSET + 16 * index;
    entry[4] = type;
    put_u32(entry + 8, start);
    put_u32(entry + 12, size);
    sector[510] = 0x55;
    sector[511] = 0xAA;
}

static void put_mark(unsigned char *sector)
{
    memcpy(sector + MARK_OFFSET, "APAJ-A2", 8);
}

static void expect(const char *name, const unsigned char *sector, int result, unsigned long long end)
{
    unsigned long long apa_end = 12345;
    int got = jail_parse(sector, &apa_end);
    if (got != result || apa_end != end)
    {
        printf("FAIL %s: got %d and end %llu, expected %d and %llu\n", name, got, apa_end, result, end);
        failures++;
    }
}

static void check_value(const char *name, unsigned long long got, unsigned long long expected)
{
    if (got != expected)
    {
        printf("FAIL %s: got %llu, expected %llu\n", name, got, expected);
        failures++;
    }
}

static void expect_append(unsigned long long end, unsigned long long length, unsigned long long expected)
{
    unsigned long long got = jail_append(end, length);
    if (got != expected)
    {
        printf("FAIL append %llu sectors after %llu: got %llu, expected %llu\n", length, end, got, expected);
        failures++;
    }
}

static void test_append(void)
{
    const unsigned long long mb128 = 0x40000, mb512 = 0x100000, gb1 = 0x200000;
    expect_append(0, mb128, mb128);
    expect_append(mb128, mb128, 2 * mb128);
    // A 512 MB part after a list that ends at 3 GB + 8 MB (an 8 MB partition last) starts at 3.5 GB.
    expect_append(6291456 + 16384, mb512, 7340032 + mb512);
    expect_append(mb128 + 1, mb128, 3 * mb128);
    expect_append(3 * mb128, gb1, 2 * gb1);
    expect_append(gb1, gb1, 2 * gb1);
    // Past what 32 bits hold: a 2 TB disk's sectors.
    expect_append(0xFFFFFFFFull, gb1, 0x100000000ull + gb1);
}

static void expect_fence_on(const char *name, unsigned long long jail_end, unsigned found, unsigned long long disk_end,
                            unsigned long long expected)
{
    unsigned long long got = jail_fence(jail_end, found, disk_end);
    if (got != expected)
    {
        printf("FAIL fence %s: got %llu, expected %llu\n", name, got, expected);
        failures++;
    }
}

// On a disk of 1 TB (1,953,525,168 sectors), past every limit.
static void expect_fence(const char *name, unsigned long long jail_end, unsigned found, unsigned long long expected)
{
    expect_fence_on(name, jail_end, found, 1953525168ull, expected);
}

// Where new partitions must end (hdd-osd-128gib-report, "Recommended fix"): the APA-Jail area's end, or none; and
// 128 GiB when Sony's 28-bit software reads the disk: original PSBBN's start, an HDD-OSD copy not known to be 48-bit
// (unless HOSDMenu gives it its 48-bit driver on an APA-Jail disk without PSBBN), or a __system that can't be read.
static void test_fence(void)
{
    const unsigned long long sony = 268435456ull;
    const unsigned long long big_jail = 2048 + 500000ull * 2048; // HOSDMenu's installer: up to half the disk
    const unsigned long long small_jail = 2048 + 20000ull * 2048;
    const unsigned long long psbbn_jail = 2048 + 131072ull * 2048; // PSBBN's installer: 131072 MiB

    check_value("sony's line", JAIL_SONY_END, sony);
    expect_fence("a plain disk", 0, 0, 0);
    expect_fence("free hdboot alone", 0, 0, 0);
    expect_fence("hosdmenu alone", 0, JAIL_HOSDMENU, 0);
    expect_fence("hdd-osd", 0, JAIL_HDD_OSD, sony);
    expect_fence("hdd-osd with hosdmenu, no jail", 0, JAIL_HDD_OSD | JAIL_HOSDMENU, sony);
    expect_fence("psbbn", 0, JAIL_PSBBN, sony);
    expect_fence("__system unread", 0, JAIL_SYSTEM_UNREAD, sony);
    expect_fence("a jail", big_jail, 0, big_jail);
    expect_fence("a jail with hdd-osd and hosdmenu", big_jail, JAIL_HDD_OSD | JAIL_HOSDMENU, big_jail);
    expect_fence("a jail with hdd-osd, no hosdmenu", big_jail, JAIL_HDD_OSD, sony);
    expect_fence("a jail with psbbn", big_jail, JAIL_PSBBN | JAIL_HDD_OSD | JAIL_HOSDMENU, sony);
    expect_fence("psbbn's full install", psbbn_jail, JAIL_PSBBN | JAIL_HDD_OSD | JAIL_HOSDMENU, sony);
    expect_fence("a small jail with psbbn", small_jail, JAIL_PSBBN, small_jail);
    expect_fence("a jail, __system unread", big_jail, JAIL_SYSTEM_UNREAD | JAIL_HOSDMENU, sony);
    expect_fence("a small jail, __system unread", small_jail, JAIL_SYSTEM_UNREAD, small_jail);
}

// Nothing ends past a disk's end, so a limit at or past it is none: Sony's 40 GB disk with the HDD Browser, as any disk
// of 128 GiB or less, is whole for Sony's driver, and its free space counts all of it (no cause: HARD DISK FREE on the
// screen, no 128 GB words in Loadout). A size that can't be read keeps the limit.
static void test_fence_small_disk(void)
{
    const unsigned long long sony = 268435456ull;
    const unsigned long long gb40 = 78165360ull, gb80 = 156301488ull, gb120 = 234441648ull, gb160 = 312581808ull;
    const unsigned long long small_jail = 2048 + 20000ull * 2048;

    expect_fence_on("hdd-osd on sony's 40 gb disk", 0, JAIL_HDD_OSD, gb40, 0);
    expect_fence_on("psbbn on an 80 gb disk", 0, JAIL_PSBBN, gb80, 0);
    expect_fence_on("__system unread on a 120 gb disk", 0, JAIL_SYSTEM_UNREAD, gb120, 0);
    expect_fence_on("hdd-osd on a disk of 128 gib", 0, JAIL_HDD_OSD, sony, 0);
    expect_fence_on("hdd-osd on a disk a sector past 128 gib", 0, JAIL_HDD_OSD, sony + 1, sony);
    expect_fence_on("hdd-osd on a 160 gb disk", 0, JAIL_HDD_OSD, gb160, sony);
    expect_fence_on("hdd-osd, the disk's size unread", 0, JAIL_HDD_OSD, 0, sony);
    expect_fence_on("a small jail with psbbn on a 40 gb disk", small_jail, JAIL_PSBBN, gb40, small_jail);
    expect_fence_on("a jail to the disk's end", small_jail, 0, small_jail, 0);
    expect_fence_on("a plain 40 gb disk", 0, 0, gb40, 0);
    check_value("sony's 40 gb disk: no cause",
                (unsigned long long)jail_fence_cause(jail_fence(0, JAIL_HDD_OSD, gb40), 0), JAIL_CAUSE_NONE);
    check_value("a 160 gb disk: sony's cause",
                (unsigned long long)jail_fence_cause(jail_fence(0, JAIL_HDD_OSD, gb160), 0), JAIL_CAUSE_SONY);
}

// What a limit keeps new partitions within, in the words Loadout uses too: the first 128 GiB of a disk Sony's software
// reads, or an APA-Jail disk's area (PSBBN Definitive's is what PSBBN reads, even where the 128 GiB is its end).
static void test_cause(void)
{
    check_value("no limit", (unsigned long long)jail_fence_cause(0, 0), JAIL_CAUSE_NONE);
    check_value("no limit, jail", (unsigned long long)jail_fence_cause(0, 1), JAIL_CAUSE_NONE);
    check_value("sony's line", (unsigned long long)jail_fence_cause(268435456ull, 0), JAIL_CAUSE_SONY);
    check_value("a jail's area", (unsigned long long)jail_fence_cause(41945088ull, 1), JAIL_CAUSE_AREA);
    check_value("a jail at sony's line", (unsigned long long)jail_fence_cause(268435456ull, 1), JAIL_CAUSE_AREA);
}

// The SHA-256 of HDD-OSD's file that HOSDMenu's README names for the cracked 48-bit copy from the Sony Utility Disc
// Compilation 4 (pcm720/OSDMenu at f0b6989, README.md line 32) is let through; the original 1.10's (line 31) is not.
static void test_hdd_osd_copies(void)
{
    static const unsigned char sudc4[32] = {0x65, 0x36, 0x0a, 0x6c, 0x21, 0x0b, 0x36, 0xde, 0xf9, 0x24, 0x77,
                                            0x0f, 0x23, 0xd5, 0x56, 0x53, 0x82, 0xb5, 0xfa, 0x45, 0x19, 0xef,
                                            0x0b, 0xb8, 0xdd, 0xf5, 0xc5, 0x56, 0x53, 0x1e, 0xec, 0x14};
    static const unsigned char original[32] = {0xac, 0xc9, 0x05, 0x23, 0x3f, 0x79, 0x67, 0x8b, 0x9d, 0x7c, 0x1d,
                                               0xe9, 0x9b, 0x0a, 0xee, 0x24, 0x09, 0x13, 0x61, 0x97, 0xd1, 0x3e,
                                               0x7d, 0x78, 0xbf, 0x89, 0x78, 0xcd, 0x85, 0xb7, 0x36, 0xae};
    unsigned char other[32];
    check_value("sudc4's 48-bit copy", (unsigned long long)jail_hdd_osd_48bit(sudc4), 1);
    check_value("the original 1.10", (unsigned long long)jail_hdd_osd_48bit(original), 0);
    memcpy(other, sudc4, sizeof(other));
    other[31] ^= 1;
    check_value("one bit off", (unsigned long long)jail_hdd_osd_48bit(other), 0);
}

static void expect_room(const char *name, const struct jail_room *room, unsigned long long end,
                        unsigned long long free, int past)
{
    if (room->end != end || room->room != free || room->past != past)
    {
        printf("FAIL room %s: end %llu room %llu past %d, expected %llu, %llu and %d\n", name, room->end, room->room,
               room->past, end, free, past);
        failures++;
    }
}

// The room a fence leaves, from the partition list in disk order (hdd0:'s listing): what lies between the list's end
// and it, as only that counts for a new partition; and whether a partition, empty or not, ends past it already.
static void test_room(void)
{
    const unsigned long long limit = 268435456ull, mb128 = 0x40000, gb32 = 0x4000000;
    struct jail_room room;

    // An empty partition in the list is no room: a game that would fit only there is refused all the same.
    jail_room_start(&room);
    for (int i = 0; i < 4; i++)
        jail_room_add(&room, limit, mb128); // __mbr, two more, and an empty one
    jail_room_end(&room, limit);
    expect_room("a short list", &room, 4 * mb128, limit - 4 * mb128, 0);

    // A list that reaches the line exactly leaves no room after it and goes past nothing.
    jail_room_start(&room);
    for (int i = 0; i < 4; i++)
        jail_room_add(&room, limit, gb32);
    jail_room_end(&room, limit);
    expect_room("to the line", &room, limit, 0, 0);

    // Partitions past the line, as Loadout 0.11 or another tool could leave them.
    jail_room_start(&room);
    for (int i = 0; i < 7; i++)
        jail_room_add(&room, limit, gb32);
    jail_room_end(&room, limit);
    expect_room("past the line", &room, limit + 3 * gb32, 0, 1);

    // An empty partition across the line: Sony's software walks it too.
    jail_room_start(&room);
    jail_room_add(&room, limit, limit - mb128);
    jail_room_add(&room, limit, 2 * mb128);
    jail_room_end(&room, limit);
    expect_room("across the line", &room, limit + mb128, 0, 1);

    // No fence: nothing is past it, and no room is counted.
    jail_room_start(&room);
    jail_room_add(&room, 0, gb32);
    jail_room_add(&room, 0, mb128);
    jail_room_end(&room, 0);
    expect_room("no fence", &room, gb32 + mb128, 0, 0);
}

int main(void)
{
    unsigned char sector[JAIL_SECTOR_BYTES];

    test_append();
    test_fence();
    test_fence_small_disk();
    test_cause();
    test_hdd_osd_copies();
    test_room();

    memset(sector, 0, sizeof(sector));
    expect("a zeroed sector", sector, 0, 0);

    memset(sector, 0, sizeof(sector));
    put_mark(sector);
    put_entry(sector, 0, 0x17, 1, 268435455);
    expect("the mark and an APA area", sector, 1, 268435456);

    memset(sector, 0, sizeof(sector));
    put_mark(sector);
    put_entry(sector, 0, 0x07, 1, 268435455);
    expect("the mark with an exFAT first entry", sector, -EINVAL, 0);

    memset(sector, 0, sizeof(sector));
    put_entry(sector, 0, 0x0C, 2048, 61440000);
    expect("a PC partition table without the mark", sector, 0, 0);

    // As PSBBN Definitive's installer lays it out (sfdisk ",<APA>MiB,17 / ,32MiB,17 / ,,07"): the APA
    // area from sector 2048, RECOVERY right after it, then OPL's exFAT partition.
    memset(sector, 0, sizeof(sector));
    put_mark(sector);
    put_entry(sector, 0, 0x17, 2048, 20000ul * 2048);
    put_entry(sector, 1, 0x17, 2048 + 20000ul * 2048, 32ul * 2048);
    put_entry(sector, 2, 0x07, 2048 + 20032ul * 2048, 900000000ul);
    expect("PSBBN's three entries", sector, 1, 2048 + 20000ull * 2048);

    memset(sector, 0, sizeof(sector));
    put_mark(sector);
    put_entry(sector, 0, 0x17, 2048, 0);
    expect("the mark with an empty first entry", sector, -EINVAL, 0);

    memset(sector, 0, sizeof(sector));
    put_mark(sector);
    expect("the mark without a table", sector, -EINVAL, 0);

    // The end of the largest entry a table can hold doesn't wrap.
    memset(sector, 0, sizeof(sector));
    put_mark(sector);
    put_entry(sector, 0, 0x17, 0xFFFFFFFFul, 0xFFFFFFFFul);
    expect("the largest entry", sector, 1, 0x1FFFFFFFEull);

    // An APA header as ps2sdk's driver writes it, with no mark: not APA-Jail.
    memset(sector, 0, sizeof(sector));
    memcpy(sector + 4, "APA", 4);
    memcpy(sector + 0x100, "Sony Computer Entertainment Inc.", 32);
    expect("a plain APA header", sector, 0, 0);

    memset(sector, 0, sizeof(sector));
    memcpy(sector + MARK_OFFSET + 1, "APAJ-A2", 8);
    put_entry(sector, 0, 0x17, 1, 268435455);
    expect("the mark one byte off", sector, 0, 0);

    if (failures)
    {
        printf("jail: %d failure(s)\n", failures);
        return 1;
    }
    printf("jail: all passed\n");
    return 0;
}
