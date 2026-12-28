// Tests of upgrade.c's way back built for the PC: `make -C ps2 test`.

#include "upgrade.h"

#include "config.h"
#include "modules.h"

#include <errno.h>
#include <limits.h>
#include <stdio.h>
#include <string.h>

static int failures;

static const char *const states[] = {"off", "watching", "starting", "guarding"};

// A run tag as ELF_RUN gives it, all 16 bytes used, so no NUL ends it.
static const char full_tag[UPGRADE_TAG_BYTES] = {'0', '1', '2', '3', '4', '5', '6', '7',
                                                 '8', '9', 'a', 'b', 'c', 'd', 'e', 'f'};
static const char no_tag[UPGRADE_TAG_BYTES] = {0};

static void check(const char *name, int ok)
{
    if (!ok)
    {
        printf("FAIL %s\n", name);
        failures++;
    }
}

static void expect_state(const char *name, enum upgrade_way_back got, enum upgrade_way_back expected)
{
    if (got != expected)
    {
        printf("FAIL %s: %s, expected %s\n", name, (unsigned)got <= 3 ? states[got] : "?", states[expected]);
        failures++;
    }
}

static void expect_first(const char *tag, const char *start_path, enum upgrade_way_back expected)
{
    char name[400];
    snprintf(name, sizeof(name), "first, %s tag, %s", tag == NULL ? "no" : tag[0] ? "a" : "an empty",
             start_path ? start_path : "(null)");
    expect_state(name, upgrade_way_back_first(tag, start_path), expected);
}

// Each place Loadout Bay can be saved and started from, as its launcher gives argv[0].
static const char *const places[] = {
    "hdd0:+OPL:pfs0:APPS/Loadout-Bay/loadout-bay.elf",  // OPL's Apps tab
    "hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf",  // ps2sdk's loader, as the way back and exit= start it
    "hdd0:__commonpfs0:/loadout-bay.elf",               // wLaunchELF
    "mc0:/APPS/loadout-bay.elf",
    "MC1:/BOOT/LOADOUT.ELF",
    "mass:/loadout-bay.elf",
    "mass0:/APPS/loadout-bay.elf",
    "host:loadout-bay.elf",                             // PCSX2
    "host:C:\\repos\\loadout\\ps2\\loadout-bay.elf",
};

// The way back watches a copy with a run tag started from one of those places, and nothing else.
static void test_first(void)
{
    for (size_t i = 0; i < sizeof(places) / sizeof(places[0]); i++)
    {
        expect_first(full_tag, places[i], UPGRADE_WAY_BACK_WATCHING);
        expect_first("a", places[i], UPGRADE_WAY_BACK_WATCHING);
        // A launcher started it: no tag.
        expect_first(no_tag, places[i], UPGRADE_WAY_BACK_OFF);
        expect_first(NULL, places[i], UPGRADE_WAY_BACK_OFF);
    }

    // No file to start, or not a place it could be read from without harm: a disc, a partition read raw, a mounted
    // partition's path (whatever is mounted there then), the BIOS.
    expect_first(full_tag, "", UPGRADE_WAY_BACK_OFF);
    expect_first(full_tag, NULL, UPGRADE_WAY_BACK_OFF);
    expect_first(full_tag, "cdrom0:\\LOADOUT.ELF;1", UPGRADE_WAY_BACK_OFF);
    expect_first(full_tag, "hdd0:+OPL", UPGRADE_WAY_BACK_OFF);
    expect_first(full_tag, "hdd0:+OPL:pfs0:", UPGRADE_WAY_BACK_OFF);
    expect_first(full_tag, "HDD0:+OPL:pfs0:APPS/Loadout-Bay/loadout-bay.elf", UPGRADE_WAY_BACK_OFF);
    expect_first(full_tag, "pfs0:/APPS/Loadout-Bay/loadout-bay.elf", UPGRADE_WAY_BACK_OFF);
    expect_first(full_tag, "rom0:OSDSYS", UPGRADE_WAY_BACK_OFF);
    expect_first(full_tag, "massive:/loadout-bay.elf", UPGRADE_WAY_BACK_OFF);
    expect_first(full_tag, "hostile:/loadout-bay.elf", UPGRADE_WAY_BACK_OFF);
    expect_first(full_tag, "mcx:/loadout-bay.elf", UPGRADE_WAY_BACK_OFF);
}

// Where the saved copy is read: as the copy starts, but from a memory card, whose read would hold the network up.
static void test_early(void)
{
    static const int early[] = {1, 1, 1, 0, 0, 1, 1, 1, 1}; // places[]: the disk's three, the cards, the stick, host:
    for (size_t i = 0; i < sizeof(places) / sizeof(places[0]); i++)
    {
        char name[400];
        snprintf(name, sizeof(name), "%s read %s", places[i], early[i] ? "as the copy starts" : "only when it starts it");
        check(name, upgrade_way_back_early(places[i]) == early[i]);
    }

    // No place the way back starts from, or a memory card in any case: nothing read as the copy starts.
    static const char *const none[] = {"", "cdrom0:\\LOADOUT.ELF;1", "hdd0:+OPL", "pfs0:/APPS/Loadout-Bay/loadout-bay.elf",
                                       "rom0:OSDSYS", "massive:/loadout-bay.elf", "mcx:/loadout-bay.elf", "Mc0:/x.elf",
                                       "HDD0:+OPL:pfs0:APPS/x.elf"};
    for (size_t i = 0; i < sizeof(none) / sizeof(none[0]); i++)
    {
        char name[400];
        snprintf(name, sizeof(name), "%s not read as the copy starts", none[i]);
        check(name, upgrade_way_back_early(none[i]) == 0);
    }

    check("no path not read", upgrade_way_back_early(NULL) == 0);
}

// main.c's load_modules: the groups in modules_order's order, and the saved copy's read where upgrade_way_back_read_after
// puts it, as the steps it takes.
static void expect_read_point(const char *path, const char *expected)
{
    static const char *const groups[MODULES_GROUPS] = {"cards", "usb", "network", "disk"};
    enum modules_group order[MODULES_GROUPS];
    modules_order(path, order);
    int after = upgrade_way_back_read_after(path);
    char steps[80] = "";
    if (after == UPGRADE_READ_FIRST)
    {
        strcat(steps, " read");
    }

    for (int i = 0; i < MODULES_GROUPS; i++)
    {
        strcat(steps, " ");
        strcat(steps, (unsigned)order[i] < MODULES_GROUPS ? groups[order[i]] : "?");
        if ((int)order[i] == after)
        {
            strcat(steps, " read");
        }
    }

    if (strcmp(steps + 1, expected) != 0 || (after != UPGRADE_READ_LATER) != upgrade_way_back_early(path))
    {
        printf("FAIL %s loads and reads as \"%s\" (%d), expected \"%s\"\n", path ? path : "(null)", steps + 1, after, expected);
        failures++;
    }
}

// The saved copy is read right after the group of modules that holds its file's device, whatever the groups' order, so
// a driver of a later group that fails or never returns from its start can't keep it unread: from the stick before the
// network's and the hard disk's; from the hard disk before the stick's; before them all from PCSX2's host:, which needs
// none; never as the copy starts from a memory card or a place the way back doesn't start from.
static void test_read_point(void)
{
    static const char *const expected[] = {
        "cards network disk read usb", "cards network disk read usb", "cards network disk read usb", // the hard disk's three
        "cards network disk usb", "cards network disk usb",                                         // the memory cards
        "cards usb read network disk", "cards usb read network disk",                               // the stick
        "read cards network disk usb", "read cards network disk usb",                               // host:
    };
    for (size_t i = 0; i < sizeof(places) / sizeof(places[0]); i++)
    {
        expect_read_point(places[i], expected[i]);
    }

    expect_read_point("hdd0:__common:pfs:/loadout-bay.elf", "cards network disk read usb");
    expect_read_point("MASS0:/BOOT/LOADOUT.ELF", "cards usb read network disk");
    expect_read_point("mass1:/loadout-bay.elf", "cards usb read network disk");
    expect_read_point("HOST:loadout-bay.elf", "read cards network disk usb");
    static const char *const none[] = {"", "cdrom0:\\LOADOUT.ELF;1", "hdd0:+OPL", "pfs0:/APPS/Loadout-Bay/loadout-bay.elf",
                                       "rom0:OSDSYS", "massive:/loadout-bay.elf", "mcx:/loadout-bay.elf", "hostile:/x.elf",
                                       "HDD0:+OPL:pfs0:APPS/x.elf", NULL};
    for (size_t i = 0; i < sizeof(none) / sizeof(none[0]); i++)
    {
        expect_read_point(none[i], "cards network disk usb");
    }
}

// The time runs from the copy's start while watching; the watchdog's from a request's start while guarding.
static void test_after(void)
{
    static const unsigned before[] = {0, 1, 90, 95, UPGRADE_WAY_BACK_SECONDS - 1};
    static const unsigned after[] = {UPGRADE_WAY_BACK_SECONDS, UPGRADE_WAY_BACK_SECONDS + 1, 3600, UINT_MAX};
    static const unsigned open_before[] = {0, 1, 300, UPGRADE_WAY_BACK_SECONDS, UPGRADE_WATCHDOG_SECONDS - 1};
    static const unsigned open_after[] = {UPGRADE_WATCHDOG_SECONDS, UPGRADE_WATCHDOG_SECONDS + 1, 86400, UINT_MAX};
    check("the way back waits 3 minutes", UPGRADE_WAY_BACK_SECONDS == 180);
    check("the watchdog waits 10 minutes", UPGRADE_WATCHDOG_SECONDS == 600);
    check("starting waits at most 3 minutes", UPGRADE_WAY_BACK_START_SECONDS == 180);
    // The longest step no handler can stamp, a card's format, one call of the BIOS's card driver that Loadout waits 5
    // minutes for (CardFormatTimeout), ends well before the watchdog's time.
    check("the watchdog outwaits the longest step", 5 * 60 * 2 <= UPGRADE_WATCHDOG_SECONDS);
    for (size_t i = 0; i < sizeof(before) / sizeof(before[0]); i++)
    {
        expect_state("watching before the time", upgrade_way_back_after(UPGRADE_WAY_BACK_WATCHING, before[i], 0),
                     UPGRADE_WAY_BACK_WATCHING);
        expect_state("off before the time", upgrade_way_back_after(UPGRADE_WAY_BACK_OFF, before[i], 0), UPGRADE_WAY_BACK_OFF);
        expect_state("starting before the time", upgrade_way_back_after(UPGRADE_WAY_BACK_STARTING, before[i], 0),
                     UPGRADE_WAY_BACK_STARTING);
        expect_state("guarding before the time", upgrade_way_back_after(UPGRADE_WAY_BACK_GUARDING, before[i], 0),
                     UPGRADE_WAY_BACK_GUARDING);
    }

    for (size_t i = 0; i < sizeof(after) / sizeof(after[0]); i++)
    {
        expect_state("watching at the time", upgrade_way_back_after(UPGRADE_WAY_BACK_WATCHING, after[i], 0),
                     UPGRADE_WAY_BACK_STARTING);
        // Turned off for good: no reset however long the copy runs, nor however long a request is open.
        expect_state("off at the time", upgrade_way_back_after(UPGRADE_WAY_BACK_OFF, after[i], 0), UPGRADE_WAY_BACK_OFF);
        expect_state("off with a request open", upgrade_way_back_after(UPGRADE_WAY_BACK_OFF, after[i], after[i]),
                     UPGRADE_WAY_BACK_OFF);
        expect_state("starting at the time", upgrade_way_back_after(UPGRADE_WAY_BACK_STARTING, after[i], 0),
                     UPGRADE_WAY_BACK_STARTING);
        // Greeted: the copy's own time doesn't count any more, only a request's.
        expect_state("guarding at the time", upgrade_way_back_after(UPGRADE_WAY_BACK_GUARDING, after[i], 0),
                     UPGRADE_WAY_BACK_GUARDING);
    }

    for (size_t i = 0; i < sizeof(open_before) / sizeof(open_before[0]); i++)
    {
        expect_state("a request open before the watchdog's time",
                     upgrade_way_back_after(UPGRADE_WAY_BACK_GUARDING, 5000, open_before[i]), UPGRADE_WAY_BACK_GUARDING);
        // Not greeted: no request is served, and a request's time counts for nothing.
        expect_state("watching with a request open", upgrade_way_back_after(UPGRADE_WAY_BACK_WATCHING, 10, open_before[i]),
                     UPGRADE_WAY_BACK_WATCHING);
    }

    for (size_t i = 0; i < sizeof(open_after) / sizeof(open_after[0]); i++)
    {
        expect_state("a request open at the watchdog's time",
                     upgrade_way_back_after(UPGRADE_WAY_BACK_GUARDING, 5000, open_after[i]), UPGRADE_WAY_BACK_STARTING);
        expect_state("watching with a request open that long",
                     upgrade_way_back_after(UPGRADE_WAY_BACK_WATCHING, 10, open_after[i]), UPGRADE_WAY_BACK_WATCHING);
        expect_state("starting with a request open that long",
                     upgrade_way_back_after(UPGRADE_WAY_BACK_STARTING, 10, open_after[i]), UPGRADE_WAY_BACK_STARTING);
    }
}

// A greeting turns a watching way back to guarding with its saved copy held, else off; one that comes while it starts
// the saved copy is refused, but only for UPGRADE_WAY_BACK_START_SECONDS.
static void test_greeted(void)
{
    static const unsigned within[] = {0, 1, 60, UPGRADE_WAY_BACK_START_SECONDS - 1};
    static const unsigned past[] = {UPGRADE_WAY_BACK_START_SECONDS, UPGRADE_WAY_BACK_START_SECONDS + 1, 3600, UINT_MAX};
    for (int held = 0; held < 2; held++)
    {
        expect_state(held ? "greeted while watching, the copy held" : "greeted while watching, no copy held",
                     upgrade_way_back_greeted(UPGRADE_WAY_BACK_WATCHING, held, 0),
                     held ? UPGRADE_WAY_BACK_GUARDING : UPGRADE_WAY_BACK_OFF);
        expect_state("greeted when off", upgrade_way_back_greeted(UPGRADE_WAY_BACK_OFF, held, 0), UPGRADE_WAY_BACK_OFF);
        expect_state("greeted again while guarding", upgrade_way_back_greeted(UPGRADE_WAY_BACK_GUARDING, held, 0),
                     UPGRADE_WAY_BACK_GUARDING);
        for (size_t i = 0; i < sizeof(within) / sizeof(within[0]); i++)
        {
            expect_state("greeted while starting", upgrade_way_back_greeted(UPGRADE_WAY_BACK_STARTING, held, within[i]),
                         UPGRADE_WAY_BACK_STARTING);
        }

        for (size_t i = 0; i < sizeof(past) / sizeof(past[0]); i++)
        {
            expect_state("greeted when starting took too long",
                         upgrade_way_back_greeted(UPGRADE_WAY_BACK_STARTING, held, past[i]), UPGRADE_WAY_BACK_OFF);
        }
    }

    // ELF_SAVE saved the copy, or the user exits: off for good from every state but starting, which waits as above.
    expect_state("ended while watching", upgrade_way_back_ended(UPGRADE_WAY_BACK_WATCHING, 0), UPGRADE_WAY_BACK_OFF);
    expect_state("ended while guarding", upgrade_way_back_ended(UPGRADE_WAY_BACK_GUARDING, 0), UPGRADE_WAY_BACK_OFF);
    expect_state("ended when off", upgrade_way_back_ended(UPGRADE_WAY_BACK_OFF, 0), UPGRADE_WAY_BACK_OFF);
    for (size_t i = 0; i < sizeof(within) / sizeof(within[0]); i++)
    {
        expect_state("ended while starting", upgrade_way_back_ended(UPGRADE_WAY_BACK_STARTING, within[i]),
                     UPGRADE_WAY_BACK_STARTING);
        // The saved copy is ready: it starts, unless the time is up.
        expect_state("ready in time", upgrade_way_back_ready(UPGRADE_WAY_BACK_STARTING, within[i]),
                     UPGRADE_WAY_BACK_STARTING);
    }

    for (size_t i = 0; i < sizeof(past) / sizeof(past[0]); i++)
    {
        expect_state("ended when starting took too long", upgrade_way_back_ended(UPGRADE_WAY_BACK_STARTING, past[i]),
                     UPGRADE_WAY_BACK_OFF);
        expect_state("ready too late", upgrade_way_back_ready(UPGRADE_WAY_BACK_STARTING, past[i]), UPGRADE_WAY_BACK_OFF);
    }

    // A greeting past the time turned it off while the copy was read: the read starts nothing.
    expect_state("ready when turned off meanwhile", upgrade_way_back_ready(UPGRADE_WAY_BACK_OFF, 0), UPGRADE_WAY_BACK_OFF);
}

// A request's open time from its one-word mark: its start's seconds plus 1, 0 for none.
static void test_request_seconds(void)
{
    check("no request open", upgrade_request_seconds(0, 5000) == 0);
    check("no request open at the start", upgrade_request_seconds(0, 0) == 0);
    check("a request just begun", upgrade_request_seconds(5001, 5000) == 0);
    check("a request begun at the copy's start", upgrade_request_seconds(1, 0) == 0);
    check("open a second", upgrade_request_seconds(5001, 5001) == 1);
    check("open 10 minutes", upgrade_request_seconds(1, 600) == 600);
    check("open the watchdog's time", upgrade_request_seconds(4401, 5000) == 600);
    // A mark from later than now (a clock that went back) is no time open, never a huge one.
    check("a mark later than now", upgrade_request_seconds(6000, 5000) == 0);
    check("the clock's end", upgrade_request_seconds(1, UINT_MAX - 1) == UINT_MAX - 1);
}

// A request's progress (upgrade_progress): each stamp moves its mark to now, so the watchdog times the time since the last
// one, not the request's length; a stamp with no request open, as between requests, opens none.
static void test_request_stamp(void)
{
    check("a stamp with no request open opens none", upgrade_request_stamp(0, 5000) == 0);
    check("a stamp at the copy's start with none open", upgrade_request_stamp(0, 0) == 0);
    check("a stamp moves the mark to now", upgrade_request_stamp(1001, 5000) == 5001);
    check("a stamp in the request's own second", upgrade_request_stamp(5001, 5000) == 5001);
    check("a stamp at the copy's start", upgrade_request_stamp(1, 0) == 1);
    check("no time since a stamp", upgrade_request_seconds(upgrade_request_stamp(1001, 5000), 5000) == 0);
    check("9 minutes 59 since a stamp", upgrade_request_seconds(upgrade_request_stamp(1001, 5000), 5599) == 599);
    check("10 minutes since a stamp", upgrade_request_seconds(upgrade_request_stamp(1001, 5000), 5600) == 600);
    check("a stamp near the clock's end", upgrade_request_stamp(1, UINT_MAX - 1) == UINT_MAX);
}

static void expect_place(const char *path, int status, const char *partition, const char *device, const char *file)
{
    struct upgrade_start start;
    memset(&start, 0x55, sizeof(start));
    int got = upgrade_start_place(path, &start);
    if (got != status || (status == 0 && (strcmp(start.partition, partition) != 0 || strcmp(start.device, device) != 0
                                          || strcmp(start.file, file) != 0)))
    {
        printf("FAIL start place %s: %d \"%.40s\" \"%.48s\" \"%.80s\", expected %d \"%s\" \"%s\" \"%s\"\n",
               path ? path : "(null)", got, start.partition, start.device, start.file, status, partition, device, file);
        failures++;
    }
}

// What the way back reads for each place, and the argv[0] the copy it starts gets: the same place, in a form that a
// later start reads the same way (its loadout-bay.cfg beside it, its own update's file, exit=).
static void test_start_place(void)
{
    expect_place("hdd0:+OPL:pfs0:APPS/Loadout-Bay/loadout-bay.elf", 0, "+OPL", "hdd0:+OPL:",
                 "pfs:/APPS/Loadout-Bay/loadout-bay.elf");
    expect_place("hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf", 0, "+OPL", "hdd0:+OPL:",
                 "pfs:/APPS/Loadout-Bay/loadout-bay.elf");
    expect_place("hdd0:__commonpfs0:/loadout-bay.elf", 0, "__common", "hdd0:__common:", "pfs:/loadout-bay.elf");
    expect_place("hdd0:__common:pfs:/loadout-bay.elf", 0, "__common", "hdd0:__common:", "pfs:/loadout-bay.elf");
    expect_place("mc0:/APPS/loadout-bay.elf", 0, "", "", "mc0:/APPS/loadout-bay.elf");
    expect_place("MC1:/BOOT/LOADOUT.ELF", 0, "", "", "MC1:/BOOT/LOADOUT.ELF");
    expect_place("mass:/loadout-bay.elf", 0, "", "", "mass:/loadout-bay.elf");
    expect_place("host:C:\\repos\\loadout\\ps2\\loadout-bay.elf", 0, "", "", "host:C:\\repos\\loadout\\ps2\\loadout-bay.elf");
    // exit= may name other places, which start as before.
    expect_place("rom0:OSDSYS", 0, "", "", "rom0:OSDSYS");
    // Nothing, a partition read raw, a partition with no file.
    expect_place("", -EINVAL, "", "", "");
    expect_place(NULL, -EINVAL, "", "", "");
    expect_place("hdd0:+OPL", -EINVAL, "", "", "");
    expect_place("hdd0:+OPL:pfs0:", -EINVAL, "", "", "");
    expect_place("HDD0:+OPL:pfs0:APPS/x.elf", -EINVAL, "", "", "");
    char longest[UPGRADE_PATH_BYTES + 8 + 1];
    memset(longest, 'a', sizeof(longest) - 1);
    memcpy(longest, "mc0:/", 5);
    longest[sizeof(longest) - 1] = '\0';
    expect_place(longest, -EINVAL, "", "", "");
    longest[sizeof(longest) - 2] = '\0';
    expect_place(longest, 0, "", "", longest);

    // The started copy's argv[0] (ps2sdk's loader puts the device before the file) is read the same way again, and as
    // the same partition and file by config.c, which finds loadout-bay.cfg beside it.
    for (size_t i = 0; i < sizeof(places) / sizeof(places[0]); i++)
    {
        struct upgrade_start start, again;
        char argv0[sizeof(start.device) + sizeof(start.file)];
        int status = upgrade_start_place(places[i], &start);
        snprintf(argv0, sizeof(argv0), "%s%s", start.device, start.file);
        int again_status = upgrade_start_place(argv0, &again);
        char name[1024];
        snprintf(name, sizeof(name), "%s starts again as %s, the same place", places[i], argv0);
        check(name, status == 0 && again_status == 0 && strcmp(start.partition, again.partition) == 0
                        && strcmp(start.file, again.file) == 0 && strcmp(start.device, again.device) == 0);
        char partition[40], inner[UPGRADE_PATH_BYTES], partition_again[40], inner_again[UPGRADE_PATH_BYTES];
        int split = config_split_hdd_path(places[i], partition, sizeof(partition), inner, sizeof(inner));
        int split_again = config_split_hdd_path(argv0, partition_again, sizeof(partition_again), inner_again, sizeof(inner_again));
        snprintf(name, sizeof(name), "%s and %s, the same partition and file for config.c", places[i], argv0);
        check(name, split == split_again && (!split || (strcmp(partition, partition_again) == 0 && strcmp(inner, inner_again) == 0)));
        snprintf(name, sizeof(name), "%s and %s, the same stick or not for the modules' order", places[i], argv0);
        check(name, modules_from_stick(places[i]) == modules_from_stick(argv0));
        // Its argv[0] fits ps2sdk's loader's 256 bytes, or the loader returns before its reset.
        snprintf(name, sizeof(name), "%s fits ps2sdk's arguments", argv0);
        check(name, strlen(argv0) < 256);
    }
}

// Whole runs, through upgrade_init's reading of argv as main gives it.
static void test_runs(void)
{
    // Loadout's update: ELF_RUN starts the new copy with the running copy's argv[0] and the tag; the copy reads the saved
    // one as it starts (the hard disk), Loadout greets it within about 100 seconds of the ELF_RUN, and from then on the
    // watchdog times each request, short ones, until ELF_SAVE saves it: off for good then, however long a request is open.
    char *update[] = {"hdd0:+OPL:pfs0:APPS/Loadout-Bay/loadout-bay.elf", "--run-tag=8d2f6a0c41e9b7d3"};
    upgrade_init(2, update);
    check("ELF_RUN's tag is read", memcmp(upgrade_tag(), "8d2f6a0c41e9b7d3", UPGRADE_TAG_BYTES) == 0);
    enum upgrade_way_back state = upgrade_way_back_first(upgrade_tag(), upgrade_start_path());
    expect_state("an updated copy at its start", state, UPGRADE_WAY_BACK_WATCHING);
    int held = upgrade_way_back_early(upgrade_start_path());
    check("an updated copy reads the saved one as it starts", held);
    for (unsigned seconds = 1; seconds < 100; seconds++)
    {
        state = upgrade_way_back_after(state, seconds, 0);
    }

    expect_state("an updated copy not greeted yet", state, UPGRADE_WAY_BACK_WATCHING);
    state = upgrade_way_back_greeted(state, held, 0);
    expect_state("an updated copy Loadout greeted", state, UPGRADE_WAY_BACK_GUARDING);
    for (unsigned seconds = 100; seconds < 1000; seconds++)
    {
        // A request every 3 seconds, open up to 2 seconds each.
        unsigned since = seconds % 3 == 0 ? 0 : seconds - seconds % 3 + 1;
        state = upgrade_way_back_after(state, seconds, upgrade_request_seconds(since, seconds));
    }

    expect_state("an updated copy Loadout uses", state, UPGRADE_WAY_BACK_GUARDING);
    state = upgrade_way_back_ended(state, 0);
    for (unsigned seconds = 1000; seconds < 5000; seconds++)
    {
        state = upgrade_way_back_after(state, seconds, upgrade_request_seconds(1001, seconds));
    }

    expect_state("an updated copy ELF_SAVE saved, a request open an hour", state, UPGRADE_WAY_BACK_OFF);

    // The same copy greeted, its stick's driver then hanging in a request: the watchdog starts the saved copy once that
    // request has been open 10 minutes.
    state = upgrade_way_back_greeted(UPGRADE_WAY_BACK_WATCHING, held, 0);
    unsigned seconds = 200;
    unsigned since = 0;
    while (state == UPGRADE_WAY_BACK_GUARDING && seconds < 100000)
    {
        seconds++;
        since = since != 0 ? since : seconds == 250 ? seconds + 1 : 0;
        state = upgrade_way_back_after(state, seconds, upgrade_request_seconds(since, seconds));
    }

    expect_state("a copy whose request hangs", state, UPGRADE_WAY_BACK_STARTING);
    check("a copy whose request hangs starts the saved one at 10 minutes", seconds == 250 + UPGRADE_WATCHDOG_SECONDS);
    // Its copy is held, so it starts at once; a greeting meanwhile is refused.
    expect_state("the held copy starts", upgrade_way_back_ready(state, 0), UPGRADE_WAY_BACK_STARTING);
    expect_state("a greeting as it starts", upgrade_way_back_greeted(state, held, 0), UPGRADE_WAY_BACK_STARTING);

    // A request whose work legitimately runs long, such as the delete of a folder of many files on a slow stick or
    // INSTALL_END's check of a big game, stamps its progress at each step: two hours with a stamp every 30 seconds
    // aren't cut. Once its stamps stop, as in a driver call that never returns, the watchdog starts the saved copy 10
    // minutes after the last one.
    state = upgrade_way_back_greeted(UPGRADE_WAY_BACK_WATCHING, held, 0);
    seconds = 300;
    since = seconds + 1;
    unsigned last_stamp = seconds;
    while (state == UPGRADE_WAY_BACK_GUARDING && seconds < 100000)
    {
        seconds++;
        if (seconds <= 300 + 7200 && seconds % 30 == 0)
        {
            since = upgrade_request_stamp(since, seconds);
            last_stamp = seconds;
        }

        state = upgrade_way_back_after(state, seconds, upgrade_request_seconds(since, seconds));
    }

    expect_state("a long request whose stamps stop", state, UPGRADE_WAY_BACK_STARTING);
    check("a long request that stamps its progress isn't cut in two hours", last_stamp == 300 + 7200);
    check("a long request whose stamps stop starts the saved copy 10 minutes after the last",
          seconds == last_stamp + UPGRADE_WATCHDOG_SECONDS);

    // A stamp between requests, as the rest of an install's check gives after its connection ended, opens no request:
    // an hour later the copy is still guarded, not started.
    state = upgrade_way_back_greeted(UPGRADE_WAY_BACK_WATCHING, held, 0);
    since = upgrade_request_stamp(0, 10000);
    for (seconds = 10000; seconds < 13600 && state == UPGRADE_WAY_BACK_GUARDING; seconds++)
    {
        state = upgrade_way_back_after(state, seconds, upgrade_request_seconds(since, seconds));
    }

    expect_state("an hour after a stamp with no request open", state, UPGRADE_WAY_BACK_GUARDING);

    // A test ELF whose driver never returns: nobody greets it, and at 3 minutes it starts the saved copy, from the hard
    // disk as from the stick or host:.
    char *test[] = {"mass:/loadout-bay.elf", "--run-tag=t1"};
    upgrade_init(2, test);
    state = upgrade_way_back_first(upgrade_tag(), upgrade_start_path());
    check("a test copy from the stick reads the saved one as it starts", upgrade_way_back_early(upgrade_start_path()));
    seconds = 0;
    while (state == UPGRADE_WAY_BACK_WATCHING && seconds < 100000)
    {
        seconds++;
        state = upgrade_way_back_after(state, seconds, 0);
    }

    expect_state("a copy nobody greets", state, UPGRADE_WAY_BACK_STARTING);
    check("a copy nobody greets starts the saved copy at 3 minutes", seconds == UPGRADE_WAY_BACK_SECONDS);
    expect_state("a greeting while it starts the saved copy", upgrade_way_back_greeted(state, 1, 0), UPGRADE_WAY_BACK_STARTING);

    // A Bay saved on a memory card: its copy is read only at the 3 minutes, so a greeting turns the way back off (no
    // watchdog); with none, it reads, a greeting meanwhile refused, and starts once read.
    char *card[] = {"mc0:/APPS/loadout-bay.elf", "--run-tag=t2"};
    upgrade_init(2, card);
    held = upgrade_way_back_early(upgrade_start_path());
    check("a card's copy isn't read as the copy starts", !held);
    state = upgrade_way_back_first(upgrade_tag(), upgrade_start_path());
    expect_state("a card's copy greeted", upgrade_way_back_greeted(state, held, 0), UPGRADE_WAY_BACK_OFF);
    state = upgrade_way_back_after(state, UPGRADE_WAY_BACK_SECONDS, 0);
    expect_state("a card's copy nobody greets", state, UPGRADE_WAY_BACK_STARTING);
    expect_state("a greeting 15 seconds into the card's read", upgrade_way_back_greeted(state, held, 15),
                 UPGRADE_WAY_BACK_STARTING);
    expect_state("the card's copy read in 20 seconds", upgrade_way_back_ready(state, 20), UPGRADE_WAY_BACK_STARTING);

    // The card's read never ends (a driver keeps the IOP busy): past UPGRADE_WAY_BACK_START_SECONDS a greeting, a speed
    // test run, a settings save or Exit works again, and a read that ends after that starts nothing.
    unsigned starting = 0;
    while (state == UPGRADE_WAY_BACK_STARTING && starting < 100000)
    {
        state = upgrade_way_back_greeted(state, held, ++starting);
    }

    expect_state("a greeting once the read took too long", state, UPGRADE_WAY_BACK_OFF);
    check("greetings work again after 3 minutes of starting", starting == UPGRADE_WAY_BACK_START_SECONDS);
    expect_state("the read ends after that", upgrade_way_back_ready(state, starting + 60), UPGRADE_WAY_BACK_OFF);
    expect_state("Exit once the read took too long",
                 upgrade_way_back_ended(UPGRADE_WAY_BACK_STARTING, UPGRADE_WAY_BACK_START_SECONDS), UPGRADE_WAY_BACK_OFF);
    expect_state("nobody greets, the read ends too late",
                 upgrade_way_back_ready(UPGRADE_WAY_BACK_STARTING, UPGRADE_WAY_BACK_START_SECONDS + 5), UPGRADE_WAY_BACK_OFF);

    // The copy the way back starts gets no argument (upgrade_start_file), so no run tag: its own way back is off, and it
    // never starts another.
    struct upgrade_start start;
    upgrade_start_place("hdd0:+OPL:pfs0:APPS/Loadout-Bay/loadout-bay.elf", &start);
    char argv0[sizeof(start.device) + sizeof(start.file)];
    snprintf(argv0, sizeof(argv0), "%s%s", start.device, start.file);
    char *saved[] = {argv0};
    upgrade_init(1, saved);
    check("the saved copy has no tag", memcmp(upgrade_tag(), no_tag, UPGRADE_TAG_BYTES) == 0);
    check("the saved copy's argv[0]", strcmp(upgrade_start_path(), "hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf") == 0);
    expect_state("the saved copy started again", upgrade_way_back_first(upgrade_tag(), upgrade_start_path()), UPGRADE_WAY_BACK_OFF);

    // A launcher's own arguments are no tag.
    char *launched[] = {"mass:/loadout-bay.elf", "-x", "--run-tag", "run-tag=abc"};
    upgrade_init(4, launched);
    expect_state("a copy a launcher started", upgrade_way_back_first(upgrade_tag(), upgrade_start_path()), UPGRADE_WAY_BACK_OFF);
    // An empty tag is none.
    char *empty[] = {"mass:/loadout-bay.elf", "--run-tag="};
    upgrade_init(2, empty);
    expect_state("a copy with an empty tag", upgrade_way_back_first(upgrade_tag(), upgrade_start_path()), UPGRADE_WAY_BACK_OFF);
    // No argv at all.
    upgrade_init(0, NULL);
    expect_state("a copy without argv", upgrade_way_back_first(upgrade_tag(), upgrade_start_path()), UPGRADE_WAY_BACK_OFF);
}

// --- ELF_SAVE's files (upgrade_replace) ---

// A few files by name, each with its cluster chain's first cluster (0 for none) and a tag for its bytes: the new ELF's are
// tag 2.
#define SAVE_FILES 8
#define SAVE_ELF "mass:/APPS/loadout-bay.elf"
static struct
{
    char name[UPGRADE_PATH_BYTES + 16];
    unsigned cluster;
    int tag;
} save_files[SAVE_FILES];
static int save_count;
static int save_changes;
static int save_twin_looks;
static int save_no_room;      // so many writes find no room
static int save_written_tag;  // what a write leaves: 2 the new ELF, anything else not its bytes
static int save_rename_fails; // the rename that fails, the first being 1
static int save_look_fails;
static int save_fits;         // whether the new ELF fits without the .bak, or the error of that look
static int save_part_stays;   // a .part can't be deleted
static unsigned save_next_cluster = 100;

static int save_find(const char *name)
{
    for (int i = 0; i < save_count; i++)
        if (strcmp(save_files[i].name, name) == 0)
            return i;
    return -1;
}

static void save_add(const char *name, int tag)
{
    snprintf(save_files[save_count].name, sizeof(save_files[0].name), "%s", name);
    save_files[save_count].cluster = save_next_cluster++;
    save_files[save_count++].tag = tag;
}

static int save_remove(const char *name)
{
    int i = save_find(name);
    if (i >= 0 && save_part_stays && strcmp(name, SAVE_ELF ".part") == 0)
        return -EIO;
    if (i < 0)
        return -ENOENT;
    save_files[i] = save_files[--save_count];
    save_changes++;
    return 0;
}

static int save_write(const char *name)
{
    save_remove(name);
    save_add(name, save_no_room > 0 ? 9 : save_written_tag);
    save_changes++;
    return save_no_room-- > 0 ? -ENOSPC : 0;
}

static int save_there(const char *name)
{
    return save_look_fails ? -EIO : save_find(name) >= 0;
}

// A .part still there would take the room.
static int save_fits_without(const char *name)
{
    return save_find(name) < 0 || save_find(SAVE_ELF ".part") >= 0 ? 0 : save_fits;
}

static int save_check(const char *name)
{
    int i = save_find(name);
    return i >= 0 && save_files[i].tag == 2 ? 0 : -EIO;
}

static int save_rename(const char *from, const char *to)
{
    int i = save_find(from);
    if (--save_rename_fails == 0)
        return -EIO;
    if (i < 0)
        return -ENOENT;
    if (save_find(to) >= 0)
        return -EEXIST;
    snprintf(save_files[i].name, sizeof(save_files[0].name), "%s", to);
    save_changes++;
    return 0;
}

// paths_twin_busy's rule: a name and the same with or without .part or .bak on one chain.
static int save_twin_busy(const char *name)
{
    save_twin_looks++;
    int i = save_find(name);
    if (i < 0)
        return 0;
    char other[UPGRADE_PATH_BYTES + 16];
    size_t length = strlen(name);
    const char *const suffixes[] = {".part", ".bak"};
    for (int s = 0; s < 2; s++)
    {
        size_t suffix = strlen(suffixes[s]);
        if (length > suffix && strcmp(name + length - suffix, suffixes[s]) == 0)
            snprintf(other, sizeof(other), "%.*s", (int)(length - suffix), name);
        else
            snprintf(other, sizeof(other), "%s%s", name, suffixes[s]);
        int j = save_find(other);
        if (j >= 0 && save_files[j].cluster == save_files[i].cluster)
            return -EBUSY;
    }
    return 0;
}

static const struct upgrade_files stick_files = {save_write, save_check, save_remove, save_rename, save_twin_busy,
                                                 save_there, save_fits_without};
static const struct upgrade_files disk_files = {save_write, save_check, save_remove, save_rename, NULL, save_there,
                                                save_fits_without};

static void save_reset(void)
{
    save_count = 0;
    save_changes = 0;
    save_twin_looks = 0;
    save_no_room = 0;
    save_written_tag = 2;
    save_rename_fails = 0;
    save_look_fails = 0;
    save_fits = 1;
    save_part_stays = 0;
    save_add(SAVE_ELF, 1);
}

// What stands at the ELF's name and at its .bak and .part, by the tag, 0 for nothing: three digits.
static int save_holds(void)
{
    const char *const names[] = {SAVE_ELF, SAVE_ELF ".bak", SAVE_ELF ".part"};
    int holds = 0;
    for (int n = 0; n < 3; n++)
    {
        int i = save_find(names[n]);
        holds = holds * 10 + (i < 0 ? 0 : save_files[i].tag);
    }
    return holds;
}

// The old file goes only for a new one read back right, and comes back where the new one can't take its name.
static void test_save_keeps_the_old(void)
{
    for (int with_bak = 0; with_bak < 2; with_bak++)
    {
        int old = with_bak ? 140 : 100;
        save_reset();
        if (with_bak)
            save_add(SAVE_ELF ".bak", 4);
        save_written_tag = 3;
        check("read back wrong: -EIO", upgrade_replace(&stick_files, SAVE_ELF) == -EIO);
        check("read back wrong: as before", save_holds() == old);

        save_rename_fails = 1;
        save_written_tag = 2;
        check("the old one can't be renamed: -EIO", upgrade_replace(&stick_files, SAVE_ELF) == -EIO);
        check("the old one can't be renamed: it stays", save_holds() == 100);

        save_rename_fails = 2;
        check("the new one can't be renamed: -EIO", upgrade_replace(&stick_files, SAVE_ELF) == -EIO);
        check("the new one can't be renamed: the old one is back", save_holds() == 102);
    }

    // Room for the new one only without the .bak, and none without it either.
    save_reset();
    save_add(SAVE_ELF ".bak", 4);
    save_no_room = 1;
    check("room without the .bak: saved", upgrade_replace(&stick_files, SAVE_ELF) == 0 && save_holds() == 210);
    save_reset();
    save_add(SAVE_ELF ".bak", 4);
    save_no_room = 2;
    check("no room: -ENOSPC, the old one there", upgrade_replace(&stick_files, SAVE_ELF) == -ENOSPC && save_holds() == 100);

    // The .bak's own room wouldn't be enough: no room, and the .bak stays too. Nothing tells whether it is, as with the stick
    // out: that error, never no room.
    for (int fits = 0; fits >= -EIO; fits -= EIO)
    {
        int told = fits < 0 ? fits : -ENOSPC;
        save_reset();
        save_add(SAVE_ELF ".bak", 4);
        save_no_room = 1;
        save_fits = fits;
        check("no room without the .bak either: both stay", upgrade_replace(&stick_files, SAVE_ELF) == told && save_holds() == 140);
        save_no_room = 1;
        check("so too on the hard disk", upgrade_replace(&disk_files, SAVE_ELF) == told && save_holds() == 140);
    }

    save_reset();
    save_add(SAVE_ELF ".bak", 4);
    save_add(SAVE_ELF ".part", 3);
    save_changes = 0;
    save_part_stays = 1;
    check("an older .part that can't be deleted: nothing changes", upgrade_replace(&stick_files, SAVE_ELF) == -EIO && save_changes == 0);

    save_reset();
    save_add(SAVE_ELF ".bak", 4);
    save_look_fails = 1;
    check("the look for the old one fails: nothing changes", upgrade_replace(&stick_files, SAVE_ELF) == -EIO && save_changes == 0);
}

// A save cut between its renames left only the .bak: it stays, whatever the next save meets. With nothing there, the save goes on.
static void test_save_only_its_bak(void)
{
    for (int with_bak = 0; with_bak < 2; with_bak++)
    {
        int bak = with_bak ? 40 : 0;
        for (int how = 0; how < 4; how++)
        {
            save_reset();
            save_remove(SAVE_ELF);
            if (with_bak)
                save_add(SAVE_ELF ".bak", 4);
            save_no_room = how == 1 ? 1 : 0;
            save_written_tag = how == 2 ? 3 : 2;
            save_rename_fails = how == 3;
            int status = upgrade_replace(&stick_files, SAVE_ELF);
            check("without the ELF: its answer", status == (how == 0 ? 0 : how == 1 ? -ENOSPC : -EIO));
            check("without the ELF: the .bak stays", save_holds() == bak + (how == 0 ? 200 : how == 3 ? 2 : 0));
        }
    }
}

// A .part or .bak on the saved ELF's own chain, which a rename cut short leaves on the stick, is never deleted: freeing it
// would leave the Loadout Bay the stick starts on free clusters.
static void test_save_twins(void)
{
    // An ELF_SAVE whose last rename was cut: the .part and the ELF on one chain.
    save_reset();
    save_add(SAVE_ELF ".part", 1);
    save_files[1].cluster = save_files[0].cluster;
    save_changes = 0;
    check("a .part on the ELF's chain: -EBUSY", upgrade_replace(&stick_files, SAVE_ELF) == -EBUSY);
    check("a .part on the ELF's chain: nothing written or deleted",
          save_changes == 0 && save_count == 2 && save_files[save_find(SAVE_ELF)].tag == 1);

    // A keep as .bak cut: the .bak and the ELF on one chain.
    save_reset();
    save_add(SAVE_ELF ".bak", 1);
    save_files[1].cluster = save_files[0].cluster;
    save_changes = 0;
    check("a .bak on the ELF's chain: -EBUSY", upgrade_replace(&stick_files, SAVE_ELF) == -EBUSY);
    check("a .bak on the ELF's chain: nothing written or deleted",
          save_changes == 0 && save_count == 2 && save_files[save_find(SAVE_ELF)].tag == 1);

    // Each on a chain of its own: the save goes as before, the old ELF its .bak, the older .part and .bak gone.
    save_reset();
    save_add(SAVE_ELF ".part", 3);
    save_add(SAVE_ELF ".bak", 4);
    check("files of their own: saved", upgrade_replace(&stick_files, SAVE_ELF) == 0);
    check("files of their own: the new ELF, the old one its .bak", save_count == 2 && save_files[save_find(SAVE_ELF)].tag == 2
                                                                     && save_files[save_find(SAVE_ELF ".bak")].tag == 1);
    check("the stick's files were looked at", save_twin_looks > 0);

    // The hard disk has no such chains: no look.
    save_reset();
    save_add(SAVE_ELF ".bak", 1);
    save_files[1].cluster = save_files[0].cluster;
    check("the hard disk: saved", upgrade_replace(&disk_files, SAVE_ELF) == 0 && save_files[save_find(SAVE_ELF)].tag == 2);
}

// A start path in code page 869, as a launcher with ps2sdk's own stick driver gives it, takes the form Loadout Bay's
// driver names the folder in, once the stick is there and that file opens.
static const char *settle_there;
static const char *settle_there_too;
static int settle_looks;

static int settle_exists(const char *path)
{
    settle_looks++;
    return (settle_there != NULL && strcmp(path, settle_there) == 0)
           || (settle_there_too != NULL && strcmp(path, settle_there_too) == 0);
}

static void test_start_settle(void)
{
    char *greek[] = {"mass:/APPS/\xa4\xa5/loadout-bay.elf"};
    const char *utf8 = "mass:/APPS/\xce\x91\xce\x92/loadout-bay.elf";
    upgrade_init(1, greek);
    check("the start path as the launcher gave it", strcmp(upgrade_start_path(), greek[0]) == 0);
    settle_there = NULL;
    check("the stick not there yet: as it was", upgrade_start_settle(settle_exists) == 0
                                                    && strcmp(upgrade_start_path(), greek[0]) == 0);
    settle_there = utf8;
    check("the converted file opens: it takes its place", upgrade_start_settle(settle_exists) == 1
                                                               && strcmp(upgrade_start_path(), utf8) == 0);
    settle_looks = 0;
    check("once only", upgrade_start_settle(settle_exists) == 0 && strcmp(upgrade_start_path(), utf8) == 0
                           && settle_looks == 0);

    // The start path itself opens: it stays (a launcher that gives UTF-8), also where its converted form names another file
    // that opens, and it is looked at no more.
    upgrade_init(1, greek);
    settle_there = greek[0];
    settle_there_too = utf8;
    check("the start path opens: it stays", upgrade_start_settle(settle_exists) == 0
                                                && strcmp(upgrade_start_path(), greek[0]) == 0);
    settle_looks = 0;
    check("the start path opened: no look again", upgrade_start_settle(settle_exists) == 0 && settle_looks == 0);
    settle_there_too = NULL;
    char *settled[] = {(char *)utf8, "--run-tag=0123456789abcdef"};
    upgrade_init(2, settled);
    settle_there = utf8;
    check("a UTF-8 start path stays", upgrade_start_settle(settle_exists) == 0 && strcmp(upgrade_start_path(), utf8) == 0);

    // Nothing to convert: no look.
    char *places_without[] = {"mass:/APPS/loadout-bay.elf", "mc0:/\xa4/loadout-bay.elf", "hdd0:+OPL:pfs0:\xa4.elf"};
    for (size_t i = 0; i < sizeof(places_without) / sizeof(places_without[0]); i++)
    {
        upgrade_init(1, &places_without[i]);
        settle_looks = 0;
        settle_there = NULL;
        check("nothing to convert: no look", upgrade_start_settle(settle_exists) == 0 && settle_looks == 0
                                                 && strcmp(upgrade_start_path(), places_without[i]) == 0);
    }
    upgrade_init(0, NULL);
    check("no start path", upgrade_start_settle(settle_exists) == 0 && upgrade_start_path()[0] == '\0');
}

// ELF_SAVE's place (upgrade_save_place): on the stick its calls look at the twins (the stick's paths_twin_busy, given),
// on the hard disk none, elsewhere nothing is saved.
static void test_save_place(void)
{
    struct upgrade_files files;
    char partition[40];
    char path[UPGRADE_PATH_BYTES + 8];
    const char *const sticks[] = {SAVE_ELF, "mass0:/APPS/loadout-bay.elf"};
    for (size_t i = 0; i < sizeof(sticks) / sizeof(sticks[0]); i++)
    {
        memset(&files, 0, sizeof(files));
        int place = upgrade_save_place(sticks[i], &disk_files, save_twin_busy, &files, partition, sizeof(partition), path,
                                       sizeof(path));
        check("the stick: saved over the file it started from", place == 0 && strcmp(path, sticks[i]) == 0);
        check("the stick: its calls, and the twins looked at", files.write == save_write && files.check == save_check
                                                                  && files.remove == save_remove
                                                                  && files.rename == save_rename
                                                                  && files.twin_busy == save_twin_busy);
    }

    // Through the stick's calls a .bak on the ELF's chain is refused, nothing written.
    upgrade_save_place(SAVE_ELF, &disk_files, save_twin_busy, &files, partition, sizeof(partition), path, sizeof(path));
    save_reset();
    save_add(SAVE_ELF ".bak", 1);
    save_files[1].cluster = save_files[0].cluster;
    save_changes = 0;
    check("the stick: a .bak on the ELF's chain refused", upgrade_replace(&files, path) == -EBUSY && save_changes == 0);

    // The hard disk: its partition mounted, its pfs0: file, no look.
    memset(&files, 0, sizeof(files));
    int place = upgrade_save_place("hdd0:+OPL:pfs0:APPS/Loadout-Bay/loadout-bay.elf", &stick_files, save_twin_busy, &files,
                                   partition, sizeof(partition), path, sizeof(path));
    check("the hard disk: its partition and file", place == 1 && strcmp(partition, "+OPL") == 0
                                                       && strcmp(path, "pfs0:APPS/Loadout-Bay/loadout-bay.elf") == 0);
    check("the hard disk: no look", files.twin_busy == NULL && files.write == save_write);

    // Anywhere else: nothing saved.
    const char *const elsewhere[] = {"mc0:/APPS/loadout-bay.elf", "host:loadout-bay.elf", "cdrom0:\\LOADOUT.ELF;1"};
    for (size_t i = 0; i < sizeof(elsewhere) / sizeof(elsewhere[0]); i++)
        check("elsewhere: -EPERM", upgrade_save_place(elsewhere[i], &disk_files, save_twin_busy, &files, partition,
                                                      sizeof(partition), path, sizeof(path)) == -EPERM);
}

// The way back reads the saved copy by the start path settled (upgrade_start_settle), but starts it, as ELF_RUN starts a
// new copy, with the argv[0] this copy was given: a saved Loadout Bay older than 0.12.0-dev.262, whose stick driver takes
// code page 869, finds its loadout-bay.cfg only by that.
static void test_way_back_argv(void)
{
    char *greek[] = {"mass:/APPS/\xa4\xa5/loadout-bay.elf", "--run-tag=0123456789abcdef"};
    const char *utf8 = "mass:/APPS/\xce\x91\xce\x92/loadout-bay.elf";
    struct upgrade_start read;
    struct upgrade_start run;
    upgrade_init(2, greek);
    check("before the stick is there: read and started as given", upgrade_saved_places(&read, &run) == 0
                                                                       && strcmp(read.file, greek[0]) == 0
                                                                       && strcmp(run.file, greek[0]) == 0);
    settle_there = utf8;
    settle_there_too = NULL;
    upgrade_start_settle(settle_exists);
    check("settled: read by the converted path", upgrade_saved_places(&read, &run) == 0 && strcmp(read.file, utf8) == 0
                                                     && read.device[0] == '\0' && read.partition[0] == '\0');
    check("settled: started with argv[0] as the launcher gave it", strcmp(run.file, greek[0]) == 0 && run.device[0] == '\0');
    check("settled: ELF_RUN's argv[0] as the launcher gave it", strcmp(upgrade_launch_path(), greek[0]) == 0);
    check("settled: the start path converted", strcmp(upgrade_start_path(), utf8) == 0);

    // A partition's copy, never converted: read and started the same way.
    char *disk[] = {"hdd0:+OPL:pfs0:APPS/Loadout-Bay/loadout-bay.elf"};
    upgrade_init(1, disk);
    check("the hard disk: read and started alike", upgrade_saved_places(&read, &run) == 0
                                                       && strcmp(read.file, "pfs:/APPS/Loadout-Bay/loadout-bay.elf") == 0
                                                       && strcmp(run.file, read.file) == 0
                                                       && strcmp(run.device, "hdd0:+OPL:") == 0
                                                       && strcmp(run.partition, "+OPL") == 0
                                                       && strcmp(upgrade_launch_path(), disk[0]) == 0);
    upgrade_init(0, NULL);
    check("no argv: no place", upgrade_saved_places(&read, &run) == -EINVAL && upgrade_launch_path()[0] == '\0');
}

static void test_started(void)
{
    static const struct
    {
        const char *argv0;
        enum upgrade_started started;
    } cases[] = {
        {"hdd0:+OPL:pfs0:APPS/Loadout-Bay/loadout-bay.elf", UPGRADE_STARTED_OPL},
        {"hdd0:+OPL2:pfs0:APPS/Loadout-Bay/loadout-bay.elf", UPGRADE_STARTED_OPL},
        {"hdd0:+OPL10:pfs0:APPS/Loadout-Bay/loadout-bay.elf", UPGRADE_STARTED_OPL},
        {"hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf", UPGRADE_STARTED_LAUNCHER},
        {"hdd0:+OPL2:pfs:/APPS/Loadout-Bay/loadout-bay.elf", UPGRADE_STARTED_LAUNCHER},
        {"hdd0:+OPL10:pfs:/APPS/Loadout-Bay/loadout-bay.elf", UPGRADE_STARTED_LAUNCHER},
        {"hdd0:+OPL:pfs0:/APPS/Loadout-Bay/loadout-bay.elf", UPGRADE_STARTED_UNKNOWN},
        {"hdd0:+OPL:pfs:APPS/Loadout-Bay/loadout-bay.elf", UPGRADE_STARTED_UNKNOWN},
        {"hdd0:+OPL:pfs1:/APPS/Loadout-Bay/loadout-bay.elf", UPGRADE_STARTED_UNKNOWN},
        {"hdd0:+OPLpfs0:/APPS/Loadout-Bay/loadout-bay.elf", UPGRADE_STARTED_UNKNOWN}, // wLaunchELF
        {"hdd0:__commonpfs0:/loadout-bay.elf", UPGRADE_STARTED_UNKNOWN},
        {"hdd0:+OPL:/loadout-bay.elf", UPGRADE_STARTED_UNKNOWN},
        {"pfs0:/loadout-bay.elf", UPGRADE_STARTED_UNKNOWN},
        {"mass:/loadout-bay.elf", UPGRADE_STARTED_UNKNOWN},
        {"mc0:/APPS/loadout-bay.elf", UPGRADE_STARTED_UNKNOWN},
        {"host:loadout-bay.elf", UPGRADE_STARTED_UNKNOWN},
        {"", UPGRADE_STARTED_UNKNOWN},
        {NULL, UPGRADE_STARTED_UNKNOWN},
    };
    for (size_t i = 0; i < sizeof(cases) / sizeof(cases[0]); i++)
    {
        const char *name = cases[i].argv0 != NULL ? cases[i].argv0 : "none";
        check(name, upgrade_started_by(cases[i].argv0, no_tag, 0) == cases[i].started);
        check(name, upgrade_started_by(cases[i].argv0, no_tag, 1) == UPGRADE_STARTED_RESTARTED);
        check(name, upgrade_started_by(cases[i].argv0, full_tag, 0) == UPGRADE_STARTED_TAG);
        check(name, upgrade_started_by(cases[i].argv0, full_tag, 1) == UPGRADE_STARTED_TAG);
    }

    static const char *const words[] = {"unknown", "tag", "restarted", "opl", "launcher"};
    for (int i = 0; i < 5; i++)
        check(words[i], strcmp(upgrade_started_word((enum upgrade_started)i), words[i]) == 0);
}

// What each start of a copy passes, read back as the copy started reads it.
static void test_arguments(void)
{
    char text[UPGRADE_ARGUMENT_BYTES];
    char *arguments[1 + UPGRADE_ARGUMENTS] = {"hdd0:+OPL2:pfs:/APPS/Loadout-Bay/loadout-bay.elf"};
    int count = upgrade_arguments(full_tag, 1, text, arguments + 1);
    upgrade_init(1 + count, arguments);
    check("with a PC: the tag", memcmp(upgrade_tag(), full_tag, sizeof(full_tag)) == 0 && upgrade_started_now() == UPGRADE_STARTED_TAG);
    check("and moved", upgrade_moved() && count == 2);
    count = upgrade_arguments(NULL, 1, text, arguments + 1);
    upgrade_init(1 + count, arguments);
    check("without: the mark", upgrade_tag()[0] == '\0' && upgrade_started_now() == UPGRADE_STARTED_RESTARTED && upgrade_moved());
    check("and no way back", upgrade_way_back_first(upgrade_tag(), upgrade_start_path()) == UPGRADE_WAY_BACK_OFF);
    count = upgrade_arguments(no_tag, 0, text, arguments + 1);
    upgrade_init(1 + count, arguments);
    check("the way back: the mark alone", count == 1 && upgrade_started_now() == UPGRADE_STARTED_RESTARTED && !upgrade_moved());
    upgrade_init(1, arguments);
    check("a launcher: neither", upgrade_started_now() == UPGRADE_STARTED_LAUNCHER && !upgrade_moved());
    char *odd[] = {arguments[0], NULL, "--restarted=1", "--moved2", "--run-tag="};
    upgrade_init(5, odd);
    check("others say nothing", upgrade_started_now() == UPGRADE_STARTED_LAUNCHER && !upgrade_moved());

    check("exit= a Loadout Bay", upgrade_is_bay("hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf") && upgrade_is_bay("mass:/LOADOUT-BAY.ELF")
                                     && upgrade_is_bay("mc0:loadout-bay.elf"));
    check("exit= another", !upgrade_is_bay("mc0:/APPS/OPNPS2LD.ELF") && !upgrade_is_bay("mass:/my-loadout-bay.elf")
                               && !upgrade_is_bay("loadout-bay.elf") && !upgrade_is_bay("") && !upgrade_is_bay("mass:/loadout-bay.elf.bak"));
}

static void test_restart_place(void)
{
    static const char *const from[] = {"hdd0:+OPL:pfs0:APPS/Loadout-Bay/loadout-bay.elf", "hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf",
                                       "hdd0:+OPLpfs0:/APPS/Loadout-Bay/loadout-bay.elf"};
    static const char *const to[] = {"+OPL2", "+OPL10"};
    struct upgrade_start start;
    for (int i = 0; i < 3; i++)
        for (int j = 0; j < 2; j++)
        {
            char device[48];
            snprintf(device, sizeof(device), "hdd0:%s:", to[j]);
            check(from[i], upgrade_restart_place(from[i], to[j], &start) == 0 && strcmp(start.partition, to[j]) == 0
                               && strcmp(start.device, device) == 0 && strcmp(start.file, "pfs:/APPS/Loadout-Bay/loadout-bay.elf") == 0);
        }

    static const char *const none[] = {"mass:/loadout-bay.elf", "mc0:/loadout-bay.elf", "", "pfs0:/x.elf", "host:x.elf"};
    for (int i = 0; i < 5; i++)
        check(none[i], upgrade_restart_place(none[i], "+OPL2", &start) == -EINVAL);
    check("an odd partition", upgrade_restart_place(from[0], "+O,L", &start) == -EINVAL);
}

static int stands_down, asked, leaves, leaves_meanwhile;

static int end_way_back(void)
{
    asked = asked * 10 + 1;
    leaves |= leaves_meanwhile;
    return stands_down;
}

static int is_leaving(void)
{
    asked = asked * 10 + 2;
    return leaves;
}

// Leave chosen as late as the last moment before the reset still wins, and nothing is reset for the way back's either.
static void test_restart_last(void)
{
    check("goes on", upgrade_restart_last(end_way_back, is_leaving) == 0 && asked == 12);
    leaves_meanwhile = 1;
    check("left meanwhile", upgrade_restart_last(end_way_back, is_leaving) == -EINTR);
    check("left before", upgrade_restart_last(end_way_back, is_leaving) == -EINTR);
    stands_down = -1;
    check("the way back starts", upgrade_restart_last(end_way_back, is_leaving) == -EBUSY);
}

int main(void)
{
    test_restart_last();
    test_started();
    test_arguments();
    test_restart_place();
    test_save_twins();
    test_save_keeps_the_old();
    test_save_only_its_bak();
    test_start_settle();
    test_save_place();
    test_way_back_argv();
    test_first();
    test_early();
    test_read_point();
    test_after();
    test_greeted();
    test_request_seconds();
    test_request_stamp();
    test_start_place();
    test_runs();
    if (failures)
    {
        printf("upgrade: %d failure(s)\n", failures);
        return 1;
    }

    printf("upgrade: all passed\n");
    return 0;
}
