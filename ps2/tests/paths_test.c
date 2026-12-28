// Tests of paths.c's pure part built for the PC: `make -C ps2 test`. The folder walks run against a small
// file system in memory that, like PFS may, moves a renamed entry to the end of its folder's listing.

#include "paths.h"
#include "paths_internal.h"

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
    // The flags most commands take: a yes from the user only.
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
    path = must_parse("hdd0:+opl/APPS/wLaunchELF/BOOT.ELF");
    check("in an app, the partition in any case", paths_in_app(&setup, &path));
    // OPL reads its apps in APPS, which the hard disk tells from apps.
    path = must_parse("hdd0:+OPL/apps/wLaunchELF/BOOT.ELF");
    check("apps isn't APPS", !paths_in_app(&setup, &path));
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
    path = must_parse("hdd0:__common/opl/APPS/y");
    check("opl isn't OPL", !paths_in_app(&setup, &path));
    path = must_parse("hdd0:__common/OPL/Apps/y");
    check("OPL/Apps isn't OPL/APPS", !paths_in_app(&setup, &path));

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
    // The hard disk's other partitions as the guard judges them: open to files, but the system's own and OPL's partition
    // file.
    expect_write("hdd0:__common/OPL/x", GUARD_FREE);
    expect_write("hdd0:+MEDIA/APPS/x.elf", GUARD_FREE);
    expect_write("hdd0:__common/OPL/conf_hdd.cfg", GUARD_NEVER);
    expect_write("hdd0:__net/x", GUARD_NEVER);
    expect_write("hdd0:PP.FHDB.APPS/x", GUARD_NEVER);

    // Deleting: an app's files are Free; elsewhere in OPL's partition a yes is needed, and the file goes.
    expect_delete("hdd0:+OPL/APPS/wLaunchELF/BOOT.ELF", GUARD_FREE, 0);
    expect_delete("hdd0:+OPL/APPS/wLaunchELF", GUARD_FREE, 0);
    expect_delete("hdd0:+OPL/ART/SLUS_200.43_COV.png", GUARD_CONFIRM, 0);
    expect_delete("hdd0:+OPL/VMC/card.bin", GUARD_CONFIRM, 0);
    expect_delete("hdd0:+OPL/CFG", GUARD_CONFIRM, 0);
    expect_delete("hdd0:+OPL/apps/wLaunchELF/BOOT.ELF", GUARD_CONFIRM, 0);
    // A file a launcher uses is kept as its .bak.
    expect_delete("hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF", GUARD_CONFIRM, 1);
    expect_delete("hdd0:+OPL/APPS/OPL", GUARD_CONFIRM, 1);
    expect_delete("hdd0:__sysconf/FMCB/FREEHDB.CNF", GUARD_CONFIRM, 1);
    expect_delete("hdd0:+OPL/conf_opl.cfg", GUARD_CONFIRM, 1);
    expect_delete("hdd0:+OPL/APPS", GUARD_NEVER, 0);
    expect_delete("hdd0:+OPL/APPS/Loadout-Bay", GUARD_NEVER, 0);
    // Elsewhere on the disk a delete is as the guard says, and the file goes.
    expect_delete("hdd0:__common/x", GUARD_FREE, 0);
    expect_delete("hdd0:+MEDIA/APPS", GUARD_FREE, 0);
    expect_delete("hdd0:__common/OPL", GUARD_NEVER, 0);
    expect_delete("hdd0:__common/OPL/conf_hdd.cfg", GUARD_NEVER, 0);
    expect_delete("hdd0:__newname/x", GUARD_NEVER, 0);

    // Loadout Bay's own file and its settings ask first, wherever they are, and a delete keeps them as .bak, also the delete
    // of a folder that holds them.
    reset();
    setup.bay = must_parse("mass0:/APPS/LB/loadout-bay.elf");
    setup.bay_known = 1;
    expect_delete("mass0:/APPS/LB/loadout-bay.elf", GUARD_CONFIRM, 1);
    expect_delete("mass0:/APPS/LB/loadout-bay.cfg", GUARD_CONFIRM, 1);
    expect_delete("mass0:/APPS/LB", GUARD_CONFIRM, 1);
    expect_delete("mass0:/APPS/LB/other.elf", GUARD_FREE, 0);
    expect_write("mass0:/APPS/LB/loadout-bay.elf", GUARD_CONFIRM);
    expect_write("mass0:/APPS/LB/loadout-bay.cfg", GUARD_CONFIRM);
    setup.bay = must_parse("hdd0:__common/loadout-bay.elf");
    expect_delete("hdd0:__common/loadout-bay.elf", GUARD_CONFIRM, 1);
    expect_write("hdd0:__common/loadout-bay.cfg", GUARD_CONFIRM);

    // While OPL's partition can't be known, a change in another partition asks, and a file deleted there goes: the question
    // is the partition's, as a memory card's is.
    reset();
    setup.opl_unknown = 1;
    expect_write("hdd0:+MEDIA/APPS/x.elf", GUARD_CONFIRM);
    expect_delete("hdd0:+MEDIA/APPS/x.elf", GUARD_CONFIRM, 0);
    expect_delete("hdd0:+MEDIA/APPS", GUARD_CONFIRM, 0);
    expect_write("hdd0:+OPL/APPS/x.elf", GUARD_FREE);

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

// --- A file system in memory (fake_fs.h) ---

#include "fake_fs.h"

// PATH_WRITE's chunks into a .part: in order, each counting only once its file is closed, as a memory card's
// driver writes a file's last bytes and its folder entry then.
static void test_write_part(void)
{
    static const u8 data[100];
    const char *part = "mc1:/APPS/x.elf.part";

    fake_reset();
    fake_add("mc1:/APPS", 1);
    fake_add_file(part, 40, 9); // a .part an earlier transfer left
    expect_status("first chunk", paths_write_part(&fake_card, part, 0, data, 100, 0), 0);
    check("the first chunk starts the .part again", fake_size(part) == 100);
    expect_status("second chunk", paths_write_part(&fake_card, part, 100, data, 50, 1), 0);
    check("the second chunk adds to it", fake_size(part) == 150);

    // A chunk at another offset means one went missing: the .part goes.
    expect_status("a chunk at another offset", paths_write_part(&fake_card, part, 100, data, 50, 1), -EINVAL);
    check("a chunk at another offset deletes the .part", !fake_has(part));
    expect_status("a later chunk without its .part", paths_write_part(&fake_card, part, 150, data, 50, 1), -EINVAL);
    check("a later chunk makes no .part", !fake_has(part));

    // A full card writes short: no room, and the .part goes.
    fake_write_short = 1;
    fake_free = 0;
    expect_status("a short write", paths_write_part(&fake_card, part, 0, data, 100, 0), -ENOSPC);
    check("a short write deletes the .part", !fake_has(part));

    // MCMAN ends the handle of a full card's write as of one that failed or whose card was taken out, so its close fails
    // too: only the card's free room, asked after it, tells no room, and never where it can't be read.
    static const struct
    {
        const char *name;
        u32 room; // of the 50 bytes the short write left
        int look;
        int write;
        int closed;
        int expected;
    } shorts[] = {
        {"a full card", 49, 0, 0, -EIO, -ENOSPC},
        {"a full card whose close works", 49, 0, 0, 0, -ENOSPC},
        {"a full card whose write gives the error", 99, 0, -EIO, -EIO, -ENOSPC},
        {"a write that failed", 50, 0, 0, -EIO, -EIO},
        {"a write that failed, its close working", 50, 0, 0, 0, -EIO},
        {"a write that gives its error", 100, 0, -EIO, 0, -EIO},
        {"a card taken out", 0, -ENODEV, 0, -EIO, -EIO},
        {"a card taken out, the close working", 0, -ENODEV, 0, 0, -ENODEV},
    };
    for (size_t i = 0; i < sizeof(shorts) / sizeof(shorts[0]); i++)
    {
        fake_free = shorts[i].room;
        fake_room_status = shorts[i].look;
        fake_write_status = shorts[i].write;
        fake_close_status = shorts[i].closed;
        expect_status(shorts[i].name, paths_write_part(&fake_card, part, 0, data, 100, 0), shorts[i].expected);
        check("a write that failed deletes the .part", !fake_has(part));
    }

    // Another card by then: the file of the .part's name there is that card's.
    fake_free = 0;
    fake_room_status = -ESTALE;
    fake_write_status = 0;
    fake_close_status = -EIO;
    expect_status("a short write on a card swapped since", paths_write_part(&fake_card, part, 0, data, 100, 0), -ESTALE);
    check("it keeps the file of that name", fake_has(part));
    fake_drop(fake_find(part));
    fake_room_status = 0;
    fake_close_status = 0;
    fake_write_short = 0;

    // The close fails, as when a card's driver can't write the last bytes: the chunk fails and the .part goes,
    // so a commit can't take a .part whose end isn't on the card.
    fake_close_status = -EIO;
    expect_status("the first chunk's close fails", paths_write_part(&fake_card, part, 0, data, 100, 0), -EIO);
    check("a failed close deletes the .part", !fake_has(part));
    fake_close_status = 0;
    expect_status("first chunk again", paths_write_part(&fake_card, part, 0, data, 100, 0), 0);
    fake_close_status = -ENOSPC;
    expect_status("a later chunk's close fails", paths_write_part(&fake_card, part, 100, data, 100, 1), -ENOSPC);
    check("a later chunk's failed close deletes the .part", !fake_has(part));

    // Another card was put in meanwhile (MCMAN's -1, as -ESTALE): a file of the .part's name there is the other card's,
    // so nothing is deleted.
    fake_close_status = 0;
    expect_status("first chunk once more", paths_write_part(&fake_card, part, 0, data, 100, 0), 0);
    fake_close_status = -ESTALE;
    expect_status("a chunk on a card swapped meanwhile", paths_write_part(&fake_card, part, 100, data, 100, 1), -ESTALE);
    check("a card swapped meanwhile keeps the file of that name", fake_has(part));
    fake_close_status = 0;

    // The disk's PFS and the stick write the same way.
    fake_reset();
    fake_add("pfs0:/APPS", 1);
    expect_status("disk chunk", paths_write_part(&fake_fs, "pfs0:/APPS/y.elf.part", 0, data, 100, 0), 0);
    fake_close_status = -EIO;
    expect_status("disk close fails", paths_write_part(&fake_fs, "pfs0:/APPS/y.elf.part", 100, data, 100, 1), -EIO);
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
    check("launcher app is Confirm", class == GUARD_CONFIRM && strstr(reason, "start-up menu") != NULL);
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

// PATH_COMMIT of a file of 0 bytes, which no PATH_WRITE sends: its commit alone makes it (paths_commit_ready, then the
// swap), on every device. A .part this connection's own transfer wrote is never taken for an empty file.
static void test_empty_commits(void)
{
    const char *name = "pfs0:/APPS/Empty/README";
    const char *part = "pfs0:/APPS/Empty/README.part";
    u32 size = 99;

    // No .part, nothing of the name: an empty file.
    fake_reset();
    fake_add("pfs0:/APPS/Empty", 1);
    expect_status("an empty file: ready", paths_commit_ready(&fake_fs, part, 0, 0), 0);
    expect_status("an empty file: committed", paths_commit_part(&fake_fs, name, part), 0);
    check("an empty file is made", fake_kind(name, &size) == 1 && size == 0);
    check("an empty file leaves no .part", !fake_has(part));

    // Over a file: the old one is kept as its .bak, as for any commit.
    fake_reset();
    fake_add("pfs0:/APPS/Empty", 1);
    fake_add_file(name, 300, 1);
    expect_status("over a file: ready", paths_commit_ready(&fake_fs, part, 0, 0), 0);
    expect_status("over a file: committed", paths_commit_part(&fake_fs, name, part), 0);
    check("over a file: the name is empty", fake_size(name) == 0);
    check("over a file: the old one is its .bak", fake_tag("pfs0:/APPS/Empty/README.bak") == 1);

    // A .part another write left (another connection's, or one the PS2 going off left): it goes, and the file is empty.
    fake_reset();
    fake_add("pfs0:/APPS/Empty", 1);
    fake_add_file(part, 4000, 7);
    expect_status("a .part left: ready", paths_commit_ready(&fake_fs, part, 0, 0), 0);
    check("a .part left: it is now empty", fake_size(part) == 0 && fake_tag(part) != 7);
    expect_status("a .part left: committed", paths_commit_part(&fake_fs, name, part), 0);
    check("a .part left: the file is empty", fake_size(name) == 0);

    // This connection's own transfer: a commit of 0 bytes is a client's slip, never an empty file over what was sent.
    fake_reset();
    fake_add("pfs0:/APPS/Empty", 1);
    fake_add_file(name, 300, 1);
    fake_add_file(part, 4000, 7);
    expect_status("its own .part", paths_commit_ready(&fake_fs, part, 0, 1), -EPIPE);
    check("its own .part goes, as any other size's", !fake_has(part));
    check("its own .part: the file stays as it was", fake_tag(name) == 1 && fake_size(name) == 300);
    fake_add_file(part, 4000, 7);
    expect_status("its own .part, the size it holds", paths_commit_ready(&fake_fs, part, 4000, 1), 0);
    fake_reset();
    fake_add("pfs0:/APPS/Empty", 1);
    expect_status("its own .part gone", paths_commit_ready(&fake_fs, part, 0, 1), -ENOENT);
    check("its own .part gone: nothing made", fake_count == 1);

    // A size but 0 keeps the rules it had: no .part is -ENOENT, another size -EPIPE with the .part gone.
    expect_status("a size without a .part", paths_commit_ready(&fake_fs, part, 5, 0), -ENOENT);
    check("a size without a .part: nothing made", fake_count == 1);
    fake_add_file(part, 4000, 7);
    expect_status("another size", paths_commit_ready(&fake_fs, part, 5, 0), -EPIPE);
    check("another size: the .part goes", !fake_has(part));

    // A folder of the .part's name is never taken for it.
    fake_add(part, 1);
    expect_status("a folder named .part", paths_commit_ready(&fake_fs, part, 0, 0), -EISDIR);
    check("a folder named .part stays", fake_has(part));

    // A .part that can't be deleted: the commit fails, and nothing else changes.
    fake_reset();
    fake_add("pfs0:/APPS/Empty", 1);
    fake_add_file(part, 4000, 7);
    fake_remove_status = -EIO;
    expect_status("a .part that stays", paths_commit_ready(&fake_fs, part, 0, 0), -EIO);
    check("a .part that stays: as it was", fake_tag(part) == 7 && fake_size(part) == 4000);
    fake_remove_status = 0;

    // On a memory card too: the empty .part is copied to the name, and an old file to its .bak.
    fake_reset();
    fake_add("mc0:/APPS", 1);
    fake_add_file("mc0:/APPS/notes.txt", 2000, 1);
    fake_free = 100 * 1024;
    expect_status("a card: ready", paths_commit_ready(&fake_card, "mc0:/APPS/notes.txt.part", 0, 0), 0);
    expect_status("a card: committed", paths_commit_part(&fake_card, "mc0:/APPS/notes.txt", "mc0:/APPS/notes.txt.part"), 0);
    check("a card: the name is empty", fake_size("mc0:/APPS/notes.txt") == 0);
    check("a card: the old one is its .bak", fake_tag("mc0:/APPS/notes.txt.bak") == 1);
    check("a card: no .part", !fake_has("mc0:/APPS/notes.txt.part"));

    // Another card put in while the empty .part was made (its close answers -ESTALE): a file of that name there is the
    // other card's, so it is left as it is.
    fake_reset();
    fake_add("mc0:/APPS", 1);
    fake_close_status = -ESTALE;
    expect_status("another card meanwhile", paths_commit_ready(&fake_card, "mc0:/APPS/notes.txt.part", 0, 0), -ESTALE);
    fake_close_status = 0;
    check("another card meanwhile: its file is left", fake_has("mc0:/APPS/notes.txt.part"));
    // Any other failure there takes the .part away.
    fake_reset();
    fake_add("mc0:/APPS", 1);
    fake_close_status = -EIO;
    expect_status("a close that fails", paths_commit_ready(&fake_card, "mc0:/APPS/notes.txt.part", 0, 0), -EIO);
    fake_close_status = 0;
    check("a close that fails: no .part", !fake_has("mc0:/APPS/notes.txt.part"));
}

// PATH_COMMIT after a failed swap: the .part goes only when the file has its name again.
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

// A commit's last copy was cut: the name holds a part of the new file, 0 bytes at first, and its .bak the old one, whole. The
// old file is written over it with the flag, and the .bak stays the whole one.
static void test_commit_over_cut(void)
{
    const char *name = "mc1:/SYS-CONF/FREEMCB.CNF";
    const char *bak = "mc1:/SYS-CONF/FREEMCB.CNF.bak";
    const char *part = "mc1:/SYS-CONF/FREEMCB.CNF.part";
    const u32 cuts[] = {0, 1024, 2999};
    for (int i = 0; i < 3; i++)
    {
        fake_reset();
        fake_add("mc1:/SYS-CONF", 1);
        fake_add_file(name, cuts[i], 3);
        fake_add_file(bak, 5000, 1);
        fake_add_file(part, 5000, 1);
        fake_free = 6 * 1024;
        expect_status("over a cut: it goes", paths_drop_cut(&fake_card, name), 0);
        expect_status("over a cut: committed", paths_commit_part(&fake_card, name, part), 0);
        check("over a cut: the old file has its name", fake_tag(name) == 1 && !fake_has(part));
        check("over a cut: the .bak is still the whole one", fake_tag(bak) == 1 && fake_count == 3);
        check("over a cut: one copy, of the .part", fake_copies == 1);
    }

    // The name missing: nothing to delete.
    fake_reset();
    fake_add("mc1:/SYS-CONF", 1);
    fake_add_file(bak, 5000, 1);
    expect_status("no cut copy", paths_drop_cut(&fake_card, name), 0);
    check("no cut copy: nothing changed", fake_changes == 0 && fake_tag(bak) == 1);

    // Off a card a name only ever holds a whole file: nothing is deleted there.
    fake_reset();
    fake_add_file("pfs0:/APPS/a.elf", 3000, 1);
    expect_status("off a card", paths_drop_cut(&fake_fs, "pfs0:/APPS/a.elf"), -EINVAL);
    check("off a card: nothing changed", fake_changes == 0 && fake_tag("pfs0:/APPS/a.elf") == 1);

    // A folder of that name stays, and it can't be deleted: both are told.
    fake_reset();
    fake_add("mc1:/SYS-CONF", 1);
    fake_add(name, 1);
    expect_status("a folder", paths_drop_cut(&fake_card, name), -EISDIR);
    check("a folder: nothing changed", fake_changes == 0 && fake_has(name));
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
    check("card folder: the launcher's file is Confirm", class == GUARD_CONFIRM && strstr(reason, "start-up menu") != NULL);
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
    // MCMAN's own codes, as the BIOS's MCMAN gives them through iomanX, and the errnos a newer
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
    for (int status = -15; status <= -11; status++)
    {
        expect_status("no card that answers", paths_card_status(status), -ENODEV);
    }

    // iomanX's own: no such device, and no handle left.
    expect_status("card errno", paths_card_status(-ENOSPC), -ENOSPC);
    expect_status("no memory card driver", paths_card_status(-ENODEV), -ENODEV);
    expect_status("no handle left", paths_card_status(-EMFILE), -EMFILE);
    // ps2sdk's MCMAN: a cluster, a check or the card itself that couldn't be read or written, as -52 and -54 when a card is
    // taken out in a write. No number of the driver's own is passed on, for Loadout to show bare.
    static const int card_errors[] = {-9, -21, -31, -37, -40, -41, -42, -43, -44, -45, -46, -47, -48, -49, -50, -51, -52, -53,
                                      -54, -55, -57, -58, -69, -70, -75, -79, -80, -90, -1000};
    for (size_t i = 0; i < sizeof(card_errors) / sizeof(card_errors[0]); i++)
    {
        expect_status("card error", paths_card_status(card_errors[i]), -EIO);
    }

    // Whether a file fits once another is deleted, in whole clusters or zones.
    static const struct
    {
        u32 size, given_back, unit, units;
        int fits;
    } fits[] = {
        {8193, 4097, 4096, 1, 1},    // 3 units, 2 of them given back
        {8193, 4096, 4096, 1, 0},    // 1 given back
        {8193, 4097, 4096, 0, 0},
        {8192, 4097, 4096, 0, 1},
        {4097, 0, 4096, 1, 0},
        {4194304, 0xffffffffu, 0xffffffffu, 0, 1},
        {0xffffffffu, 1, 512, 0xffffffffu, 1},
        {100, 100, 0, 5, 0},         // no unit known
    };
    for (size_t i = 0; i < sizeof(fits) / sizeof(fits[0]); i++)
    {
        expect_status("whether it fits", paths_fits(fits[i].size, fits[i].given_back, fits[i].unit, fits[i].units), fits[i].fits);
    }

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

    // FatFs's one "denied", by the call.
    expect_status("no room for one more entry", paths_stick_made(-7), -ENOSPC);
    expect_status("a name that is taken", paths_stick_made(-8), -EEXIST);
    expect_status("a delete of what is marked read-only", paths_stick_removed(-7, 1), PATHS_MARKED);
    expect_status("a delete of what isn't", paths_stick_removed(-7, 0), -EIO);
    expect_status("a delete whose look at the mark failed", paths_stick_removed(-7, -EIO), -EIO);
    expect_status("a delete of a marked file that isn't there", paths_stick_removed(-4, 1), -ENOENT);

    // A short write is no room only when the close works.
    expect_status("a full device", paths_closed(-ENOSPC, 0), -ENOSPC);
    expect_status("a device that failed", paths_closed(-ENOSPC, -EIO), -EIO);
    expect_status("a close alone that failed", paths_closed(0, -ENODEV), -ENODEV);
    expect_status("a card's count at its close", paths_closed(0, 3), 0);
    expect_status("the write's own error", paths_closed(-EINVAL, -EIO), -EINVAL);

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

    // A commit of the file a write has open, in another case: on the stick it is that write's own, as its driver finds a
    // name in any case, so its .part is never taken for an empty file's; a card and the hard disk tell cases apart, and the
    // disk's driver a partition's name.
    file = must_parse("mass0:/A/BOOT.ELF");
    path = must_parse("mass0:/A/boot.elf");
    check("own: the stick's file in another case", paths_is_own_file(&file, &path));
    path = must_parse("mass0:/A/BOOT.ELF");
    check("own: the stick's file", paths_is_own_file(&file, &path));
    path = must_parse("mass0:/A/BOOT.ELF2");
    check("own: a longer name", !paths_is_own_file(&file, &path));
    file = must_parse("hdd0:+OPL/APPS/X/a.elf");
    path = must_parse("hdd0:+OPL/apps/x/A.ELF");
    check("own: the disk's file in another case is another", !paths_is_own_file(&file, &path));
    path = must_parse("hdd0:+OPL/APPS/X/a.elf");
    check("own: the disk's file", paths_is_own_file(&file, &path));
    path = must_parse("hdd0:+opl/APPS/X/a.elf");
    check("own: a partition in another case", !paths_is_own_file(&file, &path));
    path = must_parse("hdd0:+OPL2/APPS/X/a.elf");
    check("own: another partition", !paths_is_own_file(&file, &path));
    file = must_parse("mc1:/SYS-CONF/FREEMCB.CNF");
    path = must_parse("mc1:/SYS-CONF/freemcb.cnf");
    check("own: a card's file in another case", !paths_is_own_file(&file, &path));
    path = must_parse("mc1:/SYS-CONF/FREEMCB.CNF");
    check("own: a card's file", paths_is_own_file(&file, &path));
    path = must_parse("mc0:/SYS-CONF/FREEMCB.CNF");
    check("own: another card", !paths_is_own_file(&file, &path));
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

    // The rules of the PATH commands alone don't touch Loadout Bay's own update: Loadout Bay's own file and settings, which
    // ask first there, an APA-Jail disk's other partitions, and OPL's partition unknown.
    reset();
    setup.bay = must_parse("hdd0:+MEDIA/loadout-bay.elf");
    setup.bay_known = 1;
    expect_save("hdd0:+MEDIA:pfs0:/loadout-bay.elf", 0);
    setup.bay = must_parse("mass0:/APPS/loadout-bay.elf");
    expect_save("mass:/APPS/loadout-bay.elf", 0);
    setup.bay = must_parse("hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf");
    expect_save("hdd0:+OPL:pfs0:APPS/Loadout-Bay/loadout-bay.elf", 0);
    reset();
    setup.apa_jail = 1;
    expect_save("hdd0:+MEDIA:pfs0:/loadout-bay.elf", 0);
    expect_save("hdd0:__commonpfs0:/loadout-bay.elf", 0);
    expect_save("hdd0:+OPL:pfs0:APPS/Loadout-Bay/loadout-bay.elf", 0);
    reset();
    setup.opl_unknown = 1;
    expect_save("hdd0:+MEDIA:pfs0:/loadout-bay.elf", 0);
    setup.opl_partition[0] = '\0';
    expect_save("hdd0:__commonpfs0:/loadout-bay.elf", 0);
    // But a Loadout Bay in a partition of the PS2's own system, every __ name but __common, is no longer saved over.
    reset();
    expect_save("hdd0:__newname:pfs0:/loadout-bay.elf", -EPERM);
    expect_save("hdd0:__Bay:pfs0:/loadout-bay.elf", -EPERM);
    expect_save("hdd0:__COMMON:pfs0:/loadout-bay.elf", -EPERM); // another partition than __common, to the disk's driver
    expect_save("hdd0:__common:pfs0:/loadout-bay.elf", 0);
    expect_save("hdd0:+MEDIA:pfs0:/loadout-bay.elf", 0);
    expect_save("hdd0:PP.APPS:pfs0:/loadout-bay.elf", -EPERM);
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
    expect_judged("mc0:/BOOT/POWEROFF%2CELF", GUARD_DELETE, GUARD_CONFIRM, "The PS2's start-up menu starts this file.");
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
    expect_judged("mass0:/RESCUE%C3%A9.ELF", GUARD_WRITE, GUARD_CONFIRM, "The PS2's start-up menu starts this file.");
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

// The path a command acts on: paths_spelling of text, parsed as a made name or an existing one.
static int spelled(const char *text, int made, enum paths_spell spell, struct guard_path *path)
{
    memset(path, 0, sizeof(*path));
    int parsed = paths_parse(text, made, path, NULL);
    return parsed == 0 ? paths_spelling(&setup, spell, path) : parsed;
}

// spelled's status, and when 0 the partition and inner the command acts on.
static void expect_spelling(const char *text, int made, enum paths_spell spell, int expected, const char *partition,
                            const char *inner)
{
    struct guard_path path;
    int got = spelled(text, made, spell, &path);
    if (got != expected
        || (expected == 0 && (strcmp(path.partition, partition) != 0 || strcmp(path.inner, inner) != 0)))
    {
        printf("FAIL spelling of %s (%d): %d, \"%s\" \"%s\", expected %d\n", text, (int)spell, got, path.partition,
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

    // So a change or a make of a name that is a settings file's only in another case, its folder's too, is refused, with an
    // escape or without: a write (or its commit), a rename's new name for FUNTUNA.CNF, and an old one.
    expect_spelling("mc0:/BOO%54/funtuna.cnf", 1, PATHS_SPELL_MAKE, -EINVAL, "", "");
    expect_spelling("mc0:/BOOT/funtun%61.cnf", 0, PATHS_SPELL_CHANGE, -EINVAL, "", "");
    expect_spelling("mc0:/BOOT/funtuna.cnf", 1, PATHS_SPELL_MAKE, -EINVAL, "", "");
    expect_spelling("mc0:/boot/FUNTUNA.CNF", 0, PATHS_SPELL_CHANGE, -EINVAL, "", "");
    expect_spelling("mc0:/boot/FUNTUNA.CNF", 1, PATHS_SPELL_MAKE, -EINVAL, "", "");
    expect_spelling("mc0:/boo%74/FUNTUNA.CNF", 1, PATHS_SPELL_MAKE, -EINVAL, "", "");
    // A file a launcher starts is another matter, as a Never place stays one for its name: a new file is made by the name
    // given, beside the launcher's, never in its place, in a folder of another case too, and is then changed by that name.
    expect_spelling("hdd0:+opl/APPS/OPL/opnps2ld.elf", 1, PATHS_SPELL_MAKE, 0, "+OPL", "APPS/OPL/opnps2ld.elf");
    expect_spelling("hdd0:+OPL/APPS/opl/OPNPS2LD.ELF", 1, PATHS_SPELL_MAKE, 0, "+OPL", "APPS/opl/OPNPS2LD.ELF");
    expect_spelling("hdd0:+OPL/apps/op%6C/opnps2ld.elf", 1, PATHS_SPELL_MAKE, 0, "+OPL", "apps/opl/opnps2ld.elf");
    expect_spelling("hdd0:+OPL/apps/opl/opnps2l%64.elf", 0, PATHS_SPELL_CHANGE, 0, "+OPL", "apps/opl/opnps2ld.elf");
    // A command that reads or changes what is there means the name it was given, never the launcher's file beside it, which
    // the disk and a card keep apart; but there no change of a settings file's name in another case, which the guard would
    // take for the settings file, Confirm even in this Never folder.
    expect_spelling("hdd0:+opl/APPS/OPL/opnps2ld.elf", 0, PATHS_SPELL_CHANGE, 0, "+OPL", "APPS/OPL/opnps2ld.elf");
    expect_spelling("hdd0:+OPL/APPS/OPL/opnps2ld.elf", 0, PATHS_SPELL_READ, 0, "+OPL", "APPS/OPL/opnps2ld.elf");
    expect_spelling("hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF", 0, PATHS_SPELL_CHANGE, 0, "+OPL", "APPS/OPL/OPNPS2LD.ELF");
    expect_spelling("mc0:/BOOT/funtuna.cnf", 0, PATHS_SPELL_CHANGE, -EINVAL, "", "");
    expect_spelling("mc0:/BOOT/funtuna.cnf", 0, PATHS_SPELL_READ, 0, "", "BOOT/funtuna.cnf");
    expect_spelling("mc0:/BOOT/FUNTUNA.CNF", 0, PATHS_SPELL_CHANGE, 0, "", "BOOT/FUNTUNA.CNF");
    // The stick's driver finds either, so a settings file there is changed by any case, and a rename's new name stays.
    add(setup.configs, &setup.config_count, "mass0:/FREEMCB.CNF");
    expect_spelling("mass0:/freemcb.cnf", 0, PATHS_SPELL_CHANGE, 0, "", "freemcb.cnf");
    expect_spelling("mass0:/freemcb.cnf", 1, PATHS_SPELL_MAKE, 0, "", "FREEMCB.CNF");
    add(setup.confirm, &setup.confirm_count, "mass0:/X/BOOT.ELF");
    strcpy(setup.confirm[setup.confirm_count - 1].inner, "It's/BOOT.ELF");
    expect_spelling("mass0:/It%27s/boot.elf", 1, PATHS_SPELL_MAKE, 0, "", "It's/BOOT.ELF");
    expect_spelling("mass0:/It%27s/boot.elf", 0, PATHS_SPELL_CHANGE, 0, "", "It's/boot.elf");
    // A launcher that names OPL's partition in another case: the partition keeps its own name all the same.
    add(setup.confirm, &setup.confirm_count, "hdd0:+opl/APPS/A/A.ELF");
    expect_spelling("hdd0:+OPL/APPS/A/A.ELF", 1, PATHS_SPELL_MAKE, 0, "+OPL", "APPS/A/A.ELF");
    add(setup.configs, &setup.config_count, "hdd0:+opl/APPS/A/A.CNF");
    expect_spelling("hdd0:+OPL/APPS/A/A.CNF", 0, PATHS_SPELL_CHANGE, 0, "+OPL", "APPS/A/A.CNF");
    expect_spelling("hdd0:+OPL/APPS/A/a.cnf", 0, PATHS_SPELL_CHANGE, -EINVAL, "", "");
    // Two settings files whose names differ only in case are each its own; Greek letters are matched as the guard does.
    add(setup.configs, &setup.config_count, "hdd0:+OPL/APPS/A/a.cnf");
    expect_spelling("hdd0:+OPL/APPS/A/a.cnf", 0, PATHS_SPELL_CHANGE, 0, "+OPL", "APPS/A/a.cnf");
    expect_spelling("hdd0:+OPL/APPS/A/A.CNF", 1, PATHS_SPELL_MAKE, 0, "+OPL", "APPS/A/A.CNF");
    expect_spelling("hdd0:+OPL/APPS/A/A.cnf", 1, PATHS_SPELL_MAKE, -EINVAL, "", "");
    add(setup.configs, &setup.config_count, "hdd0:__common/X/A.CNF");
    strcpy(setup.configs[setup.config_count - 1].inner, "\xCE\x91/A.CNF");
    expect_spelling("hdd0:__common/%CE%B1/A.CNF", 1, PATHS_SPELL_MAKE, -EINVAL, "", "");
    // Another partition than the settings file's, whose name differs in case.
    expect_spelling("hdd0:__COMMON/%CE%91/A.CNF", 1, PATHS_SPELL_MAKE, -EINVAL, "", "");
    expect_spelling("hdd0:+OPL/APPS/A/%41.ELF", 0, PATHS_SPELL_CHANGE, 0, "+OPL", "APPS/A/A.ELF");
    // An escaped path of the file's own bytes, or of no launcher's file, is taken as it is.
    expect_spelling("mc0:/BOO%54/FUNTUNA.CNF", 1, PATHS_SPELL_MAKE, 0, "", "BOOT/FUNTUNA.CNF");
    expect_spelling("mc0:/BOO%54/new.bin", 1, PATHS_SPELL_MAKE, 0, "", "BOOT/new.bin");
    expect_spelling("mc0:/SAVE/A%23B", 0, PATHS_SPELL_CHANGE, 0, "", "SAVE/A#B");
    expect_spelling("mc0:/BOOT/a%23b", 0, PATHS_SPELL_CHANGE, 0, "", "BOOT/a#b");
    // Reading through an escaped path takes its bytes, whatever the guard would match: it changes nothing.
    expect_spelling("mc0:/BOO%54/funtuna.cnf", 0, PATHS_SPELL_READ, 0, "", "BOOT/funtuna.cnf");

    // OPL's partition always takes its own name, escaped or not, so no partition of that name in another case is used
    // as OPL's.
    expect_spelling("hdd0:+op%6C/APPS/x", 1, PATHS_SPELL_MAKE, 0, "+OPL", "APPS/x");
    expect_spelling("hdd0:+op%6C/APPS/x", 0, PATHS_SPELL_READ, 0, "+OPL", "APPS/x");
    expect_spelling("hdd0:+opl/APPS/x", 1, PATHS_SPELL_MAKE, 0, "+OPL", "APPS/x");
    expect_spelling("hdd0:+OPL/APPS/A%23B", 0, PATHS_SPELL_CHANGE, 0, "+OPL", "APPS/A#B");
    expect_spelling("hdd0:+OPL2/APPS/A%23B", 0, PATHS_SPELL_CHANGE, 0, "+OPL2", "APPS/A#B");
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
    return paths_tree_start(&setup, text, &path, io, kind, kind == 1 ? fake[i].size : 0, i >= 0 && fake[i].marked, into);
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

// A count judges each place as a delete takes it along: a start file on the stick there already is left as it is.
#define STICK_NEVER "The PS2 can start from this file on a USB stick, so Loadout leaves it as it is."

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

    // A blank card, never formatted: its first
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
// The look goes through the fake file system's listings (paths_exact_names), as paths.c's exact_names does, when set.
static int step_exact_lists;
// The USB stick: whether it is there now, whether it was as the setup was found, and how often it was looked at.
static int step_stick_in;
static int step_setup_stick;
static int step_stick_looks;
// Its mark (LOADOUT_FATFS_MARK): the connection's sign, the mark its driver gives now, a status its look answers instead, how
// often it was looked at, and the detect after which another stick is put in (-1 none).
static struct paths_stick step_stick;
// PLACE_SPACE's count cut short, kept between connections.
static struct paths_count step_count;
static struct paths_mark step_mark_now;
static int step_mark_status;
static int step_marks;
static int step_swap_stick_after_detect;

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
    step_exact_lists = 0;
    step_stick_in = 1;
    step_setup_stick = 0;
    step_stick_looks = 0;
    paths_stick_forget(&step_stick);
    paths_count_drop(&step_count);
    step_mark_now.clusters = 1953124;
    step_mark_now.cluster = 8192;
    step_mark_now.serial = 0x5A3C1E07u;
    step_mark_status = 0;
    step_marks = 0;
    step_swap_stick_after_detect = -1;
}

static int step_stick_there(void)
{
    step_stick_looks++;
    return step_stick_in;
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
    if (step_swap_stick_after_detect == step_detects)
        step_mark_now.serial++;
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
    if (step_exact_lists)
    {
        int status = paths_exact_names(&fake_fs, text, path, last);
        fake_end();
        return status;
    }
    return step_exact_status;
}

// The stick's mark as its driver gives it: none without a stick, or the scripted failure.
static int step_mark(struct paths_mark *mark)
{
    step_marks++;
    if (!step_stick_in)
        return -ENODEV;
    if (step_mark_status < 0)
        return step_mark_status;
    *mark = step_mark_now;
    return 0;
}

// A count PLACE_SPACE left cut short (paths_stick_count), of the stick with this mark.
static void count_keep(struct paths_count *count, const struct paths_mark *mark)
{
    count->kept = 1;
    count->mark = *mark;
    count->since = 41;
    count->done = 8192;
    count->free = 100;
}

static int step_setup(void);
static const struct paths_steps steps = {step_ready,  step_busy,  step_setup, step_look,   step_detect,
                                         step_exact,  step_mark,  &step_stick, &step_count};

// As paths.c's ensure_setup: kept while paths_setup_kept says so, else found, with a look at the stick first.
static int step_setup(void)
{
    if (paths_setup_kept(step_known, step_setup_stick, step_stick_there))
        return 0;
    step_setup_stick = step_stick_there();
    int status = paths_find_setup(&steps, &step_cards);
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

// A setup found before the USB stick appeared (its drivers load last, a moment before Loadout Bay's network comes up) is
// found again once the stick is there, so its launchers' files count; one found with the stick, or while there is still
// none, is kept.
static void test_setup_stick(void)
{
    steps_reset();
    check("not known: found", !paths_setup_kept(0, 1, step_stick_there));
    check("found with the stick: kept", paths_setup_kept(1, 1, step_stick_there));
    check("the stick isn't looked at for a setup found with it", step_stick_looks == 0);
    check("found without the stick, which is there now: found again", !paths_setup_kept(1, 0, step_stick_there));
    step_stick_in = 0;
    check("found without the stick, still none: kept", paths_setup_kept(1, 0, step_stick_there));

    // A Connect in Loadout Bay's first seconds.
    steps_reset();
    step_stick_in = 0;
    expect_status("the first command, no stick yet", find_device("mc0:/SAVE/x", 1), 0);
    expect_status("the next, still none", find_device("hdd0:+OPL/x", 1), 0);
    check("the setup is kept while there is no stick", step_detects == 1);
    step_stick_in = 1;
    // A stick where there was none at the connection's first look is another stick (paths_stick_swapped): read, but changed
    // only in the next connection.
    expect_status("a change on the stick once it has appeared", find_device("mass0:/x", 1), -ESTALE);
    check("the setup is found again, with the stick", step_detects == 2);
    expect_status("the next command", find_device("mc0:/SAVE/y", 1), 0);
    expect_status("a read on the stick", find_device("mass0:/y", 0), 0);
    expect_status("and a change there", find_device("mass0:/y", 1), -ESTALE);
    check("then kept", step_detects == 2);

    // A card swapped before the setup is found again keeps its sign.
    steps_reset();
    step_stick_in = 0;
    expect_status("a change on card 2, no stick yet", find_device("mc1:/SAVE/x", 1), 0);
    step_news[0] = 1;
    step_stick_in = 1;
    expect_status("the stick appears, card 1 was swapped meanwhile", find_device("mass0:/x", 0), 0);
    check("found again", step_detects == 2);
    expect_status("a change on the swapped card", find_device("mc0:/SAVE/x", 1), -ESTALE);
    expect_status("a change on the other", find_device("mc1:/SAVE/x", 1), 0);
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

    // The spelling comes last: a launcher's settings file named in another case is that file on the stick, by the name
    // given, and made in its own; on a card a change or a write of it is refused, and a read reads the name given.
    add(setup.configs, &setup.config_count, "mass0:/FREEMCB.CNF");
    expect_status("a change in another case", paths_prepare(&steps, &step_cards, &setup, "mass0:/freemcb.cnf", PATHS_EXISTING, 1,
                                                            &path, &exact),
                  0);
    check("by the name given", strcmp(path.inner, "freemcb.cnf") == 0 && step_exacts == 4);
    expect_status("a write in another case", paths_prepare(&steps, &step_cards, &setup, "mass0:/freemcb.cnf", PATHS_MADE, 1,
                                                           &path, NULL),
                  0);
    check("in the file's own spelling", strcmp(path.inner, "FREEMCB.CNF") == 0);
    add(setup.configs, &setup.config_count, "mc0:/SYS-CONF/FREEMCB.CNF");
    expect_status("a card's change in another case", paths_prepare(&steps, &step_cards, &setup, "mc0:/SYS-CONF/freemcb.cnf",
                                                                   PATHS_EXISTING, 1, &path, NULL),
                  -EINVAL);
    expect_status("a card's write in another case", paths_prepare(&steps, &step_cards, &setup, "mc0:/SYS-CONF/freemcb.cnf",
                                                                  PATHS_MADE, 1, &path, NULL),
                  -EINVAL);
    expect_status("a card's read in another case", paths_prepare(&steps, &step_cards, &setup, "mc0:/SYS-CONF/freemcb.cnf",
                                                                 PATHS_EXISTING, 0, &path, NULL),
                  0);
    check("of the name given", strcmp(path.inner, "SYS-CONF/freemcb.cnf") == 0);

    // The same by an escaped name, as a new folder or a new card file, and on the card in slot 2.
    expect_status("an escaped read in another case", paths_prepare(&steps, &step_cards, &setup, "mc0:/SYS-CONF/freemc%62.cnf",
                                                                   PATHS_EXISTING, 0, &path, NULL),
                  0);
    expect_status("an escaped change in another case", paths_prepare(&steps, &step_cards, &setup,
                                                                     "mc0:/SYS-CONF/freemc%62.cnf", PATHS_EXISTING, 1, &path,
                                                                     NULL),
                  -EINVAL);
    expect_status("one whose last name the command looks up", paths_prepare(&steps, &step_cards, &setup,
                                                                            "mc0:/SYS-CONF/freemc%62.cnf", PATHS_EXISTING, 1,
                                                                            &path, &exact),
                  -EINVAL);
    expect_status("a new card file in another case", paths_prepare(&steps, &step_cards, &setup, "mc0:/SYS-CONF/freemcb.cnf",
                                                                   PATHS_MADE_ON_CARD, 1, &path, NULL),
                  -EINVAL);
    add(setup.configs, &setup.config_count, "mc1:/BOOT/FUNTUNA.CNF");
    expect_status("a make on card 2 in another case", paths_prepare(&steps, &step_cards, &setup, "mc1:/BOOT/funtuna.cnf",
                                                                    PATHS_MADE, 1, &path, NULL),
                  -EINVAL);
    expect_status("a change on card 2 in another case", paths_prepare(&steps, &step_cards, &setup, "mc1:/BOOT/funtuna.cnf",
                                                                      PATHS_EXISTING, 1, &path, NULL),
                  -EINVAL);

    // A file a launcher starts, in another case on the hard disk: the guard's question stays.
    char reason[GUARD_REASON_MAX] = "";
    add(setup.confirm, &setup.confirm_count, "hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF");
    expect_status("a launched file in another case", paths_prepare(&steps, &step_cards, &setup,
                                                                   "hdd0:+OPL/APPS/OPL/opnps2ld.elf", PATHS_EXISTING, 1,
                                                                   &path, NULL),
                  0);
    static const enum guard_op ops[] = {GUARD_WRITE, GUARD_DELETE, GUARD_RENAME_FROM, GUARD_RENAME_TO};
    for (size_t i = 0; i < sizeof(ops) / sizeof(ops[0]); i++)
        check("still asks, whatever the change", paths_classify(&setup, &path, ops[i], reason) == GUARD_CONFIRM);
}

// A look that fails, and the stick's driver's, which finds a name in any case.
static int failing_kind(const char *path, u32 *size)
{
    (void)path;
    (void)size;
    return -EIO;
}

static int any_case_kind(const char *path, u32 *size)
{
    for (int i = 0; i < fake_count; i++)
    {
        if (strcasecmp(fake[i].path, path) == 0)
            return fake_kind(fake[i].path, size);
    }
    return 0;
}

// PFS's rename: a file that has the new name goes first, and nothing says so.
static int pfs_rename(const char *from, const char *to)
{
    if (fake_has(to))
        fake_drop(fake_find(to));
    return fake_rename(from, to);
}

// PATH_RENAME once judged and asked: of the entry at from, to to, on a device's own calls.
static int rename_found(const struct paths_fs *fs, const char *from_text, const char *to_text)
{
    struct guard_path from = must_parse(from_text);
    struct guard_path to = must_parse(to_text);
    char from_io[300];
    char to_io[300];
    u32 size = 0;
    paths_io(&from, "", from_io, sizeof(from_io));
    paths_io(&to, "", to_io, sizeof(to_io));
    return paths_rename_found(fs, &from, &to, from_io, to_io, fs->kind(from_io, &size));
}

// A rename that changes only the case of a name: on the hard disk, whose names differ by it, a name that is taken is
// refused, as PFS would delete the file that has it; on the stick, where it is the file itself, it is made.
static void test_rename_case(void)
{
    struct paths_fs pfs = fake_fs;
    pfs.rename = pfs_rename;
    pfs.cluster = NULL;
    fake_reset();
    fake_add("pfs0:/A", 1);
    fake_add_file("pfs0:/A/boot.elf", 10, 1);
    fake_add_file("pfs0:/A/BOOT.ELF", 20, 2);
    fake_add("pfs0:/A/save", 1);
    fake_add("pfs0:/A/SAVE", 1);
    int changes = fake_changes;
    expect_status("the disk: taken in the other case", rename_found(&pfs, "hdd0:+OPL/A/boot.elf", "hdd0:+OPL/A/BOOT.ELF"), -EEXIST);
    expect_status("the disk: a folder too", rename_found(&pfs, "hdd0:+OPL/A/save", "hdd0:+OPL/A/SAVE"), -EEXIST);
    check("the disk: both files stay", fake_changes == changes && fake_tag("pfs0:/A/boot.elf") == 1
                                           && fake_tag("pfs0:/A/BOOT.ELF") == 2 && fake_has("pfs0:/A/save"));
    expect_status("the disk: a free name in the other case", rename_found(&pfs, "hdd0:+OPL/A/boot.elf", "hdd0:+OPL/A/Boot.elf"), 0);
    check("the disk: renamed", fake_tag("pfs0:/A/Boot.elf") == 1 && !fake_has("pfs0:/A/boot.elf")
                                   && fake_tag("pfs0:/A/BOOT.ELF") == 2);
    expect_status("the disk: any taken name", rename_found(&pfs, "hdd0:+OPL/A/Boot.elf", "hdd0:+OPL/A/save"), -EEXIST);
    changes = fake_changes;
    expect_status("the disk: its own name", rename_found(&pfs, "hdd0:+OPL/A/Boot.elf", "hdd0:+OPL/A/Boot.elf"), 0);
    check("the disk: nothing done for it", fake_changes == changes);
    struct paths_fs failing = pfs;
    failing.kind = failing_kind;
    struct guard_path from = must_parse("hdd0:+OPL/A/Boot.elf");
    struct guard_path to = must_parse("hdd0:+OPL/A/BOOT.ELF");
    expect_status("the disk: a look that fails", paths_rename_found(&failing, &from, &to, "pfs0:/A/Boot.elf", "pfs0:/A/BOOT.ELF", 1), -EIO);
    check("the disk: nothing done then", fake_changes == changes);

    // The stick's driver finds the file by either name, so its look would find the file itself.
    fake_reset();
    fake_add("mass0:/A", 1);
    fake_add_file("mass0:/A/boot.elf", 10, 1);
    struct paths_fs stick = fake_fs;
    stick.kind = any_case_kind;
    expect_status("the stick: its own name in the other case", rename_found(&stick, "mass0:/A/boot.elf", "mass0:/A/BOOT.ELF"), 0);
    check("the stick: renamed", fake_tag("mass0:/A/BOOT.ELF") == 1 && !fake_has("mass0:/A/boot.elf"));
    fake_add_file("mass0:/A/OTHER", 10, 3);
    expect_status("the stick: another file's name", rename_found(&stick, "mass0:/A/BOOT.ELF", "mass0:/A/other"), -EEXIST);

    // A card copies, and its names differ by case.
    fake_reset();
    fake_free = 1 << 20;
    fake_add("mc0:/", 1);
    fake_add_file("mc0:/a", 10, 1);
    fake_add_file("mc0:/A", 10, 2);
    expect_status("a card: taken in the other case", rename_found(&fake_card, "mc0:/a", "mc0:/A"), -EEXIST);
    expect_status("a card: a free name in the other case", rename_found(&fake_card, "mc0:/A", "mc0:/B"), 0);
    expect_status("a card: free now", rename_found(&fake_card, "mc0:/a", "mc0:/A"), 0);
    check("a card: renamed", fake_tag("mc0:/A") == 1 && fake_tag("mc0:/B") == 2 && !fake_has("mc0:/a"));
    fake_reset();
}

// PATH_WRITE of 10 bytes and its PATH_COMMIT at text, once judged and asked, on the device's own calls: the first
// failure, or 0.
static int write_whole(const struct paths_fs *fs, const char *text)
{
    static const u8 data[10];
    struct guard_path path;
    char io[300];
    char part[300];
    int status = spelled(text, PATHS_MADE, PATHS_SPELL_MAKE, &path);
    status = status < 0 ? status : paths_io(&path, "", io, sizeof(io));
    status = status < 0 ? status : paths_io(&path, PATHS_PART, part, sizeof(part));
    status = status < 0 ? status : paths_write_part(fs, part, 0, data, sizeof(data), 0);
    status = status < 0 ? status : paths_commit_ready(fs, part, sizeof(data), 1);
    return status < 0 ? status : paths_commit_part(fs, io, part);
}

// The size PATH_READ finds at text, or -1.
static long size_read(const char *text)
{
    struct guard_path path;
    char io[300];
    int status = spelled(text, PATHS_EXISTING, PATHS_SPELL_READ, &path);
    status = status < 0 ? status : paths_io(&path, "", io, sizeof(io));
    return status < 0 ? -1 : fake_size(io);
}

// A write of a name beside a launcher's file in another case: where the place tells cases apart it is the file named,
// there or new, and the launcher's stays with no .bak; on the stick it is the launcher's file, which its .bak keeps.
static void test_write_case(void)
{
    reset();
    fake_reset();
    fake_free = 1 << 20;
    add(setup.confirm, &setup.confirm_count, "hdd0:+OPL/APPS/OPL/BOOT.ELF");
    add(setup.confirm, &setup.confirm_count, "mc0:/APPS/ULE.ELF");
    add(setup.confirm, &setup.confirm_count, "mass0:/APPS/BOOT.ELF");
    add(setup.configs, &setup.config_count, "mc0:/BOOT/FUNTUNA.CNF");

    fake_add("pfs0:/APPS", 1);
    fake_add("pfs0:/APPS/OPL", 1);
    fake_add_file("pfs0:/APPS/OPL/BOOT.ELF", 20, 1);
    expect_status("the disk: a new name", write_whole(&fake_fs, "hdd0:+OPL/APPS/OPL/boot.elf"), 0);
    check("the disk: beside the launcher's", fake_tag("pfs0:/APPS/OPL/BOOT.ELF") == 1 && !fake_has("pfs0:/APPS/OPL/BOOT.ELF.bak")
                                                 && !fake_has("pfs0:/APPS/OPL/boot.elf.bak"));
    check("the disk: read back under its name", size_read("hdd0:+OPL/APPS/OPL/boot.elf") == 10);
    expect_status("the disk: written again", write_whole(&fake_fs, "hdd0:+OPL/APPS/OPL/boot.elf"), 0);
    check("the disk: its own .bak", fake_has("pfs0:/APPS/OPL/boot.elf.bak") && fake_tag("pfs0:/APPS/OPL/BOOT.ELF") == 1);
    fake_add("pfs0:/APPS/opl", 1);
    expect_status("the disk: a folder in another case", write_whole(&fake_fs, "hdd0:+OPL/APPS/opl/BOOT.ELF"), 0);
    check("the disk: in that folder", size_read("hdd0:+OPL/APPS/opl/BOOT.ELF") == 10 && fake_tag("pfs0:/APPS/OPL/BOOT.ELF") == 1
                                          && !fake_has("pfs0:/APPS/OPL/BOOT.ELF.bak"));
    expect_status("the disk: the launcher's own name", write_whole(&fake_fs, "hdd0:+OPL/APPS/OPL/BOOT.ELF"), 0);
    check("the disk: replaced, the old one kept", fake_size("pfs0:/APPS/OPL/BOOT.ELF") == 10
                                                      && fake_tag("pfs0:/APPS/OPL/BOOT.ELF.bak") == 1);

    fake_add("mc0:/", 1);
    fake_add("mc0:/APPS", 1);
    fake_add_file("mc0:/APPS/ULE.ELF", 20, 2);
    expect_status("a card: a new name", write_whole(&fake_card, "mc0:/APPS/ule.elf"), 0);
    check("a card: beside the launcher's", fake_tag("mc0:/APPS/ULE.ELF") == 2 && !fake_has("mc0:/APPS/ULE.ELF.bak"));
    check("a card: read back under its name", size_read("mc0:/APPS/ule.elf") == 10);
    int changes = fake_changes;
    expect_status("a card: a settings file's name", write_whole(&fake_card, "mc0:/BOOT/funtuna.cnf"), -EINVAL);
    check("a card: nothing changed", fake_changes == changes && !fake_has("mc0:/BOOT/FUNTUNA.CNF.part"));

    fake_fold = 1;
    fake_add("mass0:/APPS", 1);
    fake_add_file("mass0:/APPS/BOOT.ELF", 20, 3);
    expect_status("the stick: the launcher's file", write_whole(&fake_fs, "mass0:/APPS/boot.elf"), 0);
    check("the stick: replaced in its own name, the old one kept",
          fake_size("mass0:/APPS/BOOT.ELF") == 10 && fake_tag("mass0:/APPS/BOOT.ELF.bak") == 3);
    check("the stick: read back under the name given", size_read("mass0:/APPS/boot.elf") == 10);
    fake_reset();
    reset();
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

// --- Progress for Loadout Bay's watchdog ---

// A walk's progress since the counters were set to 0: a stamp for each entry it asked for, at least least of them.
static void expect_stamped(const char *name, int least)
{
    char text[200];
    snprintf(text, sizeof(text), "%s stamps its progress at each step: %d stamps for %d entries asked", name, fake_progress,
             fake_entries);
    check(text, fake_entries >= least && fake_progress == fake_entries);
}

static void count_from_now(void)
{
    fake_entries = 0;
    fake_progress = 0;
}

// The watchdog of a copy ELF_RUN started times a request's progress, not its length (upgrade.h): a walk that may pass
// 10 minutes on a folder of many files or a slow stick stamps it at each step, so only a driver call that never returns
// goes 10 minutes without one. Each step asks for one entry.
static void test_walk_stamps(void)
{
    // PATH_DELETE of a folder: judging everything in it, then deleting it.
    enum guard_class class = GUARD_FREE;
    char reason[GUARD_REASON_MAX] = "";
    reset();
    make_free_app();
    count_from_now();
    paths_walk_classify(&fake_fs, &setup, "pfs0:/APPS/X", "hdd0:+OPL/APPS/X", NULL, GUARD_DELETE, &class, reason);
    expect_stamped("a folder's delete, judged", 7);
    count_from_now();
    expect_status("a folder's delete", paths_walk_delete(&fake_fs, &setup, "pfs0:/APPS/X", "hdd0:+OPL/APPS/X", 0), 0);
    expect_stamped("a folder's delete", 7);

    // One that keeps a launcher's file as its .bak, looking through its folder again from the start after the rename.
    reset();
    add(setup.confirm, &setup.confirm_count, "hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF");
    make_launcher_app();
    count_from_now();
    expect_status("a delete that keeps a launcher's file",
                  paths_walk_delete(&fake_fs, &setup, "pfs0:/APPS/OPL", "hdd0:+OPL/APPS/OPL", 1), 1);
    expect_stamped("a delete that keeps a launcher's file", 8);

    // PATH_RENAME of a folder, judged at both ends.
    reset();
    make_free_app();
    class = GUARD_FREE;
    count_from_now();
    paths_walk_classify(&fake_fs, &setup, "pfs0:/APPS/X", "hdd0:+OPL/APPS/X", "hdd0:+OPL/APPS/Z", GUARD_RENAME_FROM, &class,
                        reason);
    expect_stamped("a folder's rename, judged", 7);

    // PATH_TREE's count, whole and paused after each place.
    reset();
    make_tree();
    start_tree("mass0:/", &whole);
    count_from_now();
    expect_status("a count", paths_tree_walk(&fake_fs, &setup, &whole, NULL, NULL), 0);
    expect_stamped("a count", 8);
    start_tree("mass0:/", &tree);
    pause_every = 1;
    count_from_now();
    for (int i = 0; i < 100 && !tree.done; i++)
    {
        paths_tree_walk(&fake_fs, &setup, &tree, pause_after, NULL);
    }

    pause_every = 0;
    expect_stamped("a count paused after each place", 8);

    // CARD_FORMAT's look through the card, its folders too.
    make_save_card();
    count_from_now();
    expect_format("a card's format, looked through", 1, 0, 0);
    expect_stamped("a card's format, looked through", 2);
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
    fake_free = 0;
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
    expect_judged("mc1:/APPS/OPNPS2LD.ELF%20", GUARD_WRITE, GUARD_CONFIRM, "The PS2's start-up menu starts this file.");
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
    expect_spelling("mc0:/SYS-CONF/FREEMCB.CNF.", 0, PATHS_SPELL_CHANGE, 0, "", "SYS-CONF/FREEMCB.CNF.");
    expect_spelling("mc0:/SYS-CONF/freemcb.cnf%2E", 0, PATHS_SPELL_CHANGE, 0, "", "SYS-CONF/freemcb.cnf.");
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
    expect_judged("mc0:/APPS/ULE.", GUARD_WRITE, GUARD_CONFIRM, "The PS2's start-up menu starts this file.");
    expect_judged("mc0:/APPS/ULE%2E", GUARD_DELETE, GUARD_CONFIRM, "The PS2's start-up menu starts this file.");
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

// Names with a ':' inside, as games make them: a memory card's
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
    check("the driver's reason", strcmp(reason, "FreeMcBoot needs this file to start the PS2.") == 0);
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
// or another tool's has, and MCMAN takes it for a file.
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

// A partition named with a space before it, raw or %20: the disk's driver skips the spaces (hdd_fio.c, fioGetInput), so
// hdd0: __system is __system. Every protected place reached so is refused as a path, and a folder walk
// that meets one judges it as the driver reads it.
static void test_leading_space(void)
{
    reset();
    setup.bay = must_parse("hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf");
    setup.bay_known = 1;
    add(setup.configs, &setup.config_count, "hdd0:__sysconf/FMCB/FREEHDB.CNF");
    add(setup.confirm, &setup.confirm_count, "hdd0:+MEDIA/APPS/run.elf");
    add(setup.never, &setup.never_count, "hdd0:+MEDIA/DRV/x.irx");

    static const struct
    {
        const char *place;
        enum guard_class class; // its class without the space, which shows the setup above is the one meant
    } places[] = {
        {"__system/osd/osdmain.elf", GUARD_NEVER},
        {"__sysconf/FMCB/FREEHDB.CNF", GUARD_CONFIRM},
        {"__sysconf/FMCB/OTHER.CNF", GUARD_NEVER},
        {"__common/OPL/conf_hdd.cfg", GUARD_NEVER},
        {"+OPL/APPS/Loadout-Bay/loadout-bay.elf", GUARD_NEVER},
        {"+OPL/APPS/Loadout-Bay/loadout-bay.cfg", GUARD_NEVER},
        {"+MEDIA/DRV/x.irx", GUARD_NEVER},
        {"+MEDIA/APPS/run.elf", GUARD_CONFIRM},
        {"PP.FHDB.APPS/x", GUARD_NEVER},
        {"__net/x", GUARD_NEVER},
    };
    static const char *const before[] = {" ", "  ", "%20", "%20%20", " %20"};
    static const int made[] = {PATHS_EXISTING, PATHS_MADE, PATHS_MADE_ON_CARD};
    char reason[GUARD_REASON_MAX];
    for (size_t p = 0; p < sizeof(places) / sizeof(places[0]); p++)
    {
        char text[GUARD_PATH_MAX + 1];
        struct guard_path path;
        snprintf(text, sizeof(text), "hdd0:%s", places[p].place);
        path = must_parse(text);
        enum guard_class plain = paths_write_class(&setup, &path, reason);
        if (plain != places[p].class)
        {
            printf("FAIL write %s: class %d, expected %d\n", text, (int)plain, (int)places[p].class);
            failures++;
        }

        for (size_t b = 0; b < sizeof(before) / sizeof(before[0]); b++)
            for (size_t m = 0; m < sizeof(made) / sizeof(made[0]); m++)
            {
                snprintf(text, sizeof(text), "hdd0:%s%s", before[b], places[p].place);
                memset(&path, 0, sizeof(path));
                int parsed = paths_parse(text, made[m], &path, NULL);
                if (parsed != -EINVAL)
                {
                    int keep = 0;
                    printf("FAIL %s (made %d): parsed %d as partition [%s], write class %d, delete class %d\n", text,
                           made[m], parsed, path.partition, (int)paths_write_class(&setup, &path, reason),
                           (int)paths_delete_class(&setup, &path, &keep, reason));
                    failures++;
                }
            }
    }

    // A folder walk's place, which goes by its bytes, is judged as the driver reads the partition.
    expect_walk_class("hdd0: __system/osd/osdmain.elf", GUARD_DELETE, GUARD_NEVER);
    expect_walk_class("hdd0:  __common/OPL/conf_hdd.cfg", GUARD_WRITE, GUARD_NEVER);
    expect_walk_class("hdd0: +MEDIA/DRV/x.irx", GUARD_DELETE, GUARD_NEVER);
}

// --- The stick's own FAT driver (third_party/ps2sdk-bdmfs-fatfs) ---

// PATH_LIST's folder, through paths_list_fill: two entries, then list_ends (0 for the folder's end, or an error).
static int list_given;
static int list_ends;

static int list_next(void *context, char *name, size_t name_size, int *is_folder, u64 *size, u32 *modified)
{
    (void)context;
    if (list_given == 2)
        return list_ends;
    snprintf(name, name_size, "F%d", list_given++);
    *is_folder = 0;
    *size = 10;
    *modified = 0;
    return 1;
}

// A listing that fails part-way: the stick's driver now tells a read error in a folder, where ps2sdk's gave the folder's
// end. Each command gives the error, never what it read before it as the folder's whole; a folder's PATH_DELETE judges
// everything in the folder before it deletes anything, so nothing is deleted.
static void test_listings_cut(void)
{
    enum guard_class class = GUARD_FREE;
    char reason[GUARD_REASON_MAX] = "";
    reset();
    make_free_app();
    fake_cut_listings = 1;
    expect_status("a folder's delete judged on a listing cut short",
                  paths_walk_classify(&fake_fs, &setup, "pfs0:/APPS/X", "hdd0:+OPL/APPS/X", NULL, GUARD_DELETE, &class,
                                      reason),
                  -EIO);
    check("a listing cut short deletes nothing", fake_changes == 0);
    // Cut in a folder inside, below entries already judged.
    reset();
    make_free_app();
    fake_failing_folder = "pfs0:/APPS/X/lang";
    class = GUARD_FREE;
    expect_status("a folder inside whose listing fails",
                  paths_walk_classify(&fake_fs, &setup, "pfs0:/APPS/X", "hdd0:+OPL/APPS/X", NULL, GUARD_DELETE, &class,
                                      reason),
                  -EIO);
    check("nothing deleted for it", fake_changes == 0);

    // PATH_TREE's count.
    reset();
    make_tree();
    fake_cut_listings = 1;
    start_tree("mass0:/APPS", &tree);
    expect_status("a count on a listing cut short", paths_tree_walk(&fake_fs, &setup, &tree, NULL, NULL), -EIO);
    check("a count cut short isn't done, nor goes on", !tree.done && !tree.open);

    // PATH_LIST's page.
    static u8 out[PATHS_LIST_PAGE * PATHS_ENTRY_BYTES];
    u32 total = 0;
    u32 count = 0;
    list_given = 0;
    list_ends = -EIO;
    expect_status("PATH_LIST on a listing cut short", paths_list_fill(list_next, NULL, 0, 0, out, &total, &count), -EIO);
    list_given = 0;
    list_ends = 0;
    total = 0;
    count = 0;
    expect_status("PATH_LIST's whole listing", paths_list_fill(list_next, NULL, 0, 0, out, &total, &count), 0);
    check("its two entries", total == 2 && count == 2 && strcmp((const char *)out + PATHS_ENTRY_BYTES, "F1") == 0);
    fake_reset();
}

// A rename on the stick cut between FatFs's two writes leaves both names on one cluster chain: deleting
// either name frees the other's clusters. The same name with or without .part or .bak sharing its first cluster is -EBUSY,
// and nothing is deleted, wherever a command would delete one of them.
static void test_twins(void)
{
    static const u8 data[100];
    reset();
    fake_reset();
    fake_add("mass0:/", 1);
    fake_add("mass0:/APPS", 1);
    fake_add_file("mass0:/APPS/BOOT.ELF", 1000, 1);
    fake_add_file("mass0:/APPS/BOOT.ELF.bak", 1000, 1);
    fake_add_file("mass0:/APPS/BOOT.ELF.part", 900, 2);
    fake_add_file("mass0:/APPS/notes.txt", 0, 3);
    fake_add_file("mass0:/APPS/notes.txt.bak", 0, 3);
    expect_status("a file, its .bak and its .part on chains of their own", paths_twin_busy(&fake_fs, "mass0:/APPS/BOOT.ELF"),
                  0);
    expect_status("a .bak on its own", paths_twin_busy(&fake_fs, "mass0:/APPS/BOOT.ELF.bak"), 0);
    expect_status("a .part on its own", paths_twin_busy(&fake_fs, "mass0:/APPS/BOOT.ELF.part"), 0);
    expect_status("files of 0 bytes have no chain", paths_twin_busy(&fake_fs, "mass0:/APPS/notes.txt"), 0);
    expect_status("a file with no twin", paths_twin_busy(&fake_fs, "mass0:/APPS/notes.txt.bak"), 0);
    check("the twins were looked at", fake_cluster_asks > 0);
    // A twin that can't be looked at: its error, as a delete can't be sure then.
    fake_failing_folder = "mass0:/APPS/BOOT.ELF.bak";
    expect_status("a twin that can't be looked at", paths_twin_busy(&fake_fs, "mass0:/APPS/BOOT.ELF"), -EIO);
    fake_failing_folder = NULL;
    // A name with only its .part on its chain.
    fake_add_file("mass0:/APPS/GAME.ELF", 500, 5);
    fake_add_file("mass0:/APPS/GAME.ELF.part", 500, 5);
    fake_same_chain("mass0:/APPS/GAME.ELF.part", "mass0:/APPS/GAME.ELF");
    expect_status("the name on its .part's chain", paths_twin_busy(&fake_fs, "mass0:/APPS/GAME.ELF"), -EBUSY);

    fake_same_chain("mass0:/APPS/BOOT.ELF.bak", "mass0:/APPS/BOOT.ELF");
    expect_status("the name on its .bak's chain", paths_twin_busy(&fake_fs, "mass0:/APPS/BOOT.ELF"), -EBUSY);
    expect_status("the .bak on its name's chain", paths_twin_busy(&fake_fs, "mass0:/APPS/BOOT.ELF.bak"), -EBUSY);
    expect_status("the .part on a chain of its own", paths_twin_busy(&fake_fs, "mass0:/APPS/BOOT.ELF.part"), 0);
    // Each command that would delete one of them refuses, and nothing changes: PATH_DELETE's keep as .bak (and a folder's
    // delete keeping a launcher's file), which deletes the older .bak first; PATH_COMMIT's replace, the same.
    expect_status("a keep as .bak", paths_keep_as_backup(&fake_fs, "mass0:/APPS/BOOT.ELF"), -EBUSY);
    expect_status("a replace", paths_replace(&fake_fs, "mass0:/APPS/BOOT.ELF", "mass0:/APPS/BOOT.ELF.part"), -EBUSY);
    check("nothing deleted or renamed", fake_changes == 0 && fake_tag("mass0:/APPS/BOOT.ELF") == 1
                                            && fake_tag("mass0:/APPS/BOOT.ELF.bak") == 1);

    // A commit's last rename cut: the .part and the name on one chain. PATH_WRITE's first chunk deletes an older .part.
    fake_same_chain("mass0:/APPS/BOOT.ELF.part", "mass0:/APPS/BOOT.ELF");
    expect_status("the .part on its name's chain", paths_twin_busy(&fake_fs, "mass0:/APPS/BOOT.ELF.part"), -EBUSY);
    expect_status("a first chunk over it", paths_write_part(&fake_fs, "mass0:/APPS/BOOT.ELF.part", 0, data, 100, 0), -EBUSY);
    check("the older .part stays as it was", fake_changes == 0 && fake_size("mass0:/APPS/BOOT.ELF.part") == 900);

    // A file that can't be looked at itself: its error.
    fake_failing_folder = "mass0:/APPS";
    expect_status("a file that can't be looked at", paths_twin_busy(&fake_fs, "mass0:/APPS/notes.txt"), -EIO);
    fake_failing_folder = NULL;

    // A memory card's driver copies rather than renames, so nothing there shares a chain: its access has no clusters.
    fake_add("mc0:/", 1);
    fake_add_file("mc0:/A", 10, 4);
    fake_add_file("mc0:/A.bak", 10, 4);
    fake_same_chain("mc0:/A.bak", "mc0:/A");
    expect_status("a memory card", paths_twin_busy(&fake_card, "mc0:/A"), 0);
    fake_reset();
}

// The stick's driver gives and takes names as UTF-8 (FatFs's FF_LFN_UNICODE 2): a path on the stick whose names aren't
// UTF-8 names nothing there, -ENOENT before anything is looked up, where FatFs's own answer (FR_INVALID_NAME, -6) reads as
// no stick. Memory cards and the hard disk compare bytes, and take any.
static void expect_prepared(const char *name, const char *text, int expected)
{
    struct guard_path path;
    expect_status(name, paths_prepare(&steps, &step_cards, &setup, text, PATHS_EXISTING, 0, &path, NULL), expected);
}

static void test_stick_utf8(void)
{
    reset();
    steps_reset();
    expect_prepared("a Latin-1 letter on the stick", "mass0:/APPS/Pok%E9mon", -ENOENT);
    expect_prepared("a lone continuation byte", "mass0:/%A9", -ENOENT);
    expect_prepared("a sequence cut short", "mass0:/APPS/Pok%C3", -ENOENT);
    expect_prepared("a sequence cut by another letter", "mass0:/Pok%C3mon", -ENOENT);
    expect_prepared("an overlong form", "mass0:/%C0%AF", -ENOENT);
    expect_prepared("an overlong form of 3 bytes", "mass0:/%E0%80%AF", -ENOENT);
    expect_prepared("a surrogate", "mass0:/%ED%A0%80", -ENOENT);
    expect_prepared("past U+10FFFF", "mass0:/%F4%90%80%80", -ENOENT);
    expect_prepared("in a folder's name", "mass0:/%FF/BOOT.ELF", -ENOENT);
    check("nothing looked up for them", step_exacts == 0);
    expect_prepared("UTF-8 on the stick", "mass0:/APPS/POK%C3%89MON", 0);
    expect_prepared("a letter of 4 bytes", "mass0:/%F0%9F%8E%AE", 0);
    expect_prepared("Latin-1 on a memory card", "mc0:/caf%E9", 0);
    expect_prepared("Latin-1 on the hard disk", "hdd0:+OPL/APPS/caf%E9", 0);
    step_ready_status = -ENODEV;
    expect_prepared("no stick comes first", "mass0:/%E9", -ENODEV);
    step_ready_status = 0;

    // POKÉMON is found by its exact bytes as UTF-8, and judged as any other name in APPS; the same name in another case is
    // another entry, which the driver alone would take.
    fake_reset();
    fake_fold = 1;
    fake_add("mass0:/", 1);
    fake_add("mass0:/APPS", 1);
    fake_add("mass0:/APPS/POK\xc3\x89MON", 1);
    expect_names("mass0:/APPS/POK%C3%89MON", 1, 0);
    expect_names("mass0:/APPS/Pok%C3%A9mon", 1, -ENOENT);
    expect_judged("mass0:/APPS/POK%C3%89MON", GUARD_WRITE, GUARD_FREE, "");
    expect_judged("mass0:/APPS/POK%C3%89MON", GUARD_DELETE, GUARD_FREE, "");
    fake_reset();

    // The whole path, escaped, has at most 255 bytes: a letter outside ASCII takes 6 of them (2 bytes in UTF-8, as
    // Cyrillic) or 9 (3 bytes, as Japanese), so 41 Cyrillic or 27 Japanese letters fill a path at the stick's root.
    char text[300];
    char decoded[300];
    strcpy(text, "mass0:/");
    for (int i = 0; i < 41; i++)
        strcat(text, "%D0%94");
    strcat(text, "ab");
    check("41 Cyrillic letters and 2 more", strlen(text) == 255);
    expect_prepared("a path of 255 escaped bytes", text, 0);
    strcat(text, "c");
    expect_prepared("one past", text, -EINVAL);
    strcpy(text, "mass0:/");
    for (int i = 0; i < 27; i++)
        strcat(text, "%E3%81%82");
    strcat(text, "abcde");
    check("27 Japanese letters and 5 more", strlen(text) == 255);
    expect_prepared("a path of 255 escaped bytes, Japanese", text, 0);
    strcat(text, "f");
    expect_prepared("one past, Japanese", text, -EINVAL);
    // PATH_BROWSE leaves a name out where its path wouldn't fit.
    char wire[PATHS_PATH_BYTES];
    strcpy(decoded, "mass0:/");
    for (int i = 0; i < 41; i++)
        strcat(decoded, "\xd0\x94");
    check("41 Cyrillic letters can be named", paths_nameable(decoded, wire) == 1 && strlen(wire) == 253);
    strcat(decoded, "\xd0\x94");
    check("42 can't", paths_nameable(decoded, wire) == 0);
}

// A walk counts progress only when it moves on to another entry (upgrade.h): a driver that answers a delete, a folder's
// delete or a rename with 0 and leaves the entry as it was would give the delete walk the same entry again and again, each
// step stamped, so the watchdog would never see a request that makes none. The walk ends with -EIO there.
static void test_walk_moves_on(void)
{
    reset();
    make_free_app();
    fake_lies = 1;
    count_from_now();
    expect_status("a delete the driver answers but doesn't make",
                  paths_walk_delete(&fake_fs, &setup, "pfs0:/APPS/X", "hdd0:+OPL/APPS/X", 0), -EIO);
    check("it ends at the entry found again", fake_entries == 2);
    check("the step that finds it again stamps nothing", fake_progress == 1);

    // A folder's delete it answers but doesn't make.
    fake_reset();
    fake_add("pfs0:/APPS", 1);
    fake_add("pfs0:/APPS/X", 1);
    fake_add("pfs0:/APPS/X/empty", 1);
    fake_lies = 1;
    count_from_now();
    expect_status("a folder's delete the driver doesn't make",
                  paths_walk_delete(&fake_fs, &setup, "pfs0:/APPS/X", "hdd0:+OPL/APPS/X", 0), -EIO);
    check("it ends at the folder found again", fake_entries == 3);

    // A keep as .bak it answers but doesn't make: the launcher's file is still there.
    reset();
    add(setup.confirm, &setup.confirm_count, "hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF");
    make_launcher_app();
    fake_lies = 1;
    count_from_now();
    expect_status("a keep the driver doesn't make", paths_walk_delete(&fake_fs, &setup, "pfs0:/APPS/OPL", "hdd0:+OPL/APPS/OPL", 1),
                  -EIO);
    check("it ends at once", fake_entries == 2);

    // A driver that does what it answers: every step moves on, and the walks end as before.
    reset();
    make_free_app();
    expect_status("a delete that works", paths_walk_delete(&fake_fs, &setup, "pfs0:/APPS/X", "hdd0:+OPL/APPS/X", 0), 0);
    check("all gone", !fake_has("pfs0:/APPS/X"));
    fake_reset();
}

// --- Row 4a: a name and its twin on one cluster chain ---

// The stick's folder T with name (size bytes) and name+suffix on one chain, as a rename cut between FatFs's two writes
// leaves them, and a file of its own beside them; nothing counted as changed yet.
static void make_twins(const char *name, const char *suffix, u64 size)
{
    char twin[FAKE_PATH];
    snprintf(twin, sizeof(twin), "%s%s", name, suffix);
    fake_reset();
    fake_add("mass0:/", 1);
    fake_add("mass0:/T", 1);
    fake_add_file(name, size, 1);
    fake_add_file(twin, size, 1);
    fake_add_file("mass0:/T/other.bin", 10, 9);
    fake_same_chain(twin, name);
    fake_changes = 0;
}

// Both names are as they were: there, of their size, on one chain, and nothing changed.
static void expect_twins_kept(const char *name, const char *name_path, const char *twin_path, long size)
{
    int a = fake_find(name_path);
    int b = fake_find(twin_path);
    char what[200];
    snprintf(what, sizeof(what), "%s: both names kept as they were", name);
    check(what, fake_changes == 0 && a >= 0 && b >= 0 && fake_size(name_path) == size && fake_size(twin_path) == size
                    && fake[a].cluster == fake[b].cluster);
}

// I1: a commit deletes a .part only where it isn't on its name's chain.
static void test_twin_commits(void)
{
    static const u8 data[100];
    const char *name = "mass0:/T/a.bin";
    const char *part = "mass0:/T/a.bin.part";
    reset();

    // R1: a commit of 0 bytes (every empty file Loadout sends: no chunk, so never this connection's own) replaces the .part
    // with an empty one, which deleted the twin and freed the name's clusters.
    make_twins(name, PATHS_PART, 1000);
    expect_status("R1: a commit of 0 bytes over a .part on its name's chain", paths_commit_ready(&fake_fs, part, 0, 0),
                  -EBUSY);
    expect_twins_kept("R1", name, part, 1000);

    // R2: a commit whose size the .part doesn't hold deletes it (-EPIPE): not one on its name's chain, own or not.
    make_twins(name, PATHS_PART, 1000);
    expect_status("R2: another size", paths_commit_ready(&fake_fs, part, 999, 0), -EBUSY);
    expect_twins_kept("R2", name, part, 1000);
    expect_status("R2: another size, this connection's own", paths_commit_ready(&fake_fs, part, 999, 1), -EBUSY);
    expect_twins_kept("R2 own", name, part, 1000);

    // R3: the size matches, the swap's keep refuses (-EBUSY), and the commit deleted the .part anyway.
    make_twins(name, PATHS_PART, 1000);
    expect_status("R3: the size it holds", paths_commit_ready(&fake_fs, part, 1000, 0), 0);
    expect_status("R3: the swap", paths_commit_part(&fake_fs, name, part), -EBUSY);
    expect_twins_kept("R3", name, part, 1000);

    // The same over a .bak twin: the swap's keep refuses, and the .part, a file of its own, goes as before.
    make_twins(name, PATHS_BAK, 1000);
    fake_add_file(part, 500, 7);
    fake_changes = 0;
    expect_status("a swap over a .bak twin", paths_commit_part(&fake_fs, name, part), -EBUSY);
    check("the .part of its own goes, the twins stay", !fake_has(part) && fake_size(name) == 1000
                                                           && fake_size("mass0:/T/a.bin.bak") == 1000);

    // A look that fails: its error, and nothing is deleted, as the commit can't be sure.
    make_twins(name, PATHS_PART, 1000);
    fake_failing_folder = part;
    expect_status("a .part that can't be looked at, another size", paths_commit_ready(&fake_fs, part, 999, 0), -EIO);
    expect_status("a .part that can't be looked at, 0 bytes", paths_commit_ready(&fake_fs, part, 0, 0), -EIO);
    fake_failing_folder = NULL;
    expect_twins_kept("a look that fails", name, part, 1000);

    // A .part on a chain of its own goes as before: -EPIPE for another size, an empty one for 0 bytes.
    make_twins(name, PATHS_BAK, 1000);
    fake_add_file(part, 500, 7);
    expect_status("a .part of its own, another size", paths_commit_ready(&fake_fs, part, 499, 0), -EPIPE);
    check("it went", !fake_has(part));
    fake_add_file(part, 500, 7);
    expect_status("a .part of its own, 0 bytes", paths_commit_ready(&fake_fs, part, 0, 0), 0);
    check("it is empty now", fake_size(part) == 0);

    // A later chunk of this connection's own transfer that fails never deletes a .part on its name's chain either, though
    // its own can't be one (its first chunk made it new, and a commit ends it): a chunk that failed deleted it, the twin too.
    make_twins(name, PATHS_PART, 1000);
    expect_status("a later chunk at another offset", paths_write_part(&fake_fs, part, 500, data, 100, 1), -EINVAL);
    expect_twins_kept("a later chunk at another offset", name, part, 1000);
    make_twins(name, PATHS_PART, 1000);
    fake_open_status = -EIO;
    expect_status("a later chunk whose .part doesn't open", paths_write_part(&fake_fs, part, 1000, data, 100, 1), -EIO);
    fake_open_status = 0;
    expect_twins_kept("a later chunk whose .part doesn't open", name, part, 1000);
    make_twins(name, PATHS_PART, 1000);
    fake_write_short = 1;
    expect_status("a later chunk written short", paths_write_part(&fake_fs, part, 1000, data, 100, 1), -ENOSPC);
    fake_write_short = 0;
    int a = fake_find(name);
    int b = fake_find(part);
    check("a later chunk written short: the .part stays on its name's chain", a >= 0 && b >= 0
                                                                                  && fake[a].cluster == fake[b].cluster);

    // A .part this connection wrote has a chain of its own; once a commit's last rename is cut, its name shares it.
    fake_reset();
    fake_add("mass0:/", 1);
    fake_add("mass0:/T", 1);
    expect_status("a .part written", paths_write_part(&fake_fs, part, 0, data, 100, 0), 0);
    b = fake_find(part);
    check("a written .part has a chain", b >= 0 && fake[b].cluster != 0);
    fake_add_file(name, 100, 0);
    fake_same_chain(name, part);
    fake_changes = 0;
    expect_status("the cut commit's name, deleted", paths_delete_entry(&fake_fs, &setup, name, name, 1, 0), -EBUSY);
    expect_status("the cut commit's .part, deleted", paths_delete_entry(&fake_fs, &setup, part, part, 1, 0), -EBUSY);
    expect_status("a new transfer over it", paths_write_part(&fake_fs, part, 0, data, 100, 0), -EBUSY);
    expect_status("a commit of 0 bytes over it", paths_commit_ready(&fake_fs, part, 0, 0), -EBUSY);
    expect_status("the commit again", paths_commit_part(&fake_fs, name, part), -EBUSY);
    expect_twins_kept("the cut commit", name, part, 100);
    fake_reset();
}

// PATH_DELETE as paths_delete goes once it has found the entry at wire (its io the same on the stick): a folder judged whole
// first, then the question, then the delete.
static int delete_found(const struct paths_fs *fs, const char *wire, int kind)
{
    char reason[GUARD_REASON_MAX];
    struct guard_path path = must_parse(wire);
    int keep = 0;
    enum guard_class class = paths_delete_class(&setup, &path, &keep, reason);
    if (kind == 2)
    {
        enum guard_class inside = GUARD_FREE;
        char why[GUARD_REASON_MAX] = "";
        int status = paths_walk_classify(fs, &setup, wire, wire, NULL, GUARD_DELETE, &inside, why);
        if (status < 0)
        {
            return status;
        }

        keep = keep || inside != GUARD_FREE;
        paths_strictest(&class, reason, inside, why);
    }

    int status = paths_status(class, PATHS_FLAG_CONFIRMED);
    return status < 0 ? status : paths_delete_entry(fs, &setup, wire, wire, kind, keep);
}

// A launcher's OPL on the stick, its title.cfg, and the files given.
static void make_stick_launcher_app(void)
{
    reset();
    add(setup.confirm, &setup.confirm_count, "mass0:/APPS/OPL/OPNPS2LD.ELF");
    fake_reset();
    fake_add("mass0:/", 1);
    fake_add("mass0:/APPS", 1);
    fake_add("mass0:/APPS/OPL", 1);
}

// I2: a folder's delete deletes nothing of a folder that holds a twin pair, and the same
// without a launcher's file (on exFAT the second name's delete fails half-way).
static void test_twin_folders(void)
{
    // R4: a Free title.cfg whose .bak is its twin, in a folder kept for the launcher's file: the walk deleted title.cfg and
    // kept its .bak on the freed clusters.
    make_stick_launcher_app();
    fake_add_file("mass0:/APPS/OPL/OPNPS2LD.ELF", 1000, 1);
    fake_add_file("mass0:/APPS/OPL/title.cfg", 50, 2);
    fake_add_file("mass0:/APPS/OPL/title.cfg.bak", 50, 2);
    fake_same_chain("mass0:/APPS/OPL/title.cfg.bak", "mass0:/APPS/OPL/title.cfg");
    fake_changes = 0;
    expect_status("R4: a kept folder with a Free file on its .bak's chain", delete_found(&fake_fs, "mass0:/APPS/OPL", 2),
                  -EBUSY);
    check("R4: nothing deleted", fake_changes == 0 && fake_count == 6);

    // R5: the launcher's file's .part, its twin, listed first: deleted as Free, then the launcher's file kept as .bak on the
    // freed clusters.
    make_stick_launcher_app();
    fake_add_file("mass0:/APPS/OPL/OPNPS2LD.ELF.part", 1000, 1);
    fake_add_file("mass0:/APPS/OPL/OPNPS2LD.ELF", 1000, 1);
    fake_add_file("mass0:/APPS/OPL/title.cfg", 50, 2);
    fake_same_chain("mass0:/APPS/OPL/OPNPS2LD.ELF.part", "mass0:/APPS/OPL/OPNPS2LD.ELF");
    fake_changes = 0;
    expect_status("R5: a launcher's file on its .part's chain", delete_found(&fake_fs, "mass0:/APPS/OPL", 2), -EBUSY);
    check("R5: nothing deleted", fake_changes == 0 && fake_count == 6);

    // A Free folder with a twin pair inside, a folder deeper: refused too, before anything goes.
    reset();
    make_twins("mass0:/T/a.bin", PATHS_BAK, 1000);
    fake_add("mass0:/T/sub", 1);
    fake_add_file("mass0:/T/sub/b.elf", 300, 3);
    fake_add_file("mass0:/T/sub/b.elf.part", 300, 3);
    fake_same_chain("mass0:/T/sub/b.elf.part", "mass0:/T/sub/b.elf");
    fake_same_chain("mass0:/T/a.bin.bak", "mass0:/T/other.bin"); // a .bak beside another file's chain is none
    fake[fake_find("mass0:/T/a.bin")].cluster = 500;
    fake_changes = 0;
    expect_status("a Free folder with a twin pair deeper inside", delete_found(&fake_fs, "mass0:/T", 2), -EBUSY);
    check("nothing deleted", fake_changes == 0 && fake_has("mass0:/T/sub/b.elf") && fake_has("mass0:/T/sub/b.elf.part"));

    // A look that fails: its error, nothing deleted.
    fake_failing_folder = "mass0:/T/sub/b.elf";
    expect_status("a twin that can't be looked at", delete_found(&fake_fs, "mass0:/T", 2), -EIO);
    fake_failing_folder = NULL;
    check("still nothing deleted", fake_changes == 0);

    // No pair: the folder goes, .part and .bak files too; only they are looked at.
    fake[fake_find("mass0:/T/sub/b.elf.part")].cluster = 600;
    fake_cluster_asks = 0;
    expect_status("a Free folder without a pair", delete_found(&fake_fs, "mass0:/T", 2), 0);
    check("all gone", !fake_has("mass0:/T") && fake_count == 1);
    check("each .part and .bak looked at: itself, its name, and its own .part and .bak", fake_cluster_asks == 8);

    // A rename takes no clusters: a folder with a pair inside is judged as before.
    reset();
    make_twins("mass0:/T/a.bin", PATHS_PART, 1000);
    enum guard_class class = GUARD_FREE;
    char reason[GUARD_REASON_MAX] = "";
    expect_status("a rename of the folder", paths_walk_classify(&fake_fs, &setup, "mass0:/T", "mass0:/T", "mass0:/U",
                                                                GUARD_RENAME_FROM, &class, reason),
                  0);
    // A memory card's driver copies rather than renames: no clusters there.
    fake_reset();
    fake_add("mc0:/", 1);
    fake_add("mc0:/S", 1);
    fake_add_file("mc0:/S/A", 10, 4);
    fake_add_file("mc0:/S/A.bak", 10, 4);
    fake_same_chain("mc0:/S/A.bak", "mc0:/S/A");
    class = GUARD_FREE;
    expect_status("a memory card's folder", paths_walk_classify(&fake_card, &setup, "mc0:/S", "mc0:/S", NULL, GUARD_DELETE,
                                                                &class, reason),
                  0);
    fake_reset();
}

// R1: a rename of either name of a pair on one cluster chain on the stick is refused, as the names would no longer tell the
// pair: a later delete of the renamed name, or a new transfer of the other, would free the clusters both hold.
static void test_twin_renames(void)
{
    static const u8 data[100];
    const char *name = "mass0:/T/a.bin";
    const char *part = "mass0:/T/a.bin.part";
    reset();

    // P1a: the .part renamed away, and then deleted by its new name, which has no twin by its name.
    make_twins(name, PATHS_PART, 1000);
    expect_status("P1a: the .part renamed away", paths_rename_entry(&fake_fs, part, "mass0:/T/z.bin", 1), -EBUSY);
    expect_twins_kept("P1a", name, part, 1000);
    check("P1a: no z.bin", !fake_has("mass0:/T/z.bin"));

    // P1b: the name renamed away, then a new transfer of the name, whose first chunk deletes the older .part.
    make_twins(name, PATHS_PART, 1000);
    expect_status("P1b: the name renamed away", paths_rename_entry(&fake_fs, name, "mass0:/T/b.bin", 1), -EBUSY);
    expect_twins_kept("P1b", name, part, 1000);
    expect_status("P1b: a new transfer of the name", paths_write_part(&fake_fs, part, 0, data, 100, 0), -EBUSY);
    expect_twins_kept("P1b: the new transfer", name, part, 1000);

    // A pair with a .bak: either name, also renamed to other capitals of itself.
    make_twins(name, PATHS_BAK, 1000);
    expect_status("a .bak on its name's chain, renamed", paths_rename_entry(&fake_fs, "mass0:/T/a.bin.bak", "mass0:/T/c.bin", 1),
                  -EBUSY);
    expect_status("a name on its .bak's chain, renamed to its capitals",
                  paths_rename_entry(&fake_fs, name, "mass0:/T/A.BIN", 1), -EBUSY);
    expect_twins_kept("a .bak pair", name, "mass0:/T/a.bin.bak", 1000);

    // A look that fails: its error, nothing renamed.
    make_twins(name, PATHS_PART, 1000);
    fake_failing_folder = part;
    expect_status("a twin that can't be looked at", paths_rename_entry(&fake_fs, name, "mass0:/T/b.bin", 1), -EIO);
    fake_failing_folder = NULL;
    expect_twins_kept("a look that fails", name, part, 1000);

    // A file of its own renames as before; so does a folder that holds a pair, whose names inside stay.
    expect_status("a file of its own", paths_rename_entry(&fake_fs, "mass0:/T/other.bin", "mass0:/T/new.bin", 1), 0);
    check("it is renamed", fake_has("mass0:/T/new.bin") && !fake_has("mass0:/T/other.bin"));
    fake_cluster_asks = 0;
    expect_status("a folder that holds a pair", paths_rename_entry(&fake_fs, "mass0:/T", "mass0:/U", 2), 0);
    check("the folder is renamed, with no look", fake_has("mass0:/U") && !fake_has("mass0:/T") && fake_cluster_asks == 0);

    // A memory card copies rather than renames: nothing there shares a chain, so its file is copied without a look.
    fake_reset();
    fake_free = 1 << 20;
    fake_add("mc0:/", 1);
    fake_add_file("mc0:/A", 10, 4);
    fake_add_file("mc0:/A.bak", 10, 4);
    fake_same_chain("mc0:/A.bak", "mc0:/A");
    expect_status("a memory card's file", paths_rename_entry(&fake_card, "mc0:/A", "mc0:/B", 1), 0);
    check("it is copied, with no look", fake_has("mc0:/B") && !fake_has("mc0:/A") && fake_cluster_asks == 0);
    fake_reset();
}

// R2: a name that ends in .part or .bak has twins of its own name too: save.bak with save.bak.part (a commit of save.bak
// cut) or save.bak.bak (a keep of save.bak cut), dl.part with dl.part.part.
static void test_twin_suffix_names(void)
{
    static const u8 data[100];
    reset();

    // P2a: deleting save.bak left its .part on freed clusters, which the next transfer's first chunk then freed again.
    make_twins("mass0:/T/save.bak", PATHS_PART, 1000);
    expect_status("P2a: save.bak on its .part's chain, deleted",
                  paths_delete_entry(&fake_fs, &setup, "mass0:/T/save.bak", "mass0:/T/save.bak", 1, 0), -EBUSY);
    expect_twins_kept("P2a", "mass0:/T/save.bak", "mass0:/T/save.bak.part", 1000);
    expect_status("P2a: a new transfer of save.bak", paths_write_part(&fake_fs, "mass0:/T/save.bak.part", 0, data, 100, 0),
                  -EBUSY);
    expect_twins_kept("P2a: the new transfer", "mass0:/T/save.bak", "mass0:/T/save.bak.part", 1000);

    // P2b: dl.part on its own .part's chain.
    make_twins("mass0:/T/dl.part", PATHS_PART, 1000);
    expect_status("P2b: dl.part on its .part's chain, deleted",
                  paths_delete_entry(&fake_fs, &setup, "mass0:/T/dl.part", "mass0:/T/dl.part", 1, 0), -EBUSY);
    expect_twins_kept("P2b", "mass0:/T/dl.part", "mass0:/T/dl.part.part", 1000);
    make_twins("mass0:/T/dl.part", PATHS_BAK, 1000);
    expect_status("dl.part on its .bak's chain", paths_twin_busy(&fake_fs, "mass0:/T/dl.part"), -EBUSY);

    // P2c: a keep of save.bak deletes its older .bak first, save.bak.bak, its twin.
    make_twins("mass0:/T/save.bak", PATHS_BAK, 1000);
    expect_status("P2c: a keep of save.bak over its twin", paths_keep_as_backup(&fake_fs, "mass0:/T/save.bak"), -EBUSY);
    expect_twins_kept("P2c", "mass0:/T/save.bak", "mass0:/T/save.bak.bak", 1000);
    expect_status("P2c: a rename of save.bak", paths_rename_entry(&fake_fs, "mass0:/T/save.bak", "mass0:/T/s.bin", 1), -EBUSY);

    // The older .bak a keep deletes may be one of a pair itself: a keep of save, or a commit over it, deleted save.bak and
    // left its save.bak.part on freed clusters.
    make_twins("mass0:/T/save.bak", PATHS_PART, 1000);
    fake_add_file("mass0:/T/save", 500, 3);
    fake_changes = 0;
    expect_status("a keep whose older .bak is on its .part's chain", paths_keep_as_backup(&fake_fs, "mass0:/T/save"), -EBUSY);
    expect_twins_kept("the older .bak's pair", "mass0:/T/save.bak", "mass0:/T/save.bak.part", 1000);
    check("save as it was", fake_size("mass0:/T/save") == 500);
    fake_add_file("mass0:/T/save.part", 600, 4);
    fake_changes = 0;
    expect_status("a commit over save", paths_replace(&fake_fs, "mass0:/T/save", "mass0:/T/save.part"), -EBUSY);
    expect_twins_kept("a commit over save", "mass0:/T/save.bak", "mass0:/T/save.bak.part", 1000);

    // Each name of a pair is found from either, and a name ending in .part or .bak without twins is looked at three ways.
    make_twins("mass0:/T/save.bak", PATHS_PART, 1000);
    expect_status("the .part of save.bak", paths_twin_busy(&fake_fs, "mass0:/T/save.bak.part"), -EBUSY);
    fake[fake_find("mass0:/T/save.bak.part")].cluster = 500;
    fake_cluster_asks = 0;
    expect_status("save.bak without twins", paths_twin_busy(&fake_fs, "mass0:/T/save.bak"), 0);
    check("save.bak, save.bak.part and save.bak.bak looked at", fake_cluster_asks == 4);
    // A file named .bak alone has no name without it: its folder isn't looked at as a file.
    fake_add_file("mass0:/T/.bak", 100, 6);
    fake_cluster_asks = 0;
    expect_status("a file named .bak", paths_twin_busy(&fake_fs, "mass0:/T/.bak"), 0);
    check("a file named .bak: itself, its .part and its .bak looked at", fake_cluster_asks == 3);

    // A twin longer than FatFs's 255 letters can't be there, and the driver answers its look as no stick: a name of 251
    // letters, or one of 255 ending in .bak, is deleted as before.
    char long_name[300] = "mass0:/T/";
    size_t used = strlen(long_name);
    memset(long_name + used, 'x', 251);
    long_name[used + 251] = '\0';
    fake_reset();
    fake_add("mass0:/", 1);
    fake_add("mass0:/T", 1);
    fake_add_file(long_name, 100, 1);
    fake_name_units_max = 255;
    expect_status("a name of 251 letters, deleted", paths_delete_entry(&fake_fs, &setup, long_name, long_name, 1, 0), 0);
    check("it went", !fake_has(long_name));
    strcpy(long_name + used + 251, ".bak");
    fake_add_file(long_name, 100, 1);
    expect_status("a name of 255 letters ending in .bak, deleted",
                  paths_delete_entry(&fake_fs, &setup, long_name, long_name, 1, 0), 0);
    check("it went too", !fake_has(long_name));
    // A letter of 4 bytes in UTF-8 is two of FatFs's: a name of one and 249 others is 251 letters, its .part 256.
    strcpy(long_name + used, "\xf0\x9f\x8e\xae");
    memset(long_name + used + 4, 'x', 249);
    long_name[used + 4 + 249] = '\0';
    fake_add_file(long_name, 100, 1);
    expect_status("a name of 251 letters, one of 4 bytes, deleted",
                  paths_delete_entry(&fake_fs, &setup, long_name, long_name, 1, 0), 0);
    check("it went as well", !fake_has(long_name));
    fake_reset();
}

// N1: a PATH_WRITE chunk at an offset above 0 goes only into this connection's own .part, which its first chunk made new:
// another client's chunk into a .part a cut commit left on its name's chain grew the kept file's chain, cross-linked with
// the .part's new clusters.
static void test_later_chunks(void)
{
    static const u8 data[100];
    const char *name = "mass0:/T/a.bin";
    const char *part = "mass0:/T/a.bin.part";
    reset();
    make_twins(name, PATHS_PART, 1000);
    expect_status("P3: a chunk at 1000 into a .part on its name's chain, not this connection's",
                  paths_write_part(&fake_fs, part, 1000, data, 100, 0), -EINVAL);
    expect_twins_kept("P3", name, part, 1000);

    // Any .part not this connection's: refused, and never touched (not deleted, as a failing chunk deletes its own).
    fake_add_file("mass0:/T/b.bin.part", 1000, 7);
    fake_changes = 0;
    expect_status("another client's .part", paths_write_part(&fake_fs, "mass0:/T/b.bin.part", 1000, data, 100, 0), -EINVAL);
    check("it stays as it was", fake_changes == 0 && fake_size("mass0:/T/b.bin.part") == 1000);
    expect_status("this connection's own", paths_write_part(&fake_fs, "mass0:/T/b.bin.part", 1000, data, 100, 1), 0);
    check("it goes on", fake_size("mass0:/T/b.bin.part") == 1100);

    // The same on a memory card and the hard disk.
    fake_reset();
    fake_free = 1 << 20;
    fake_add("mc0:/", 1);
    fake_add_file("mc0:/S.part", 100, 4);
    expect_status("a card's .part, not this connection's", paths_write_part(&fake_card, "mc0:/S.part", 100, data, 100, 0),
                  -EINVAL);
    check("the card's stays", fake_changes == 0 && fake_size("mc0:/S.part") == 100);
    fake_reset();
}

// The .part a connection leaves (paths_close) or deletes without the confirmed flag (delete_open_part) goes through
// paths_end_part, never one on its name's chain.
static void test_part_end(void)
{
    struct guard_path file = must_parse("mass0:/T/a.bin");
    reset();
    make_twins("mass0:/T/a.bin", PATHS_PART, 1000);
    expect_status("a .part on its name's chain", paths_end_part(&fake_fs, &file), -EBUSY);
    expect_twins_kept("the connection's end", "mass0:/T/a.bin", "mass0:/T/a.bin.part", 1000);
    fake_failing_folder = "mass0:/T/a.bin.part";
    expect_status("a .part that can't be looked at", paths_end_part(&fake_fs, &file), -EIO);
    fake_failing_folder = NULL;
    expect_twins_kept("a look that fails", "mass0:/T/a.bin", "mass0:/T/a.bin.part", 1000);
    fake[fake_find("mass0:/T/a.bin.part")].cluster = 500;
    expect_status("a .part of its own", paths_end_part(&fake_fs, &file), 0);
    check("it went, the name stays", !fake_has("mass0:/T/a.bin.part") && fake_size("mass0:/T/a.bin") == 1000);
    expect_status("none there", paths_end_part(&fake_fs, &file), -ENOENT);

    // A card's .part goes without a look.
    struct guard_path card_file = must_parse("mc0:/S/A");
    fake_reset();
    fake_add("mc0:/", 1);
    fake_add("mc0:/S", 1);
    fake_add_file("mc0:/S/A", 10, 4);
    fake_add_file("mc0:/S/A.part", 10, 4);
    fake_same_chain("mc0:/S/A.part", "mc0:/S/A");
    expect_status("a card's .part", paths_end_part(&fake_card, &card_file), 0);
    check("it went, with no look", !fake_has("mc0:/S/A.part") && fake_has("mc0:/S/A") && fake_cluster_asks == 0);
    fake_reset();
}

// What is marked read-only on the stick, which its driver never deletes: a delete is refused before anything goes, with the
// path in the folder in its reason, and so is PATH_TREE's count for one. A rename doesn't look, nor do other devices.
static void test_marked(void)
{
    static const char itself[] = "It's marked read-only on the USB stick, so the PS2 can't delete it. Take the mark off on a PC, then try again.";
    static const char *const names[] = {"a.bin", "sub/b.bin", "sub", NULL};
    char reason[GUARD_REASON_MAX];
    char expected[2 * GUARD_REASON_MAX];
    struct paths_tree tree;
    for (int i = 0; i < 4; i++)
    {
        reset();
        fake_reset();
        fake_add("mass0:/D", 1);
        fake_add_file("mass0:/D/a.bin", 10, 1);
        fake_add("mass0:/D/sub", 1);
        fake_add_file("mass0:/D/sub/b.bin", 10, 2);
        fake_add_file("mass0:/D/z.bin", 10, 3);
        char path[64];
        snprintf(path, sizeof(path), "mass0:/D/%s", names[i] != NULL ? names[i] : "");
        if (names[i] != NULL)
        {
            fake[fake_find(path)].marked = 1;
        }

        snprintf(expected, sizeof(expected), "%s in it is marked read-only. Take the mark off on a PC, then try again.",
                 names[i] != NULL ? names[i] : "");
        enum guard_class class = GUARD_FREE;
        reason[0] = '\0';
        expect_status("judged", paths_walk_classify(&fake_fs, &setup, "mass0:/D", "mass0:/D", NULL, GUARD_DELETE, &class, reason), 0);
        expect_status("its class", class, names[i] != NULL ? GUARD_NEVER : GUARD_FREE);
        check("its reason", strcmp(reason, names[i] != NULL ? expected : "") == 0);
        expect_status("the folder's delete", delete_found(&fake_fs, "mass0:/D", 2), names[i] != NULL ? -EACCES : 0);
        check("nothing deleted, or all", names[i] != NULL ? fake_changes == 0 && fake_has("mass0:/D/z.bin") : !fake_has("mass0:/D"));
        if (names[i] == NULL)
        {
            continue;
        }

        class = GUARD_FREE;
        expect_status("judged for a rename", paths_walk_classify(&fake_fs, &setup, "mass0:/D", "mass0:/D", "mass0:/E", GUARD_RENAME_FROM, &class, reason), 0);
        expect_status("a rename's class", class, GUARD_FREE);
        expect_status("its count starts", start_tree("mass0:/D", &tree), 0);
        expect_status("its count", paths_tree_walk(&fake_fs, &setup, &tree, NULL, NULL), 0);
        check("the count's class and reason", tree.class == GUARD_NEVER && strcmp(tree.reason, expected) == 0);
        check("everything is counted", tree.files == 3 && tree.folders == 1);
    }

    // A path the reason can't hold, and one it just holds.
    for (int length = 57; length < 59; length++)
    {
        fake_reset();
        fake_add("mass0:/D", 1);
        char path[100];
        snprintf(path, sizeof(path), "mass0:/D/%0*d", length, 7);
        fake_add_file(path, 10, 1);
        fake[fake_find(path)].marked = 1;
        enum guard_class class = GUARD_FREE;
        expect_status("a long name judged", paths_walk_classify(&fake_fs, &setup, "mass0:/D", "mass0:/D", NULL, GUARD_DELETE, &class, reason), 0);
        check("a long name's reason", class == GUARD_NEVER
                                          && (length == 57 ? strncmp(reason, path + 9, 57) == 0 && strlen(reason) == 127
                                                           : strncmp(reason, "Something in it is marked", 25) == 0));
    }

    // The item itself, but a file kept as its .bak is only renamed.
    make_stick_launcher_app();
    fake_add_file("mass0:/APPS/OPL/OPNPS2LD.ELF", 10, 1);
    fake_add_file("mass0:/APPS/OPL/x.txt", 10, 2);
    fake[fake_find("mass0:/APPS/OPL/OPNPS2LD.ELF")].marked = 1;
    fake[fake_find("mass0:/APPS/OPL/x.txt")].marked = 1;
    expect_status("a marked file's count", start_tree("mass0:/APPS/OPL/x.txt", &tree), 0);
    check("its class and its words", tree.class == GUARD_NEVER && strcmp(tree.reason, itself) == 0);
    expect_status("a launcher's marked file's count", start_tree("mass0:/APPS/OPL/OPNPS2LD.ELF", &tree), 0);
    expect_status("is a question", tree.class, GUARD_CONFIRM);
    expect_status("and is kept", delete_found(&fake_fs, "mass0:/APPS/OPL/OPNPS2LD.ELF", 1), 0);
    check("as its .bak", fake_has("mass0:/APPS/OPL/OPNPS2LD.ELF.bak") && !fake_has("mass0:/APPS/OPL/OPNPS2LD.ELF"));
    fake_reset();
}

// A folder is never deleted for a file, though FatFs and MCMAN would take an empty one: one named as a .part or a .bak.
static void test_folder_for_file(void)
{
    static const u8 data[10];
    static const char *const devices[] = {"pfs0:", "mass0:", "mc0:"};
    for (int i = 0; i < 3; i++)
    {
        const struct paths_fs *fs = i == 2 ? &fake_card : &fake_fs;
        char file[40];
        char part[50];
        char backup[50];
        snprintf(file, sizeof(file), "%s/D/a.bin", devices[i]);
        snprintf(part, sizeof(part), "%s.part", file);
        snprintf(backup, sizeof(backup), "%s.bak", file);
        fake_reset();
        fake_free = 1 << 20;
        char folder[40];
        snprintf(folder, sizeof(folder), "%s/D", devices[i]);
        fake_add(folder, 1);
        fake_add_file(file, 10, 1);
        fake_add(part, 1);
        fake_add(backup, 1);
        expect_status("a folder named .part, at a first chunk", paths_write_part(fs, part, 0, data, 10, 0), -EISDIR);
        expect_status("a folder named .bak, at a delete that keeps", paths_keep_as_backup(fs, file), -EISDIR);
        expect_status("a delete of nothing", paths_remove_checked(fs, "mass0:/D/none"), -ENOENT);
        check("both stay, and the file", fake_has(part) && fake_has(backup) && fake_size(file) == 10);
    }

    fake_reset();
}

// The calls each device goes through (paths.c's access_for on the console): only the stick looks at first clusters.
static void test_device_access(void)
{
    static const struct paths_fs all = {fake_entry, fake_remove, fake_rmdir, fake_rename, fake_kind, fake_copy, fake_room,
                                        fake_open_write, fake_size_so_far, fake_write, fake_close, fake_ready,
                                        fake_cluster, fake_end_listing, fake_open_read, fake_read, fake_marked};
    struct paths_fs got;
    const enum guard_device devices[] = {GUARD_HDD, GUARD_MC0, GUARD_MC1, GUARD_MASS};
    for (size_t i = 0; i < sizeof(devices) / sizeof(devices[0]); i++)
    {
        int card = devices[i] == GUARD_MC0 || devices[i] == GUARD_MC1;
        int stick = devices[i] == GUARD_MASS;
        char name[80];
        memset(&got, 0, sizeof(got));
        paths_fs_for(devices[i], &all, &got);
        snprintf(name, sizeof(name), "device %d: its calls", (int)devices[i]);
        check(name, got.entry == fake_entry && got.remove == fake_remove && got.rmdir == fake_rmdir && got.kind == fake_kind
                        && got.open_write == fake_open_write && got.size_so_far == fake_size_so_far
                        && got.write == fake_write && got.close == fake_close && got.open_read == fake_open_read
                        && got.read == fake_read);
        snprintf(name, sizeof(name), "device %d: a card copies, the others rename", (int)devices[i]);
        check(name, card ? got.rename == NULL && got.copy == fake_copy && got.room == fake_room && got.ready == fake_ready
                         : got.rename == fake_rename && got.copy == NULL && got.room == NULL && got.ready == NULL);
        snprintf(name, sizeof(name), "device %d: first clusters on the stick alone", (int)devices[i]);
        check(name, stick ? got.cluster == fake_cluster : got.cluster == NULL);
        snprintf(name, sizeof(name), "device %d: read-only marks on the stick alone", (int)devices[i]);
        check(name, stick ? got.marked == fake_marked : got.marked == NULL);
    }

    // Through the stick's calls, a PATH_DELETE of a file on its .part's chain is refused, nothing deleted.
    reset();
    make_twins("mass0:/T/a.bin", PATHS_PART, 1000);
    paths_fs_for(GUARD_MASS, &all, &got);
    expect_status("the stick's delete of a twin", delete_found(&got, "mass0:/T/a.bin", 1), -EBUSY);
    expect_status("the stick's delete of a twin's .part", delete_found(&got, "mass0:/T/a.bin.part", 1), -EBUSY);
    expect_twins_kept("the stick's delete", "mass0:/T/a.bin", "mass0:/T/a.bin.part", 1000);
    expect_status("the stick's delete of a file of its own", delete_found(&got, "mass0:/T/other.bin", 1), 0);
    check("it went", !fake_has("mass0:/T/other.bin"));
    fake_changes = 0;
    expect_status("the stick's rename of a twin", paths_rename_entry(&got, "mass0:/T/a.bin.part", "mass0:/T/z.bin", 1), -EBUSY);
    expect_twins_kept("the stick's rename", "mass0:/T/a.bin", "mass0:/T/a.bin.part", 1000);
    fake_reset();
}

// --- The USB stick's mark ---

// The connection's first look at the stick is the baseline; another mark after it is the swap sign until the connection
// ends, whatever later looks find.
static void test_stick_mark(void)
{
    struct paths_stick stick;
    memset(&stick, 0xA5, sizeof(stick));
    paths_stick_forget(&stick);
    expect_status("the baseline", paths_stick_swapped(&stick, 1000, 4096, 0x1234), 0);
    expect_status("the same mark", paths_stick_swapped(&stick, 1000, 4096, 0x1234), 0);
    expect_status("another serial", paths_stick_swapped(&stick, 1000, 4096, 0x1235), -ESTALE);
    expect_status("the first stick back: the sign stays", paths_stick_swapped(&stick, 1000, 4096, 0x1234), -ESTALE);
    expect_status("taken out: the sign stays", paths_stick_swapped(&stick, 0, 0, 0), -ESTALE);
    paths_stick_forget(&stick);
    expect_status("the next connection's baseline", paths_stick_swapped(&stick, 1000, 4096, 0x1235), 0);
    expect_status("other clusters", paths_stick_swapped(&stick, 1001, 4096, 0x1235), -ESTALE);
    paths_stick_forget(&stick);
    paths_stick_swapped(&stick, 1000, 4096, 0x1235);
    expect_status("another cluster size", paths_stick_swapped(&stick, 1000, 8192, 0x1235), -ESTALE);

    // A stick taken out: -ENODEV and no sign; the same one put back is that stick, another isn't.
    paths_stick_forget(&stick);
    paths_stick_swapped(&stick, 1000, 4096, 0x1234);
    expect_status("taken out", paths_stick_swapped(&stick, 0, 0, 0), -ENODEV);
    expect_status("put back", paths_stick_swapped(&stick, 1000, 4096, 0x1234), 0);
    paths_stick_swapped(&stick, 0, 0, 0);
    expect_status("another put in", paths_stick_swapped(&stick, 1000, 4096, 0x9999), -ESTALE);

    // None at the baseline, then one: a stick where there was none.
    paths_stick_forget(&stick);
    expect_status("no stick at the baseline", paths_stick_swapped(&stick, 0, 0, 0), -ENODEV);
    expect_status("still none", paths_stick_swapped(&stick, 0, 0, 0), -ENODEV);
    expect_status("a stick put in where there was none", paths_stick_swapped(&stick, 1000, 4096, 0x1234), -ESTALE);

    // A look that fails: at the baseline the sign, as nothing tells the stick is the setup's; later nothing.
    paths_stick_forget(&stick);
    paths_stick_unread(&stick);
    expect_status("a baseline that couldn't be read", paths_stick_swapped(&stick, 1000, 4096, 0x1234), -ESTALE);
    paths_stick_forget(&stick);
    paths_stick_swapped(&stick, 1000, 4096, 0x1234);
    paths_stick_unread(&stick);
    expect_status("a later look that failed", paths_stick_swapped(&stick, 1000, 4096, 0x1234), 0);
    paths_stick_forget(&stick);
    check("the connection's end drops the baseline and the sign", !stick.seen && !stick.swapped);
}

// The setup takes the stick's mark before and after it reads the setup; each command that changes something on the stick
// looks again, and a stick swapped since is -ESTALE until the connection ends: PATH_WRITE's and PATH_COMMIT's made names, a
// PATH_DELETE that keeps a .bak, a rename's new name. A read never is.
static void test_stick_steps(void)
{
    struct guard_path path;
    reset();
    steps_reset();
    expect_status("a connection's first change on the stick", find_device("mass0:/x", 1), 0);
    check("the setup looked before and after its read, the change once more", step_marks == 3 && step_stick.seen);
    expect_status("a read", find_device("mass0:/x", 0), 0);
    check("a read doesn't look", step_marks == 3);
    expect_status("a change on a card doesn't look", find_device("mc0:/SAVE/x", 1), 0);
    expect_status("nor on the disk", find_device("hdd0:+OPL/x", 1), 0);
    check("only the stick's changes look", step_marks == 3);

    step_mark_now.serial++;
    expect_status("a read on a swapped stick", find_device("mass0:/x", 0), 0);
    expect_status("a change on a swapped stick", find_device("mass0:/x", 1), -ESTALE);
    expect_status("the commit's name", paths_prepare(&steps, &step_cards, &setup, "mass0:/APPS/A.ELF", PATHS_MADE, 1, &path,
                                                     NULL),
                  -ESTALE);
    expect_status("a delete that keeps a .bak", paths_prepare(&steps, &step_cards, &setup, "mass0:/FREEMCB.CNF",
                                                              PATHS_EXISTING, 1, &path, NULL),
                  -ESTALE);
    expect_status("a card is still changed", find_device("mc0:/SAVE/x", 1), 0);
    step_mark_now.serial--;
    expect_status("the first stick back: still refused until the connection ends", find_device("mass0:/x", 1), -ESTALE);
    paths_stick_forget(&step_stick);
    step_known = 0;
    expect_status("the next connection", find_device("mass0:/x", 1), 0);

    // Taken out: -ENODEV, no sign; back: changed again.
    step_stick_in = 0;
    expect_status("a change on a stick taken out", find_device("mass0:/x", 1), -ENODEV);
    step_stick_in = 1;
    expect_status("the same stick back", find_device("mass0:/x", 1), 0);

    // A look that fails at a change: its error, nothing more; at the setup's baseline: the sign.
    step_mark_status = -EIO;
    expect_status("a look that fails", find_device("mass0:/x", 1), -EIO);
    step_mark_status = 0;
    expect_status("the next look works", find_device("mass0:/x", 1), 0);
    steps_reset();
    step_mark_status = -EIO;
    expect_status("a baseline that couldn't be read: a read", find_device("mc0:/SAVE/x", 0), 0);
    step_mark_status = 0;
    expect_status("a baseline that couldn't be read: a change", find_device("mass0:/x", 1), -ESTALE);

    // Another stick put in while the setup was read.
    steps_reset();
    step_swap_stick_after_detect = 1;
    expect_status("swapped during the setup's read: a read", find_device("mass0:/x", 0), 0);
    expect_status("swapped during the setup's read: a change", find_device("mass0:/x", 1), -ESTALE);

    // A count PLACE_SPACE left cut short is kept, for the next ask in any connection, while each look finds its stick: a
    // look that finds none, another, or fails drops it, as a stick taken out may come back changed;
    // so does a change on the stick, also one refused. A read, a change elsewhere and the connection's end keep it.
    steps_reset();
    find_device("mass0:/x", 0);
    count_keep(&step_count, &step_mark_now);
    find_device("mass0:/x", 0);
    find_device("mc0:/SAVE/x", 1);
    expect_status("a look at its stick", paths_stick_look(&steps, NULL), 0);
    paths_stick_forget(&step_stick);
    check("a read, a change elsewhere, a look at its stick and the connection's end keep the count", step_count.kept);
    find_device("mass0:/x", 1);
    check("a change on the stick drops it", !step_count.kept);
    count_keep(&step_count, &step_mark_now);
    step_mark_now.serial++;
    find_device("mass0:/x", 1);
    check("also when the change is refused", !step_count.kept);
    steps_reset();
    find_device("mass0:/x", 0);
    count_keep(&step_count, &step_mark_now);
    step_stick_in = 0;
    expect_status("a look that finds no stick", paths_stick_look(&steps, NULL), -ENODEV);
    check("a look that finds no stick drops it", !step_count.kept);
    step_stick_in = 1;
    count_keep(&step_count, &step_mark_now);
    step_mark_now.serial++;
    expect_status("a look that finds another stick", paths_stick_look(&steps, NULL), -ESTALE);
    check("a look that finds another stick drops it", !step_count.kept);
    steps_reset();
    find_device("mass0:/x", 0);
    count_keep(&step_count, &step_mark_now);
    step_mark_status = -EIO;
    expect_status("a look that fails", paths_stick_look(&steps, NULL), -EIO);
    check("a look that fails drops it", !step_count.kept);
    // The first look of the next connection too: no stick, or another, as the setup is found.
    steps_reset();
    count_keep(&step_count, &step_mark_now);
    step_stick_in = 0;
    find_device("mc0:/SAVE/x", 0);
    check("the setup's look at no stick drops it", !step_count.kept);
}

// LOADOUT_FATFS_ROOM, scripted: each call's answer and volume in turn (the driver's change count 41 unless a test sets
// another), what each call was given, and after how many calls Loadout has left (-1: it waits), with how often that was
// asked.
#define ROOM_CALLS 8
static int room_answers[ROOM_CALLS];
static struct paths_volume room_volumes[ROOM_CALLS];
static u32 room_given[ROOM_CALLS][4];
static int room_calls;
static int gone_after;
static int gone_asks;

static int room_call(void *context, u32 sectors, u32 done, u32 free, u32 since, struct paths_volume *volume)
{
    (void)context;
    if (room_calls >= ROOM_CALLS)
        return -E2BIG;
    room_given[room_calls][0] = sectors;
    room_given[room_calls][1] = done;
    room_given[room_calls][2] = free;
    room_given[room_calls][3] = since;
    *volume = room_volumes[room_calls];
    return room_answers[room_calls++];
}

static int gone_call(void *context)
{
    (void)context;
    gone_asks++;
    return gone_after >= 0 && room_calls >= gone_after;
}

static void room_script(const struct paths_mark *mark, const int *answers, const u32 *frees, int count)
{
    room_calls = 0;
    gone_after = -1;
    gone_asks = 0;
    for (int i = 0; i < ROOM_CALLS; i++)
    {
        room_answers[i] = i < count ? answers[i] : -E2BIG;
        room_volumes[i].mark = *mark;
        room_volumes[i].free = i < count ? frees[i] : 0;
        room_volumes[i].changes = 41;
    }
}

// Whether call i was given these sectors done, free clusters and change count.
static int room_was(int i, u32 done, u32 free, u32 since)
{
    return room_given[i][0] == PATHS_STICK_STEP && room_given[i][1] == done && room_given[i][2] == free
           && room_given[i][3] == since;
}

static int count_was(const struct paths_count *count, const struct paths_mark *mark, u32 since, u32 done, u32 free)
{
    return count->kept && count->mark.clusters == mark->clusters && count->mark.cluster == mark->cluster
           && count->mark.serial == mark->serial && count->since == since && count->done == done && count->free == free;
}

// PLACE_SPACE's count of the stick's free clusters: in steps of PATHS_STICK_STEP sectors, each answer moving on and stamped,
// within the volume's FAT, from one stick, each call after the first with the driver's change count the first answered, so
// the driver keeps a whole count when nothing changed between its steps and answers every later ask at once.
// A count Loadout leaves stops before its next call, and the next ask, in any connection, goes on from there
// while the stick and the driver's change count are the same.
static void test_stick_count(void)
{
    struct paths_stick stick;
    struct paths_count count;
    // A 256 GB stick of 32 KiB clusters: its FAT32 FAT takes up to 61,036 sectors.
    struct paths_mark mark = {7812500, 32768, 0x5A3C1E07u};
    struct paths_mark other = {7812500, 32768, 0x5A3C1E08u};
    u32 free = 0;
    memset(&count, 0xA5, sizeof(count));
    paths_count_drop(&count);
    check("a count dropped", !count.kept);
    paths_stick_forget(&stick);
    paths_stick_swapped(&stick, mark.clusters, mark.cluster, mark.serial);

    // In one call: FatFs keeps that count itself.
    room_script(&mark, (const int[]){0}, (const u32[]){700000}, 1);
    fake_progress = 0;
    expect_status("a count in one call", paths_stick_count(&stick, &count, &mark, room_call, gone_call, NULL, &free), 0);
    check("one call: its free clusters", free == 700000 && room_calls == 1);
    check("one call: a step from the start", room_given[0][0] == PATHS_STICK_STEP && room_given[0][1] == 0
                                                  && room_given[0][2] == 0);
    check("one call: nothing kept by Loadout Bay", !count.kept);

    // In steps: each call goes on from the one before, with what it found and the driver's change count the first answered.
    room_script(&mark, (const int[]){8192, 16384, 0}, (const u32[]){100, 300, 450}, 3);
    fake_progress = 0;
    expect_status("a count in steps", paths_stick_count(&stick, &count, &mark, room_call, gone_call, NULL, &free), 0);
    check("in steps: the last call's free clusters", free == 450 && room_calls == 3);
    check("in steps: each call from the last one's end, with the first one's change count",
          room_was(1, 8192, 100, 41) && room_was(2, 16384, 300, 41));
    check("in steps: each answer that moved on is progress", fake_progress == 2);
    check("in steps: whether Loadout waits, asked before each call", gone_asks == 3);
    check("in steps: nothing kept by Loadout Bay, the driver keeps it", !count.kept);

    // Loadout leaves between steps: no call after that, -ECANCELED, and what was counted is kept with the stick's mark and
    // the first call's change count, so Loadout Bay serves again within a step.
    room_script(&mark, (const int[]){8192, 16384, 0}, (const u32[]){100, 300, 450}, 3);
    gone_after = 2;
    fake_progress = 0;
    expect_status("Loadout gone", paths_stick_count(&stick, &count, &mark, room_call, gone_call, NULL, &free), -ECANCELED);
    check("Loadout gone: no call after it left", room_calls == 2 && fake_progress == 2);
    check("Loadout gone: what was counted kept", count_was(&count, &mark, 41, 16384, 300));
    // The next ask, in another connection, goes on from there and ends it.
    paths_stick_forget(&stick);
    paths_stick_swapped(&stick, mark.clusters, mark.cluster, mark.serial);
    room_script(&mark, (const int[]){24576, 0}, (const u32[]){500, 610}, 2);
    expect_status("the next ask goes on", paths_stick_count(&stick, &count, &mark, room_call, gone_call, NULL, &free), 0);
    check("the next ask goes on: from where it stopped, with the first call's change count",
          free == 610 && room_calls == 2 && room_was(0, 16384, 300, 41) && room_was(1, 24576, 500, 41));
    check("the next ask goes on: nothing kept once whole", !count.kept);
    // Its one call ends the count, with the change count moved since (the stick changed between the asks): that figure is
    // of two states of the FAT, so the count starts again from 0.
    count.kept = 1;
    count.mark = mark;
    count.since = 41;
    count.done = 16384;
    count.free = 300;
    room_script(&mark, (const int[]){0, 0}, (const u32[]){500, 610}, 2);
    room_volumes[0].changes = room_volumes[1].changes = 42;
    expect_status("a last answer with a moved change count",
                  paths_stick_count(&stick, &count, &mark, room_call, gone_call, NULL, &free), 0);
    check("a last answer with a moved change count: counted again from 0, its figure",
          free == 610 && room_calls == 2 && room_was(0, 16384, 300, 41) && room_was(1, 0, 0, 0) && !count.kept);

    // A change on the stick since (the driver's change count moved): what was counted no longer holds, so the count starts
    // again from 0, once; a change count that moves again while it is counted is -EIO, nothing kept.
    room_script(&mark, (const int[]){8192}, (const u32[]){100}, 1);
    gone_after = 1;
    paths_stick_count(&stick, &count, &mark, room_call, gone_call, NULL, &free);
    room_script(&mark, (const int[]){16384, 8192, 0}, (const u32[]){200, 50, 90}, 3);
    room_volumes[0].changes = room_volumes[1].changes = room_volumes[2].changes = 42;
    expect_status("a change since", paths_stick_count(&stick, &count, &mark, room_call, gone_call, NULL, &free), 0);
    check("a change since: counted again from 0, with the new change count",
          free == 90 && room_calls == 3 && room_was(0, 8192, 100, 41) && room_was(1, 0, 0, 0) && room_was(2, 8192, 50, 42));
    room_script(&mark, (const int[]){8192}, (const u32[]){100}, 1);
    gone_after = 1;
    paths_stick_count(&stick, &count, &mark, room_call, gone_call, NULL, &free);
    room_script(&mark, (const int[]){16384, 8192, 16384, 0}, (const u32[]){200, 50, 60, 90}, 4);
    room_volumes[0].changes = room_volumes[1].changes = 42;
    room_volumes[2].changes = room_volumes[3].changes = 43;
    expect_status("changes while counted", paths_stick_count(&stick, &count, &mark, room_call, gone_call, NULL, &free), -EIO);
    check("changes while counted: nothing kept", room_calls == 3 && !count.kept);
    // In one request too: a step whose change count isn't the first one's starts it again.
    room_script(&mark, (const int[]){8192, 16384, 8192, 0}, (const u32[]){100, 200, 50, 90}, 4);
    room_volumes[1].changes = room_volumes[2].changes = room_volumes[3].changes = 42;
    expect_status("a change between steps", paths_stick_count(&stick, &count, &mark, room_call, gone_call, NULL, &free), 0);
    check("a change between steps: counted again from 0", free == 90 && room_calls == 4 && room_was(2, 0, 0, 0)
                                                           && room_was(3, 8192, 50, 42));

    // Loadout gone before the first call: nothing counted, nothing kept.
    room_script(&mark, (const int[]){0}, (const u32[]){1}, 1);
    gone_after = 0;
    expect_status("gone before any call", paths_stick_count(&stick, &count, &mark, room_call, gone_call, NULL, &free),
                  -ECANCELED);
    check("gone before any call: no call, nothing kept", room_calls == 0 && !count.kept);
    // No way to ask (NULL): counted to its end.
    room_script(&mark, (const int[]){8192, 0}, (const u32[]){1, 2}, 2);
    expect_status("nobody to ask", paths_stick_count(&stick, &count, &mark, room_call, NULL, NULL, &free), 0);
    check("nobody to ask: counted whole", free == 2 && room_calls == 2);

    // A count kept of another stick isn't gone on with: counted from 0, and dropped.
    room_script(&mark, (const int[]){8192}, (const u32[]){100}, 1);
    gone_after = 1;
    paths_stick_count(&stick, &count, &mark, room_call, gone_call, NULL, &free);
    paths_stick_forget(&stick);
    paths_stick_swapped(&stick, other.clusters, other.cluster, other.serial);
    room_script(&other, (const int[]){0}, (const u32[]){66}, 1);
    expect_status("another stick's count", paths_stick_count(&stick, &count, &other, room_call, gone_call, NULL, &free), 0);
    check("another stick's count: counted from 0", free == 66 && room_calls == 1 && room_given[0][1] == 0 && !count.kept);
    paths_stick_forget(&stick);
    paths_stick_swapped(&stick, mark.clusters, mark.cluster, mark.serial);

    // Answers that don't move on, or move too far, end it: -EIO, nothing kept.
    room_script(&mark, (const int[]){8192, 8192}, (const u32[]){1, 1}, 2);
    expect_status("an answer not above the last", paths_stick_count(&stick, &count, &mark, room_call, gone_call, NULL, &free),
                  -EIO);
    check("not above: nothing kept", !count.kept);
    room_script(&mark, (const int[]){8192, 8191}, (const u32[]){1, 1}, 2);
    expect_status("an answer below the last", paths_stick_count(&stick, &count, &mark, room_call, gone_call, NULL, &free),
                  -EIO);
    room_script(&mark, (const int[]){8192, 16385}, (const u32[]){1, 1}, 2);
    expect_status("more than a step on", paths_stick_count(&stick, &count, &mark, room_call, gone_call, NULL, &free), -EIO);
    room_script(&mark, (const int[]){8193}, (const u32[]){1}, 1);
    expect_status("a first answer of more than a step",
                  paths_stick_count(&stick, &count, &mark, room_call, gone_call, NULL, &free), -EIO);
    room_script(&mark, (const int[]){0}, (const u32[]){7812501}, 1);
    expect_status("more free than clusters", paths_stick_count(&stick, &count, &mark, room_call, gone_call, NULL, &free),
                  -EIO);
    // The most sectors a FAT of 1,000 clusters takes: 2 reserved entries and 1,000 of 4 bytes, 8 sectors.
    struct paths_mark small = {1000, 4096, 0x1234};
    struct paths_stick small_stick;
    paths_stick_forget(&small_stick);
    paths_stick_swapped(&small_stick, small.clusters, small.cluster, small.serial);
    room_script(&small, (const int[]){8, 0}, (const u32[]){1, 2}, 2);
    expect_status("a FAT's last sector", paths_stick_count(&small_stick, &count, &small, room_call, gone_call, NULL, &free), 0);
    room_script(&small, (const int[]){9}, (const u32[]){1}, 1);
    expect_status("past the most a FAT can take",
                  paths_stick_count(&small_stick, &count, &small, room_call, gone_call, NULL, &free), -EIO);

    // Another stick during the count: -ESTALE and the sign, nothing kept.
    room_script(&mark, (const int[]){8192, 0}, (const u32[]){1, 2}, 2);
    room_volumes[1].mark = other;
    expect_status("another stick between steps", paths_stick_count(&stick, &count, &mark, room_call, gone_call, NULL, &free),
                  -ESTALE);
    check("another stick between steps: the sign, nothing kept", stick.swapped && !count.kept);
    paths_stick_forget(&stick);
    paths_stick_swapped(&stick, mark.clusters, mark.cluster, mark.serial);
    room_script(&other, (const int[]){0}, (const u32[]){1}, 1);
    expect_status("another stick than the look found",
                  paths_stick_count(&stick, &count, &mark, room_call, gone_call, NULL, &free), -ESTALE);
    check("another stick than the look found: the sign", stick.swapped);

    // The driver's error, at any call: that error, nothing kept.
    paths_stick_forget(&stick);
    paths_stick_swapped(&stick, mark.clusters, mark.cluster, mark.serial);
    room_script(&mark, (const int[]){-EIO}, (const u32[]){0}, 1);
    expect_status("the driver's error", paths_stick_count(&stick, &count, &mark, room_call, gone_call, NULL, &free), -EIO);
    room_script(&mark, (const int[]){8192, -ENODEV}, (const u32[]){1, 0}, 2);
    expect_status("the driver's error in steps", paths_stick_count(&stick, &count, &mark, room_call, gone_call, NULL, &free),
                  -ENODEV);
    check("the driver's error: nothing kept", !count.kept);
}

// Makes a name of count copies of letter (its bytes) at out.
static void repeat(char *out, const char *letter, int count)
{
    out[0] = '\0';
    for (int i = 0; i < count; i++)
        strcat(out, letter);
}

// The twin look's limit of FatFs's 255 UTF-16 units, pinned on its safe side: a twin of exactly 255 units is looked at, and
// so is one of letters of 2 or 3 bytes over 255 bytes but under 255 units.
static void test_twin_limits(void)
{
    static char name[1200];
    static char path[1300];
    static char twin[1300];
    reset();
    fake_reset();
    fake_name_units_max = 255;
    fake_add("mass0:/", 1);
    repeat(name, "a", 250);
    snprintf(path, sizeof(path), "mass0:/%s", name);
    snprintf(twin, sizeof(twin), "mass0:/%s.part", name);
    fake_add_file(path, 100, 1);
    fake_add_file(twin, 100, 2);
    fake_same_chain(twin, path);
    expect_status("a twin of exactly 255 letters", paths_twin_busy(&fake_fs, path), -EBUSY);

    repeat(name, "\xc3\xa9", 126); // 126 letters of 2 bytes: with .part, 257 bytes and 131 units
    snprintf(path, sizeof(path), "mass0:/%s", name);
    snprintf(twin, sizeof(twin), "mass0:/%s.part", name);
    fake_add_file(path, 100, 3);
    fake_add_file(twin, 100, 4);
    fake_same_chain(twin, path);
    expect_status("a twin of 2-byte letters past 255 bytes", paths_twin_busy(&fake_fs, path), -EBUSY);

    repeat(name, "\xe3\x81\x82", 84); // 84 letters of 3 bytes: with .bak, 256 bytes and 88 units
    snprintf(path, sizeof(path), "mass0:/%s", name);
    snprintf(twin, sizeof(twin), "mass0:/%s.bak", name);
    fake_add_file(path, 100, 5);
    fake_add_file(twin, 100, 6);
    fake_same_chain(twin, path);
    expect_status("a twin of 3-byte letters past 255 bytes", paths_twin_busy(&fake_fs, path), -EBUSY);
    fake_reset();
}

// libfileXio carries a path of at most 511 bytes whole: a walk refuses a place whose path, with the .part or .bak a twin
// look or a keep adds, would be longer, so a path cut short never names another entry; a folder's delete, judged whole
// first, changes nothing then.
static void test_walk_path_limit(void)
{
    static char folder[700];
    static char deep[1400];
    static char name[600];
    char reason[GUARD_REASON_MAX] = "";
    enum guard_class class = GUARD_FREE;
    reset();
    fake_reset();
    fake_add("mass0:/", 1);
    fake_add("mass0:/D", 1);
    repeat(name, "f", 250);
    snprintf(folder, sizeof(folder), "mass0:/D/%s", name); // 259 bytes
    fake_add(folder, 1);
    repeat(name, "g", PATHS_IO_MAX - (int)strlen(PATHS_PART) - 260); // a path of 506 bytes: 511 with .part
    snprintf(deep, sizeof(deep), "%s/%s", folder, name);
    fake_add_file(deep, 10, 1);
    check("the deepest path that fits is 506 bytes", strlen(deep) == PATHS_IO_MAX - strlen(PATHS_PART));
    expect_status("a walk to the longest path that fits", paths_walk_classify(&fake_fs, &setup, "mass0:/D", "mass0:/D",
                                                                              NULL, GUARD_DELETE, &class, reason),
                  0);
    fake_drop(fake_find(deep));
    strcat(deep, "h"); // 507 bytes: 512 with .part, which fileXio would cut
    fake_add_file(deep, 10, 1);
    expect_status("a walk to a path one byte longer", paths_walk_classify(&fake_fs, &setup, "mass0:/D", "mass0:/D", NULL,
                                                                          GUARD_DELETE, &class, reason),
                  -ENAMETOOLONG);
    int changes = fake_changes;
    expect_status("its delete", paths_walk_delete(&fake_fs, &setup, "mass0:/D", "mass0:/D", 0), -ENAMETOOLONG);
    check("its delete changes nothing", fake_changes == changes && fake_has(deep) && fake_has(folder));
    struct paths_tree tree;
    struct guard_path root = must_parse("mass0:/D");
    expect_status("its count starts", paths_tree_start(&setup, "mass0:/D", &root, "mass0:/D", 2, 0, 0, &tree), 0);
    expect_status("its count", paths_tree_walk(&fake_fs, &setup, &tree, NULL, NULL), -ENAMETOOLONG);
    // A file's own keep or twin look past the limit: refused before any call.
    fake_cluster_asks = 0;
    expect_status("a keep whose .bak is past the limit", paths_keep_as_backup(&fake_fs, deep), -ENAMETOOLONG);
    expect_status("a twin look past the limit", paths_twin_busy(&fake_fs, deep), -ENAMETOOLONG);
    check("a look past the limit asks only for the file itself", fake_cluster_asks == 2 && fake_changes == changes);
    // A card has no twins to look at: its keep's own .bak past the limit is refused before anything is copied.
    static char card_deep[700];
    snprintf(card_deep, sizeof(card_deep), "mc0:/%sabc", deep + strlen("mass0:/")); // 508 bytes: 512 with .bak
    fake_add("mc0:/", 1);
    fake_add_file(card_deep, 10, 2);
    fake_free = 1u << 20;
    check("the card's path leaves no room for .bak", strlen(card_deep) + strlen(PATHS_BAK) > PATHS_IO_MAX);
    expect_status("a keep on a card whose .bak is past the limit", paths_keep_as_backup(&fake_card, card_deep), -ENAMETOOLONG);
    check("the card's keep copies nothing", fake_changes == changes && fake_copies == 0);

    // The deepest path that fits is deleted: a twin look asks for its .part of exactly 511 bytes, which fileXio carries
    // whole: a file's own delete looks at every file's twins, a folder's at each .part and .bak
    // inside, and refused there a folder's delete would change nothing and a file's would never go.
    fake_reset();
    fake_add("mass0:/", 1);
    fake_add("mass0:/D", 1);
    fake_add(folder, 1);
    deep[strlen(deep) - 1] = '\0'; // 506 bytes again
    fake_add_file(deep, 10, 1);
    check("the deepest path that fits, again", strlen(deep) == PATHS_IO_MAX - strlen(PATHS_PART));
    expect_status("a file's delete at the deepest path that fits", paths_remove_checked(&fake_fs, deep), 0);
    check("the file at the deepest path that fits is deleted", !fake_has(deep));
    static char deep_part[1400];
    repeat(name, "g", PATHS_IO_MAX - 2 * (int)strlen(PATHS_PART) - 260);
    snprintf(deep_part, sizeof(deep_part), "%s/%s%s", folder, name, PATHS_PART); // 506 bytes, its own .part 511
    fake_add_file(deep_part, 10, 2);
    check("a .part at the deepest path that fits", strlen(deep_part) == PATHS_IO_MAX - strlen(PATHS_PART));
    // As PATH_DELETE of a folder: judged whole first, which looks at the .part's twins, then deleted.
    expect_status("the judging of a folder's delete holding it", paths_walk_classify(&fake_fs, &setup, "mass0:/D",
                                                                                   "mass0:/D", NULL, GUARD_DELETE,
                                                                                   &class, reason),
                  0);
    check("judged with nothing past the limit", fake_has(deep_part));
    expect_status("the delete of a folder holding it", paths_walk_delete(&fake_fs, &setup, "mass0:/D", "mass0:/D", 0), 0);
    check("the .part at the deepest path that fits is deleted, its folders too",
          !fake_has(deep_part) && !fake_has(folder) && !fake_has("mass0:/D"));
    fake_reset();
}

// --- Big folders (the walks' round) ---

#define WIDE_FILES 2000

// The stick's folder folder with files files, f0000<suffix> on, of 10 bytes each, listed as the stick's FatFs lists them:
// a deleted entry keeps its place, which a listing opened again reads past (fake_slots). Nothing read or stamped yet.
static void make_wide(const char *folder, int files, const char *suffix)
{
    char path[FAKE_PATH];
    fake_reset();
    fake_slots = 1;
    fake_add("mass0:/", 1);
    fake_add(folder, 1);
    for (int i = 0; i < files; i++)
    {
        snprintf(path, sizeof(path), "%s/f%04d%s", folder, i, suffix);
        fake_add_file(path, 10, i);
    }

    fake_reads = 0;
    fake_entries = 0;
    fake_progress = 0;
    fake_changes = 0;
}

// The entries left in folder.
static int left_in(const char *folder)
{
    int count = 0;
    for (int i = 0; i < fake_count; i++)
        count += !fake[i].gone && child_of(fake[i].path, folder) ? 1 : 0;
    return count;
}

// A walk through a folder of n files reads about n entries, not n²/2 (2 million for 2,000), where each listing opened again
// is read from the folder's start, on the stick past the places of the entries deleted there too: a count's replies read on
// in the folder the reply before left open; a delete reads its files in batches with one listing, closed before it removes
// any, so each listing opened again passes only what the batches before removed; and the judging walk reads a batch before
// its twin looks, each of which closes the listing. (The investigator's measures in PCSX2, task-03b-debug.md: a count of
// 4,000 files at one file a reply after 3,100, a delete of 2,000 files in 354 s.)
static void test_walk_reads(void)
{
    char text[200];
    reset();

    // PATH_TREE's count, paused after every place: a reply for each file, as a slow stick gives them.
    make_wide("mass0:/W", WIDE_FILES, ".txt");
    start_tree("mass0:/W", &tree);
    pause_every = 1;
    int status = 0;
    for (int replies = 0; status == 0 && !tree.done && replies < 3 * WIDE_FILES; replies++)
    {
        status = paths_tree_walk(&fake_fs, &setup, &tree, pause_after, NULL);
        if (replies == 0)
            check("a count paused keeps its folder open for the next reply", status == 0 && !tree.done && fake_listing.open);
    }

    pause_every = 0;
    // Each entry once, then the folder's end: n + 1 (2,001).
    snprintf(text, sizeof(text), "a count of %d files, a reply for each, reads %ld entries", WIDE_FILES, fake_reads);
    check(text, status == 0 && tree.done && tree.files == WIDE_FILES && fake_reads <= WIDE_FILES + 1);
    check("a count closes its folder once, as it ends", !fake_listing.open && fake_listing_ends == 1);
    check("a count paused after every place stamps each entry asked", fake_progress == fake_entries);
    // One that fails closes it too: here at a path too long for a walk, in a folder whose read went well.
    static char deep[FAKE_PATH];
    static char name[300];
    make_wide("mass0:/W", 2, ".txt");
    repeat(name, "d", 250);
    snprintf(deep, sizeof(deep), "mass0:/W/%s", name);
    fake_add(deep, 1);
    strcat(deep, "/");
    strcat(deep, name);
    fake_add_file(deep, 10, 9);
    start_tree("mass0:/W", &tree);
    expect_status("a count that fails", paths_tree_walk(&fake_fs, &setup, &tree, NULL, NULL), -ENAMETOOLONG);
    check("a count that fails closes its folder", !tree.open && !fake_listing.open);

    // PATH_DELETE of the folder: every file goes, then the folder. About 3n read (6,038): each entry once, the places of
    // those the batches before removed, which each batch's listing passes (0, 1, 3, ... 1,023: 2,036), and the read after
    // the last batch, past all 2,000 to the folder's end.
    make_wide("mass0:/W", WIDE_FILES, ".txt");
    expect_status("a delete of the folder", paths_walk_delete(&fake_fs, &setup, "mass0:/W", "mass0:/W", 0), 0);
    snprintf(text, sizeof(text), "a delete of %d files reads %ld entries", WIDE_FILES, fake_reads);
    check(text, !fake_has("mass0:/W") && left_in("mass0:/W") == 0 && fake_reads <= 3 * WIDE_FILES + 64);
    check("a delete removes nothing while its listing is open", fake_open_changes == 0);
    check("a delete stamps each entry asked", fake_entries > WIDE_FILES && fake_progress == fake_entries);
    // A batch holds at most PATHS_BATCH_MAX entries, and reads no name more once PATHS_BATCH_BYTES of names are read: of
    // 4,000 files, 1,024 at most read with one listing; of 1,000 names of 250 bytes, 262 (65,762 bytes, which the room it
    // keeps for a name past PATHS_BATCH_BYTES holds).
    make_wide("mass0:/W", 2 * WIDE_FILES, ".txt");
    expect_status("a delete of 4,000 files", paths_walk_delete(&fake_fs, &setup, "mass0:/W", "mass0:/W", 0), 0);
    check("a batch holds at most PATHS_BATCH_MAX entries", !fake_has("mass0:/W") && fake_run_most == PATHS_BATCH_MAX);
    static char suffix[300];
    repeat(suffix, "x", 245);
    make_wide("mass0:/W", WIDE_FILES / 2, suffix);
    expect_status("a delete of long names", paths_walk_delete(&fake_fs, &setup, "mass0:/W", "mass0:/W", 0), 0);
    check("a batch of long names stays in its room", !fake_has("mass0:/W") && fake_run_most > 256
                                                         && fake_run_most * 251 <= PATHS_BATCH_BYTES + 256);

    // The judging walk a folder's PATH_DELETE starts with, on the stick, of .bak files: each one's twins are looked at. About
    // 2n read (4,037): each entry once, the entries before each batch, which its listing, opened again after the twin
    // looks, reads past (0, 1, 3, ... 1,023: 2,036), and the folder's end once.
    enum guard_class class = GUARD_FREE;
    char reason[GUARD_REASON_MAX] = "";
    make_wide("mass0:/W", WIDE_FILES, ".bak");
    fake_cluster_asks = 0;
    expect_status("the judging of a folder of .bak files",
                  paths_walk_classify(&fake_fs, &setup, "mass0:/W", "mass0:/W", NULL, GUARD_DELETE, &class, reason), 0);
    snprintf(text, sizeof(text), "the judging of %d .bak files reads %ld entries", WIDE_FILES, fake_reads);
    check(text, class == GUARD_FREE && fake_changes == 0 && fake_reads <= 2 * WIDE_FILES + 64);
    // Its own first cluster, then those of f0000, f0000.bak.part and f0000.bak.bak.
    check("the judging looks at each .bak's twins", fake_cluster_asks == 4 * WIDE_FILES);
    check("the judging stamps each entry asked", fake_progress == fake_entries && fake_entries >= WIDE_FILES);

    // A listing that fails part-way removes nothing of the batch it was reading: of 8 files, the batches of 1 and 2 go, and
    // the batch of 4's read fails at its second entry (the 5th asked), so f0003, which it read first, stays with the rest.
    make_wide("mass0:/W", 8, ".txt");
    fake_entry_fails_at = 5;
    expect_status("a listing that fails part-way", paths_walk_delete(&fake_fs, &setup, "mass0:/W", "mass0:/W", 0), -EIO);
    check("its batch is left whole", !fake_has("mass0:/W/f0002.txt") && fake_has("mass0:/W/f0003.txt")
                                         && left_in("mass0:/W") == 5);

    // A delete the driver answers but doesn't make, inside a batch: the rest of the batch goes, and the read after it finds
    // that entry first (-EIO), which it stamps nothing for. Of 8 files, the 5th delete, f0004 in the batch of 4, is the one.
    make_wide("mass0:/W", 8, ".txt");
    fake_lies_at = 5;
    expect_status("a delete not made, inside a batch", paths_walk_delete(&fake_fs, &setup, "mass0:/W", "mass0:/W", 0),
                  -EIO);
    check("the walk ends at it, found again", fake_has("mass0:/W/f0004.txt") && fake_has("mass0:/W/f0007.txt")
                                                  && left_in("mass0:/W") == 2);
    check("the read that finds it again stamps nothing", fake_progress == fake_entries - 1);
    // One just before a sub-folder, which a batch of files leaves for the next batch, so the read after them still has the
    // files it removed to compare with: found again before the sub-folder is gone into.
    make_wide("mass0:/W", 2, ".txt");
    fake_add("mass0:/W/sub", 1);
    fake_add_file("mass0:/W/sub/a", 10, 1);
    fake_lies_at = 2;
    expect_status("a delete not made, before a sub-folder", paths_walk_delete(&fake_fs, &setup, "mass0:/W", "mass0:/W", 0),
                  -EIO);
    check("found again before the sub-folder is gone into", fake_has("mass0:/W/f0001.txt") && fake_has("mass0:/W/sub/a"));

    // A launcher's file among 40: the batch ends at it, it is kept as its .bak, the folder is read again from its start,
    // and everything else goes; the folder stays, with the .bak.
    make_wide("mass0:/W", 40, ".txt");
    add(setup.confirm, &setup.confirm_count, "mass0:/W/f0020.txt");
    expect_status("a delete that keeps a file among 40", paths_walk_delete(&fake_fs, &setup, "mass0:/W", "mass0:/W", 1), 1);
    check("only its .bak stays", fake_has("mass0:/W/f0020.txt.bak") && left_in("mass0:/W") == 1);
    check("the keep stamps each entry asked too", fake_progress == fake_entries);
    reset();

    // Files, a folder of files and more files: the folder is a batch of its own, read again after the files before it.
    make_wide("mass0:/W", 6, ".txt");
    fake_add("mass0:/W/sub", 1);
    fake_add_file("mass0:/W/sub/a", 10, 1);
    fake_add_file("mass0:/W/sub/b", 10, 2);
    fake_add_file("mass0:/W/z.txt", 10, 3);
    expect_status("a delete of files and a folder", paths_walk_delete(&fake_fs, &setup, "mass0:/W", "mass0:/W", 0), 0);
    check("all of it gone", !fake_has("mass0:/W") && !fake_has("mass0:/W/sub") && left_in("mass0:/W/sub") == 0
                                && left_in("mass0:/W") == 0 && fake_progress == fake_entries);
    fake_reset();
}

// --- The walks ---

// The stick's folder mass0:/W with a file of 10 bytes for each name, in that order (make_wide's listing).
static void make_named(const char *const *names, int count)
{
    char path[FAKE_PATH];
    make_wide("mass0:/W", 0, "");
    for (int i = 0; i < count; i++)
    {
        snprintf(path, sizeof(path), "mass0:/W/%s", names[i]);
        fake_add_file(path, 10, i + 1);
    }
}

// A remove the driver answers but doesn't make, then a file the delete keeps (with keep), in one batch: the batch ends
// before that file, so the next read starts at the walk's place as it was when the batch began, where the entry not
// removed is the first it finds (-EIO). Taken first, the kept file would move the place past that entry, and the delete
// would end with 1, the entry left and nothing said.
static void test_walk_lies_before_keeps(void)
{
    reset();
    // The batches: a0, then a1 and a2.txt.bak; the 2nd remove, a1's, is the one not made.
    static const char *const lie_then_bak[] = {"a0.txt", "a1.txt", "a2.txt.bak", "a3.txt", "a4.txt"};
    make_named(lie_then_bak, 5);
    fake_lies_at = 2;
    expect_status("a delete not made, then a .bak in its batch",
                  paths_walk_delete(&fake_fs, &setup, "mass0:/W", "mass0:/W", 1), -EIO);
    check("the walk ends at it, found again, before the .bak is kept",
          !fake_has("mass0:/W/a0.txt") && fake_has("mass0:/W/a1.txt") && left_in("mass0:/W") == 4);
    check("each entry asked is a stamp but the read that finds it again", fake_progress == fake_entries - 1);

    // The same before a launcher's file the delete keeps as its .bak, with a .bak kept before the batch: the folder isn't
    // read again from its start, where the .bak kept is first, but from the walk's place, where a1 is.
    reset();
    static const char *const lie_then_launcher[] = {"a0.txt.bak", "a1.txt", "a2.txt", "a3.txt"};
    make_named(lie_then_launcher, 4);
    add(setup.confirm, &setup.confirm_count, "mass0:/W/a2.txt");
    fake_lies_at = 1;
    expect_status("a delete not made, then a launcher's file in its batch",
                  paths_walk_delete(&fake_fs, &setup, "mass0:/W", "mass0:/W", 1), -EIO);
    check("found again before the launcher's file is kept", fake_has("mass0:/W/a1.txt") && fake_has("mass0:/W/a2.txt")
                                                                && !fake_has("mass0:/W/a2.txt.bak")
                                                                && left_in("mass0:/W") == 4);

    // A .bak kept, a delete not made and a .bak, in one batch (the third, of 4): the batch ends at the second .bak, which
    // follows a remove, though its first entry was kept.
    reset();
    static const char *const bak_lie_bak[] = {"a0.txt", "a1.txt",     "a2.txt", "k3.txt.bak",
                                              "a4.txt", "k5.txt.bak", "a6.txt"};
    make_named(bak_lie_bak, 7);
    fake_lies_at = 4;
    expect_status("a .bak kept, a delete not made, then a .bak, in one batch",
                  paths_walk_delete(&fake_fs, &setup, "mass0:/W", "mass0:/W", 1), -EIO);
    check("found again after the first .bak", fake_has("mass0:/W/a4.txt") && fake_has("mass0:/W/a6.txt")
                                                  && left_in("mass0:/W") == 4);

    // Every remove made: the kept files are read again after the removes before them, and kept; everything else goes.
    reset();
    static const char *const baks[] = {"a0.txt", "a1.txt", "a2.txt.bak", "a3.txt", "a4.txt.bak", "a5.txt", "a6.txt"};
    make_named(baks, 7);
    add(setup.confirm, &setup.confirm_count, "mass0:/W/a5.txt");
    expect_status("a delete that keeps files among others",
                  paths_walk_delete(&fake_fs, &setup, "mass0:/W", "mass0:/W", 1), 1);
    check("only the .bak files stay", fake_has("mass0:/W/a2.txt.bak") && fake_has("mass0:/W/a4.txt.bak")
                                          && fake_has("mass0:/W/a5.txt.bak") && left_in("mass0:/W") == 3);
    check("and each entry asked is a stamp", fake_progress == fake_entries);
    fake_reset();
}

// --- A folder's delete in steps ---

static struct paths_delete steps_delete;
static int steps_pauses; // the places a step takes, 0 for no pause
static int steps_places;
static int steps_first_reads; // the asks before a step's first delete

static int steps_pause(void *context, int deleted)
{
    (void)context;
    if (deleted == 0)
    {
        steps_first_reads++;
        return 0;
    }

    return steps_pauses > 0 && ++steps_places % steps_pauses == 0;
}

static void steps_start(const char *folder, u32 flags, int keep)
{
    steps_places = 0;
    steps_first_reads = 0;
    expect_status("a delete in steps starts",
                  paths_delete_start(&steps_delete, folder, flags, folder, folder, GUARD_FREE, "", keep), 0);
}

static int steps_step(const struct paths_fs *fs)
{
    return paths_delete_step(fs, &setup, &steps_delete, steps_pause, NULL);
}

// Steps until the delete is over or it deletes: its judging done, and the first place gone.
static int steps_judge(void)
{
    int status = 0;
    while (status == 0 && steps_delete.open && steps_delete.files_gone + steps_delete.folders_gone == 0)
        status = steps_step(&fake_fs);
    return status;
}

static u32 reply_field(int field)
{
    static u8 out[PATHS_DELETE_REPLY_BYTES];
    paths_delete_reply(&steps_delete, out);
    const u8 *at = out + 4 * field;
    return at[0] | (u32)at[1] << 8 | (u32)at[2] << 16 | (u32)at[3] << 24;
}

#define STEPS PATHS_FLAG_STEPS
#define STEPS_YES (PATHS_FLAG_STEPS | PATHS_FLAG_CONFIRMED)

static void test_delete_steps(void)
{
    reset();

    // 6 files and a folder of 2, a place at a time: judged whole before the first remove, then deleted, each step telling how
    // many are gone; nothing removed with a listing open, and none left open by a step that deleted.
    make_wide("mass0:/W", 6, ".txt");
    fake_add("mass0:/W/sub", 1);
    fake_add_file("mass0:/W/sub/a", 10, 1);
    fake_add_file("mass0:/W/sub/b", 10, 2);
    fake_add("mass0:/W/none", 1);
    steps_pauses = 1;
    steps_start("mass0:/W", STEPS, 0);
    int status = 0;
    int replies = 0;
    int whole = 1;
    int closed = 1;
    int one_each = 1;
    while (status == 0 && steps_delete.open && replies++ < 100)
    {
        u32 before = steps_delete.files_gone + steps_delete.folders_gone;
        status = steps_step(&fake_fs);
        u32 now = steps_delete.files_gone + steps_delete.folders_gone;
        one_each = one_each && now <= before + 1;
        whole = whole && (now == 0 || (steps_delete.files == 8 && steps_delete.folders == 2));
        closed = closed && (!steps_delete.deleting || !fake_listing.open);
        check("the reply says whether it is done", reply_field(4) == (steps_delete.open ? 0u : 1u));
    }

    expect_status("a delete a place at a time", status, 0);
    check("a reply for each place judged, then for each deleted", replies >= 18 && replies <= 21);
    check("judged whole before the first is deleted", whole && one_each);
    check("no listing open after a step that deleted", closed && fake_open_changes == 0);
    check("all of it is gone", !fake_has("mass0:/W") && left_in("mass0:/W") == 0 && left_in("mass0:/W/sub") == 0);
    check("and told so", reply_field(0) == 8 && reply_field(1) == 2 && reply_field(2) == 8 && reply_field(3) == 2);
    check("each entry asked is a stamp", fake_progress == fake_entries);

    // In one go where the steps never pause: a small folder stays one exchange.
    make_wide("mass0:/W", 6, ".txt");
    steps_pauses = 0;
    steps_start("mass0:/W", STEPS, 0);
    expect_status("a small folder", steps_step(&fake_fs), 0);
    check("one exchange", !steps_delete.open && !fake_has("mass0:/W") && reply_field(0) == 6);
    check("the clock hears of the first read before any delete", steps_first_reads == 1);

    // The judging decides over the whole folder, whatever step finds it: nothing is deleted then.
    for (int never = 0; never < 2; never++)
    {
        reset();
        make_wide("mass0:/W", 9, ".txt");
        add(setup.confirm, &setup.confirm_count, "mass0:/W/f0007.txt");
        if (never)
            add(setup.never, &setup.never_count, "mass0:/W/f0008.txt");

        steps_pauses = 2;
        steps_start("mass0:/W", never ? STEPS_YES : STEPS, 0);
        status = 0;
        while (status == 0 && steps_delete.open)
            status = steps_step(&fake_fs);
        expect_status(never ? "a Never place, found in a later step" : "a question, found in a later step", status,
                      never ? -EACCES : -ECANCELED);
        check("refused by the guard, with its reason", steps_delete.refused && steps_delete.reason[0] != '\0');
        check("nothing deleted, nothing left open", left_in("mass0:/W") == 9 && !fake_listing.open && !steps_delete.open);
    }

    // With the yes, a launcher's file is kept as its .bak once, however many steps come after it, and each .bak stays.
    for (int every = 1; every <= 4; every++)
    {
        reset();
        make_wide("mass0:/W", 8, ".txt");
        fake_add_file("mass0:/W/old.bak", 10, 77);
        add(setup.confirm, &setup.confirm_count, "mass0:/W/f0003.txt");
        int kept = fake_tag("mass0:/W/f0003.txt");
        steps_pauses = every;
        steps_start("mass0:/W", STEPS_YES, 0);
        status = 0;
        for (int i = 0; status == 0 && steps_delete.open && i < 100; i++)
            status = steps_step(&fake_fs);
        expect_status("a delete in steps that keeps a file", status, 0);
        check("its .bak is the file, the other .bak stays, the rest is gone",
              !steps_delete.open && fake_tag("mass0:/W/f0003.txt.bak") == kept && fake_tag("mass0:/W/old.bak") == 77
                  && left_in("mass0:/W") == 2 && steps_delete.files_gone == 7);
    }

    fake_reset();
}

// Between two steps the folder may be changed, as a stick is on a PC: only what was judged goes.
static void test_delete_steps_bound(void)
{
    // A new file, one of another size under a judged name, a new folder, a judged name now a folder, and a file made again
    // in the place of one the delete removed (not the last, which the found-again rule sees first).
    for (int change = 0; change < 5; change++)
    {
        reset();
        make_wide("mass0:/W", 8, ".txt");
        steps_pauses = 1;
        steps_start("mass0:/W", STEPS_YES, 0);
        expect_status("judged, and the first gone", steps_judge(), 0);
        expect_status("the second gone", steps_step(&fake_fs), 0);
        check("two gone", steps_delete.files_gone == 2 && left_in("mass0:/W") == 6);
        const char *there = change == 0 ? "mass0:/W/new.txt" : change == 1 ? "mass0:/W/f0004.txt"
                            : change == 2 ? "mass0:/W/new" : change == 3 ? "mass0:/W/f0005.txt" : "mass0:/W/f0000.txt";
        if (change == 1 || change == 3)
            fake_drop(fake_find(there));
        if (change == 2 || change == 3)
            fake_add(there, 1);
        else
            fake_add_file(there, change == 1 ? 11 : 10, 99);
        int status = 0;
        for (int i = 0; status == 0 && steps_delete.open && i < 100; i++)
            status = steps_step(&fake_fs);
        expect_status("a place the judging didn't see", status, -ESTALE);
        check("it stays, and the delete is over", fake_has(there) && !steps_delete.open && !fake_listing.open);
    }

    // Found in the step that would remove its batch: nothing of that batch goes, as what a pause left read ahead is read
    // again. The batch of 4 (f0003 on) paused after its first; the next step finds f0005 another.
    reset();
    make_wide("mass0:/W", 12, ".txt");
    steps_pauses = 0;
    steps_start("mass0:/W", STEPS, 0);
    steps_pauses = 12 + 4; // the 12 judged, then 4 deleted
    expect_status("paused inside a batch", steps_step(&fake_fs), 0);
    check("four gone", steps_delete.open && steps_delete.files_gone >= 3 && steps_delete.files_gone <= 5);
    int left = left_in("mass0:/W");
    fake_drop(fake_find("mass0:/W/f0006.txt"));
    fake_add_file("mass0:/W/f0006.txt", 11, 99);
    steps_pauses = 0;
    expect_status("another file under a name read ahead", steps_step(&fake_fs), -ESTALE);
    check("it stays", fake_tag("mass0:/W/f0006.txt") == 99 && left_in("mass0:/W") <= left);

    // A delete the driver didn't make is found across a pause too.
    reset();
    make_wide("mass0:/W", 8, ".txt");
    steps_pauses = 1;
    steps_start("mass0:/W", STEPS, 0);
    fake_lies_at = 2;
    int status = 0;
    for (int i = 0; status == 0 && steps_delete.open && i < 100; i++)
        status = steps_step(&fake_fs);
    expect_status("a delete not made, before a pause", status, -EIO);
    check("nothing after it", fake_has("mass0:/W/f0001.txt") && left_in("mass0:/W") == 7);

    // A launcher's file kept as its .bak stays noted as gone: one put back under its name on a PC between two steps, as big,
    // isn't kept over that .bak, whose bytes would be lost.
    for (int every = 1; every <= 3; every++)
    {
        reset();
        make_wide("mass0:/W", 8, ".txt");
        add(setup.confirm, &setup.confirm_count, "mass0:/W/f0003.txt");
        int first = fake_tag("mass0:/W/f0003.txt");
        steps_pauses = every;
        steps_start("mass0:/W", STEPS_YES, 0);
        status = 0;
        for (int i = 0; status == 0 && steps_delete.open && !fake_has("mass0:/W/f0003.txt.bak") && i < 100; i++)
            status = steps_step(&fake_fs);
        expect_status("goes until the file is kept", status, 0);
        check("kept, and more to go", steps_delete.open && fake_tag("mass0:/W/f0003.txt.bak") == first);
        fake_add_file("mass0:/W/f0003.txt", 10, 99);
        for (int i = 0; status == 0 && steps_delete.open && i < 100; i++)
            status = steps_step(&fake_fs);
        expect_status("another file under a kept one's name", status, -ESTALE);
        check("the first .bak is whole, and the other file there",
              fake_tag("mass0:/W/f0003.txt.bak") == first && fake_tag("mass0:/W/f0003.txt") == 99);
    }

    // A judged file moved to another folder between two steps isn't the one judged there.
    reset();
    make_wide("mass0:/W", 6, ".txt");
    fake_add("mass0:/W/sub", 1);
    fake_add_file("mass0:/W/sub/a", 10, 1);
    steps_pauses = 1;
    steps_start("mass0:/W", STEPS, 0);
    expect_status("judged, and one gone", steps_judge(), 0);
    fake_drop(fake_find("mass0:/W/f0004.txt"));
    fake_add_file("mass0:/W/sub/f0004.txt", 10, 4);
    status = 0;
    for (int i = 0; status == 0 && steps_delete.open && i < 100; i++)
        status = steps_step(&fake_fs);
    expect_status("a judged file in another folder", status, -ESTALE);
    check("it stays", fake_has("mass0:/W/sub/f0004.txt"));

    // A delete stopped right after a sub-folder went, that folder made again: a new delete takes it, no delete the driver
    // didn't make is seen in it.
    reset();
    make_wide("mass0:/W", 0, "");
    fake_add("mass0:/W/sub", 1);
    fake_add_file("mass0:/W/sub/a", 10, 1);
    fake_add_file("mass0:/W/z", 10, 2);
    steps_pauses = 1;
    steps_start("mass0:/W", STEPS, 0);
    status = 0;
    for (int i = 0; status == 0 && steps_delete.open && fake_has("mass0:/W/sub") && i < 100; i++)
        status = steps_step(&fake_fs);
    expect_status("stopped once the sub-folder is gone", status, 0);
    check("the rest is there", steps_delete.open && fake_has("mass0:/W/z"));
    paths_delete_end(&steps_delete);
    fake_drop(fake_find("mass0:/W/z"));
    fake_add("mass0:/W/sub", 1);
    steps_pauses = 0;
    steps_start("mass0:/W", STEPS, 0);
    expect_status("a new delete, the sub-folder made again", steps_step(&fake_fs), 0);
    check("all gone", !fake_has("mass0:/W"));

    // A folder that stays, as it holds a .bak, isn't told as gone.
    reset();
    make_wide("mass0:/W", 2, ".txt");
    fake_add("mass0:/W/stays", 1);
    fake_add_file("mass0:/W/stays/x.elf", 10, 1);
    fake_add("mass0:/W/zgoes", 1);
    add(setup.confirm, &setup.confirm_count, "mass0:/W/stays/x.elf");
    steps_pauses = 0;
    steps_start("mass0:/W", STEPS_YES, 0);
    expect_status("a delete that leaves a folder", steps_step(&fake_fs), 0);
    check("two files and one folder of two gone", fake_has("mass0:/W/stays/x.elf.bak") && steps_delete.files_gone == 2
                                                      && steps_delete.folders_gone == 1 && steps_delete.folders == 2);

    // The deletes of a step go on at least four times as long as its first read took, and never longer than 10 seconds for it.
    check("a quick read: 3 seconds", paths_delete_least(0) == 3000000u && paths_delete_least(750000u) == 3000000u);
    check("a slow one: four times", paths_delete_least(1500000u) == 6000000u);
    check("a very slow one: 10 seconds", paths_delete_least(2500000u) == 10000000u && paths_delete_least(5000000000ull) == 10000000u);

    // Not asked to go on: what is left stays, can be judged and deleted again.
    reset();
    make_wide("mass0:/W", 8, ".txt");
    steps_pauses = 1;
    steps_start("mass0:/W", STEPS, 0);
    expect_status("one gone", steps_judge(), 0);
    expect_status("goes on", paths_delete_go_on(&steps_delete, "mass0:/W", STEPS | PATHS_FLAG_GO_ON), 1);
    expect_status("a start is no go on", paths_delete_go_on(&steps_delete, "mass0:/W", STEPS), 0);
    expect_status("of another path", paths_delete_go_on(&steps_delete, "mass0:/w", STEPS | PATHS_FLAG_GO_ON), -EINVAL);
    expect_status("with another yes", paths_delete_go_on(&steps_delete, "mass0:/W", STEPS_YES | PATHS_FLAG_GO_ON), -EINVAL);
    expect_status("without steps", paths_delete_go_on(&steps_delete, "mass0:/W", PATHS_FLAG_GO_ON), -EINVAL);
    paths_delete_end(&steps_delete);
    expect_status("after its end", paths_delete_go_on(&steps_delete, "mass0:/W", STEPS | PATHS_FLAG_GO_ON), -EINVAL);
    check("what is left is whole", left_in("mass0:/W") == 7 && !fake_listing.open);
    steps_pauses = 0;
    steps_start("mass0:/W", STEPS, 0);
    expect_status("deleted again", steps_step(&fake_fs), 0);
    check("the rest is gone", !fake_has("mass0:/W") && steps_delete.files == 7);
    expect_status("a delete that is done has no go on",
                  paths_delete_go_on(&steps_delete, "mass0:/W", STEPS | PATHS_FLAG_GO_ON), -EINVAL);

    // A delete of thousands in steps reads no more than a batch again at each: 2,000 files in 20 steps.
    make_wide("mass0:/W", WIDE_FILES, ".txt");
    steps_pauses = 200;
    steps_start("mass0:/W", STEPS, 0);
    status = 0;
    int asked = 0;
    for (; status == 0 && steps_delete.open && asked < 100; asked++)
        status = steps_step(&fake_fs);
    expect_status("2,000 files in steps", status, 0);
    check("all gone, in about 20 steps", !fake_has("mass0:/W") && steps_delete.files_gone == WIDE_FILES && asked >= 19
                                             && asked <= 22);
    fake_reset();
}

// A remove never waits behind a batch of others for its stamp: between two removes is at least one stamp, as each entry
// is stamped as the walk takes it, not as its batch reads it.
static int stamp_at_remove;
static int stamps_rise;

static int remove_after_stamp(const char *path)
{
    if (fake_progress <= stamp_at_remove)
        stamps_rise = 0;
    stamp_at_remove = fake_progress;
    return fake_remove(path);
}

static void test_walk_remove_stamps(void)
{
    struct paths_fs fs = fake_fs;
    fs.remove = remove_after_stamp;
    reset();
    make_wide("mass0:/W", 200, ".txt");
    stamp_at_remove = -1;
    stamps_rise = 1;
    expect_status("a delete of 200 files", paths_walk_delete(&fs, &setup, "mass0:/W", "mass0:/W", 0), 0);
    check("a remove never waits behind a batch of others for its stamp",
          !fake_has("mass0:/W") && fake_removes == 200 && stamps_rise);

    // With keep, a .bak every tenth file, each ending the batch it follows a remove in.
    char path[FAKE_PATH];
    make_wide("mass0:/W", 0, "");
    for (int i = 0; i < 200; i++)
    {
        snprintf(path, sizeof(path), "mass0:/W/f%04d%s", i, i % 10 == 9 ? ".txt.bak" : ".txt");
        fake_add_file(path, 10, i);
    }

    stamp_at_remove = -1;
    stamps_rise = 1;
    expect_status("a delete of 200 files that keeps 20", paths_walk_delete(&fs, &setup, "mass0:/W", "mass0:/W", 1), 1);
    check("with keep too", left_in("mass0:/W") == 20 && fake_removes == 180 && stamps_rise);
    fake_reset();
}

// PATH_TREE's count on the USB stick takes the stick's mark as it starts and looks again at each "go on" before it reads
// on: another stick between two replies ends it (-ESTALE), also where the next read would open the next folder fresh, as
// after a pause right after a folder's entry, which no stale listing would tell. Off the stick nothing
// is looked at.
static void test_tree_stick(void)
{
    struct paths_mark mark;
    struct guard_path stick = must_parse("mass0:/W");
    struct guard_path card = must_parse("mc0:/SAVE");
    steps_reset();
    memset(&mark, 0, sizeof(mark));
    expect_status("a count on the stick starts", paths_tree_stick(&steps, &stick, 0, &mark), 0);
    check("with the stick's mark", step_marks == 1 && mark.clusters == step_mark_now.clusters
                                       && mark.cluster == step_mark_now.cluster && mark.serial == step_mark_now.serial);
    expect_status("a go on, the same stick", paths_tree_stick(&steps, &stick, 1, &mark), 0);
    check("looked at again", step_marks == 2);
    step_stick_in = 0;
    expect_status("a go on, the stick taken out", paths_tree_stick(&steps, &stick, 1, &mark), -ENODEV);
    step_stick_in = 1;
    expect_status("a go on, the same stick put back", paths_tree_stick(&steps, &stick, 1, &mark), 0);
    step_mark_now.serial++;
    expect_status("a go on, another stick", paths_tree_stick(&steps, &stick, 1, &mark), -ESTALE);
    check("its swap sign is noted for the changes", step_stick.swapped);
    step_stick_in = 0;
    expect_status("a go on, that one taken out", paths_tree_stick(&steps, &stick, 1, &mark), -ENODEV);
    step_stick_in = 1;
    step_mark_now.serial--;
    step_mark_status = -EIO;
    expect_status("a go on whose look fails", paths_tree_stick(&steps, &stick, 1, &mark), -EIO);

    // A count started on a stick swapped since the connection's first look reads it as it is, as any read.
    steps_reset();
    paths_stick_swapped(&step_stick, 1000, 4096, 0x1234);
    expect_status("a count on a stick swapped since the connection began",
                  paths_tree_stick(&steps, &stick, 0, &mark), 0);
    expect_status("its go on", paths_tree_stick(&steps, &stick, 1, &mark), 0);
    step_stick_in = 0;
    expect_status("its go on, the stick taken out", paths_tree_stick(&steps, &stick, 1, &mark), -ENODEV);

    // Off the stick.
    steps_reset();
    expect_status("a count on a memory card", paths_tree_stick(&steps, &card, 0, &mark), 0);
    expect_status("its go on", paths_tree_stick(&steps, &card, 1, &mark), 0);
    check("never looks at the stick", step_marks == 0);
}

// --- Big files: the file a transfer on the stick keeps open, and 64-bit positions ---

#define CH PATHS_CHUNK_MAX
#define TEST_STRETCH (16u * CH)
#define GIB (1ull << 30)

// A connection's transfer as paths.c keeps it on the console: the file kept open, and the file whose .part this
// connection's PATH_WRITE writes (part_file, part_open). conn_end, conn_read, conn_write, conn_commit and conn_close follow
// paths.c's end_transfer, paths_read, paths_write, paths_commit and paths_close step for step, with the fake file system for
// the stick and the hard disk and the fake card for a memory card, and a stretch of 16 chunks.
static struct paths_transfer kept;
static struct guard_path conn_part_file;
static int conn_part_open;
static u8 chunk_in[CH];
static u8 chunk_out[CH];
static char conn_reason[GUARD_REASON_MAX];

static void conn_reset(void)
{
    memset(&kept, 0, sizeof(kept));
    kept.handle = -1;
    kept.stretch = TEST_STRETCH;
    conn_part_open = 0;
}

static const struct paths_fs *fs_of(const struct guard_path *path)
{
    return path->device == GUARD_MC0 || path->device == GUARD_MC1 ? &fake_card : &fake_fs;
}

static void fill(u8 *out, u64 at, u32 length, int tag)
{
    for (u32 b = 0; b < length; b++)
        out[b] = fake_byte(at + b, tag);
}

static int same_bytes(const u8 *got, u64 at, int length, int tag)
{
    for (int b = 0; b < length; b++)
        if (got[b] != fake_byte(at + (u64)b, tag))
            return 0;
    return 1;
}

// part_left: whether the .part of file may still be there.
static int conn_part_left(const struct guard_path *file)
{
    char part[300];
    u32 size = 0;
    return paths_io(file, PATHS_PART, part, sizeof(part)) == 0 && fs_of(file)->kind(part, &size) != 0;
}

// end_transfer: a .part whose close failed and that went (paths_transfer_end) ends its transfer; one that stays is still
// the connection's.
static int conn_end(void)
{
    int removed = 0;
    int closed = paths_transfer_end(&steps, &fake_fs, &kept, &removed);
    if (removed)
        conn_part_open = 0;
    return closed;
}

static int conn_read(const char *text, u32 offset, u32 length, u8 *out)
{
    int taken = 0;
    int got = paths_read_kept(&steps, &step_cards, &setup, &fake_fs, &kept, text, offset, length, out, &taken);
    if (taken)
        return got;

    conn_end();
    struct guard_path path;
    char file[300];
    int exact = 0;
    int status = paths_prepare(&steps, &step_cards, &setup, text, PATHS_EXISTING, 0, &path, &exact);
    if (status == 0)
        status = path.inner[0] != '\0' ? paths_io(&path, "", file, sizeof(file)) : -EISDIR;
    u32 size = 0;
    int kind = status < 0 ? status : exact ? paths_exact_kind(fs_of(&path), file)
                                 : path.device != GUARD_HDD ? fs_of(&path)->kind(file, &size) : 1;
    if (kind != 1)
        return kind < 0 ? kind : kind == 0 ? -ENOENT : -EISDIR;

    int keep = path.device == GUARD_MASS;
    if (keep)
    {
        status = paths_tree_stick(&steps, &path, 0, &kept.mark);
        if (status < 0)
            return status;
        snprintf(kept.text, sizeof(kept.text), "%s", text);
    }
    return paths_read_on(fs_of(&path), &kept, keep, file, offset, length, out);
}

static int conn_write(const char *text, u32 flags, u32 offset, const u8 *data, u32 length)
{
    int taken = 0;
    int over = 0;
    conn_reason[0] = '\0';
    int status = paths_write_kept(&steps, &step_cards, &setup, &fake_fs, &kept, conn_part_open ? &conn_part_file : NULL,
                                  text, flags, offset, data, length, conn_reason, &taken, &over);
    if (over)
        conn_part_open = conn_part_left(&conn_part_file);
    if (taken)
        return status;

    conn_end();
    struct guard_path path;
    char file[300];
    char part[300];
    status = paths_prepare(&steps, &step_cards, &setup, text, PATHS_MADE, 1, &path, NULL);
    if (status == 0)
        status = paths_write_name(&path);
    if (status == 0)
        status = paths_status(paths_write_class(&setup, &path, conn_reason), flags);
    if (status == 0)
        status = paths_io(&path, "", file, sizeof(file));
    if (status == 0)
        status = paths_io(&path, PATHS_PART, part, sizeof(part));
    if (status < 0)
        return status;

    u32 size = 0;
    int kind = offset == 0 ? fs_of(&path)->kind(file, &size) : 1;
    if (kind < 0 || kind == 2)
        return kind < 0 ? kind : -EISDIR;

    int own = conn_part_open && paths_is_own_file(&conn_part_file, &path);
    int keep = path.device == GUARD_MASS;
    if (keep)
    {
        snprintf(kept.text, sizeof(kept.text), "%s", text);
        kept.mark = step_stick.mark;
    }
    status = paths_write_on(fs_of(&path), &kept, keep, part, offset, data, length, own);
    if (status < 0)
    {
        if (own)
            conn_part_open = conn_part_left(&path);
        return status;
    }

    conn_part_file = path;
    conn_part_open = 1;
    return 0;
}

static int conn_commit(const char *text, u32 size)
{
    struct guard_path kept_file = conn_part_file;
    int kept_write = kept.handle >= 0 && kept.writing && conn_part_open;
    int closed = conn_end();
    struct guard_path path;
    char file[300];
    char part[300];
    conn_reason[0] = '\0';
    int status = paths_prepare(&steps, &step_cards, &setup, text, PATHS_MADE, 1, &path, NULL);
    if (status == 0)
        status = paths_write_name(&path);
    if (status == 0)
        status = paths_status(paths_write_class(&setup, &path, conn_reason), PATHS_FLAG_CONFIRMED);
    if (status == 0)
        status = paths_io(&path, "", file, sizeof(file));
    if (status == 0)
        status = paths_io(&path, PATHS_PART, part, sizeof(part));
    if (status < 0)
        return status;
    if (closed < 0 && kept_write && paths_is_own_file(&kept_file, &path))
        return closed;

    int own = conn_part_open && paths_is_own_file(&conn_part_file, &path);
    status = paths_commit_ready(fs_of(&path), part, size, own);
    if (status < 0)
    {
        if (own && status == -EPIPE)
            conn_part_open = conn_part_left(&path);
        return status;
    }
    status = paths_commit_part(fs_of(&path), file, part);
    if (own)
        conn_part_open = 0;
    return status;
}

// paths_close: the .part left without its commit goes only where its device is there, and on the stick only on the one it
// was written to.
static void conn_close(void)
{
    conn_end();
    if (conn_part_open && step_ready(&conn_part_file, 1) == 0
        && (conn_part_file.device != GUARD_MASS || paths_stick_look(&steps, NULL) == 0))
        paths_end_part(fs_of(&conn_part_file), &conn_part_file);
    conn_part_open = 0;
}

// A stick, a hard disk partition (pfs0:/ as mounted) and a memory card, each with a folder BIG, the setup found.
static void big_reset(void)
{
    reset();
    steps_reset();
    fake_reset();
    conn_reset();
    fake_free = 64u << 20;
    fake_add("mass0:/", 1);
    fake_add("mass0:/BIG", 1);
    fake_add("pfs0:/", 1);
    fake_add("pfs0:/BIG", 1);
    fake_add("mc0:/", 1);
    fake_add("mc0:/BIG", 1);
}

static const char *const big_texts[] = {"mass0:/BIG/x.bin", "hdd0:+OPL/BIG/x.bin", "mc0:/BIG/x.bin"};
static const char *const big_files[] = {"mass0:/BIG/x.bin", "pfs0:/BIG/x.bin", "mc0:/BIG/x.bin"};
static const char *const big_parts[] = {"mass0:/BIG/x.bin.part", "pfs0:/BIG/x.bin.part", "mc0:/BIG/x.bin.part"};
static const char *const big_places[] = {"the stick", "the hard disk", "a memory card"};

// 40 chunks read in order, and the read past the end that tells Loadout the file ended: on the stick the file is opened
// once, on the hard disk and a memory card at every chunk, with the same bytes; nothing stays open after the end.
static void test_kept_reads(void)
{
    char name[160];
    for (int d = 0; d < 3; d++)
    {
        big_reset();
        fake_add_file(big_files[d], 40ull * CH, 5);
        int all = 1;
        for (u32 c = 0; c <= 40; c++)
        {
            int got = conn_read(big_texts[d], c * CH, CH, chunk_out);
            all = all && got == (c < 40 ? CH : 0) && same_bytes(chunk_out, (u64)c * CH, got, 5);
        }
        snprintf(name, sizeof(name), "%s: 40 chunks and the end read whole, with the same bytes", big_places[d]);
        check(name, all);
        snprintf(name, sizeof(name), "%s: the file opened %s", big_places[d], d == 0 ? "once" : "at each chunk");
        expect_status(name, fake_read_opens, d == 0 ? 1 : 41);
        snprintf(name, sizeof(name), "%s: nothing open after the end", big_places[d]);
        check(name, fake_handles_open() == 0 && kept.handle < 0);
    }
}

// 40 chunks written in order: on the stick the .part is opened three times at a stretch of 16 chunks, its folder entry
// written at each stretch's close; on the hard disk and a memory card at every chunk, a card's file listed at each chunk's
// end, so the sizes a cut leaves stay PATHS_CARD_FIRST_PIECE's table's. The commit closes the .part first and reads its
// size of the closed file.
static void test_kept_writes(void)
{
    char name[160];
    for (int d = 0; d < 3; d++)
    {
        big_reset();
        fake_check_bytes = 6;
        int all = 1;
        int listed = 1;
        for (u32 c = 0; c < 40; c++)
        {
            fill(chunk_in, (u64)c * CH, CH, 6);
            all = all && conn_write(big_texts[d], PATHS_FLAG_CONFIRMED, c * CH, chunk_in, CH) == 0;
            // The stick's folder entry is written as each stretch closes: after chunk 20, at 16 chunks.
            if (d == 0 && c == 20)
                listed = listed && fake_size(big_parts[d]) == 16 * CH;
            if (d != 0)
                listed = listed && fake_size(big_parts[d]) == (long)(c + 1) * CH;
        }
        snprintf(name, sizeof(name), "%s: 40 chunks written, with the same bytes", big_places[d]);
        check(name, all && fake_byte_errors == 0);
        snprintf(name, sizeof(name), "%s: the .part opened %s", big_places[d], d == 0 ? "at each stretch" : "at each chunk");
        expect_status(name, fake_write_opens, d == 0 ? 3 : 40);
        snprintf(name, sizeof(name), "%s: the folder lists what each close wrote", big_places[d]);
        check(name, listed);
        snprintf(name, sizeof(name), "%s: the commit", big_places[d]);
        expect_status(name, conn_commit(big_texts[d], 40 * CH), 0);
        snprintf(name, sizeof(name), "%s: the file whole, its .part gone, nothing open, nothing changed under a handle",
                 big_places[d]);
        check(name, fake_size(big_files[d]) == 40L * CH && !fake_has(big_parts[d]) && fake_handles_open() == 0
                        && fake_busy_changes == 0);
    }
}

// A chunk that doesn't go on: at another offset, of another path, after another command (a PATH_LIST between two chunks,
// which closes the file first): the kept file is closed, and the chunk does what it did before.
static void test_kept_breaks(void)
{
    big_reset();
    fake_add_file("mass0:/BIG/x.bin", 40ull * CH, 5);
    fake_add_file("mass0:/BIG/w.bin", 40ull * CH, 8);
    for (u32 c = 0; c < 3; c++)
        conn_read("mass0:/BIG/x.bin", c * CH, CH, chunk_out);
    expect_status("a read at another offset", conn_read("mass0:/BIG/x.bin", 10 * CH, CH, chunk_out), CH);
    check("is opened there, with its bytes", fake_read_opens == 2 && same_bytes(chunk_out, 10ull * CH, CH, 5)
                                                 && fake_handles_open() == 1);
    expect_status("a read of another file", conn_read("mass0:/BIG/w.bin", 0, CH, chunk_out), CH);
    check("closes the first, opens the other", fake_read_opens == 3 && fake_handles_open() == 1
                                                   && same_bytes(chunk_out, 0, CH, 8));
    conn_end(); // a PATH_LIST
    check("another command closes it", fake_handles_open() == 0 && kept.handle < 0);
    expect_status("the next chunk", conn_read("mass0:/BIG/w.bin", CH, CH, chunk_out), CH);
    check("opens it again, with its bytes", fake_read_opens == 4 && same_bytes(chunk_out, CH, CH, 8));

    // Writes.
    big_reset();
    for (u32 c = 0; c < 3; c++)
    {
        fill(chunk_in, (u64)c * CH, CH, 6);
        conn_write("mass0:/BIG/y.bin", 0, c * CH, chunk_in, CH);
    }
    expect_status("a write at another offset", conn_write("mass0:/BIG/y.bin", 0, 5 * CH, chunk_in, CH), -EINVAL);
    check("deletes the .part, as before", !fake_has("mass0:/BIG/y.bin.part") && fake_handles_open() == 0
                                              && fake_busy_changes == 0);
    for (u32 c = 0; c < 3; c++)
    {
        fill(chunk_in, (u64)c * CH, CH, 6);
        conn_write("mass0:/BIG/y.bin", 0, c * CH, chunk_in, CH);
    }
    conn_end(); // a PATH_LIST
    check("another command closes the .part, its folder entry written",
          fake_handles_open() == 0 && fake_size("mass0:/BIG/y.bin.part") == 3 * CH);
    fill(chunk_in, 3ull * CH, CH, 6);
    int opens = fake_write_opens;
    expect_status("the next chunk", conn_write("mass0:/BIG/y.bin", 0, 3 * CH, chunk_in, CH), 0);
    fill(chunk_in, 4ull * CH, CH, 6);
    expect_status("and the one after", conn_write("mass0:/BIG/y.bin", 0, 4 * CH, chunk_in, CH), 0);
    check("open it again once", fake_write_opens == opens + 1 && fake_handles_open() == 1);
    expect_status("another file's first chunk", conn_write("mass0:/BIG/z.bin", 0, 0, chunk_in, CH), 0);
    check("closes the first .part, listed whole, and opens the other",
          fake_size("mass0:/BIG/y.bin.part") == 5 * CH && fake_handles_open() == 1 && fake_busy_changes == 0);
    conn_close();
    check("the connection's end closes it, then deletes the .part", !fake_has("mass0:/BIG/z.bin.part")
                                                                       && fake_handles_open() == 0 && fake_busy_changes == 0);
}

// The kept file is the request's by its text and its command, never by the offset alone: a chunk of another path, or of
// the other command, at the offset where the kept file's last chunk ended closes the kept file and goes its own way, as
// it would with none kept. Without the command's, a write of the file a
// read keeps open would open the file itself as its .part, find it longer and delete it.
static void test_kept_belongs(void)
{
    // A read of another file there: that file's bytes, opened for it.
    big_reset();
    fake_add_file("mass0:/BIG/x.bin", 40ull * CH, 5);
    fake_add_file("mass0:/BIG/w.bin", 40ull * CH, 8);
    for (u32 c = 0; c < 3; c++)
        conn_read("mass0:/BIG/x.bin", c * CH, CH, chunk_out);
    expect_status("a read of another file at the kept file's offset", conn_read("mass0:/BIG/w.bin", 3 * CH, CH, chunk_out),
                  CH);
    check("reads that file's bytes, the kept one closed", same_bytes(chunk_out, 3ull * CH, CH, 8) && fake_read_opens == 2
                                                               && fake_handles_open() == 1);
    expect_status("that file's next chunk", conn_read("mass0:/BIG/w.bin", 4 * CH, CH, chunk_out), CH);
    check("goes on with that file", same_bytes(chunk_out, 4ull * CH, CH, 8) && fake_read_opens == 2);
    conn_end();

    // A write of another file at the size of the .part kept open: -EINVAL, as any later chunk without its own .part, the
    // kept .part closed and listed whole with nothing of that chunk in it, and its own transfer goes on after it.
    big_reset();
    fake_check_bytes = 6;
    for (u32 c = 0; c < 3; c++)
    {
        fill(chunk_in, (u64)c * CH, CH, 6);
        conn_write("mass0:/BIG/y.bin", 0, c * CH, chunk_in, CH);
    }
    fill(chunk_in, 3ull * CH, CH, 9);
    int changes = fake_changes;
    expect_status("a chunk of another file at the kept .part's size",
                  conn_write("mass0:/BIG/z.bin", 0, 3 * CH, chunk_in, CH), -EINVAL);
    check("the kept .part closed and listed whole, nothing written to it, nothing made",
          fake_size("mass0:/BIG/y.bin.part") == 3 * CH && fake_byte_errors == 0 && fake_changes == changes
              && fake_handles_open() == 0 && !fake_has("mass0:/BIG/z.bin.part") && conn_part_open);
    fill(chunk_in, 3ull * CH, CH, 6);
    expect_status("its own next chunk", conn_write("mass0:/BIG/y.bin", 0, 3 * CH, chunk_in, CH), 0);
    expect_status("and its commit", conn_commit("mass0:/BIG/y.bin", 4 * CH), 0);
    check("the file whole, with its own bytes only", fake_size("mass0:/BIG/y.bin") == 4L * CH && fake_byte_errors == 0
                                                         && fake_handles_open() == 0);

    // A write of the file a read keeps open, of this connection's own transfer, at the offset where the read ended: into its
    // .part, which holds that much, never into the file read.
    big_reset();
    fake_add_file("mass0:/BIG/x.bin", 40ull * CH, 5);
    fake_check_bytes = 6;
    for (u32 c = 0; c < 3; c++)
    {
        fill(chunk_in, (u64)c * CH, CH, 6);
        conn_write("mass0:/BIG/x.bin", 0, c * CH, chunk_in, CH);
    }
    for (u32 c = 0; c < 3; c++)
        conn_read("mass0:/BIG/x.bin", c * CH, CH, chunk_out);
    fill(chunk_in, 3ull * CH, CH, 6);
    expect_status("a write of the file read, at the read's offset", conn_write("mass0:/BIG/x.bin", 0, 3 * CH, chunk_in, CH),
                  0);
    check("goes into its .part, the file read left whole", fake_size("mass0:/BIG/x.bin") == 40L * CH
                                                              && fake_tag("mass0:/BIG/x.bin") == 5 && fake_byte_errors == 0);
    conn_end();
    check("its .part holds the four chunks", fake_size("mass0:/BIG/x.bin.part") == 4 * CH && fake_handles_open() == 0);
    conn_close();

    // A read of the file whose .part is kept open, at the .part's size: a read of that file (not there yet: -ENOENT), never
    // of the .part; the .part closed and listed whole.
    big_reset();
    for (u32 c = 0; c < 3; c++)
        conn_write("mass0:/BIG/y.bin", 0, c * CH, chunk_in, CH);
    expect_status("a read of the file at its kept .part's size", conn_read("mass0:/BIG/y.bin", 3 * CH, CH, chunk_out),
                  -ENOENT);
    check("the .part closed and listed whole, nothing read of it", fake_size("mass0:/BIG/y.bin.part") == 3 * CH
                                                                      && fake_read_opens == 0 && fake_handles_open() == 0);
    conn_close();
}

// A read's close that fails, as FatFs's of a file whose stick was pulled and put back between two chunks (the same stick,
// its mark the same), deletes nothing: the file a read keeps open is the user's own.
// Then another command, or a read at another offset, which opens the file there.
static void test_kept_read_close_fails(void)
{
    char name[160];
    for (int next = 0; next < 2; next++)
    {
        const char *what = next == 0 ? "another command" : "a read at another offset";
        big_reset();
        fake_add_file("mass0:/BIG/x.bin", 40ull * CH, 5);
        for (u32 c = 0; c < 3; c++)
            conn_read("mass0:/BIG/x.bin", c * CH, CH, chunk_out);
        int changes = fake_changes;
        fake_close_status = -EIO;
        snprintf(name, sizeof(name), "%s, the kept read's close failing", what);
        if (next == 0)
            expect_status(name, conn_end(), 0);
        else
            check(name, conn_read("mass0:/BIG/x.bin", 10 * CH, CH, chunk_out) == CH
                            && same_bytes(chunk_out, 10ull * CH, CH, 5));
        fake_close_status = 0;
        snprintf(name, sizeof(name), "%s: the user's file whole, nothing changed, nothing else open", what);
        check(name, fake_size("mass0:/BIG/x.bin") == 40L * CH && fake_tag("mass0:/BIG/x.bin") == 5 && fake_changes == changes
                        && fake_handles_open() == next);
        conn_end();
    }
}

// A file's read that fails, on an open of its own, closes the file it opened: no handle is left open on the stick, the
// hard disk or a memory card, and the next read opens it again. On the stick also
// a read that opens the file at another offset, the kept one closed first.
static void test_opened_read_fails(void)
{
    char name[160];
    for (int d = 0; d < 3; d++)
    {
        big_reset();
        fake_add_file(big_files[d], 10ull * CH, 5);
        fake_read_fails_at = 1;
        snprintf(name, sizeof(name), "%s: a first read that fails", big_places[d]);
        expect_status(name, conn_read(big_texts[d], 0, CH, chunk_out), -EIO);
        snprintf(name, sizeof(name), "%s: closes the file it opened", big_places[d]);
        check(name, fake_handles_open() == 0 && kept.handle < 0);
        snprintf(name, sizeof(name), "%s: the next read", big_places[d]);
        expect_status(name, conn_read(big_texts[d], 0, CH, chunk_out), CH);
        snprintf(name, sizeof(name), "%s: opens it again, with its bytes", big_places[d]);
        check(name, fake_read_opens == 2 && same_bytes(chunk_out, 0, CH, 5) && fake_handles_open() == (d == 0 ? 1 : 0));
        conn_end();
    }

    big_reset();
    fake_add_file("mass0:/BIG/x.bin", 10ull * CH, 5);
    conn_read("mass0:/BIG/x.bin", 0, CH, chunk_out);
    fake_read_fails_at = 2;
    expect_status("the stick: a read that opens the file at another offset, failing",
                  conn_read("mass0:/BIG/x.bin", 5 * CH, CH, chunk_out), -EIO);
    check("closes the kept file and the one it opened", fake_handles_open() == 0 && kept.handle < 0 && fake_read_opens == 2);
}

// The kept .part's close that fails on the stick it was written on deletes it, but never one on its name's cluster chain
// (paths_remove_checked): a .part made so here, as a commit's last rename cut short leaves it, stays with its name, both
// untouched, and stays this connection's.
static void test_kept_end_twins(void)
{
    big_reset();
    fake_add_file("mass0:/BIG/y.bin", 100, 4);
    for (u32 c = 0; c < 3; c++)
        conn_write("mass0:/BIG/y.bin", 0, c * CH, chunk_in, CH);
    fake_same_chain("mass0:/BIG/y.bin.part", "mass0:/BIG/y.bin");
    int changes = fake_changes;
    fake_close_status = -EIO;
    expect_status("a failed close of the kept .part, on its name's chain", conn_end(), -EIO);
    fake_close_status = 0;
    check("deletes neither name, nothing open", fake_has("mass0:/BIG/y.bin.part") && fake_size("mass0:/BIG/y.bin") == 100
                                                    && fake_tag("mass0:/BIG/y.bin") == 4 && fake_changes == changes
                                                    && fake_handles_open() == 0);
    check("the .part, not deleted, stays this connection's", conn_part_open);
}

// A short write, a failed write, a failed close at a stretch's end and at the commit each delete the .part and end the
// transfer, with the status they had before, nothing left open.
static void test_kept_failures(void)
{
    struct
    {
        const char *name;
        u32 at; // the chunk that fails
        int write_short;
        int write_status;
        int close_status;
        int expected;
    } cases[] = {
        {"a short write", 3, 1, 0, 0, -ENOSPC},
        {"a failed write", 3, 0, -EIO, 0, -EIO},
        {"a failed close at a stretch's end", 15, 0, 0, -EIO, -EIO},
    };
    char name[160];
    for (size_t i = 0; i < sizeof(cases) / sizeof(cases[0]); i++)
    {
        big_reset();
        int all = 1;
        for (u32 c = 0; c < cases[i].at; c++)
            all = all && conn_write("mass0:/BIG/y.bin", 0, c * CH, chunk_in, CH) == 0;
        fake_write_short = cases[i].write_short;
        fake_write_status = cases[i].write_status;
        fake_close_status = cases[i].close_status;
        expect_status(cases[i].name, all ? conn_write("mass0:/BIG/y.bin", 0, cases[i].at * CH, chunk_in, CH) : 1,
                      cases[i].expected);
        fake_write_short = 0;
        fake_write_status = 0;
        fake_close_status = 0;
        snprintf(name, sizeof(name), "%s: the .part gone, nothing open, the transfer over", cases[i].name);
        check(name, !fake_has("mass0:/BIG/y.bin.part") && fake_handles_open() == 0 && kept.handle < 0
                        && !conn_part_open && fake_busy_changes == 0);
        snprintf(name, sizeof(name), "%s: the next chunk", cases[i].name);
        expect_status(name, conn_write("mass0:/BIG/y.bin", 0, (cases[i].at + 1) * CH, chunk_in, CH), -EINVAL);
    }

    // At the commit: an old file stays as it was, with no .bak.
    big_reset();
    fake_add_file("mass0:/BIG/y.bin", 100, 9);
    for (u32 c = 0; c < 5; c++)
        conn_write("mass0:/BIG/y.bin", 0, c * CH, chunk_in, CH);
    fake_close_status = -EIO;
    expect_status("a failed close at the commit", conn_commit("mass0:/BIG/y.bin", 5 * CH), -EIO);
    fake_close_status = 0;
    check("the commit: the .part gone, the old file as it was, nothing open",
          !fake_has("mass0:/BIG/y.bin.part") && fake_size("mass0:/BIG/y.bin") == 100 && fake_tag("mass0:/BIG/y.bin") == 9
              && !fake_has("mass0:/BIG/y.bin.bak") && fake_handles_open() == 0 && fake_busy_changes == 0);
    expect_status("the commit once more", conn_commit("mass0:/BIG/y.bin", 5 * CH), -ENOENT);

    // At another command, on the stick it was written on: the .part gone, and with it the transfer, which a later chunk
    // can't go on.
    big_reset();
    for (u32 c = 0; c < 5; c++)
        conn_write("mass0:/BIG/y.bin", 0, c * CH, chunk_in, CH);
    fake_close_status = -EIO;
    expect_status("a failed close at another command", conn_end(), -EIO);
    fake_close_status = 0;
    check("another command: the .part gone, the transfer over, nothing open",
          !fake_has("mass0:/BIG/y.bin.part") && !conn_part_open && fake_handles_open() == 0);
    expect_status("another command: the next chunk", conn_write("mass0:/BIG/y.bin", 0, 5 * CH, chunk_in, CH), -EINVAL);
    check("another command: the next chunk makes nothing", !fake_has("mass0:/BIG/y.bin.part") && fake_handles_open() == 0);
}

// The stick taken out, or another put in, between two chunks: the chunk gets -ENODEV or -ESTALE, the file kept open is
// closed and never used again (its close fails, as FatFs's of a volume gone), and nothing on another stick is touched. A.
// part so left stays the connection's, and goes once the same stick is back.
static void test_kept_stick(void)
{
    // Reads.
    big_reset();
    fake_add_file("mass0:/BIG/x.bin", 40ull * CH, 5);
    for (u32 c = 0; c < 3; c++)
        conn_read("mass0:/BIG/x.bin", c * CH, CH, chunk_out);
    step_stick_in = 0;
    step_ready_status = -ENODEV;
    fake_close_status = -EIO;
    expect_status("a read, the stick taken out", conn_read("mass0:/BIG/x.bin", 3 * CH, CH, chunk_out), -ENODEV);
    check("its file closed", fake_handles_open() == 0 && kept.handle < 0);
    step_stick_in = 1;
    step_ready_status = 0;
    fake_close_status = 0;
    expect_status("the stick put back: the read", conn_read("mass0:/BIG/x.bin", 3 * CH, CH, chunk_out), CH);
    check("opens it anew", fake_read_opens == 2 && same_bytes(chunk_out, 3ull * CH, CH, 5));
    step_mark_now.serial++;
    fake_close_status = -EIO;
    expect_status("a read, another stick put in", conn_read("mass0:/BIG/x.bin", 4 * CH, CH, chunk_out), -ESTALE);
    check("its file closed, as the swap noted", fake_handles_open() == 0 && step_stick.swapped);
    fake_close_status = 0;

    // Writes.
    big_reset();
    for (u32 c = 0; c < 3; c++)
        conn_write("mass0:/BIG/y.bin", 0, c * CH, chunk_in, CH);
    step_stick_in = 0;
    step_ready_status = -ENODEV;
    fake_close_status = -EIO;
    int changes = fake_changes;
    expect_status("a write, the stick taken out", conn_write("mass0:/BIG/y.bin", 0, 3 * CH, chunk_in, CH), -ENODEV);
    check("its .part closed, nothing deleted where no stick is, the .part still this connection's",
          fake_handles_open() == 0 && fake_has("mass0:/BIG/y.bin.part") && fake_changes == changes && conn_part_open);
    step_stick_in = 1;
    step_ready_status = 0;
    fake_close_status = 0;
    expect_status("the stick put back: the next chunk", conn_write("mass0:/BIG/y.bin", 0, 3 * CH, chunk_in, CH), -EINVAL);
    check("finds the .part shorter than its offset and deletes it, the transfer over",
          !fake_has("mass0:/BIG/y.bin.part") && fake_handles_open() == 0 && !conn_part_open);

    // Another command while the stick is out: its close fails, the .part stays this connection's, and the connection's end
    // deletes it once the same stick is back, as cut table row 1 has it.
    big_reset();
    for (u32 c = 0; c < 3; c++)
        conn_write("mass0:/BIG/y.bin", 0, c * CH, chunk_in, CH);
    step_stick_in = 0;
    step_ready_status = -ENODEV;
    fake_close_status = -EIO;
    changes = fake_changes;
    expect_status("another command, the stick taken out: the .part's close", conn_end(), -EIO);
    check("nothing deleted where no stick is, the .part still this connection's",
          fake_handles_open() == 0 && fake_has("mass0:/BIG/y.bin.part") && fake_changes == changes && conn_part_open);
    step_stick_in = 1;
    step_ready_status = 0;
    fake_close_status = 0;
    conn_close();
    check("the same stick back: the connection's end deletes the .part",
          !fake_has("mass0:/BIG/y.bin.part") && fake_handles_open() == 0 && fake_busy_changes == 0);

    big_reset();
    for (u32 c = 0; c < 3; c++)
        conn_write("mass0:/BIG/y.bin", 0, c * CH, chunk_in, CH);
    step_mark_now.serial++;
    fake_close_status = -EIO;
    changes = fake_changes;
    expect_status("a write, another stick put in", conn_write("mass0:/BIG/y.bin", 0, 3 * CH, chunk_in, CH), -ESTALE);
    check("its .part closed, nothing on the other stick touched", fake_handles_open() == 0
                                                                     && fake_has("mass0:/BIG/y.bin.part")
                                                                     && fake_changes == changes);
    fake_close_status = 0;
    expect_status("the commit there", conn_commit("mass0:/BIG/y.bin", 3 * CH), -ESTALE);
    check("touches nothing", fake_has("mass0:/BIG/y.bin.part") && fake_changes == changes);
    conn_close();
    check("nor does the connection's end there", fake_has("mass0:/BIG/y.bin.part") && fake_changes == changes);

    // Another stick at the commit of a .part kept open: -ESTALE, nothing touched.
    big_reset();
    for (u32 c = 0; c < 3; c++)
        conn_write("mass0:/BIG/y.bin", 0, c * CH, chunk_in, CH);
    step_mark_now.serial++;
    fake_close_status = -EIO;
    changes = fake_changes;
    expect_status("a commit, another stick put in", conn_commit("mass0:/BIG/y.bin", 3 * CH), -ESTALE);
    check("its .part closed, nothing touched", fake_handles_open() == 0 && fake_has("mass0:/BIG/y.bin.part")
                                                   && fake_changes == changes);
    fake_close_status = 0;
}

// A read that fails, or comes short, closes the file (FatFs keeps the error on its handle); the next read opens it again,
// so reading again gives the whole file.
static void test_kept_read_again(void)
{
    big_reset();
    fake_add_file("mass0:/BIG/x.bin", 10ull * CH, 5);
    fake_read_fails_at = 4;
    int all = 1;
    for (u32 c = 0; c < 3; c++)
        all = all && conn_read("mass0:/BIG/x.bin", c * CH, CH, chunk_out) == CH;
    expect_status("a read that fails", conn_read("mass0:/BIG/x.bin", 3 * CH, CH, chunk_out), -EIO);
    check("closes the file", fake_handles_open() == 0 && kept.handle < 0);
    for (u32 c = 3; c <= 10; c++)
    {
        int got = conn_read("mass0:/BIG/x.bin", c * CH, CH, chunk_out);
        all = all && got == (c < 10 ? CH : 0) && same_bytes(chunk_out, (u64)c * CH, got, 5);
    }
    check("read again, the whole file", all && fake_read_opens == 2 && fake_handles_open() == 0);

    big_reset();
    fake_add_file("mass0:/BIG/x.bin", 10ull * CH, 5);
    fake_read_short_at = 3;
    conn_read("mass0:/BIG/x.bin", 0, CH, chunk_out);
    conn_read("mass0:/BIG/x.bin", CH, CH, chunk_out);
    expect_status("a read that comes short", conn_read("mass0:/BIG/x.bin", 2 * CH, CH, chunk_out), CH / 2);
    check("closes the file", fake_handles_open() == 0 && kept.handle < 0);
    all = 1;
    for (u32 c = 0; c <= 10; c++)
    {
        int got = conn_read("mass0:/BIG/x.bin", c * CH, CH, chunk_out);
        all = all && got == (c < 10 ? CH : 0) && same_bytes(chunk_out, (u64)c * CH, got, 5);
    }
    check("read once more, the whole file", all && fake_read_opens == 2 && fake_handles_open() == 0);
}

// Chunks at 2 GiB less 64 KiB, at 2 GiB, and at 4 GiB less 64 KiB, read and written, on the hard disk and the stick: a file
// of up to 4 GiB less a byte reads and writes whole.
static void test_big_positions(void)
{
    static const u64 places[] = {2 * GIB - CH, 2 * GIB, 4 * GIB - CH};
    char name[160];
    for (int d = 0; d < 2; d++)
    {
        for (size_t p = 0; p < sizeof(places) / sizeof(places[0]); p++)
        {
            u32 length = places[p] + CH > 4 * GIB - 1 ? CH - 1 : CH;
            big_reset();
            fake_add_file(big_files[d], 4 * GIB - 1, 7);
            int got = conn_read(big_texts[d], (u32)places[p], length, chunk_out);
            snprintf(name, sizeof(name), "%s: a read at %llu", big_places[d], (unsigned long long)places[p]);
            check(name, got == (int)length && same_bytes(chunk_out, places[p], got, 7));
            got = conn_read(big_texts[d], (u32)places[p] + length, CH, chunk_out);
            snprintf(name, sizeof(name), "%s: the next read after %llu", big_places[d], (unsigned long long)places[p]);
            check(name, places[p] + length + CH <= 4 * GIB - 1 ? got == CH && same_bytes(chunk_out, places[p] + length, got, 7)
                                                               : got == 0);

            // The .part this connection wrote so far, of that size, and a chunk at its end, then one more where there is room.
            big_reset();
            fake_add_file(big_parts[d], places[p], 6);
            conn_part_file = must_parse(big_texts[d]);
            conn_part_open = 1;
            fake_check_bytes = 6;
            fill(chunk_in, places[p], length, 6);
            snprintf(name, sizeof(name), "%s: a write at %llu", big_places[d], (unsigned long long)places[p]);
            expect_status(name, conn_write(big_texts[d], PATHS_FLAG_CONFIRMED, (u32)places[p], chunk_in, length), 0);
            u64 end = places[p] + length;
            if (end + CH <= 4 * GIB - 1)
            {
                fill(chunk_in, end, CH, 6);
                snprintf(name, sizeof(name), "%s: the next write after %llu", big_places[d], (unsigned long long)places[p]);
                expect_status(name, conn_write(big_texts[d], PATHS_FLAG_CONFIRMED, (u32)end, chunk_in, CH), 0);
                end += CH;
            }
            snprintf(name, sizeof(name), "%s: the commit of %llu bytes", big_places[d], (unsigned long long)end);
            expect_status(name, conn_commit(big_texts[d], (u32)end), 0);
            int at = fake_find(big_files[d]);
            check(name, at >= 0 && fake[at].size == end && fake_byte_errors == 0 && fake_handles_open() == 0);
        }
    }
}

// A chunk that goes on looks up no name and asks no kind: Pokémon/x.bin, beside 2,000 files, is found by its listing once,
// as the transfer starts, where every chunk listed the stick's root before.
static void test_kept_no_lookups(void)
{
    char file[40];
    big_reset();
    step_exact_lists = 1;
    for (int i = 0; i < 2000; i++)
    {
        snprintf(file, sizeof(file), "mass0:/F%04d.BIN", i);
        fake_add_file(file, 10, 1);
    }
    fake_add("mass0:/Pok\xC3\xA9mon", 1);
    fake_add_file("mass0:/Pok\xC3\xA9mon/x.bin", 40ull * CH, 5);
    expect_status("the first chunk", conn_read("mass0:/Pok%C3%A9mon/x.bin", 0, CH, chunk_out), CH);
    int entries = fake_entries;
    int kinds = fake_kinds;
    check("lists the root to find Pokémon", entries > 2000);
    int all = 1;
    for (u32 c = 1; c < 40; c++)
        all = all && conn_read("mass0:/Pok%C3%A9mon/x.bin", c * CH, CH, chunk_out) == CH;
    check("the chunks that go on list nothing and ask no kind", all && fake_entries == entries && fake_kinds == kinds);

    // A write's stretch (16 MiB, here 16 chunks) ends with a close, and the next chunk opens the .part as a new chunk does,
    // its names looked up again: once a stretch, not once a chunk.
    expect_status("a write's first chunk", conn_write("mass0:/Pok%C3%A9mon/y.bin", 0, 0, chunk_in, CH), 0);
    entries = fake_entries;
    kinds = fake_kinds;
    all = 1;
    for (u32 c = 1; c < 16; c++)
        all = all && conn_write("mass0:/Pok%C3%A9mon/y.bin", 0, c * CH, chunk_in, CH) == 0;
    check("the write's chunks that go on list nothing and ask no kind", all && fake_entries == entries && fake_kinds == kinds);
    expect_status("the chunk after the stretch", conn_write("mass0:/Pok%C3%A9mon/y.bin", 0, 16 * CH, chunk_in, CH), 0);
    check("looks the names up once more", fake_entries > entries + 2000);
    entries = fake_entries;
    for (u32 c = 17; c < 32; c++)
        all = all && conn_write("mass0:/Pok%C3%A9mon/y.bin", 0, c * CH, chunk_in, CH) == 0;
    check("and the next stretch's chunks list nothing", all && fake_entries == entries && fake_kinds == kinds);
    for (u32 c = 32; c < 40; c++)
        all = all && conn_write("mass0:/Pok%C3%A9mon/y.bin", 0, c * CH, chunk_in, CH) == 0;
    expect_status("its commit", conn_commit("mass0:/Pok%C3%A9mon/y.bin", 40 * CH), 0);
    check("whole", fake_size("mass0:/Pok\xC3\xA9mon/y.bin") == 40L * CH && fake_handles_open() == 0);
}

// A chunk that goes on is judged as every chunk: one without the yes a Confirm file needs is refused with the guard's
// reason, its .part closed but kept for the next chunk, which opens it again and goes on.
static void test_kept_judged(void)
{
    big_reset();
    add(setup.configs, &setup.config_count, "mass0:/FREEMCB.CNF");
    for (u32 c = 0; c < 3; c++)
        conn_write("mass0:/FREEMCB.CNF", PATHS_FLAG_CONFIRMED, c * CH, chunk_in, CH);
    expect_status("a chunk without the yes", conn_write("mass0:/FREEMCB.CNF", 0, 3 * CH, chunk_in, CH), -ECANCELED);
    check("refused with the guard's reason, the .part closed and kept", conn_reason[0] != '\0' && fake_handles_open() == 0
                                                                           && fake_size("mass0:/FREEMCB.CNF.part") == 3 * CH
                                                                           && conn_part_open);
    int opens = fake_write_opens;
    expect_status("the chunk with it", conn_write("mass0:/FREEMCB.CNF", PATHS_FLAG_CONFIRMED, 3 * CH, chunk_in, CH), 0);
    expect_status("the next", conn_write("mass0:/FREEMCB.CNF", PATHS_FLAG_CONFIRMED, 4 * CH, chunk_in, CH), 0);
    check("opens it again once and goes on", fake_write_opens == opens + 1);
    expect_status("its commit", conn_commit("mass0:/FREEMCB.CNF", 5 * CH), 0);

    // An install opened between two chunks: -EBUSY, the .part closed and kept.
    big_reset();
    for (u32 c = 0; c < 3; c++)
        conn_write("mass0:/BIG/y.bin", 0, c * CH, chunk_in, CH);
    step_busy_now = 1;
    expect_status("a chunk while an install is open", conn_write("mass0:/BIG/y.bin", 0, 3 * CH, chunk_in, CH), -EBUSY);
    step_busy_now = 0;
    check("the .part closed and kept", fake_handles_open() == 0 && fake_size("mass0:/BIG/y.bin.part") == 3 * CH
                                           && conn_part_open);
    expect_status("the chunk once the install is over", conn_write("mass0:/BIG/y.bin", 0, 3 * CH, chunk_in, CH), 0);
    conn_close();
    check("the connection's end deletes the .part, closed first", !fake_has("mass0:/BIG/y.bin.part")
                                                                     && fake_handles_open() == 0 && fake_busy_changes == 0);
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
    test_commit_over_cut();
    test_empty_commits();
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
    test_setup_stick();
    test_prepare();
    test_card_format_rule();
    test_walk_stamps();
    test_stick_mark();
    test_stick_steps();
    test_stick_count();
    test_twin_limits();
    test_walk_path_limit();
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
    test_leading_space();
    test_listings_cut();
    test_twins();
    test_stick_utf8();
    test_walk_moves_on();
    test_twin_commits();
    test_twin_folders();
    test_twin_renames();
    test_rename_case();
    test_write_case();
    test_twin_suffix_names();
    test_later_chunks();
    test_part_end();
    test_marked();
    test_folder_for_file();
    test_device_access();
    test_walk_reads();
    test_walk_lies_before_keeps();
    test_walk_remove_stamps();
    test_tree_stick();
    test_kept_reads();
    test_kept_writes();
    test_kept_breaks();
    test_kept_belongs();
    test_kept_read_close_fails();
    test_opened_read_fails();
    test_kept_end_twins();
    test_kept_failures();
    test_kept_stick();
    test_kept_read_again();
    test_big_positions();
    test_kept_no_lookups();
    test_kept_judged();
    test_delete_steps();
    test_delete_steps_bound();

    if (failures)
    {
        printf("paths: %d failure(s)\n", failures);
        return 1;
    }
    printf("paths: all passed\n");
    return 0;
}
