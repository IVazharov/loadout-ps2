// Tests of games.c's pure part built for the PC: `make -C ps2 test`. LIST_GAMES's page from a partition list in memory.

#include "games.h"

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

// parts.c stamps its progress at each partition; nothing times it here.
void upgrade_progress(void)
{
}

// The disk's partition list; it fails from fails_at on (an index, -1 for never) with fails_with, and the header of
// unreadable can't be read. asked is the partition whose header was asked for last.
static struct
{
    struct parts_entry entries[16];
    int count;
    int next;
    int fails_at;
    int fails_with;
    const char *unreadable;
    char asked[PARTS_NAME_BYTES];
} disk;

// The driver's read of the list (parts_dread): the length of the name, 0 for an empty one.
static int disk_read(void *context, struct parts_entry *entry)
{
    (void)context;
    if (disk.fails_at >= 0 && disk.next >= disk.fails_at)
        return disk.fails_with;
    if (disk.next >= disk.count)
        return 0;
    *entry = disk.entries[disk.next++];
    return (int)strlen(entry->name);
}

// The list from its start.
static struct parts_list *disk_list(void)
{
    static struct parts_list list;
    memset(&list, 0, sizeof(list));
    list.dread = disk_read;
    disk.next = 0;
    return &list;
}

static int disk_header(void *context, const char *name, u8 *out)
{
    (void)context;
    snprintf(disk.asked, sizeof(disk.asked), "%s", name);
    if (disk.unreadable != NULL && strcmp(name, disk.unreadable) == 0)
        return -EIO;
    memset(out, 0, GAMES_HEADER_BYTES);
    out[0] = (u8)name[3];
    return 0;
}

static void disk_put(const char *name, u32 type, int sub)
{
    struct parts_entry *entry = &disk.entries[disk.count++];
    snprintf(entry->name, sizeof(entry->name), "%s", name);
    entry->type = type;
    entry->sub = sub;
    entry->sectors = 0x40000;
}

static void disk_reset(void)
{
    memset(&disk, 0, sizeof(disk));
    disk.fails_at = -1;
    disk_put("__mbr", 1, 0);
    disk_put("PP.SLUS-20062.HDL.GTA", PARTS_TYPE_GAME, 0);
    disk_put("__common", PARTS_TYPE_FILES, 0);
    disk_put("PP.SLES-50330.HDL.MGS", PARTS_TYPE_GAME, 0);
    disk_put("PP.SLES-50330.HDL.MGS", PARTS_TYPE_GAME, 1);
    disk_put("+OPL", PARTS_TYPE_FILES, 0);
    disk_put("PP.SCUS-97102.HDL.GT3", PARTS_TYPE_GAME, 0);
}

static u8 out[8 * GAMES_ENTRY_BYTES];

int main(void)
{
    u32 total = 99, count = 99;

    // The whole list: the games, in order, with their headers.
    disk_reset();
    expect_status("the whole list", games_page(disk_list(), disk_header, NULL, 0, 8, out, &total, &count), 0);
    check("three games", total == 3 && count == 3);
    check("in order", strcmp((const char *)out, "PP.SLUS-20062.HDL.GTA") == 0
                          && strcmp((const char *)out + 2 * GAMES_ENTRY_BYTES, "PP.SCUS-97102.HDL.GT3") == 0);
    check("with its header", out[GAMES_NAME_BYTES] == 'S' && out[GAMES_ENTRY_FLAGS] == 0);

    // A page from the second game, of one.
    disk_reset();
    expect_status("a page", games_page(disk_list(), disk_header, NULL, 1, 1, out, &total, &count), 0);
    check("a page: one of three", total == 3 && count == 1 && strcmp((const char *)out, "PP.SLES-50330.HDL.MGS") == 0);

    // A header that can't be read is listed, as zeros with the flag.
    disk_reset();
    disk.unreadable = "PP.SLES-50330.HDL.MGS";
    expect_status("an unreadable header", games_page(disk_list(), disk_header, NULL, 0, 8, out, &total, &count), 0);
    check("an unreadable header: still listed", count == 3 && out[GAMES_ENTRY_BYTES + GAMES_ENTRY_FLAGS] == GAMES_FLAG_UNREADABLE);
    check("an unreadable header: zeros", out[GAMES_ENTRY_BYTES + GAMES_NAME_BYTES] == 0);

    // The disk's driver fails in the middle of the list: that is the page's status, never the list's end.
    disk_reset();
    disk.fails_at = 3;
    disk.fails_with = -EIO;
    expect_status("a list that fails part-way", games_page(disk_list(), disk_header, NULL, 0, 8, out, &total, &count), -EIO);
    disk_reset();
    disk.fails_at = 0;
    disk.fails_with = -ENODEV;
    expect_status("a list that fails at once", games_page(disk_list(), disk_header, NULL, 0, 8, out, &total, &count), -ENODEV);

    // A partition with an empty name, whose name the driver gives as 0 as it does the list's end, is no end of it; a game
    // without a name, which no command could name, is passed over.
    disk_reset();
    disk.entries[2].name[0] = '\0';
    disk.entries[3].name[0] = '\0';
    expect_status("nameless partitions", games_page(disk_list(), disk_header, NULL, 0, 8, out, &total, &count), 0);
    check("nameless partitions: the games after them", total == 2 && count == 2
                                                           && strcmp((const char *)out + GAMES_ENTRY_BYTES, "PP.SCUS-97102.HDL.GT3") == 0);
    expect_status("a game after a nameless partition", games_find_name(disk_list(), "PP.SCUS-97102.HDL.GT3"), 0);
    expect_status("a new game's name taken after a nameless partition", games_check_list(disk_list(), "PP.SCUS-97102.HDL.GT3", "SLUS-1"),
                  -EEXIST);
    char names[4][PARTS_NAME_BYTES];
    expect_status("a disc's games after a nameless partition", games_of_disc(disk_list(), "SCUS-97102", names, 4), 1);

    // A name opens the partition it says: the disk's driver skips the spaces before one and ends it at a ',', so a game
    // listed with either, as a PS2 program that renames it can make one, is refused, never another partition opened in its place.
    static const char *const inexact[] = {" PP.SLUS-20062.HDL.GTA", "  PP.SLUS-20062.HDL.GTA", "PP.SLUS-20062.HDL.GTA,x",
                                          "PP.SLUS-20062.HDL.GTA,"};
    for (size_t i = 0; i < sizeof(inexact) / sizeof(inexact[0]); i++)
    {
        char what[80];
        disk_reset();
        disk_put(inexact[i], PARTS_TYPE_GAME, 0);
        snprintf(what, sizeof(what), "\"%s\" is refused", inexact[i]);
        expect_status(what, games_find_name(disk_list(), inexact[i]), -EINVAL);
        check("refused before the list is read", disk.next == 0);
        expect_status("listed all the same", games_page(disk_list(), disk_header, NULL, 3, 1, out, &total, &count), 0);
        check("listed as one whose header can't be read", total == 4 && count == 1 && strcmp((const char *)out, inexact[i]) == 0
                                                               && out[GAMES_ENTRY_FLAGS] == GAMES_FLAG_UNREADABLE
                                                               && out[GAMES_NAME_BYTES] == 0);
        check("no header asked for", disk.asked[0] == '\0');
        expect_status("not among its disc's games", games_of_disc(disk_list(), "SLUS-20062", names, 4), 1);
        check("not among its disc's games: the other one", strcmp(names[0], "PP.SLUS-20062.HDL.GTA") == 0);
    }
    expect_status("no name", games_find_name(disk_list(), ""), -EINVAL);

    // By name: the main partition of a game alone, byte for byte.
    disk_reset();
    expect_status("a game's name", games_find_name(disk_list(), "PP.SLES-50330.HDL.MGS"), 0);
    expect_status("a name in another case", games_find_name(disk_list(), "PP.SLES-50330.HDL.mgs"), -ENOENT);
    expect_status("no game's name", games_find_name(disk_list(), "+OPL"), -ENOENT);
    expect_status("a name with a space after it is another", games_find_name(disk_list(), "PP.SLES-50330.HDL.MGS "), -ENOENT);

    // A new game's name and its disc ID, taken by any partition's name and by any game of the disc.
    expect_status("a new game", games_check_list(disk_list(), "PP.SLUS-20946.HDL.NEW", "SLUS-20946"), 0);
    expect_status("a name taken by another kind", games_check_list(disk_list(), "+OPL", "SLUS-20946"), -EEXIST);
    expect_status("a disc on the disk", games_check_list(disk_list(), "PP.SLUS-20062.HDL.OTHER", "SLUS-20062"), -EEXIST);
    expect_status("one game of a disc, not its pieces", games_of_disc(disk_list(), "SLES-50330", names, 4), 1);
    expect_status("none of a disc", games_of_disc(disk_list(), "SLES-5033", names, 4), 0);

    // More games of a disc than there is room for: as many as fit, and nothing written past them.
    disk_reset();
    disk_put("PP.SLES-50330.HDL.MGS_2", PARTS_TYPE_GAME, 0);
    disk_put("PP.SLES-50330.HDL.MGS_3", PARTS_TYPE_GAME, 0);
    memset(names, 0x5A, sizeof(names));
    expect_status("more of a disc than there is room for", games_of_disc(disk_list(), "SLES-50330", names, 2), 2);
    check("more of a disc than there is room for: the first ones", strcmp(names[0], "PP.SLES-50330.HDL.MGS") == 0
                                                                       && strcmp(names[1], "PP.SLES-50330.HDL.MGS_2") == 0);
    check("more of a disc than there is room for: nothing past them", names[2][0] == 0x5A);

    // A list that fails part-way is that error for each of them, never "not there": dev.273 took a disk error for the
    // list's end, so a new game could take a name, or a disc ID, a partition after it has.
    disk.fails_at = 3;
    disk.fails_with = -EIO;
    expect_status("a list that fails: by name", games_find_name(disk_list(), "PP.SCUS-97102.HDL.GT3"), -EIO);
    expect_status("a list that fails: a new game", games_check_list(disk_list(), "PP.SLUS-20946.HDL.NEW", "SLUS-20946"), -EIO);
    expect_status("a list that fails: a disc's games", games_of_disc(disk_list(), "SCUS-97102", names, 4), -EIO);

    if (failures)
    {
        printf("games: %d failure(s)\n", failures);
        return 1;
    }
    printf("games: all passed\n");
    return 0;
}
