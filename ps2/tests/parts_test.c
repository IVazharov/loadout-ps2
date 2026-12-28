// Tests of parts.c's pure part built for the PC: `make -C ps2 test`. The disks are lists in memory, read as the hard disk's
// driver gives hdd0:'s listing; none is anyone's own.

#include "parts.h"
#include "jail.h"

#include <errno.h>
#include <stdio.h>
#include <string.h>

// The driver's sizes: 128 MiB, 1 GiB and 8 MiB (which only other tools make), in sectors.
#define UNIT 0x40000ull
#define GIB (8 * UNIT)
#define SMALL 0x4000u
// A disk of 298 GiB (a "320 GB" one), whose driver makes partitions of up to 8 GiB, and Sony's 40 GB one, up to 1 GiB.
#define DISK_298 625142448ull
#define MAX_298 (8 * GIB)
#define DISK_40 80418240ull
#define MAX_40 GIB
#define TYPE_MBR 0x0001u
#define TYPE_LINUX 0x0083u
#define FILES PARTS_TYPE_FILES
#define GAME PARTS_TYPE_GAME
#define GAP PARTS_TYPE_EMPTY

static int failures;
static int progress; // upgrade_progress's stamps

void upgrade_progress(void)
{
    progress++;
}

static void check(const char *name, int condition)
{
    if (!condition)
    {
        printf("FAIL %s\n", name);
        failures++;
    }
}

static void expect_value(const char *name, unsigned long long got, unsigned long long expected)
{
    if (got != expected)
    {
        printf("FAIL %s: %llu, expected %llu\n", name, got, expected);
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

// --- The disk in memory ---

#define DISK_MAX 1400

static struct
{
    struct parts_entry entries[DISK_MAX];
    int count;
    u64 end;
    int next;
    int fails_at; // the entry whose read fails with -EIO, -1 for none
    int reads;
} disk;

static struct parts_list list;

// The driver's read: the length of the entry's name, whatever its size; past the end 0 with nothing written.
static int disk_read(void *context, struct parts_entry *entry)
{
    (void)context;
    disk.reads++;
    if (disk.next == disk.fails_at)
        return -EIO;
    if (disk.next >= disk.count)
        return 0;
    *entry = disk.entries[disk.next++];
    return (int)strlen(entry->name);
}

static struct parts_list *disk_list(void)
{
    disk.next = 0;
    disk.reads = 0;
    memset(&list, 0, sizeof(list));
    list.dread = disk_read;
    list.dir = -1;
    return &list;
}

static void disk_clear(void)
{
    memset(&disk, 0, sizeof(disk));
    disk.fails_at = -1;
}

// Adds an entry at the list's end; where one starts on a multiple of its size, as the driver places them.
static struct parts_entry *put(const char *name, u32 type, u64 sectors)
{
    struct parts_entry *entry = &disk.entries[disk.count++];
    if (sectors % UNIT == 0 && disk.end % sectors != 0)
    {
        printf("FAIL the test's own disk: \"%s\" of %llu sectors at %llu\n", name, (unsigned long long)sectors,
               (unsigned long long)disk.end);
        failures++;
    }
    snprintf(entry->name, sizeof(entry->name), "%s", name);
    entry->type = type;
    entry->sectors = (u32)sectors;
    entry->pieces = 1;
    entry->whole = sectors;
    disk.end += sectors;
    return entry;
}

static void put_gap(u64 sectors)
{
    put("__empty", GAP, sectors);
}

// A sub-partition of main, which its header counts.
static void put_sub(struct parts_entry *main, u64 sectors)
{
    struct parts_entry *sub = put(main->name, main->type, sectors);
    sub->sub = 1;
    sub->pieces = 0;
    sub->whole = 0;
    main->pieces++;
    main->whole += sectors;
}

static struct parts_map map_of(unsigned long long limit)
{
    struct parts_map map;
    expect_status("the map's list", parts_map_list(disk_list(), limit, &map), 0);
    return map;
}

static void expect_fit(const char *name, const struct parts_map *map, unsigned long long sectors, unsigned long long limit,
                       unsigned long long max_piece, unsigned long long size, int status, unsigned long long start)
{
    unsigned long long got = 12345;
    char what[160];
    snprintf(what, sizeof(what), "%s, %llu MiB", name, size / 2048);
    expect_status(what, parts_fit(map, sectors, limit, max_piece, size, &got), status);
    if (status == 0)
        expect_value(what, got, start);
}

// The shape a used 298 GiB disk has: the PS2's own partitions, OPL's, two others, 57 games with 92 more pieces, the list
// ending at 176 GiB; before the games a gap of 128 MiB, and two of 512 MiB side by side where a partition of 1 GiB was.
static void used_disk(void)
{
    disk_clear();
    put("__mbr", TYPE_MBR, UNIT);
    put("__net", FILES, UNIT);
    put("__system", FILES, 2 * UNIT);
    put("__sysconf", FILES, 4 * UNIT);
    put("__common", FILES, GIB);
    put("+OPL", FILES, UNIT);
    put_gap(UNIT);
    put("+MEDIA", FILES, 2 * UNIT);
    put("+APPS", FILES, 4 * UNIT);
    put_gap(4 * UNIT);
    put_gap(4 * UNIT);

    // 149 pieces, the big ones first, so that each starts on a multiple of its size.
    static const struct
    {
        int count;
        u64 sectors;
    } sizes[] = {{15, 4 * GIB}, {20, 2 * GIB}, {30, GIB}, {84, 4 * UNIT}};
    int size = 0, left = sizes[0].count;
    for (int game = 0; game < 57; game++)
    {
        struct parts_entry *main = NULL;
        for (int piece = 0; piece <= (game < 35 ? 2 : 1); piece++)
        {
            char name[PARTS_NAME_BYTES];
            snprintf(name, sizeof(name), "PP.SLUS-%05d.HDL.GAME_%d", 20000 + game, game);
            if (piece == 0)
                main = put(name, GAME, sizes[size].sectors);
            else
                put_sub(main, sizes[size].sectors);
            if (--left == 0 && size < 3)
                left = sizes[++size].count;
        }
    }
}

// A hole in the list, as a repair leaves one: the entry after it tells where it starts.
static void test_hole(void)
{
    disk_clear();
    put("__mbr", TYPE_MBR, UNIT);
    put("PP.A", GAME, UNIT);
    put_gap(2 * UNIT);
    disk.end += 4 * UNIT;
    put("PP.B", GAME, 8 * UNIT)->start = 8 * UNIT;
    struct parts_list *read = disk_list();
    struct parts_entry entry;
    for (int i = 0; i < 3; i++)
    {
        expect_status("before the hole", parts_next(read, &entry), 1);
        expect_value("no hole there", entry.hole, 0);
    }

    expect_status("after the hole", parts_next(read, &entry), 1);
    expect_value("the hole", entry.hole, 4 * UNIT);
    expect_value("where the list ends", read->sectors, 16 * UNIT);

    struct parts_map map = map_of(0);
    expect_value("the map's end", map.end, 16 * UNIT);
    expect_value("the hole isn't free", map.unused, 2 * UNIT);
    expect_value("what is free", parts_free(&map, DISK_40, 0), 2 * UNIT + DISK_40 - 16 * UNIT);
    expect_fit("beside a hole", &map, DISK_40, 0, MAX_40, 2 * UNIT, 0, 2 * UNIT);
    expect_fit("not into the hole", &map, DISK_40, 0, MAX_40, 4 * UNIT, 0, 16 * UNIT);
    expect_fit("past the limit by the hole", &map, DISK_40, 18 * UNIT, MAX_40, 4 * UNIT, -EFBIG, 0);

    // A gap after a hole is where it says.
    disk_clear();
    put("__mbr", TYPE_MBR, UNIT);
    disk.end += UNIT;
    put("__empty", GAP, 2 * UNIT)->start = 2 * UNIT;
    map = map_of(0);
    expect_fit("a gap after a hole", &map, DISK_40, 0, MAX_40, 2 * UNIT, 0, 2 * UNIT);
}

// --- The list ---

static void test_next(void)
{
    struct parts_entry entry;
    disk_clear();
    put("__mbr", TYPE_MBR, UNIT);
    put("", FILES, UNIT);
    put("+OPL", FILES, 2 * UNIT);
    struct parts_list *read = disk_list();
    progress = 0;
    expect_status("the first partition", parts_next(read, &entry), 1);
    check("the first partition: __mbr", strcmp(entry.name, "__mbr") == 0 && entry.sectors == UNIT && !entry.sub);
    expect_status("a partition without a name is not the end", parts_next(read, &entry), 1);
    check("a partition without a name: its size", entry.name[0] == '\0' && entry.sectors == UNIT && entry.type == FILES);
    expect_status("the one after it", parts_next(read, &entry), 1);
    check("the one after it: +OPL", strcmp(entry.name, "+OPL") == 0 && entry.sectors == 2 * UNIT);
    check("each entry is progress", progress == 3);
    expect_status("the end", parts_next(read, &entry), 0);
    expect_status("still the end", parts_next(read, &entry), 0);

    disk.fails_at = 2;
    read = disk_list();
    parts_next(read, &entry);
    parts_next(read, &entry);
    expect_status("a read that fails part-way", parts_next(read, &entry), -EIO);
    disk.fails_at = 0;
    expect_status("a read that fails at once", parts_next(disk_list(), &entry), -EIO);

    disk_clear();
    struct parts_entry *game = put("PP.SLUS-20062.HDL.GTA", GAME, UNIT);
    put_sub(game, UNIT);
    put("PP.APPS", FILES, UNIT);
    check("a game's main partition", parts_is_game(&disk.entries[0]));
    check("not its sub-partition", !parts_is_game(&disk.entries[1]));
    check("not a partition of files named as games are", !parts_is_game(&disk.entries[2]));
}

// A list whose next pointers go round: every read gives a partition.
static int round_read(void *context, struct parts_entry *entry)
{
    (void)context;
    disk.reads++;
    strcpy(entry->name, "+ROUND");
    entry->type = FILES;
    entry->sectors = UNIT;
    return 6;
}

// What a read of the driver's listing gives, as parts.c takes it on the console.
static void test_entry_from(void)
{
    struct parts_entry entry;
    static const u32 more[PARTS_MORE] = {2, 0x80000000u, 1, 77, 88, 0x140000};
    memset(&entry, 0, sizeof(entry));
    parts_entry_from(&entry, "PP.SLUS-20043.HDL.A_LONG_NAME_XX_CUT", GAME, UNIT, 0, more);
    check("the name's 32 bytes", strcmp(entry.name, "PP.SLUS-20043.HDL.A_LONG_NAME_XX") == 0);
    expect_value("the type", entry.type, GAME);
    expect_value("the sectors", entry.sectors, UNIT);
    expect_value("where it starts", entry.start, 0x140000);
    expect_value("a main one", entry.sub, 0);
    expect_value("the pieces", entry.pieces, 3);
    expect_value("all its sectors", entry.whole, 0x180000000ull);
    memset(&entry, 0, sizeof(entry));
    parts_entry_from(&entry, "+F", FILES, UNIT, 1, more);
    expect_value("a sub-partition", entry.sub, 1);
    expect_value("where that starts", entry.start, 0x140000);
    check("it has no pieces", entry.pieces == 0 && entry.whole == 0);
}

// The room a limit leaves counts a hole as a part of the way to the list's end.
static void test_jail_room(void)
{
    struct jail_room room;
    disk_clear();
    put("__mbr", TYPE_MBR, UNIT);
    put("PP.A", GAME, UNIT);
    disk.end += 6 * UNIT;
    put("PP.B", GAME, 8 * UNIT)->start = 8 * UNIT;
    expect_status("a list with a hole", parts_jail_room(disk_list(), 20 * UNIT, &room), 0);
    expect_value("its end", room.end, 16 * UNIT);
    expect_value("the room after it", room.room, 4 * UNIT);
    expect_value("nothing past the limit", room.past, 0);
    expect_status("a limit before its end", parts_jail_room(disk_list(), 12 * UNIT, &room), 0);
    expect_value("past the limit by the hole", room.past, 1);
    expect_value("no room", room.room, 0);
    disk.fails_at = 1;
    expect_status("a list that doesn't read", parts_jail_room(disk_list(), 0, &room), -EIO);
}

static void test_round(void)
{
    struct parts_entry entry;
    disk_clear();
    struct parts_list *read = disk_list();
    read->dread = round_read;
    int status;
    while ((status = parts_next(read, &entry)) > 0 && disk.reads < 100000)
    {
    }
    expect_status("a list that goes round", status, -EIO);
    expect_value("a list that goes round: no more than 2 TiB", (unsigned long long)disk.reads, (1ull << 32) / UNIT);
}

// --- What fits ---

static void test_used_disk(void)
{
    used_disk();
    expect_value("the used disk ends at 176 GiB", disk.end, 176 * GIB);
    struct parts_map map = map_of(0);
    expect_value("its map ends there", map.end, 176 * GIB);
    expect_value("its gaps", map.unused, 9 * UNIT);
    expect_value("the first gap of 128 MiB", map.empty_at[18], 17 * UNIT);
    expect_value("the first gap of 512 MiB", map.empty_at[20], 24 * UNIT);
    expect_value("no gap of 256 MiB", map.empty_at[19], 0);
    expect_value("no gap of 1 GiB, for the driver", map.empty_at[21], 0);

    const char *name = "298 GiB";
    expect_fit(name, &map, DISK_298, 0, MAX_298, UNIT, 0, 17 * UNIT);
    expect_fit(name, &map, DISK_298, 0, MAX_298, 2 * UNIT, 0, 24 * UNIT);
    expect_fit(name, &map, DISK_298, 0, MAX_298, 4 * UNIT, 0, 24 * UNIT);
    expect_fit(name, &map, DISK_298, 0, MAX_298, GIB, 0, 176 * GIB);
    expect_fit(name, &map, DISK_298, 0, MAX_298, 2 * GIB, 0, 176 * GIB);
    expect_fit(name, &map, DISK_298, 0, MAX_298, 8 * GIB, 0, 176 * GIB);
    expect_fit(name, &map, DISK_298, 0, MAX_298, 16 * GIB, -EINVAL, 0);
    expect_value("298 GiB: free is the gaps and the tail", parts_free(&map, DISK_298, 0), 9 * UNIT + DISK_298 - 176 * GIB);
    expect_value("298 GiB: FREE_SPACE's is the same", parts_room(&map, DISK_298, 0), 9 * UNIT + DISK_298 - 176 * GIB);

    // Its Sony HDD Browser would end it at 128 GiB, before the list's end: nothing goes after it, the gaps still do.
    const unsigned long long sony = 128 * GIB;
    map = map_of(sony);
    expect_fit("with a limit before its end", &map, DISK_298, sony, MAX_298, 4 * UNIT, 0, 24 * UNIT);
    expect_fit("with a limit before its end", &map, DISK_298, sony, MAX_298, GIB, -EFBIG, 0);
    expect_value("a limit before its end: PART_LIST's free is the gaps", parts_free(&map, DISK_298, sony), 9 * UNIT);
    expect_value("a limit before its end: FREE_SPACE's is none", parts_room(&map, DISK_298, sony), 0);
}

static void test_sizes(void)
{
    // Sony's 40 GB disk: pieces of up to 1 GiB, and an end that a piece on a multiple of its size can't reach.
    disk_clear();
    put("__mbr", TYPE_MBR, UNIT);
    put("__net", FILES, UNIT);
    put("+OPL", FILES, 2 * UNIT);
    struct parts_map map = map_of(0);
    expect_fit("40 GB", &map, DISK_40, 0, MAX_40, UNIT, 0, 4 * UNIT);
    expect_fit("40 GB", &map, DISK_40, 0, MAX_40, 4 * UNIT, 0, 4 * UNIT);
    expect_fit("40 GB, on a multiple of its size", &map, DISK_40, 0, MAX_40, GIB, 0, GIB);
    expect_fit("40 GB, over one piece", &map, DISK_40, 0, MAX_40, 2 * GIB, -EINVAL, 0);
    expect_fit("not a size the driver makes", &map, DISK_40, 0, MAX_40, 3 * UNIT, -EINVAL, 0);
    expect_fit("under the smallest", &map, DISK_40, 0, MAX_40, UNIT / 2, -EINVAL, 0);
    expect_fit("no size", &map, DISK_40, 0, MAX_40, 0, -EINVAL, 0);

    // The disk's last sector: a piece that ends on it fits, one sector less and it doesn't.
    expect_fit("up to the last sector", &map, 2 * GIB, 0, MAX_40, GIB, 0, GIB);
    expect_fit("past the last sector", &map, 2 * GIB - 1, 0, MAX_40, GIB, -ENOSPC, 0);
    expect_fit("a smaller one still", &map, 2 * GIB - 1, 0, MAX_40, 4 * UNIT, 0, 4 * UNIT);
    // Past what the driver's 32 bits hold, it must not come round to the disk's start.
    struct parts_map full;
    parts_map_start(&full);
    parts_map_add(&full, 0, 2047 * GIB, 0);
    expect_fit("a 2 TiB disk's end", &full, 0xFFFFFFFFull, 0, 32 * GIB, 4 * UNIT, 0, 2047 * GIB);
    expect_fit("past a 2 TiB disk's end", &full, 0xFFFFFFFFull, 0, 32 * GIB, GIB, -ENOSPC, 0);
}

static void test_gaps(void)
{
    // A gap of 1 GiB takes a smaller piece at its start.
    disk_clear();
    put("__mbr", TYPE_MBR, GIB);
    put_gap(GIB);
    put("+OPL", FILES, UNIT);
    struct parts_map map = map_of(0);
    expect_fit("in a gap of 1 GiB", &map, DISK_40, 0, MAX_40, 2 * UNIT, 0, GIB);

    // The smallest gap that holds it, over a bigger one before it.
    disk_clear();
    put("__mbr", TYPE_MBR, GIB);
    put_gap(GIB);
    put_gap(4 * UNIT);
    put_gap(2 * UNIT);
    put_gap(2 * UNIT);
    put("+OPL", FILES, UNIT);
    map = map_of(0);
    expect_fit("the smallest gap that holds it", &map, DISK_40, 0, MAX_40, UNIT, 0, 20 * UNIT);
    expect_fit("the smallest gap that holds it", &map, DISK_40, 0, MAX_40, 2 * UNIT, 0, 20 * UNIT);
    expect_fit("the smallest gap that holds it", &map, DISK_40, 0, MAX_40, 4 * UNIT, 0, 16 * UNIT);
    expect_fit("the smallest gap that holds it", &map, DISK_40, 0, MAX_40, GIB, 0, GIB);

    // A gap whose length isn't a power of two, as no driver leaves one, is unused but none the driver takes.
    parts_map_start(&map);
    parts_map_add(&map, 0, GIB, 0);
    parts_map_add(&map, 0, 3 * UNIT, 1);
    expect_value("an odd gap is unused", map.unused, 3 * UNIT);
    expect_fit("an odd gap isn't taken", &map, 2 * GIB, 0, MAX_40, 2 * UNIT, 0, GIB + 4 * UNIT);

    // A partition of another tool's, 8 MiB: the list ends off 128 MiB, and the driver adds nothing after it.
    disk_clear();
    put("__mbr", TYPE_MBR, UNIT);
    put_gap(UNIT);
    put("+TINY", FILES, SMALL);
    map = map_of(0);
    expect_value("an end off 128 MiB", map.end, 2 * UNIT + SMALL);
    expect_fit("an end off 128 MiB: the gap", &map, DISK_40, 0, MAX_40, UNIT, 0, UNIT);
    expect_fit("an end off 128 MiB: nothing after it", &map, DISK_40, 0, MAX_40, 2 * UNIT, -ENOSPC, 0);
    expect_value("an end off 128 MiB: only the gaps are free", parts_free(&map, DISK_40, 0), UNIT);
    expect_value("an end off 128 MiB: FREE_SPACE's too", parts_room(&map, DISK_40, 0), UNIT);
    map = map_of(GIB);
    expect_value("an end off 128 MiB, with a limit: no room after it", parts_room(&map, DISK_40, GIB), 0);
}

static void test_limit(void)
{
    const unsigned long long limit = 4 * GIB;
    // The first gap of its size lies past the limit, where the driver would put it though the bigger one before it is free.
    disk_clear();
    put("__mbr", TYPE_MBR, GIB);
    put_gap(GIB);
    put("+BIG", FILES, 2 * GIB);
    put("+PAST", FILES, 4 * UNIT);
    put_gap(4 * UNIT);
    struct parts_map map = map_of(limit);
    expect_fit("a gap past the limit", &map, DISK_40, limit, MAX_40, 4 * UNIT, -EFBIG, 0);
    expect_fit("a gap past the limit, a bigger one before it", &map, DISK_40, limit, MAX_40, GIB, 0, GIB);
    expect_value("a gap past the limit isn't free", parts_free(&map, DISK_40, limit), GIB);

    // After the list's end, up to the limit and not past it; at the disk's end there is no room, whatever the limit.
    disk_clear();
    put("__mbr", TYPE_MBR, UNIT);
    put_gap(UNIT);
    put("+OPL", FILES, 2 * UNIT);
    map = map_of(limit);
    expect_fit("up to the limit", &map, DISK_40, GIB, MAX_40, 4 * UNIT, 0, 4 * UNIT);
    expect_fit("past the limit", &map, DISK_40, GIB - 1, MAX_40, 4 * UNIT, -EFBIG, 0);
    expect_fit("past the disk and the limit", &map, GIB - 1, GIB - 2, MAX_40, 4 * UNIT, -ENOSPC, 0);
    expect_value("with a limit, PART_LIST's free has the gap", parts_free(&map, DISK_40, limit), limit - 3 * UNIT);
    expect_value("with a limit, FREE_SPACE's hasn't", parts_room(&map, DISK_40, limit), limit - 4 * UNIT);

    // A limit past the disk's end: the room after the list ends with the disk.
    expect_value("a limit past the disk's end: PART_LIST's free", parts_free(&map, GIB, limit), GIB - 3 * UNIT);
    expect_value("a limit past the disk's end: FREE_SPACE's", parts_room(&map, GIB, limit), GIB - 4 * UNIT);

    // A gap across the limit is free up to it.
    disk_clear();
    put("__mbr", TYPE_MBR, GIB);
    put_gap(GIB);
    map = map_of(GIB + 3 * UNIT);
    expect_value("a gap across the limit", parts_free(&map, DISK_40, GIB + 3 * UNIT), 3 * UNIT);
}

static void test_map_errors(void)
{
    struct parts_map map;
    used_disk();
    disk.fails_at = 40;
    expect_status("a list that fails part-way gives no map", parts_map_list(disk_list(), 0, &map), -EIO);
}

// --- PART_LIST's text ---

static struct guard_setup setup; // big: not on the stack
static char text[PARTS_REPLY_MAX + 1];

static void setup_plain(void)
{
    memset(&setup, 0, sizeof(setup));
    strcpy(setup.opl_partition, "+OPL");
}

static int text_of(const struct parts_disk *told, size_t size)
{
    size_t length = 12345;
    memset(text, 0x5A, sizeof(text));
    int status = parts_text(disk_list(), told, &setup, text, size, &length);
    if (status == 0 && length <= size)
        text[length] = '\0';
    else if (status == 0)
        check("the text's length is within its room", 0);
    return status;
}

static void expect_text(const char *name, const char *expected)
{
    if (strcmp(text, expected) != 0)
    {
        printf("FAIL %s:\n%s\nexpected:\n%s\n", name, text, expected);
        failures++;
    }
}

// Why a partition can't be removed (guard_classify_partition), as PART_LIST tells it.
#define SYSTEM "The PS2 starts from these files, and changing them can stop it from starting."
#define COMMON "OPL and other programs keep settings in __common, so Loadout keeps it."
#define OPLS "OPL keeps its apps, artwork, game settings and memory cards in this partition, so Loadout keeps it."
#define LISTED "HDD-OSD lists this partition among its games and apps, and Loadout leaves it as it is."
#define LINUX "Another system lives here, and Loadout leaves it alone."
#define NAMELESS "This partition has no name, so Loadout leaves it as it is."
#define BAY "Loadout Bay can't tell which partition it was started from, so Loadout removes none."
#define ODD "The PS2 mixes this partition's name up with another one, so Loadout leaves it as it is."
#define OWN "The PS2's own system keeps its data here."
#define JAIL                                                                                                           \
    "This hard disk is shared with a PC's partitions, as PSBBN sets it up, so Loadout doesn't make or remove partitions on it."
#define UNREAD "Loadout couldn't read which partitions the PS2 needs, so it removes none."

static const struct parts_disk plain_40 = {.disk = DISK_40, .limit_known = 1, .max_piece = MAX_40};

static void test_text(void)
{
    setup_plain();
    disk_clear();
    put("__mbr", TYPE_MBR, UNIT);
    put_gap(UNIT);
    put("__system", FILES, 2 * UNIT);
    put("__common", FILES, 4 * UNIT);
    struct parts_entry *opl = put("+OPL", FILES, UNIT);
    put_sub(opl, UNIT);
    struct parts_entry *game = put("PP.SLUS-20062.HDL.GTA", GAME, 2 * UNIT);
    put_sub(game, 4 * UNIT);
    put("PP.HDD-OSD-APP", FILES, UNIT);
    put("__linux.1", TYPE_LINUX, UNIT);
    put("", FILES, UNIT);
    put("+Pok\xC3\xA9|a=b", FILES, UNIT);
    put(" +OPL", FILES, UNIT);
    put("+PASS,word", FILES, UNIT);
    put("+SLASH/x", FILES, UNIT);
    put("+DOT.", FILES, UNIT);
    put("", GAME, UNIT);
    put("+LAST", FILES, UNIT);
    expect_status("the list", text_of(&plain_40, PARTS_REPLY_MAX), 0);
    expect_text("the list", "disk=80418240\n"
                            "free=73864640\n"
                            "limit=0\n"
                            "apa_jail=0\n"
                            "max_piece=2097152\n"
                            "fits=128,256,512,1024\n"
                            "games=1\n"
                            "reason=" SYSTEM "\n"
                            "part=__system|files|256|1|0|0|1\n"
                            "reason=" COMMON "\n"
                            "part=__common|files|512|1|1|0|2\n"
                            "reason=" OPLS "\n"
                            "part=+OPL|files|256|2|1|0|3\n"
                            "reason=" LISTED "\n"
                            "part=PP.HDD-OSD-APP|files|128|1|0|0|4\n"
                            "reason=" LINUX "\n"
                            "part=__linux.1|other|128|1|0|0|5\n"
                            "reason=" NAMELESS "\n"
                            "part=|files|128|1|0|0|6\n"
                            "part=+Pok%C3%A9%7Ca%3Db|files|128|1|1|1|0\n"
                            "reason=" ODD "\n"
                            "part= +OPL|files|128|1|0|0|7\n"
                            "part=+PASS%2Cword|files|128|1|0|0|7\n"
                            "part=+SLASH/x|files|128|1|0|1|0\n"
                            "part=+DOT.|files|128|1|0|1|0\n"
                            "part=+LAST|files|128|1|1|1|0\n");

    // A main partition whose sub-partition lies before it, in a gap that was free when it grew.
    disk_clear();
    put("__mbr", TYPE_MBR, UNIT);
    struct parts_entry *early = put("+GREW", FILES, UNIT);
    early->sub = 1;
    early->pieces = 0;
    early->whole = 0;
    struct parts_entry *grown = put("+GREW", FILES, 2 * UNIT);
    grown->pieces = 2;
    grown->whole = 3 * UNIT;
    expect_status("a sub-partition before its main", text_of(&plain_40, PARTS_REPLY_MAX), 0);
    check("a sub-partition before its main: one line", strstr(text, "part=+GREW|files|384|2|1|1|0\n") != NULL
                                                           && strstr(strstr(text, "part=") + 1, "part=") == NULL);

    // While OPL's partition isn't known, a change asks first, so the partition still may change.
    setup.opl_unknown = 1;
    text_of(&plain_40, PARTS_REPLY_MAX);
    check("a partition that may be OPL's may change", strstr(text, "reason=" UNREAD "\npart=+GREW|files|384|2|1|0|1\n") != NULL);

    // A list that fails part-way is its error, never a shorter text.
    disk.fails_at = 2;
    expect_status("a list that fails part-way", text_of(&plain_40, PARTS_REPLY_MAX), -EIO);
}

static void test_text_limits(void)
{
    // An APA-Jail disk: no size to make, and files change only in OPL's partition.
    setup_plain();
    setup.apa_jail = 1;
    disk_clear();
    put("__mbr", TYPE_MBR, UNIT);
    put_gap(UNIT);
    put("__common", FILES, 2 * UNIT);
    put("+OPL", FILES, UNIT);
    put("+MEDIA", FILES, UNIT);
    struct parts_disk told = {.disk = DISK_298, .limit = 128 * GIB, .limit_known = 1, .apa_jail = 1, .max_piece = MAX_298};
    expect_status("an APA-Jail disk", text_of(&told, PARTS_REPLY_MAX), 0);
    expect_text("an APA-Jail disk", "disk=625142448\n"
                                    "free=267124736\n"
                                    "limit=268435456\n"
                                    "apa_jail=1\n"
                                    "max_piece=16777216\n"
                                    "fits=\n"
                                    "games=0\n"
                                    "reason=" JAIL "\n"
                                    "part=__common|files|256|1|0|0|1\n"
                                    "part=+OPL|files|128|1|1|0|1\n"
                                    "part=+MEDIA|files|128|1|0|0|1\n");

    // Sony's software reads the disk: the sizes that end within 128 GiB.
    setup.apa_jail = 0;
    told.apa_jail = 0;
    told.limit = 2 * GIB;
    expect_status("a limit", text_of(&told, PARTS_REPLY_MAX), 0);
    check("a limit: what fits before it", strstr(text, "\nlimit=4194304\n") != NULL && strstr(text, "\nfits=128,256,512,1024\n") != NULL);

    // Of the gaps only what lies before the limit is free: 1 GiB before it, not the 512 MiB past it.
    disk_clear();
    put("__mbr", TYPE_MBR, GIB);
    put_gap(GIB);
    put("+BIG", FILES, 2 * GIB);
    put("+PAST", FILES, 4 * UNIT);
    put_gap(4 * UNIT);
    told.limit = 4 * GIB;
    expect_status("a gap past the limit", text_of(&told, PARTS_REPLY_MAX), 0);
    check("a gap past the limit: not in the text's free", strstr(text, "\nfree=2097152\n") != NULL);

    // No place known to be safe: nothing free, nothing fits, as FREE_SPACE says.
    told.limit = 0;
    told.limit_known = 0;
    expect_status("no limit known", text_of(&told, PARTS_REPLY_MAX), 0);
    check("no limit known: nothing free, nothing fits", strstr(text, "\nfree=0\n") != NULL && strstr(text, "\nfits=\n") != NULL);

    // The used disk's sizes, up to its largest piece; a disk of 2 TiB has the nine of them.
    setup_plain();
    used_disk();
    told = (struct parts_disk){.disk = DISK_298, .limit_known = 1, .max_piece = MAX_298};
    expect_status("the used disk", text_of(&told, PARTS_REPLY_MAX), 0);
    check("the used disk: its sizes, its games",
          strstr(text, "\nfits=128,256,512,1024,2048,4096,8192\ngames=57\nreason=" OWN "\npart=__net|files|128|1|0|0|1\n") != NULL);
    check("the used disk: OPL's and the others", strstr(text, "part=__common|files|1024|1|1|0|3\nreason=" OPLS "\npart=+OPL|files|128|1|1|0|4\n"
                                                              "part=+MEDIA|files|256|1|1|1|0\npart=+APPS|files|512|1|1|1|0\n")
                                                     != NULL);
    told.disk = 0xFFFFFFFFull;
    told.max_piece = 32 * GIB;
    expect_status("a disk of 2 TiB", text_of(&told, PARTS_REPLY_MAX), 0);
    check("a disk of 2 TiB: every size",
          strstr(text, "\nmax_piece=67108864\nfits=128,256,512,1024,2048,4096,8192,16384,32768\n") != NULL);

    // A full disk: nothing fits.
    disk_clear();
    put("__mbr", TYPE_MBR, GIB);
    put("+OPL", FILES, GIB);
    told = (struct parts_disk){.disk = 2 * GIB + 1000, .limit_known = 1, .max_piece = MAX_40};
    text_of(&told, PARTS_REPLY_MAX);
    check("a full disk", strstr(text, "\nfree=1000\n") != NULL && strstr(text, "\nfits=\n") != NULL);
}

// PART_LIST's may remove and its reason are the guard's: every partition's while a setup was read in part or OPL's isn't
// known, and those that hold a launcher's driver.
static void test_text_reasons(void)
{
    disk_clear();
    put("__mbr", TYPE_MBR, UNIT);
    put("+DRIVERS", FILES, UNIT);
    put("+MEDIA", FILES, 2 * UNIT);
    setup_plain();
    check("a driver's place", guard_parse("hdd0:+drivers/usbd.irx", &setup.never[0]) == 0);
    setup.never_count = 1;
    text_of(&plain_40, PARTS_REPLY_MAX);
    check("a partition a launcher loads a driver from",
          strstr(text, "reason=A launcher loads a driver from this partition when the PS2 starts, so Loadout keeps it.\n"
                       "part=+DRIVERS|files|128|1|1|0|1\npart=+MEDIA|files|256|1|1|1|0\n") != NULL);
    for (int cause = 0; cause < 4; cause++)
    {
        setup_plain();
        if (cause == 0)
            setup.config_unparsed = 1;
        else if (cause == 1)
            setup.opl_unknown = 1;
        else if (cause == 2)
            setup.opl_partition[0] = '\0';
        else
            setup.bay_unknown = 1;
        text_of(&plain_40, PARTS_REPLY_MAX);
        check("what the launchers and OPL use isn't known: none goes",
              strstr(text, cause == 3 ? "reason=" BAY "\npart=+DRIVERS|files|128|1|1|0|1\npart=+MEDIA|files|256|1|1|0|1\n"
                                      : "reason=" UNREAD "\npart=+DRIVERS|files|128|1|1|0|1\npart=+MEDIA|files|256|1|1|0|1\n")
                  != NULL);
    }
}

static void test_many(void)
{
    // 300 partitions, a nameless one in their middle: each has its line, in the disk's order.
    setup_plain();
    disk_clear();
    put("__mbr", TYPE_MBR, UNIT);
    for (int i = 0; i < 300; i++)
    {
        char name[PARTS_NAME_BYTES];
        snprintf(name, sizeof(name), "+PARTITION_NUMBER_%03d_OF_A_LOT_", i);
        put(i == 150 ? "" : name, FILES, UNIT);
    }
    struct parts_disk told = {.disk = DISK_298, .limit_known = 1, .max_piece = MAX_298};
    expect_status("300 partitions", text_of(&told, PARTS_REPLY_MAX), 0);
    int lines = 0;
    int in_order = 1;
    for (const char *line = strstr(text, "part="); line != NULL; line = strstr(line + 1, "part="))
    {
        char expected[96];
        snprintf(expected, sizeof(expected), "part=+PARTITION_NUMBER_%03d_OF_A_LOT_|files|128|1|1|1|0\n", lines);
        in_order &= strncmp(line, lines == 150 ? "part=|files|128|1|0|0|1\n" : expected, strlen(lines == 150 ? "part=|" : expected)) == 0;
        lines++;
    }
    expect_value("300 partitions: their lines", (unsigned long long)lines, 300);
    check("300 partitions: in order", in_order);

    // A text without room for it all, and 256 bytes more, is an error, and nothing is written past its room.
    size_t length = strlen(text);
    size_t enough = length - (size_t)(strstr(text, "part=") - text) + 256 + 1;
    expect_status("room for exactly the text", text_of(&told, enough), 0);
    check("room for exactly the text: all of it", strlen(text) == length);
    static const size_t shorter[] = {1, 40, 200, 5000};
    for (size_t i = 0; i < sizeof(shorter) / sizeof(shorter[0]); i++)
    {
        expect_status("no room for the text", text_of(&told, enough - shorter[i]), -ENOSPC);
        check("no room for the text: nothing past it", (unsigned char)text[enough - shorter[i]] == 0x5A);
    }
    expect_status("no room at all", text_of(&told, 0), -ENOSPC);
    check("no room at all: nothing written", (unsigned char)text[0] == 0x5A);
    expect_status("room for a line", text_of(&told, 20), -ENOSPC);
    check("room for a line: nothing past it", (unsigned char)text[20] == 0x5A);
}

// Every room up to the one the text needs, a reason's line and a partition's at each of its ends: an error, with nothing
// written past it.
static void test_room(void)
{
    setup_plain();
    disk_clear();
    put("__mbr", TYPE_MBR, UNIT);
    put("+A", FILES, UNIT);
    put("__common", FILES, 2 * UNIT);
    put("+B", FILES, UNIT);
    put("PP.X", FILES, UNIT);
    expect_status("a small list", text_of(&plain_40, PARTS_REPLY_MAX), 0);
    size_t enough = strlen(text) - (size_t)(strstr(text, "part=+A") - text) + 256 + 1;
    int refused = 1;
    int kept = 1;
    for (size_t size = 0; size < enough; size++)
    {
        refused &= text_of(&plain_40, size) == -ENOSPC;
        for (size_t i = size; i < enough + 200; i++)
            kept &= (unsigned char)text[i] == 0x5A;
    }
    check("too little room: an error", refused);
    check("too little room: nothing past it", kept);
    expect_status("room for exactly it", text_of(&plain_40, enough), 0);
}

// How many partitions a list holds that fit in the reply, named by name (a printf pattern of the number).
static int most_partitions(const char *pattern)
{
    int count = 0;
    disk_clear();
    put("__mbr", TYPE_MBR, UNIT);
    while (disk.count < DISK_MAX)
    {
        char name[PARTS_NAME_BYTES];
        snprintf(name, sizeof(name), pattern, count);
        put(name, FILES, UNIT);
        if (text_of(&plain_40, PARTS_REPLY_MAX) != 0)
            break;
        count++;
    }
    return count;
}

// HDD-OSD's own partitions, one for each entry of a launcher (PSBBN makes them), are many: each reason is told once, so
// they all fit, on an APA-Jail disk too. Names of 32 odd bytes fit fewer.
static void test_most(void)
{
    setup_plain();
    int plain = most_partitions("PP.SLUS-%05d.GAME_OF_MANY_ON_IT");
    setup.apa_jail = 1;
    int jail = most_partitions("PP.SLUS-%05d.GAME_OF_MANY_ON_IT");
    setup.apa_jail = 0;
    int odd = most_partitions("\xE3\x81\x82\xE3\x81\x82\xE3\x81\x82\xE3\x81\x82\xE3\x81\x82\xE3\x81\x82\xE3\x81\x82\xE3\x81\x82\xE3\x81\x82|%04d");
    if (plain < 1000 || jail < 1000 || odd < 500)
    {
        printf("FAIL the partitions a list can hold: %d, %d on an APA-Jail disk, %d with odd names\n", plain, jail, odd);
        failures++;
    }
}

// --- PART_MAKE and PART_REMOVE ---

// What the driver was asked, in order, and what it answers where a test says so.
static struct
{
    char log[512];
    int create, placed, format, remove; // 0, or the error each answers
    int opens, open_fails;              // the lists opened, and the one that doesn't open (from 1), 0 for none
    int second_read_fails;              // the list read after the change fails part-way
    int keeps;                          // the remove answers 0 and leaves the partition, as the driver does on a read error
    struct loadout_hdd_list look, repair; // PART_REPAIR's: what the driver finds, and what its repair answers
    int check_fails, repair_fails, jail;
    int waits; // it holds a change of the list
    const char *held; // the partition that must stay until OPL's last change is settled
    int stamped; // the stamps of progress at the driver's last look
} drive;

static void note(const char *what, const char *path)
{
    size_t used = strlen(drive.log);
    snprintf(drive.log + used, sizeof(drive.log) - used, "%s%s%s;", what, path[0] != '\0' ? " " : "", path);
}

static int drive_open(void *context, struct parts_list *opened)
{
    check("the driver's context", context == &drive);
    drive.opens++;
    note("open", "");
    if (drive.opens == drive.open_fails)
        return -EMFILE;
    if (drive.opens == 2 && drive.second_read_fails)
        disk.fails_at = 1;
    *opened = *disk_list();
    return 0;
}

static void drive_close(void *context, struct parts_list *opened)
{
    (void)context;
    (void)opened;
    note("close", "");
}

static void drive_begin(void *context)
{
    (void)context;
    note("begin", "");
}

static int drive_create(void *context, const char *path)
{
    (void)context;
    note("create", path);
    return drive.create != 0 ? drive.create : 7;
}

static int drive_placed(void *context, int fd, unsigned long long limit)
{
    (void)context;
    char text[32];
    snprintf(text, sizeof(text), "%llu", limit);
    note("placed", text);
    check("the partition made is looked at", fd == 7);
    return drive.placed;
}

static void drive_shut(void *context, int fd)
{
    (void)context;
    check("the partition made is closed", fd == 7);
    note("shut", "");
}

static int drive_format(void *context, const char *path)
{
    (void)context;
    note("format", path);
    return drive.format;
}

static int drive_remove(void *context, const char *path)
{
    (void)context;
    note("remove", path);
    if (drive.remove != 0 || drive.keeps)
        return drive.remove;
    for (int i = 0; i < disk.count; i++)
        if (!disk.entries[i].sub && strcmp(disk.entries[i].name, path + 5) == 0)
        {
            strcpy(disk.entries[i].name, "__empty");
            disk.entries[i].type = GAP;
            return 0;
        }
    return -ENOENT;
}

static int drive_check(void *context, int repair, struct loadout_hdd_list *found)
{
    (void)context;
    note(repair ? "repair" : "check", "");
    // Its minutes start with a stamp of progress, and the ones before it aren't counted with them.
    check("progress before the driver's look", progress > drive.stamped);
    drive.stamped = progress;
    *found = repair ? drive.repair : drive.look;
    return repair ? drive.repair_fails : drive.check_fails;
}

static int drive_jail(void *context)
{
    (void)context;
    note("jail", "");
    return drive.jail;
}

static void drive_removed(void *context, const char *name)
{
    (void)context;
    note("removed", name);
}

static int drive_held(void *context, const char *name)
{
    (void)context;
    return drive.held != NULL && strcmp(drive.held, name) == 0;
}

static int drive_waits(void *context)
{
    (void)context;
    return drive.waits;
}

static const struct parts_driver driver = {&drive,       drive_open,   drive_close,  drive_begin, drive_create, drive_placed,
                                           drive_shut,   drive_format, drive_remove, drive_check, drive_jail,   drive_removed, drive_held, drive_waits};

// A 40 GB disk with a gap of 128 MiB, two names in capitals and a game.
static void small_disk(void)
{
    disk_clear();
    put("__mbr", TYPE_MBR, UNIT);
    put_gap(UNIT);
    put("__common", FILES, 2 * UNIT);
    put("+OPL", FILES, UNIT);
    put_sub(put("+OPL2", FILES, UNIT), 2 * UNIT);
    put("PP.SLUS-20062.HDL.GTA", GAME, 4 * UNIT);
    put("GAME", GAME, 4 * UNIT);
    put("+Media", 0x0083u, 2 * UNIT);
    put("+Media,x", FILES, UNIT);
    put(" +Media", FILES, UNIT);
}

static struct parts_disk told;

static void fresh(void)
{
    small_disk();
    setup_plain();
    told = plain_40;
    memset(&drive, 0, sizeof(drive));
}

#define NO_LIMIT "Loadout couldn't read where new partitions are safe on this hard disk, so it makes none."

static void expect_make(const char *what, u32 flags, u32 mib, const char *name, int status, const char *reason, const char *log)
{
    char got[GUARD_REASON_MAX] = "left over";
    drive.log[0] = '\0';
    drive.opens = 0;
    int result = parts_make(&driver, &told, flags, mib, name, got);
    if (result != status || strcmp(got, reason) != 0 || strcmp(drive.log, log) != 0)
    {
        printf("FAIL make, %s: %d \"%s\" [%s], expected %d \"%s\" [%s]\n", what, result, got, drive.log, status, reason, log);
        failures++;
    }
}

static void expect_remove(const char *what, u32 flags, const char *name, int status, const char *reason, const char *log)
{
    char got[GUARD_REASON_MAX] = "left over";
    drive.log[0] = '\0';
    drive.opens = 0;
    int result = parts_remove(&driver, &setup, flags, name, got);
    if (result != status || strcmp(got, reason) != 0 || strcmp(drive.log, log) != 0)
    {
        printf("FAIL remove, %s: %d \"%s\" [%s], expected %d \"%s\" [%s]\n", what, result, got, drive.log, status, reason, log);
        failures++;
    }
}

#define ASKS "Loadout asks before it changes the hard disk's partitions."
#define YES PARTS_FLAG_CONFIRMED
#define LOOKED "open;close;"

static void test_make(void)
{
    fresh();
    expect_make("a partition of 1 GiB", YES, 1024, "+FILES", 0, "",
                LOOKED "begin;create hdd0:+FILES,,,1G,PFS;placed 0;shut;format hdd0:+FILES;");
    expect_make("the longest name", YES, 128, "ABCDEFGHIJKLMNOPQRSTUVWXYZ012345", 0, "",
                LOOKED "begin;create hdd0:ABCDEFGHIJKLMNOPQRSTUVWXYZ012345,,,128M,PFS;placed 0;shut;"
                       "format hdd0:ABCDEFGHIJKLMNOPQRSTUVWXYZ012345;");

    // Each size by the name the driver knows it by.
    static const char *const names[] = {"128M", "256M", "512M", "1G", "2G", "4G", "8G", "16G", "32G"};
    told.disk = 0xFFFFFFFFull;
    told.max_piece = 32 * GIB;
    for (int i = 0; i < 9; i++)
    {
        char log[128];
        snprintf(log, sizeof(log), LOOKED "begin;create hdd0:+A,,,%s,PFS;placed 0;shut;format hdd0:+A;", names[i]);
        expect_make(names[i], YES, 128u << i, "+A", 0, "", log);
    }

    // Without a yes from the user nothing is made, with the reason.
    fresh();
    expect_make("no yes", 0, 1024, "+FILES", -ECANCELED, ASKS, LOOKED);
    expect_make("a flag it doesn't know", YES | 2, 1024, "+FILES", -EINVAL, "", "");

    // Nor one under a name that OPL's last change has, until that is settled; what no answer helps is told first.
    drive.held = "+FILES";
    expect_make("the name of a change that isn't settled", 0, 1024, "+FILES", -EBUSY, "", LOOKED);
    expect_make("nor with a yes", YES, 1024, "+FILES", -EBUSY, "", LOOKED);
    expect_make("the size first", YES, 2048, "+FILES", -EINVAL, "", LOOKED);
    expect_make("another name", 0, 1024, "+FILES2", -ECANCELED, ASKS, LOOKED);
    drive.held = "+OPL2";
    expect_make("one that is there", YES, 1024, "+OPL2", -EEXIST, "", LOOKED);
    drive.held = NULL;

    // A name against the rules, before anything is read; one the disk has, in any case and of any kind.
    static const char *const bad[] = {"", " +FILES", "  +FILES", "+FILES,x", "__x", "PP.x", "pp.X", "+A.", "+A/b",
                                      "LOADOUT.SPEEDTEST", "loadout.speedtest",
                                      "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456"};
    for (size_t i = 0; i < sizeof(bad) / sizeof(bad[0]); i++)
        expect_make(bad[i], YES, 1024, bad[i], -EINVAL, "", "");
    static const char *const taken[] = {"+OPL", "+opl2", "+MEDIA", "game", "GAME"};
    for (size_t i = 0; i < sizeof(taken) / sizeof(taken[0]); i++)
    {
        expect_make(taken[i], YES, 1024, taken[i], -EEXIST, "", LOOKED);
        expect_make(taken[i], 0, 1024, taken[i], -EEXIST, "", LOOKED);
    }

    // A sub-partition whose partition is gone still has its name in the list: it is taken.
    fresh();
    put("+LOOSE", FILES, UNIT)->sub = 1;
    expect_make("a loose sub-partition's name", YES, 128, "+loose", -EEXIST, "", LOOKED);
    fresh();

    // Sizes the driver doesn't make, one over a piece, no room, and one past the limit.
    static const u32 sizes[] = {0, 1, 64, 127, 129, 384, 65536, 0x80000000u, 0xFFFFFFFFu, 2097152u + 128u};
    for (size_t i = 0; i < sizeof(sizes) / sizeof(sizes[0]); i++)
        expect_make("a size the driver doesn't make", YES, sizes[i], "+FILES", -EINVAL, "", "");
    expect_make("a size over one piece", YES, 2048, "+FILES", -EINVAL, "", LOOKED);
    told.disk = 3 * GIB + UNIT;
    expect_make("no room", YES, 1024, "+FILES", -ENOSPC, "", LOOKED);
    expect_make("no room, a smaller one", YES, 128, "+FILES", 0, "",
                LOOKED "begin;create hdd0:+FILES,,,128M,PFS;placed 0;shut;format hdd0:+FILES;");
    fresh();
    told.limit = 3 * GIB;
    expect_make("past the limit", YES, 1024, "+FILES", -EFBIG, "", LOOKED);
    expect_make("within the limit", YES, 128, "+FILES", 0, "",
                LOOKED "begin;create hdd0:+FILES,,,128M,PFS;placed 6291456;shut;format hdd0:+FILES;");
    told.limit = 0;
    told.limit_known = 0;
    expect_make("no place known to be safe", YES, 128, "+FILES", -EFBIG, NO_LIMIT, LOOKED);
    expect_make("without the yes too", 0, 128, "+FILES", -EFBIG, NO_LIMIT, LOOKED);
    expect_make("a name that is taken there", YES, 128, "+media", -EEXIST, "", LOOKED);

    // An APA-Jail disk, with the yes or without.
    fresh();
    told.apa_jail = 1;
    expect_make("an APA-Jail disk", YES, 128, "+FILES", -EACCES, JAIL, "");
    expect_make("an APA-Jail disk", 0, 128, "+FILES", -EACCES, JAIL, "");

    // A list that can't be read to its end: nothing is made.
    fresh();
    disk.fails_at = 5;
    expect_make("a list that fails", YES, 128, "+FILES", -EIO, "", LOOKED);
    fresh();
    drive.open_fails = 1;
    expect_make("a list that doesn't open", YES, 128, "+FILES", -EMFILE, "", "open;");
}

static void test_make_undone(void)
{
    fresh();
    drive.create = -EIO;
    expect_make("the driver makes none", YES, 128, "+FILES", -EIO, "", LOOKED "begin;create hdd0:+FILES,,,128M,PFS;");
    drive.create = -EINVAL;
    expect_make("the driver finds no room", YES, 128, "+FILES", -ENOSPC, "", LOOKED "begin;create hdd0:+FILES,,,128M,PFS;");
    drive.create = -EACCES;
    expect_make("the driver's -EACCES", YES, 128, "+FILES", -EIO, "", LOOKED "begin;create hdd0:+FILES,,,128M,PFS;");

    // The driver finds the name though the list didn't show it (hdd_create's FIO_O_EXCL): that one is neither formatted nor
    // removed.
    drive.create = -EEXIST;
    expect_make("one the list doesn't show", YES, 128, "+FILES", -EEXIST, "", LOOKED "begin;create hdd0:+FILES,,,128M,PFS;");

    // The disk took only a part of it: it may still come, unless the driver can end that and take it away at once.
    drive.create = LOADOUT_HDD_CHANGE_HELD;
    drive.remove = -EIO;
    expect_make("one that may still come", YES, 128, "+FILES", LOADOUT_HDD_CHANGE_HELD, "",
                LOOKED "begin;create hdd0:+FILES,,,128M,PFS;remove hdd0:+FILES;");
    drive.remove = LOADOUT_HDD_CHANGE_HELD;
    expect_make("one that may still come, or go", YES, 128, "+FILES", LOADOUT_HDD_CHANGE_HELD, "",
                LOOKED "begin;create hdd0:+FILES,,,128M,PFS;remove hdd0:+FILES;");
    // Ended by the driver as not made: then there is nothing to take away, and nothing may still come.
    drive.remove = -ENOENT;
    expect_make("one that isn't there any more", YES, 128, "+FILES", -EIO, "",
                LOOKED "begin;create hdd0:+FILES,,,128M,PFS;remove hdd0:+FILES;");
    drive.remove = 0;
    drive.keeps = 1;
    expect_make("one taken away at once", YES, 128, "+FILES", -EIO, "",
                LOOKED "begin;create hdd0:+FILES,,,128M,PFS;remove hdd0:+FILES;");
    drive.keeps = 0;

    // In the wrong place, or not prepared: it goes again, closed first, and the first error is the answer.
    drive.create = 0;
    drive.placed = -EFBIG;
    drive.remove = -EBUSY;
    expect_make("the wrong place", YES, 128, "+FILES", -EFBIG, "",
                LOOKED "begin;create hdd0:+FILES,,,128M,PFS;placed 0;shut;remove hdd0:+FILES;");
    drive.placed = 0;
    drive.format = -ENOMEM;
    expect_make("a format that fails", YES, 128, "+FILES", -ENOMEM, "",
                LOOKED "begin;create hdd0:+FILES,,,128M,PFS;placed 0;shut;format hdd0:+FILES;remove hdd0:+FILES;");
    drive.remove = LOADOUT_HDD_CHANGE_HELD;
    expect_make("a format that fails, and it may still go", YES, 128, "+FILES", LOADOUT_HDD_CHANGE_HELD, "",
                LOOKED "begin;create hdd0:+FILES,,,128M,PFS;placed 0;shut;format hdd0:+FILES;remove hdd0:+FILES;");
    drive.format = -EACCES;
    drive.remove = 0;
    expect_make("a format's -EACCES", YES, 128, "+FILES", -EIO, "",
                LOOKED "begin;create hdd0:+FILES,,,128M,PFS;placed 0;shut;format hdd0:+FILES;remove hdd0:+FILES;");
}

static void test_remove(void)
{
    fresh();
    expect_remove("one with a sub-partition", YES, "+OPL2", 0, "", LOOKED "begin;remove hdd0:+OPL2;" LOOKED "removed +OPL2;");
    expect_remove("it is gone", YES, "+OPL2", -ENOENT, "", LOOKED);
    expect_remove("another kind", YES, "+Media", 0, "", LOOKED "begin;remove hdd0:+Media;" LOOKED "removed +Media;");

    fresh();
    expect_remove("no yes", 0, "+OPL2", -ECANCELED, ASKS, LOOKED);
    drive.held = "+OPL2";
    expect_remove("not before OPL's last change is settled", 0, "+OPL2", -EBUSY, "", LOOKED);
    expect_remove("nor with a yes", YES, "+OPL2", -EBUSY, "", LOOKED);
    expect_remove("the guard's reason first", YES, "+OPL", -EACCES,
                  "OPL keeps its apps, artwork, game settings and memory cards in this partition, so Loadout keeps it.", LOOKED);
    drive.held = NULL;
    expect_remove("a flag it doesn't know", YES | 4, "+OPL2", -EINVAL, "", "");

    // The disk's names byte for byte: one in another case isn't the same, nor one the driver would read as another.
    expect_remove("another case", YES, "+opl2", -ENOENT, "", LOOKED);
    expect_remove("another case of it", YES, "+MEDIA", -ENOENT, "", LOOKED);
    expect_remove("the start of a name", YES, "+OPL2X", -ENOENT, "", LOOKED);
    expect_remove("a gap", YES, "__empty", -ENOENT, "", LOOKED);
    static const char *const bad[] = {"", " +OPL2", "  +OPL2", " +Media", "+Media,x", "+OPL2,", ",",
                                      "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456"};
    for (size_t i = 0; i < sizeof(bad) / sizeof(bad[0]); i++)
        expect_remove(bad[i], YES, bad[i], -EINVAL, "", "");

    // The guard's Never, whatever the flag: by name, by kind, and by what isn't known.
    for (u32 flags = 0; flags <= YES; flags++)
    {
        expect_remove("__mbr", flags, "__mbr", -EACCES, "The PS2 can start from the disk's boot sector, and nothing may change it.", LOOKED);
        expect_remove("__common", flags, "__common", -EACCES, "OPL and other programs keep settings in __common, so Loadout keeps it.", LOOKED);
        expect_remove("OPL's", flags, "+OPL", -EACCES,
                      "OPL keeps its apps, artwork, game settings and memory cards in this partition, so Loadout keeps it.", LOOKED);
        expect_remove("a game", flags, "PP.SLUS-20062.HDL.GTA", -EACCES, "Games are removed on Installed Games.", LOOKED);
        expect_remove("a game by its kind", flags, "GAME", -EACCES, "Games are removed on Installed Games.", LOOKED);
        setup.config_unparsed = 1;
        expect_remove("a setup read in part", flags, "+OPL2", -EACCES, UNREAD, LOOKED);
        setup.config_unparsed = 0;
        setup.opl_unknown = 1;
        expect_remove("OPL's partition unknown", flags, "+OPL2", -EACCES, UNREAD, LOOKED);
        setup.opl_unknown = 0;
        setup.apa_jail = 1;
        expect_remove("an APA-Jail disk", flags, "+OPL2", -EACCES, JAIL, LOOKED);
        setup.apa_jail = 0;
        setup.bay_unsure = 1;
        check("a program's place", guard_parse("hdd0:+OPL2/APPS/x.elf", &setup.confirm[0]) == 0);
        setup.confirm_count = 1;
        expect_remove("a launcher's program, Loadout Bay's start unknown", flags, "+OPL2", -EACCES,
                      "Loadout Bay can't tell where it was started from, and a launcher starts a program from this partition, so Loadout keeps it.",
                      LOOKED);
        setup.bay_unsure = 0;
        expect_remove("a launcher's program", 0, "+OPL2", -ECANCELED, ASKS, LOOKED);
        setup.confirm_count = 0;
    }

    // The driver's own refusals never read as the guard's (a partition with a password), nor as an install's.
    drive.remove = -EACCES;
    expect_remove("a password", YES, "+OPL2", -EIO, "", LOOKED "begin;remove hdd0:+OPL2;");
    drive.remove = -EBUSY;
    expect_remove("still open", YES, "+OPL2", -EIO, "", LOOKED "begin;remove hdd0:+OPL2;");
    drive.remove = LOADOUT_HDD_CHANGE_HELD;
    expect_remove("one that may still go", YES, "+OPL2", LOADOUT_HDD_CHANGE_HELD, "", LOOKED "begin;remove hdd0:+OPL2;");
    drive.waits = 1;
    expect_remove("one that isn't listed, and may still come", YES, "+NEW", LOADOUT_HDD_CHANGE_HELD, "", LOOKED);
    drive.waits = 0;
    expect_remove("one that isn't there", YES, "+NEW", -ENOENT, "", LOOKED);
    drive.remove = -ENOMEM;
    expect_remove("another error", YES, "+OPL2", -ENOMEM, "", LOOKED "begin;remove hdd0:+OPL2;");

    // The driver answers 0 for some disk errors too: only the list says that the partition is gone.
    drive.remove = 0;
    drive.keeps = 1;
    expect_remove("answered, and still there", YES, "+OPL2", -EIO, "", LOOKED "begin;remove hdd0:+OPL2;" LOOKED);
    drive.keeps = 0;
    drive.second_read_fails = 1;
    expect_remove("the list fails after it", YES, "+OPL2", -EIO, "", LOOKED "begin;remove hdd0:+OPL2;" LOOKED);

    // A list that can't be read to its end may hide what the partition is.
    fresh();
    disk.fails_at = 6;
    expect_remove("a list that fails after the partition", YES, "+OPL2", -EIO, "", LOOKED);
    fresh();
    drive.open_fails = 1;
    expect_remove("a list that doesn't open", YES, "+OPL2", -EMFILE, "", "open;");

    // Two of one name, as another tool can leave them: the driver takes the first, and the other stays.
    fresh();
    put("+OPL2", FILES, UNIT);
    expect_remove("the first of two", YES, "+OPL2", 0, "", LOOKED "begin;remove hdd0:+OPL2;" LOOKED "removed +OPL2;");
    // One of them a game: neither goes here.
    fresh();
    put("+OPL2", GAME, UNIT);
    expect_remove("a game of the same name", YES, "+OPL2", -EACCES, "Games are removed on Installed Games.", LOOKED);
}

// The removal of the partition a move of OPL's made: by rules of its own, as a line of a launcher's settings that can't be read
// must not leave 8 GB behind.
static void expect_made(const char *what, const char *name, const char *uses, int status, const char *reason, const char *log)
{
    char got[GUARD_REASON_MAX] = "left over";
    drive.log[0] = '\0';
    drive.opens = 0;
    int result = parts_remove_made(&driver, &setup, name, uses, got);
    if (result != status || strcmp(got, reason) != 0 || strcmp(drive.log, log) != 0)
    {
        printf("FAIL remove the one made, %s: %d \"%s\" [%s], expected %d \"%s\" [%s]\n", what, result, got, drive.log, status,
               reason, log);
        failures++;
    }
}

static void test_remove_made(void)
{
    static const char gone[] = LOOKED "begin;remove hdd0:+OPL2;" LOOKED;
    fresh();
    expect_made("one", "+OPL2", "+OPL", 0, "", gone);
    expect_made("it is gone", "+OPL2", "+OPL", -ENOENT, "", LOOKED);
    fresh();
    setup.config_unparsed = 1;
    setup.opl_unknown = 1; // as the setup was found: what conf_hdd.cfg says now is what counts
    expect_made("a launcher's settings unread", "+OPL2", "+OPL", 0, "", gone);
    fresh();
    expect_made("OPL's partition not known", "+OPL2", NULL, -EACCES,
                "Loadout couldn't read which partition OPL uses, so it removes none.", "");
    expect_made("OPL's own", "+OPL2", "+OPL2", -EACCES, "OPL uses this partition, so Loadout keeps it.", "");
    expect_made("in another case", "+OPL2", "+opl2", -EACCES, "OPL uses this partition, so Loadout keeps it.", "");
    static const char *const bad[] = {"", "__common", "__mbr", "PP.X", "+OPL2,", " +OPL2"};
    for (size_t i = 0; i < sizeof(bad) / sizeof(bad[0]); i++)
        expect_made(bad[i], bad[i], "+OPL", -EINVAL, "", "");
    setup.apa_jail = 1;
    expect_made("an APA-Jail disk", "+OPL2", "+OPL", -EACCES, JAIL, "");
    setup.apa_jail = 0;
    static const char start[] = "Loadout Bay can't tell which partition it was started from, so Loadout removes none.";
    setup.bay_unknown = 1;
    expect_made("Loadout Bay's start unknown", "+OPL2", "+OPL", -EACCES, start, "");
    setup.bay_unknown = 0;
    check("a program's place", guard_parse("hdd0:+OPL2/APPS/x.elf", &setup.confirm[0]) == 0);
    setup.confirm_count = 1;
    setup.bay_unsure = 1;
    expect_made("a launcher's program, the start unsure", "+OPL2", "+OPL", -EACCES, start, "");
    setup.bay_unsure = 0;
    setup.bay = setup.confirm[0];
    setup.bay_known = 1;
    expect_made("Loadout Bay's own", "+OPL2", "+OPL", -EACCES, "Loadout Bay runs from this partition, so Loadout keeps it.", "");
    setup.bay_known = 0;
    static const char reads[] = "A launcher reads this partition when the PS2 starts, so Loadout keeps it.";
    setup.never[0] = setup.confirm[0];
    setup.never_count = 1;
    expect_made("a launcher's driver", "+OPL2", "+OPL", -EACCES, reads, "");
    setup.never_count = 0;
    setup.configs[0] = setup.confirm[0];
    setup.config_count = 1;
    expect_made("a launcher's settings", "+OPL2", "+OPL", -EACCES, reads, "");
    setup.config_count = 0;
    // A menu that names it started nothing before the move: the name was free.
    drive.keeps = 1;
    expect_made("answered, and still there", "+OPL2", "+OPL", -EIO, "", gone);
    drive.keeps = 0;
    drive.remove = -EBUSY;
    expect_made("still open", "+OPL2", "+OPL", -EIO, "", LOOKED "begin;remove hdd0:+OPL2;");
    drive.remove = 0;
    expect_made("a launcher's program", "+OPL2", "+OPL", 0, "", gone);
    fresh();
    put("+OPL2", GAME, UNIT);
    expect_made("a game of the same name", "+OPL2", "+OPL", -EACCES, "Games are removed on Installed Games.", LOOKED);
}

static void test_field(void)
{
    u8 field[PARTS_NAME_FIELD] = "+FILES";
    const char *name = parts_name_field(field);
    check("a name field", name != NULL && strcmp(name, "+FILES") == 0);
    field[35] = 1;
    check("bytes after the name's NUL", parts_name_field(field) == NULL);
    memset(field, 'A', sizeof(field));
    check("a field without a NUL", parts_name_field(field) == NULL);
    memset(field, 0, sizeof(field));
    name = parts_name_field(field);
    check("an empty field is an empty name, refused as one", name != NULL && name[0] == '\0');
}

// --- PART_REPAIR ---

static char told_text[PARTS_REPAIR_MAX];

static void expect_repair(const char *what, u32 flags, int status, const char *start, const char *words, const char *log)
{
    char *got = told_text;
    size_t length = 99;
    drive.log[0] = '\0';
    drive.opens = 0;
    drive.stamped = progress;
    int result = parts_repair(&driver, flags, got, sizeof(told_text) - 1, &length);
    got[length < sizeof(told_text) ? length : 0] = '\0';
    if (result != status || strncmp(got, start, strlen(start)) != 0 || strstr(got, words) == NULL || strcmp(drive.log, log) != 0
        || (status == 0 && (length == 0 || got[length - 1] != '\n')))
    {
        printf("FAIL repair, %s: %d \"%s\" [%s], expected %d \"%s ... %s\" [%s]\n", what, result, got, drive.log, status, start,
               words, log);
        failures++;
    }
}

static void broken_list(unsigned state)
{
    fresh();
    drive.look = (struct loadout_hdd_list){state, 0, 7, 3, 4096, 0, 0, 0, 0};
    drive.repair = (struct loadout_hdd_list){LOADOUT_LIST_WHOLE, 1, 7, 3, 4096, 0, 0, 0, 0};
}

static void test_repair(void)
{
    // Looked at only: what was found, and nothing is asked of the driver but to look.
    broken_list(LOADOUT_LIST_REPAIRABLE);
    expect_repair("no yes", 0, 0, "list=repairable\nrepaired=0\ngames=7\npartitions=3\nkind=end\nreason=The end of the hard disk's list",
                  "Loadout can repair its end.\nwarning=If a game or a partition that Loadout can't see lies further on, it would stay out of "
                  "the list for good, and a later install may write over it.\n", "check;jail;");
    expect_repair("a flag it doesn't know", YES | 2, -EINVAL, "", "", "");
    expect_repair("the yes", YES, 0, "list=whole\nrepaired=1\ngames=7\npartitions=3\nkind=end\n", "kind=end\n",
                  "check;jail;begin;repair;open;close;");
    check("a mended end warns of nothing", strstr(told_text, "warning=") == NULL);

    // The two that lost an entry: what comes back, and what the repair may leave out, before it; what came back after it.
    broken_list(LOADOUT_LIST_NO_LAST);
    drive.repair.repaired = LOADOUT_LIST_NO_LAST;
    expect_repair("no last entry", 0, 0, "list=repairable\nrepaired=0\ngames=7\npartitions=3\nkind=last\nreason=The last entry of the",
                  "Loadout can repair the list's end.\nwarning=Loadout found no game and no PS2 files where the last entry should be. If one that "
                  "Loadout can't see is there or further on, it would stay out of the list for good, and a later install may write over it.\n",
                  "check;jail;");
    expect_repair("no last entry, the yes", YES, 0, "list=whole\nrepaired=1\ngames=7\npartitions=3\nkind=last\n", "kind=last\n",
                  "check;jail;begin;repair;open;close;");
    check("a mended list warns of nothing", strstr(told_text, "warning=") == NULL && strstr(told_text, "reason=") == NULL);
    broken_list(LOADOUT_LIST_GAP);
    drive.look.games_back = 12;
    drive.look.partitions_back = 1;
    drive.repair = (struct loadout_hdd_list){LOADOUT_LIST_WHOLE, LOADOUT_LIST_GAP, 19, 4, 4096, 0, 12, 1, 0};
    expect_repair("a gap", 0, 0,
                  "list=repairable\nrepaired=0\ngames=7\npartitions=3\nkind=gap\ngames_back=12\npartitions_back=1\nreason=The hard disk's",
                  "bring them back.\nwarning=If a game or a partition was in the gap itself", "check;jail;");
    expect_repair("a gap, the yes", YES, 0,
                  "list=whole\nrepaired=1\ngames=19\npartitions=4\nkind=gap\ngames_back=12\npartitions_back=1\n", "partitions_back=1\n",
                  "check;jail;begin;repair;open;close;");
    check("nor of a sign, once it is mended", strstr(told_text, "warning=") == NULL);
    drive.look.signs = 1;
    expect_repair("a gap with a sign of use in it", 0, 0, "list=repairable\nrepaired=0\n",
                  "bring them back.\nwarning=The gap itself shows signs of a game or of PS2 files.", "check;jail;");
    check("a later install, there too", strstr(told_text, "a later install may write over it.\n") != NULL);
    drive.look.games_back = 0;
    expect_repair("a gap that hides one partition", 0, 0, "list=repairable\n", "bring them back.\n", "check;jail;");
    drive.look.games_back = 1;
    drive.look.partitions_back = 0;
    expect_repair("a gap that hides one game", 0, 0, "list=repairable\n", "bring them back.\n", "check;jail;");
    drive.look.games_back = 0;
    drive.look.signs = 0;
    expect_repair("a gap that hides nothing", 0, 0,
                  "list=repairable\nrepaired=0\ngames=7\npartitions=3\nkind=gap\ngames_back=0\npartitions_back=0\nreason=The hard",
                  "No game and no partition comes after it, but Loadout can't list, install or delete games until it is closed. Loadout can "
                  "close it.\nwarning=If a game or a partition was in the gap itself", "check;jail;");
    drive.jail = 1;
    expect_repair("a gap on an APA-Jail disk", YES, 0, "list=broken\nrepaired=0\ngames=7\npartitions=3\nreason=", "shared with a PC's",
                  "check;jail;");
    check("it warns of nothing", strstr(told_text, "warning=") == NULL);

    // Every other state: no repair is asked for, whatever the flags say.
    static const char *const words[] = {"partitions=3\n", NULL, "the hard disk may be failing", "may be missing", "goes round in a circle",
                                        "goes on past", "in a way Loadout can't repair safely", "A piece of a game or a partition is missing"};
    for (unsigned state = 0; state < LOADOUT_LIST_STATES; state++)
    {
        if (!loadout_list_repairable(state))
        {
            broken_list(state);
            const char *start = state == LOADOUT_LIST_WHOLE ? "list=whole\nrepaired=0\n" : "list=broken\nrepaired=0\ngames=7\n";
            expect_repair(words[state], 0, 0, start, words[state], "check;");
            expect_repair(words[state], YES, 0, start, words[state], "check;");
        }
    }

    broken_list(LOADOUT_LIST_WHOLE);
    char text[PARTS_REPAIR_MAX];
    size_t length;
    check("a whole list has no reason", parts_repair(&driver, 0, text, sizeof(text), &length) == 0
                                            && length == strlen("list=whole\nrepaired=0\ngames=7\npartitions=3\n"));
    check("no room", parts_repair(&driver, 0, text, 20, &length) == -ENOSPC && length == 0);

    // An APA-Jail disk, whether its mark tells the area or not; and one that can't be told.
    broken_list(LOADOUT_LIST_REPAIRABLE);
    drive.jail = 1;
    expect_repair("an APA-Jail disk", YES, 0, "list=broken\nrepaired=0\n", "shared with a PC's partitions", "check;jail;");
    drive.jail = -EINVAL;
    expect_repair("an APA-Jail mark without an area", YES, 0, "list=broken\nrepaired=0\n", "shared with a PC's", "check;jail;");
    drive.jail = -EIO;
    expect_repair("a mark that doesn't read", YES, -EIO, "", "", "check;jail;");

    // The driver's errors, and what it finds at its second look.
    broken_list(LOADOUT_LIST_REPAIRABLE);
    drive.check_fails = -ENOMEM;
    expect_repair("no look", YES, -ENOMEM, "", "", "check;");
    broken_list(LOADOUT_LIST_STATES);
    expect_repair("a state it doesn't know", YES, -EIO, "", "", "check;");
    broken_list(LOADOUT_LIST_REPAIRABLE);
    drive.repair_fails = -EIO;
    expect_repair("a write that fails", YES, -EIO, "", "", "check;jail;begin;repair;");
    broken_list(LOADOUT_LIST_REPAIRABLE);
    drive.repair_fails = LOADOUT_HDD_CHANGE_HELD;
    expect_repair("a repair that may still be made", YES, LOADOUT_HDD_CHANGE_HELD, "", "", "check;jail;begin;repair;");
    broken_list(LOADOUT_LIST_REPAIRABLE);
    drive.repair = (struct loadout_hdd_list){LOADOUT_LIST_UNREADABLE, 0, 5, 3, 0, 0, 0, 0, 0};
    expect_repair("a second look that doesn't read", YES, 0, "list=broken\nrepaired=0\ngames=5\n", "can't be read",
                  "check;jail;begin;repair;");
    drive.repair = (struct loadout_hdd_list){LOADOUT_LIST_DAMAGED, 1, 5, 3, 0, 0, 0, 0, 0};
    expect_repair("a repair that didn't end it", YES, -EIO, "", "", "check;jail;begin;repair;");
    broken_list(LOADOUT_LIST_REPAIRABLE);
    disk.fails_at = 5;
    expect_repair("a listing that fails after it", YES, -EIO, "", "", "check;jail;begin;repair;open;close;");
    drive.open_fails = 1;
    expect_repair("a listing that doesn't open after it", YES, -EMFILE, "", "", "check;jail;begin;repair;open;");

    // The words: one plain line each, and none of the disk's own terms.
    static const char *const terms[] = {"APA", "header", "sector", "__mbr", "journal", "|"};
    for (unsigned state = 0; state <= LOADOUT_LIST_STATES + 2; state++)
    {
        broken_list(state == LOADOUT_LIST_STATES ? LOADOUT_LIST_REPAIRABLE : state > LOADOUT_LIST_STATES ? LOADOUT_LIST_GAP : state);
        drive.jail = state == LOADOUT_LIST_STATES;
        drive.look.games_back = state == LOADOUT_LIST_STATES + 1 ? 4000 : 0; // a gap that hides games, and one with signs
        drive.look.signs = state > LOADOUT_LIST_STATES;
        check("the reason fits", parts_repair(&driver, 0, text, sizeof(text) - 1, &length) == 0);
        text[length] = '\0';
        for (size_t i = 0; i < sizeof(terms) / sizeof(terms[0]); i++)
        {
            check(terms[i], strstr(text, terms[i]) == NULL);
        }
    }
}

int main(void)
{
    test_next();
    test_hole();
    test_entry_from();
    test_jail_room();
    test_round();
    test_used_disk();
    test_sizes();
    test_gaps();
    test_limit();
    test_map_errors();
    test_text();
    test_text_limits();
    test_many();
    test_room();
    test_most();
    test_text_reasons();
    test_make();
    test_make_undone();
    test_remove();
    test_remove_made();
    test_field();
    test_repair();

    if (failures)
    {
        printf("parts: %d failure(s)\n", failures);
        return 1;
    }
    printf("parts: all passed\n");
    return 0;
}
