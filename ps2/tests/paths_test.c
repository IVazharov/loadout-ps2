// Tests of paths.c's pure part built for the PC: `make -C ps2 test`. The folder walks run against a small
// file system in memory that, like PFS may, moves a renamed entry to the end of its folder's listing.

#include "paths.h"

#include <errno.h>
#include <stdio.h>
#include <string.h>
#include <strings.h>

static int failures;

// Big structs live here, as on the PS2, not on the stack.
static struct guard_setup setup;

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

static struct guard_path must_parse(const char *text)
{
    struct guard_path path;
    memset(&path, 0, sizeof(path));
    if (guard_parse(text, &path) != 0)
    {
        printf("FAIL parse of %s\n", text);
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
    list[(*count)++] = must_parse(text);
}

// --- Requests ---

static void put_u32(unsigned char *at, unsigned long value)
{
    at[0] = (unsigned char)value;
    at[1] = (unsigned char)(value >> 8);
    at[2] = (unsigned char)(value >> 16);
    at[3] = (unsigned char)(value >> 24);
}

static unsigned char payload[PATHS_FIELDS_BYTES + PATHS_PATH_BYTES + 16];

static void make_request(unsigned long flags, const char *path)
{
    memset(payload, 0, sizeof(payload));
    put_u32(payload, flags);
    memcpy(payload + 4, path, strlen(path));
}

static void test_requests(void)
{
    u32 flags = 99;
    const char *path = NULL;
    // The flags most commands take: the user's yes only.
    const u32 yes = PATHS_FLAG_CONFIRMED;

    make_request(PATHS_FLAG_CONFIRMED, "hdd0:+OPL/APPS/x");
    expect_status("request", paths_request(payload, PATHS_FIELDS_BYTES + 4, 4, 1, yes, &flags, &path), 0);
    check("request flags", flags == PATHS_FLAG_CONFIRMED);
    check("request path", path != NULL && strcmp(path, "hdd0:+OPL/APPS/x") == 0);
    check("path field is the payload's", path == (const char *)payload + 4);

    expect_status("exact size, one byte more", paths_request(payload, PATHS_FIELDS_BYTES + 5, 4, 1, yes, &flags, &path),
                  -EINVAL);
    expect_status("exact size, one byte less", paths_request(payload, PATHS_FIELDS_BYTES + 3, 4, 1, yes, &flags, &path),
                  -EINVAL);
    expect_status("no fields at all", paths_request(payload, 0, 0, 1, yes, &flags, &path), -EINVAL);
    check("a refused request has no path", path == NULL);
    expect_status("at least: a write's first byte",
                  paths_request(payload, PATHS_FIELDS_BYTES + 5, 5, 0, yes, &flags, &path), 0);
    expect_status("at least: more", paths_request(payload, PATHS_FIELDS_BYTES + 5000, 5, 0, yes, &flags, &path), 0);
    expect_status("at least: no data", paths_request(payload, PATHS_FIELDS_BYTES + 4, 5, 0, yes, &flags, &path),
                  -EINVAL);

    make_request(0, "hdd0:+OPL/x");
    memset(payload + 4, 'a', PATHS_PATH_BYTES);
    expect_status("a path field without a NUL", paths_request(payload, PATHS_FIELDS_BYTES, 0, 1, yes, &flags, &path),
                  -EINVAL);
    check("field without a NUL", paths_field(payload + 4) == NULL);
    payload[4 + PATHS_PATH_BYTES - 1] = '\0';
    expect_status("a NUL in the last byte", paths_request(payload, PATHS_FIELDS_BYTES, 0, 1, yes, &flags, &path), 0);
    check("255-byte text", path != NULL && strlen(path) == PATHS_PATH_BYTES - 1);

    make_request(0x2, "hdd0:+OPL/x");
    expect_status("an unknown flag", paths_request(payload, PATHS_FIELDS_BYTES, 0, 1, yes, &flags, &path), -EINVAL);
    make_request(0x80000001ul, "hdd0:+OPL/x");
    expect_status("a high unknown flag", paths_request(payload, PATHS_FIELDS_BYTES, 0, 1, yes, &flags, &path), -EINVAL);

    // "All names" is PATH_LIST's own flag: another command refuses it.
    make_request(PATHS_FLAG_ALL_NAMES, "mc0:/");
    expect_status("all names on PATH_LIST",
                  paths_request(payload, PATHS_FIELDS_BYTES + 4, 4, 1, yes | PATHS_FLAG_ALL_NAMES, &flags, &path), 0);
    check("all names' flag", flags == PATHS_FLAG_ALL_NAMES);
    expect_status("all names elsewhere", paths_request(payload, PATHS_FIELDS_BYTES, 0, 1, yes, &flags, &path), -EINVAL);
    make_request(0x2, "mc0:/");
    expect_status("bit 1 on PATH_LIST",
                  paths_request(payload, PATHS_FIELDS_BYTES + 4, 4, 1, yes | PATHS_FLAG_ALL_NAMES, &flags, &path),
                  -EINVAL);

    // PATH_RENAME: a second path field after the first, checked the same way.
    make_request(0, "hdd0:+OPL/a");
    memcpy(payload + PATHS_FIELDS_BYTES, "hdd0:+OPL/b", 11);
    expect_status("rename request",
                  paths_request(payload, PATHS_FIELDS_BYTES + PATHS_PATH_BYTES, PATHS_PATH_BYTES, 1, yes, &flags,
                                &path),
                  0);
    check("second field", paths_field(payload + PATHS_FIELDS_BYTES) != NULL
                              && strcmp(paths_field(payload + PATHS_FIELDS_BYTES), "hdd0:+OPL/b") == 0);
}

static void test_statuses(void)
{
    expect_status("Free", paths_status(GUARD_FREE, 0), 0);
    expect_status("Free confirmed", paths_status(GUARD_FREE, PATHS_FLAG_CONFIRMED), 0);
    expect_status("Confirm", paths_status(GUARD_CONFIRM, 0), -ECANCELED);
    expect_status("Confirm confirmed", paths_status(GUARD_CONFIRM, PATHS_FLAG_CONFIRMED), 0);
    expect_status("Never", paths_status(GUARD_NEVER, 0), -EACCES);
    expect_status("Never confirmed", paths_status(GUARD_NEVER, PATHS_FLAG_CONFIRMED), -EACCES);

    enum guard_class class = GUARD_FREE;
    char reason[GUARD_REASON_MAX] = "";
    paths_strictest(&class, reason, GUARD_FREE, "free");
    check("Free over Free keeps no reason", class == GUARD_FREE && reason[0] == '\0');
    paths_strictest(&class, reason, GUARD_CONFIRM, "first confirm");
    paths_strictest(&class, reason, GUARD_CONFIRM, "second confirm");
    check("the first reason of a class stays", class == GUARD_CONFIRM && strcmp(reason, "first confirm") == 0);
    paths_strictest(&class, reason, GUARD_NEVER, "never");
    paths_strictest(&class, reason, GUARD_CONFIRM, "later confirm");
    paths_strictest(&class, reason, GUARD_FREE, "later free");
    check("Never wins and stays", class == GUARD_NEVER && strcmp(reason, "never") == 0);
}

// --- Names ---

static void test_names(void)
{
    char out[PATHS_PATH_BYTES + 16];
    struct guard_path path = must_parse("hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF");
    expect_status("pfs", paths_io(&path, "", out, sizeof(out)), 0);
    check("pfs path", strcmp(out, "pfs0:/APPS/OPL/OPNPS2LD.ELF") == 0);
    paths_io(&path, PATHS_PART, out, sizeof(out));
    check(".part name", strcmp(out, "pfs0:/APPS/OPL/OPNPS2LD.ELF.part") == 0);
    paths_io(&path, PATHS_BAK, out, sizeof(out));
    check(".bak name", strcmp(out, "pfs0:/APPS/OPL/OPNPS2LD.ELF.bak") == 0);
    expect_status("pfs too small", paths_io(&path, PATHS_PART, out, 32), -ENAMETOOLONG);
    path = must_parse("hdd0:+OPL");
    paths_io(&path, "", out, sizeof(out));
    check("partition root", strcmp(out, "pfs0:/") == 0);

    // Memory cards and the stick are opened by their own names.
    struct guard_path other = must_parse("MC1:/SYS-CONF/FREEMCB.CNF");
    expect_status("card", paths_io(&other, PATHS_PART, out, sizeof(out)), 0);
    check("card path", strcmp(out, "mc1:/SYS-CONF/FREEMCB.CNF.part") == 0);
    other = must_parse("mc0:/");
    paths_io(&other, "", out, sizeof(out));
    check("card root", strcmp(out, "mc0:/") == 0);
    other = must_parse("Mass0:/APPS/OPL-1.2-beta.elf");
    paths_io(&other, PATHS_BAK, out, sizeof(out));
    check("stick path", strcmp(out, "mass0:/APPS/OPL-1.2-beta.elf.bak") == 0);

    // A memory card keeps names of up to 32 bytes and cuts a longer one short: Loadout Bay takes up to 31, and a
    // file it writes there keeps room for ".part".
    char card_text[PATHS_PATH_BYTES];
    strcpy(card_text, "mc0:/");
    memset(card_text + 5, 'f', PATHS_CARD_NAME_MAX);
    strcpy(card_text + 5 + PATHS_CARD_NAME_MAX, "/x");
    other = must_parse(card_text);
    expect_status("31-byte card folder", paths_names_fit(&other), 0);
    strcpy(card_text + 5 + PATHS_CARD_NAME_MAX, "g/x");
    other = must_parse(card_text);
    expect_status("32-byte card folder", paths_names_fit(&other), -ENAMETOOLONG);
    strcpy(card_text, "mc1:/APPS/");
    memset(card_text + 10, 'n', PATHS_CARD_WRITE_NAME_MAX);
    card_text[10 + PATHS_CARD_WRITE_NAME_MAX] = '\0';
    other = must_parse(card_text);
    expect_status("26-byte card file", paths_write_name(&other), 0);
    expect_status("26-byte card name fits", paths_names_fit(&other), 0);
    strcat(card_text, "n");
    other = must_parse(card_text);
    expect_status("27-byte card file", paths_write_name(&other), -ENAMETOOLONG);
    // The disk and the stick take names of 64 bytes, and files of 59.
    strcpy(card_text, "mass0:/");
    memset(card_text + 7, 's', 64);
    card_text[71] = '\0';
    other = must_parse(card_text);
    expect_status("64-byte stick name", paths_names_fit(&other), 0);
    card_text[7 + PATHS_WRITE_NAME_MAX] = '\0';
    other = must_parse(card_text);
    expect_status("59-byte stick file", paths_write_name(&other), 0);

    expect_status("root is no file", paths_write_name(&path), -EINVAL);
    char text[PATHS_PATH_BYTES];
    strcpy(text, "hdd0:+OPL/APPS/");
    memset(text + 15, 'a', PATHS_WRITE_NAME_MAX);
    text[15 + PATHS_WRITE_NAME_MAX] = '\0';
    path = must_parse(text);
    expect_status("59-byte name", paths_write_name(&path), 0);
    strcat(text, "b");
    path = must_parse(text);
    expect_status("60-byte name", paths_write_name(&path), -ENAMETOOLONG);

    struct guard_path a = must_parse("hdd0:+OPL/APPS/X/a.elf");
    struct guard_path b = must_parse("hdd0:+OPL/APPS/X/b.elf");
    check("same folder", paths_same_folder(&a, &b));
    b = must_parse("hdd0:+OPL/APPS/Y/a.elf");
    check("other folder", !paths_same_folder(&a, &b));
    b = must_parse("hdd0:+OPL/APPS/X/sub/a.elf");
    check("a subfolder", !paths_same_folder(&a, &b));
    b = must_parse("hdd0:+OPL/APPS/x/b.elf");
    check("folder in another case", !paths_same_folder(&a, &b));
    b = must_parse("hdd0:+OPL2/APPS/X/b.elf");
    check("other partition", !paths_same_folder(&a, &b));
    a = must_parse("hdd0:+OPL/a");
    b = must_parse("hdd0:+OPL/b");
    check("same root", paths_same_folder(&a, &b));
    b = must_parse("hdd0:+OPL/APPS/a");
    check("root and a folder", !paths_same_folder(&a, &b));
    a = must_parse("mass0:/a");
    b = must_parse("hdd0:+OPL/b");
    check("other device", !paths_same_folder(&a, &b));
}

static void test_apps_and_spelling(void)
{
    reset();
    struct guard_path path = must_parse("hdd0:+OPL/APPS/wLaunchELF");
    check("an app's folder", paths_in_app(&setup, &path));
    path = must_parse("hdd0:+opl/apps/wLaunchELF/BOOT.ELF");
    check("in an app, any case", paths_in_app(&setup, &path));
    path = must_parse("hdd0:+OPL/APPS");
    check("APPS itself", !paths_in_app(&setup, &path));
    path = must_parse("hdd0:+OPL/ART/x.png");
    check("ART", !paths_in_app(&setup, &path));
    path = must_parse("hdd0:+OPL/APPSX/y");
    check("APPSX", !paths_in_app(&setup, &path));
    path = must_parse("hdd0:+OPL2/APPS/y");
    check("another partition", !paths_in_app(&setup, &path));
    strcpy(setup.opl_partition, "__common");
    path = must_parse("hdd0:__common/OPL/APPS/y");
    check("OPL/APPS in __common", paths_in_app(&setup, &path));
    path = must_parse("hdd0:__common/APPS/y");
    check("APPS at __common's root", !paths_in_app(&setup, &path));

    reset();
    add(setup.configs, &setup.config_count, "hdd0:__sysconf/FMCB/FREEHDB.CNF");
    add(setup.confirm, &setup.confirm_count, "hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF");
    path = must_parse("hdd0:__SYSCONF/fmcb/freehdb.cnf");
    paths_canonical(&setup, &path);
    check("a config takes its spelling",
          strcmp(path.partition, "__sysconf") == 0 && strcmp(path.inner, "FMCB/FREEHDB.CNF") == 0);
    path = must_parse("hdd0:+opl/apps/opl/opnps2ld.elf");
    paths_canonical(&setup, &path);
    check("a launch target takes its spelling",
          strcmp(path.partition, "+OPL") == 0 && strcmp(path.inner, "APPS/OPL/OPNPS2LD.ELF") == 0);
    path = must_parse("hdd0:+opl/apps/new/BOOT.ELF");
    paths_canonical(&setup, &path);
    check("OPL's partition takes its name",
          strcmp(path.partition, "+OPL") == 0 && strcmp(path.inner, "apps/new/BOOT.ELF") == 0);
    path = must_parse("hdd0:__common/x");
    paths_canonical(&setup, &path);
    check("another partition stays", strcmp(path.partition, "__common") == 0 && strcmp(path.inner, "x") == 0);
}

// --- Classes ---

static void expect_write(const char *text, enum guard_class expected)
{
    char reason[GUARD_REASON_MAX];
    struct guard_path path = must_parse(text);
    enum guard_class got = paths_write_class(&setup, &path, reason);
    if (got != expected || (expected != GUARD_FREE && reason[0] == '\0'))
    {
        printf("FAIL write %s: class %d (\"%s\"), expected %d\n", text, (int)got, reason, (int)expected);
        failures++;
    }
}

static void expect_delete(const char *text, enum guard_class expected, int expected_keep)
{
    char reason[GUARD_REASON_MAX];
    int keep = -1;
    struct guard_path path = must_parse(text);
    enum guard_class got = paths_delete_class(&setup, &path, &keep, reason);
    if (got != expected || (expected != GUARD_NEVER && keep != expected_keep)
        || (expected != GUARD_FREE && reason[0] == '\0'))
    {
        printf("FAIL delete %s: class %d keep %d (\"%s\"), expected %d keep %d\n", text, (int)got, keep, reason,
               (int)expected, expected_keep);
        failures++;
    }
}

static void test_classes(void)
{
    reset();
    add(setup.configs, &setup.config_count, "hdd0:__sysconf/FMCB/FREEHDB.CNF");
    add(setup.confirm, &setup.confirm_count, "hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF");
    add(setup.never, &setup.never_count, "hdd0:+OPL/APPS/X/drv.IRX.part");
    add(setup.confirm, &setup.confirm_count, "hdd0:+OPL/APPS/X/menu.ELF.bak");

    expect_write("hdd0:+OPL/APPS/wLaunchELF/BOOT.ELF", GUARD_FREE);
    expect_write("hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf", GUARD_NEVER);
    expect_write("hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF", GUARD_CONFIRM);
    // The target is judged, not its .part: a launcher's settings in __sysconf can be written with a yes.
    expect_write("hdd0:__sysconf/FMCB/FREEHDB.CNF", GUARD_CONFIRM);
    expect_write("hdd0:__sysconf/FMCB/OTHER.CNF", GUARD_NEVER);
    expect_write("hdd0:__system/osd/osdmain.elf", GUARD_NEVER);
    // But a name the write makes beside it is judged by the launchers' lists too.
    expect_write("hdd0:+OPL/APPS/X/drv.IRX", GUARD_NEVER);
    expect_write("hdd0:+OPL/APPS/X/menu.ELF", GUARD_CONFIRM);
    expect_write("hdd0:+OPL/APPS/X/other.ELF", GUARD_FREE);
    // Reading is never judged here; memory cards are judged as the guard does.
    expect_write("mc0:/BOOT/x", GUARD_CONFIRM);
    expect_write("mc0:/SYS-CONF/USBD.IRX", GUARD_NEVER);
    expect_write("mass0:/APPS/OPL-1.2-beta.elf", GUARD_FREE);
    expect_write("mass0:/RESCUE.ELF", GUARD_NEVER);
    expect_write("hdd0:__common/OPL/x", GUARD_NEVER);

    // Deleting: an app's files are Free; elsewhere in OPL's partition a yes is needed, and the file goes.
    expect_delete("hdd0:+OPL/APPS/wLaunchELF/BOOT.ELF", GUARD_FREE, 0);
    expect_delete("hdd0:+OPL/APPS/wLaunchELF", GUARD_FREE, 0);
    expect_delete("hdd0:+OPL/ART/SLUS_200.43_COV.png", GUARD_CONFIRM, 0);
    expect_delete("hdd0:+OPL/VMC/card.bin", GUARD_CONFIRM, 0);
    expect_delete("hdd0:+OPL/CFG", GUARD_CONFIRM, 0);
    // A file a launcher uses is kept as its .bak.
    expect_delete("hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF", GUARD_CONFIRM, 1);
    expect_delete("hdd0:+OPL/APPS/OPL", GUARD_CONFIRM, 1);
    expect_delete("hdd0:__sysconf/FMCB/FREEHDB.CNF", GUARD_CONFIRM, 1);
    expect_delete("hdd0:+OPL/conf_opl.cfg", GUARD_CONFIRM, 1);
    expect_delete("hdd0:+OPL/APPS", GUARD_NEVER, 0);
    expect_delete("hdd0:+OPL/APPS/Loadout-Bay", GUARD_NEVER, 0);
    expect_delete("hdd0:__common/x", GUARD_NEVER, 0);

    // On a memory card every delete needs a yes, but only what a launcher uses is kept as its .bak; on the stick
    // a delete is Free unless a launcher uses the file.
    reset();
    add(setup.confirm, &setup.confirm_count, "mc0:/APPS/OPNPS2LD.ELF");
    add(setup.configs, &setup.config_count, "mc0:/SYS-CONF/FREEMCB.CNF");
    add(setup.confirm, &setup.confirm_count, "mass0:/APPS/OPNPS2LD.ELF");
    expect_delete("mc0:/BASLUS-20035/save.bin", GUARD_CONFIRM, 0);
    expect_delete("mc0:/APPS", GUARD_CONFIRM, 1);
    expect_delete("mc0:/APPS/OPNPS2LD.ELF", GUARD_CONFIRM, 1);
    expect_delete("mc0:/SYS-CONF/FREEMCB.CNF", GUARD_CONFIRM, 1);
    expect_delete("mc0:/SYS-CONF/USBD.IRX", GUARD_NEVER, 0);
    expect_delete("mass0:/DVD/game.iso", GUARD_FREE, 0);
    expect_delete("mass0:/APPS/OPNPS2LD.ELF", GUARD_CONFIRM, 1);
    expect_delete("mass0:/RESCUE.ELF", GUARD_NEVER, 0);

    // A launch target whose .bak a launcher loads as a driver is Never to delete.
    reset();
    add(setup.confirm, &setup.confirm_count, "hdd0:+OPL/APPS/Y/run.ELF");
    add(setup.never, &setup.never_count, "hdd0:+OPL/APPS/Y/run.ELF.bak");
    expect_delete("hdd0:+OPL/APPS/Y/run.ELF", GUARD_NEVER, 0);
}

static void expect_walk_class(const char *wire, enum guard_op op, enum guard_class expected)
{
    char reason[GUARD_REASON_MAX];
    enum guard_class got = paths_walk_class(&setup, wire, op, reason);
    if (got != expected || (expected != GUARD_FREE && reason[0] == '\0'))
    {
        printf("FAIL walk class %s: %d (\"%s\"), expected %d\n", wire, (int)got, reason, (int)expected);
        failures++;
    }
}

static void test_walk_classes(void)
{
    reset();
    add(setup.confirm, &setup.confirm_count, "hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF");
    expect_walk_class("hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF", GUARD_DELETE, GUARD_CONFIRM);
    expect_walk_class("hdd0:+OPL/APPS/OPL/lang.cfg", GUARD_DELETE, GUARD_FREE);
    // Within an app, a delete takes no outside-an-app question: the folder's own delete asked it.
    expect_walk_class("hdd0:+OPL/ART/x.png", GUARD_DELETE, GUARD_FREE);
    expect_walk_class("hdd0:+OPL/APPS/Loadout-Bay/x", GUARD_RENAME_TO, GUARD_NEVER);
    expect_walk_class("hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF", GUARD_RENAME_TO, GUARD_CONFIRM);

    // Another tool's names: judged with '_' for what a path can't have, so a plain file is still Free.
    expect_walk_class("hdd0:+OPL/APPS/SMS/readme [en].txt", GUARD_DELETE, GUARD_FREE);
    expect_walk_class("hdd0:+OPL/APPS/Loadout-Bay/a&b", GUARD_DELETE, GUARD_NEVER);
    expect_walk_class("hdd0:__system/osd/a,b", GUARD_DELETE, GUARD_NEVER);
    // A name another tool ended in a dot or a space is judged as one that ends in '_'.
    expect_walk_class("hdd0:+OPL/APPS/SMS/odd name.", GUARD_DELETE, GUARD_FREE);
    expect_walk_class("hdd0:__system/osd/odd ", GUARD_DELETE, GUARD_NEVER);
    // On a card, what is inside a folder is judged by what it is: the folder's delete asked the card's question.
    expect_walk_class("mc1:/BASLUS-20035/save.bin", GUARD_DELETE, GUARD_FREE);
    expect_walk_class("mc1:/BAEXEC-SYSTEM/osdmain.elf", GUARD_DELETE, GUARD_NEVER);
    char wire[400];
    strcpy(wire, "hdd0:+OPL/APPS/SMS/");
    memset(wire + 19, 'x', 90);
    strcpy(wire + 109, ".ELF");
    expect_walk_class(wire, GUARD_DELETE, GUARD_FREE);
    setup.config_unparsed = 1;
    expect_walk_class(wire, GUARD_DELETE, GUARD_CONFIRM); // its last 64 characters keep .ELF
    expect_walk_class("hdd0:+OPL/APPS/SMS/BOOT[1].ELF", GUARD_DELETE, GUARD_CONFIRM);
    expect_walk_class("hdd0:+OPL/APPS/SMS/notes.txt", GUARD_DELETE, GUARD_FREE);
    setup.config_unparsed = 0;

    // A path too long to judge needs a yes.
    strcpy(wire, "hdd0:+OPL/APPS/SMS");
    for (int i = 0; i < 6; i++)
    {
        strcat(wire, "/0123456789012345678901234567890123456789012345678");
    }
    check("long wire", strlen(wire) > GUARD_PATH_MAX);
    expect_walk_class(wire, GUARD_DELETE, GUARD_CONFIRM);
}

// --- A file system in memory ---

#define FAKE_MAX 64
#define FAKE_PATH 1400

// Each file has a size and a tag that stands for its bytes, which a copy takes along.
static struct
{
    char path[FAKE_PATH];
    int folder;
    u64 size;
    int tag;
} fake[FAKE_MAX];
static int fake_count;
static int fake_changes;
static int fake_entry_error;
// The memory card's side: free bytes, which files take in clusters of 1 KiB, the copy that fails, and the copy from which
// on every one fails.
static u32 fake_free;
static int fake_copies;
static int fake_copy_fails_at;
static int fake_copy_fails_from;
// A chunk's write: the file written, a write that comes short, and what its close answers.
static char fake_open_path[FAKE_PATH];
static int fake_write_short;
static int fake_close_status;
// A driver that finds a name in any case, as the stick's FatFs does a long name.
static int fake_fold;
// A folder whose listing fails, when not NULL, with fake_failing_status (-EIO unless a test says otherwise).
static const char *fake_failing_folder;
static int fake_failing_status;
// What asking for the room answers instead of it, when not 0, such as -ESTALE for a card swapped meanwhile.
static int fake_room_status;
// The stick's short name of a long-named folder, when not NULL: FatFs takes a path through fake_short to fake_long.
static const char *fake_short;
static const char *fake_long;
// The device ("mc0:") a look doesn't find as it was, when not NULL: the look's answer there, and how often the driver was
// asked about a name on it.
static const char *fake_unready;
static int fake_unready_status;
static int fake_unready_asked;
// What a delete answers instead, when not 0.
static int fake_remove_status;

static void fake_reset(void)
{
    fake_count = 0;
    fake_changes = 0;
    fake_entry_error = 0;
    fake_failing_folder = NULL;
    fake_failing_status = -EIO;
    fake_room_status = 0;
    fake_short = NULL;
    fake_long = NULL;
    fake_unready = NULL;
    fake_unready_status = 0;
    fake_unready_asked = 0;
    fake_remove_status = 0;
    fake_fold = 0;
    fake_free = 0;
    fake_copies = 0;
    fake_copy_fails_at = 0;
    fake_copy_fails_from = 0;
    fake_open_path[0] = '\0';
    fake_write_short = 0;
    fake_close_status = 0;
}

static void fake_add_file(const char *path, u64 size, int tag)
{
    snprintf(fake[fake_count].path, FAKE_PATH, "%s", path);
    fake[fake_count].folder = 0;
    fake[fake_count].size = size;
    fake[fake_count++].tag = tag;
}

static void fake_add(const char *path, int folder)
{
    fake_add_file(path, 0, 0);
    fake[fake_count - 1].folder = folder;
}

static u32 fake_clusters(u32 size)
{
    return (size + PATHS_CARD_CLUSTER - 1) / PATHS_CARD_CLUSTER * PATHS_CARD_CLUSTER;
}

// Whether path is prefix or a path under it.
static int starts(const char *path, const char *prefix)
{
    size_t length = strlen(prefix);
    return strncmp(path, prefix, length) == 0 && (path[length] == '\0' || path[length] == '/');
}

// The path the stick's driver takes path to: a folder's short name is its long one.
static const char *fake_resolve(const char *path)
{
    static char named[2 * FAKE_PATH];
    if (fake_short == NULL || !starts(path, fake_short))
        return path;
    snprintf(named, sizeof(named), "%s%s", fake_long, path + strlen(fake_short));
    return named;
}

static int fake_find(const char *asked)
{
    const char *path = fake_resolve(asked);
    if (fake_unready != NULL && strncmp(path, fake_unready, strlen(fake_unready)) == 0)
        fake_unready_asked++;
    for (int i = 0; i < fake_count; i++)
        if ((fake_fold ? strcasecmp(fake[i].path, path) : strcmp(fake[i].path, path)) == 0)
            return i;
    return -1;
}

static int fake_has(const char *path)
{
    return fake_find(path) >= 0;
}

static void fake_drop(int i)
{
    fake_free += fake[i].folder ? 0 : fake_clusters(fake[i].size);
    memmove(&fake[i], &fake[i + 1], (size_t)(fake_count - i - 1) * sizeof(fake[0]));
    fake_count--;
    fake_changes++;
}

// The tag of the file at path, or -1.
static int fake_tag(const char *path)
{
    for (int i = 0; i < fake_count; i++)
        if (strcmp(fake[i].path, path) == 0 && !fake[i].folder)
            return fake[i].tag;
    return -1;
}

// The length of folder with the '/' after it: a device's root ("mc0:/") ends in its own.
static size_t folder_length(const char *folder)
{
    size_t length = strlen(folder);
    return length > 0 && folder[length - 1] == '/' ? length : length + 1;
}

static int child_of(const char *path, const char *folder)
{
    size_t length = folder_length(folder);
    return strncmp(path, folder, length - 1) == 0 && path[length - 1] == '/' && path[length] != '\0'
           && strchr(path + length, '/') == NULL;
}

static int fake_entry(const char *asked, u32 index, char *name, size_t name_size, int *is_folder, u64 *size)
{
    const char *folder = fake_resolve(asked);
    if (fake_entry_error)
        return fake_entry_error;
    if (fake_failing_folder != NULL && strcmp(folder, fake_failing_folder) == 0)
        return fake_failing_status;
    if (!fake_has(folder))
        return -ENOENT;
    u32 seen = 0;
    for (int i = 0; i < fake_count; i++)
    {
        if (child_of(fake[i].path, folder) && seen++ == index)
        {
            snprintf(name, name_size, "%s", fake[i].path + folder_length(folder));
            *is_folder = fake[i].folder;
            *size = fake[i].size;
            return 1;
        }
    }
    return 0;
}

static int fake_remove(const char *path)
{
    int i = fake_find(path);
    if (i < 0)
        return -ENOENT;
    if (fake[i].folder)
        return -EISDIR;
    if (fake_remove_status)
        return fake_remove_status;
    fake_drop(i);
    return 0;
}

static int fake_rmdir(const char *path)
{
    int i = fake_find(path);
    if (i < 0)
        return -ENOENT;
    if (!fake[i].folder)
        return -ENOTDIR;
    for (int j = 0; j < fake_count; j++)
        if (child_of(fake[j].path, path))
            return -ENOTEMPTY;
    fake_drop(i);
    return 0;
}

// The renamed entry goes to the end of the listing.
static int fake_rename(const char *from, const char *to)
{
    int i = fake_find(from);
    if (i < 0)
        return -ENOENT;
    if (fake_has(to))
        return -EEXIST;
    int folder = fake[i].folder;
    u64 size = fake[i].size;
    int tag = fake[i].tag;
    fake_drop(i);
    fake_add_file(to, size, tag);
    fake[fake_count - 1].folder = folder;
    fake_free -= folder ? 0 : fake_clusters(size);
    return 0;
}

static int fake_kind(const char *path, u32 *size)
{
    int i = fake_find(path);
    if (i < 0)
        return 0;
    *size = fake[i].size > 0xFFFFFFFFu ? 0xFFFFFFFFu : (u32)fake[i].size;
    return fake[i].folder ? 2 : 1;
}

// Replaces a file at to; a copy that fails leaves nothing at to.
static int fake_copy(const char *from, const char *to)
{
    int i = fake_find(from);
    if (i < 0 || fake[i].folder)
        return -ENOENT;
    u32 size = (u32)fake[i].size;
    int tag = fake[i].tag;
    int there = fake_find(to);
    if (there >= 0)
    {
        if (fake[there].folder)
            return -EISDIR;
        fake_drop(there);
    }
    if (++fake_copies == fake_copy_fails_at || (fake_copy_fails_from > 0 && fake_copies >= fake_copy_fails_from))
        return -EIO;
    if (fake_clusters(size) > fake_free)
        return -ENOSPC;
    fake_add_file(to, size, tag);
    fake_free -= fake_clusters(size);
    fake_changes++;
    return 0;
}

static int fake_room(const char *path, u32 *free_bytes)
{
    (void)path;
    *free_bytes = fake_free;
    return fake_room_status;
}

// create makes the file new; without it, it must be there.
static int fake_open_write(const char *path, int create)
{
    int i = fake_find(path);
    if (i < 0 && !create)
        return -ENOENT;
    if (i >= 0 && create)
        fake_drop(i);
    if (i < 0 || create)
    {
        fake_add_file(path, 0, 0);
        fake_changes++;
    }
    snprintf(fake_open_path, sizeof(fake_open_path), "%s", path);
    return 3;
}

static int fake_size_so_far(int handle)
{
    int i = fake_find(fake_open_path);
    return handle != 3 || i < 0 ? -EBADF : (int)fake[i].size;
}

static int fake_write(int handle, const u8 *data, u32 length)
{
    int i = fake_find(fake_open_path);
    (void)data;
    if (handle != 3 || i < 0)
        return -EBADF;
    u32 written = fake_write_short ? length / 2 : length;
    fake[i].size += written;
    fake_changes++;
    return (int)written;
}

static int fake_close(int handle)
{
    return handle != 3 ? -EBADF : fake_close_status;
}

// A look at the slot of a path on a memory card.
static int fake_ready(const char *path)
{
    return fake_unready != NULL && strncmp(path, fake_unready, strlen(fake_unready)) == 0 ? fake_unready_status : 0;
}

static const struct paths_fs fake_fs = {fake_entry, fake_remove, fake_rmdir, fake_rename, fake_kind, NULL, NULL,
                                        fake_open_write, fake_size_so_far, fake_write, fake_close, NULL};
// A memory card: no rename.
static const struct paths_fs fake_card = {fake_entry, fake_remove, fake_rmdir, NULL, fake_kind, fake_copy, fake_room,
                                          fake_open_write, fake_size_so_far, fake_write, fake_close, fake_ready};

// The size of the file at path, or -1.
static long fake_size(const char *path)
{
    int i = fake_find(path);
    return i < 0 || fake[i].folder ? -1 : (long)fake[i].size;
}

// PATH_WRITE's chunks into a .part: in order, each counting only once its file is closed, as a memory card's
// driver writes a file's last bytes and its folder entry then.
static void test_write_part(void)
{
    static const u8 data[100];
    const char *part = "mc1:/APPS/x.elf.part";

    fake_reset();
    fake_add("mc1:/APPS", 1);
    fake_add_file(part, 40, 9); // a .part an earlier transfer left
    expect_status("first chunk", paths_write_part(&fake_card, part, 0, data, 100), 0);
    check("the first chunk starts the .part again", fake_size(part) == 100);
    expect_status("second chunk", paths_write_part(&fake_card, part, 100, data, 50), 0);
    check("the second chunk adds to it", fake_size(part) == 150);

    // A chunk at another offset means one went missing: the .part goes.
    expect_status("a chunk at another offset", paths_write_part(&fake_card, part, 100, data, 50), -EINVAL);
    check("a chunk at another offset deletes the .part", !fake_has(part));
    expect_status("a later chunk without its .part", paths_write_part(&fake_card, part, 150, data, 50), -EINVAL);
    check("a later chunk makes no .part", !fake_has(part));

    // A full card writes short: no room, and the .part goes.
    fake_write_short = 1;
    expect_status("a short write", paths_write_part(&fake_card, part, 0, data, 100), -ENOSPC);
    check("a short write deletes the .part", !fake_has(part));
    fake_write_short = 0;

    // The close fails, as when a card's driver can't write the last bytes: the chunk fails and the .part goes,
    // so a commit can't take a .part whose end isn't on the card.
    fake_close_status = -EIO;
    expect_status("the first chunk's close fails", paths_write_part(&fake_card, part, 0, data, 100), -EIO);
    check("a failed close deletes the .part", !fake_has(part));
    fake_close_status = 0;
    expect_status("first chunk again", paths_write_part(&fake_card, part, 0, data, 100), 0);
    fake_close_status = -ENOSPC;
    expect_status("a later chunk's close fails", paths_write_part(&fake_card, part, 100, data, 100), -ENOSPC);
    check("a later chunk's failed close deletes the .part", !fake_has(part));

    // Another card was put in meanwhile (MCMAN's -1, as -ESTALE): a file of the .part's name there is the other card's,
    // so nothing is deleted.
    fake_close_status = 0;
    expect_status("first chunk once more", paths_write_part(&fake_card, part, 0, data, 100), 0);
    fake_close_status = -ESTALE;
    expect_status("a chunk on a card swapped meanwhile", paths_write_part(&fake_card, part, 100, data, 100), -ESTALE);
    check("a card swapped meanwhile keeps the file of that name", fake_has(part));
    fake_close_status = 0;

    // The disk's PFS and the stick write the same way.
    fake_reset();
    fake_add("pfs0:/APPS", 1);
    expect_status("disk chunk", paths_write_part(&fake_fs, "pfs0:/APPS/y.elf.part", 0, data, 100), 0);
    fake_close_status = -EIO;
    expect_status("disk close fails", paths_write_part(&fake_fs, "pfs0:/APPS/y.elf.part", 100, data, 100), -EIO);
    check("disk: a failed close deletes the .part", !fake_has("pfs0:/APPS/y.elf.part"));
}

// An app a launcher doesn't use, with backups and a subfolder.
static void make_free_app(void)
{
    fake_reset();
    fake_add("pfs0:/APPS", 1);
    fake_add("pfs0:/APPS/X", 1);
    fake_add("pfs0:/APPS/X/BOOT.ELF", 0);
    fake_add("pfs0:/APPS/X/BOOT.ELF.bak", 0);
    fake_add("pfs0:/APPS/X/title.cfg", 0);
    fake_add("pfs0:/APPS/X/lang", 1);
    fake_add("pfs0:/APPS/X/lang/readme [en].txt", 0);
    fake_add("pfs0:/APPS/X/lang/empty", 1);
    fake_add("pfs0:/APPS/Y", 1);
}

// The OPL a launcher starts, with an older backup of it, another backup, and files around it.
static void make_launcher_app(void)
{
    fake_reset();
    fake_add("pfs0:/APPS", 1);
    fake_add("pfs0:/APPS/OPL", 1);
    fake_add("pfs0:/APPS/OPL/OPNPS2LD.ELF.bak", 0);
    fake_add("pfs0:/APPS/OPL/OPNPS2LD.ELF", 0);
    fake_add("pfs0:/APPS/OPL/title.cfg", 0);
    fake_add("pfs0:/APPS/OPL/lang", 1);
    fake_add("pfs0:/APPS/OPL/lang/x.lng", 0);
    fake_add("pfs0:/APPS/OPL/title.cfg.bak", 0);
    fake_add("pfs0:/APPS/OPL/z.txt", 0);
}

static void test_walk_delete(void)
{
    enum guard_class class;
    char reason[GUARD_REASON_MAX];

    // An ordinary app: everything goes, backups too.
    reset();
    make_free_app();
    class = GUARD_FREE;
    reason[0] = '\0';
    expect_status("free app judged",
                  paths_walk_classify(&fake_fs, &setup, "pfs0:/APPS/X", "hdd0:+OPL/APPS/X", NULL, GUARD_DELETE, &class,
                                      reason),
                  0);
    check("free app is Free", class == GUARD_FREE);
    check("judging changes nothing", fake_changes == 0);
    expect_status("free app deleted", paths_walk_delete(&fake_fs, &setup, "pfs0:/APPS/X", "hdd0:+OPL/APPS/X", 0), 0);
    check("free app gone", !fake_has("pfs0:/APPS/X") && !fake_has("pfs0:/APPS/X/BOOT.ELF.bak")
                               && !fake_has("pfs0:/APPS/X/lang/empty"));
    check("the rest stays", fake_has("pfs0:/APPS") && fake_has("pfs0:/APPS/Y") && fake_count == 2);

    // The OPL a launcher starts: a yes is needed; it stays as its .bak (the older one goes), backups stay,
    // the rest goes, and the folder stays with what it keeps.
    reset();
    add(setup.confirm, &setup.confirm_count, "hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF");
    make_launcher_app();
    class = GUARD_FREE;
    reason[0] = '\0';
    paths_walk_classify(&fake_fs, &setup, "pfs0:/APPS/OPL", "hdd0:+OPL/APPS/OPL", NULL, GUARD_DELETE, &class, reason);
    check("launcher app is Confirm", class == GUARD_CONFIRM && strstr(reason, "launcher") != NULL);
    expect_status("launcher app deleted",
                  paths_walk_delete(&fake_fs, &setup, "pfs0:/APPS/OPL", "hdd0:+OPL/APPS/OPL", 1), 1);
    check("the launcher's file is its .bak", fake_has("pfs0:/APPS/OPL/OPNPS2LD.ELF.bak")
                                                 && !fake_has("pfs0:/APPS/OPL/OPNPS2LD.ELF"));
    check("other backups stay", fake_has("pfs0:/APPS/OPL/title.cfg.bak"));
    check("the rest goes", !fake_has("pfs0:/APPS/OPL/title.cfg") && !fake_has("pfs0:/APPS/OPL/lang")
                               && !fake_has("pfs0:/APPS/OPL/z.txt"));
    check("the folder stays", fake_has("pfs0:/APPS/OPL") && fake_count == 4);

    // A driver a launcher loads anywhere inside: refused before anything changes.
    reset();
    add(setup.never, &setup.never_count, "hdd0:+OPL/APPS/X/lang/USBD.IRX");
    make_free_app();
    fake_add("pfs0:/APPS/X/lang/USBD.IRX", 0);
    class = GUARD_FREE;
    paths_walk_classify(&fake_fs, &setup, "pfs0:/APPS/X", "hdd0:+OPL/APPS/X", NULL, GUARD_DELETE, &class, reason);
    check("a driver inside is Never", class == GUARD_NEVER && reason[0] != '\0');
    check("nothing changed", fake_changes == 0);
    // Even if the walk were asked to delete it, it stops at the driver.
    expect_status("delete stops at Never", paths_walk_delete(&fake_fs, &setup, "pfs0:/APPS/X", "hdd0:+OPL/APPS/X", 1),
                  -EACCES);
    check("the driver stays", fake_has("pfs0:/APPS/X/lang/USBD.IRX"));

    // A file a broken launcher config might start: a yes, and it is kept.
    reset();
    setup.config_unparsed = 1;
    make_free_app();
    class = GUARD_FREE;
    paths_walk_classify(&fake_fs, &setup, "pfs0:/APPS/X", "hdd0:+OPL/APPS/X", NULL, GUARD_DELETE, &class, reason);
    check("unparsed: an ELF inside is Confirm", class == GUARD_CONFIRM);

    // A listing that fails: the error, nothing changed.
    reset();
    make_free_app();
    fake_entry_error = -EIO;
    class = GUARD_FREE;
    expect_status("listing error",
                  paths_walk_classify(&fake_fs, &setup, "pfs0:/APPS/X", "hdd0:+OPL/APPS/X", NULL, GUARD_DELETE, &class,
                                      reason),
                  -EIO);
    check("listing error changed nothing", fake_changes == 0);

    // Paths deeper than PFS's limit: refused before anything changes.
    reset();
    make_free_app();
    char deep[FAKE_PATH] = "pfs0:/APPS/X";
    for (int i = 0; i < 6; i++)
    {
        strcat(deep, "/");
        size_t at = strlen(deep);
        memset(deep + at, 'a' + i, 200);
        deep[at + 200] = '\0';
        fake_add(deep, 1);
    }
    class = GUARD_FREE;
    expect_status("too deep",
                  paths_walk_classify(&fake_fs, &setup, "pfs0:/APPS/X", "hdd0:+OPL/APPS/X", NULL, GUARD_DELETE, &class,
                                      reason),
                  -ENAMETOOLONG);
    check("too deep changed nothing", fake_changes == 0);
}

static void test_walk_rename(void)
{
    enum guard_class class;
    char reason[GUARD_REASON_MAX];

    // Renaming a folder onto the name of the OPL a launcher starts: its OPNPS2LD.ELF would become that file.
    reset();
    add(setup.confirm, &setup.confirm_count, "hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF");
    fake_reset();
    fake_add("pfs0:/APPS/New", 1);
    fake_add("pfs0:/APPS/New/OPNPS2LD.ELF", 0);
    class = GUARD_FREE;
    reason[0] = '\0';
    paths_walk_classify(&fake_fs, &setup, "pfs0:/APPS/New", "hdd0:+OPL/APPS/New", "hdd0:+OPL/APPS/OPL",
                        GUARD_RENAME_FROM, &class, reason);
    check("onto a launch target is Confirm", class == GUARD_CONFIRM);

    // Renaming the folder that holds it away.
    fake_reset();
    fake_add("pfs0:/APPS/OPL", 1);
    fake_add("pfs0:/APPS/OPL/sub", 1);
    fake_add("pfs0:/APPS/OPL/sub/x", 0);
    fake_add("pfs0:/APPS/OPL/OPNPS2LD.ELF", 0);
    class = GUARD_FREE;
    paths_walk_classify(&fake_fs, &setup, "pfs0:/APPS/OPL", "hdd0:+OPL/APPS/OPL", "hdd0:+OPL/APPS/Old",
                        GUARD_RENAME_FROM, &class, reason);
    check("away from a launch target is Confirm", class == GUARD_CONFIRM);

    // Into Loadout Bay's folder: Never, whatever is inside.
    fake_reset();
    fake_add("pfs0:/APPS/New", 1);
    fake_add("pfs0:/APPS/New/readme.txt", 0);
    class = GUARD_FREE;
    paths_walk_classify(&fake_fs, &setup, "pfs0:/APPS/New", "hdd0:+OPL/APPS/New", "hdd0:+OPL/APPS/Loadout-Bay",
                        GUARD_RENAME_FROM, &class, reason);
    check("into Loadout Bay's folder is Never", class == GUARD_NEVER);

    // An ordinary app to another ordinary name.
    fake_reset();
    fake_add("pfs0:/APPS/New", 1);
    fake_add("pfs0:/APPS/New/BOOT.ELF", 0);
    class = GUARD_FREE;
    paths_walk_classify(&fake_fs, &setup, "pfs0:/APPS/New", "hdd0:+OPL/APPS/New", "hdd0:+OPL/APPS/Newer",
                        GUARD_RENAME_FROM, &class, reason);
    check("an ordinary rename is Free", class == GUARD_FREE);
}

static void test_backup(void)
{
    fake_reset();
    fake_add("pfs0:/APPS", 1);
    fake_add("pfs0:/APPS/a.elf", 0);
    fake_add("pfs0:/APPS/a.elf.bak", 0);
    expect_status("keep as backup", paths_keep_as_backup(&fake_fs, "pfs0:/APPS/a.elf"), 0);
    check("one generation", fake_has("pfs0:/APPS/a.elf.bak") && !fake_has("pfs0:/APPS/a.elf") && fake_count == 2);
    expect_status("nothing to keep", paths_keep_as_backup(&fake_fs, "pfs0:/APPS/b.elf"), -ENOENT);
    fake_add("pfs0:/APPS/c.elf", 0);
    fake_add("pfs0:/APPS/c.elf.bak", 1);
    check("a folder in the backup's place stops it",
          paths_keep_as_backup(&fake_fs, "pfs0:/APPS/c.elf") < 0 && fake_has("pfs0:/APPS/c.elf"));
}

// --- Memory cards: no rename, so a file is copied and the copy checked before the original goes ---

// The PFS commit as before: the old file becomes its .bak (an older one goes), the .part takes the name.
static void test_replace_with_rename(void)
{
    fake_reset();
    fake_add("pfs0:/APPS", 1);
    fake_add_file("pfs0:/APPS/a.elf", 3000, 1);
    fake_add_file("pfs0:/APPS/a.elf.bak", 1000, 2);
    fake_add_file("pfs0:/APPS/a.elf.part", 5000, 3);
    expect_status("replace", paths_replace(&fake_fs, "pfs0:/APPS/a.elf", "pfs0:/APPS/a.elf.part"), 0);
    check("replace: new in place, old as .bak", fake_tag("pfs0:/APPS/a.elf") == 3 && fake_tag("pfs0:/APPS/a.elf.bak") == 1
                                                    && !fake_has("pfs0:/APPS/a.elf.part") && fake_count == 3);

    fake_reset();
    fake_add("pfs0:/APPS", 1);
    fake_add_file("pfs0:/APPS/b.elf.part", 5000, 3);
    expect_status("replace, no old file", paths_replace(&fake_fs, "pfs0:/APPS/b.elf", "pfs0:/APPS/b.elf.part"), 0);
    check("replace, no old file: no .bak", fake_tag("pfs0:/APPS/b.elf") == 3 && !fake_has("pfs0:/APPS/b.elf.bak"));

    fake_reset();
    fake_add("pfs0:/APPS", 1);
    fake_add("pfs0:/APPS/c.elf", 1);
    fake_add_file("pfs0:/APPS/c.elf.part", 5000, 3);
    expect_status("a folder in the way", paths_replace(&fake_fs, "pfs0:/APPS/c.elf", "pfs0:/APPS/c.elf.part"), -EISDIR);
    check("a folder in the way: nothing changed", fake_changes == 0);
    expect_status("no .part", paths_replace(&fake_fs, "pfs0:/APPS/d.elf", "pfs0:/APPS/d.elf.part"), -ENOENT);
}

static void make_card_file(void)
{
    fake_reset();
    fake_add("mc1:/SYS-CONF", 1);
    fake_add_file("mc1:/SYS-CONF/FREEMCB.CNF", 3000, 1);
    fake_add_file("mc1:/SYS-CONF/FREEMCB.CNF.bak", 1000, 2);
    fake_add_file("mc1:/SYS-CONF/FREEMCB.CNF.part", 5000, 3);
}

static void test_card_replace(void)
{
    // With an old file and an older .bak: the old file is copied to its .bak, the .part to the name.
    make_card_file();
    fake_free = 100 * 1024;
    expect_status("card commit", paths_replace(&fake_card, "mc1:/SYS-CONF/FREEMCB.CNF", "mc1:/SYS-CONF/FREEMCB.CNF.part"),
                  0);
    check("card commit: new in place", fake_tag("mc1:/SYS-CONF/FREEMCB.CNF") == 3);
    check("card commit: old as .bak", fake_tag("mc1:/SYS-CONF/FREEMCB.CNF.bak") == 1);
    check("card commit: no .part", !fake_has("mc1:/SYS-CONF/FREEMCB.CNF.part") && fake_count == 3);
    check("card commit: two copies", fake_copies == 2);
    // The older .bak's cluster is free again; the files take what they took before.
    check("card commit: the room", fake_free == 100 * 1024 + 1024);

    // Without an old file: one copy, and no .bak.
    fake_reset();
    fake_add("mc1:/APPS", 1);
    fake_add_file("mc1:/APPS/new.elf.part", 5000, 3);
    fake_free = 6 * 1024;
    expect_status("card commit, no old file", paths_replace(&fake_card, "mc1:/APPS/new.elf", "mc1:/APPS/new.elf.part"),
                  0);
    check("card commit, no old file: in place", fake_tag("mc1:/APPS/new.elf") == 3 && !fake_has("mc1:/APPS/new.elf.bak")
                                                    && !fake_has("mc1:/APPS/new.elf.part") && fake_copies == 1);

    // The second copy fails: the old file is copied back from its .bak, and the .part stays for the caller.
    make_card_file();
    fake_free = 100 * 1024;
    fake_copy_fails_at = 2;
    expect_status("second copy fails",
                  paths_replace(&fake_card, "mc1:/SYS-CONF/FREEMCB.CNF", "mc1:/SYS-CONF/FREEMCB.CNF.part"), -EIO);
    check("second copy fails: the old file is back", fake_tag("mc1:/SYS-CONF/FREEMCB.CNF") == 1);
    check("second copy fails: the .part stays", fake_tag("mc1:/SYS-CONF/FREEMCB.CNF.part") == 3);
    check("second copy fails: three copies", fake_copies == 3);

    // The first copy fails: the old file stays under its name.
    make_card_file();
    fake_free = 100 * 1024;
    fake_copy_fails_at = 1;
    expect_status("first copy fails",
                  paths_replace(&fake_card, "mc1:/SYS-CONF/FREEMCB.CNF", "mc1:/SYS-CONF/FREEMCB.CNF.part"), -EIO);
    check("first copy fails: the old file stays", fake_tag("mc1:/SYS-CONF/FREEMCB.CNF") == 1
                                                      && fake_tag("mc1:/SYS-CONF/FREEMCB.CNF.part") == 3);

    // Room for the whole change is checked first: the larger file (5000 bytes, 5 clusters) and its entry, once
    // the older .bak (1 cluster) is gone. One byte short: nothing changes.
    make_card_file();
    fake_free = 5 * 1024;
    expect_status("just enough room",
                  paths_replace(&fake_card, "mc1:/SYS-CONF/FREEMCB.CNF", "mc1:/SYS-CONF/FREEMCB.CNF.part"), 0);
    make_card_file();
    fake_free = 5 * 1024 - 1;
    expect_status("no room", paths_replace(&fake_card, "mc1:/SYS-CONF/FREEMCB.CNF", "mc1:/SYS-CONF/FREEMCB.CNF.part"),
                  -ENOSPC);
    check("no room: nothing changed", fake_changes == 0 && fake_copies == 0);
    // An old file bigger than the new one: its copy is what needs the room.
    fake_reset();
    fake_add("mc1:/APPS", 1);
    fake_add_file("mc1:/APPS/big.elf", 9000, 1);
    fake_add_file("mc1:/APPS/big.elf.part", 100, 3);
    fake_free = 9 * 1024;
    expect_status("the old file's copy needs room",
                  paths_replace(&fake_card, "mc1:/APPS/big.elf", "mc1:/APPS/big.elf.part"), -ENOSPC);
    check("the old file's copy needs room: nothing changed", fake_changes == 0);
}

// PATH_COMMIT after a failed swap: the .part goes only when the file has its name again (project 1's review, task 7b).
static void test_commit_part(void)
{
    const char *name = "mc1:/SYS-CONF/FREEMCB.CNF";
    const char *part = "mc1:/SYS-CONF/FREEMCB.CNF.part";

    // The .part's copy to the name fails, and so does the .bak's copy back: the name is missing, and the .part (the new
    // file) stays beside the .bak (the old one), so neither is lost.
    make_card_file();
    fake_free = 100 * 1024;
    fake_copy_fails_from = 2;
    expect_status("both copies fail", paths_commit_part(&fake_card, name, part), -EIO);
    check("both copies fail: the name is missing", !fake_has(name));
    check("both copies fail: the old file is its .bak", fake_tag("mc1:/SYS-CONF/FREEMCB.CNF.bak") == 1);
    check("both copies fail: the .part stays", fake_tag(part) == 3);

    // The .part's copy fails and the old file gets its name back: the .part goes, as before.
    make_card_file();
    fake_free = 100 * 1024;
    fake_copy_fails_at = 2;
    expect_status("the .part's copy fails", paths_commit_part(&fake_card, name, part), -EIO);
    check("the .part's copy fails: the old file is back", fake_tag(name) == 1);
    check("the .part's copy fails: the .part goes", !fake_has(part));

    // No room: nothing changed, and the .part goes.
    make_card_file();
    fake_free = 1024;
    expect_status("no room", paths_commit_part(&fake_card, name, part), -ENOSPC);
    check("no room: the old file stays", fake_tag(name) == 1 && fake_tag("mc1:/SYS-CONF/FREEMCB.CNF.bak") == 2);
    check("no room: the .part goes", !fake_has(part));

    // A commit that works takes the .part as the file.
    make_card_file();
    fake_free = 100 * 1024;
    expect_status("a commit", paths_commit_part(&fake_card, name, part), 0);
    check("a commit: the new file", fake_tag(name) == 3 && !fake_has(part));

    // A new file, with no old one: its name is never there after a failure, and there is no old file to keep, so the
    // .part goes, as a transfer cut short takes no room. A card without room for the copy: nothing changed.
    fake_reset();
    fake_add("mc1:/APPS", 1);
    fake_add_file("mc1:/APPS/new.elf.part", 5000, 3);
    fake_free = 4 * 1024;
    expect_status("a new file without room", paths_commit_part(&fake_card, "mc1:/APPS/new.elf", "mc1:/APPS/new.elf.part"),
                  -ENOSPC);
    check("a new file without room: the .part goes", !fake_has("mc1:/APPS/new.elf.part") && !fake_has("mc1:/APPS/new.elf"));

    // A new file whose copy fails.
    fake_reset();
    fake_add("mc1:/APPS", 1);
    fake_add_file("mc1:/APPS/new.elf.part", 5000, 3);
    fake_free = 100 * 1024;
    fake_copy_fails_at = 1;
    expect_status("a new file whose copy fails",
                  paths_commit_part(&fake_card, "mc1:/APPS/new.elf", "mc1:/APPS/new.elf.part"), -EIO);
    check("a new file whose copy fails: the .part goes",
          !fake_has("mc1:/APPS/new.elf.part") && !fake_has("mc1:/APPS/new.elf"));

    // Another card put in while the commit ran (the room's look says -ESTALE): nothing is changed on it, not even a .part
    // deleted by name, as the files there are the other card's.
    make_card_file();
    fake_free = 100 * 1024;
    fake_room_status = -ESTALE;
    expect_status("a card swapped meanwhile", paths_commit_part(&fake_card, name, part), -ESTALE);
    check("a card swapped meanwhile: nothing changed", fake_changes == 0 && fake_copies == 0 && fake_has(part));
}

static void test_card_moves(void)
{
    // A file renamed in its folder: copied, then the original goes.
    fake_reset();
    fake_add("mc0:/SAVE", 1);
    fake_add_file("mc0:/SAVE/a.bin", 2000, 7);
    fake_free = 10 * 1024;
    expect_status("card rename", paths_move(&fake_card, "mc0:/SAVE/a.bin", "mc0:/SAVE/b.bin"), 0);
    check("card rename: moved", fake_tag("mc0:/SAVE/b.bin") == 7 && !fake_has("mc0:/SAVE/a.bin") && fake_copies == 1);
    fake_free = 2 * 1024;
    int changes = fake_changes;
    expect_status("card rename, no room", paths_move(&fake_card, "mc0:/SAVE/b.bin", "mc0:/SAVE/c.bin"), -ENOSPC);
    check("card rename, no room: nothing changed", fake_changes == changes && fake_tag("mc0:/SAVE/b.bin") == 7
                                                       && !fake_has("mc0:/SAVE/c.bin"));
    expect_status("card rename, nothing there", paths_move(&fake_card, "mc0:/SAVE/x.bin", "mc0:/SAVE/y.bin"), -ENOENT);

    // A folder can't be moved without a rename.
    fake_free = 100 * 1024;
    changes = fake_changes;
    expect_status("card folder rename", paths_move(&fake_card, "mc0:/SAVE", "mc0:/SAVE2"), -ENOTSUP);
    check("card folder rename: nothing changed", fake_changes == changes && fake_has("mc0:/SAVE"));

    // A Confirm file deleted is kept as its .bak, by a copy, an older .bak going first; checked for room first.
    fake_reset();
    fake_add("mc0:/APPS", 1);
    fake_add_file("mc0:/APPS/OPNPS2LD.ELF", 4000, 1);
    fake_add_file("mc0:/APPS/OPNPS2LD.ELF.bak", 3000, 2);
    fake_free = 1024;
    expect_status("keep, no room", paths_keep_as_backup(&fake_card, "mc0:/APPS/OPNPS2LD.ELF"), -ENOSPC);
    check("keep, no room: nothing changed", fake_changes == 0);
    fake_free = 2 * 1024; // with the older .bak's 3 clusters, room for 4 and the entry
    expect_status("keep", paths_keep_as_backup(&fake_card, "mc0:/APPS/OPNPS2LD.ELF"), 0);
    check("keep: the file is its .bak", fake_tag("mc0:/APPS/OPNPS2LD.ELF.bak") == 1 && !fake_has("mc0:/APPS/OPNPS2LD.ELF"));

    // A folder delete on a card keeps what a launcher starts the same way.
    reset();
    add(setup.confirm, &setup.confirm_count, "mc0:/APPS/OPL/OPNPS2LD.ELF");
    fake_reset();
    fake_add("mc0:/APPS", 1);
    fake_add("mc0:/APPS/OPL", 1);
    fake_add_file("mc0:/APPS/OPL/OPNPS2LD.ELF", 4000, 1);
    fake_add_file("mc0:/APPS/OPL/title.cfg", 30, 2);
    fake_free = 100 * 1024;
    enum guard_class class = GUARD_FREE;
    char reason[GUARD_REASON_MAX] = "";
    paths_walk_classify(&fake_card, &setup, "mc0:/APPS/OPL", "mc0:/APPS/OPL", NULL, GUARD_DELETE, &class, reason);
    check("card folder: the launcher's file is Confirm", class == GUARD_CONFIRM && strstr(reason, "launcher") != NULL);
    expect_status("card folder delete", paths_walk_delete(&fake_card, &setup, "mc0:/APPS/OPL", "mc0:/APPS/OPL", 1), 1);
    check("card folder delete: kept as .bak", fake_tag("mc0:/APPS/OPL/OPNPS2LD.ELF.bak") == 1
                                                  && !fake_has("mc0:/APPS/OPL/OPNPS2LD.ELF")
                                                  && !fake_has("mc0:/APPS/OPL/title.cfg"));
    // An ordinary save folder: every file inside is Free as a place, so it all goes.
    reset();
    fake_reset();
    fake_add("mc0:/SAVE", 1);
    fake_add_file("mc0:/SAVE/a.bin", 100, 1);
    fake_add("mc0:/SAVE/sub", 1);
    fake_add_file("mc0:/SAVE/sub/b.bin", 100, 2);
    class = GUARD_FREE;
    reason[0] = '\0';
    paths_walk_classify(&fake_card, &setup, "mc0:/SAVE", "mc0:/SAVE", NULL, GUARD_DELETE, &class, reason);
    check("a save folder's files are Free", class == GUARD_FREE);
    expect_status("a save folder goes", paths_walk_delete(&fake_card, &setup, "mc0:/SAVE", "mc0:/SAVE", 0), 0);
    check("a save folder is gone", fake_count == 0);
}

// --- Devices ---

static void test_device_statuses(void)
{
    // MCMAN's own codes, as the BIOS's MCMAN gives them through iomanX (PCSX2, 2026-11-26), and the errnos a newer
    // one may give. -2 is a card that isn't formatted, its own answer, which the commands give as -ENODEV.
    expect_status("card ok", paths_card_status(0), 0);
    expect_status("card count", paths_card_status(4096), 4096);
    expect_status("card no entry", paths_card_status(-4), -ENOENT);
    expect_status("card not formatted", paths_card_status(-2), PATHS_NOT_FORMATTED);
    check("not formatted is its own answer", PATHS_NOT_FORMATTED < 0 && PATHS_NOT_FORMATTED != -ENOENT
                                                 && PATHS_NOT_FORMATTED != -ENODEV && PATHS_NOT_FORMATTED != -EIO);
    expect_status("card full", paths_card_status(-3), -ENOSPC);
    expect_status("card denied", paths_card_status(-5), -EIO);
    expect_status("card not empty", paths_card_status(-6), -ENOTEMPTY);
    expect_status("card handles", paths_card_status(-7), -EMFILE);
    expect_status("card replace", paths_card_status(-8), -EIO);
    expect_status("card changed: another card was put in", paths_card_status(-1), -ESTALE);
    expect_status("no card", paths_card_status(-10), -ENODEV);
    expect_status("no card (-11)", paths_card_status(-11), -ENODEV);
    expect_status("card errno", paths_card_status(-ENOSPC), -ENOSPC);
    expect_status("card unsupported", paths_card_status(-48), -48);

    // bdmfs_fatfs gives FatFs's codes negated.
    expect_status("stick ok", paths_stick_status(0), 0);
    expect_status("stick count", paths_stick_status(65536), 65536);
    expect_status("stick disk error", paths_stick_status(-1), -EIO);
    expect_status("stick no file", paths_stick_status(-4), -ENOENT);
    expect_status("stick no path", paths_stick_status(-5), -ENOENT);
    expect_status("stick no volume", paths_stick_status(-6), -ENODEV);
    expect_status("stick denied", paths_stick_status(-7), -EIO);
    expect_status("stick exists", paths_stick_status(-8), -EEXIST);
    expect_status("stick read-only", paths_stick_status(-10), -EROFS);
    expect_status("stick not ready", paths_stick_status(-3), -ENODEV);
    expect_status("no stick", paths_stick_status(-12), -ENODEV);
    expect_status("stick no file system", paths_stick_status(-13), -ENODEV);
    expect_status("stick locked", paths_stick_status(-16), -EBUSY);
    expect_status("stick files", paths_stick_status(-18), -EMFILE);
    expect_status("stick errno", paths_stick_status(-24), -24);

    // Times: the cards keep the PS2 clock's Japan time, as PFS does; the stick keeps whatever wrote the file's.
    const u8 time[8] = {0, 0, 0, 12, 26, 11, 2026 & 0xFF, 2026 >> 8};
    check("disk time", paths_entry_seconds(GUARD_HDD, time) == 848977200ul);
    check("card time", paths_entry_seconds(GUARD_MC1, time) == 848977200ul);
    check("stick time", paths_entry_seconds(GUARD_MASS, time) == 0);

    // The .part a write has open.
    struct guard_path file = must_parse("mc1:/SYS-CONF/FREEMCB.CNF");
    struct guard_path path = must_parse("mc1:/SYS-CONF/FREEMCB.CNF.part");
    check("its .part", paths_is_part(&file, &path));
    path = must_parse("mc1:/SYS-CONF/FREEMCB.CNF");
    check("the file itself", !paths_is_part(&file, &path));
    path = must_parse("mc1:/SYS-CONF/freemcb.cnf.part");
    check("another case", !paths_is_part(&file, &path));
    path = must_parse("mc0:/SYS-CONF/FREEMCB.CNF.part");
    check("another card", !paths_is_part(&file, &path));
    path = must_parse("mc1:/SYS-CONF/FREEMCB.CNF.part2");
    check("a longer name", !paths_is_part(&file, &path));
    file = must_parse("hdd0:+OPL/APPS/X/a.elf");
    path = must_parse("hdd0:+OPL/APPS/X/a.elf.part");
    check("on the disk", paths_is_part(&file, &path));
    path = must_parse("hdd0:+OPL2/APPS/X/a.elf.part");
    check("another partition", !paths_is_part(&file, &path));
}

// --- Times ---

static void expect_seconds(const char *name, unsigned year, unsigned month, unsigned day, unsigned hour,
                           unsigned minute, unsigned second, unsigned long expected)
{
    const u8 time[8] = {0, (u8)second, (u8)minute, (u8)hour, (u8)day, (u8)month, (u8)(year & 0xFF), (u8)(year >> 8)};
    unsigned long got = paths_seconds(time);
    if (got != expected)
    {
        printf("FAIL %s: %lu, expected %lu\n", name, got, expected);
        failures++;
    }
}

static void test_times(void)
{
    // The PS2's clock keeps Japan's time, 9 hours ahead of UTC.
    expect_seconds("the start", 2000, 1, 1, 9, 0, 0, 0);
    expect_seconds("a second in", 2000, 1, 1, 9, 0, 1, 1);
    expect_seconds("before the start", 2000, 1, 1, 8, 59, 59, 0);
    expect_seconds("today", 2026, 11, 26, 12, 0, 0, 848977200ul);
    expect_seconds("a leap day", 2024, 2, 29, 23, 30, 15, 762532215ul);
    expect_seconds("the last second", 2136, 2, 7, 15, 28, 15, 4294967295ul);
    expect_seconds("1999", 1999, 12, 31, 23, 0, 0, 0);
    expect_seconds("February 30", 2025, 2, 30, 0, 0, 0, 0);
    expect_seconds("February 29 of 2025", 2025, 2, 29, 0, 0, 0, 0);
    expect_seconds("month 13", 2025, 13, 1, 0, 0, 0, 0);
    expect_seconds("day 0", 2025, 1, 0, 0, 0, 0, 0);
    expect_seconds("hour 24", 2025, 1, 1, 24, 0, 0, 0);
}

// --- ELF_SAVE ---

static void expect_save(const char *start_path, int expected)
{
    int got = paths_save_target(&setup, start_path);
    if (got != expected)
    {
        printf("FAIL save %s: %d, expected %d\n", start_path, got, expected);
        failures++;
    }
}

static void test_save(void)
{
    reset();
    // OPL's, ps2sdk's and wLaunchELF's forms of an ELF on the hard disk, and the USB stick's.
    expect_save("hdd0:+OPL:pfs0:APPS/Loadout-Bay/loadout-bay.elf", 0);
    expect_save("hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf", 0);
    expect_save("hdd0:__commonpfs0:/loadout-bay.elf", 0);
    expect_save("mass:/APPS/loadout-bay.elf", 0);
    expect_save("mass0:/loadout-bay.elf", 0);
    expect_save("mass:LOADOUT-BAY.ELF", 0);
    // Any name in Loadout Bay's own folder.
    expect_save("hdd0:+OPL:pfs0:APPS/Loadout-Bay/bay.elf", 0);

    // Not Loadout Bay's own file.
    expect_save("mass:/BOOT/BOOT.ELF", -EPERM);
    expect_save("hdd0:+OPL:pfs0:APPS/OPL/OPNPS2LD.ELF", -EPERM);
    expect_save("hdd0:+OPL:pfs0:APPS/Loadout-Bay/sub/bay.elf", -EPERM);
    expect_save("hdd0:+OPL2:pfs0:APPS/Loadout-Bay/bay.elf", -EPERM);
    // Places the guard knows nothing of, or can't read.
    expect_save("mc0:/APPS/loadout-bay.elf", -EPERM);
    expect_save("mass1:/loadout-bay.elf", -EPERM);
    expect_save("cdrom0:\\LOADOUT.ELF;1", -EPERM);
    expect_save("hdd0:+OPL:pfs0:APPS/Loadout Bay [1]/loadout-bay.elf", -EPERM);
    expect_save("", -EPERM);
    // A boot place, whatever the name.
    expect_save("hdd0:__system:pfs0:osd/loadout-bay.elf", -EPERM);
    expect_save("hdd0:__sysconf:pfs0:FMCB/loadout-bay.elf", -EPERM);
    expect_save("mass:/RESCUE.ELF", -EPERM);

    // Loadout Bay's own file that a launcher starts, as its own launcher entry makes it, is saved over: the new
    // copy already started, and the old one stays as the .bak.
    reset();
    add(setup.confirm, &setup.confirm_count, "mass0:/loadout-bay.elf");
    add(setup.confirm, &setup.confirm_count, "hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf");
    expect_save("mass:/loadout-bay.elf", 0);
    expect_save("hdd0:+OPL:pfs0:APPS/Loadout-Bay/loadout-bay.elf", 0);
    // So is it when a launcher's settings couldn't be read, which makes every ELF Confirm.
    reset();
    setup.config_unparsed = 1;
    expect_save("hdd0:+OPL:pfs0:APPS/Loadout-Bay/loadout-bay.elf", 0);
    expect_save("mass:/APPS/loadout-bay.elf", 0);
    // A Confirm file that isn't Loadout Bay's own stays refused.
    add(setup.confirm, &setup.confirm_count, "hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF");
    expect_save("hdd0:+OPL:pfs0:APPS/OPL/OPNPS2LD.ELF", -EPERM);

    // A Never target is refused, even under Loadout Bay's own name: a driver a launcher loads.
    reset();
    add(setup.never, &setup.never_count, "hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf");
    add(setup.never, &setup.never_count, "mass0:/loadout-bay.elf");
    expect_save("hdd0:+OPL:pfs0:APPS/Loadout-Bay/loadout-bay.elf", -EPERM);
    expect_save("mass0:/loadout-bay.elf", -EPERM);

    // In a partition not named +..., Loadout Bay's folder is in OPL/.
    reset();
    strcpy(setup.opl_partition, "__common");
    expect_save("hdd0:__common:pfs0:OPL/APPS/Loadout-Bay/bay.elf", 0);
    expect_save("hdd0:__common:pfs0:APPS/Loadout-Bay/bay.elf", -EPERM);
}

// --- Every name usable ---

// An existing name's path in the wire form, decoded.
static struct guard_path must_decode(const char *text)
{
    struct guard_path path;
    memset(&path, 0, sizeof(path));
    if (paths_parse(text, 0, &path, NULL) != 0)
    {
        printf("FAIL decode of %s\n", text);
        failures++;
    }
    return path;
}

static void test_wire_names(void)
{
    struct guard_path path;
    int exact = -1;

    // Existing names (PATH_LIST, PATH_CLASS, PATH_READ, PATH_DELETE, PATH_RENAME's old path, and the folders above a
    // name made) carry escapes anywhere; one in the last name asks for its exact entry.
    expect_status("an escaped name", paths_parse("mc0:/BASLUS-21005KINGDOM%232", 0, &path, &exact), 0);
    check("its bytes, its exact entry", strcmp(path.inner, "BASLUS-21005KINGDOM#2") == 0 && exact == 1);
    expect_status("an escaped folder", paths_parse("mc0:/A%23B/x.bin", 0, &path, &exact), 0);
    check("an escaped folder asks for no exact entry", strcmp(path.inner, "A#B/x.bin") == 0 && exact == 0);
    expect_status("a bad escape", paths_parse("mc0:/A%4", 0, &path, &exact), -EINVAL);

    // Names made (the last name of PATH_WRITE, PATH_COMMIT, PATH_MKDIR and PATH_RENAME's new path) keep today's rules.
    expect_status("a made name with an escape", paths_parse("mc0:/SAVE/A%23B", 1, &path, NULL), -EINVAL);
    expect_status("a made name escaping a letter", paths_parse("hdd0:+OPL/APPS/%41", 1, &path, NULL), -EINVAL);
    expect_status("a made name in an escaped folder", paths_parse("mc0:/A%23B/new.bin", 1, &path, NULL), 0);
    check("in the folder's bytes", strcmp(path.inner, "A#B/new.bin") == 0);
    expect_status("a made name in a folder of the rules", paths_parse("mc0:/SAVE/new.bin", 1, &path, NULL), 0);
    char text[PATHS_PATH_BYTES];
    strcpy(text, "hdd0:+OPL/APPS/");
    memset(text + 15, 'n', 65);
    text[80] = '\0';
    expect_status("a made name of 65 bytes", paths_parse(text, 1, &path, NULL), -EINVAL);
    expect_status("an existing name of 65 bytes", paths_parse(text, 0, &path, NULL), 0);

    // On a memory card a name has at most 31 bytes, however it is written.
    strcpy(text, "mc0:/");
    for (int i = 0; i < PATHS_CARD_NAME_MAX; i++)
        strcat(text, "%41");
    path = must_decode(text);
    expect_status("31 escaped bytes on a card", paths_names_fit(&path), 0);
    strcat(text, "%41");
    path = must_decode(text);
    expect_status("32 escaped bytes on a card", paths_names_fit(&path), -ENAMETOOLONG);
}

static void expect_judged(const char *wire, enum guard_op op, enum guard_class expected, const char *expected_reason)
{
    char reason[GUARD_REASON_MAX];
    struct guard_path path = must_decode(wire);
    enum guard_class got = paths_classify(&setup, &path, op, reason);
    if (got != expected || (expected_reason != NULL && strcmp(reason, expected_reason) != 0)
        || (expected != GUARD_FREE && reason[0] == '\0'))
    {
        printf("FAIL judged %s op %d: class %d (\"%s\"), expected %d\n", wire, (int)op, (int)got, reason,
               (int)expected);
        failures++;
    }
}

static void expect_delete_decoded(const char *wire, enum guard_class expected, int expected_keep)
{
    char reason[GUARD_REASON_MAX];
    int keep = -1;
    struct guard_path path = must_decode(wire);
    enum guard_class got = paths_delete_class(&setup, &path, &keep, reason);
    if (got != expected || (expected != GUARD_NEVER && keep != expected_keep)
        || (expected != GUARD_FREE && reason[0] == '\0'))
    {
        printf("FAIL delete %s: class %d keep %d (\"%s\"), expected %d keep %d\n", wire, (int)got, keep, reason,
               (int)expected, expected_keep);
        failures++;
    }
}

#define CARD_REASON "Loadout asks before it changes a memory card."

static void test_judging(void)
{
    char reason[GUARD_REASON_MAX];

    // A decoded name that equals a protected one is that one.
    reset();
    expect_judged("mc0:/B%41EXEC-SYSTEM/osdmain.elf", GUARD_WRITE, GUARD_NEVER, NULL);
    expect_judged("mc0:/B%41EXEC-SYSTEM/osdmain.elf", GUARD_DELETE, GUARD_NEVER, NULL);
    expect_judged("mc0:/BAEXEC-SYSTEM/osd%5B1%5D.elf", GUARD_DELETE, GUARD_NEVER, NULL);
    expect_judged("mc0:/B%41EXEC-SYSTEM/osdmain.elf", GUARD_READ, GUARD_FREE, "");

    // A byte a name can't have is judged as '_': mc0:/OPL#/conf_opl.cfg gets the class of mc0:/OPL_/conf_opl.cfg.
    struct guard_path underscore = must_parse("mc0:/OPL_/conf_opl.cfg");
    enum guard_class expected = paths_classify(&setup, &underscore, GUARD_WRITE, reason);
    check("mc0:/OPL_/conf_opl.cfg asks the card's question",
          expected == GUARD_CONFIRM && strcmp(reason, CARD_REASON) == 0);
    expect_judged("mc0:/OPL%23/conf_opl.cfg", GUARD_WRITE, expected, reason);
    add(setup.never, &setup.never_count, "mc0:/X_Y/DRV.IRX");
    expect_judged("mc0:/X%23Y/DRV.IRX", GUARD_WRITE, GUARD_NEVER, "A launcher loads this driver when the PS2 starts.");
    expect_judged("mc0:/X%23Y", GUARD_DELETE, GUARD_NEVER, NULL);

    // A launcher's file named with a FAT character (FunTuna's own settings name mc?:/BOOT/POWEROFF,ELF) is judged as
    // itself too, and a delete keeps it as its .bak.
    reset();
    int both = 0;
    int wild = 0;
    check("FunTuna's file", guard_from_launcher("mc?:/BOOT/POWEROFF,ELF", &setup.confirm[0], &both, &wild) == 0);
    setup.confirm_count = 1;
    expect_judged("mc0:/BOOT/POWEROFF%2CELF", GUARD_DELETE, GUARD_CONFIRM, "A launcher starts this file.");
    expect_delete_decoded("mc0:/BOOT/POWEROFF%2CELF", GUARD_CONFIRM, 1);
    expect_delete_decoded("mc0:/BOOT/POWEROFF%2CELX", GUARD_CONFIRM, 0);

    // On the stick each odd character is also judged as any one character, as FatFs folds case and characters for a
    // long name, and the stricter class wins.
    reset();
    expect_judged("mass0:/RE%C5%BFCUE.ELF", GUARD_WRITE, GUARD_NEVER, NULL);
    expect_judged("mass0:/r%C3%A9scue.elf", GUARD_WRITE, GUARD_NEVER, NULL);
    expect_judged("mass0:/r%C3%A9scue.elf", GUARD_RENAME_TO, GUARD_NEVER, NULL);
    expect_judged("mass0:/APPS/Pok%C3%A9mon", GUARD_WRITE, GUARD_FREE, "");
    expect_judged("mass0:/RESCUE%C3%A9.ELF", GUARD_WRITE, GUARD_FREE, "");
    add(setup.confirm, &setup.confirm_count, "mass0:/RESCUE1.ELF");
    expect_judged("mass0:/RESCUE%C3%A9.ELF", GUARD_WRITE, GUARD_CONFIRM, "A launcher starts this file.");
    expect_delete_decoded("mass0:/RESCUE%C3%A9.ELF", GUARD_CONFIRM, 1);
    // Not on a memory card, whose driver compares bytes: there only the card's own question.
    add(setup.confirm, &setup.confirm_count, "mc0:/RESCUE1.ELF");
    expect_judged("mc0:/RESCUE%C3%A9.ELF", GUARD_WRITE, GUARD_CONFIRM, CARD_REASON);
    expect_delete_decoded("mc0:/RESCUE%C3%A9.ELF", GUARD_CONFIRM, 0);
    // A write's .bak and .part beside a name: a launcher's file named so is judged too.
    reset();
    add(setup.confirm, &setup.confirm_count, "mass0:/APPS/A.ELF.bak");
    struct guard_path odd = must_decode("mass0:/APPS/%C3%A9.ELF");
    check("a .bak a launcher starts", paths_write_class(&setup, &odd, reason) == GUARD_CONFIRM);

    // An odd .ELF when a launcher's settings couldn't be read.
    reset();
    setup.config_unparsed = 1;
    expect_judged("mass0:/APPS/%C3%A9.ELF", GUARD_WRITE, GUARD_CONFIRM, NULL);
    expect_judged("hdd0:+OPL/APPS/SMS/BOOT%5B1%5D.ELF", GUARD_WRITE, GUARD_CONFIRM, NULL);
    expect_judged("hdd0:+OPL/APPS/SMS/notes%5B1%5D.txt", GUARD_WRITE, GUARD_FREE, "");
    setup.config_unparsed = 0;

    // In a folder walk the stick's names are judged as any character too.
    expect_walk_class("mass0:/PS2BB\xc5\x81/CONFIG.INI", GUARD_DELETE, GUARD_NEVER);
    expect_walk_class("mass0:/APPS/Pok\xc3\xa9mon/BOOT.ELF", GUARD_DELETE, GUARD_FREE);

    // OPL's partition: an odd name outside an app's folder takes the delete rule, inside one it is Free, and Loadout
    // Bay's own folder stays Never.
    expect_delete_decoded("hdd0:+OPL/ART/%5Bx%5D.png", GUARD_CONFIRM, 0);
    expect_delete_decoded("hdd0:+OPL/APPS/SMS/readme%20%5Ben%5D.txt", GUARD_FREE, 0);
    expect_delete_decoded("hdd0:+OPL/APPS/Loadout-Bay/a%26b", GUARD_NEVER, 0);
    expect_judged("hdd0:+OPL/APPS/Loadout-B%61y/x%5B1%5D", GUARD_WRITE, GUARD_NEVER, NULL);
}

// The spelling a command acts on: paths_spelling of text, parsed as a made name or an existing one; the status, and
// when 0 the partition and inner it acts on.
static void expect_spelling(const char *text, int made, int change, int expected, const char *partition,
                            const char *inner)
{
    struct guard_path path;
    memset(&path, 0, sizeof(path));
    int parsed = paths_parse(text, made, &path, NULL);
    int got = parsed == 0 ? paths_spelling(&setup, text, change, &path) : parsed;
    if (parsed != 0 || got != expected
        || (expected == 0 && (strcmp(path.partition, partition) != 0 || strcmp(path.inner, inner) != 0)))
    {
        printf("FAIL spelling of %s (change %d): %d, \"%s\" \"%s\", expected %d\n", text, change, got, path.partition,
               path.inner, expected);
        failures++;
    }
}

static void test_spelling(void)
{
    char reason[GUARD_REASON_MAX];

    // A memory card with an icon exploit: its BOOT folder is Never, but FunTuna's settings file there is Confirm, and
    // the guard matches it in any case. On the card, which tells cases apart, BOOT/funtuna.cnf is another file.
    reset();
    setup.card_icon_exploit[0] = 1;
    add(setup.configs, &setup.config_count, "mc0:/BOOT/FUNTUNA.CNF");
    add(setup.confirm, &setup.confirm_count, "hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF");
    struct guard_path variant = must_parse("mc0:/BOOT/funtuna.cnf");
    check("the guard takes the other case for FunTuna's file",
          paths_write_class(&setup, &variant, reason) == GUARD_CONFIRM);

    // So a change through an escaped path that is a launcher's file only in another case is refused: a write (or its
    // commit) of mc0:/BOO%54/funtuna.cnf, the same as a rename's new name for FUNTUNA.CNF, and an old one.
    expect_spelling("mc0:/BOO%54/funtuna.cnf", 1, 1, -EINVAL, "", "");
    expect_spelling("mc0:/BOOT/funtun%61.cnf", 0, 1, -EINVAL, "", "");
    expect_spelling("hdd0:+OPL/apps/opl/opnps2l%64.elf", 0, 1, -EINVAL, "", "");
    // Without an escape the path takes the file's own spelling, as before.
    expect_spelling("mc0:/BOOT/funtuna.cnf", 1, 1, 0, "", "BOOT/FUNTUNA.CNF");
    expect_spelling("hdd0:+opl/apps/opl/opnps2ld.elf", 0, 1, 0, "+OPL", "APPS/OPL/OPNPS2LD.ELF");
    // An escaped path of the file's own bytes, or of no launcher's file, is taken as it is.
    expect_spelling("mc0:/BOO%54/FUNTUNA.CNF", 1, 1, 0, "", "BOOT/FUNTUNA.CNF");
    expect_spelling("mc0:/BOO%54/new.bin", 1, 1, 0, "", "BOOT/new.bin");
    expect_spelling("mc0:/SAVE/A%23B", 0, 1, 0, "", "SAVE/A#B");
    expect_spelling("mc0:/BOOT/a%23b", 0, 1, 0, "", "BOOT/a#b");
    // Reading through an escaped path takes its bytes, whatever the guard would match: it changes nothing.
    expect_spelling("mc0:/BOO%54/funtuna.cnf", 0, 0, 0, "", "BOOT/funtuna.cnf");

    // OPL's partition always takes its own name, escaped or not, so no partition of that name in another case is used
    // as OPL's.
    expect_spelling("hdd0:+op%6C/APPS/x", 1, 1, 0, "+OPL", "APPS/x");
    expect_spelling("hdd0:+op%6C/APPS/x", 0, 0, 0, "+OPL", "APPS/x");
    expect_spelling("hdd0:+opl/APPS/x", 1, 1, 0, "+OPL", "APPS/x");
    expect_spelling("hdd0:+OPL/APPS/A%23B", 0, 1, 0, "+OPL", "APPS/A#B");
    expect_spelling("hdd0:+OPL2/APPS/A%23B", 0, 1, 0, "+OPL2", "APPS/A#B");
}

static void test_exact_entry(void)
{
    struct guard_path path;
    char io[PATHS_PATH_BYTES + 16];
    int exact = 0;

    // A memory card holds A#B and a#b: a delete of mc0:/A%23B finds A#B's entry, and only A#B goes.
    fake_reset();
    fake_add("mc0:/", 1);
    fake_add_file("mc0:/A#B", 10, 1);
    fake_add_file("mc0:/a#b", 20, 2);
    expect_status("mc0:/A%23B", paths_parse("mc0:/A%23B", 0, &path, &exact), 0);
    paths_io(&path, "", io, sizeof(io));
    check("its exact entry is asked for", exact == 1 && strcmp(io, "mc0:/A#B") == 0);
    expect_status("the exact entry", paths_exact_kind(&fake_card, io), 1);
    check("looking changes nothing", fake_changes == 0);
    expect_status("then it goes, as PATH_DELETE deletes it", fake_card.remove(io), 0);
    check("only A#B went", !fake_has("mc0:/A#B") && fake_tag("mc0:/a#b") == 2);

    // The stick's driver finds a name in any case: with only a#b there, mc0:/A%23B's entry isn't, so PATH_DELETE
    // answers -ENOENT where the driver alone would take a#b.
    fake_reset();
    fake_fold = 1;
    fake_add("mass0:/", 1);
    fake_add_file("mass0:/a#b", 20, 2);
    fake_add("mass0:/D#", 1);
    fake_add_file("mass0:/D#/x\xe9", 5, 3);
    expect_status("no entry of those bytes", paths_exact_kind(&fake_fs, "mass0:/A#B"), 0);
    check("the driver alone takes another entry", fake_find("mass0:/A#B") >= 0);
    expect_status("a folder's entry", paths_exact_kind(&fake_fs, "mass0:/D#"), 2);
    expect_status("in a folder", paths_exact_kind(&fake_fs, "mass0:/D#/x\xe9"), 1);
    expect_status("in a folder, in another case", paths_exact_kind(&fake_fs, "mass0:/D#/X\xe9"), 0);
    expect_status("no folder", paths_exact_kind(&fake_fs, "mass0:/E#/x"), -ENOENT);
    fake_entry_error = -EIO;
    expect_status("a listing that fails", paths_exact_kind(&fake_fs, "mass0:/a#b"), -EIO);
    check("nothing changed", fake_changes == 0);
    fake_reset();
}

static void expect_names(const char *text, int last, int expected)
{
    struct guard_path path = must_decode(text);
    int got = paths_exact_names(&fake_fs, text, &path, last);
    if (got != expected)
    {
        printf("FAIL exact names of %s (last %d): %d, expected %d\n", text, last, got, expected);
        failures++;
    }
}

// The stick's driver also finds a long-named folder by its short name, which the guard doesn't know: every escaped name is
// found by its exact bytes in its folder's listing first.
static void test_exact_names(void)
{
    reset();
    add(setup.confirm, &setup.confirm_count, "mass0:/APPS/wLaunchELF/BOOT.ELF"); // a launcher starts it
    fake_reset();
    fake_fold = 1;
    fake_add("mass0:/", 1);
    fake_add("mass0:/APPS", 1);
    fake_add("mass0:/APPS/wLaunchELF", 1);
    fake_add_file("mass0:/APPS/wLaunchELF/BOOT.ELF", 10, 1);
    fake_short = "mass0:/APPS/WLAUNC~1";
    fake_long = "mass0:/APPS/wLaunchELF";
    check("the driver takes the short name to the launcher's file", fake_has("mass0:/APPS/WLAUNC~1/BOOT.ELF"));
    expect_judged("mass0:/APPS/WLAUNC%7E1/BOOT.ELF", GUARD_DELETE, GUARD_FREE, ""); // the guard alone would let it go
    expect_names("mass0:/APPS/WLAUNC%7E1/BOOT.ELF", 0, -ENOENT);
    expect_names("mass0:/APPS/WLAUNC%7E1/BOOT.ELF", 1, -ENOENT);
    expect_names("mass0:/APPS/WLAUNC%7E1/BOOT%2EELF", 0, -ENOENT);
    expect_names("Mass0://APPS//WLAUNC%7E1//BOOT.ELF/", 0, -ENOENT); // empty names are skipped
    expect_names("mass0:/%41PPS/WLAUNC%7E1/new.elf", 0, -ENOENT);
    // The last name: looked up here only for a command that doesn't look it up itself.
    expect_names("mass0:/APPS/WLAUNC%7E1", 1, -ENOENT);
    expect_names("mass0:/APPS/WLAUNC%7E1", 0, 0);
    // The folder's own bytes, escaped or not, are it; in another case they aren't, when escaped.
    expect_names("mass0:/APPS/w%4CaunchELF/BOOT.ELF", 0, 0);
    expect_names("mass0:/APPS/w%4CaunchELF", 1, 0);
    expect_names("mass0:/APPS/W%4CAUNCHELF/BOOT.ELF", 0, -ENOENT);
    expect_names("mass0:/APPS/WLAUNCHELF/BOOT.ELF", 1, 0); // no escape: no look
    expect_names("mass0:/APPS/wLaunchELF/B%4FOT.ELF", 1, 0);
    // A folder listed by its short name, as the driver lists one whose long name its code page can't hold.
    fake_add("mass0:/APPS/POKMON~1", 1);
    fake_add_file("mass0:/APPS/POKMON~1/BOOT.ELF", 5, 2);
    expect_names("mass0:/APPS/POKMON%7E1/BOOT.ELF", 0, 0);
    expect_names("mass0:/APPS/POKMON%7E1", 1, 0);
    // A driver's folder, at the root.
    reset();
    add(setup.never, &setup.never_count, "mass0:/PS2BBL-DRIVERS/x.irx");
    fake_add("mass0:/PS2BBL-DRIVERS", 1);
    fake_add_file("mass0:/PS2BBL-DRIVERS/x.irx", 5, 3);
    fake_short = "mass0:/PS2BBL~1";
    fake_long = "mass0:/PS2BBL-DRIVERS";
    check("the driver takes it to the launcher's driver", fake_has("mass0:/PS2BBL~1/x.irx"));
    expect_judged("mass0:/PS2BBL%7E1/x.irx", GUARD_WRITE, GUARD_FREE, "");
    expect_names("mass0:/PS2BBL%7E1/x.irx", 0, -ENOENT);
    expect_names("mass0:/PS2BBL%2DDRIVERS/x.irx", 0, 0);
    // A listing that fails, and the devices whose drivers have one name for each entry.
    fake_failing_folder = "mass0:/APPS";
    expect_names("mass0:/APPS/WLAUNC%7E1/BOOT.ELF", 0, -EIO);
    fake_failing_folder = NULL;
    expect_names("mc0:/A%23B/x%21", 1, 0);
    expect_names("hdd0:+OPL/A%23B/x%21", 1, 0);
    expect_names("mass0:/", 1, 0);
    check("looking changes nothing", fake_changes == 0);
    fake_reset();
}

static void expect_slot(const char *name, const u8 *slot, const char *entry_name, u32 entry_flags, u32 size,
                        u32 modified)
{
    static u8 expected[PATHS_ENTRY_BYTES];
    memset(expected, 0, sizeof(expected));
    memcpy(expected, entry_name, strlen(entry_name));
    put_u32(expected + PATHS_NAME_BYTES, entry_flags);
    put_u32(expected + PATHS_NAME_BYTES + 4, size);
    put_u32(expected + PATHS_NAME_BYTES + 8, modified);
    check(name, memcmp(slot, expected, PATHS_ENTRY_BYTES) == 0);
}

static void test_list_entries(void)
{
    static u8 out[4 * PATHS_ENTRY_BYTES];
    char longest[PATHS_NAME_BYTES];
    char too_long[PATHS_NAME_BYTES + 1];
    memset(longest, 'L', PATHS_NAME_BYTES - 1);
    longest[PATHS_NAME_BYTES - 1] = '\0';
    memset(too_long, 'T', PATHS_NAME_BYTES);
    too_long[PATHS_NAME_BYTES] = '\0';
    u32 total = 0;
    u32 count = 0;

    // Without the flag, as before, byte for byte: only names a path carries as they are.
    memset(out, 0xAA, sizeof(out));
    paths_list_add("KINGDOM#2", 0, 1, 0, 0, 0, out, &total, &count);
    paths_list_add("BOOT.ELF", 0, 0, 1234, 5678, 0, out, &total, &count);
    paths_list_add(longest, 0, 0, 1, 1, 0, out, &total, &count);
    paths_list_add("..", 0, 1, 0, 0, 0, out, &total, &count);
    check("without the flag: BOOT.ELF alone", total == 1 && count == 1);
    expect_slot("BOOT.ELF as before", out, "BOOT.ELF", 0, 1234, 5678);

    // With it: KINGDOM#2 as its bytes, marked odd; a name of 68 bytes, "." and ".." left out and not counted.
    total = count = 0;
    memset(out, 0xAA, sizeof(out));
    paths_list_add("KINGDOM#2", PATHS_FLAG_ALL_NAMES, 1, 0, 0, 0, out, &total, &count);
    paths_list_add(too_long, PATHS_FLAG_ALL_NAMES, 0, 5, 7, 0, out, &total, &count);
    paths_list_add(".", PATHS_FLAG_ALL_NAMES, 1, 0, 0, 0, out, &total, &count);
    paths_list_add("..", PATHS_FLAG_ALL_NAMES, 1, 0, 0, 0, out, &total, &count);
    paths_list_add("", PATHS_FLAG_ALL_NAMES, 0, 0, 0, 0, out, &total, &count);
    paths_list_add("BOOT.ELF", PATHS_FLAG_ALL_NAMES, 0, 1234, 5678, 0, out, &total, &count);
    paths_list_add(longest, PATHS_FLAG_ALL_NAMES, 0, 9, 0, 0, out, &total, &count);
    paths_list_add("Pok\xc3\xa9mon", PATHS_FLAG_ALL_NAMES, 1, 0, 3, 0, out, &total, &count);
    check("with the flag: four", total == 4 && count == 4);
    expect_slot("KINGDOM#2, odd", out, "KINGDOM#2", PATHS_ENTRY_FOLDER | PATHS_ENTRY_ODD, 0, 0);
    expect_slot("BOOT.ELF isn't odd", out + PATHS_ENTRY_BYTES, "BOOT.ELF", 0, 1234, 5678);
    expect_slot("67 bytes, odd", out + 2 * PATHS_ENTRY_BYTES, longest, PATHS_ENTRY_ODD, 9, 0);
    expect_slot("UTF-8, odd", out + 3 * PATHS_ENTRY_BYTES, "Pok\xc3\xa9mon", PATHS_ENTRY_FOLDER | PATHS_ENTRY_ODD, 0,
                3);

    // Paged: from the second entry on, the first only counted.
    total = count = 0;
    paths_list_add("KINGDOM#2", PATHS_FLAG_ALL_NAMES, 0, 1, 1, 1, out, &total, &count);
    paths_list_add("BOOT.ELF", PATHS_FLAG_ALL_NAMES, 0, 2, 2, 1, out, &total, &count);
    check("paged", total == 2 && count == 1);
    expect_slot("the second entry first", out, "BOOT.ELF", 0, 2, 2);

    // On a memory card each entry's mode, as the card's driver tells it, goes in the flags' upper half, by the entry's
    // name: in the folder's order, an entry the page doesn't hold changing nothing.
    total = count = 0;
    paths_list_add("BASLUS-21005KH2S00", 0, 1, 0, 0, 0, out, &total, &count);
    paths_list_add("icon.sys", 0, 0, 964, 7, 0, out, &total, &count);
    paths_list_add("KINGDOM#2", PATHS_FLAG_ALL_NAMES, 1, 0, 0, 0, out, &total, &count);
    u32 cursor = 0;
    paths_list_mode(GUARD_MC0, out, count, ".", 0x8427, &cursor);
    paths_list_mode(GUARD_MC0, out, count, "BASLUS-21005KH2S00", 0x8427, &cursor);
    paths_list_mode(GUARD_MC0, out, count, "icon.sys", 0x8417, &cursor);
    paths_list_mode(GUARD_MC0, out, count, "KINGDOM#2", 0xA42F, &cursor);
    paths_list_mode(GUARD_MC0, out, count, "MISSING", 0x8417, &cursor);
    expect_slot("a folder's mode", out, "BASLUS-21005KH2S00", 0x84270000u | PATHS_ENTRY_FOLDER, 0, 0);
    expect_slot("a file's mode", out + PATHS_ENTRY_BYTES, "icon.sys", 0x84170000u, 964, 7);
    expect_slot("an odd name's mode", out + 2 * PATHS_ENTRY_BYTES, "KINGDOM#2",
                0xA42F0000u | PATHS_ENTRY_FOLDER | PATHS_ENTRY_ODD, 0, 0);
    // Out of the folder's order too.
    cursor = 2;
    paths_list_mode(GUARD_MC1, out, count, "BASLUS-21005KH2S00", 0x8027, &cursor);
    expect_slot("found before the cursor", out, "BASLUS-21005KH2S00", 0x80270000u | PATHS_ENTRY_FOLDER, 0, 0);
    // Only on a memory card.
    cursor = 0;
    paths_list_mode(GUARD_HDD, out, count, "icon.sys", 0x1234, &cursor);
    paths_list_mode(GUARD_MASS, out, count, "icon.sys", 0x1234, &cursor);
    expect_slot("not on another device", out + PATHS_ENTRY_BYTES, "icon.sys", 0x84170000u, 964, 7);
}

// --- PATH_TREE ---

static struct paths_tree tree;
static struct paths_tree whole;

// The walk pauses once it has counted this many places in a call; 0 never.
static u32 pause_every;

static int pause_after(void *context, u32 places)
{
    (void)context;
    return pause_every > 0 && places >= pause_every;
}

// A USB stick: at its root a folder whose odd name is judged as PS2BBL (Ł as any one character), whose CONFIG.INI would
// start the PS2; then APPS with a file, a folder named in another language holding a file of 5 GiB and another file, a
// folder whose name the stick's driver can't take ('?') with a file in it, and a file of exactly 4 GiB.
static void make_tree(void)
{
    fake_reset();
    fake_add("mass0:/", 1);
    fake_add("mass0:/PS2BB\xc5\x81", 1);
    fake_add_file("mass0:/PS2BB\xc5\x81/CONFIG.INI", 30, 1);
    fake_add("mass0:/APPS", 1);
    fake_add_file("mass0:/APPS/A.ELF", 1000, 2);
    fake_add("mass0:/APPS/Pok\xc3\xa9mon", 1);
    fake_add_file("mass0:/APPS/Pok\xc3\xa9mon/film.iso", 5ull << 30, 3);
    fake_add_file("mass0:/APPS/Pok\xc3\xa9mon/BOOT.ELF", 2000, 4);
    fake_add("mass0:/APPS/a?b", 1);
    fake_add_file("mass0:/APPS/a?b/c.txt", 5, 5);
    fake_add_file("mass0:/APPS/big.iso", 4ull << 30, 6);
}

// Starts the count of the path text names in the fake file system, as PATH_TREE finds it there: a root is a folder.
static int start_tree(const char *text, struct paths_tree *into)
{
    char io[PATHS_PATH_BYTES + 16];
    struct guard_path path = must_decode(text);
    paths_io(&path, "", io, sizeof(io));
    int i = fake_find(io);
    int kind = path.inner[0] == '\0' ? 2 : i < 0 ? 0 : fake[i].folder ? 2 : 1;
    return paths_tree_start(&setup, text, &path, io, kind, kind == 1 ? fake[i].size : 0, into);
}

static int same_count(const struct paths_tree *a, const struct paths_tree *b)
{
    return a->files == b->files && a->folders == b->folders && a->bytes == b->bytes && a->left_out == b->left_out
           && a->big_files == b->big_files && a->class == b->class && strcmp(a->reason, b->reason) == 0
           && strcmp(a->first_big, b->first_big) == 0;
}

static unsigned long get_u32(const u8 *at)
{
    return (unsigned long)at[0] | (unsigned long)at[1] << 8 | (unsigned long)at[2] << 16 | (unsigned long)at[3] << 24;
}

static unsigned long long get_u64(const u8 *at)
{
    return (unsigned long long)get_u32(at) | (unsigned long long)get_u32(at + 4) << 32;
}

#define STICK_NEVER "The PS2 would start from this file on a USB stick, so Loadout doesn't make it."

static void test_tree(void)
{
    // One walk of the whole stick: every place counted, a Never deep inside found and the count going on after it.
    reset();
    make_tree();
    expect_status("the count starts", start_tree("mass0:/", &whole), 0);
    check("a folder's count is open", whole.open && !whole.done && whole.files == 0 && whole.class == GUARD_FREE);
    expect_status("one walk", paths_tree_walk(&fake_fs, &setup, &whole, NULL, NULL), 0);
    check("one walk: done", whole.done && !whole.open);
    check("one walk: files", whole.files == 5);
    check("one walk: folders", whole.folders == 3);
    check("one walk: bytes", whole.bytes == (9ull << 30) + 3030);
    check("one walk: names left out", whole.left_out == 2);
    check("one walk: big files", whole.big_files == 2);
    check("one walk: the first big file's path, escaped",
          strcmp(whole.first_big, "mass0:/APPS/Pok%C3%A9mon/film.iso") == 0);
    check("one walk: Never inside", whole.class == GUARD_NEVER && strcmp(whole.reason, STICK_NEVER) == 0);
    check("counting changes nothing", fake_changes == 0);

    // Paused after every place, every second or every fifth, and gone on with: the same count as one walk.
    static const u32 pauses[] = {1, 2, 5};
    for (size_t p = 0; p < sizeof(pauses) / sizeof(pauses[0]); p++)
    {
        char name[64];
        int replies = 0;
        int status;
        make_tree();
        start_tree("mass0:/", &tree);
        pause_every = pauses[p];
        status = paths_tree_walk(&fake_fs, &setup, &tree, pause_after, NULL);
        snprintf(name, sizeof(name), "paused every %lu: the first reply", (unsigned long)pauses[p]);
        check(name, status == 0 && !tree.done && tree.open
                        && tree.files + tree.folders + tree.left_out == pauses[p]);
        for (replies = 1; status == 0 && !tree.done && replies < 100; replies++)
        {
            status = paths_tree_walk(&fake_fs, &setup, &tree, pause_after, NULL);
        }

        snprintf(name, sizeof(name), "paused every %lu: the same count", (unsigned long)pauses[p]);
        check(name, status == 0 && tree.done && same_count(&tree, &whole));
    }

    pause_every = 0;

    // A "go on" goes on with the open walk of the same path. Another path, another flag, a walk that is done and one
    // another command ended get -EINVAL, so Loadout starts the count again.
    make_tree();
    start_tree("mass0:/", &tree);
    expect_status("a start", paths_tree_go_on(&tree, "mass0:/APPS", 0), 0);
    expect_status("go on", paths_tree_go_on(&tree, "mass0:/", 1), 1);
    expect_status("go on with another path", paths_tree_go_on(&tree, "mass0:/APPS", 1), -EINVAL);
    expect_status("another flag", paths_tree_go_on(&tree, "mass0:/", 2), -EINVAL);
    paths_tree_end(&tree);
    expect_status("go on after another command", paths_tree_go_on(&tree, "mass0:/", 1), -EINVAL);
    expect_status("a start after another command", paths_tree_go_on(&tree, "mass0:/", 0), 0);
    expect_status("go on after the walk is done", paths_tree_go_on(&whole, "mass0:/", 1), -EINVAL);

    // A file is counted whole at the start: one of 4 GiB is big, with its own path.
    make_tree();
    expect_status("a file", start_tree("mass0:/APPS/big.iso", &tree), 0);
    check("a file: done at once", tree.done && !tree.open && tree.files == 1 && tree.folders == 0
                                      && tree.bytes == 4ull << 30 && tree.big_files == 1
                                      && strcmp(tree.first_big, "mass0:/APPS/big.iso") == 0);
    expect_status("a file: no go on", paths_tree_go_on(&tree, "mass0:/APPS/big.iso", 1), -EINVAL);

    // An escaped folder: the places in it keep its bytes, escaped again in a big file's path.
    make_tree();
    start_tree("mass0:/APPS/Pok%C3%A9mon", &tree);
    paths_tree_walk(&fake_fs, &setup, &tree, NULL, NULL);
    check("an escaped folder", tree.done && tree.files == 2 && tree.folders == 0 && tree.bytes == (5ull << 30) + 2000
                                   && strcmp(tree.first_big, "mass0:/APPS/Pok%C3%A9mon/film.iso") == 0
                                   && tree.class == GUARD_FREE);

    // A partition's root: the class a delete of everything in it gets (Loadout Bay keeps itself in OPL's partition), a
    // big file's path under the partition, and a name too long once escaped left out.
    reset();
    fake_reset();
    fake_add("pfs0:/", 1);
    fake_add("pfs0:/ART", 1);
    fake_add_file("pfs0:/ART/a.png", 10, 1);
    fake_add_file("pfs0:/ART/x.iso", 6ull << 30, 2);
    char long_name[FAKE_PATH];
    strcpy(long_name, "pfs0:/ART/");
    memset(long_name + 10, '\xe9', 90);
    long_name[100] = '\0';
    fake_add_file(long_name, 7, 3);
    start_tree("hdd0:+OPL", &tree);
    paths_tree_walk(&fake_fs, &setup, &tree, NULL, NULL);
    check("a partition's root", tree.done && tree.files == 2 && tree.folders == 1 && tree.left_out == 1
                                    && tree.bytes == (6ull << 30) + 10 && strcmp(tree.first_big, "hdd0:+OPL/ART/x.iso") == 0
                                    && tree.class == GUARD_NEVER
                                    && strcmp(tree.reason, "Loadout Bay keeps itself in this folder.") == 0);

    // A folder in OPL's partition outside an app's folder asks before a delete; what is in it, by itself, doesn't.
    fake_reset();
    fake_add("pfs0:/ART", 1);
    fake_add_file("pfs0:/ART/a.png", 10, 1);
    start_tree("hdd0:+OPL/ART", &tree);
    paths_tree_walk(&fake_fs, &setup, &tree, NULL, NULL);
    check("the path's own class", tree.done && tree.files == 1 && tree.class == GUARD_CONFIRM
                                      && strcmp(tree.reason, "Loadout asks before deleting anything that isn't part of an app.") == 0);

    // A listing that fails ends the walk with its error.
    make_tree();
    start_tree("mass0:/", &tree);
    fake_entry_error = -EIO;
    expect_status("a listing that fails", paths_tree_walk(&fake_fs, &setup, &tree, NULL, NULL), -EIO);
    check("a listing that fails ends the walk", !tree.open);
    fake_entry_error = 0;

    // The reply: the counts, then the class, its reason and the first big file's path, each in its place.
    static u8 out[PATHS_TREE_REPLY_BYTES + 8];
    static u8 expected[PATHS_TREE_REPLY_BYTES];
    memset(out, 0xAA, sizeof(out));
    paths_tree_reply(&whole, out);
    check("reply size", PATHS_TREE_REPLY_BYTES == 424);
    check("reply: files, folders, bytes", get_u64(out) == 5 && get_u64(out + 8) == 3
                                              && get_u64(out + 16) == (9ull << 30) + 3030);
    check("reply: left out, big files, done, class", get_u32(out + 24) == 2 && get_u32(out + 28) == 2
                                                         && get_u32(out + 32) == 1 && get_u32(out + 36) == GUARD_NEVER);
    memset(expected, 0, sizeof(expected));
    strcpy((char *)expected + 40, STICK_NEVER);
    strcpy((char *)expected + 40 + PATHS_REASON_BYTES, "mass0:/APPS/Pok%C3%A9mon/film.iso");
    check("reply: the reason and the first big file, NUL-padded",
          memcmp(out + 40, expected + 40, PATHS_TREE_REPLY_BYTES - 40) == 0);
    check("reply: nothing past it", out[PATHS_TREE_REPLY_BYTES] == 0xAA);
}

// --- Memory cards ---

// libmc's sceMcType* values.
#define TYPE_NONE 0
#define TYPE_PS1 1
#define TYPE_PS2 2
#define TYPE_PDA 3

static void expect_kind(const char *name, int result, int type, int *unformatted, int expected)
{
    expect_status(name, paths_card_kind(result, type, unformatted), expected);
}

static void test_card_kinds(void)
{
    int unformatted = 0;
    expect_kind("a formatted card", 0, TYPE_PS2, &unformatted, PATHS_CARD_PS2);
    expect_kind("a formatted card put in", -1, TYPE_PS2, &unformatted, PATHS_CARD_PS2);
    // MCMAN answers -2 only at the first look after an unformatted card is put in, and libmc's format flag through the
    // BIOS's MCSERV follows that answer: the card is still unformatted at the next look, which answers 0.
    expect_kind("an unformatted card put in", -2, TYPE_PS2, &unformatted, PATHS_CARD_UNFORMATTED);
    check("an unformatted card is kept", unformatted == 1);
    expect_kind("the unformatted card looked at again", 0, TYPE_PS2, &unformatted, PATHS_CARD_UNFORMATTED);
    expect_kind("then a formatted card put in", -1, TYPE_PS2, &unformatted, PATHS_CARD_PS2);
    expect_kind("the formatted card again", 0, TYPE_PS2, &unformatted, PATHS_CARD_PS2);
    expect_kind("an unformatted card once more", -2, TYPE_PS2, &unformatted, PATHS_CARD_UNFORMATTED);
    expect_kind("taken out", -10, TYPE_NONE, &unformatted, PATHS_CARD_NONE);
    check("an empty slot forgets the unformatted card", unformatted == 0);
    expect_kind("still no card", -10, TYPE_NONE, &unformatted, PATHS_CARD_NONE);
    expect_kind("no card that answers otherwise", -11, TYPE_NONE, &unformatted, PATHS_CARD_NONE);
    expect_kind("a formatted card after the empty slot", 0, TYPE_PS2, &unformatted, PATHS_CARD_PS2);

    unformatted = 1;
    expect_kind("a PlayStation card", 0, TYPE_PS1, &unformatted, PATHS_CARD_PLAYSTATION);
    check("a PlayStation card isn't an unformatted PS2 card", unformatted == 0);
    expect_kind("a PlayStation card MCMAN won't open", -51, TYPE_PS1, &unformatted, PATHS_CARD_PLAYSTATION);
    expect_kind("a PocketStation", 0, TYPE_PDA, &unformatted, PATHS_CARD_OTHER);
    expect_kind("a type this copy doesn't know", 0, 7, &unformatted, PATHS_CARD_OTHER);
    expect_kind("a PS2 card whose free count failed", -5, TYPE_PS2, &unformatted, -EIO);
}

static void test_card_swaps(void)
{
    // mcGetInfo's results, from what the slot held at the look before to the answer now.
    check("the same card", paths_card_swapped(PATHS_HELD_CARD, 0) == 0);
    check("another formatted card", paths_card_swapped(PATHS_HELD_CARD, -1) == 1);
    check("an unformatted card where a formatted one was", paths_card_swapped(PATHS_HELD_CARD, -2) == 1);
    check("a card where there was none", paths_card_swapped(PATHS_HELD_NONE, 0) == 1);
    check("a formatted card where there was none", paths_card_swapped(PATHS_HELD_NONE, -1) == 1);
    check("an unformatted card where there was none", paths_card_swapped(PATHS_HELD_NONE, -2) == 1);
    check("still no card", paths_card_swapped(PATHS_HELD_NONE, -10) == 0);
    check("taken out: the commands answer -ENODEV anyway", paths_card_swapped(PATHS_HELD_CARD, -10) == 0);
    // An unformatted card: MCMAN may answer -2 at every look of it, or 0 after its first.
    check("the unformatted card's -2 again", paths_card_swapped(PATHS_HELD_UNFORMATTED, -2) == 0);
    check("the unformatted card's 0", paths_card_swapped(PATHS_HELD_UNFORMATTED, 0) == 0);
    check("a formatted card where an unformatted one was", paths_card_swapped(PATHS_HELD_UNFORMATTED, -1) == 1);

    // The sign during a connection: the first look at each slot is the baseline, even a -1 (the first look since the PS2
    // started answers so); later ones set the sign, which stays until the connection ends.
    static struct paths_cards cards;
    memset(&cards, 0x5A, sizeof(cards));
    paths_cards_forget(&cards);
    paths_card_seen(&cards, 1, -1, PATHS_CARD_PS2);
    paths_card_seen(&cards, 0, -10, PATHS_CARD_NONE);
    expect_status("the baseline is no swap", paths_card_stale(&cards, GUARD_MC1), 0);
    paths_card_seen(&cards, 1, 0, PATHS_CARD_PS2);
    expect_status("the same card", paths_card_stale(&cards, GUARD_MC1), 0);
    paths_card_seen(&cards, 1, -1, PATHS_CARD_PS2);
    expect_status("a change to mc1:/ after a swap", paths_card_stale(&cards, GUARD_MC1), -ESTALE);
    expect_status("the other slot", paths_card_stale(&cards, GUARD_MC0), 0);
    expect_status("the hard disk", paths_card_stale(&cards, GUARD_HDD), 0);
    expect_status("the USB stick", paths_card_stale(&cards, GUARD_MASS), 0);
    paths_card_seen(&cards, 1, 0, PATHS_CARD_PS2);
    expect_status("the swapped card looked at again", paths_card_stale(&cards, GUARD_MC1), -ESTALE);
    paths_card_seen(&cards, 1, -10, PATHS_CARD_NONE);
    expect_status("the swapped card taken out", paths_card_stale(&cards, GUARD_MC1), -ESTALE);
    paths_card_seen(&cards, 0, -10, PATHS_CARD_NONE);
    expect_status("slot 1 still empty", paths_card_stale(&cards, GUARD_MC0), 0);
    paths_card_seen(&cards, 0, 0, PATHS_CARD_PS2);
    expect_status("a card put into the empty slot 1", paths_card_stale(&cards, GUARD_MC0), -ESTALE);

    // The connection's end: the next connection starts from its own baseline.
    paths_cards_forget(&cards);
    expect_status("the next connection, slot 2", paths_card_stale(&cards, GUARD_MC1), 0);
    expect_status("the next connection, slot 1", paths_card_stale(&cards, GUARD_MC0), 0);
    paths_card_seen(&cards, 1, -1, PATHS_CARD_PS2);
    expect_status("the next connection's baseline", paths_card_stale(&cards, GUARD_MC1), 0);
    paths_card_seen(&cards, 1, -2, PATHS_CARD_UNFORMATTED);
    expect_status("an unformatted card swapped in", paths_card_stale(&cards, GUARD_MC1), -ESTALE);

    // A blank card, never formatted (PCSX2, 2026-12-02: every connection that found the setup marked it swapped): its first
    // look answers -2, and later ones -2 or 0 with no card changed. It is no swap, and it can be formatted.
    paths_cards_forget(&cards);
    paths_card_seen(&cards, 1, -2, PATHS_CARD_UNFORMATTED);
    paths_card_seen(&cards, 1, -2, PATHS_CARD_UNFORMATTED);
    paths_card_seen(&cards, 1, 0, PATHS_CARD_UNFORMATTED);
    paths_card_seen(&cards, 1, -2, PATHS_CARD_UNFORMATTED);
    expect_status("a blank card looked at again and again", paths_card_stale(&cards, GUARD_MC1), 0);
    expect_status("a blank card can be formatted", paths_card_formattable(&cards, 1, PATHS_CARD_UNFORMATTED), 0);
    // Found unformatted in an earlier connection: its baseline answers 0, and the next -2 is the same card.
    paths_cards_forget(&cards);
    paths_card_seen(&cards, 1, 0, PATHS_CARD_UNFORMATTED);
    paths_card_seen(&cards, 1, -2, PATHS_CARD_UNFORMATTED);
    expect_status("a blank card known from before", paths_card_formattable(&cards, 1, PATHS_CARD_UNFORMATTED), 0);
    paths_card_seen(&cards, 1, -1, PATHS_CARD_PS2);
    expect_status("a formatted card put in for the blank one", paths_card_formattable(&cards, 1, PATHS_CARD_PS2), -ESTALE);

    // A look that failed (a PS2 card whose free count failed) says nothing: it takes no baseline, and the next good look
    // is no swap.
    paths_cards_forget(&cards);
    paths_card_seen(&cards, 1, -5, -EIO);
    paths_card_seen(&cards, 1, 0, PATHS_CARD_PS2);
    expect_status("a failed first look", paths_card_stale(&cards, GUARD_MC1), 0);
    paths_card_seen(&cards, 1, -5, -EIO);
    paths_card_seen(&cards, 1, 0, PATHS_CARD_PS2);
    expect_status("a failed look between two good ones", paths_card_stale(&cards, GUARD_MC1), 0);

    // A card file operation answering MCMAN's -1 (another card put in, which the operation took from the next look): the
    // slot's swap sign, and -ESTALE. Its other answers are paths_card_status's.
    paths_cards_forget(&cards);
    paths_card_seen(&cards, 0, 0, PATHS_CARD_PS2);
    paths_card_seen(&cards, 1, 0, PATHS_CARD_PS2);
    expect_status("an operation's no entry", paths_card_op_status(&cards, 1, -4), -ENOENT);
    expect_status("an operation's not formatted", paths_card_op_status(&cards, 1, -2), PATHS_NOT_FORMATTED);
    expect_status("an operation's count", paths_card_op_status(&cards, 1, 42), 42);
    expect_status("no sign from other answers", paths_card_stale(&cards, GUARD_MC1), 0);
    expect_status("an operation's card changed", paths_card_op_status(&cards, 1, -1), -ESTALE);
    expect_status("the operation's -1 is the swap sign", paths_card_stale(&cards, GUARD_MC1), -ESTALE);
    expect_status("the other slot keeps none", paths_card_stale(&cards, GUARD_MC0), 0);
    paths_card_seen(&cards, 1, 0, PATHS_CARD_PS2);
    expect_status("the next look doesn't clear it", paths_card_stale(&cards, GUARD_MC1), -ESTALE);
    // Before a slot's baseline nothing was read from the card in this connection: -ESTALE, and no sign to keep.
    paths_cards_forget(&cards);
    expect_status("an operation's -1 before the baseline", paths_card_op_status(&cards, 1, -1), -ESTALE);
    paths_card_seen(&cards, 1, 0, PATHS_CARD_PS2);
    expect_status("no sign kept from before the baseline", paths_card_stale(&cards, GUARD_MC1), 0);
    paths_card_changed(&cards, 1);
    expect_status("a change found another way", paths_card_stale(&cards, GUARD_MC1), -ESTALE);

    // What CARD_FORMAT takes: a PS2 card, formatted or not, not swapped.
    paths_cards_forget(&cards);
    paths_card_seen(&cards, 0, 0, PATHS_CARD_PS2);
    expect_status("formattable: a formatted card", paths_card_formattable(&cards, 0, PATHS_CARD_PS2), 0);
    expect_status("formattable: no card", paths_card_formattable(&cards, 0, PATHS_CARD_NONE), -ENODEV);
    expect_status("formattable: a PlayStation card", paths_card_formattable(&cards, 0, PATHS_CARD_PLAYSTATION), -ENODEV);
    expect_status("formattable: another kind", paths_card_formattable(&cards, 0, PATHS_CARD_OTHER), -ENODEV);
    expect_status("formattable: a failed look", paths_card_formattable(&cards, 0, -EIO), -EIO);
    paths_card_seen(&cards, 0, -1, PATHS_CARD_PS2);
    expect_status("formattable: a swapped card", paths_card_formattable(&cards, 0, PATHS_CARD_PS2), -ESTALE);
    paths_card_seen(&cards, 1, -1, PATHS_CARD_PS2);
    paths_card_seen(&cards, 1, -2, PATHS_CARD_UNFORMATTED);
    expect_status("formattable: an unformatted card swapped in", paths_card_formattable(&cards, 1, PATHS_CARD_UNFORMATTED),
                  -ESTALE);

    // CARD_INFO's reply: kind, free KB, size KB (not known) and flags, slot 1 then slot 2 (swapped).
    paths_cards_forget(&cards);
    paths_card_seen(&cards, 1, 0, PATHS_CARD_PS2);
    paths_card_seen(&cards, 1, -1, PATHS_CARD_PS2);
    static u8 out[PATHS_CARD_INFO_BYTES + 4];
    const int kind[2] = {PATHS_CARD_PS2, PATHS_CARD_UNFORMATTED};
    const u32 free_kb[2] = {3412, 0};
    memset(out, 0xAA, sizeof(out));
    paths_card_info_reply(kind, free_kb, &cards, out);
    check("reply size", PATHS_CARD_INFO_BYTES == 32);
    check("reply: slot 1", get_u32(out) == PATHS_CARD_PS2 && get_u32(out + 4) == 3412 && get_u32(out + 8) == 0
                               && get_u32(out + 12) == 0);
    check("reply: slot 2", get_u32(out + 16) == PATHS_CARD_UNFORMATTED && get_u32(out + 20) == 0 && get_u32(out + 24) == 0
                               && get_u32(out + 28) == PATHS_CARD_SWAPPED);
    check("reply: nothing past it", out[PATHS_CARD_INFO_BYTES] == 0xAA);

    // CARD_FORMAT's request: the flags, then the slot.
    static u8 request[PATHS_CARD_FORMAT_BYTES + 4];
    u32 flags = 9;
    u32 slot = 9;
    memset(request, 0, sizeof(request));
    put_u32(request, PATHS_FLAG_CONFIRMED);
    put_u32(request + 4, 1);
    expect_status("format request", paths_card_request(request, PATHS_CARD_FORMAT_BYTES, &flags, &slot), 0);
    check("format request's fields", flags == PATHS_FLAG_CONFIRMED && slot == 1);
    put_u32(request, 0);
    put_u32(request + 4, 0);
    expect_status("format request without the yes", paths_card_request(request, PATHS_CARD_FORMAT_BYTES, &flags, &slot), 0);
    check("format request without the yes: fields", flags == 0 && slot == 0);
    expect_status("format request too short", paths_card_request(request, PATHS_CARD_FORMAT_BYTES - 1, &flags, &slot), -EINVAL);
    expect_status("format request too long", paths_card_request(request, PATHS_CARD_FORMAT_BYTES + 4, &flags, &slot), -EINVAL);
    put_u32(request + 4, 2);
    expect_status("format request of a third slot", paths_card_request(request, PATHS_CARD_FORMAT_BYTES, &flags, &slot), -EINVAL);
    put_u32(request, PATHS_FLAG_ALL_NAMES);
    put_u32(request + 4, 0);
    expect_status("format request with another flag", paths_card_request(request, PATHS_CARD_FORMAT_BYTES, &flags, &slot), -EINVAL);
    put_u32(request, 0x2);
    expect_status("format request with the new card file flag", paths_card_request(request, PATHS_CARD_FORMAT_BYTES, &flags, &slot), -EINVAL);
}

// --- A command's device and setup ---

// The console, scripted: MCMAN's -1 waiting at a slot for whichever comes first, which of a slot's looks fails (1 is the
// first), and what the setup's detect does and answers.
static struct paths_cards step_cards;
static int step_news[2];
static int step_looks[2];
static int step_fails_at[2];
static int step_known;
static int step_busy_now;
static int step_ready_status;
static int step_detects;
static int step_detect_status;
static int step_swap_after_scan; // the slot another card is put in after the detect read it, or -1
static int step_read_meets;      // the slot where a read of the detect's meets the -1, or -1
// The stick's exact names: how often they were looked up, with which last, after how many detects, and the answer.
static int step_exacts;
static int step_exact_last;
static int step_exact_after;
static int step_exact_status;

static void steps_reset(void)
{
    paths_cards_forget(&step_cards);
    memset(step_news, 0, sizeof(step_news));
    memset(step_looks, 0, sizeof(step_looks));
    memset(step_fails_at, 0, sizeof(step_fails_at));
    step_known = 0;
    step_busy_now = 0;
    step_ready_status = 0;
    step_detects = 0;
    step_detect_status = 0;
    step_swap_after_scan = -1;
    step_read_meets = -1;
    step_exacts = 0;
    step_exact_last = -1;
    step_exact_after = -1;
    step_exact_status = 0;
}

static int step_look(int slot, int baseline)
{
    int result = step_news[slot] ? -1 : 0;
    step_news[slot] = 0;
    int kind = ++step_looks[slot] == step_fails_at[slot] ? -EIO : PATHS_CARD_PS2;
    if (baseline || step_cards.seen[slot])
        paths_card_seen(&step_cards, slot, result, kind);
    return kind;
}

static int step_ready(const struct guard_path *path, int change)
{
    if (step_ready_status < 0 || path->device == GUARD_HDD || path->device == GUARD_MASS)
        return step_ready_status;
    int kind = step_look(path->device == GUARD_MC1, 0);
    return kind < 0 ? kind : change ? paths_card_stale(&step_cards, path->device) : 0;
}

static int step_busy(void)
{
    return step_busy_now;
}

static int step_detect(void)
{
    step_detects++;
    if (step_read_meets >= 0)
        paths_card_changed(&step_cards, step_read_meets);
    if (step_swap_after_scan >= 0)
        step_news[step_swap_after_scan] = 1;
    return step_detect_status;
}

static int step_exact(const char *text, const struct guard_path *path, int last)
{
    (void)text;
    (void)path;
    step_exacts++;
    step_exact_last = last;
    step_exact_after = step_detects;
    return step_exact_status;
}

static int step_setup(void);
static const struct paths_steps steps = {step_ready, step_busy, step_setup, step_look, step_detect, step_exact};

static int step_setup(void)
{
    int status = step_known ? 0 : paths_find_setup(&steps, &step_cards);
    step_known = status == 0;
    return status;
}

static int find_device(const char *text, int change)
{
    struct guard_path path = must_parse(text);
    return paths_find_device(&steps, &step_cards, &path, change);
}

// A connection's first command finds the setup after its own look at the card: another card put in meanwhile is seen by
// the same command.
static void test_setup_order(void)
{
    steps_reset();
    expect_status("a change, nothing swapped", find_device("mc0:/SAVE/x", 1), 0);
    check("the setup is found once, each slot looked at before and after it", step_detects == 1 && step_looks[1] == 2);
    expect_status("the next change", find_device("mc0:/SAVE/y", 1), 0);
    check("the setup is kept", step_detects == 1 && step_looks[1] == 2);

    // Another card put in after its slot was read, while the setup was being found.
    steps_reset();
    step_swap_after_scan = 0;
    expect_status("a change whose setup is the other card's", find_device("mc0:/BOOT/BOOT.ELF", 1), -ESTALE);
    check("the -1 isn't left to the command's own open", step_news[0] == 0);
    expect_status("the next change of the other card", find_device("mc0:/BOOT/BOOT.ELF", 1), -ESTALE);
    expect_status("the other slot", find_device("mc1:/SAVE/x", 1), 0);
    expect_status("the stick", find_device("mass0:/x", 1), 0);
    steps_reset();
    step_swap_after_scan = 0;
    expect_status("a read first, as the listing of a fresh connection", find_device("mc0:/", 0), 0);
    check("its -1 is taken before the listing's open", step_news[0] == 0);
    expect_status("then a change", find_device("mc0:/BOOT/BOOT.ELF", 1), -ESTALE);
    steps_reset();
    step_swap_after_scan = 1;
    expect_status("the other slot swapped, with a command on the hard disk first", find_device("hdd0:+OPL/x", 1), 0);
    expect_status("a change to the swapped slot", find_device("mc1:/SAVE/x", 1), -ESTALE);
    expect_status("a change to the slot that wasn't", find_device("mc0:/SAVE/x", 1), 0);

    // The sign a read of the detect's sets.
    steps_reset();
    step_read_meets = 1;
    expect_status("a read of the detect's met another card", find_device("mc1:/SAVE/x", 1), -ESTALE);
    steps_reset();
    step_read_meets = 1;
    expect_status("read through it", find_device("mc1:/SAVE/x", 0), 0);
    // Found again after a CARD_FORMAT.
    steps_reset();
    expect_status("a connection's first setup", find_device("mc0:/SAVE/x", 1), 0);
    step_known = 0;
    step_swap_after_scan = 0;
    expect_status("the setup found again, with a swap meanwhile", find_device("mc0:/SAVE/x", 1), -ESTALE);

    // A look that fails as the setup is found: nothing tells whether the slot's card is the one the setup was read from.
    steps_reset();
    step_fails_at[1] = 1;
    expect_status("a failed baseline, another slot's change", find_device("mc0:/SAVE/x", 1), 0);
    expect_status("a failed baseline", find_device("mc1:/SAVE/x", 1), -ESTALE);
    expect_status("a failed baseline, read", find_device("mc1:/SAVE/x", 0), 0);
    steps_reset();
    step_fails_at[1] = 2;
    expect_status("a failed look after the detect, another slot's change", find_device("mc0:/SAVE/x", 1), 0);
    expect_status("a failed look after the detect", find_device("mc1:/SAVE/x", 1), -ESTALE);

    // What ends before the setup: no device, an install; and a detect that fails.
    steps_reset();
    step_ready_status = -ENODEV;
    expect_status("no device", find_device("mass0:/x", 1), -ENODEV);
    step_ready_status = 0;
    step_busy_now = 1;
    expect_status("an install is open", find_device("mc0:/SAVE/x", 1), -EBUSY);
    check("nothing detected", step_detects == 0 && step_looks[1] == 0);
    step_busy_now = 0;
    step_detect_status = -ENOSPC;
    expect_status("a detect that fails", find_device("mc0:/SAVE/x", 1), -ENOSPC);
    check("isn't kept", !step_known);
}

// A command's path before it acts (paths_prepare, as prepare runs it on the console): the stick's escaped names are looked
// up by their exact bytes once the device and the setup are found, the last one too only when the command doesn't look it
// up itself (exact is NULL), and then the path takes its spelling.
static void test_prepare(void)
{
    struct guard_path path;
    int exact = -1;
    reset();
    steps_reset();
    expect_status("a listing", paths_prepare(&steps, &step_cards, &setup, "mass0:/APPS/WLAUNC%7E1", PATHS_EXISTING, 0,
                                             &path, NULL),
                  0);
    check("a listing's last name is looked up, after the setup",
          step_exacts == 1 && step_exact_last == 1 && step_exact_after == 1);
    expect_status("a read", paths_prepare(&steps, &step_cards, &setup, "mass0:/APPS/WLAUNC%7E1/BOOT.ELF", PATHS_EXISTING, 0,
                                          &path, &exact),
                  0);
    check("a read's last name is left to the command", step_exacts == 2 && step_exact_last == 0 && exact == 0);
    step_exact_status = -ENOENT;
    expect_status("a name the stick doesn't list", paths_prepare(&steps, &step_cards, &setup, "mass0:/APPS/WLAUNC%7E1/x",
                                                                 PATHS_EXISTING, 1, &path, &exact),
                  -ENOENT);
    step_exact_status = 0;

    // Nothing is looked up for a path outside the rules, or before its device is found.
    expect_status("a path outside the rules", paths_prepare(&steps, &step_cards, &setup, "mass0:/A%4", PATHS_EXISTING, 0,
                                                            &path, NULL),
                  -EINVAL);
    step_ready_status = -ENODEV;
    expect_status("no stick", paths_prepare(&steps, &step_cards, &setup, "mass0:/x", PATHS_EXISTING, 0, &path, NULL), -ENODEV);
    check("nothing looked up for them", step_exacts == 3);
    step_ready_status = 0;

    // The spelling comes last: a launcher's settings file named in another case is used in its own.
    add(setup.configs, &setup.config_count, "mass0:/FREEMCB.CNF");
    expect_status("a change in another case", paths_prepare(&steps, &step_cards, &setup, "mass0:/freemcb.cnf", PATHS_EXISTING, 1,
                                                            &path, &exact),
                  0);
    check("in the file's own spelling", strcmp(path.inner, "FREEMCB.CNF") == 0 && step_exacts == 4);
}

#define FMCB_STARTS "FreeMcBoot starts the PS2 from this card."

// A card in slot 2 with a save on it, and nothing found by the setup.
static void make_save_card(void)
{
    reset();
    fake_reset();
    fake_add("mc1:/", 1);
    fake_add("mc1:/BASLUS-21005KH2", 1);
    fake_add_file("mc1:/BASLUS-21005KH2/icon.sys", 964, 1);
    fake_add_file("mc1:/BASLUS-21005KH2/BASLUS-21005KH2", 20000, 2);
}

static char format_reason[GUARD_REASON_MAX];
// Whether the card is held as unformatted, as the rule leaves it.
static int format_unformatted;

static int format_card(int slot, int unformatted)
{
    memset(format_reason, 'x', sizeof(format_reason));
    format_reason[sizeof(format_reason) - 1] = '\0';
    format_unformatted = unformatted;
    return paths_card_format_rule(&fake_card, &setup, slot, &format_unformatted, format_reason);
}

static void expect_format(const char *name, int slot, int unformatted, int expected)
{
    expect_status(name, format_card(slot, unformatted), expected);
    if (expected == -EACCES)
    {
        check(name, format_reason[0] != '\0' && format_reason[0] != 'x');
    }
}

// The save card in slot 2 with folder (when not NULL) and file (when not NULL) added: the format is refused.
static void expect_refused(const char *folder, const char *file)
{
    make_save_card();
    if (folder != NULL)
    {
        fake_add(folder, 1);
    }

    if (file != NULL)
    {
        fake_add_file(file, 1000, 3);
    }

    expect_format(file != NULL ? file : folder, 1, 0, -EACCES);
}

static void test_card_format_rule(void)
{
    // Each region's system-update folder, the DVD player's update, and ProtoPwn's file in the Japanese one.
    expect_refused("mc1:/BAEXEC-SYSTEM", NULL);
    expect_refused("mc1:/BIEXEC-SYSTEM", NULL);
    expect_refused("mc1:/BEEXEC-SYSTEM", NULL);
    expect_refused("mc1:/BCEXEC-SYSTEM", NULL);
    expect_refused("mc1:/BAEXEC-DVDPLAYER", NULL);
    expect_refused("mc1:/BIEXEC-SYSTEM", "mc1:/BIEXEC-SYSTEM/OSBROWS");
    // The launchers' settings files.
    expect_refused("mc1:/SYS-CONF", "mc1:/SYS-CONF/FREEMCB.CNF");
    check("FreeMcBoot's settings give its name", strcmp(format_reason, FMCB_STARTS) == 0);
    expect_refused(NULL, "mc1:/PS2BBL.INI");
    expect_refused("mc1:/SYS-CONF", "mc1:/SYS-CONF/PS2BBL.INI");
    expect_refused("mc1:/SYS-CONF", "mc1:/SYS-CONF/OSDMENU.CNF");
    expect_refused("mc1:/SYS-CONF", "mc1:/SYS-CONF/FREEHDB.CNF");
    expect_refused("mc1:/BOOT", "mc1:/BOOT/CONFIG.INI");
    expect_refused("mc1:/BOOT", "mc1:/BOOT/FUNTUNA.CNF");
    // SYS-CONF's drivers, records (a multi-install), OSDMenu's OSDSYS and programs.
    expect_refused("mc1:/SYS-CONF", "mc1:/SYS-CONF/USBD.IRX");
    expect_refused("mc1:/SYS-CONF", "mc1:/SYS-CONF/FMCBUINST.dat");
    expect_refused("mc1:/SYS-CONF", "mc1:/SYS-CONF/osdsys.bin");
    expect_refused("mc1:/SYS-CONF", "mc1:/SYS-CONF/FMCB_CFG.ELF");
    // PS2BBL's folder and the icon exploits' folders.
    expect_refused("mc1:/PS2BBL", NULL);
    expect_refused("mc1:/OPENTUNA", NULL);
    expect_refused("mc1:/FORTUNA", NULL);
    expect_refused("mc1:/BXEXEC-OPENTUNA", NULL);
    expect_refused("mc1:/BXEXEC-FUNTUNA", NULL);
    // In any case: the card tells cases apart, and the rule doesn't.
    expect_refused("mc1:/sys-conf", "mc1:/sys-conf/freemcb.cnf");
    expect_refused("mc1:/baexec-system", NULL);
    // With dots or spaces after a name, as the guard judges a card's names also without them.
    expect_refused("mc1:/BAEXEC-SYSTEM.", NULL);
    expect_refused("mc1:/BIEXEC-SYSTEM ", "mc1:/BIEXEC-SYSTEM /OSBROWS.");
    expect_refused("mc1:/OPENTUNA. ", NULL);
    expect_refused("mc1:/SYS-CONF ", "mc1:/SYS-CONF /FREEMCB.CNF");
    check("FreeMcBoot's settings in a folder with a space after its name give its name", strcmp(format_reason, FMCB_STARTS) == 0);
    expect_refused("mc1:/SYS-CONF", "mc1:/SYS-CONF/FREEMCB.CNF..");
    expect_refused("mc1:/sys-conf.", "mc1:/sys-conf./usbd.irx ");
    expect_refused("mc1:/BOOT.", "mc1:/BOOT./FUNTUNA.CNF");
    expect_refused(NULL, "mc1:/PS2BBL.INI.");
    make_save_card();
    fake_add("mc1:/BASLUS-20062GTA30000.", 1);
    fake_add_file("mc1:/BASLUS-20062GTA30000./1 'THE EXCHANGE'...", 1000, 3);
    fake_add("mc1:/SYS-CONFX.", 1);
    fake_add_file("mc1:/SYS-CONFX./FREEMCB.CNF", 1000, 4);
    expect_format("saves with dots after their names", 1, 0, 0);

    // A FreeMcBoot card lists its system-update folders before SYS-CONF: its name still comes first.
    make_save_card();
    fake_add("mc1:/BAEXEC-SYSTEM", 1);
    fake_add("mc1:/SYS-CONF", 1);
    fake_add_file("mc1:/SYS-CONF/USBD.IRX", 1000, 3);
    fake_add_file("mc1:/SYS-CONF/FREEMCB.CNF", 1000, 4);
    expect_format("a FreeMcBoot card", 1, 0, -EACCES);
    check("a FreeMcBoot card names FreeMcBoot", strcmp(format_reason, FMCB_STARTS) == 0);
    check("a reason fits its field", strlen(format_reason) < GUARD_REASON_MAX);
    check("the rule changes nothing", fake_changes == 0);

    // What the setup found on that card, and a launcher's driver or settings there, stop it too.
    make_save_card();
    setup.card_multi_install[1] = 1;
    expect_format("a multi-install the setup found", 1, 0, -EACCES);
    make_save_card();
    setup.card_icon_exploit[1] = 1;
    expect_format("an icon exploit the setup found", 1, 0, -EACCES);
    make_save_card();
    setup.card_system_update[1] = 1;
    expect_format("a system-update folder the setup found", 1, 0, -EACCES);
    make_save_card();
    add(setup.never, &setup.never_count, "mc1:/DRIVERS/USBD.IRX");
    expect_format("a driver a launcher loads, not on the card", 1, 0, 0);
    fake_add("mc1:/DRIVERS", 1);
    fake_add_file("mc1:/DRIVERS/USBD.IRX", 1000, 3);
    expect_format("a driver a launcher loads from the card", 1, 0, -EACCES);
    make_save_card();
    add(setup.configs, &setup.config_count, "mc1:/CONFIGS/LAUNCH.CNF");
    fake_add("mc1:/CONFIGS", 1);
    fake_add_file("mc1:/CONFIGS/LAUNCH.CNF", 1000, 3);
    expect_format("a settings file the setup found on the card", 1, 0, -EACCES);

    // A top folder, or a folder in it, that can't be listed: Loadout Bay can't be sure, unless MCMAN says the card isn't
    // formatted (its not-formatted answer) and the slot holds it as unformatted, as such a card holds nothing the PS2
    // could start. Any other failure is refused, the card held as unformatted or not.
    make_save_card();
    fake_entry_error = -EIO;
    expect_format("a top folder that can't be listed", 1, 0, -EACCES);
    expect_format("an unformatted card whose listing fails otherwise", 1, 1, -EACCES);
    fake_entry_error = -ENOENT;
    expect_format("an unformatted card with nothing at its root", 1, 1, -EACCES);
    fake_entry_error = -ENODEV;
    expect_format("an unformatted card taken out", 1, 1, -EACCES);
    fake_entry_error = PATHS_NOT_FORMATTED;
    expect_format("an unformatted card", 1, 1, 0);
    check("an unformatted card stays held so", format_unformatted == 1);
    expect_format("MCMAN's not-formatted answer on a card held formatted", 1, 0, -EACCES);
    // Another card put in as the top folder was listed (MCMAN's -1, which a card operation gives as -ESTALE).
    fake_entry_error = -ESTALE;
    expect_format("a card swapped as its top folder was listed", 1, 0, -ESTALE);
    expect_format("a card held as unformatted swapped as it was listed", 1, 1, -ESTALE);
    make_save_card();
    fake_add("mc1:/SYS-CONF", 1);
    fake_failing_folder = "mc1:/SYS-CONF";
    expect_format("a SYS-CONF that can't be listed", 1, 0, -EACCES);
    expect_format("a SYS-CONF that can't be listed, the card held as unformatted", 1, 1, -ESTALE);
    fake_failing_status = -ESTALE;
    expect_format("a card swapped as its SYS-CONF was listed", 1, 0, -ESTALE);

    // A card held as unformatted whose top folder lists, with entries or empty, isn't the card MCMAN found unformatted:
    // another card was put in and its -1 went to another operation. -ESTALE, and the slot holds it as unformatted no more.
    make_save_card();
    expect_format("a card of saves held as unformatted", 1, 1, -ESTALE);
    check("a card of saves held as unformatted no more", format_unformatted == 0);
    reset();
    fake_reset();
    fake_add("mc1:/", 1);
    expect_format("an empty formatted card held as unformatted", 1, 1, -ESTALE);
    check("an empty formatted card held as unformatted no more", format_unformatted == 0);
    // The setup's findings on the card come first: what the setup found there, and a settings file the setup read from it,
    // which an unformatted card can't hold.
    make_save_card();
    fake_entry_error = PATHS_NOT_FORMATTED;
    setup.card_multi_install[1] = 1;
    expect_format("an unformatted card where the setup found a multi-install", 1, 1, -EACCES);
    make_save_card();
    fake_entry_error = PATHS_NOT_FORMATTED;
    setup.card_system_update[1] = 1;
    expect_format("an unformatted card where the setup found a system-update folder", 1, 1, -EACCES);
    make_save_card();
    fake_entry_error = PATHS_NOT_FORMATTED;
    add(setup.configs, &setup.config_count, "mc1:/SYS-CONF/FREEMCB.CNF");
    expect_format("an unformatted card where the setup read FreeMcBoot's settings", 1, 1, -ESTALE);
    // A driver a launcher on another device names on either card isn't a finding on this one.
    make_save_card();
    fake_entry_error = PATHS_NOT_FORMATTED;
    add(setup.never, &setup.never_count, "mc1:/PS2BBL/USBD.IRX");
    expect_format("an unformatted card a launcher's driver line names", 1, 1, 0);

    // Allowed: saves with the PS2's play history (B?DATA-SYSTEM), an empty card, a SYS-CONF that holds only an icon, and
    // the folders other tabs own: OPL's settings and a program a launcher starts.
    make_save_card();
    fake_add("mc1:/BADATA-SYSTEM", 1);
    fake_add_file("mc1:/BADATA-SYSTEM/history", 1000, 5);
    fake_add_file("mc1:/BADATA-SYSTEM/icon.sys", 964, 6);
    expect_format("saves and B?DATA-SYSTEM only", 1, 0, 0);
    reset();
    fake_reset();
    fake_add("mc1:/", 1);
    expect_format("an empty card", 1, 0, 0);
    make_save_card();
    fake_add("mc1:/SYS-CONF", 1);
    fake_add_file("mc1:/SYS-CONF/icon.sys", 964, 6);
    expect_format("a SYS-CONF with only an icon", 1, 0, 0);
    make_save_card();
    fake_add("mc1:/OPL", 1);
    fake_add_file("mc1:/OPL/conf_opl.cfg", 500, 7);
    fake_add("mc1:/APPS", 1);
    fake_add_file("mc1:/APPS/WLE.ELF", 5000, 8);
    add(setup.confirm, &setup.confirm_count, "mc1:/APPS/WLE.ELF");
    expect_format("OPL's settings and a program a launcher starts", 1, 0, 0);
    check("an allowed format's reason is empty", format_reason[0] == '\0');

    // The other slot's card doesn't count, and only slots 0 and 1 are.
    make_save_card();
    fake_add("mc0:/", 1);
    fake_add("mc0:/BAEXEC-SYSTEM", 1);
    add(setup.never, &setup.never_count, "mc0:/SYS-CONF/USBD.IRX");
    fake_add("mc0:/SYS-CONF", 1);
    fake_add_file("mc0:/SYS-CONF/USBD.IRX", 1000, 3);
    setup.card_system_update[0] = 1;
    expect_format("memory card 1's FreeMcBoot, slot 2 formatted", 1, 0, 0);
    expect_format("memory card 1's FreeMcBoot", 0, 0, -EACCES);
    expect_format("a third slot", 2, 0, -EINVAL);
}

// --- The new card file flag ---

#define SAVE_FOLDER "mc0:/BASLUS-21005KH2S00"
// 31 bytes, the most a name on a memory card has.
#define NAME_31 "BASLUS-21005KH2S00-0123456789AB"

static void expect_new_file(const char *text, u32 flags, int expected)
{
    char reason[GUARD_REASON_MAX];
    struct guard_path path = must_parse(text);
    int got = paths_new_card_file(&setup, &path, flags, reason);
    if (got != expected || (got == -ECANCELED && reason[0] == '\0'))
    {
        printf("FAIL new card file %s: %d (\"%s\"), expected %d\n", text, got, reason, expected);
        failures++;
    }
}

static void test_new_card_file(void)
{
    static const u8 data[100];
    static struct paths_new_file file;
    const u32 yes = PATHS_FLAG_CONFIRMED;
    u32 flags = 0;
    const char *text = NULL;
    check("31 bytes", strlen(NAME_31) == PATHS_CARD_NAME_MAX);

    // Bit 1 is PATH_WRITE's and PATH_COMMIT's own flag: PATH_MKDIR, PATH_LIST and every other command refuse it.
    make_request(PATHS_FLAG_CONFIRMED | PATHS_FLAG_NEW_CARD_FILE, SAVE_FOLDER "/icon.sys");
    expect_status("bit 1 on PATH_WRITE", paths_request(payload, PATHS_FIELDS_BYTES + 5, 5, 0, PATHS_WRITE_FLAGS, &flags, &text),
                  0);
    check("bit 1's value", flags == 0x3);
    expect_status("bit 1 on PATH_COMMIT",
                  paths_request(payload, PATHS_FIELDS_BYTES + 4, 4, 1, PATHS_WRITE_FLAGS, &flags, &text), 0);
    expect_status("bit 1 on PATH_MKDIR", paths_request(payload, PATHS_FIELDS_BYTES, 0, 1, PATHS_CHANGE_FLAGS, &flags, &text),
                  -EINVAL);
    expect_status("bit 1 on PATH_LIST", paths_request(payload, PATHS_FIELDS_BYTES + 4, 4, 1, PATHS_LIST_FLAGS, &flags, &text),
                  -EINVAL);
    make_request(PATHS_FLAG_ALL_NAMES, SAVE_FOLDER "/icon.sys");
    expect_status("all names on PATH_WRITE",
                  paths_request(payload, PATHS_FIELDS_BYTES + 5, 5, 0, PATHS_WRITE_FLAGS, &flags, &text), -EINVAL);

    // A new file in a save folder, a place Free by what it is: allowed with the yes every card change needs.
    reset();
    add(setup.configs, &setup.config_count, "mc0:/SYS-CONF/FREEMCB.CNF");
    add(setup.confirm, &setup.confirm_count, "mc0:/BOOT/BOOT.ELF"); // FreeMcBoot's menu starts it
    expect_new_file(SAVE_FOLDER "/icon.sys", yes, 0);
    expect_new_file(SAVE_FOLDER "/icon.sys", yes | PATHS_FLAG_NEW_CARD_FILE, 0);
    expect_new_file(SAVE_FOLDER "/icon.sys", 0, -ECANCELED);
    char reason[GUARD_REASON_MAX];
    struct guard_path icon = must_parse(SAVE_FOLDER "/icon.sys");
    paths_new_card_file(&setup, &icon, 0, reason);
    check("the card's question", strcmp(reason, CARD_REASON) == 0);
    expect_new_file("mc1:/BESLES-50000SAVE/" NAME_31, yes, 0);
    expect_new_file("mc1:/BESLES-50000SAVE/" NAME_31 "5", yes, -ENAMETOOLONG);
    // Not a launcher's file, a settings file or a Never place, which keep their own rules; not the card's root.
    expect_new_file("mc0:/BOOT/BOOT.ELF", yes, -EINVAL);
    expect_new_file("mc0:/SYS-CONF/FREEMCB.CNF", yes, -EINVAL);
    expect_new_file("mc0:/OPL/conf_opl.cfg", yes, -EINVAL);
    expect_new_file("mc0:/BAEXEC-SYSTEM/x", yes, -EINVAL);
    expect_new_file("mc0:/SYS-CONF/USBD.IRX", yes, -EINVAL);
    // Only on a memory card.
    expect_new_file("hdd0:+OPL/x", yes, -EINVAL);
    expect_new_file("mass0:/x", yes, -EINVAL);
    // On a card that holds a FreeMcBoot multi-install a save's new file goes so too; FreeMcBoot's folders, a file at the
    // card's root and OPL's settings keep their own rules.
    setup.card_multi_install[1] = 1;
    expect_new_file("mc1:/BESLES-50000SAVE/x", yes, 0);
    expect_new_file("mc1:/BESLES-50000SAVE/x", 0, -ECANCELED);
    expect_new_file("mc1:/x", yes, -EINVAL);
    expect_new_file("mc1:/APPS/x", yes, -EINVAL);
    expect_new_file("mc1:/SYS-CONF/x", yes, -EINVAL);
    expect_new_file("mc1:/OPL/conf_opl.cfg", yes, -EINVAL);
    expect_new_file("mc0:/x", yes, 0);
    setup.card_multi_install[1] = 0;
    expect_new_file("mc1:/x", yes, 0);
    struct guard_path root = must_parse("mc1:/");
    expect_status("a card's root", paths_new_card_file(&setup, &root, yes, reason), -EINVAL);
    // A name Loadout Bay makes without the flag takes no escape.
    expect_status("an escaped name", paths_parse(SAVE_FOLDER "/A%23B", PATHS_MADE, &root, NULL), -EINVAL);

    // The chunks go straight to the name, and the commit leaves it there: no .part, no .bak, no copy.
    fake_reset();
    fake_add(SAVE_FOLDER, 1);
    memset(&file, 0, sizeof(file));
    expect_status("the first chunk", paths_write_new(&fake_card, &file, &icon, 0, data, 100), 0);
    check("straight to the name", fake_size(SAVE_FOLDER "/icon.sys") == 100 && !fake_has(SAVE_FOLDER "/icon.sys.part")
                                      && file.open);
    expect_status("the second chunk", paths_write_new(&fake_card, &file, &icon, 100, data, 50), 0);
    check("the second chunk adds to it", fake_size(SAVE_FOLDER "/icon.sys") == 150);
    fake_copies = 0;
    expect_status("the commit", paths_commit_new(&fake_card, &file, &icon, 150), 0);
    check("committed: the file stays, no longer the connection's", fake_size(SAVE_FOLDER "/icon.sys") == 150 && !file.open
                                                                       && fake_copies == 0 && fake_count == 2);
    expect_status("the end after the commit", paths_drop_new(&fake_card, &file), 0);
    check("the end leaves a committed file", fake_size(SAVE_FOLDER "/icon.sys") == 150);

    // A file that is there is refused, and stays as it was; so is a later chunk of a file this connection isn't writing.
    expect_status("an existing file", paths_write_new(&fake_card, &file, &icon, 0, data, 10), -EEXIST);
    check("the existing file stays", fake_size(SAVE_FOLDER "/icon.sys") == 150 && !file.open);
    expect_status("a later chunk of a file not written here", paths_write_new(&fake_card, &file, &icon, 150, data, 10),
                  -EINVAL);
    check("which stays too", fake_size(SAVE_FOLDER "/icon.sys") == 150);
    fake_add(SAVE_FOLDER "/SUB", 1);
    struct guard_path sub = must_parse(SAVE_FOLDER "/SUB");
    expect_status("a folder of the name", paths_write_new(&fake_card, &file, &sub, 0, data, 10), -EEXIST);
    expect_status("its commit", paths_commit_new(&fake_card, &file, &icon, 150), -ENOENT);
    check("a commit of a file not written here changes nothing", fake_size(SAVE_FOLDER "/icon.sys") == 150);

    // A failed chunk, its close included, removes the file, and so does a short write (a full card).
    struct guard_path save = must_parse(SAVE_FOLDER "/" NAME_31);
    expect_status("a 31-byte name's first chunk", paths_write_new(&fake_card, &file, &save, 0, data, 100), 0);
    check("a 31-byte name", fake_size(SAVE_FOLDER "/" NAME_31) == 100);
    fake_close_status = -EIO;
    expect_status("a chunk whose close fails", paths_write_new(&fake_card, &file, &save, 100, data, 100), -EIO);
    check("a failed chunk removes the file", !fake_has(SAVE_FOLDER "/" NAME_31) && !file.open);
    fake_close_status = 0;
    fake_write_short = 1;
    expect_status("a short write", paths_write_new(&fake_card, &file, &save, 0, data, 100), -ENOSPC);
    check("a short write removes the file", !fake_has(SAVE_FOLDER "/" NAME_31) && !file.open);
    fake_write_short = 0;
    expect_status("a first chunk again", paths_write_new(&fake_card, &file, &save, 0, data, 100), 0);
    expect_status("a chunk at another offset", paths_write_new(&fake_card, &file, &save, 50, data, 100), -EINVAL);
    check("a chunk at another offset removes the file", !fake_has(SAVE_FOLDER "/" NAME_31) && !file.open);

    // Another card put in meanwhile: the file of that name is the other card's, and stays.
    expect_status("a first chunk once more", paths_write_new(&fake_card, &file, &save, 0, data, 100), 0);
    fake_close_status = -ESTALE;
    expect_status("a chunk on a card swapped meanwhile", paths_write_new(&fake_card, &file, &save, 100, data, 100), -ESTALE);
    check("a swapped card keeps the file of that name", fake_has(SAVE_FOLDER "/" NAME_31) && !file.open);
    fake_close_status = 0;
    fake_drop(fake_find(SAVE_FOLDER "/" NAME_31));

    // The connection's end, or a Cancel's delete, without the commit removes the file (paths_close).
    expect_status("a write cut short", paths_write_new(&fake_card, &file, &save, 0, data, 100), 0);
    expect_status("the connection's end", paths_drop_new(&fake_card, &file), 0);
    check("the end removes the file", !fake_has(SAVE_FOLDER "/" NAME_31) && !file.open);
    // A file put there since by other means (another size) isn't this transfer's, and stays.
    expect_status("a write cut short again", paths_write_new(&fake_card, &file, &save, 0, data, 100), 0);
    fake[fake_find(SAVE_FOLDER "/" NAME_31)].size = 7;
    expect_status("the end once more", paths_drop_new(&fake_card, &file), 0);
    check("another file of the name stays", fake_size(SAVE_FOLDER "/" NAME_31) == 7 && !file.open);
    fake_drop(fake_find(SAVE_FOLDER "/" NAME_31));

    // A new transfer while one is open: the one before was cut short, and goes.
    struct guard_path other = must_parse(SAVE_FOLDER "/OTHER.BIN");
    expect_status("one transfer", paths_write_new(&fake_card, &file, &save, 0, data, 100), 0);
    expect_status("another", paths_write_new(&fake_card, &file, &other, 0, data, 100), 0);
    check("the one before goes", !fake_has(SAVE_FOLDER "/" NAME_31) && fake_size(SAVE_FOLDER "/OTHER.BIN") == 100
                                     && file.open && strcmp(file.path.inner, other.inner) == 0);

    // On the other card, after another card was put in where the one before was written: a file of its name and size there
    // is that card's save, and the slot isn't touched, as the driver would tell its "another card" to that and not to the
    // slot's next look.
    struct guard_path other_card = must_parse("mc1:/BASLUS-21005KH2S00/DATA");
    fake_add("mc1:/BASLUS-21005KH2S00", 1);
    fake_unready = "mc0:";
    fake_unready_status = -ESTALE;
    expect_status("a transfer on the other card", paths_write_new(&fake_card, &file, &other_card, 0, data, 100), 0);
    check("a swapped slot isn't asked", fake_unready_asked == 0);
    check("the other card's save stays", fake_size(SAVE_FOLDER "/OTHER.BIN") == 100);
    check("the new transfer is the one kept", file.open && file.path.device == GUARD_MC1);
    expect_status("its commit", paths_commit_new(&fake_card, &file, &other_card, 100), 0);
    // The same for a file of 0 bytes, which its commit makes, and for the connection's end.
    file.open = 1;
    file.path = other;
    file.written = 100;
    fake_unready_asked = 0;
    struct guard_path empty_there = must_parse("mc1:/BASLUS-21005KH2S00/EMPTY");
    expect_status("an empty file on the other card", paths_commit_new(&fake_card, &file, &empty_there, 0), 0);
    check("a swapped slot isn't asked for it either", fake_unready_asked == 0 && !file.open);
    file.open = 1;
    expect_status("the end on a swapped card", paths_drop_new(&fake_card, &file), -ESTALE);
    check("which touches nothing there", fake_unready_asked == 0 && !file.open);
    fake_unready = NULL;
    check("and the save stays", fake_size(SAVE_FOLDER "/OTHER.BIN") == 100);

    // On the same card, found swapped by the look before the drop: the new transfer doesn't start there either.
    file.open = 1;
    file.path = other;
    file.written = 100;
    fake_unready = "mc0:";
    fake_changes = 0;
    expect_status("a transfer on a card found swapped", paths_write_new(&fake_card, &file, &save, 0, data, 100), -ESTALE);
    file.open = 1;
    expect_status("an empty file on a card found swapped", paths_commit_new(&fake_card, &file, &save, 0), -ESTALE);
    check("changes nothing there", fake_changes == 0 && !file.open);
    fake_unready = NULL;

    // A look or a delete that fails otherwise: the file stays the connection's, so its end tries again.
    file.open = 1;
    file.path = other;
    file.written = 100;
    fake_unready = "mc0:";
    fake_unready_status = -EIO;
    expect_status("a Cancel whose look fails", paths_drop_new(&fake_card, &file), -EIO);
    check("is tried again at the end", file.open);
    fake_unready = NULL;
    fake_remove_status = -EIO;
    expect_status("a Cancel whose delete fails", paths_drop_new(&fake_card, &file), -EIO);
    check("is tried again too", file.open);
    fake_remove_status = -ESTALE;
    expect_status("a Cancel whose delete meets another card", paths_drop_new(&fake_card, &file), -ESTALE);
    check("isn't", !file.open);
    fake_remove_status = 0;
    file.open = 1;
    if (!fake_has(SAVE_FOLDER "/OTHER.BIN"))
        fake_add_file(SAVE_FOLDER "/OTHER.BIN", 100, 0); // so that the checks below stand alone

    // A commit of another size: -EPIPE, and the file goes.
    expect_status("a commit of another size", paths_commit_new(&fake_card, &file, &other, 99), -EPIPE);
    check("which removes the file", !fake_has(SAVE_FOLDER "/OTHER.BIN") && !file.open);

    // A file of 0 bytes is made by its commit alone, where nothing has its name.
    struct guard_path empty = must_parse(SAVE_FOLDER "/EMPTY");
    expect_status("an empty file", paths_commit_new(&fake_card, &file, &empty, 0), 0);
    check("an empty file made", fake_size(SAVE_FOLDER "/EMPTY") == 0 && !file.open);
    expect_status("an empty file there already", paths_commit_new(&fake_card, &file, &empty, 0), -EEXIST);
    fake_close_status = -EIO;
    struct guard_path empty2 = must_parse(SAVE_FOLDER "/EMPTY2");
    expect_status("an empty file whose close fails", paths_commit_new(&fake_card, &file, &empty2, 0), -EIO);
    check("leaves nothing", !fake_has(SAVE_FOLDER "/EMPTY2"));
    fake_close_status = 0;
    fake_reset();
}

// Names real saves use, with bytes outside the segment rules: on a memory card the new card file flag and PATH_MKDIR make
// them, escaped, within the card's rules; every other made name keeps guard_parse's.
static void expect_made(const char *text, int made, int expected)
{
    struct guard_path path;
    int got = paths_parse(text, made, &path, NULL);
    if (got == 0)
    {
        got = paths_names_fit(&path);
    }

    if (got != expected)
    {
        printf("FAIL made %s (%d): %d, expected %d\n", text, made, got, expected);
        failures++;
    }
}

static void test_odd_made_names(void)
{
    const u32 yes = PATHS_FLAG_CONFIRMED;
    char reason[GUARD_REASON_MAX];
    struct guard_path path;

    // A file with the new card file flag, and a folder by PATH_MKDIR, of the bytes the escapes give.
    reset();
    expect_made(SAVE_FOLDER "/Funk%27s%20Goin%27%20On.x", PATHS_MADE_ON_CARD, 0);
    paths_parse(SAVE_FOLDER "/Funk%27s%20Goin%27%20On.x", PATHS_MADE_ON_CARD, &path, NULL);
    check("the name's bytes", strcmp(path.inner, "BASLUS-21005KH2S00/Funk's Goin' On.x") == 0);
    expect_status("an odd new card file", paths_new_card_file(&setup, &path, yes, reason), 0);
    expect_made("mc0:/BASLUS-97198YAOTWTD%21", PATHS_MADE_ON_CARD, 0);
    paths_parse("mc0:/BASLUS-97198YAOTWTD%21", PATHS_MADE_ON_CARD, &path, NULL);
    check("an odd folder's bytes", strcmp(path.inner, "BASLUS-97198YAOTWTD!") == 0);
    expect_status("an odd folder, with the card's yes", paths_status(paths_classify(&setup, &path, GUARD_MKDIR, reason), yes),
                  0);
    expect_made("mc1:/BESLES-50000%5BA%5D/%40%23%21", PATHS_MADE_ON_CARD, 0);
    expect_made("mc1:/BESLES-50000/caf%C3%A9", PATHS_MADE_ON_CARD, 0);

    // Within the card's rules: none of ? * " < > | \, no byte below 0x20, not "." or "..", at most 31 bytes; a ':' is one
    // (test_colon_names).
    expect_made(SAVE_FOLDER "/a%3Ab", PATHS_MADE_ON_CARD, 0);
    expect_made(SAVE_FOLDER "/a%3Cb", PATHS_MADE_ON_CARD, -EINVAL);
    expect_made(SAVE_FOLDER "/a%3Fb", PATHS_MADE_ON_CARD, -EINVAL);
    expect_made(SAVE_FOLDER "/a%5Cb", PATHS_MADE_ON_CARD, -EINVAL);
    expect_made(SAVE_FOLDER "/a%1Fb", PATHS_MADE_ON_CARD, -EINVAL);
    expect_made(SAVE_FOLDER "/%2E%2E", PATHS_MADE_ON_CARD, -EINVAL);
    expect_made(SAVE_FOLDER "/.", PATHS_MADE_ON_CARD, -EINVAL);
    expect_made(SAVE_FOLDER "/%2E", PATHS_MADE_ON_CARD, -EINVAL);
    expect_made(SAVE_FOLDER "/a%2Fb", PATHS_MADE_ON_CARD, -EINVAL);
    expect_made(SAVE_FOLDER "/ABCDEFGHIJKLMNOPQRSTUVWXYZ012%21%21", PATHS_MADE_ON_CARD, 0);
    expect_made(SAVE_FOLDER "/ABCDEFGHIJKLMNOPQRSTUVWXYZ012%21%21%21", PATHS_MADE_ON_CARD, -ENAMETOOLONG);
    paths_parse(SAVE_FOLDER "/ABCDEFGHIJKLMNOPQRSTUVWXYZ012%21%21%21", PATHS_MADE_ON_CARD, &path, NULL);
    expect_status("a 32-byte odd new card file", paths_new_card_file(&setup, &path, yes, reason), -ENAMETOOLONG);

    // Without the flag, on the stick and on the hard disk, a name Loadout Bay makes keeps today's rules.
    expect_made(SAVE_FOLDER "/Funk%27s%20Goin%27%20On.x", PATHS_MADE, -EINVAL);
    expect_made("mass0:/APPS/Funk%27s", PATHS_MADE_ON_CARD, -EINVAL);
    expect_made("hdd0:+OPL/APPS/Funk%27s", PATHS_MADE_ON_CARD, -EINVAL);
    expect_made("hdd0:+OPL/APPS/Funk%27s", PATHS_MADE, -EINVAL);

    // The guard judges an odd made name as an existing one, in its forms: FunTuna's POWEROFF,ELF is a launcher's file.
    int both = 0;
    int wild = 0;
    check("FunTuna's file", guard_from_launcher("mc?:/BOOT/POWEROFF,ELF", &setup.confirm[0], &both, &wild) == 0);
    setup.confirm_count = 1;
    paths_parse("mc0:/BOOT/POWEROFF%2CELF", PATHS_MADE_ON_CARD, &path, NULL);
    expect_status("a launcher's odd file isn't a new card file", paths_new_card_file(&setup, &path, yes, reason), -EINVAL);
    paths_parse("mc0:/BOOT/POWEROFF%2CELX", PATHS_MADE_ON_CARD, &path, NULL);
    expect_status("another odd name beside it is", paths_new_card_file(&setup, &path, yes, reason), 0);
}

// Names that end in a dot or a space, as GTA III's saves have them (BASLUS-20062GTA30000): a memory card's driver keeps
// such names as they are, so there every command takes them; the stick's FAT drops them, and every other device refuses.
static void test_dotted_names(void)
{
    static const char *const gta[] = {"1 %27THE EXCHANGE%27...", "4 %27GRAND THEFT AERO%27...", "2 %27A B%27 ...",
                                      "SAVE. "};
    const u32 yes = PATHS_FLAG_CONFIRMED;
    char reason[GUARD_REASON_MAX];
    char text[PATHS_PATH_BYTES];
    struct guard_path path;

    // Read, deleted, renamed away, counted and given its info as an existing name; made with the new card file flag, and as
    // a folder; not made without the flag, nor as a rename's new name.
    reset();
    for (size_t i = 0; i < sizeof(gta) / sizeof(gta[0]); i++)
    {
        snprintf(text, sizeof(text), "mc0:/BASLUS-20062GTA30000/%s", gta[i]);
        expect_made(text, PATHS_EXISTING, 0);
        expect_made(text, PATHS_MADE_ON_CARD, 0);
        expect_made(text, PATHS_MADE, -EINVAL);
        path = must_decode(text);
        expect_status("a new card file", paths_new_card_file(&setup, &path, yes, reason), 0);
        expect_judged(text, GUARD_DELETE, GUARD_CONFIRM, CARD_REASON);
        expect_delete_decoded(text, GUARD_CONFIRM, 0);
        expect_status("its info", paths_setinfo_rule(&setup, &path, 0x0007, yes, reason), 0);
        snprintf(text, sizeof(text), "mass0:/%s", gta[i]);
        expect_made(text, PATHS_EXISTING, -EINVAL);
        expect_made(text, PATHS_MADE_ON_CARD, -EINVAL);
        snprintf(text, sizeof(text), "hdd0:+OPL/%s", gta[i]);
        expect_made(text, PATHS_EXISTING, -EINVAL);
        expect_made(text, PATHS_MADE_ON_CARD, -EINVAL);
    }

    path = must_decode("mc0:/BASLUS-20062GTA30000/1 %27THE EXCHANGE%27...");
    check("its bytes", strcmp(path.inner, "BASLUS-20062GTA30000/1 'THE EXCHANGE'...") == 0);
    // Without another odd byte too, and as a folder; never a name of nothing but dots and spaces, which would be "." or "..",
    // or no name, if the card's driver dropped what a name ends in.
    expect_made("mc1:/BESLES-50000X./DATA", PATHS_EXISTING, 0);
    expect_made("mc1:/BESLES-50000X.", PATHS_MADE_ON_CARD, 0);
    expect_made("mc1:/BESLES-50000X ", PATHS_MADE_ON_CARD, 0);
    expect_made("mc1:/BESLES-50000X.", PATHS_MADE, -EINVAL);
    expect_made("mc1:/BESLES-50000X%20", PATHS_MADE_ON_CARD, 0);
    expect_made("mc1:/BESLES-50000/.x.", PATHS_MADE_ON_CARD, 0);
    expect_made("mc1:/BESLES-50000/ x", PATHS_EXISTING, 0);
    expect_made("mc1:/BESLES-50000/...", PATHS_MADE_ON_CARD, -EINVAL);
    expect_made("mc1:/BESLES-50000/...", PATHS_EXISTING, -EINVAL);
    expect_made("mc1:/BESLES-50000/ ", PATHS_EXISTING, -EINVAL);
    expect_made("mc1:/BESLES-50000/%20%20", PATHS_MADE_ON_CARD, -EINVAL);
    expect_made("mc1:/BESLES-50000/. ", PATHS_EXISTING, -EINVAL);
    expect_made("mc1:/BESLES-50000/%2E%20", PATHS_MADE_ON_CARD, -EINVAL);
    expect_made("mc0:/SAVE/.. /BAEXEC-SYSTEM/osdmain.elf", PATHS_EXISTING, -EINVAL);
    expect_made("mc0:/SAVE/.. /BAEXEC-SYSTEM/osdmain.elf", PATHS_MADE_ON_CARD, -EINVAL);
    expect_made("mc0:/ /x", PATHS_EXISTING, -EINVAL);
    expect_made("mc1:/BESLES-50000/..", PATHS_EXISTING, -EINVAL);
    expect_made("mc1:/BESLES-50000/%2E%2e", PATHS_EXISTING, -EINVAL);
    expect_made("mc1:/../x", PATHS_EXISTING, -EINVAL);
    expect_made("mc1:/./x", PATHS_EXISTING, -EINVAL);
    expect_made("mc1:/BESLES-50000/1%3A.", PATHS_MADE_ON_CARD, 0); // a ':' is taken on a card, '<' stays refused
    expect_made("mc1:/BESLES-50288C%3C.", PATHS_EXISTING, -EINVAL);
    expect_made("mc1:/BESLES-50000/ABCDEFGHIJKLMNOPQRSTUVWXYZ0123.", PATHS_MADE_ON_CARD, 0);
    expect_made("mc1:/BESLES-50000/ABCDEFGHIJKLMNOPQRSTUVWXYZ01234.", PATHS_MADE_ON_CARD, -ENAMETOOLONG);
    expect_made("mass0:/RESCUE.ELF.", PATHS_EXISTING, -EINVAL);
    expect_made("mass0:/PS2BBL./CONFIG.INI", PATHS_EXISTING, -EINVAL);
    expect_made("hdd0:+OPL/APPS/x.", PATHS_EXISTING, -EINVAL);
    expect_made("hdd0:+OPL./APPS", PATHS_EXISTING, -EINVAL);

    // A protected name with dots or spaces after it is another name on a card, whose driver compares bytes, but it is judged
    // as the protected one too, and the stricter class wins.
    reset();
    add(setup.configs, &setup.config_count, "mc0:/SYS-CONF/FREEMCB.CNF");
    add(setup.confirm, &setup.confirm_count, "mc1:/APPS/OPNPS2LD.ELF");
    add(setup.never, &setup.never_count, "mc1:/DRV/X.IRX");
    expect_judged("mc0:/BAEXEC-SYSTEM./osdmain.elf", GUARD_WRITE, GUARD_NEVER, NULL);
    expect_judged("mc0:/BAEXEC-SYSTEM ", GUARD_MKDIR, GUARD_NEVER, NULL);
    expect_judged("mc0:/BADATA-SYSTEM./history", GUARD_DELETE, GUARD_NEVER, NULL);
    expect_judged("mc0:/SYS-CONF./USBD.IRX", GUARD_WRITE, GUARD_NEVER, NULL);
    expect_judged("mc0:/SYS-CONF/USBD.IRX. .", GUARD_WRITE, GUARD_NEVER, NULL);
    expect_judged("mc0:/OPENTUNA...", GUARD_MKDIR, GUARD_NEVER, NULL);
    expect_judged("mc1:/DRV /X.IRX.", GUARD_WRITE, GUARD_NEVER, "A launcher loads this driver when the PS2 starts.");
    expect_judged("mc1:/DRV.", GUARD_DELETE, GUARD_NEVER, NULL);
    expect_judged("mc0:/SYS-CONF/FREEMCB.CNF.", GUARD_WRITE, GUARD_CONFIRM, "A launcher reads its settings from this file.");
    expect_judged("mc1:/APPS/OPNPS2LD.ELF%20", GUARD_WRITE, GUARD_CONFIRM, "A launcher starts this file.");
    expect_judged("mc1:/OPL./conf_opl.cfg.", GUARD_WRITE, GUARD_CONFIRM, "OPL keeps its settings in this file.");
    expect_delete_decoded("mc0:/SYS-CONF/FREEMCB.CNF.", GUARD_CONFIRM, 1);
    path = must_decode("mc0:/SYS-CONF/FREEMCB.CNF.");
    expect_status("not a new card file", paths_new_card_file(&setup, &path, yes, reason), -EINVAL);
    expect_status("nor given a mode", paths_setinfo_rule(&setup, &path, 0x0007, yes, reason), -EACCES);
    path = must_decode("mc0:/BAEXEC-SYSTEM./osdmain.elf");
    expect_status("nor in a folder of a protected name", paths_new_card_file(&setup, &path, yes, reason), -EINVAL);
    setup.card_icon_exploit[0] = 1;
    expect_judged("mc0:/BOOT./BOOT.ELF", GUARD_WRITE, GUARD_NEVER, NULL);
    expect_judged("mc0:/BOOT./FUNTUNA.CNF", GUARD_DELETE, GUARD_NEVER, NULL);
    setup.card_icon_exploit[0] = 0;
    // Its own spelling is never taken for the protected one's: a change goes to its own bytes.
    expect_spelling("mc0:/SYS-CONF/FREEMCB.CNF.", 0, 1, 0, "", "SYS-CONF/FREEMCB.CNF.");
    expect_spelling("mc0:/SYS-CONF/freemcb.cnf%2E", 0, 1, 0, "", "SYS-CONF/freemcb.cnf.");
    setup.config_unparsed = 1;
    expect_judged("mc1:/APPS/OTHER.ELF.", GUARD_WRITE, GUARD_CONFIRM, NULL);
    expect_delete_decoded("mc1:/APPS/OTHER.ELF.", GUARD_CONFIRM, 1);
    setup.config_unparsed = 0;
    // A launcher's settings may name such a file on a card (guard_from_launcher): a change to it is the launcher's.
    int both = 0;
    int wild = 0;
    check("a launcher's card file with a dot after its name",
          guard_from_launcher("mc0:/APPS/ULE.", &setup.confirm[setup.confirm_count], &both, &wild) == 0);
    setup.confirm_count++;
    expect_judged("mc0:/APPS/ULE.", GUARD_WRITE, GUARD_CONFIRM, "A launcher starts this file.");
    expect_judged("mc0:/APPS/ULE%2E", GUARD_DELETE, GUARD_CONFIRM, "A launcher starts this file.");
    expect_judged("mc0:/APPS", GUARD_DELETE, GUARD_CONFIRM, "A launcher starts a file inside this folder.");
    path = must_decode("mc0:/APPS/ULE.");
    expect_status("a launcher's file isn't a new card file", paths_new_card_file(&setup, &path, yes, reason), -EINVAL);
    expect_status("nor given a mode", paths_setinfo_rule(&setup, &path, 0x0007, yes, reason), -EACCES);
    // Inside a folder a change takes along, as the card's listing shows it.
    expect_walk_class("mc0:/SYS-CONF./USBD.IRX", GUARD_DELETE, GUARD_NEVER);
    expect_walk_class("mc0:/BASLUS-20062GTA30000/1 'THE EXCHANGE'...", GUARD_DELETE, GUARD_FREE);
    // Not on the disk, where no command takes such a name and a walk judges it as before.
    expect_walk_class("hdd0:+OPL/APPS/SMS/odd name.", GUARD_DELETE, GUARD_FREE);

    // PATH_TREE counts such names, as the PATH commands can name them; PATH_LIST gives them with all names, marked odd.
    reset();
    fake_reset();
    fake_add("mc0:/BASLUS-20062GTA30000", 1);
    fake_add_file("mc0:/BASLUS-20062GTA30000/1 'THE EXCHANGE'...", 100, 1);
    fake_add("mc0:/BASLUS-20062GTA30000/SUB ", 1);
    fake_add_file("mc0:/BASLUS-20062GTA30000/SUB /x.", 7, 2);
    fake_add_file("mc0:/BASLUS-20062GTA30000/1: no", 5, 3);
    expect_status("the count starts", start_tree("mc0:/BASLUS-20062GTA30000", &whole), 0);
    expect_status("the count", paths_tree_walk(&fake_card, &setup, &whole, NULL, NULL), 0);
    check("counted, the name with ':' too", whole.files == 3 && whole.folders == 1 && whole.bytes == 112 && whole.left_out == 0);
    u8 out[2 * PATHS_ENTRY_BYTES];
    u32 total = 0;
    u32 count = 0;
    paths_list_add("1 'THE EXCHANGE'...", PATHS_FLAG_ALL_NAMES, 0, 100, 0, 0, out, &total, &count);
    paths_list_add("SUB.", 0, 1, 0, 0, 0, out, &total, &count);
    paths_list_add("SUB.", PATHS_FLAG_ALL_NAMES, 1, 0, 0, 0, out, &total, &count);
    check("listed with all names only", total == 2 && count == 2);
    expect_slot("GTA III's name, odd", out, "1 'THE EXCHANGE'...", PATHS_ENTRY_ODD, 100, 0);
    expect_slot("a dotted folder, odd", out + PATHS_ENTRY_BYTES, "SUB.", PATHS_ENTRY_FOLDER | PATHS_ENTRY_ODD, 0, 0);

    // Written straight to its own name.
    static const u8 data[100];
    static struct paths_new_file file;
    memset(&file, 0, sizeof(file));
    path = must_decode("mc0:/BASLUS-20062GTA30000/4 %27GRAND THEFT AERO%27...");
    expect_status("its chunk", paths_write_new(&fake_card, &file, &path, 0, data, 100), 0);
    expect_status("its commit", paths_commit_new(&fake_card, &file, &path, 100), 0);
    check("at its own name", fake_size("mc0:/BASLUS-20062GTA30000/4 'GRAND THEFT AERO'...") == 100);
    fake_reset();
}

// Names with a ':' inside, as games make them (Tester H's H2, a PCSX2 folder card's save with such a file): a memory card's
// driver keeps a name's bytes, so on both cards every command takes them, escaped as %3A, after the device's own ':'. The
// stick refuses them, the disk keeps today's rule (an existing name may hold one), and a name Loadout Bay makes without the
// new card file flag or PATH_MKDIR on a card never holds one.
static void test_colon_names(void)
{
    static const char *const names[] = {"1%3A The Sicilian Gambit", "A%3AB", "%3A", "END%3A", "%3Astart"};
    static const char *const cards[] = {"mc0:/BESLES-54135GTA30001", "mc1:/BESLES-54135GTA30001", "mc0:", "MC1:"};
    const u32 yes = PATHS_FLAG_CONFIRMED;
    char reason[GUARD_REASON_MAX];
    char text[PATHS_PATH_BYTES];
    struct guard_path path;

    reset();
    for (size_t i = 0; i < sizeof(names) / sizeof(names[0]); i++)
    {
        // Read, listed, counted, deleted, given its info and renamed away as an existing name; made as a new card file and
        // as a folder, with the card's yes as any save's file; never as a name made another way.
        for (size_t c = 0; c < sizeof(cards) / sizeof(cards[0]); c++)
        {
            snprintf(text, sizeof(text), "%s/%s", cards[c], names[i]);
            expect_made(text, PATHS_EXISTING, 0);
            expect_made(text, PATHS_MADE_ON_CARD, 0);
            expect_made(text, PATHS_MADE, -EINVAL);
            path = must_decode(text);
            check("a ':' in its bytes", strchr(path.inner, ':') != NULL);
            expect_status("a new card file, with the yes", paths_new_card_file(&setup, &path, yes, reason), 0);
            expect_status("a new card file, without it", paths_new_card_file(&setup, &path, 0, reason), -ECANCELED);
            expect_judged(text, GUARD_DELETE, GUARD_CONFIRM, CARD_REASON);
            expect_judged(text, GUARD_MKDIR, GUARD_CONFIRM, CARD_REASON);
            expect_delete_decoded(text, GUARD_CONFIRM, 0);
            expect_status("its info", paths_setinfo_rule(&setup, &path, 0x0007, yes, reason), 0);
            expect_status("its info, without the yes", paths_setinfo_rule(&setup, &path, 0x0007, 0, reason), -ECANCELED);
        }

        snprintf(text, sizeof(text), "mass0:/APPS/%s", names[i]);
        expect_made(text, PATHS_EXISTING, -EINVAL);
        expect_made(text, PATHS_MADE_ON_CARD, -EINVAL);
        expect_made(text, PATHS_MADE, -EINVAL);
        snprintf(text, sizeof(text), "mass0:/%s/x", names[i]);
        expect_made(text, PATHS_EXISTING, -EINVAL);
        snprintf(text, sizeof(text), "hdd0:+OPL/APPS/%s", names[i]);
        expect_made(text, PATHS_EXISTING, 0);
        expect_made(text, PATHS_MADE_ON_CARD, -EINVAL);
        expect_made(text, PATHS_MADE, -EINVAL);
    }

    // Unescaped, or in the device's place, it is no path on any device.
    static const char *const unescaped[] = {"mc0:/A:B", "mc1:/SAVE/1: x", "mass0:/A:B", "hdd0:+OPL/A:B", "mc0:%3A/x",
                                            "mc0::/x"};
    for (size_t i = 0; i < sizeof(unescaped) / sizeof(unescaped[0]); i++)
    {
        expect_made(unescaped[i], PATHS_EXISTING, -EINVAL);
        expect_made(unescaped[i], PATHS_MADE_ON_CARD, -EINVAL);
    }

    // The card's other rules stay: at most 31 bytes, the other characters it refuses, no name of dots and spaces only.
    expect_made("mc0:/SAVE/A%3AB%3C", PATHS_EXISTING, -EINVAL);
    expect_made("mc0:/SAVE/ABCDEFGHIJKLMNOPQRSTUVWXYZ01234%3A", PATHS_MADE_ON_CARD, -ENAMETOOLONG);
    expect_made("mc0:/SAVE/ABCDEFGHIJKLMNOPQRSTUVWXYZ0123%3A", PATHS_MADE_ON_CARD, 0);
    expect_made("mc0:/SAVE/x%3A.", PATHS_MADE_ON_CARD, 0);

    // Each command's path goes through paths_prepare: the cards take the name, the stick doesn't.
    steps_reset();
    expect_status("a card's command", paths_prepare(&steps, &step_cards, &setup, "mc0:/SAVE%3A/A%3AB", PATHS_EXISTING, 1,
                                                    &path, NULL),
                  0);
    check("the card's bytes", path.device == GUARD_MC0 && strcmp(path.inner, "SAVE:/A:B") == 0);
    expect_status("the other card's", paths_prepare(&steps, &step_cards, &setup, "mc1:/SAVE%3A", PATHS_MADE_ON_CARD, 1,
                                                    &path, NULL),
                  0);
    expect_status("the stick's", paths_prepare(&steps, &step_cards, &setup, "mass0:/A%3AB", PATHS_EXISTING, 1, &path, NULL),
                  -EINVAL);
    expect_status("a rename's new name", paths_prepare(&steps, &step_cards, &setup, "mc0:/A%3AB", PATHS_MADE, 1, &path, NULL),
                  -EINVAL);

    // Inside a protected place it is judged as any name there; a folder of a protected name with a ':' after it is another
    // name to the card's driver, judged in its forms (its bytes, '_' for the ':').
    setup.card_icon_exploit[0] = 1;
    expect_judged("mc0:/BOOT/A%3AB", GUARD_WRITE, GUARD_NEVER, NULL);
    expect_judged("mc0:/BOOT/A%3AB", GUARD_DELETE, GUARD_NEVER, NULL);
    expect_walk_class("mc0:/BOOT/A:B", GUARD_DELETE, GUARD_NEVER);
    path = must_decode("mc0:/BOOT/A%3AB");
    expect_status("no new card file there", paths_new_card_file(&setup, &path, yes, reason), -EINVAL);
    setup.card_icon_exploit[0] = 0;
    expect_judged("mc0:/BAEXEC-SYSTEM/A%3AB", GUARD_WRITE, GUARD_NEVER, NULL);
    expect_judged("mc1:/BAEXEC-SYSTEM/osd%3A.elf", GUARD_DELETE, GUARD_NEVER, NULL);
    expect_walk_class("mc0:/BESLES-54135GTA30001/1: The Sicilian Gambit", GUARD_DELETE, GUARD_FREE);

    // An escaped name is found by its exact bytes in its folder's listing, in a folder whose name ends in ':' too.
    char io[PATHS_PATH_BYTES + 16];
    fake_reset();
    fake_add("mc0:/", 1);
    fake_add("mc0:/SAVE:", 1);
    fake_add_file("mc0:/SAVE:/X:Y", 10, 1);
    fake_add_file("mc0:/X:Y", 20, 2);
    path = must_decode("mc0:/SAVE%3A/X%3AY");
    paths_io(&path, "", io, sizeof(io));
    check("its place", strcmp(io, "mc0:/SAVE:/X:Y") == 0);
    expect_status("its exact entry, in a folder ending in ':'", paths_exact_kind(&fake_card, io), 1);
    expect_status("the folder's own", paths_exact_kind(&fake_card, "mc0:/SAVE:"), 2);
    expect_status("one at the root", paths_exact_kind(&fake_card, "mc0:/X:Y"), 1);
    expect_status("none of those bytes", paths_exact_kind(&fake_card, "mc0:/SAVE:/X_Y"), 0);

    // PATH_TREE counts it on a card, and leaves it out on the stick; PATH_LIST gives it with all names, marked odd.
    fake_add_file("mc0:/SAVE:/plain", 5, 3);
    expect_status("a card's count starts", start_tree("mc0:/SAVE%3A", &whole), 0);
    expect_status("a card's count", paths_tree_walk(&fake_card, &setup, &whole, NULL, NULL), 0);
    check("counted on a card", whole.files == 2 && whole.bytes == 15 && whole.left_out == 0);
    fake_add("mass0:/", 1);
    fake_add("mass0:/T", 1);
    fake_add_file("mass0:/T/1: no", 5, 4);
    fake_add_file("mass0:/T/plain", 7, 5);
    expect_status("the stick's count starts", start_tree("mass0:/T", &whole), 0);
    expect_status("the stick's count", paths_tree_walk(&fake_fs, &setup, &whole, NULL, NULL), 0);
    check("left out on the stick", whole.files == 1 && whole.bytes == 7 && whole.left_out == 1);
    u8 out[PATHS_ENTRY_BYTES];
    u32 total = 0;
    u32 count = 0;
    paths_list_add("1: The Sicilian Gambit", 0, 0, 10, 0, 0, out, &total, &count);
    check("not without all names", total == 0 && count == 0);
    paths_list_add("1: The Sicilian Gambit", PATHS_FLAG_ALL_NAMES, 0, 10, 0, 0, out, &total, &count);
    expect_slot("with all names, odd", out, "1: The Sicilian Gambit", PATHS_ENTRY_ODD, 10, 0);

    // Written straight to its own name with the new card file flag.
    static const u8 data[30];
    static struct paths_new_file file;
    memset(&file, 0, sizeof(file));
    path = must_decode("mc0:/SAVE%3A/1%3A The Sicilian Gambit");
    expect_status("its chunk", paths_write_new(&fake_card, &file, &path, 0, data, 30), 0);
    expect_status("its commit", paths_commit_new(&fake_card, &file, &path, 30), 0);
    check("at its own name", fake_size("mc0:/SAVE:/1: The Sicilian Gambit") == 30);
    fake_reset();
}

// --- PATH_SETINFO ---

static void expect_setinfo(const char *text, u32 mode, u32 flags, int expected)
{
    char reason[GUARD_REASON_MAX];
    struct guard_path path = must_parse(text);
    int got = paths_setinfo_rule(&setup, &path, mode, flags, reason);
    if (got != expected || ((got == -EACCES || got == -ECANCELED) && reason[0] == '\0'))
    {
        printf("FAIL setinfo %s mode 0x%lx: %d (\"%s\"), expected %d\n", text, (unsigned long)mode, got, reason, expected);
        failures++;
    }
}

static void expect_card_time(const char *name, u32 seconds, unsigned year, unsigned month, unsigned day, unsigned hour,
                             unsigned minute, unsigned second)
{
    u8 time[8];
    memset(time, 0xAA, sizeof(time));
    paths_card_time(seconds, time);
    const u8 expected[8] = {0, (u8)second, (u8)minute, (u8)hour, (u8)day, (u8)month, (u8)(year & 0xFF), (u8)(year >> 8)};
    if (memcmp(time, expected, sizeof(time)) != 0 || paths_seconds(time) != seconds)
    {
        printf("FAIL card time %s: %u-%u-%u %u:%u:%u\n", name, time[6] | time[7] << 8, time[5], time[4], time[3], time[2],
               time[1]);
        failures++;
    }
}

static void test_setinfo(void)
{
    const u32 yes = PATHS_FLAG_CONFIRMED;
    u32 flags = 0;
    const char *text = NULL;

    // The request: the 260 bytes, then created, modified and mode, 272 in all.
    make_request(yes, SAVE_FOLDER "/icon.sys");
    expect_status("272 bytes", paths_request(payload, 272, PATHS_SETINFO_FIELDS, 1, PATHS_CHANGE_FLAGS, &flags, &text), 0);
    expect_status("271 bytes", paths_request(payload, 271, PATHS_SETINFO_FIELDS, 1, PATHS_CHANGE_FLAGS, &flags, &text),
                  -EINVAL);

    // Judged as a write of the path: a save's file is the card's question, a Never place is refused.
    reset();
    add(setup.configs, &setup.config_count, "mc0:/SYS-CONF/FREEMCB.CNF");
    expect_setinfo(SAVE_FOLDER "/icon.sys", 0x0007, yes, 0);
    expect_setinfo(SAVE_FOLDER "/icon.sys", 0x0007, 0, -ECANCELED);
    expect_setinfo(SAVE_FOLDER, 0x0007, yes, 0);
    expect_setinfo("mc1:/BAEXEC-SYSTEM/osdmain.elf", 0x0007, yes, -EACCES);
    expect_setinfo("mc0:/SYS-CONF/USBD.IRX", 0, yes, -EACCES);
    // A launcher's settings file: its times with the yes, as a write's; its mode, which decides whether the launcher can
    // read it, never.
    expect_setinfo("mc0:/SYS-CONF/FREEMCB.CNF", 0, 0, -ECANCELED);
    expect_setinfo("mc0:/SYS-CONF/FREEMCB.CNF", 0, yes, 0);
    expect_setinfo("mc0:/SYS-CONF/FREEMCB.CNF", 0x0003, yes, -EACCES);
    // A folder's mode decides whether what it holds can be read: refused where a launcher's file or a protected place is
    // inside, as a delete of the folder would take them along. Its times stay a write's.
    expect_setinfo("mc0:/SYS-CONF", 0x0007, yes, -EACCES);
    expect_setinfo("mc0:/SYS-CONF", 0x2007, yes, -EACCES);
    expect_setinfo("mc0:/SYS-CONF", 0, yes, 0);
    // A place that is Never itself: neither its mode nor its times.
    expect_setinfo("mc1:/BAEXEC-SYSTEM", 0, yes, -EACCES);
    expect_setinfo("mc1:/BAEXEC-SYSTEM", 0x0007, yes, -EACCES);
    setup.card_icon_exploit[1] = 1;
    expect_setinfo("mc1:/BOOT", 0, yes, -EACCES);
    setup.card_icon_exploit[1] = 0;
    // A card with a system-update folder starts BOOT/BOOT.ELF: the BOOT folder's mode is refused, its times aren't.
    setup.card_system_update[1] = 1;
    expect_setinfo("mc1:/BOOT", 0x0007, yes, -EACCES);
    expect_setinfo("mc1:/BOOT", 0, yes, 0);
    setup.card_system_update[1] = 0;
    // Only the permission bits: read, write, execute, protected and hidden; a kind bit or any other is refused.
    expect_setinfo(SAVE_FOLDER "/icon.sys", PATHS_CARD_PERMISSIONS, yes, 0);
    expect_setinfo(SAVE_FOLDER "/icon.sys", 0x0020, yes, -EINVAL);
    expect_setinfo(SAVE_FOLDER "/icon.sys", 0x0010, yes, -EINVAL);
    expect_setinfo(SAVE_FOLDER "/icon.sys", 0x8427, yes, -EINVAL);
    expect_setinfo(SAVE_FOLDER "/icon.sys", 0x10000, yes, -EINVAL);
    // Only on a memory card, and not its root.
    expect_setinfo("hdd0:+OPL/APPS/x", 0x0007, yes, -ENOTSUP);
    expect_setinfo("mass0:/x", 0x0007, yes, -ENOTSUP);
    expect_setinfo("mc1:/", 0x0007, yes, -EINVAL);

    // What a folder holds, as a fresh listing shows it: a driver FreeMcBoot loads, which no settings file names (the card's
    // fixed rules), a launcher's settings file, or a file OpenTuna starts refuses a mode on the folder; a save's don't.
    char reason[GUARD_REASON_MAX];
    struct guard_path sys_conf = must_parse("mc0:/SYS-CONF");
    struct guard_path apps = must_parse("mc1:/APPS");
    struct guard_path save = must_parse(SAVE_FOLDER);
    reset();
    fake_reset();
    fake_add("mc0:/SYS-CONF", 1);
    fake_add_file("mc0:/SYS-CONF/USBD.IRX", 10, 1);
    expect_status("a driver inside", paths_setinfo_inside(&fake_card, &setup, &sys_conf, "mc0:/SYS-CONF", reason), -EACCES);
    check("the driver's reason", strcmp(reason, "Free McBoot needs this file to start the PS2.") == 0);
    fake_drop(fake_find("mc0:/SYS-CONF/USBD.IRX"));
    fake_add_file("mc0:/SYS-CONF/FREEMCB.CNF", 10, 2);
    expect_status("nothing a launcher names inside", paths_setinfo_inside(&fake_card, &setup, &sys_conf, "mc0:/SYS-CONF", reason),
                  0);
    add(setup.configs, &setup.config_count, "mc0:/SYS-CONF/FREEMCB.CNF");
    expect_status("a launcher's settings inside", paths_setinfo_inside(&fake_card, &setup, &sys_conf, "mc0:/SYS-CONF", reason),
                  -EACCES);
    fake_add("mc1:/APPS", 1);
    fake_add_file("mc1:/APPS/ULE.ELF", 10, 3);
    expect_status("APPS without OpenTuna", paths_setinfo_inside(&fake_card, &setup, &apps, "mc1:/APPS", reason), 0);
    setup.card_opentuna[1] = 1;
    expect_status("a file OpenTuna starts inside", paths_setinfo_inside(&fake_card, &setup, &apps, "mc1:/APPS", reason), -EACCES);
    fake_add(SAVE_FOLDER, 1);
    fake_add_file(SAVE_FOLDER "/icon.sys", 964, 4);
    fake_add(SAVE_FOLDER "/SUB", 1);
    fake_add_file(SAVE_FOLDER "/SUB/DATA", 1, 5);
    fake_changes = 0;
    expect_status("a save folder", paths_setinfo_inside(&fake_card, &setup, &save, SAVE_FOLDER, reason), 0);
    check("looking changes nothing", fake_changes == 0);
    fake_failing_folder = SAVE_FOLDER "/SUB";
    expect_status("a folder inside that can't be listed", paths_setinfo_inside(&fake_card, &setup, &save, SAVE_FOLDER, reason),
                  -EIO);
    fake_reset();

    // The mode set: the entry's own bits, but the permission ones, which the request gives.
    check("the permissions set", paths_card_mode(0x8427, 0x0007) == 0x8427);
    check("protected and hidden", paths_card_mode(0x8427, 0x2008) == 0xA428);
    check("the kind bits stay", paths_card_mode(0x8417, 0x0001) == 0x8411);

    // The times: UTC seconds since 2000 back to the card's own, in Japan's time.
    expect_card_time("today", 849103500ul, 2026, 11, 27, 23, 5, 0);
    expect_card_time("a leap day", 762532215ul, 2024, 2, 29, 23, 30, 15);
    expect_card_time("the first second", 1, 2000, 1, 1, 9, 0, 1);
    expect_card_time("the last second", 4294967295ul, 2136, 2, 7, 15, 28, 15);
    expect_card_time("a new year in Japan", 852044400ul, 2027, 1, 1, 0, 0, 0);
}

// --- An entry's kind by its mode ---

// The modes fileXio gives, as 19c's run in PCSX2 showed them: the BIOS's MCMAN is an older driver, whose mode iomanX turns
// into its own (iox_stat.h: FIO_S_IFDIR 0x1000, FIO_S_IFREG 0x2000, FIO_S_IFLNK 0x4000, read, write and execute 0x01FF)
// by the older kind field, FIO_SO_IFMT 0x0038, where the card's copy-protect bit 0x0008 is FIO_SO_IFLNK. A folder the card
// keeps as 0x8427 so comes as 0x11FF, and a copy-protected one, 0x842F, as 0x51FF; a file 0x8417 as 0x21FF, 0x841F as
// 0x61FF. A driver of iomanX's own gives 0x11FF and 0x21FF. iomanX converts every mode bit by bit, so an older driver's
// mode never comes as it is: a mode with none of iomanX's kind bits is an entry with neither kind, as only a damaged card
// or another tool's has, and MCMAN takes it for a file (the re-review of 19b's round 2, I1).
#define FOLDER_MODE 0x11FFu
#define PROTECTED_FOLDER_MODE 0x51FFu
#define FILE_MODE 0x21FFu
#define PROTECTED_FILE_MODE 0x61FFu

static void test_entry_kinds(void)
{
    // On a memory card: a folder, copy-protected or not, in both formats.
    check("a card's folder", paths_is_folder(1, FOLDER_MODE));
    check("a card's copy-protected folder", paths_is_folder(1, PROTECTED_FOLDER_MODE));
    check("a card's file", !paths_is_folder(1, FILE_MODE));
    check("a card's copy-protected file", !paths_is_folder(1, PROTECTED_FILE_MODE));
    check("an entry of neither kind is a file", !paths_is_folder(1, 0x0124) && !paths_is_folder(1, 0x01FF)
                                                    && !paths_is_folder(1, 0x0049) && !paths_is_folder(1, 0x0000)
                                                    && !paths_is_folder(1, 0x0027) && !paths_is_folder(1, 0x002F));
    check("a card's folder with fewer rights", paths_is_folder(1, 0x10DB) && paths_is_folder(1, 0x1000)
                                                   && paths_is_folder(1, 0x5000));
    check("a card's file with fewer rights", !paths_is_folder(1, 0x2000) && !paths_is_folder(1, 0x20DB)
                                                 && !paths_is_folder(1, 0x6000));
    // Elsewhere as before: only iomanX's folder kind is a folder.
    check("a folder elsewhere", paths_is_folder(0, FOLDER_MODE) && paths_is_folder(0, 0x1000));
    check("a file elsewhere", !paths_is_folder(0, FILE_MODE) && !paths_is_folder(0, 0x4000));
    check("not a folder elsewhere", !paths_is_folder(0, PROTECTED_FOLDER_MODE) && !paths_is_folder(0, 0x0027));
}

// --- A card that holds a FreeMcBoot multi-install ---

#define MULTI_ROOT                                                                                                     \
    "FreeMcBoot is set up on this memory card for several PS2 models, so Loadout changes only the saves on it."
#define MULTI_FOLDERS "FreeMcBoot's installer put this folder on the card for several PS2 models."
#define MULTI_OPL_FILE "OPL keeps its settings in this file, on a card set up for several PS2 models."
#define MULTI_OPL_FOLDER "OPL keeps its settings in this folder, on a card set up for several PS2 models."

// paths_found_rule's status and reason for a change of text (the wire form), found to be of kind.
static void expect_found(const char *text, int kind, int expected, const char *expected_reason)
{
    char reason[GUARD_REASON_MAX] = "";
    struct guard_path path = must_decode(text);
    int got = paths_found_rule(&setup, &path, kind, reason);
    if (got != expected || strcmp(reason, expected_reason) != 0)
    {
        printf("FAIL found %s kind %d: %d \"%s\", expected %d \"%s\"\n", text, kind, got, reason, expected,
               expected_reason);
        failures++;
    }
}

// paths_setinfo_found's status for text (the wire form), found to be of kind.
static void expect_setinfo_found(const char *text, int kind, u32 mode, u32 flags, int expected)
{
    char reason[GUARD_REASON_MAX] = "";
    struct guard_path path = must_decode(text);
    int got = paths_setinfo_found(&setup, &path, kind, mode, flags, reason);
    if (got != expected || ((got == -EACCES || got == -ECANCELED) && reason[0] == '\0'))
    {
        printf("FAIL setinfo found %s kind %d mode 0x%lx: %d (\"%s\"), expected %d\n", text, kind, (unsigned long)mode,
               got, reason, expected);
        failures++;
    }
}

// 19c's copy-protected save (problem 2), found as the commands find it, by its mode: on a card that holds a multi-install
// and on a plain one, it is a save's folder, which loses its protection and is deleted with a yes, as on any card.
static void test_protected_save(void)
{
    const u32 yes = PATHS_FLAG_CONFIRMED;
    const char *const save = "mc1:/BESLES-99919PROT";
    int kind = paths_is_folder(1, PROTECTED_FOLDER_MODE) ? 2 : 1;
    check("a copy-protected save is found a folder", kind == 2);
    for (int multi = 1; multi >= 0; multi--)
    {
        reset();
        setup.card_multi_install[1] = multi;
        setup.card_system_update[1] = multi;
        expect_delete(save, GUARD_CONFIRM, 0);
        expect_found(save, kind, 0, "");
        expect_setinfo_found(save, kind, 0x0007, yes, 0);
        expect_setinfo_found(save, kind, 0x0007, 0, -ECANCELED);
        expect_setinfo_found(save, kind, 0, yes, 0);
        // A file inside it, copy-protected too, is a save's file.
        int file = paths_is_folder(1, PROTECTED_FILE_MODE) ? 2 : 1;
        expect_found("mc1:/BESLES-99919PROT/GATE.DAT", file, 0, "");
        expect_setinfo_found("mc1:/BESLES-99919PROT/GATE.DAT", file, 0x0007, yes, 0);
    }
}

// The rule a command adds once it has found what is there (paths_found_rule, paths_setinfo_found): a file at a
// multi-install card's root is Never, also without the yes, and so are FreeMcBoot's folders whatever they are found to be.
static void test_found_rules(void)
{
    const u32 yes = PATHS_FLAG_CONFIRMED;
    reset();
    setup.card_multi_install[1] = 1;
    expect_found("mc1:/x.bin", 1, -EACCES, MULTI_ROOT);
    expect_found("mc1:/x.bin.", 1, -EACCES, MULTI_ROOT);
    expect_found("mc1:/x%23y", 1, -EACCES, MULTI_ROOT);
    expect_found("mc1:/BESLES-50000SAVE", 2, 0, "");
    expect_found("mc1:/BESLES-50000SAVE/x.bin", 1, 0, "");
    expect_found("mc0:/x.bin", 1, 0, "");
    expect_found("mass0:/x.bin", 1, 0, "");
    // PATH_SETINFO of a file at that root: Never whatever the flags say, as PATH_DELETE's is.
    expect_setinfo_found("mc1:/x.bin", 1, 0, 0, -EACCES);
    expect_setinfo_found("mc1:/x.bin", 1, 0, yes, -EACCES);
    expect_setinfo_found("mc1:/x.bin", 1, 0x0007, 0, -EACCES);
    // A save folder there, and its files, ask the card's question; FreeMcBoot's folders stay Never.
    expect_setinfo_found("mc1:/BESLES-50000SAVE", 2, 0, 0, -ECANCELED);
    expect_setinfo_found("mc1:/BESLES-50000SAVE", 2, 0, yes, 0);
    expect_setinfo_found("mc1:/BESLES-50000SAVE/x.bin", 1, 0x0007, yes, 0);
    expect_setinfo_found("mc1:/APPS", 2, 0, yes, -EACCES);
    expect_setinfo_found("mc1:/APPS/OPNPS2LD.ELF", 1, 0, yes, -EACCES);
    expect_setinfo_found("mc1:/", 2, 0, yes, -EINVAL);
    // On a card without the .dat a file at the root is any card's.
    setup.card_multi_install[1] = 0;
    expect_found("mc1:/x.bin", 1, 0, "");
    expect_setinfo_found("mc1:/x.bin", 1, 0, 0, -ECANCELED);
    expect_setinfo_found("mc1:/x.bin", 1, 0, yes, 0);
}

// The spellings the guard also judges a card's names in (guard_forms) hold on a multi-install card: a name with dots or
// spaces after it, escaped or not, and an escaped letter, are the plain name.
static void test_multi_install_spellings(void)
{
    reset();
    setup.card_multi_install[1] = 1;
    expect_judged("mc1:/APPS./x", GUARD_WRITE, GUARD_NEVER, MULTI_FOLDERS);
    expect_judged("mc1:/BOOT%20/x", GUARD_WRITE, GUARD_NEVER, MULTI_FOLDERS);
    expect_judged("mc1:/%42OOT/x", GUARD_WRITE, GUARD_NEVER, MULTI_FOLDERS);
    expect_judged("mc1:/SYS-CONF. /FREEMCB.CNF", GUARD_WRITE, GUARD_NEVER, MULTI_FOLDERS);
    expect_judged("mc1:/b%41exec-system. /osdmain.elf", GUARD_DELETE, GUARD_NEVER, NULL);
    expect_judged("mc1:/BIEXEC-OTHER%20%20/x", GUARD_MKDIR, GUARD_NEVER, MULTI_FOLDERS);
    expect_judged("mc1:/OPL/conf_opl.cfg.", GUARD_WRITE, GUARD_NEVER, MULTI_OPL_FILE);
    expect_judged("mc1:/OPL/conf_opl.cfg%20", GUARD_DELETE, GUARD_NEVER, MULTI_OPL_FILE);
    expect_judged("mc1:/OPL./conf_last.cfg", GUARD_WRITE, GUARD_NEVER, MULTI_OPL_FILE);
    expect_delete_decoded("mc1:/OPL.", GUARD_NEVER, 0);
    expect_delete_decoded("mc1:/%4FPL", GUARD_NEVER, 0);
    expect_delete_decoded("mc1:/APPS%20", GUARD_NEVER, 0);
    expect_judged("mc1:/x.bin.", GUARD_RENAME_TO, GUARD_NEVER, MULTI_ROOT);
    // A save's own odd names stay a save's.
    expect_judged("mc1:/BESLES-50000SAVE./x", GUARD_WRITE, GUARD_CONFIRM, CARD_REASON);
    expect_judged("mc1:/%82%A0SAVE/x", GUARD_WRITE, GUARD_CONFIRM, CARD_REASON);
    expect_delete_decoded("mc1:/APPS2.", GUARD_CONFIRM, 0);
}

// paths_file_rule's class and reason, from class and its reason, for a change of text found to be a file.
static void expect_file_rule(const char *text, enum guard_class class, const char *class_reason,
                             enum guard_class expected, const char *expected_reason)
{
    char reason[GUARD_REASON_MAX];
    struct guard_path path = must_parse(text);
    snprintf(reason, sizeof(reason), "%s", class_reason);
    paths_file_rule(&setup, &path, &class, reason);
    if (class != expected || strcmp(reason, expected_reason) != 0)
    {
        printf("FAIL file rule %s: class %d \"%s\", expected %d \"%s\"\n", text, (int)class, reason, (int)expected,
               expected_reason);
        failures++;
    }
}

// The guard's multi-install rule as the commands use it: a save's folder, written, deleted, counted and given its times,
// as on any card; FreeMcBoot's folders, the card's root, a file found there, and OPL's settings and their folder, Never.
static void test_multi_install(void)
{
    const u32 yes = PATHS_FLAG_CONFIRMED;
    reset();
    setup.card_multi_install[1] = 1;
    setup.card_system_update[1] = 1;
    add(setup.configs, &setup.config_count, "mc1:/SYS-CONF/FREEMCB.CNF");

    // A write (PATH_WRITE, PATH_COMMIT, PATH_CLASS) is of a file: in a save's folder with a yes, at the root never.
    expect_write("mc1:/BESLES-50000SAVE/icon.sys", GUARD_CONFIRM);
    expect_write("mc1:/x.bin", GUARD_NEVER);
    expect_write("mc1:/APPS/OPNPS2LD.ELF", GUARD_NEVER);
    expect_write("mc1:/SYS-CONF/FREEMCB.CNF", GUARD_NEVER);
    expect_write("mc1:/OPL/conf_opl.cfg", GUARD_NEVER);
    expect_write("mc0:/x.bin", GUARD_CONFIRM);
    // A delete by its path: a save's folder at the root goes with a yes, and keeps no .bak.
    expect_delete("mc1:/BESLES-50000SAVE", GUARD_CONFIRM, 0);
    expect_delete("mc1:/BESLES-50000SAVE/icon.sys", GUARD_CONFIRM, 0);
    expect_delete("mc1:/BOOT", GUARD_NEVER, 0);
    expect_delete("mc1:/OPL", GUARD_NEVER, 0);
    // What a command adds once it finds a file: one at the card's root is Never, anything else keeps its class.
    expect_file_rule("mc1:/x.bin", GUARD_CONFIRM, CARD_REASON, GUARD_NEVER, MULTI_ROOT);
    expect_file_rule("mc1:/BESLES-50000SAVE/x.bin", GUARD_CONFIRM, CARD_REASON, GUARD_CONFIRM, CARD_REASON);
    expect_file_rule("mc0:/x.bin", GUARD_CONFIRM, CARD_REASON, GUARD_CONFIRM, CARD_REASON);
    expect_file_rule("mass0:/x.bin", GUARD_FREE, "", GUARD_FREE, "");
    // A save folder's times and mode, as Loadout sets them after a copy; FreeMcBoot's folders' never.
    expect_setinfo("mc1:/BESLES-50000SAVE", 0x0007, yes, 0);
    expect_setinfo("mc1:/BESLES-50000SAVE", 0, 0, -ECANCELED);
    expect_setinfo("mc1:/BESLES-50000SAVE/icon.sys", 0x0007, yes, 0);
    expect_setinfo("mc1:/APPS", 0, yes, -EACCES);
    expect_setinfo("mc1:/SYS-CONF/FREEMCB.CNF", 0, yes, -EACCES);

    // PATH_TREE: a save's folder counts as the card's question; a file at the root, the root itself and the OPL folder
    // that holds OPL's settings are Never, as their delete would be.
    struct paths_tree tree;
    fake_reset();
    fake_add("mc1:/BESLES-50000SAVE", 1);
    fake_add_file("mc1:/BESLES-50000SAVE/icon.sys", 964, 1);
    fake_add("mc1:/BESLES-50000SAVE/DATA", 1);
    fake_add_file("mc1:/BESLES-50000SAVE/DATA/0.bin", 100, 2);
    fake_add_file("mc1:/x.bin", 10, 3);
    fake_add("mc1:/OPL", 1);
    fake_add_file("mc1:/OPL/conf_opl.cfg", 50, 4);
    fake_add("mc1:/OPL2", 1);
    fake_add_file("mc1:/OPL2/conf_opl.cfg", 50, 5);
    expect_status("a save's count", start_tree("mc1:/BESLES-50000SAVE", &tree), 0);
    expect_status("a save's walk", paths_tree_walk(&fake_card, &setup, &tree, NULL, NULL), 0);
    check("a save's folder: the card's question", tree.done && tree.files == 2 && tree.folders == 1
                                                     && tree.class == GUARD_CONFIRM && strcmp(tree.reason, CARD_REASON) == 0);
    expect_status("a root file's count", start_tree("mc1:/x.bin", &tree), 0);
    check("a file at the root: Never", tree.done && tree.files == 1 && tree.class == GUARD_NEVER
                                           && strcmp(tree.reason, MULTI_ROOT) == 0);
    expect_status("the OPL folder's count", start_tree("mc1:/OPL", &tree), 0);
    paths_tree_walk(&fake_card, &setup, &tree, NULL, NULL);
    check("the OPL folder: Never", tree.done && tree.class == GUARD_NEVER);
    // Another folder's file of that name isn't OPL's settings.
    expect_status("another folder's count", start_tree("mc1:/OPL2", &tree), 0);
    paths_tree_walk(&fake_card, &setup, &tree, NULL, NULL);
    check("another folder: the card's question", tree.done && tree.files == 1 && tree.class == GUARD_CONFIRM);
    // On a card without the .dat a file at the root is a file like any other.
    setup.card_multi_install[1] = 0;
    expect_status("a root file's count, no .dat", start_tree("mc1:/x.bin", &tree), 0);
    check("a file at the root of another card", tree.done && tree.class == GUARD_CONFIRM && strcmp(tree.reason, CARD_REASON) == 0);
    expect_file_rule("mc1:/x.bin", GUARD_CONFIRM, CARD_REASON, GUARD_CONFIRM, CARD_REASON);
    expect_write("mc1:/x.bin", GUARD_CONFIRM);
    fake_reset();
}

int main(void)
{
    test_requests();
    test_statuses();
    test_names();
    test_apps_and_spelling();
    test_classes();
    test_walk_classes();
    test_walk_delete();
    test_walk_rename();
    test_backup();
    test_replace_with_rename();
    test_card_replace();
    test_commit_part();
    test_card_moves();
    test_device_statuses();
    test_write_part();
    test_times();
    test_save();
    test_wire_names();
    test_judging();
    test_spelling();
    test_exact_entry();
    test_exact_names();
    test_list_entries();
    test_tree();
    test_card_kinds();
    test_card_swaps();
    test_setup_order();
    test_prepare();
    test_card_format_rule();
    test_new_card_file();
    test_odd_made_names();
    test_dotted_names();
    test_colon_names();
    test_setinfo();
    test_multi_install();
    test_entry_kinds();
    test_protected_save();
    test_found_rules();
    test_multi_install_spellings();

    if (failures)
    {
        printf("paths: %d failure(s)\n", failures);
        return 1;
    }
    printf("paths: all passed\n");
    return 0;
}
