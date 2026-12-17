// Tests of guard.c built for the PC: `make -C ps2 test`.

#include "guard.h"

#include <errno.h>
#include <stdio.h>
#include <stdlib.h>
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

static void expect_parse(const char *text, enum guard_device device, const char *partition, const char *inner)
{
    struct guard_path path = must_parse(text);
    if (path.device != device || strcmp(path.partition, partition) != 0 || strcmp(path.inner, inner) != 0)
    {
        printf("FAIL %s: got partition \"%s\" inner \"%s\", expected \"%s\" and \"%s\"\n", text, path.partition,
               path.inner, partition, inner);
        failures++;
    }
}

static void expect_invalid(const char *name, const char *text)
{
    struct guard_path path;
    check(name, guard_parse(text, &path) == -EINVAL);
}

static void expect_format(const char *text, const char *expected)
{
    char out[GUARD_PATH_MAX + 1];
    struct guard_path path = must_parse(text);
    if (guard_format(&path, out, sizeof(out)) != 0 || strcmp(out, expected) != 0)
    {
        printf("FAIL format of %s: \"%s\", expected \"%s\"\n", text, out, expected);
        failures++;
    }
}

static struct guard_setup new_setup(void)
{
    struct guard_setup setup;
    memset(&setup, 0, sizeof(setup));
    strcpy(setup.opl_partition, "+OPL");
    return setup;
}

static void expect_class(const struct guard_setup *setup, const char *text, enum guard_op op, enum guard_class expected)
{
    char reason[GUARD_REASON_MAX];
    struct guard_path path = must_parse(text);
    enum guard_class got = guard_classify(setup, &path, op, reason, sizeof(reason));
    if (got != expected)
    {
        printf("FAIL %s: class %d, expected %d\n", text, (int)got, (int)expected);
        failures++;
    }
    else if (expected != GUARD_FREE && reason[0] == '\0')
    {
        printf("FAIL %s: no reason\n", text);
        failures++;
    }
}

static void expect_never(const struct guard_setup *setup, const char *text)
{
    expect_class(setup, text, GUARD_WRITE, GUARD_NEVER);
}

static void expect_boot(const struct guard_setup *setup, const char *text, enum guard_class expected)
{
    char reason[GUARD_REASON_MAX];
    struct guard_path path = must_parse(text);
    enum guard_class got = guard_classify_boot(setup, &path, reason, sizeof(reason));
    if (got != expected)
    {
        printf("FAIL boot %s: class %d, expected %d\n", text, (int)got, (int)expected);
        failures++;
    }
    else if (expected != GUARD_FREE && (reason[0] == '\0' || strstr(reason, "yet") != NULL))
    {
        printf("FAIL boot %s: reason \"%s\" is empty or the scope reason\n", text, reason);
        failures++;
    }
}

static void add_path(struct guard_path *list, int *count, const char *text)
{
    list[(*count)++] = must_parse(text);
}

static void test_parse(void)
{
    expect_parse("hdd0:+OPL/APPS/wLaunchELF/BOOT.ELF", GUARD_HDD, "+OPL", "APPS/wLaunchELF/BOOT.ELF");
    expect_parse("hdd0:+OPL/APPS//x/", GUARD_HDD, "+OPL", "APPS/x");
    expect_parse("HDD0:+OPL", GUARD_HDD, "+OPL", "");
    expect_parse("mc0:/BOOT/BOOT.ELF", GUARD_MC0, "", "BOOT/BOOT.ELF");
    expect_parse("MC1:/a", GUARD_MC1, "", "a");
    expect_parse("Mass0:/My Games (2)/x_y-z+1.iso", GUARD_MASS, "", "My Games (2)/x_y-z+1.iso");
    expect_parse("mass0:/", GUARD_MASS, "", "");

    expect_invalid("dot dot", "hdd0:+OPL/../x");
    expect_invalid("dot", "hdd0:+OPL/./x");
    expect_invalid("comma", "mc0:/a,b");
    expect_invalid("no partition", "hdd0:");
    expect_invalid("empty partition", "hdd0:/x");
    expect_invalid("unknown device", "usb0:/x");
    expect_invalid("mc without slash", "mc0:x");
    expect_invalid("no device", "+OPL/x");

    // FatFs drops a name's trailing dots and spaces, so "RESCUE.ELF." would make RESCUE.ELF: refused on every
    // device, in the partition too. A dot or space inside a name, or at its start, is kept.
    expect_invalid("trailing dot on the stick", "mass0:/RESCUE.ELF.");
    expect_invalid("trailing space on the stick", "mass0:/RESCUE.ELF ");
    expect_invalid("trailing dots", "mass0:/PS2BBL/CONFIG.INI..");
    expect_invalid("trailing dot in a folder", "mass0:/PS2BBL./CONFIG.INI");
    expect_invalid("trailing space in a folder", "mc0:/SYS-CONF /FREEMCB.CNF");
    expect_invalid("trailing dot on a card", "mc1:/BOOT/BOOT.ELF.");
    expect_invalid("trailing dot on the disk", "hdd0:+OPL/APPS/x.");
    expect_invalid("trailing space in a partition", "hdd0:+OPL /APPS");
    expect_invalid("trailing dot in a partition", "hdd0:+OPL.");
    expect_parse("mass0:/.hidden/a b.txt", GUARD_MASS, "", ".hidden/a b.txt");
    expect_parse("mass0:/ x", GUARD_MASS, "", " x");
    struct guard_path launcher;
    int both = 0;
    int wild = 0;
    check("a launcher's path with a trailing dot", guard_from_launcher("mass:/RESCUE.ELF.", &launcher, &both, &wild) == -EINVAL);
    // A memory card's driver keeps the dots and spaces a name ends in, so a launcher may name such a file there, and Loadout
    // Bay can reach it (a name of nothing but them stays refused, as guard_decode refuses it); the stick and the disk drop them.
    check("a launcher's card path with a trailing dot", guard_from_launcher("mc0:/APPS/ULE.", &launcher, &both, &wild) == 0
                                                            && launcher.device == GUARD_MC0
                                                            && strcmp(launcher.inner, "APPS/ULE.") == 0 && !both && !wild);
    check("a launcher's card path with a trailing space", guard_from_launcher("mc?:/APPS /ULE.ELF", &launcher, &both, &wild) == 0
                                                              && strcmp(launcher.inner, "APPS /ULE.ELF") == 0 && both);
    check("a launcher's card path, a folder of dots", guard_from_launcher("mc1:/.../ULE.ELF", &launcher, &both, &wild) == -EINVAL);
    check("a launcher's card path, dot dot and a space", guard_from_launcher("mc1:/.. /ULE.ELF", &launcher, &both, &wild) == -EINVAL);
    check("a launcher's disk path with a trailing dot",
          guard_from_launcher("hdd0:+OPL:pfs:/APPS/ULE.", &launcher, &both, &wild) == -EINVAL);
    check("a launcher's partition with a trailing dot",
          guard_from_launcher("hdd0:+OPL.:pfs:/APPS/ULE.ELF", &launcher, &both, &wild) == -EINVAL);

    char text[400];
    strcpy(text, "hdd0:+OPL/");
    memset(text + 10, 'a', 65);
    text[75] = '\0';
    expect_invalid("65-character segment", text);
    memset(text + 10, 'a', 64);
    text[74] = '\0';
    struct guard_path path;
    check("64-character segment", guard_parse(text, &path) == 0);

    // The whole text is capped at 255 bytes: four 49-character segments with slashes, then a last one.
    strcpy(text, "mc0:/");
    char *at = text + 5;
    for (int i = 0; i < 4; i++)
    {
        memset(at, 'c', 49);
        at += 49;
        *at++ = '/';
    }
    memset(at, 'd', 50);
    at[50] = '\0';
    check("255-byte path", strlen(text) == 255 && guard_parse(text, &path) == 0);
    at[50] = 'd';
    at[51] = '\0';
    check("256-byte path", strlen(text) == 256);
    expect_invalid("256-byte path is refused", text);

    expect_format("hdd0:+OPL/APPS//x/", "hdd0:+OPL/APPS/x");
    expect_format("HDD0:+OPL", "hdd0:+OPL");
    expect_format("MC0:/a/b", "mc0:/a/b");
    expect_format("mc1:/", "mc1:/");
    expect_format("MASS0:/x", "mass0:/x");

    char tiny[8];
    path = must_parse("hdd0:+OPL/APPS/x");
    check("format too small", guard_format(&path, tiny, sizeof(tiny)) != 0);
}

static void test_never(void)
{
    struct guard_setup setup = new_setup();
    static const char *const never[] = {
        "hdd0:__mbr/x",
        "HDD0:__System/OSD/osdmain.elf",
        "hdd0:__system/fsck/fsck.elf",
        "hdd0:__sysconf/FMCB/USBD.IRX",
        "hdd0:__sysconf/PS2BBL/x.ELF",
        "hdd0:__net/x",
        "hdd0:__contents/x",
        "hdd0:__linux.4/x",
        "hdd0:__.POPS/x",
        "hdd0:PP.SLUS-21269.HDL.Bully/x",
        "mc0:/BAEXEC-SYSTEM/osdmain.elf",
        "mc1:/BIEXEC-SYSTEM/x",
        "mc0:/BEEXEC-DVDPLAYER/x",
        "mc0:/BADATA-SYSTEM/x",
        "mc0:/SYS-CONF/USBD.IRX",
        "mc0:/SYS-CONF/FMCBUINST.dat",
        "mc0:/OPENTUNA/icon.icn",
        "mc0:/BXEXEC-FUNTUNA/x",
        "mc0:/SYS-CONF/osdsys.bin",
        "mc1:/sys-conf/OSDSYS.BIN",
        "mc0:/SYS-CONF/endvdpl.irx",
        "mc0:/SYS-CONF/uninstall.dat",
        "mc0:/PS2BBL/BDM.IRX",
        "mc1:/ps2bbl/usbmass_bd.irx",
        "mass0:/RESCUE.ELF",
    };
    // Under guard_classify most of these are Never by the project-1 scope alone, so each one also goes
    // through guard_classify_boot, which has no scope rule: that tests the rule itself.
    for (size_t i = 0; i < sizeof(never) / sizeof(never[0]); i++)
    {
        expect_never(&setup, never[i]);
        expect_boot(&setup, never[i], GUARD_NEVER);
    }
    expect_never(&setup, "hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf");
    expect_never(&setup, "hdd0:+opl/apps/loadout-bay/LOADOUT-BAY.ELF");

    // Other spellings of Never places.
    expect_boot(&setup, "HDD0:__System/OSD/osdmain.elf", GUARD_NEVER);
    expect_boot(&setup, "hdd0:__system//osd/x", GUARD_NEVER);
    expect_boot(&setup, "hdd0:__sysconf/FMCB/USBD.IRX/", GUARD_NEVER);
    expect_boot(&setup, "MC0:/baexec-system/OSDMAIN.ELF", GUARD_NEVER);

    // Whatever the operation, not only a write.
    expect_class(&setup, "hdd0:__system/osd/osdmain.elf", GUARD_DELETE, GUARD_NEVER);
    expect_class(&setup, "hdd0:__system/osd/osdmain.elf", GUARD_RENAME_FROM, GUARD_NEVER);
    expect_class(&setup, "hdd0:__system/osd/osdmain.elf", GUARD_MKDIR, GUARD_NEVER);
    expect_class(&setup, "hdd0:__system/osd/osdmain.elf", GUARD_READ, GUARD_FREE);
    expect_class(&setup, "mc0:/BAEXEC-SYSTEM/osdmain.elf", GUARD_READ, GUARD_FREE);

    // The USB stick's other launcher files.
    static const char *const stick[] = {"mass0:/PS2BBL/CONFIG.INI", "mass0:/freemcb.cnf", "mass0:/FUNTUNA.CNF"};
    for (size_t i = 0; i < sizeof(stick) / sizeof(stick[0]); i++)
    {
        expect_never(&setup, stick[i]);
        expect_boot(&setup, stick[i], GUARD_NEVER);
    }
    expect_class(&setup, "mass0:/rescue.elf", GUARD_READ, GUARD_FREE);
}

static void test_scope_and_bay(void)
{
    struct guard_setup setup = new_setup();
    char reason[GUARD_REASON_MAX];
    struct guard_path path = must_parse("hdd0:__common/OPL/x");
    check("scope Never", guard_classify(&setup, &path, GUARD_WRITE, reason, sizeof(reason)) == GUARD_NEVER);
    check("scope reason says yet", strstr(reason, "yet") != NULL);
    // Memory cards and the USB stick are in scope; other partitions on the disk are not yet.
    path = must_parse("hdd0:__common/APPS/x");
    check("__common/APPS Never", guard_classify(&setup, &path, GUARD_WRITE, reason, sizeof(reason)) == GUARD_NEVER);
    path = must_parse("mc0:/APPS/x");
    check("a card is in scope", guard_classify(&setup, &path, GUARD_WRITE, reason, sizeof(reason)) == GUARD_CONFIRM);
    check("a card's reason is not the scope's", strstr(reason, "yet") == NULL);
    expect_class(&setup, "mass0:/APPS/x", GUARD_WRITE, GUARD_FREE);

    expect_class(&setup, "hdd0:+OPL/APPS/wLaunchELF/BOOT.ELF", GUARD_WRITE, GUARD_FREE);
    expect_class(&setup, "hdd0:+opl/APPS/wLaunchELF/BOOT.ELF", GUARD_WRITE, GUARD_FREE);
    expect_class(&setup, "hdd0:__common/OPL/x", GUARD_READ, GUARD_FREE);

    expect_class(&setup, "hdd0:+OPL/APPS/Loadout-Bay/x", GUARD_RENAME_TO, GUARD_NEVER);
    expect_class(&setup, "hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf", GUARD_RENAME_FROM, GUARD_NEVER);
    expect_class(&setup, "hdd0:+OPL/APPS/Loadout-Bay", GUARD_DELETE, GUARD_NEVER);
    expect_class(&setup, "hdd0:+OPL/APPS/Loadout-Bay2/x", GUARD_WRITE, GUARD_FREE);

    // In a partition whose name doesn't start with '+', OPL's folders are in OPL/, and Loadout Bay with them.
    struct guard_setup common = new_setup();
    strcpy(common.opl_partition, "__common");
    expect_class(&common, "hdd0:__common/OPL/APPS/Loadout-Bay/loadout-bay.elf", GUARD_WRITE, GUARD_NEVER);
    expect_class(&common, "hdd0:__common/opl/apps/loadout-bay/x", GUARD_RENAME_TO, GUARD_NEVER);
    expect_class(&common, "hdd0:__common/OPL", GUARD_DELETE, GUARD_NEVER);
    expect_class(&common, "hdd0:__common/OPL/APPS", GUARD_RENAME_FROM, GUARD_NEVER);
    expect_class(&common, "hdd0:__common/APPS/Loadout-Bay/x", GUARD_WRITE, GUARD_NEVER);
    expect_class(&common, "hdd0:__common/OPL/APPS/wLaunchELF/BOOT.ELF", GUARD_WRITE, GUARD_FREE);
    expect_boot(&common, "hdd0:__common/OPL/APPS/Loadout-Bay/loadout-bay.elf", GUARD_FREE);

    check("name ok", guard_name_ok("OPNPS2LD.ELF") && guard_name_ok("My Games (2)") && guard_name_ok(".x"));
    check("name not ok", !guard_name_ok("") && !guard_name_ok(".") && !guard_name_ok("..") && !guard_name_ok("a/b")
                             && !guard_name_ok("a[1]") && !guard_name_ok(NULL) && !guard_name_ok("...")
                             && !guard_name_ok("a.") && !guard_name_ok("a "));
    char long_name[70];
    memset(long_name, 'a', 65);
    long_name[65] = '\0';
    check("65-character name", !guard_name_ok(long_name));
    long_name[64] = '\0';
    check("64-character name", guard_name_ok(long_name));
    check("char ok", guard_char_ok('(') && guard_char_ok(' ') && !guard_char_ok('[') && !guard_char_ok('/'));

    // An APA-Jail disk changes nothing for OPL's partition files (the install fence is elsewhere).
    setup.apa_jail = 1;
    expect_class(&setup, "hdd0:+OPL/APPS/wLaunchELF/BOOT.ELF", GUARD_WRITE, GUARD_FREE);

    // Without an OPL partition nothing on the disk may be changed.
    struct guard_setup none = new_setup();
    none.opl_partition[0] = '\0';
    expect_never(&none, "hdd0:+OPL/APPS/x");
}

static void test_confirm(void)
{
    struct guard_setup setup = new_setup();
    add_path(setup.confirm, &setup.confirm_count, "hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF");
    static const enum guard_op ops[] = {GUARD_WRITE, GUARD_DELETE, GUARD_RENAME_FROM, GUARD_RENAME_TO};
    for (size_t i = 0; i < sizeof(ops) / sizeof(ops[0]); i++)
        expect_class(&setup, "hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF", ops[i], GUARD_CONFIRM);
    expect_class(&setup, "hdd0:+opl/apps/opl/opnps2ld.elf", GUARD_WRITE, GUARD_CONFIRM);
    expect_class(&setup, "hdd0:+OPL/APPS/OPL/OTHER.ELF", GUARD_WRITE, GUARD_FREE);
    expect_class(&setup, "hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF", GUARD_READ, GUARD_FREE);

    // A launcher's config is Confirm even inside __sysconf; making things beside it stays Never.
    struct guard_setup configs = new_setup();
    add_path(configs.configs, &configs.config_count, "hdd0:__sysconf/FMCB/FREEHDB.CNF");
    expect_class(&configs, "hdd0:__sysconf/FMCB/FREEHDB.CNF", GUARD_WRITE, GUARD_CONFIRM);
    expect_class(&configs, "hdd0:__sysconf/FMCB/FREEHDB.CNF", GUARD_DELETE, GUARD_CONFIRM);
    expect_class(&configs, "hdd0:__sysconf/FMCB/NEW", GUARD_MKDIR, GUARD_NEVER);
    expect_class(&configs, "hdd0:__sysconf/FMCB/OTHER.CNF", GUARD_WRITE, GUARD_NEVER);

    // A launcher driver the config names is Never, even where the rest is Free.
    struct guard_setup drivers = new_setup();
    add_path(drivers.never, &drivers.never_count, "hdd0:+OPL/APPS/OPL/USBD.IRX");
    expect_never(&drivers, "hdd0:+OPL/APPS/OPL/USBD.IRX");

    // A config we couldn't read: anything that might be started is Confirm.
    struct guard_setup unparsed = new_setup();
    unparsed.config_unparsed = 1;
    expect_class(&unparsed, "hdd0:+OPL/APPS/X/BOOT.ELF", GUARD_WRITE, GUARD_CONFIRM);
    expect_class(&unparsed, "hdd0:+OPL/APPS/X/A.IRX", GUARD_WRITE, GUARD_CONFIRM);
    expect_class(&unparsed, "hdd0:+OPL/APPS/X/title.cfg", GUARD_WRITE, GUARD_FREE);
}

static void test_opl_settings(void)
{
    struct guard_setup setup = new_setup();
    static const enum guard_op ops[] = {GUARD_WRITE, GUARD_DELETE, GUARD_RENAME_FROM, GUARD_RENAME_TO};
    for (size_t i = 0; i < sizeof(ops) / sizeof(ops[0]); i++)
        expect_class(&setup, "hdd0:+OPL/conf_opl.cfg", ops[i], GUARD_CONFIRM);
    expect_class(&setup, "hdd0:+OPL/CONF_HDD.CFG", GUARD_WRITE, GUARD_CONFIRM);
    expect_class(&setup, "hdd0:+OPL/conf_opl.cfg", GUARD_READ, GUARD_FREE);
    expect_class(&setup, "hdd0:+OPL/ART/conf_x.cfg", GUARD_WRITE, GUARD_FREE);
    expect_class(&setup, "hdd0:+OPL/conf_x.txt", GUARD_WRITE, GUARD_FREE);
    expect_boot(&setup, "mc0:/OPL/conf_opl.cfg", GUARD_CONFIRM);
    expect_boot(&setup, "mc1:/opl/CONF_LAST.CFG", GUARD_CONFIRM);
    expect_boot(&setup, "mc0:/conf_opl.cfg", GUARD_FREE);

    // On the USB stick OPL keeps them at the root.
    for (size_t i = 0; i < sizeof(ops) / sizeof(ops[0]); i++)
    {
        expect_class(&setup, "mass0:/conf_opl.cfg", ops[i], GUARD_CONFIRM);
        expect_class(&setup, "mass0:/conf_network.cfg", ops[i], GUARD_CONFIRM);
    }
    expect_class(&setup, "mass0:/conf_opl.cfg", GUARD_READ, GUARD_FREE);
    expect_class(&setup, "mass0:/conf_network.cfg", GUARD_READ, GUARD_FREE);
    expect_class(&setup, "MASS0:/CONF_OPL.CFG", GUARD_WRITE, GUARD_CONFIRM);
    expect_class(&setup, "mass0:/OPL/conf_opl.cfg", GUARD_WRITE, GUARD_FREE);
    expect_class(&setup, "mass0:/APPS/conf_x.cfg", GUARD_WRITE, GUARD_FREE);
    expect_class(&setup, "mass0:/conf_x.txt", GUARD_WRITE, GUARD_FREE);

    // A PS2 with no hard disk (a slim) has them there too.
    struct guard_setup slim = new_setup();
    slim.opl_partition[0] = '\0';
    expect_class(&slim, "mass0:/conf_opl.cfg", GUARD_WRITE, GUARD_CONFIRM);

    // A partition without '+' keeps them in its OPL/ folder.
    struct guard_setup common = new_setup();
    strcpy(common.opl_partition, "__common");
    expect_class(&common, "hdd0:__common/OPL/conf_hdd.cfg", GUARD_WRITE, GUARD_CONFIRM);
    expect_class(&common, "hdd0:__common/conf_hdd.cfg", GUARD_WRITE, GUARD_FREE);
}

static void test_folders(void)
{
    struct guard_setup setup = new_setup();
    add_path(setup.confirm, &setup.confirm_count, "hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF");
    static const enum guard_op ops[] = {GUARD_DELETE, GUARD_RENAME_FROM};
    for (size_t i = 0; i < sizeof(ops) / sizeof(ops[0]); i++)
    {
        expect_class(&setup, "hdd0:+OPL/APPS", ops[i], GUARD_NEVER); // Loadout Bay's folder is inside
        expect_class(&setup, "hdd0:+OPL/APPS/OPL", ops[i], GUARD_CONFIRM);
        expect_class(&setup, "hdd0:+OPL/APPS/wLaunchELF", ops[i], GUARD_FREE);
    }
    expect_class(&setup, "hdd0:+OPL/APPS/NEWAPP", GUARD_MKDIR, GUARD_FREE);
    expect_class(&setup, "hdd0:+OPL/APPS/new.elf", GUARD_WRITE, GUARD_FREE);
    expect_class(&setup, "hdd0:+OPL/APPS/OPL", GUARD_MKDIR, GUARD_FREE);

    // A launcher driver inside a folder makes the folder Never, and Never wins over Confirm.
    struct guard_setup drivers = new_setup();
    add_path(drivers.confirm, &drivers.confirm_count, "hdd0:+OPL/APPS/X/BOOT.ELF");
    add_path(drivers.never, &drivers.never_count, "hdd0:+OPL/APPS/X/lib/USBD.IRX");
    expect_class(&drivers, "hdd0:+OPL/APPS/X", GUARD_DELETE, GUARD_NEVER);
    expect_class(&drivers, "hdd0:+OPL/APPS/X/lib", GUARD_RENAME_FROM, GUARD_NEVER);
    expect_class(&drivers, "hdd0:+OPL/APPS/Y", GUARD_DELETE, GUARD_FREE);

    // A launcher's settings file inside a folder.
    struct guard_setup configs = new_setup();
    add_path(configs.configs, &configs.config_count, "hdd0:+OPL/APPS/Z/launcher.cnf");
    expect_class(&configs, "hdd0:+OPL/APPS/Z", GUARD_DELETE, GUARD_CONFIRM);

    // Loadout Bay's own update may go where the Bay folder is not.
    expect_boot(&setup, "hdd0:+OPL/APPS", GUARD_FREE);
}

// The class and the exact reason.
static void expect_reason(const struct guard_setup *setup, const char *text, enum guard_op op, enum guard_class expected,
                          const char *expected_reason)
{
    char reason[GUARD_REASON_MAX];
    struct guard_path path = must_parse(text);
    enum guard_class got = guard_classify(setup, &path, op, reason, sizeof(reason));
    if (got != expected || strcmp(reason, expected_reason) != 0)
    {
        printf("FAIL %s op %d: class %d \"%s\", expected %d \"%s\"\n", text, (int)op, (int)got, reason, (int)expected,
               expected_reason);
        failures++;
    }
}

static void expect_place(const struct guard_setup *setup, const char *text, enum guard_op op, enum guard_class expected)
{
    char reason[GUARD_REASON_MAX];
    struct guard_path path = must_parse(text);
    enum guard_class got = guard_classify_place(setup, &path, op, reason, sizeof(reason));
    if (got != expected || (expected == GUARD_FREE) != (reason[0] == '\0'))
    {
        printf("FAIL place %s op %d: class %d \"%s\", expected %d\n", text, (int)op, (int)got, reason, (int)expected);
        failures++;
    }
}

#define CARD_REASON "Loadout asks before it changes a memory card."
// On a card that holds a FreeMcBoot multi-install (the spec's "Multi-install cards"): FreeMcBoot's folders, the card's
// root and the files there, OPL's settings files and the folder that holds them.
// The folders' and OPL's read alone and with Loadout's lock tail (", so Loadout never changes, moves or deletes it.").
#define MULTI_FOLDERS "FreeMcBoot's installer put this folder on the card for several PS2 models."
#define MULTI_ROOT                                                                                                     \
    "FreeMcBoot is set up on this memory card for several PS2 models, so Loadout changes only the saves on it."
#define MULTI_OPL_FILE "OPL keeps its settings in this file, on a card set up for several PS2 models."
#define MULTI_OPL_FOLDER "OPL keeps its settings in this folder, on a card set up for several PS2 models."
#define BOOT_FOLDER_REASON "The PS2 can start from this memory card folder, and changing it can stop it from starting."

static void test_cards(void)
{
    struct guard_setup setup = new_setup();
    setup.card_icon_exploit[0] = 1;
    expect_never(&setup, "mc0:/BOOT/BOOT.ELF");
    expect_boot(&setup, "mc0:/BOOT/BOOT.ELF", GUARD_NEVER);
    expect_boot(&setup, "mc1:/BOOT/BOOT.ELF", GUARD_FREE);
    setup.card_multi_install[1] = 1;
    expect_class(&setup, "mc1:/anything/at/all", GUARD_WRITE, GUARD_CONFIRM);
    expect_boot(&setup, "mc1:/anything/at/all", GUARD_FREE);
    expect_never(&setup, "mc1:/APPS/at/all");
    expect_boot(&setup, "mc1:/APPS/at/all", GUARD_NEVER);
    expect_boot(&setup, "mc0:/anything/at/all", GUARD_FREE);
    expect_class(&setup, "mc1:/anything", GUARD_READ, GUARD_FREE);
    expect_class(&setup, "mc1:/APPS/at/all", GUARD_READ, GUARD_FREE);

    // Any other change on a card needs a yes, whatever the change; reading doesn't.
    struct guard_setup plain = new_setup();
    static const enum guard_op changes[] = {GUARD_WRITE, GUARD_DELETE, GUARD_MKDIR, GUARD_RENAME_FROM, GUARD_RENAME_TO};
    for (size_t i = 0; i < sizeof(changes) / sizeof(changes[0]); i++)
    {
        expect_reason(&plain, "mc0:/APPS/OPL/OPNPS2LD.ELF", changes[i], GUARD_CONFIRM, CARD_REASON);
        expect_reason(&plain, "MC1:/save/x.bin", changes[i], GUARD_CONFIRM, CARD_REASON);
        // The place itself is Free: what a folder walk judges each file inside by.
        expect_place(&plain, "mc0:/APPS/OPL/OPNPS2LD.ELF", changes[i], GUARD_FREE);
    }
    expect_reason(&plain, "mc0:/APPS", GUARD_READ, GUARD_FREE, "");
    expect_reason(&plain, "mc1:/", GUARD_WRITE, GUARD_CONFIRM, CARD_REASON);
    // The card's question doesn't hide a Never or a launcher's own reason.
    expect_reason(&plain, "mc0:/BAEXEC-SYSTEM/osdmain.elf", GUARD_WRITE, GUARD_NEVER,
                  "The PS2 can start from this memory card folder, and changing it can stop it from starting.");
    expect_place(&plain, "mc0:/BAEXEC-SYSTEM/osdmain.elf", GUARD_DELETE, GUARD_NEVER);
    add_path(plain.confirm, &plain.confirm_count, "mc0:/APPS/OPNPS2LD.ELF");
    expect_reason(&plain, "mc0:/APPS/OPNPS2LD.ELF", GUARD_WRITE, GUARD_CONFIRM, "A launcher starts this file.");
    expect_place(&plain, "mc0:/APPS/OPNPS2LD.ELF", GUARD_DELETE, GUARD_CONFIRM);
    add_path(plain.configs, &plain.config_count, "mc0:/SYS-CONF/FREEMCB.CNF");
    expect_reason(&plain, "mc0:/SYS-CONF/FREEMCB.CNF", GUARD_WRITE, GUARD_CONFIRM,
                  "A launcher reads its settings from this file.");
    expect_reason(&plain, "mc0:/SYS-CONF", GUARD_DELETE, GUARD_CONFIRM,
                  "A launcher reads its settings from a file inside this folder.");
    expect_place(&plain, "mc0:/SYS-CONF/FREEMCB.CNF", GUARD_WRITE, GUARD_CONFIRM);
    // guard_classify_place keeps every other rule: the scope's too.
    expect_place(&plain, "hdd0:__common/x", GUARD_WRITE, GUARD_NEVER);
    expect_place(&plain, "hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF", GUARD_WRITE, GUARD_FREE);

    // On a multi-install card FreeMcBoot's settings stay Never, though a launcher reads them: they are FreeMcBoot's.
    struct guard_setup multi = new_setup();
    multi.card_multi_install[0] = 1;
    add_path(multi.configs, &multi.config_count, "mc0:/SYS-CONF/FREEMCB.CNF");
    add_path(multi.configs, &multi.config_count, "mc1:/SYS-CONF/FREEMCB.CNF");
    expect_reason(&multi, "mc0:/SYS-CONF/FREEMCB.CNF", GUARD_WRITE, GUARD_NEVER, MULTI_FOLDERS);
    expect_boot(&multi, "mc0:/SYS-CONF/FREEMCB.CNF", GUARD_NEVER);
    expect_class(&multi, "mc1:/SYS-CONF/FREEMCB.CNF", GUARD_WRITE, GUARD_CONFIRM);
    expect_class(&multi, "mc0:/SYS-CONF/FREEMCB.CNF", GUARD_READ, GUARD_FREE);

    // The original OpenTuna starts APPS/ULE.ELF or APPS/OPNPS2LD.ELF on its card.
    struct guard_setup tuna = new_setup();
    tuna.card_icon_exploit[1] = 1;
    tuna.card_opentuna[1] = 1;
    expect_never(&tuna, "mc1:/APPS/ULE.ELF");
    expect_never(&tuna, "mc1:/apps/opnps2ld.elf");
    expect_boot(&tuna, "mc1:/APPS/OPNPS2LD.ELF", GUARD_NEVER);
    expect_class(&tuna, "mc1:/APPS/ULE.ELF", GUARD_DELETE, GUARD_NEVER);
    expect_class(&tuna, "mc1:/APPS", GUARD_DELETE, GUARD_CONFIRM);
    expect_class(&tuna, "mc1:/APPS/OTHER.ELF", GUARD_WRITE, GUARD_CONFIRM);
    expect_class(&tuna, "mc0:/APPS/ULE.ELF", GUARD_WRITE, GUARD_CONFIRM);
    // Another icon exploit (FunTuna's) starts BOOT/BOOT.ELF, not these.
    struct guard_setup funtuna = new_setup();
    funtuna.card_icon_exploit[0] = 1;
    expect_class(&funtuna, "mc0:/APPS/OPNPS2LD.ELF", GUARD_WRITE, GUARD_CONFIRM);
    expect_never(&funtuna, "mc0:/BOOT/USBD.IRX");
}

// guard_root_file's class and reason for a change of text, a file.
static void expect_root_file(const struct guard_setup *setup, const char *text, enum guard_class expected,
                             const char *expected_reason)
{
    char reason[GUARD_REASON_MAX] = "not set";
    struct guard_path path = must_parse(text);
    enum guard_class got = guard_root_file(setup, &path, reason, sizeof(reason));
    if (got != expected || strcmp(reason, expected_reason) != 0)
    {
        printf("FAIL root file %s: class %d \"%s\", expected %d \"%s\"\n", text, (int)got, reason, (int)expected,
               expected_reason);
        failures++;
    }
}

// The multi-install rule (the spec's "Multi-install cards", the owner's answer 7): on a card that holds a FreeMcBoot
// multi-install its saves change as on any card, each with a yes; FreeMcBoot's folders (every B?EXEC-*, B?DATA-SYSTEM,
// SYS-CONF, BOOT and APPS, whole), the card's root and the files there, and OPL's settings files stay Never, and the OPL
// folder can't be deleted. On a card without the .dat the same paths keep today's classes.
static void test_multi_install(void)
{
    static const enum guard_op changes[] = {GUARD_WRITE, GUARD_DELETE, GUARD_MKDIR, GUARD_RENAME_FROM, GUARD_RENAME_TO};
    static const size_t change_count = sizeof(changes) / sizeof(changes[0]);
    // What the setup finds on such a card in slot 2: the .dat, the system-update folders, FreeMcBoot's settings and the
    // files they start, one of them in a folder of the user's own.
    struct guard_setup multi = new_setup();
    multi.card_multi_install[1] = 1;
    multi.card_system_update[1] = 1;
    add_path(multi.configs, &multi.config_count, "mc1:/SYS-CONF/FREEMCB.CNF");
    add_path(multi.confirm, &multi.confirm_count, "mc1:/BOOT/BOOT.ELF");
    add_path(multi.confirm, &multi.confirm_count, "mc1:/APPS/OPNPS2LD.ELF");
    add_path(multi.confirm, &multi.confirm_count, "mc1:/MYAPPS/LAUNCH.ELF");
    struct guard_setup plain = multi;
    plain.card_multi_install[1] = 0;

    // An ordinary save: its folder made, its times set (a write of the folder) and deleted, and every change inside it.
    expect_reason(&multi, "mc1:/BESLES-50000SAVE", GUARD_MKDIR, GUARD_CONFIRM, CARD_REASON);
    expect_reason(&multi, "mc1:/BESLES-50000SAVE", GUARD_WRITE, GUARD_CONFIRM, CARD_REASON);
    expect_reason(&multi, "mc1:/BESLES-50000SAVE", GUARD_DELETE, GUARD_CONFIRM, CARD_REASON);
    expect_place(&multi, "mc1:/BESLES-50000SAVE", GUARD_DELETE, GUARD_FREE);
    for (size_t i = 0; i < change_count; i++)
    {
        expect_reason(&multi, "mc1:/BESLES-50000SAVE/icon.sys", changes[i], GUARD_CONFIRM, CARD_REASON);
        expect_reason(&multi, "mc1:/BESLES-50000SAVE/DATA/0.bin", changes[i], GUARD_CONFIRM, CARD_REASON);
        expect_place(&multi, "mc1:/BESLES-50000SAVE/icon.sys", changes[i], GUARD_FREE);
    }
    expect_class(&multi, "mc1:/BESLES-50000SAVE/icon.sys", GUARD_READ, GUARD_FREE);
    expect_boot(&multi, "mc1:/BESLES-50000SAVE/icon.sys", GUARD_FREE);
    expect_root_file(&multi, "mc1:/BESLES-50000SAVE/icon.sys", GUARD_FREE, "");
    // A file a launcher starts from a folder of the user's keeps its launcher's yes; names like FreeMcBoot's are a save's.
    expect_reason(&multi, "mc1:/MYAPPS/LAUNCH.ELF", GUARD_WRITE, GUARD_CONFIRM, "A launcher starts this file.");
    static const char *const saves[] = {"mc1:/APPS2/x", "mc1:/BOOTS/x", "mc1:/BAEXEC/x", "mc1:/XAEXEC-SYSTEM/x",
                                        "mc1:/SYS-CONFIG/x", "mc1:/B/x"};
    for (size_t i = 0; i < sizeof(saves) / sizeof(saves[0]); i++)
        expect_reason(&multi, saves[i], GUARD_WRITE, GUARD_CONFIRM, CARD_REASON);
    // The OPL folder holds more than OPL's settings: the rest changes as on any card.
    expect_reason(&multi, "mc1:/OPL", GUARD_MKDIR, GUARD_CONFIRM, CARD_REASON);
    expect_reason(&multi, "mc1:/OPL/conf_x.txt", GUARD_WRITE, GUARD_CONFIRM, CARD_REASON);
    expect_reason(&multi, "mc1:/OPL/OTHER/conf_opl.cfg", GUARD_DELETE, GUARD_CONFIRM, CARD_REASON);

    // FreeMcBoot's folders, whole: the folder itself and everything in it, whatever the change, in any case.
    static const char *const folders[] = {"BAEXEC-SYSTEM", "BIEXEC-SYSTEM", "BEEXEC-SYSTEM", "BCEXEC-SYSTEM",
                                          "BAEXEC-DVDPLAYER", "BIEXEC-OTHER", "bcexec-", "BADATA-SYSTEM",
                                          "BEDATA-SYSTEM", "SYS-CONF", "sys-conf", "BOOT", "APPS", "apps"};
    for (size_t f = 0; f < sizeof(folders) / sizeof(folders[0]); f++)
    {
        char folder[64];
        char inside[64];
        char deeper[64];
        snprintf(folder, sizeof(folder), "mc1:/%s", folders[f]);
        snprintf(inside, sizeof(inside), "mc1:/%s/x.bin", folders[f]);
        snprintf(deeper, sizeof(deeper), "mc1:/%s/A/icon.sys", folders[f]);
        for (size_t i = 0; i < change_count; i++)
        {
            expect_class(&multi, folder, changes[i], GUARD_NEVER);
            expect_class(&multi, inside, changes[i], GUARD_NEVER);
            expect_class(&multi, deeper, changes[i], GUARD_NEVER);
            expect_place(&multi, inside, changes[i], GUARD_NEVER);
        }
        expect_boot(&multi, inside, GUARD_NEVER);
        expect_class(&multi, inside, GUARD_READ, GUARD_FREE);
    }
    // Their reasons: what every card gives a place first, else why on this card.
    expect_reason(&multi, "mc1:/BAEXEC-SYSTEM/osdmain.elf", GUARD_WRITE, GUARD_NEVER, BOOT_FOLDER_REASON);
    expect_reason(&multi, "mc1:/SYS-CONF/USBD.IRX", GUARD_WRITE, GUARD_NEVER, "Free McBoot needs this file to start the PS2.");
    expect_reason(&multi, "mc1:/BOOT/BOOT.ELF", GUARD_WRITE, GUARD_NEVER,
                  "The PS2 can start from this file on this memory card, and changing it can stop it from starting.");
    expect_reason(&multi, "mc1:/BIEXEC-OTHER/x", GUARD_WRITE, GUARD_NEVER, MULTI_FOLDERS);
    expect_reason(&multi, "mc1:/SYS-CONF/FREEMCB.CNF", GUARD_WRITE, GUARD_NEVER, MULTI_FOLDERS);
    expect_reason(&multi, "mc1:/SYS-CONF/sysconf.icn", GUARD_DELETE, GUARD_NEVER, MULTI_FOLDERS);
    expect_reason(&multi, "mc1:/SYS-CONF", GUARD_DELETE, GUARD_NEVER, MULTI_FOLDERS);
    expect_reason(&multi, "mc1:/BOOT", GUARD_DELETE, GUARD_NEVER, MULTI_FOLDERS);
    expect_reason(&multi, "mc1:/APPS/OPNPS2LD.ELF", GUARD_WRITE, GUARD_NEVER, MULTI_FOLDERS);
    expect_reason(&multi, "mc1:/APPS", GUARD_MKDIR, GUARD_NEVER, MULTI_FOLDERS);

    // The card's root itself and the files there. A delete, or a change of the times, at the root may be a save folder's,
    // which its path doesn't tell, so a command that finds a file there asks guard_root_file; a card renames only files.
    for (size_t i = 0; i < change_count; i++)
        expect_reason(&multi, "mc1:/", changes[i], GUARD_NEVER, MULTI_ROOT);
    expect_class(&multi, "mc1:/", GUARD_READ, GUARD_FREE);
    expect_reason(&multi, "mc1:/x.bin", GUARD_RENAME_FROM, GUARD_NEVER, MULTI_ROOT);
    expect_reason(&multi, "mc1:/x.bin", GUARD_RENAME_TO, GUARD_NEVER, MULTI_ROOT);
    expect_root_file(&multi, "mc1:/x.bin", GUARD_NEVER, MULTI_ROOT);
    expect_root_file(&multi, "MC1:/PS2BBL.INI", GUARD_NEVER, MULTI_ROOT);
    expect_boot(&multi, "mc1:/loadout-bay.elf", GUARD_NEVER);

    // OPL's settings files, and a delete of the folder that holds them, as a folder walk would find them inside.
    for (size_t i = 0; i < change_count; i++)
    {
        expect_reason(&multi, "mc1:/OPL/conf_opl.cfg", changes[i], GUARD_NEVER, MULTI_OPL_FILE);
        expect_reason(&multi, "mc1:/opl/CONF_LAST.CFG", changes[i], GUARD_NEVER, MULTI_OPL_FILE);
        expect_place(&multi, "mc1:/OPL/conf_apps.cfg", changes[i], GUARD_NEVER);
    }
    expect_boot(&multi, "mc1:/OPL/conf_opl.cfg", GUARD_NEVER);
    expect_reason(&multi, "mc1:/OPL", GUARD_DELETE, GUARD_NEVER, MULTI_OPL_FOLDER);
    expect_reason(&multi, "mc1:/opl", GUARD_RENAME_FROM, GUARD_NEVER, MULTI_OPL_FOLDER);
    expect_place(&multi, "mc1:/OPL", GUARD_DELETE, GUARD_NEVER);

    // The other slot's card is another card, and a card without the .dat keeps today's classes for the same paths.
    struct guard_setup other = multi;
    other.card_multi_install[1] = 0;
    other.card_multi_install[0] = 1;
    const struct guard_setup *const todays[] = {&plain, &other};
    for (size_t s = 0; s < sizeof(todays) / sizeof(todays[0]); s++)
    {
        const struct guard_setup *today = todays[s];
        expect_reason(today, "mc1:/BESLES-50000SAVE/icon.sys", GUARD_WRITE, GUARD_CONFIRM, CARD_REASON);
        expect_reason(today, "mc1:/BESLES-50000SAVE", GUARD_DELETE, GUARD_CONFIRM, CARD_REASON);
        expect_reason(today, "mc1:/BAEXEC-SYSTEM/osdmain.elf", GUARD_WRITE, GUARD_NEVER, BOOT_FOLDER_REASON);
        expect_reason(today, "mc1:/BADATA-SYSTEM", GUARD_DELETE, GUARD_NEVER, BOOT_FOLDER_REASON);
        expect_reason(today, "mc1:/BIEXEC-OTHER/x", GUARD_WRITE, GUARD_CONFIRM, CARD_REASON);
        expect_reason(today, "mc1:/SYS-CONF/FREEMCB.CNF", GUARD_WRITE, GUARD_CONFIRM, "A launcher reads its settings from this file.");
        expect_reason(today, "mc1:/SYS-CONF/USBD.IRX", GUARD_WRITE, GUARD_NEVER, "Free McBoot needs this file to start the PS2.");
        expect_reason(today, "mc1:/SYS-CONF/sysconf.icn", GUARD_WRITE, GUARD_CONFIRM, CARD_REASON);
        expect_reason(today, "mc1:/SYS-CONF", GUARD_DELETE, GUARD_CONFIRM,
                      "A launcher reads its settings from a file inside this folder.");
        expect_reason(today, "mc1:/BOOT/BOOT.ELF", GUARD_WRITE, GUARD_NEVER,
                      "The PS2 can start from this file on this memory card, and changing it can stop it from starting.");
        expect_reason(today, "mc1:/BOOT", GUARD_DELETE, GUARD_NEVER, "The PS2 can start from this folder.");
        expect_reason(today, "mc1:/BOOT/icon.sys", GUARD_WRITE, GUARD_CONFIRM, CARD_REASON);
        expect_reason(today, "mc1:/APPS/OPNPS2LD.ELF", GUARD_WRITE, GUARD_CONFIRM, "A launcher starts this file.");
        expect_reason(today, "mc1:/APPS", GUARD_DELETE, GUARD_CONFIRM, "A launcher starts a file inside this folder.");
        expect_reason(today, "mc1:/APPS", GUARD_MKDIR, GUARD_CONFIRM, CARD_REASON);
        expect_reason(today, "mc1:/OPL/conf_opl.cfg", GUARD_WRITE, GUARD_CONFIRM, "OPL keeps its settings in this file.");
        expect_reason(today, "mc1:/OPL", GUARD_DELETE, GUARD_CONFIRM, CARD_REASON);
        expect_reason(today, "mc1:/x.bin", GUARD_WRITE, GUARD_CONFIRM, CARD_REASON);
        expect_reason(today, "mc1:/x.bin", GUARD_RENAME_TO, GUARD_CONFIRM, CARD_REASON);
        expect_reason(today, "mc1:/", GUARD_WRITE, GUARD_CONFIRM, CARD_REASON);
        expect_root_file(today, "mc1:/x.bin", GUARD_FREE, "");
        expect_boot(today, "mc1:/loadout-bay.elf", GUARD_FREE);
        expect_boot(today, "mc1:/OPL/conf_opl.cfg", GUARD_CONFIRM);
    }
    // Off the memory cards nothing is a card's root.
    expect_root_file(&multi, "mass0:/x.bin", GUARD_FREE, "");
    expect_root_file(&multi, "hdd0:+OPL/x.bin", GUARD_FREE, "");

    // Every reason fits the reply's field.
    check("multi-install reasons fit", strlen(MULTI_FOLDERS) < GUARD_REASON_MAX && strlen(MULTI_ROOT) < GUARD_REASON_MAX
                                           && strlen(MULTI_OPL_FILE) < GUARD_REASON_MAX
                                           && strlen(MULTI_OPL_FOLDER) < GUARD_REASON_MAX);
}

static void test_stick(void)
{
    struct guard_setup setup = new_setup();
    static const enum guard_op changes[] = {GUARD_WRITE, GUARD_DELETE, GUARD_MKDIR, GUARD_RENAME_FROM, GUARD_RENAME_TO};
    for (size_t i = 0; i < sizeof(changes) / sizeof(changes[0]); i++)
    {
        expect_class(&setup, "mass0:/APPS/OPL-1.2-beta.elf", changes[i], GUARD_FREE);
        expect_class(&setup, "mass0:/DVD/game.iso", changes[i], GUARD_FREE);
    }
    // The files that make a PS2 start from the stick are never made, nor renamed onto.
    expect_class(&setup, "mass0:/RESCUE.ELF", GUARD_RENAME_TO, GUARD_NEVER);
    expect_class(&setup, "mass0:/ps2bbl/config.ini", GUARD_WRITE, GUARD_NEVER);
    expect_class(&setup, "mass0:/PS2BBL", GUARD_MKDIR, GUARD_FREE);
    // One a launcher reads, as found, needs a yes; so does a file a launcher starts from the stick.
    add_path(setup.configs, &setup.config_count, "mass0:/FREEMCB.CNF");
    add_path(setup.confirm, &setup.confirm_count, "mass0:/APPS/OPNPS2LD.ELF");
    expect_class(&setup, "mass0:/FREEMCB.CNF", GUARD_WRITE, GUARD_CONFIRM);
    expect_class(&setup, "mass0:/APPS/OPNPS2LD.ELF", GUARD_WRITE, GUARD_CONFIRM);
    expect_class(&setup, "mass0:/APPS", GUARD_DELETE, GUARD_CONFIRM);
}

// The guard lists every launcher settings file setup.c can find: 4 on the disk, 7 on each card, 4 on the stick.
static void test_config_room(void)
{
    static struct guard_setup setup;
    setup = new_setup();
    check("room for every config", sizeof(setup.configs) / sizeof(setup.configs[0]) == GUARD_CONFIG_MAX
                                       && GUARD_CONFIG_MAX >= 22);
    for (int i = 0; i < 21; i++)
    {
        char text[32];
        snprintf(text, sizeof(text), "mc0:/C%d/CONFIG.INI", i);
        add_path(setup.configs, &setup.config_count, text);
    }
    add_path(setup.configs, &setup.config_count, "mass0:/PS2BBL/CONFIG.INI");
    expect_class(&setup, "mass0:/PS2BBL/CONFIG.INI", GUARD_WRITE, GUARD_CONFIRM);
}

static void test_boot(void)
{
    struct guard_setup setup = new_setup();
    add_path(setup.confirm, &setup.confirm_count, "mass0:/NHDDL/launcher.elf");

    // Where Loadout Bay may save its own update: its own folder and a stick are fine.
    expect_boot(&setup, "mass0:/loadout-bay.elf", GUARD_FREE);
    expect_boot(&setup, "hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf", GUARD_FREE);
    expect_boot(&setup, "hdd0:__system/osd/osdmain.elf", GUARD_NEVER);
    expect_boot(&setup, "mass0:/RESCUE.ELF", GUARD_NEVER);
    expect_boot(&setup, "mass0:/NHDDL/launcher.elf", GUARD_CONFIRM);

    // The scope rule doesn't apply either.
    expect_boot(&setup, "hdd0:__common/x", GUARD_FREE);
}

// --- Every name usable: existing names in the wire form, and the forms the guard judges them in ---

static void expect_decoded(const char *text, enum guard_device device, const char *partition, const char *inner)
{
    struct guard_path path;
    memset(&path, 0, sizeof(path));
    int status = guard_decode(text, &path, NULL);
    if (status != 0 || path.device != device || strcmp(path.partition, partition) != 0
        || strcmp(path.inner, inner) != 0)
    {
        printf("FAIL decode of %s: %d, partition \"%s\" inner \"%s\"\n", text, status, path.partition, path.inner);
        failures++;
    }
}

static void expect_undecoded(const char *name, const char *text)
{
    struct guard_path path;
    check(name, guard_decode(text, &path, NULL) == -EINVAL);
}

static void test_decode(void)
{
    expect_decoded("mc0:/BASLUS-21005KINGDOM%232", GUARD_MC0, "", "BASLUS-21005KINGDOM#2");
    expect_decoded("mc1:/%41", GUARD_MC1, "", "A");
    expect_decoded("mass0:/APPS/Pok%c3%a9mon", GUARD_MASS, "", "APPS/Pok\xc3\xa9mon");
    expect_decoded("hdd0:+OPL/APPS/%5B1%5D/100%25", GUARD_HDD, "+OPL", "APPS/[1]/100%");
    expect_decoded("hdd0:%2BOPL", GUARD_HDD, "+OPL", "");
    // A byte from 0x80 is a name's on any device, and so is DEL.
    expect_decoded("mc0:/BISLPM-65000%82%A0%7F", GUARD_MC0, "", "BISLPM-65000\x82\xa0\x7f");
    // A path inside today's rules means the same.
    expect_decoded("HDD0:+OPL/APPS//wLaunchELF/", GUARD_HDD, "+OPL", "APPS/wLaunchELF");
    expect_decoded("mass0:/", GUARD_MASS, "", "");

    expect_undecoded("an escape cut short", "mc0:/A%4");
    expect_undecoded("an escape cut short by a slash", "mc0:/A%4/B");
    expect_undecoded("a lone %", "mc0:/100%");
    expect_undecoded("a bad hex digit", "mc0:/%G1");
    expect_undecoded("a NUL", "mc0:/A%00B");
    expect_undecoded("a slash", "mc0:/A%2FB");
    expect_undecoded("a character outside the rules, not escaped", "mc0:/A#B");
    expect_undecoded("a dot", "hdd0:+OPL/%2E/x");
    expect_undecoded("dot dot", "hdd0:+OPL/%2E%2E/__mbr");
    expect_undecoded("dot dot, half escaped", "mc0:/.%2E");
    expect_undecoded("a decoded trailing dot", "mass0:/RESCUE.ELF%2E");
    expect_undecoded("a decoded trailing space", "mass0:/RESCUE.ELF%20");
    expect_undecoded("a decoded trailing space in a partition", "hdd0:+OPL%20/x");
    expect_undecoded("an empty partition", "hdd0:/x");
    // A memory card's driver keeps a name's bytes, so there a name may end in a dot or a space: GTA III's saves do. A name
    // of nothing but dots and spaces is refused, as everywhere: "." and "..", the folder itself and the one above, and any
    // other, which would be one of those, or no name, if the card's driver dropped what a name ends in.
    expect_decoded("mc0:/BASLUS-20062GTA30000/1 %27THE EXCHANGE%27...", GUARD_MC0, "",
                   "BASLUS-20062GTA30000/1 'THE EXCHANGE'...");
    expect_decoded("MC1:/SAVE./a%20", GUARD_MC1, "", "SAVE./a ");
    expect_decoded("mc0:/SAVE/x.%2E", GUARD_MC0, "", "SAVE/x..");
    expect_decoded("mc0:/.a./ a", GUARD_MC0, "", ".a./ a");
    expect_decoded("mc1:/. x/%2E%20x", GUARD_MC1, "", ". x/. x");
    expect_undecoded("a dot on a card", "mc0:/SAVE/.");
    expect_undecoded("an escaped dot on a card", "mc1:/%2E/x");
    expect_undecoded("dot dot on a card", "mc1:/SAVE/../x");
    expect_undecoded("dot dot escaped on a card", "mc0:/%2E%2E");
    expect_undecoded("three dots on a card", "mc0:/.../x");
    expect_undecoded("three dots escaped on a card", "mc1:/SAVE/%2E%2E%2E");
    expect_undecoded("a dot and a space on a card", "mc0:/. ");
    expect_undecoded("dot dot and a space on a card", "mc0:/SAVE/.. /BAEXEC-SYSTEM/osdmain.elf");
    expect_undecoded("a space on a card", "mc1:/ ");
    expect_undecoded("a space and a dot escaped on a card", "mc0:/%20%2E");
    expect_undecoded("a dot and a space escaped on a card", "mc0:/SAVE/%2E%20/x");
    expect_undecoded("a trailing dot on the stick", "mass0:/PS2BBL./CONFIG.INI");
    expect_undecoded("a trailing space on the disk", "hdd0:+OPL/APPS/x ");
    expect_undecoded("a trailing dot in a partition", "hdd0:+OPL./APPS");
    expect_invalid("guard_parse, which names made keep to, takes none on a card", "mc0:/SAVE.");
    // The disk's driver reads a ',' in a partition's name as its password's start: the name of another partition.
    expect_undecoded("a comma in a partition", "hdd0:__system%2C/osd/osdmain.elf");
    expect_undecoded("a comma inside a partition's name", "hdd0:%2BOPL%2Cx/APPS");
    expect_decoded("hdd0:+OPL/a%2Cb", GUARD_HDD, "+OPL", "a,b");
    expect_undecoded("no device", "usb0:/A%23B");

    // What a memory card's and the stick's drivers read as a pattern or refuse: refused there, a name on the disk.
    static const char *const odd[] = {"%3F", "%2A", "%22", "%3C", "%3E", "%7C", "%5C", "%01", "%09", "%1F"};
    static const char *const refusing[] = {"mc0:/", "mc1:/SAVE/", "mass0:/"};
    for (size_t i = 0; i < sizeof(odd) / sizeof(odd[0]); i++)
    {
        char text[64];
        for (size_t d = 0; d < sizeof(refusing) / sizeof(refusing[0]); d++)
        {
            snprintf(text, sizeof(text), "%sA%sB", refusing[d], odd[i]);
            expect_undecoded(text, text);
        }

        struct guard_path path;
        snprintf(text, sizeof(text), "hdd0:+OPL/A%sB", odd[i]);
        check(text, guard_decode(text, &path, NULL) == 0 && strlen(path.inner) == 3
                        && (unsigned long)(unsigned char)path.inner[1] == strtoul(odd[i] + 1, NULL, 16));
    }

    // A ':' inside a name: a memory card's driver keeps it, as games make such files (Tester H's H2), so on both cards it
    // decodes, anywhere in a name and in any folder; the stick refuses it, as before; the disk keeps today's rule, where an
    // existing name may hold it. It is never taken unescaped, nor as part of the device.
    expect_decoded("mc0:/BESLES-54135GTA30001/1%3A The Sicilian Gambit", GUARD_MC0, "",
                   "BESLES-54135GTA30001/1: The Sicilian Gambit");
    expect_decoded("mc1:/SAVE%3A/A%3AB%3A", GUARD_MC1, "", "SAVE:/A:B:");
    expect_decoded("mc0:/%3A", GUARD_MC0, "", ":");
    expect_decoded("MC1:/SAVE/a%3a.", GUARD_MC1, "", "SAVE/a:.");
    expect_undecoded("':' on the stick", "mass0:/A%3AB");
    expect_undecoded("':' in a folder on the stick", "mass0:/APPS%3A/x");
    expect_decoded("hdd0:+OPL/A%3AB", GUARD_HDD, "+OPL", "A:B");
    static const char *const unescaped[] = {"mc0:/A:B", "mc1:/SAVE/1: x", "mass0:/A:B", "hdd0:+OPL/A:B", "mc0:/:"};
    for (size_t i = 0; i < sizeof(unescaped) / sizeof(unescaped[0]); i++)
        expect_undecoded(unescaped[i], unescaped[i]);
    expect_undecoded("a ':' for the device's /", "mc0:%3A/x");
    expect_undecoded("two ':' after the device", "mc0::/x");
    expect_undecoded("a device spelled with an escape", "mc0%3A/x");
    // A name Loadout Bay makes keeps guard_parse's rules on every device: no ':'.
    static const char *const made[] = {"mc0:/A:B", "mc1:/SAVE/A:B", "mass0:/A:B", "hdd0:+OPL/A:B"};
    for (size_t i = 0; i < sizeof(made) / sizeof(made[0]); i++)
        expect_invalid(made[i], made[i]);

    // The whole text, escapes and all, is at most 255 bytes; a name it decodes to may be longer than guard_parse's 64,
    // as names other tools made are.
    char text[300];
    struct guard_path path;
    strcpy(text, "mc0:/");
    for (int i = 0; i < 83; i++)
        strcat(text, "%41");
    strcat(text, "a");
    check("255-byte escaped text", strlen(text) == 255);
    check("a name of 84 bytes decodes", guard_decode(text, &path, NULL) == 0 && strlen(path.inner) == 84);
    check("guard_parse takes no escape", guard_parse(text, &path) == -EINVAL);
    strcat(text, "a");
    expect_undecoded("256-byte escaped text", text);
    strcpy(text, "hdd0:+OPL/APPS/");
    memset(text + 15, 'n', 100);
    text[115] = '\0';
    check("a plain name of 100 bytes decodes", guard_decode(text, &path, NULL) == 0 && strlen(path.inner) == 105);
    check("guard_parse still refuses it", guard_parse(text, &path) == -EINVAL);
    // A partition's name has at most 32 bytes, escaped or not.
    strcpy(text, "hdd0:");
    for (int i = 0; i < 32; i++)
        strcat(text, "%41");
    check("32-byte partition", guard_decode(text, &path, NULL) == 0 && strlen(path.partition) == 32);
    strcat(text, "A");
    expect_undecoded("33-byte partition", text);

    int last = -1;
    check("the last name escaped", guard_decode("mc0:/SAVE/A%23B", &path, &last) == 0 && last == 1);
    check("a folder escaped", guard_decode("mc0:/A%23B/x", &path, &last) == 0 && last == 0);
    check("the last name before a trailing slash", guard_decode("mc0:/SAVE/A%23B/", &path, &last) == 0 && last == 1);
    check("a partition escaped", guard_decode("hdd0:%2BOPL", &path, &last) == 0 && last == 0);
    check("nothing escaped", guard_decode("mc0:/SAVE/AB", &path, &last) == 0 && last == 0);
}

// The class guard_classify gives the form-th of text's forms.
static void expect_form_class(const struct guard_setup *setup, const char *text, int form, enum guard_op op,
                              enum guard_class expected)
{
    struct guard_path forms[GUARD_FORMS];
    char reason[GUARD_REASON_MAX];
    int count = guard_forms(text, forms);
    enum guard_class got = count > form ? guard_classify(setup, &forms[form], op, reason, sizeof(reason)) : GUARD_FREE;
    if (count <= form || got != expected)
    {
        printf("FAIL form %d of %s (of %d) op %d: class %d, expected %d\n", form, text, count, (int)op, (int)got,
               (int)expected);
        failures++;
    }
}

static void test_forms(void)
{
    struct guard_path forms[GUARD_FORMS];
    check("a path in the rules is its only form", guard_forms("mc0:/BAEXEC-SYSTEM/osdmain.elf", forms) == 1
                                                      && strcmp(forms[0].inner, "BAEXEC-SYSTEM/osdmain.elf") == 0
                                                      && !forms[0].wild);
    check("an odd name on a card: its bytes, then '_'",
          guard_forms("mc0:/OPL#/conf_opl.cfg", forms) == 2 && strcmp(forms[0].inner, "OPL#/conf_opl.cfg") == 0
              && strcmp(forms[1].inner, "OPL_/conf_opl.cfg") == 0 && !forms[0].wild && !forms[1].wild);
    check("an odd name on the stick: also wild",
          guard_forms("mass0:/r\xc3\xa9scue.elf", forms) == 3 && strcmp(forms[1].inner, "r__scue.elf") == 0
              && strcmp(forms[2].inner, "r?scue.elf") == 0 && forms[2].wild && forms[2].device == GUARD_MASS);
    // Each byte that isn't UTF-8 is one character, and so is a character of the rules' own set such as '#'.
    check("bytes that aren't UTF-8",
          guard_forms("mass0:/A\xe9#B", forms) == 3 && strcmp(forms[2].inner, "A??B") == 0);
    check("an odd partition", guard_forms("hdd0:+OP\xc3\xa9/x", forms) == 2
                                  && strcmp(forms[0].partition, "+OP\xc3\xa9") == 0
                                  && strcmp(forms[1].partition, "+OP__") == 0);
    check("a trailing dot", guard_forms("hdd0:+OPL/APPS/odd name.", forms) == 2
                                && strcmp(forms[1].inner, "APPS/odd name_") == 0);
    // On a card also without the dots and spaces its names end in, so a protected name with them after it is judged as it.
    check("a trailing dot on a card", guard_forms("mc0:/SYS-CONF. /FREEMCB.CNF..", forms) == 3
                                          && strcmp(forms[0].inner, "SYS-CONF. /FREEMCB.CNF..") == 0
                                          && strcmp(forms[1].inner, "SYS-CONF._/FREEMCB.CNF._") == 0
                                          && strcmp(forms[2].inner, "SYS-CONF/FREEMCB.CNF") == 0 && !forms[2].wild);
    // A name of dots or spaces only is no name a path may carry on a card (guard_decode); one a listing shows, which a walk
    // judges, keeps them in the bare form, as nothing tells what else it is.
    check("a name of dots is no path", guard_decode("mc1:/.../X.", &forms[0], NULL) == -EINVAL);
    check("a listed name of dots keeps them", guard_forms("mc1:/.../X.", forms) == 3 && strcmp(forms[2].inner, ".../X") == 0);
    check("no trailing dot on a card, no third form", guard_forms("mc1:/A#B/x.y", forms) == 2);
    // A ':' inside a card's name is one of its bytes: the device is the text's first ':'.
    check("a ':' on a card", guard_forms("mc0:/BOOT:/x:y", forms) == 2 && forms[0].device == GUARD_MC0
                                 && strcmp(forms[0].inner, "BOOT:/x:y") == 0 && strcmp(forms[1].inner, "BOOT_/x_y") == 0);

    // A name over 64 bytes: whole in its bytes' form, its last 64 in the others.
    char text[400];
    strcpy(text, "mass0:/");
    memset(text + 7, 'a', 70);
    strcpy(text + 77, ".ELF");
    check("a long name's forms", guard_forms(text, forms) == 3 && strlen(forms[0].inner) == 74
                                     && strlen(forms[1].inner) == 64 && strlen(forms[2].inner) == 64
                                     && strcmp(forms[1].inner + 60, ".ELF") == 0);
    // Too long to judge even cut, and no device.
    strcpy(text, "hdd0:+OPL/APPS/SMS");
    for (int i = 0; i < 6; i++)
        strcat(text, "/0123456789012345678901234567890123456789012345678");
    check("too long", guard_forms(text, forms) == -ENAMETOOLONG);
    check("no device", guard_forms("usb0:/A#B", forms) == -EINVAL);

    // In the wild form a '?' stands for any one character of a name, never for a '/' or for none.
    struct guard_setup setup = new_setup();
    expect_form_class(&setup, "mass0:/RE\xc5\xbf" "CUE.ELF", 2, GUARD_WRITE, GUARD_NEVER);
    expect_form_class(&setup, "mass0:/r\xc3\xa9scue.elf", 2, GUARD_WRITE, GUARD_NEVER);
    expect_form_class(&setup, "mass0:/r\xc3\xa9scue.elf", 1, GUARD_WRITE, GUARD_FREE);
    expect_form_class(&setup, "mass0:/RESCUE\xc3\xa9.ELF", 2, GUARD_WRITE, GUARD_FREE);      // a character more
    expect_form_class(&setup, "mass0:/PS2BBL\xc3\xa9" "CONFIG.INI", 2, GUARD_WRITE, GUARD_FREE); // not a '/'
    expect_form_class(&setup, "mass0:/con\xc6\x92_opl.cfg", 2, GUARD_WRITE, GUARD_CONFIRM);   // OPL's settings
    expect_form_class(&setup, "mass0:/con\xc6\x92_opl.cfg", 1, GUARD_WRITE, GUARD_FREE);
    add_path(setup.confirm, &setup.confirm_count, "mass0:/APPS/OPNPS2LD.ELF");
    expect_form_class(&setup, "mass0:/APP\xc5\x9a", 2, GUARD_DELETE, GUARD_CONFIRM); // a launcher's file inside
    expect_form_class(&setup, "mass0:/APPS/OPNPS2LD.\xc3\x8bLF", 2, GUARD_WRITE, GUARD_CONFIRM);
    setup.config_unparsed = 1;
    expect_form_class(&setup, "mass0:/x.EL\xc6\x92", 2, GUARD_WRITE, GUARD_CONFIRM); // an ELF, maybe
    struct guard_path rule = must_parse("mass0:/APPS/A.ELF.bak");
    guard_forms("mass0:/APPS/\xc3\xa9.ELF", forms);
    check("a .bak beside a wild name",
          guard_same_place(&rule, &forms[2], ".bak") && !guard_same_place(&rule, &forms[1], ".bak"));
    check("the same place", guard_same_place(&rule, &rule, NULL) && !guard_same_place(&rule, &forms[2], NULL));

    // A launcher's '?', which it fills in, stays what guard_never_place makes of it: no wildcard of the stick's.
    struct guard_path launcher;
    int both = 0;
    int wild = 0;
    check("a launcher's wild path", guard_from_launcher("mass:/RESCU?.ELF", &launcher, &both, &wild) == 0 && wild
                                        && !launcher.wild && !guard_never_place(&launcher));
}

int main(void)
{
    test_parse();
    test_never();
    test_scope_and_bay();
    test_confirm();
    test_opl_settings();
    test_folders();
    test_cards();
    test_multi_install();
    test_stick();
    test_config_room();
    test_boot();
    test_decode();
    test_forms();

    if (failures)
    {
        printf("guard: %d failure(s)\n", failures);
        return 1;
    }
    printf("guard: all passed\n");
    return 0;
}
