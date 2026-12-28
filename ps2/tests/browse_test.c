// Tests of browse.c's pure part built for the PC: `make -C ps2 test`. PATH_BROWSE's pages are filled from the file system
// in memory paths_test.c uses too (fake_fs.h), and judged with setups made here.

#include "browse.h"
#include "paths.h"

#include "fake_fs.h"

#include <errno.h>
#include <stdio.h>
#include <string.h>
#include <time.h>

static int failures;

// Big structs live here, as on the PS2, not on the stack.
static struct guard_setup setup;
static struct browse_page page;
static u8 reply[BROWSE_REPLY_MAX];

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

static struct guard_path must_decode(const char *text)
{
    struct guard_path path;
    memset(&path, 0, sizeof(path));
    if (guard_decode(text, &path, NULL) != 0)
    {
        printf("FAIL decode of %s\n", text);
        failures++;
    }
    return path;
}

static void reset(void)
{
    memset(&setup, 0, sizeof(setup));
    strcpy(setup.opl_partition, "+OPL");
}

static void add(struct guard_path *list, int *count, const char *text)
{
    list[(*count)++] = must_decode(text);
}

static u32 u32_at(const u8 *at)
{
    return (u32)at[0] | (u32)at[1] << 8 | (u32)at[2] << 16 | (u32)at[3] << 24;
}

// --- A PATH_BROWSE reply, read back as Loadout reads it ---

#define READ_MAX 1024

static struct
{
    u32 length;
    u32 total, count, left_out, reasons;
    u8 new_file[2], new_folder[2];
    char table[BROWSE_REASONS + 1][GUARD_REASON_MAX];
    u32 flags[READ_MAX];
    u32 size[READ_MAX];
    u32 modified[READ_MAX];
    char name[READ_MAX][GUARD_PATH_MAX + 1];
    int well_formed;
} got;

static void read_reply(u32 length)
{
    memset(&got, 0, sizeof(got));
    got.length = length;
    got.well_formed = length >= BROWSE_HEADER_BYTES && length <= BROWSE_REPLY_MAX && length % 4 == 0;
    if (!got.well_formed)
        return;
    got.total = u32_at(reply);
    got.count = u32_at(reply + 4);
    got.left_out = u32_at(reply + 8);
    got.new_file[0] = reply[12];
    got.new_file[1] = reply[13];
    got.new_folder[0] = reply[14];
    got.new_folder[1] = reply[15];
    got.reasons = u32_at(reply + 16);
    u32 at = BROWSE_HEADER_BYTES;
    got.well_formed = got.reasons <= BROWSE_REASONS && got.count <= READ_MAX && got.count <= BROWSE_PAGE;
    for (u32 r = 0; got.well_formed && r < got.reasons; r++, at += GUARD_REASON_MAX)
    {
        got.well_formed = memchr(reply + at, '\0', GUARD_REASON_MAX) != NULL && reply[at] != '\0';
        snprintf(got.table[r + 1], GUARD_REASON_MAX, "%s", (const char *)reply + at);
    }

    for (u32 i = 0; got.well_formed && i < got.count; i++)
    {
        u32 name_length = (u32)reply[at + 12] | (u32)reply[at + 13] << 8;
        got.flags[i] = u32_at(reply + at);
        got.size[i] = u32_at(reply + at + 4);
        got.modified[i] = u32_at(reply + at + 8);
        got.well_formed = name_length > 0 && name_length <= GUARD_PATH_MAX && at + BROWSE_ENTRY_FIXED + name_length <= length
                          && ((got.flags[i] >> BROWSE_REASON_SHIFT) & 0xFF) <= got.reasons;
        memcpy(got.name[i], reply + at + BROWSE_ENTRY_FIXED, name_length);
        got.name[i][name_length] = '\0';
        at += (BROWSE_ENTRY_FIXED + name_length + 3) & ~3u;
    }

    got.well_formed = got.well_formed && at == length && got.new_file[1] <= got.reasons && got.new_folder[1] <= got.reasons;
}

// The entry named name (its wire form) in the reply read, or -1.
static int entry_of(const char *name)
{
    for (u32 i = 0; i < got.count; i++)
        if (strcmp(got.name[i], name) == 0)
            return (int)i;
    return -1;
}

static u32 class_of(int i)
{
    return i < 0 ? 99 : (got.flags[i] >> BROWSE_CLASS_SHIFT) & 0x3;
}

static const char *reason_of(int i)
{
    return i < 0 ? "(not listed)" : got.table[(got.flags[i] >> BROWSE_REASON_SHIFT) & 0xFF];
}

static int keeps_of(int i)
{
    return i >= 0 && (got.flags[i] & BROWSE_FLAG_KEEPS_BAK) != 0;
}

static void expect_entry(const char *name, enum guard_class class, const char *reason, int keeps)
{
    int i = entry_of(name);
    char what[GUARD_PATH_MAX + 64];
    snprintf(what, sizeof(what), "%s: class %u", name, class_of(i));
    check(what, class_of(i) == (u32)class);
    snprintf(what, sizeof(what), "%s: reason \"%s\"", name, reason_of(i));
    check(what, strcmp(reason_of(i), reason) == 0);
    snprintf(what, sizeof(what), "%s: keeps as .bak %d", name, keeps_of(i));
    check(what, keeps_of(i) == keeps);
}

// --- Listing from the file system in memory ---

static struct
{
    const char *io;
    u32 index;
    u32 fails_at; // the entry from which the listing fails, 0 for none
    int fails_with;
    u32 modified;
} lister;

static int fake_next(void *context, char *name, size_t name_size, int *is_folder, u64 *size, u32 *modified)
{
    (void)context;
    if (lister.fails_at != 0 && lister.index + 1 >= lister.fails_at)
        return lister.fails_with;
    int found = fake_entry(lister.io, lister.index++, name, name_size, is_folder, size);
    *modified = lister.modified;
    return found;
}

// PATH_BROWSE of the folder text from its first-th entry, listing the fake folder io: the reply read into got. The status.
static int browse(const char *text, const char *io, u32 first)
{
    struct guard_path folder = must_decode(text);
    lister.io = io;
    lister.index = 0;
    memset(reply, 0xEE, sizeof(reply));
    int status = browse_start(&page, &setup, &folder, first, reply, sizeof(reply));
    if (status == 0)
        status = browse_fill(&page, fake_next, NULL);
    if (status == 0)
        read_reply(browse_end(&page));
    return status;
}

// --- Entries and their classes ---

static void test_entry_classes(void)
{
    // OPL's partition: an app a launcher starts, an app nobody starts, OPL's own folders and settings, Loadout Bay's
    // file, folder and settings beside it.
    reset();
    add(setup.confirm, &setup.confirm_count, "hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF");
    setup.bay = must_decode("hdd0:+OPL/APPS/Bay/loadout-bay.elf");
    setup.bay_known = 1;
    fake_reset();
    fake_add("pfs0:", 1);
    fake_add("pfs0:/APPS", 1);
    fake_add("pfs0:/APPS/OPL", 1);
    fake_add_file("pfs0:/APPS/OPL/OPNPS2LD.ELF", 1500000, 1);
    fake_add_file("pfs0:/APPS/OPL/README.txt", 40, 2);
    fake_add("pfs0:/APPS/Plain", 1);
    fake_add_file("pfs0:/APPS/Plain/BOOT.ELF", 100, 3);
    fake_add("pfs0:/APPS/Bay", 1);
    fake_add_file("pfs0:/APPS/Bay/loadout-bay.elf", 900000, 4);
    fake_add_file("pfs0:/APPS/Bay/loadout-bay.cfg", 30, 5);
    fake_add("pfs0:/APPS/Loadout-Bay", 1);
    fake_add_file("pfs0:/conf_opl.cfg", 600, 6);
    fake_add("pfs0:/ART", 1);
    fake_add_file("pfs0:/ART/SLUS_200.62_COV.png", 5000, 7);
    lister.modified = 849098096;

    expect_status("OPL's app", browse("hdd0:+OPL/APPS/OPL", "pfs0:/APPS/OPL", 0), 0);
    check("OPL's app: a whole reply", got.well_formed);
    check("OPL's app: two entries", got.total == 2 && got.count == 2 && got.left_out == 0);
    // A file a launcher starts asks first, and its delete keeps it as .bak.
    expect_entry("OPNPS2LD.ELF", GUARD_CONFIRM, "The PS2's start-up menu starts this file.", 1);
    expect_entry("README.txt", GUARD_FREE, "", 0);
    check("an entry's size", got.size[entry_of("OPNPS2LD.ELF")] == 1500000);
    check("an entry's time", got.modified[entry_of("README.txt")] == 849098096);
    check("a file is no folder", (got.flags[entry_of("README.txt")] & BROWSE_FLAG_FOLDER) == 0);
    check("an app's folder takes new files", got.new_file[0] == GUARD_FREE && got.new_file[1] == 0);
    check("an app's folder takes new folders", got.new_folder[0] == GUARD_FREE && got.new_folder[1] == 0);

    expect_status("OPL's apps", browse("hdd0:+OPL/APPS", "pfs0:/APPS", 0), 0);
    check("OPL's apps: a whole reply", got.well_formed);
    // A folder holding a file a launcher starts: the strictest of deleting and renaming it, its contents not walked.
    expect_entry("OPL", GUARD_CONFIRM, "A launcher starts a file inside this folder.", 0);
    check("a folder is a folder", (got.flags[entry_of("OPL")] & BROWSE_FLAG_FOLDER) != 0);
    check("a folder has no size", got.size[entry_of("OPL")] == 0);
    expect_entry("Plain", GUARD_FREE, "", 0);
    expect_entry("Bay", GUARD_CONFIRM, "You start Loadout Bay from a file inside this folder.", 0);
    expect_entry("Loadout-Bay", GUARD_NEVER, "Loadout Bay keeps itself here.", 0);

    // Loadout Bay's own file and its settings beside it ask first, and a delete keeps them (N9).
    expect_status("Loadout Bay's folder", browse("hdd0:+OPL/APPS/Bay", "pfs0:/APPS/Bay", 0), 0);
    expect_entry("loadout-bay.elf", GUARD_CONFIRM, "You start Loadout Bay from this file.", 1);
    expect_entry("loadout-bay.cfg", GUARD_CONFIRM, "Loadout Bay reads its network settings from this file.", 1);

    // OPL's partition's root: OPL's settings ask first and are kept; anything outside an app asks before its delete,
    // which isn't kept (Confirm by the delete rule, not by what it is). Replacing the file alone would be Free: the entry
    // takes the strictest of the three.
    expect_status("OPL's partition", browse("hdd0:+OPL", "pfs0:", 0), 0);
    check("OPL's partition: a whole reply", got.well_formed);
    expect_entry("conf_opl.cfg", GUARD_CONFIRM, "OPL keeps its settings in this file.", 1);
    expect_entry("ART", GUARD_CONFIRM, "Loadout asks before deleting anything that isn't part of an app.", 0);
    expect_status("OPL's artwork", browse("hdd0:+OPL/ART", "pfs0:/ART", 0), 0);
    expect_entry("SLUS_200.62_COV.png", GUARD_CONFIRM, "Loadout asks before deleting anything that isn't part of an app.", 0);
    check("one reason in the table, given once", got.reasons == 1);

    // A Never file: the stick's start file. An existing entry's reason is its delete's, as it is there already.
    reset();
    fake_reset();
    fake_add("mass0:", 1);
    fake_add_file("mass0:/RESCUE.ELF", 2000, 1);
    fake_add_file("mass0:/photo.jpg", 2000, 2);
    // Sizes from 4 GiB on are 0xFFFFFFFF, as the field holds no more; below that each is its own.
    fake_add_file("mass0:/three.iso", 3ull << 30, 3);
    fake_add_file("mass0:/under.iso", (4ull << 30) - 1, 4);
    fake_add_file("mass0:/four.iso", 4ull << 30, 5);
    fake_add_file("mass0:/five.iso", 5ull << 30, 6);
    expect_status("the stick", browse("mass0:/", "mass0:", 0), 0);
    expect_entry("RESCUE.ELF", GUARD_NEVER, "The PS2 can start from this file on a USB stick, so Loadout leaves it as it is.", 0);
    expect_entry("photo.jpg", GUARD_FREE, "", 0);
    check("the stick's root takes new files and folders", got.new_file[0] == GUARD_FREE && got.new_folder[0] == GUARD_FREE);
    check("the stick has no times here", got.modified[entry_of("photo.jpg")] == lister.modified);
    check("3 GiB is its own size", got.size[entry_of("three.iso")] == 3u << 30);
    check("4 GiB less a byte is its own size", got.size[entry_of("under.iso")] == 0xFFFFFFFFu);
    check("4 GiB is 0xFFFFFFFF", got.size[entry_of("four.iso")] == 0xFFFFFFFFu);
    check("5 GiB is 0xFFFFFFFF", got.size[entry_of("five.iso")] == 0xFFFFFFFFu);
}

static void test_replaced_entries(void)
{
    // A file a launcher's lists name with .bak or .part after it: deleting or renaming it is as it is, but replacing it
    // would make a file of a name a launcher loads a driver under, which the guard never does. The entry takes the
    // strictest of the three, with the replacement's reason; and as it is Never, no delete keeps it as .bak, though a
    // delete of loader.elf alone would.
    reset();
    add(setup.never, &setup.never_count, "hdd0:+OPL/APPS/DRV/usb.irx.bak");
    add(setup.confirm, &setup.confirm_count, "hdd0:+OPL/APPS/DRV/loader.elf");
    add(setup.never, &setup.never_count, "hdd0:+OPL/APPS/DRV/loader.elf.part");
    fake_reset();
    fake_add("pfs0:/APPS/DRV", 1);
    fake_add_file("pfs0:/APPS/DRV/usb.irx", 30000, 1);
    fake_add_file("pfs0:/APPS/DRV/loader.elf", 90000, 2);
    expect_status("a driver's folder", browse("hdd0:+OPL/APPS/DRV", "pfs0:/APPS/DRV", 0), 0);
    check("a driver's folder: a whole reply", got.well_formed && got.count == 2);
    expect_entry("usb.irx", GUARD_NEVER, "A launcher loads a driver under a name this change would use.", 0);
    expect_entry("loader.elf", GUARD_NEVER, "A launcher loads a driver under a name this change would use.", 0);
}

static void test_card_entries(void)
{
    // A memory card: a save's folder and its files are the card's question alone, which never keeps a .bak; a launcher's
    // settings file there is Confirm by itself, and kept.
    reset();
    add(setup.configs, &setup.config_count, "mc0:/SYS-CONF/FREEMCB.CNF");
    fake_reset();
    fake_add("mc0:", 1);
    fake_add("mc0:/BASLUS-21005KH2S00", 1);
    fake_add_file("mc0:/BASLUS-21005KH2S00/icon.sys", 964, 1);
    fake_add("mc0:/SYS-CONF", 1);
    fake_add_file("mc0:/SYS-CONF/FREEMCB.CNF", 3000, 2);
    fake_add("mc0:/BAEXEC-SYSTEM", 1);
    expect_status("a card's top", browse("mc0:/", "mc0:", 0), 0);
    check("a card's top: a whole reply", got.well_formed);
    expect_entry("BASLUS-21005KH2S00", GUARD_CONFIRM, "Loadout asks before it changes a memory card.", 0);
    expect_entry("BAEXEC-SYSTEM", GUARD_NEVER, "The PS2 can start from this memory card folder, and changing it can stop it from starting.", 0);
    check("a card's top asks before a new file",
          got.new_file[0] == GUARD_CONFIRM && strcmp(got.table[got.new_file[1]], "Loadout asks before it changes a memory card.") == 0);
    check("and before a new folder", got.new_folder[0] == GUARD_CONFIRM && got.new_folder[1] == got.new_file[1]);

    expect_status("a save", browse("mc0:/BASLUS-21005KH2S00", "mc0:/BASLUS-21005KH2S00", 0), 0);
    expect_entry("icon.sys", GUARD_CONFIRM, "Loadout asks before it changes a memory card.", 0);
    expect_status("SYS-CONF", browse("mc0:/SYS-CONF", "mc0:/SYS-CONF", 0), 0);
    expect_entry("FREEMCB.CNF", GUARD_CONFIRM, "A launcher reads its settings from this file.", 1);

    // The settings file's name in another case, there already: every change of it is refused, so nothing is asked first.
    fake_add_file("mc0:/SYS-CONF/freemcb.cnf", 3000, 3);
    expect_status("SYS-CONF with another case", browse("mc0:/SYS-CONF", "mc0:/SYS-CONF", 0), 0);
    expect_entry("freemcb.cnf", GUARD_NEVER,
                 "A launcher's settings file has this name with other capital letters, so Loadout doesn't change it.", 0);
    expect_entry("FREEMCB.CNF", GUARD_CONFIRM, "A launcher reads its settings from this file.", 1);

    // A card's entry gets its mode, by its name.
    expect_status("a card's top again", browse_start(&page, &setup, &(struct guard_path){GUARD_MC0, "", "", 0}, 0, reply,
                                                     sizeof(reply)), 0);
    lister.io = "mc0:";
    lister.index = 0;
    expect_status("a card's top listed", browse_fill(&page, fake_next, NULL), 0);
    browse_set_mode(&page, "BASLUS-21005KH2S00", 0x8427);
    browse_set_mode(&page, "NOT-THERE", 0x8417);
    read_reply(browse_end(&page));
    check("a save's mode", got.flags[entry_of("BASLUS-21005KH2S00")] >> BROWSE_MODE_SHIFT == 0x8427);
    check("a save's mode keeps its flags", (got.flags[entry_of("BASLUS-21005KH2S00")] & BROWSE_FLAG_FOLDER) != 0);
    check("another entry has none", got.flags[entry_of("SYS-CONF")] >> BROWSE_MODE_SHIFT == 0);

    // A card that holds a FreeMcBoot multi-install: a new folder at its top is a save's (the card's question), a new file
    // there FreeMcBoot's, never made. Judged apart.
    reset();
    setup.card_multi_install[0] = 1;
    expect_status("a multi-install card's top", browse("mc0:/", "mc0:", 0), 0);
    check("a new file there is Never",
          got.new_file[0] == GUARD_NEVER
              && strcmp(got.table[got.new_file[1]],
                        "FreeMcBoot is set up on this memory card for several PS2 models, so Loadout changes only the saves on it.")
                     == 0);
    check("a new folder there is a save's", got.new_folder[0] == GUARD_CONFIRM
                                                && strcmp(got.table[got.new_folder[1]], "Loadout asks before it changes a memory card.") == 0);
    check("each with its own reason", got.new_file[1] != got.new_folder[1]);

    // A folder on a card isn't renamed there, so only its delete is judged: a save's folder at a multi-install card's top,
    // which a rename would judge as FreeMcBoot's file, is the card's question.
    expect_entry("BASLUS-21005KH2S00", GUARD_CONFIRM, "Loadout asks before it changes a memory card.", 0);
}

static void test_new_entries(void)
{
    // The system's partition: nothing is made there.
    reset();
    fake_reset();
    fake_add("pfs0:", 1);
    expect_status("__system", browse("hdd0:__system", "pfs0:", 0), 0);
    check("__system: no new file",
          got.new_file[0] == GUARD_NEVER
              && strcmp(got.table[got.new_file[1]], "The PS2 starts from these files, and changing them can stop it from starting.") == 0);
    check("__system: no new folder", got.new_folder[0] == GUARD_NEVER && got.new_folder[1] == got.new_file[1]);
    check("__system: one reason", got.reasons == 1);

    // Loadout Bay's own folder in OPL's partition.
    expect_status("Loadout Bay's folder", browse("hdd0:+OPL/APPS/Loadout-Bay", "pfs0:", 0), 0);
    check("Loadout Bay's folder: no new file", got.new_file[0] == GUARD_NEVER
                                                   && strcmp(got.table[got.new_file[1]], "Loadout Bay keeps itself here.") == 0);
    check("Loadout Bay's folder: no new folder", got.new_folder[0] == GUARD_NEVER);

    // While a launcher's settings can't be read, a new file isn't judged by any name it might get: the rule for programs
    // is the name's (PATH_CLASSES judges each one).
    setup.config_unparsed = 1;
    expect_status("a new file while unparsed", browse("mass0:/APPS", "pfs0:", 0), 0);
    check("a new file while unparsed", got.new_file[0] == GUARD_FREE);

    // A folder whose path leaves no room for a name: no name makes a path there, so nothing new is made, in a place
    // that is free as in one that is never changed.
    static const char *const deep_places[] = {"hdd0:+OPL/", "hdd0:__system/"};
    for (size_t p = 0; p < sizeof(deep_places) / sizeof(deep_places[0]); p++)
    {
        reset();
        char deep[GUARD_PATH_MAX + 1];
        snprintf(deep, sizeof(deep), "%s", deep_places[p]);
        while (strlen(deep) < GUARD_PATH_MAX - 1)
            strcat(deep, "a");
        char what[64];
        snprintf(what, sizeof(what), "a folder too deep in %s", deep_places[p]);
        expect_status(what, browse(deep, "pfs0:", 0), 0);
        check(what, got.well_formed && got.reasons == 1);
        check("a folder too deep: no new file",
              got.new_file[0] == GUARD_NEVER
                  && strcmp(got.table[got.new_file[1]], "A name here would make the path too long for the PS2.") == 0);
        check("a folder too deep: no new folder", got.new_folder[0] == GUARD_NEVER && got.new_folder[1] == got.new_file[1]);
    }
}

static void test_left_out(void)
{
    // An odd name of 200 bytes: listed, escaped, as its path is short enough.
    reset();
    fake_reset();
    fake_add("pfs0:", 1);
    char odd[260] = "pfs0:/";
    size_t at = strlen(odd);
    for (int i = 0; i < 199; i++)
        odd[at++] = 'x';
    odd[at++] = '[';
    odd[at] = '\0';
    fake_add_file(odd, 10, 1);
    // A name whose path is over 255 bytes once escaped: left out.
    char long_name[300] = "pfs0:/";
    at = strlen(long_name);
    for (int i = 0; i < 90; i++)
        long_name[at++] = (char)0xE9;
    long_name[at] = '\0';
    fake_add_file(long_name, 10, 2);
    fake_add_file("pfs0:/plain", 10, 3);
    expect_status("odd names", browse("hdd0:+MEDIA", "pfs0:", 0), 0);
    check("odd names: a whole reply", got.well_formed);
    check("odd names: two listed, one left out", got.total == 2 && got.count == 2 && got.left_out == 1);
    char wire[GUARD_PATH_MAX + 1];
    memset(wire, 'x', 199);
    strcpy(wire + 199, "%5B");
    check("the odd name escaped", entry_of(wire) >= 0);
    expect_entry(wire, GUARD_FREE, "", 0);

    // Off a memory card, a name ending in a space is left out; on a card it is listed.
    fake_reset();
    fake_add("mass0:", 1);
    fake_add_file("mass0:/ends ", 10, 1);
    fake_add_file("mass0:/ok", 10, 2);
    expect_status("a name ending in a space", browse("mass0:/", "mass0:", 0), 0);
    check("a name ending in a space: left out", got.total == 1 && got.left_out == 1 && entry_of("ok") >= 0);
    fake_reset();
    fake_add("mc1:", 1);
    fake_add("mc1:/GTA SAVE ", 1);
    fake_add_file("mc1:/A%B", 10, 1);
    fake_add("mc1:/ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456", 1);
    expect_status("a card's odd names", browse("mc1:/", "mc1:", 0), 0);
    check("a card's odd names: listed", entry_of("GTA SAVE ") >= 0 && entry_of("A%25B") >= 0);
    check("a card's name over 31 bytes: left out", got.total == 2 && got.left_out == 1);

    // "." and ".." are neither listed nor left out.
    fake_reset();
    fake_add("mass0:", 1);
    fake_add_file("mass0:/.", 0, 1);
    fake_add_file("mass0:/..", 0, 1);
    expect_status("dots", browse("mass0:/", "mass0:", 0), 0);
    check("dots: nothing", got.total == 0 && got.left_out == 0 && got.count == 0 && got.well_formed);
}

static void test_pages(void)
{
    // 600 entries: 512 in the first page, the other 88 in the second, the total and left-out counts in both.
    reset();
    fake_reset();
    fake_add("mass0:", 1);
    for (int i = 0; i < 600; i++)
    {
        char name[32];
        snprintf(name, sizeof(name), "mass0:/file%03d.txt", i);
        fake_add_file(name, (u64)i, i);
    }
    fake_add_file("mass0:/bad ", 1, 0);
    expect_status("first page", browse("mass0:/", "mass0:", 0), 0);
    check("first page: whole", got.well_formed);
    check("first page: 512 of 600", got.total == 600 && got.count == BROWSE_PAGE && got.left_out == 1);
    check("first page: in order", strcmp(got.name[0], "file000.txt") == 0 && strcmp(got.name[511], "file511.txt") == 0);
    expect_status("second page", browse("mass0:/", "mass0:", 512), 0);
    check("second page: the rest", got.total == 600 && got.count == 88 && got.left_out == 1 && got.well_formed);
    check("second page: in order", strcmp(got.name[0], "file512.txt") == 0 && strcmp(got.name[87], "file599.txt") == 0);
    check("second page: sizes", got.size[87] == 599);
    expect_status("past the end", browse("mass0:/", "mass0:", 600), 0);
    check("past the end: nothing", got.total == 600 && got.count == 0 && got.well_formed);

    // A page ends early when the reply has no room: long names fill it before 512.
    fake_reset();
    fake_add("mass0:", 1);
    for (int i = 0; i < 400; i++)
    {
        char name[300];
        snprintf(name, sizeof(name), "mass0:/%03d-%0230d", i, 0);
        fake_add_file(name, 1, i);
    }
    expect_status("long names", browse("mass0:/", "mass0:", 0), 0);
    check("long names: a whole reply", got.well_formed && got.length <= BROWSE_REPLY_MAX);
    check("long names: the page ends early", got.total == 400 && got.count > 0 && got.count < 400);
    u32 first_count = got.count;
    expect_status("long names: the next page", browse("mass0:/", "mass0:", first_count), 0);
    check("long names: the next page goes on", got.count > 0 && got.name[0][0] != '\0');
    char expected[8];
    snprintf(expected, sizeof(expected), "%03u-", first_count);
    check("long names: from the next entry", strncmp(got.name[0], expected, 4) == 0);
}

// The most reasons one folder gives that this test found: OPL's folder in __common, where OPL keeps its files when it
// uses that partition, holding an entry for each rule a place there meets, and a new file there named as a launcher's
// list names x.bak. Each entry with its class, reason and whether a delete keeps it, in the folder's order.
static const struct
{
    const char *name;
    int folder;
    enum guard_class class;
    const char *reason;
    int keeps;
} reasons_folder[] = {
    {"conf_hdd.cfg", 0, GUARD_NEVER, "OPL finds its partition through this file, so Loadout leaves it as it is.", 0},
    {"conf_opl.cfg", 0, GUARD_CONFIRM, "OPL keeps its settings in this file.", 1},
    {"plain.png", 0, GUARD_CONFIRM, "Loadout asks before deleting anything that isn't part of an app.", 0},
    {"APPS", 1, GUARD_NEVER, "Loadout Bay keeps itself in this folder.", 0},
    {"a.ELF", 0, GUARD_CONFIRM, "The PS2's start-up menu starts this file.", 1},
    {"b.CNF", 0, GUARD_CONFIRM, "A launcher reads its settings from this file.", 1},
    {"c.IRX", 0, GUARD_NEVER, "A launcher loads this driver when the PS2 starts.", 0},
    {"d.IRX", 0, GUARD_NEVER, "A launcher loads a driver under a name this change would use.", 0},
    {"loadout-bay.elf", 0, GUARD_CONFIRM, "You start Loadout Bay from this file.", 1},
    {"loadout-bay.cfg", 0, GUARD_CONFIRM, "Loadout Bay reads its network settings from this file.", 1},
    {"DRVF", 1, GUARD_NEVER, "A launcher loads a driver inside this folder.", 0},
    {"LF", 1, GUARD_CONFIRM, "A launcher starts a file inside this folder.", 0},
    {"CF", 1, GUARD_CONFIRM, "A launcher reads its settings from a file inside this folder.", 0},
    {"z.KELF", 0, GUARD_CONFIRM, "Loadout couldn't read the launcher's settings, so this file might start the PS2.", 1},
    {"more.png", 0, GUARD_CONFIRM, "Loadout asks before deleting anything that isn't part of an app.", 0},
};
#define REASONS_FOLDER_COUNT (sizeof(reasons_folder) / sizeof(reasons_folder[0]))

static void make_reasons_folder(void)
{
    reset();
    strcpy(setup.opl_partition, "__common");
    setup.bay = must_decode("hdd0:__common/OPL/loadout-bay.elf");
    setup.bay_known = 1;
    setup.config_unparsed = 1;
    add(setup.confirm, &setup.confirm_count, "hdd0:__common/OPL/a.ELF");
    add(setup.confirm, &setup.confirm_count, "hdd0:__common/OPL/LF/t.ELF");
    add(setup.confirm, &setup.confirm_count, "hdd0:__common/OPL/x.bak");
    add(setup.configs, &setup.config_count, "hdd0:__common/OPL/b.CNF");
    add(setup.configs, &setup.config_count, "hdd0:__common/OPL/CF/c.CNF");
    add(setup.never, &setup.never_count, "hdd0:__common/OPL/c.IRX");
    add(setup.never, &setup.never_count, "hdd0:__common/OPL/d.IRX.bak");
    add(setup.never, &setup.never_count, "hdd0:__common/OPL/DRVF/d.IRX");
    fake_reset();
    fake_add("pfs0:/OPL", 1);
    for (size_t i = 0; i < REASONS_FOLDER_COUNT; i++)
    {
        char path[64];
        snprintf(path, sizeof(path), "pfs0:/OPL/%s", reasons_folder[i].name);
        if (reasons_folder[i].folder)
            fake_add(path, 1);
        else
            fake_add_file(path, 100, (int)i);
    }
}

static void test_full_table(void)
{
    // Fifteen reasons, the table's room: a new file's, then fourteen entries', each written once. The page holds them all.
    make_reasons_folder();
    expect_status("fifteen reasons", browse("hdd0:__common/OPL", "pfs0:/OPL", 0), 0);
    check("fifteen reasons: a whole reply", got.well_formed);
    check("fifteen reasons: every entry, and a full table",
          got.total == REASONS_FOLDER_COUNT && got.count == REASONS_FOLDER_COUNT && got.reasons == BROWSE_REASONS);
    check("fifteen reasons: a new file's",
          got.new_file[0] == GUARD_CONFIRM && got.new_file[1] == 1
              && strcmp(got.table[1], "A launcher uses a file under a name this change would use.") == 0);
    check("fifteen reasons: a new folder is free", got.new_folder[0] == GUARD_FREE && got.new_folder[1] == 0);
    for (size_t i = 0; i < REASONS_FOLDER_COUNT; i++)
    {
        expect_entry(reasons_folder[i].name, reasons_folder[i].class, reasons_folder[i].reason, reasons_folder[i].keeps);
        int at = entry_of(reasons_folder[i].name);
        check(reasons_folder[i].name, at >= 0 && ((got.flags[at] & BROWSE_FLAG_FOLDER) != 0) == reasons_folder[i].folder);
    }

    // One reason more than the table holds ends the page before the entry that brings it, and the next page goes on from
    // that entry. No folder found gives sixteen, so the test puts one more reason in the table, as another rule would,
    // before the folder is listed: z.KELF's is then the sixteenth.
    make_reasons_folder();
    struct guard_path folder = must_decode("hdd0:__common/OPL");
    lister.io = "pfs0:/OPL";
    lister.index = 0;
    expect_status("sixteen reasons: start", browse_start(&page, &setup, &folder, 0, reply, sizeof(reply)), 0);
    snprintf(page.table[page.reasons++], GUARD_REASON_MAX, "%s", "A reason another rule gives.");
    expect_status("sixteen reasons: listed", browse_fill(&page, fake_next, NULL), 0);
    read_reply(browse_end(&page));
    check("sixteen reasons: a whole reply", got.well_formed);
    check("sixteen reasons: the page ends before the sixteenth",
          got.total == REASONS_FOLDER_COUNT && got.count == 13 && got.reasons == BROWSE_REASONS);
    check("sixteen reasons: the entries before it", entry_of("CF") >= 0 && entry_of("z.KELF") < 0);
    expect_entry("CF", GUARD_CONFIRM, "A launcher reads its settings from a file inside this folder.", 0);
    expect_status("sixteen reasons: the next page", browse("hdd0:__common/OPL", "pfs0:/OPL", 13), 0);
    check("sixteen reasons: the next page has the rest",
          got.well_formed && got.total == REASONS_FOLDER_COUNT && got.count == 2 && strcmp(got.name[0], "z.KELF") == 0
              && strcmp(got.name[1], "more.png") == 0);
    expect_entry("z.KELF", GUARD_CONFIRM, "Loadout couldn't read the launcher's settings, so this file might start the PS2.", 1);
}

static void test_failing_listing(void)
{
    // A listing that fails part-way is the page's status, never the folder's end.
    reset();
    fake_reset();
    fake_add("mass0:", 1);
    for (int i = 0; i < 10; i++)
    {
        char name[32];
        snprintf(name, sizeof(name), "mass0:/f%d", i);
        fake_add_file(name, 1, i);
    }
    lister.fails_at = 6;
    lister.fails_with = -EIO;
    expect_status("a listing that fails part-way", browse("mass0:/", "mass0:", 0), -EIO);
    lister.fails_at = 1;
    expect_status("a listing that fails at once", browse("mass0:/", "mass0:", 0), -EIO);
    lister.fails_at = 0;
    expect_status("the same listing whole", browse("mass0:/", "mass0:", 0), 0);
    check("the same listing whole: ten", got.total == 10);
}

// --- PATH_CLASSES ---

static u8 list[70000];
static u32 list_length;

static void list_reset(void)
{
    list_length = 0;
}

static void list_add(const char *relative)
{
    size_t length = strlen(relative) + 1;
    memcpy(list + list_length, relative, length);
    list_length += (u32)length;
}

static struct
{
    u32 count, reasons;
    char table[BROWSE_REASONS + 1][GUARD_REASON_MAX];
    u32 value[20000];
    int well_formed;
} classes;

static int classify(const char *folder)
{
    u32 length = 0;
    memset(reply, 0xEE, sizeof(reply));
    memset(&classes, 0, sizeof(classes));
    int status = browse_classes(&setup, folder, list, list_length, reply, sizeof(reply), &length);
    if (status < 0)
        return status;
    classes.count = u32_at(reply);
    classes.reasons = u32_at(reply + 4);
    classes.well_formed = classes.reasons <= BROWSE_REASONS
                          && length == BROWSE_CLASSES_HEADER_BYTES + classes.reasons * GUARD_REASON_MAX + 4 * classes.count;
    u32 at = BROWSE_CLASSES_HEADER_BYTES;
    for (u32 r = 0; classes.well_formed && r < classes.reasons; r++, at += GUARD_REASON_MAX)
        snprintf(classes.table[r + 1], GUARD_REASON_MAX, "%s", (const char *)reply + at);
    for (u32 i = 0; classes.well_formed && i < classes.count && i < 20000; i++, at += 4)
    {
        classes.value[i] = u32_at(reply + at);
        classes.well_formed = (classes.value[i] >> 8 & 0xFF) <= classes.reasons && classes.value[i] >> 16 == 0;
    }
    return 0;
}

static void expect_class(u32 i, enum guard_class class, const char *reason)
{
    char what[256];
    snprintf(what, sizeof(what), "path %u: class %u", i, classes.value[i] & 0xFF);
    check(what, (classes.value[i] & 0xFF) == (u32)class);
    const char *found = classes.table[classes.value[i] >> 8 & 0xFF];
    snprintf(what, sizeof(what), "path %u: reason \"%s\"", i, found);
    check(what, strcmp(found, reason) == 0);
}

static void test_classes(void)
{
    // A copy's items into OPL's apps: a folder judged as made, a file as written with its .part and .bak.
    reset();
    add(setup.confirm, &setup.confirm_count, "hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF");
    add(setup.never, &setup.never_count, "hdd0:+OPL/APPS/DRV/usb.irx.bak");
    list_reset();
    list_add("New/");
    list_add("New/BOOT.ELF");
    list_add("OPL/OPNPS2LD.ELF");
    list_add("Loadout-Bay/");
    list_add("Loadout-Bay/x.elf");
    list_add("DRV/usb.irx");
    list_add("OPL/sub/deeper/");
    expect_status("a copy's items", classify("hdd0:+OPL/APPS"), 0);
    check("a copy's items: a whole reply", classes.well_formed && classes.count == 7);
    expect_class(0, GUARD_FREE, "");
    expect_class(1, GUARD_FREE, "");
    expect_class(2, GUARD_CONFIRM, "The PS2's start-up menu starts this file.");
    expect_class(3, GUARD_NEVER, "Loadout Bay keeps itself here.");
    expect_class(4, GUARD_NEVER, "Loadout Bay keeps itself here.");
    expect_class(5, GUARD_NEVER, "A launcher loads a driver under a name this change would use.");
    expect_class(6, GUARD_FREE, "");
    check("a copy's items: each reason once", classes.reasons == 3);

    // Upper and lower case, where the place tells them apart: a name beside a file a launcher starts asks, as its write
    // does; one that is a launcher's settings file only in another case is Never, as its write is refused (-EINVAL), and the
    // rest of the copy is answered all the same.
    reset();
    add(setup.configs, &setup.config_count, "mc0:/BOOT/FUNTUNA.CNF");
    add(setup.confirm, &setup.confirm_count, "mc0:/BOOT/ULE.ELF");
    list_reset();
    list_add("BOOT/ule.elf");
    list_add("BOOT/funtuna.cnf");
    list_add("boot/FUNTUNA.CNF");
    list_add("BOO%54/funtuna.cnf");
    list_add("BOOT/funtuna.cnf/");
    list_add("BOOT/FUNTUNA.CNF");
    expect_status("a card's settings file in another case", classify("mc0:/"), 0);
    expect_class(0, GUARD_CONFIRM, "The PS2's start-up menu starts this file.");
    for (u32 i = 1; i <= 4; i++)
        expect_class(i, GUARD_NEVER, "A launcher's settings file has this name with other capital letters, so Loadout doesn't write it.");
    check("the settings file itself asks", (classes.value[5] & 0xFF) == GUARD_CONFIRM);
    reset();
    add(setup.configs, &setup.config_count, "mass0:/A/FREEMCB.CNF");
    list_reset();
    list_add("A/freemcb.cnf");
    expect_status("the stick's settings file in another case", classify("mass0:/"), 0);
    check("on the stick it is that file, which asks", (classes.value[0] & 0xFF) == GUARD_CONFIRM);

    // A device's root, and escaped names in the folders a copy goes into.
    reset();
    setup.config_unparsed = 1;
    list_reset();
    list_add("RESCUE.ELF");
    list_add("A%5BB/x.ELF");
    expect_status("the stick", classify("mass0:/"), 0);
    expect_class(0, GUARD_NEVER, "The PS2 would start from this file on a USB stick, so Loadout doesn't make it.");
    expect_class(1, GUARD_CONFIRM, "Loadout couldn't read the launcher's settings, so this file might start the PS2.");

    // A memory card's question; a card's folder may have an odd name.
    reset();
    list_reset();
    list_add("BASLUS-21005KH2S00/");
    list_add("BASLUS-21005KH2S00/icon.sys");
    list_add("GTA%20SAVE%20/");
    expect_status("a card", classify("mc0:/"), 0);
    expect_class(0, GUARD_CONFIRM, "Loadout asks before it changes a memory card.");
    expect_class(1, GUARD_CONFIRM, "Loadout asks before it changes a memory card.");
    expect_class(2, GUARD_CONFIRM, "Loadout asks before it changes a memory card.");

    // At the top of a card that holds a FreeMcBoot multi-install a new folder is a save's and a new file FreeMcBoot's: a folder
    // is judged as made, a file as written.
    reset();
    setup.card_multi_install[0] = 1;
    list_reset();
    list_add("BASLUS-21005KH2S00/");
    list_add("loose.bin");
    expect_status("a multi-install card", classify("mc0:/"), 0);
    expect_class(0, GUARD_CONFIRM, "Loadout asks before it changes a memory card.");
    expect_class(1, GUARD_NEVER, "FreeMcBoot is set up on this memory card for several PS2 models, so Loadout changes only the saves on it.");

    // A bad path in the middle is -EINVAL for the whole request, and nothing is answered.
    static const char *const bad[] = {"", "/", "a/../b", "a/%ZZ", "x.", "a//b/..", "%2F", "x%00y"};
    for (size_t b = 0; b < sizeof(bad) / sizeof(bad[0]); b++)
    {
        reset();
        list_reset();
        list_add("ok.txt");
        list_add(bad[b]);
        list_add("ok2.txt");
        char what[64];
        snprintf(what, sizeof(what), "a bad path \"%s\" in the middle", bad[b]);
        expect_status(what, classify("hdd0:+MEDIA"), -EINVAL);
    }

    // A made name keeps today's rules: no escape off a card, and at most 64 bytes.
    list_reset();
    list_add("a%5Bb.txt");
    expect_status("an escaped new name off a card", classify("hdd0:+MEDIA"), -EINVAL);
    // A path past 255 bytes with the folder.
    list_reset();
    char deep[300];
    memset(deep, 0, sizeof(deep));
    for (int i = 0; i < 4; i++)
        strcat(deep, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/");
    strcat(deep, "x");
    list_add(deep);
    expect_status("a path too long", classify("hdd0:+MEDIA"), -EINVAL);
    // A list whose last path has no NUL.
    list_reset();
    list_add("ok.txt");
    list[list_length++] = 'x';
    expect_status("a list without its last NUL", classify("hdd0:+MEDIA"), -EINVAL);
    // An empty list: no path, no answer.
    list_reset();
    expect_status("an empty list", classify("hdd0:+MEDIA"), 0);
    check("an empty list: count 0", classes.count == 0 && classes.well_formed);
    // A card's name over 31 bytes.
    list_reset();
    list_add("ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456/");
    expect_status("a card's name too long", classify("mc0:/"), -EINVAL);

    // A file's name off a memory card as PATH_WRITE takes it: at most 59 bytes, so its .part and .bak are names too. A
    // folder's may have 64, as PATH_MKDIR's, and a file on a card the 31 of a new card file.
    char name[80];
    memset(name, 'n', sizeof(name));
    name[59] = '\0';
    list_reset();
    list_add(name);
    expect_status("a file's name of 59 bytes", classify("hdd0:+MEDIA"), 0);
    name[59] = 'n';
    name[60] = '\0';
    list_reset();
    list_add(name);
    expect_status("a file's name of 60 bytes", classify("hdd0:+MEDIA"), -EINVAL);
    list_reset();
    list_add("ok.txt");
    list_add(name);
    expect_status("a file's name of 60 bytes on the stick, after another", classify("mass0:/"), -EINVAL);
    name[60] = '/';
    name[61] = '\0';
    list_reset();
    list_add(name);
    expect_status("a folder's name of 60 bytes", classify("hdd0:+MEDIA"), 0);
    list_reset();
    list_add("ABCDEFGHIJKLMNOPQRSTUVWXYZ01234");
    expect_status("a card's file of 31 bytes", classify("mc0:/APPS"), 0);
}

static void test_classes_pages(void)
{
    // As many paths as a request holds: the reply answers what fits and says how many, and the rest is asked again.
    reset();
    list_reset();
    for (int i = 0; i < 20000; i++)
        list_add("a");
    check("the list fits a request", list_length <= 66048 - 260);
    expect_status("many paths", classify("hdd0:+MEDIA"), 0);
    check("many paths: a whole reply", classes.well_formed);
    // While a reply is made its values stand after the room the most reasons take: each answered one is there, and one
    // more would not be.
    u32 values_at = BROWSE_CLASSES_HEADER_BYTES + BROWSE_REASONS * GUARD_REASON_MAX;
    check("many paths: what fits", classes.count > 0 && classes.count < 20000 && values_at + 4 * classes.count <= BROWSE_REPLY_MAX
                                       && values_at + 4 * (classes.count + 1) > BROWSE_REPLY_MAX);

    // Sixteen paths, each with a reason of its own: the table holds fifteen, so the reply answers the first fifteen, and
    // the sixteenth is asked again on its own. A memory card that holds a FreeMcBoot multi-install, with an icon exploit
    // and the original OpenTuna, gives that many.
    static const struct
    {
        const char *path;
        enum guard_class class;
        const char *reason;
    } sixteen[] = {
        {"BAEXEC-SYSTEM/x", GUARD_NEVER, "The PS2 can start from this memory card folder, and changing it can stop it from starting."},
        {"SYS-CONF/x.IRX", GUARD_NEVER, "FreeMcBoot needs this file to start the PS2."},
        {"SYS-CONF/osdsys.bin", GUARD_NEVER, "OSDMenu starts the PS2's menu from this file."},
        {"PS2BBL/x.IRX", GUARD_NEVER, "PS2BBL loads this driver when the PS2 starts."},
        {"BOOT/x", GUARD_NEVER, "This memory card starts the PS2 through this folder."},
        {"APPS/ULE.ELF", GUARD_NEVER, "OpenTuna starts this file from this memory card."},
        {"SYS-CONF/notes.txt", GUARD_NEVER, "FreeMcBoot's installer put this folder on the card for several PS2 models."},
        {"OPL/conf_opl.cfg", GUARD_NEVER, "OPL keeps its settings in this file, on a card set up for several PS2 models."},
        {"loose.bin", GUARD_NEVER,
         "FreeMcBoot is set up on this memory card for several PS2 models, so Loadout changes only the saves on it."},
        {"SAVE/a.bin", GUARD_CONFIRM, "The PS2's start-up menu starts this file."},
        {"SAVE/b.CNF", GUARD_CONFIRM, "A launcher reads its settings from this file."},
        {"SAVE/c.bin", GUARD_NEVER, "A launcher loads this driver when the PS2 starts."},
        {"SAVE/d.bin", GUARD_NEVER, "A launcher loads a driver under a name this change would use."},
        {"SAVE/f.txt", GUARD_CONFIRM, "Loadout asks before it changes a memory card."},
        {"BAY/loadout-bay.elf", GUARD_CONFIRM, "You start Loadout Bay from this file."},
        {"SAVE/z.KELF", GUARD_CONFIRM, "Loadout couldn't read the launcher's settings, so this file might start the PS2."},
    };
    reset();
    setup.card_multi_install[0] = 1;
    setup.card_icon_exploit[0] = 1;
    setup.card_opentuna[0] = 1;
    setup.config_unparsed = 1;
    setup.bay = must_decode("mc0:/BAY/loadout-bay.elf");
    setup.bay_known = 1;
    add(setup.confirm, &setup.confirm_count, "mc0:/SAVE/a.bin");
    add(setup.configs, &setup.config_count, "mc0:/SAVE/b.CNF");
    add(setup.never, &setup.never_count, "mc0:/SAVE/c.bin");
    add(setup.never, &setup.never_count, "mc0:/SAVE/d.bin.bak");
    list_reset();
    for (size_t i = 0; i < 16; i++)
        list_add(sixteen[i].path);
    expect_status("sixteen reasons", classify("mc0:/"), 0);
    check("sixteen reasons: a whole reply", classes.well_formed);
    check("sixteen reasons: fifteen answered", classes.count == 15 && classes.reasons == BROWSE_REASONS);
    for (u32 i = 0; i < 15 && i < classes.count; i++)
        expect_class(i, sixteen[i].class, sixteen[i].reason);
    list_reset();
    list_add(sixteen[15].path);
    expect_status("sixteen reasons: the sixteenth again", classify("mc0:/"), 0);
    check("sixteen reasons: the sixteenth answered", classes.well_formed && classes.count == 1 && classes.reasons == 1);
    expect_class(0, sixteen[15].class, sixteen[15].reason);
}

// How long 500 entries take to judge with 512 launch targets, and the reply's size: the report's numbers.
static void measure(void)
{
    reset();
    for (int i = 0; i < GUARD_LIST_MAX; i++)
    {
        char target[64];
        snprintf(target, sizeof(target), "hdd0:+OPL/APPS/App%03d/BOOT%03d.ELF", i, i);
        add(setup.confirm, &setup.confirm_count, target);
    }
    fake_reset();
    fake_add("pfs0:", 1);
    for (int i = 0; i < 500; i++)
    {
        char name[48];
        snprintf(name, sizeof(name), "pfs0:/App%03d", i);
        fake_add(name, 1);
    }
    clock_t start = clock();
    expect_status("500 entries", browse("hdd0:+OPL/APPS", "pfs0:", 0), 0);
    double seconds = (double)(clock() - start) / CLOCKS_PER_SEC;
    check("500 entries: all", got.count == 500 && got.well_formed);
    expect_entry("App007", GUARD_CONFIRM, "A launcher starts a file inside this folder.", 0);
    printf("browse: 500 folders with 512 launch targets judged in %.3f s on this PC; the reply is %u bytes\n", seconds,
           got.length);
}

// --- The USB stick's mark in PATH_BROWSE's header, and PLACE_SPACE ---

static unsigned long long u64_at(const u8 *at)
{
    return (unsigned long long)u32_at(at) | (unsigned long long)u32_at(at + 4) << 32;
}

// PATH_BROWSE's header ends with the USB stick's mark, read with nothing counted, so Loadout's later change can be compared
// with the stick it showed; all 0 off the stick. The table and the entries follow the 32 bytes.
static void test_stick_header(void)
{
    reset();
    fake_reset();
    fake_add("mass0:/", 1);
    fake_add_file("mass0:/a.txt", 5, 1);
    struct guard_path folder = must_decode("mass0:/");
    page.stick.clusters = 7;
    page.stick.cluster = 7;
    page.stick.serial = 7;
    expect_status("a page on the stick", browse_start(&page, &setup, &folder, 0, reply, sizeof(reply)), 0);
    check("a new page has no mark", page.stick.clusters == 0 && page.stick.cluster == 0 && page.stick.serial == 0);
    page.stick.clusters = 1953124;
    page.stick.cluster = 8192;
    page.stick.serial = 0x5A3C1E07u;
    lister.io = "mass0:/";
    lister.index = 0;
    expect_status("its listing", browse_fill(&page, fake_next, NULL), 0);
    read_reply(browse_end(&page));
    check("the header is 32 bytes", BROWSE_HEADER_BYTES == 32);
    check("a page with the mark reads whole", got.well_formed && got.count == 1 && strcmp(got.name[0], "a.txt") == 0);
    check("the stick's clusters at 20", u32_at(reply + 20) == 1953124);
    check("the bytes in a cluster at 24", u32_at(reply + 24) == 8192);
    check("the serial at 28", u32_at(reply + 28) == 0x5A3C1E07u);

    fake_add("pfs0:/", 1);
    fake_add_file("pfs0:/b.txt", 5, 1);
    expect_status("a page off the stick", browse("hdd0:+OPL", "pfs0:/", 0), 0);
    check("off the stick: no mark", got.well_formed && u32_at(reply + 20) == 0 && u32_at(reply + 24) == 0 &&
                                        u32_at(reply + 28) == 0);
    fake_reset();
}

static u8 place_request[PATHS_FIELDS_BYTES + 8];

// PLACE_SPACE of path with flags, length bytes long (PATHS_FIELDS_BYTES when 0): the status, the root in *root.
static int place(const char *path, u32 flags, u32 length, struct guard_path *root)
{
    memset(place_request, 0, sizeof(place_request));
    place_request[0] = (u8)flags;
    memcpy(place_request + 4, path, strlen(path));
    memset(root, 0x5A, sizeof(*root));
    return browse_place_request(place_request, length == 0 ? PATHS_FIELDS_BYTES : length, root);
}

static void expect_root(const char *path, enum guard_device device, const char *partition)
{
    struct guard_path root;
    char what[96];
    snprintf(what, sizeof(what), "PLACE_SPACE of %s", path);
    expect_status(what, place(path, 0, 0, &root), 0);
    check(what, root.device == device && strcmp(root.partition, partition) == 0 && root.inner[0] == '\0');
}

static void expect_refused(const char *what, const char *path, u32 flags, u32 length)
{
    struct guard_path root;
    expect_status(what, place(path, flags, length, &root), -EINVAL);
}

// PLACE_SPACE's request names a place's root and nothing else; its reply is 32 bytes in the layout docs/bay-protocol.md
// gives, from each place's own figures.
static void test_place_space(void)
{
    expect_root("mass0:/", GUARD_MASS, "");
    expect_root("MASS0:/", GUARD_MASS, "");
    expect_root("mc0:/", GUARD_MC0, "");
    expect_root("mc1:/", GUARD_MC1, "");
    expect_root("hdd0:+OPL", GUARD_HDD, "+OPL");
    expect_root("hdd0:__common", GUARD_HDD, "__common");
    expect_refused("a folder on the stick", "mass0:/APPS", 0, 0);
    expect_refused("a folder in a partition", "hdd0:+OPL/APPS", 0, 0);
    expect_refused("a file on a card", "mc0:/BOOT/BOOT.ELF", 0, 0);
    expect_refused("the disk without a partition", "hdd0:", 0, 0);
    expect_refused("another device", "host:/", 0, 0);
    expect_refused("no path", "", 0, 0);
    expect_refused("a flag", "mass0:/", 1, 0);
    expect_refused("a request a byte short", "mass0:/", 0, PATHS_FIELDS_BYTES - 1);
    expect_refused("a request a byte long", "mass0:/", 0, PATHS_FIELDS_BYTES + 1);
    struct guard_path root;
    memset(place_request, 'a', sizeof(place_request));
    memset(place_request, 0, 4);
    expect_status("a path field without its end", browse_place_request(place_request, PATHS_FIELDS_BYTES, &root), -EINVAL);

    struct browse_room room;
    u8 out[BROWSE_PLACE_REPLY_BYTES + 4];
    struct paths_mark mark = {1953124, 8192, 0x5A3C1E07u};
    memset(&room, 0x5A, sizeof(room));
    browse_stick_room(&mark, 1000000, &room);
    memset(out, 0xEE, sizeof(out));
    browse_place_reply(&room, out);
    check("the stick: its total", u64_at(out) == 1953124ull * 8192);
    check("the stick: its free bytes", u64_at(out + 8) == 1000000ull * 8192);
    check("the stick: its cluster", u32_at(out + 16) == 8192);
    check("the stick: it opens", u32_at(out + 20) == BROWSE_PLACE_OPENS);
    check("the stick: its serial", u32_at(out + 24) == 0x5A3C1E07u);
    check("the stick: the last field 0", u32_at(out + 28) == 0);
    check("the reply is 32 bytes", out[32] == 0xEE && BROWSE_PLACE_REPLY_BYTES == 32);
    struct paths_mark huge = {0xFFFFFFF0u, 32768, 1};
    browse_stick_room(&huge, 0xFFFFFFF0u, &room);
    browse_place_reply(&room, out);
    check("a stick of 128 TiB doesn't overflow", u64_at(out) == 0xFFFFFFF0ull * 32768 && u64_at(out + 8) == 0xFFFFFFF0ull * 32768);

    memset(&room, 0x5A, sizeof(room));
    browse_card_room(8000, &room);
    browse_place_reply(&room, out);
    check("a card: no total", u64_at(out) == 0);
    check("a card: its free bytes", u64_at(out + 8) == 8000ull * 1024);
    check("a card: 1 KiB clusters", u32_at(out + 16) == 1024);
    check("a card: it opens, no serial", u32_at(out + 20) == BROWSE_PLACE_OPENS && u32_at(out + 24) == 0 && u32_at(out + 28) == 0);

    memset(&room, 0x5A, sizeof(room));
    browse_partition_room(128ull << 20, 1, 8192, 1000, &room);
    browse_place_reply(&room, out);
    check("a partition: its total", u64_at(out) == 128ull << 20);
    check("a partition: its free zones' bytes", u64_at(out + 8) == 8192000ull);
    check("a partition: its zone", u32_at(out + 16) == 8192);
    check("a partition: it opens", u32_at(out + 20) == BROWSE_PLACE_OPENS && u32_at(out + 24) == 0);
    browse_partition_room(40ull << 30, 1, 65536, 0xFFFFFFFFu, &room);
    browse_place_reply(&room, out);
    check("a partition's free bytes don't overflow", u64_at(out + 8) == 0xFFFFFFFFull * 65536);
    memset(&room, 0x5A, sizeof(room));
    browse_partition_room(128ull << 20, 0, 8192, 1000, &room);
    browse_place_reply(&room, out);
    check("a partition that doesn't mount: its total", u64_at(out) == 128ull << 20);
    check("a partition that doesn't mount: nothing else", u64_at(out + 8) == 0 && u32_at(out + 16) == 0 &&
                                                               u32_at(out + 20) == 0 && u32_at(out + 24) == 0);
}

// The hard disk's partition list as the APA driver lists hdd0:, in disk order, each sub-partition under its main
// partition's name: the PS2's own system partitions first, +OPL, whose two sub-partitions come at the end, a partition no
// PFS was made in, one whose PFS is broken, one of 32 GiB in one piece, and a sub-partition whose main partition isn't
// listed.
struct part
{
    const char *name;
    int sub;
    u32 sectors;
};
static const struct part part_list[] = {
    {"__mbr", 0, 0x40000},   {"__net", 0, 0x40000},      {"__system", 0, 0x100000}, {"__sysconf", 0, 0x40000},
    {"+OPL", 0, 0x40000},    {"__common", 0, 0x100000},  {"+DATA", 0, 0x200000},    {"+BROKEN", 0, 0x40000},
    {"+BIG", 0, 0x4000000},  {"+ORPHAN", 1, 0x40000},    {"+OPL", 1, 0x40000},      {"+OPL", 1, 0x80000},
};
#define PART_LIST_COUNT ((int)(sizeof(part_list) / sizeof(part_list[0])))
static const struct part *parts = part_list;
static int part_count = PART_LIST_COUNT;
static int part_at;          // the next entry the list gives
static int part_fails_at;    // the entry whose read fails with -EIO (1 is the first), or 0
static int part_mounts;      // the mounts asked for
static int part_mount_at;    // where the list was at the last mount
static int part_mount_status;
static int part_zones_status;

// The driver's read of the list (parts_dread): the length of the name, 0 for an empty one.
static int part_read(void *context, struct parts_entry *entry)
{
    (void)context;
    if (part_fails_at > 0 && part_at + 1 == part_fails_at)
        return -EIO;
    if (part_at >= part_count)
        return 0;
    snprintf(entry->name, sizeof(entry->name), "%s", parts[part_at].name);
    entry->sub = parts[part_at].sub;
    entry->sectors = parts[part_at].sectors;
    entry->type = PARTS_TYPE_FILES;
    part_at++;
    return (int)strlen(entry->name);
}

// The list from its start.
static struct parts_list *part_open(void)
{
    static struct parts_list list;
    memset(&list, 0, sizeof(list));
    list.dread = part_read;
    part_at = 0;
    return &list;
}

static int part_mount(void *context)
{
    (void)context;
    part_mounts++;
    part_mount_at = part_at;
    return part_mount_status;
}

static int part_zones(void *context, u32 *zone_bytes, u32 *free_zones)
{
    (void)context;
    *zone_bytes = 8192;
    *free_zones = 1000;
    return part_zones_status;
}

static const struct browse_partition_calls part_calls = {part_mount, part_zones};

// PLACE_SPACE's room of partition, whose mount answers mount_status: the status, the room in *room.
static int part_place(const char *partition, int mount_status, struct browse_room *room)
{
    part_fails_at = 0;
    part_mounts = 0;
    part_mount_at = -1;
    part_mount_status = mount_status;
    part_zones_status = 0;
    memset(room, 0x5A, sizeof(*room));
    return browse_partition_place(part_open(), &part_calls, NULL, partition, room);
}

// PLACE_SPACE of a partition takes its total from the partition list, read whole before the mount, so every partition
// listed has one: one that doesn't mount, whatever its driver answers (no PFS, a broken PFS, a PS2 system partition that
// wants its password, as __mbr), answers 0 with its total and the flag clear, where dev.269 opened the partition for its
// total and answered __mbr -EACCES, which Loadout read as the hard disk's error.
static void test_partition_place(void)
{
    struct browse_room room;
    char what[96];
    expect_status("+OPL", part_place("+OPL", 0, &room), 0);
    check("+OPL: its total with its two sub-partitions", room.total == 0x100000ull * 512);
    check("+OPL: its free zones, its zone, it opens",
          room.free == 8192ull * 1000 && room.unit == 8192 && room.flags == BROWSE_PLACE_OPENS && room.serial == 0);
    check("+OPL: the list read to its end, then one mount", part_mounts == 1 && part_mount_at == PART_LIST_COUNT);
    expect_status("a partition of 32 GiB in one piece", part_place("+BIG", 0, &room), 0);
    check("its total in 64 bits", room.total == 32ull << 30 && room.flags == BROWSE_PLACE_OPENS);

    static const struct
    {
        const char *partition;
        int mount_status;
        u64 total;
    } closed[] = {
        {"__mbr", -EACCES, 128ull << 20},    {"__system", -EACCES, 512ull << 20}, {"__sysconf", -EACCES, 128ull << 20},
        {"+DATA", -EINVAL, 1ull << 30},      {"+BROKEN", -EIO, 128ull << 20},     {"__net", -EACCES, 128ull << 20},
    };
    for (size_t i = 0; i < sizeof(closed) / sizeof(closed[0]); i++)
    {
        snprintf(what, sizeof(what), "%s, which doesn't mount (%d)", closed[i].partition, closed[i].mount_status);
        expect_status(what, part_place(closed[i].partition, closed[i].mount_status, &room), 0);
        snprintf(what, sizeof(what), "%s: its total, nothing free, no unit, the flag clear", closed[i].partition);
        check(what, room.total == closed[i].total && room.free == 0 && room.unit == 0 && room.flags == 0 && room.serial == 0);
    }

    // No such partition: no mount asked. The names are the driver's, exact, and a sub-partition alone is no partition.
    static const char *const missing[] = {"+NONE", "+opl", "OPL", "+OP", "+OPL ", " +OPL", "__mb", "+ORPHAN"};
    for (size_t i = 0; i < sizeof(missing) / sizeof(missing[0]); i++)
    {
        snprintf(what, sizeof(what), "no partition \"%s\"", missing[i]);
        expect_status(what, part_place(missing[i], 0, &room), -ENOENT);
        check(what, part_mounts == 0);
    }

    // A list that fails, before +OPL or between it and its sub-partitions: its error, nothing mounted.
    static const int fails_at[] = {2, PART_LIST_COUNT};
    for (size_t i = 0; i < sizeof(fails_at) / sizeof(fails_at[0]); i++)
    {
        part_place("+OPL", 0, &room);
        part_fails_at = fails_at[i];
        part_mounts = 0;
        snprintf(what, sizeof(what), "a list that fails at its entry %d", fails_at[i]);
        expect_status(what, browse_partition_place(part_open(), &part_calls, NULL, "+OPL", &room), -EIO);
        check(what, part_mounts == 0);
    }

    // The mounted partition's zones that fail: their error.
    part_place("+OPL", 0, &room);
    part_zones_status = -EIO;
    expect_status("zones that fail", browse_partition_place(part_open(), &part_calls, NULL, "+OPL", &room), -EIO);

    // The total alone.
    u64 total = 0;
    part_fails_at = 0;
    expect_status("the total alone", browse_partition_total(part_open(), "__net", &total), 0);
    check("the total alone: __net's", total == 128ull << 20 && part_at == PART_LIST_COUNT);

    // A partition without a name is no end of the list: dev.273 took the driver's 0 for its empty name as one, so a
    // partition after it was -ENOENT, and one with a sub-partition after it was told smaller than it is.
    static const struct part nameless[] = {
        {"__mbr", 0, 0x40000}, {"+OPL", 0, 0x40000}, {"", 0, 0x40000}, {"+AFTER", 0, 0x40000}, {"+OPL", 1, 0x80000},
    };
    parts = nameless;
    part_count = 5;
    expect_status("a partition after a nameless one", part_place("+AFTER", 0, &room), 0);
    check("a partition after a nameless one: its total", room.total == 128ull << 20 && part_mounts == 1);
    expect_status("a sub-partition after a nameless one", part_place("+OPL", 0, &room), 0);
    check("a sub-partition after a nameless one: in the total", room.total == 384ull << 20);
    parts = part_list;
    part_count = PART_LIST_COUNT;
}

int main(void)
{
    test_stick_header();
    test_place_space();
    test_partition_place();
    test_entry_classes();
    test_replaced_entries();
    test_card_entries();
    test_new_entries();
    test_left_out();
    test_pages();
    test_full_table();
    test_failing_listing();
    test_classes();
    test_classes_pages();
    measure();

    if (failures)
    {
        printf("browse: %d failure(s)\n", failures);
        return 1;
    }
    printf("browse: all passed\n");
    return 0;
}
