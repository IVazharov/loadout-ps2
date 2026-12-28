// Tests of guard.c built for the PC: `make -C ps2 test`.

#include "guard.h"

#include <dirent.h>
#include <errno.h>
#include <stdio.h>
#include <stdlib.h>
#include <stdint.h>
#include <string.h>

// FatFs's own (ffunicode.c, as its driver is built): code page 869's letters, and how FatFs up-cases a letter to compare
// names. Declared here, as ff.h's DIR is dirent.h's too.
uint16_t ff_oem2uni(uint16_t oem, uint16_t cp);
uint32_t ff_wtoupper(uint32_t uni);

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
    // The hard disk's other partitions are open to files as memory cards and the USB stick are (test_partitions).
    expect_class(&setup, "hdd0:__common/OPL/x", GUARD_WRITE, GUARD_FREE);
    expect_class(&setup, "hdd0:__common/APPS/x", GUARD_WRITE, GUARD_FREE);
    struct guard_path path = must_parse("mc0:/APPS/x");
    check("a card asks", guard_classify(&setup, &path, GUARD_WRITE, reason, sizeof(reason)) == GUARD_CONFIRM);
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
    // A KELF too: PS2BBL's $RUNKELF: starts one, and HDD-OSD's own is OSDSYS_A.XLF.
    expect_class(&unparsed, "hdd0:+MEDIA/APPS/X/BOOT.KELF", GUARD_WRITE, GUARD_CONFIRM);
    expect_class(&unparsed, "hdd0:+MEDIA/APPS/X/boot.kelf", GUARD_DELETE, GUARD_CONFIRM);
    expect_class(&unparsed, "mass0:/APPS/OSDSYS_A.XLF", GUARD_WRITE, GUARD_CONFIRM);
    expect_class(&unparsed, "mass0:/APPS/X.KELF.txt", GUARD_WRITE, GUARD_FREE);
    expect_class(&unparsed, "mass0:/APPS/XLF", GUARD_WRITE, GUARD_FREE);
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

    // A partition without '+' keeps them in its OPL/ folder; there conf_hdd.cfg is the file OPL finds its partition
    // through, which stays as it is (test_opl_partition_file).
    struct guard_setup common = new_setup();
    strcpy(common.opl_partition, "__common");
    expect_class(&common, "hdd0:__common/OPL/conf_opl.cfg", GUARD_WRITE, GUARD_CONFIRM);
    expect_class(&common, "hdd0:__common/OPL/conf_hdd.cfg", GUARD_WRITE, GUARD_NEVER);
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
// On a card that holds a FreeMcBoot multi-install: FreeMcBoot's folders, the card's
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
    expect_reason(&plain, "mc0:/APPS/OPNPS2LD.ELF", GUARD_WRITE, GUARD_CONFIRM, "The PS2's start-up menu starts this file.");
    expect_place(&plain, "mc0:/APPS/OPNPS2LD.ELF", GUARD_DELETE, GUARD_CONFIRM);
    add_path(plain.configs, &plain.config_count, "mc0:/SYS-CONF/FREEMCB.CNF");
    expect_reason(&plain, "mc0:/SYS-CONF/FREEMCB.CNF", GUARD_WRITE, GUARD_CONFIRM,
                  "A launcher reads its settings from this file.");
    expect_reason(&plain, "mc0:/SYS-CONF", GUARD_DELETE, GUARD_CONFIRM,
                  "A launcher reads its settings from a file inside this folder.");
    expect_place(&plain, "mc0:/SYS-CONF/FREEMCB.CNF", GUARD_WRITE, GUARD_CONFIRM);
    // guard_classify_place keeps every other rule: the system's partitions too.
    expect_place(&plain, "hdd0:__net/x", GUARD_WRITE, GUARD_NEVER);
    expect_place(&plain, "hdd0:__common/x", GUARD_WRITE, GUARD_FREE);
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

// The multi-install rule: on a card that holds a FreeMcBoot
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
    expect_reason(&multi, "mc1:/MYAPPS/LAUNCH.ELF", GUARD_WRITE, GUARD_CONFIRM, "The PS2's start-up menu starts this file.");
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
    expect_reason(&multi, "mc1:/SYS-CONF/USBD.IRX", GUARD_WRITE, GUARD_NEVER, "FreeMcBoot needs this file to start the PS2.");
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
        expect_reason(today, "mc1:/SYS-CONF/USBD.IRX", GUARD_WRITE, GUARD_NEVER, "FreeMcBoot needs this file to start the PS2.");
        expect_reason(today, "mc1:/SYS-CONF/sysconf.icn", GUARD_WRITE, GUARD_CONFIRM, CARD_REASON);
        expect_reason(today, "mc1:/SYS-CONF", GUARD_DELETE, GUARD_CONFIRM,
                      "A launcher reads its settings from a file inside this folder.");
        expect_reason(today, "mc1:/BOOT/BOOT.ELF", GUARD_WRITE, GUARD_NEVER,
                      "The PS2 can start from this file on this memory card, and changing it can stop it from starting.");
        expect_reason(today, "mc1:/BOOT", GUARD_DELETE, GUARD_NEVER, "The PS2 can start from this folder.");
        expect_reason(today, "mc1:/BOOT/icon.sys", GUARD_WRITE, GUARD_CONFIRM, CARD_REASON);
        expect_reason(today, "mc1:/APPS/OPNPS2LD.ELF", GUARD_WRITE, GUARD_CONFIRM, "The PS2's start-up menu starts this file.");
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

    // Nor do the rules of the PATH commands alone: an APA-Jail disk's other partitions, OPL's partition unknown, and
    // Loadout Bay's own file and the loadout-bay.cfg beside it, which it saves over (paths_save_target), as before.
    struct guard_setup jail = new_setup();
    jail.apa_jail = 1;
    expect_boot(&jail, "hdd0:+MEDIA/loadout-bay.elf", GUARD_FREE);
    expect_boot(&jail, "hdd0:__common/loadout-bay.elf", GUARD_FREE);
    struct guard_setup unknown = new_setup();
    unknown.opl_unknown = 1;
    expect_boot(&unknown, "hdd0:+MEDIA/loadout-bay.elf", GUARD_FREE);
    unknown.opl_partition[0] = '\0';
    expect_boot(&unknown, "hdd0:+MEDIA/loadout-bay.elf", GUARD_FREE);
    struct guard_setup own = new_setup();
    own.bay = must_parse("hdd0:+MEDIA/loadout-bay.elf");
    own.bay_known = 1;
    expect_boot(&own, "hdd0:+MEDIA/loadout-bay.elf", GUARD_FREE);
    expect_boot(&own, "hdd0:+MEDIA/loadout-bay.cfg", GUARD_FREE);
    own.bay = must_parse("mass0:/APPS/loadout-bay.elf");
    expect_boot(&own, "mass0:/APPS/loadout-bay.elf", GUARD_FREE);
    // But for a Loadout Bay in a partition of the PS2's own system, every __ name but __common, which is Never now. The
    // disk's driver tells __COMMON from __common, so that is another __ name.
    expect_boot(&setup, "hdd0:__newname/loadout-bay.elf", GUARD_NEVER);
    expect_boot(&setup, "hdd0:__Loadout/loadout-bay.elf", GUARD_NEVER);
    expect_boot(&setup, "hdd0:__COMMON/loadout-bay.elf", GUARD_NEVER);
    expect_boot(&setup, "hdd0:__common/loadout-bay.elf", GUARD_FREE);
    expect_boot(&setup, "hdd0:+MEDIA/loadout-bay.elf", GUARD_FREE);
    expect_boot(&setup, "hdd0:PP.APPS/loadout-bay.elf", GUARD_NEVER);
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

    // A ':' inside a name: a memory card's driver keeps it, as games make such files, so on both cards it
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

// --- The hard disk's partitions open to files ---

#define SYSTEM_REASON "The PS2's own system keeps its data here."
#define START_REASON "The PS2 starts from these files, and changing them can stop it from starting."
#define HDD_OSD_REASON "HDD-OSD lists this partition among its games and apps, and Loadout leaves it as it is."
#define POPS_REASON "POPStarter keeps PS1 games here, and Loadout leaves them as they are."
#define LINUX_REASON "Another system lives here, and Loadout leaves it alone."
#define OPL_FILE_REASON "OPL finds its partition through this file, so Loadout leaves it as it is."
#define OPL_FOLDER_REASON "OPL finds its partition through a file inside this folder."
#define APA_JAIL_REASON                                                                                                \
    "This hard disk is shared with a PC's partitions, as PSBBN sets it up, so Loadout changes files only in OPL's partition."
#define BAY_FILE_REASON "You start Loadout Bay from this file."
#define BAY_CONFIG_REASON "Loadout Bay reads its network settings from this file."
#define BAY_FOLDER_REASON "You start Loadout Bay from a file inside this folder."
#define BAY_KEPT_REASON "Loadout Bay keeps itself here."
#define OPL_UNKNOWN_REASON "Loadout couldn't read which partition OPL uses, so this partition might be OPL's."
#define STICK_MADE_REASON "The PS2 would start from this file on a USB stick, so Loadout doesn't make it."
#define STICK_THERE_REASON "The PS2 can start from this file on a USB stick, so Loadout leaves it as it is."

static const enum guard_op every_change[] = {GUARD_WRITE, GUARD_DELETE, GUARD_MKDIR, GUARD_RENAME_FROM, GUARD_RENAME_TO};
#define EVERY_CHANGE (sizeof(every_change) / sizeof(every_change[0]))

// Each change of text has class expected with reason, by guard_classify and, for a Never, by guard_classify_place too.
static void expect_every_change(const struct guard_setup *setup, const char *text, enum guard_class expected,
                                const char *reason)
{
    for (size_t i = 0; i < EVERY_CHANGE; i++)
    {
        expect_reason(setup, text, every_change[i], expected, reason);
        if (expected == GUARD_NEVER)
            expect_place(setup, text, every_change[i], GUARD_NEVER);
    }
    expect_class(setup, text, GUARD_READ, GUARD_FREE);
}

static void test_partitions(void)
{
    struct guard_setup setup = new_setup();

    // Every partition but the Never ones may change, file by file: +MEDIA, __common, another tool's.
    expect_every_change(&setup, "hdd0:+MEDIA/x", GUARD_FREE, "");
    expect_every_change(&setup, "hdd0:+MEDIA", GUARD_FREE, "");
    expect_every_change(&setup, "hdd0:__common/SOMEAPP/x.cfg", GUARD_FREE, "");
    expect_every_change(&setup, "hdd0:__common/x", GUARD_FREE, "");
    expect_every_change(&setup, "hdd0:+OPL2/APPS/x.elf", GUARD_FREE, "");
    expect_every_change(&setup, "hdd0:FILES/x", GUARD_FREE, "");
    expect_every_change(&setup, "hdd0:_x/y", GUARD_FREE, "");
    expect_every_change(&setup, "hdd0:P.x/y", GUARD_FREE, "");

    // The Never partitions, each with its reason: every other __ name, as the PS2's own system may make more.
    expect_every_change(&setup, "hdd0:__newname/x", GUARD_NEVER, SYSTEM_REASON);
    expect_every_change(&setup, "hdd0:__newname", GUARD_NEVER, SYSTEM_REASON);
    expect_every_change(&setup, "hdd0:__net/x", GUARD_NEVER, SYSTEM_REASON);
    expect_every_change(&setup, "hdd0:__contents/x", GUARD_NEVER, SYSTEM_REASON);
    expect_every_change(&setup, "hdd0:__common2/x", GUARD_NEVER, SYSTEM_REASON);
    expect_every_change(&setup, "hdd0:__commo/x", GUARD_NEVER, SYSTEM_REASON);
    expect_every_change(&setup, "hdd0:__/x", GUARD_NEVER, SYSTEM_REASON);
    // __common in that very case: the disk's driver compares a partition's name byte for byte (apa.c, memcmp).
    expect_every_change(&setup, "hdd0:__COMMON/x", GUARD_NEVER, SYSTEM_REASON);
    expect_every_change(&setup, "hdd0:__Common/x", GUARD_NEVER, SYSTEM_REASON);
    expect_every_change(&setup, "hdd0:__system/x", GUARD_NEVER, START_REASON);
    expect_every_change(&setup, "hdd0:__sysconf/x", GUARD_NEVER, START_REASON);
    expect_every_change(&setup, "hdd0:PP.FHDB.APPS/x", GUARD_NEVER, HDD_OSD_REASON);
    expect_every_change(&setup, "hdd0:pp.SLUS-21269.HDL.Bully/x", GUARD_NEVER, HDD_OSD_REASON);
    expect_every_change(&setup, "hdd0:__.POPS/x", GUARD_NEVER, POPS_REASON);
    expect_every_change(&setup, "hdd0:__.POPS0/x", GUARD_NEVER, POPS_REASON);
    expect_every_change(&setup, "hdd0:__linux.1/x", GUARD_NEVER, LINUX_REASON);

    // A Never partition stays so as OPL's, apart from __common, and on an APA-Jail disk.
    struct guard_setup net = new_setup();
    strcpy(net.opl_partition, "__net");
    expect_every_change(&net, "hdd0:__net/APPS/x", GUARD_NEVER, SYSTEM_REASON);
    net.apa_jail = 1;
    expect_every_change(&net, "hdd0:__net/APPS/x", GUARD_NEVER, SYSTEM_REASON);
    expect_every_change(&net, "hdd0:PP.x/y", GUARD_NEVER, HDD_OSD_REASON);

    // What a launcher names: a '?' it fills in is a Never place only where every name it can make is one.
    static const struct
    {
        const char *value;
        int never;
    } launched[] = {
        {"hdd0:__newname:pfs:/B?X/x.elf", 1}, {"hdd0:__common:pfs:/B?X/x.elf", 0}, {"hdd0:__comm?n:pfs:/x.elf", 0},
        {"hdd0:__?ommon:pfs:/x.elf", 0},      {"hdd0:__COMMON:pfs:/?.elf", 1},      {"hdd0:__common?:pfs:/x.elf", 1},
        {"hdd0:__COMM?N:pfs:/x.elf", 1},      {"hdd0:__?OMMON:pfs:/x.elf", 1},
        {"hdd0:__sysco?f:pfs:/x.elf", 1},     {"hdd0:_?net:pfs:/x.elf", 0},         {"hdd0:?_net:pfs:/x.elf", 0},
        {"hdd0:__mb?:pfs:/x.elf", 1},         {"hdd0:+MEDIA:pfs:/?.elf", 0},        {"hdd0:P?.x:pfs:/x.elf", 0},
    };
    for (size_t i = 0; i < sizeof(launched) / sizeof(launched[0]); i++)
    {
        struct guard_path path;
        int both = 0;
        int wild = 0;
        memset(&path, 0, sizeof(path));
        int read = guard_from_launcher(launched[i].value, &path, &both, &wild);
        if (read != 0 || guard_never_place(&path) != launched[i].never)
        {
            printf("FAIL never place %s: read %d, never %d\n", launched[i].value, read, guard_never_place(&path));
            failures++;
        }
    }
}

// OPL finds its partition through hdd0:__common/OPL/conf_hdd.cfg, whichever partition OPL uses.
static void test_opl_partition_file(void)
{
    struct guard_setup plus = new_setup();
    struct guard_setup common = new_setup();
    strcpy(common.opl_partition, "__common");
    const struct guard_setup *const setups[] = {&plus, &common};
    for (size_t s = 0; s < sizeof(setups) / sizeof(setups[0]); s++)
    {
        const struct guard_setup *setup = setups[s];
        expect_every_change(setup, "hdd0:__common/OPL/conf_hdd.cfg", GUARD_NEVER, OPL_FILE_REASON);
        expect_every_change(setup, "hdd0:__COMMON/opl/CONF_HDD.CFG", GUARD_NEVER, OPL_FILE_REASON);
        expect_reason(setup, "hdd0:__common/OPL", GUARD_DELETE, GUARD_NEVER, s == 0 ? OPL_FOLDER_REASON
                                                                                  : "Loadout Bay keeps itself in this folder.");
        expect_class(setup, "hdd0:__common/OPL", GUARD_RENAME_FROM, GUARD_NEVER);
        expect_class(setup, "hdd0:__common", GUARD_DELETE, GUARD_NEVER);
        expect_class(setup, "hdd0:__common/opl", GUARD_RENAME_FROM, GUARD_NEVER);
        expect_place(setup, "hdd0:__common/OPL", GUARD_DELETE, GUARD_NEVER);
        expect_class(setup, "hdd0:__common/OPL", GUARD_MKDIR, GUARD_FREE);
        // A device rule: Loadout Bay never saves its own update there either.
        expect_boot(setup, "hdd0:__common/OPL/conf_hdd.cfg", GUARD_NEVER);
    }
    expect_reason(&plus, "hdd0:__common/OPL", GUARD_RENAME_FROM, GUARD_NEVER, OPL_FOLDER_REASON);
    expect_reason(&plus, "hdd0:__common", GUARD_DELETE, GUARD_NEVER, OPL_FOLDER_REASON);
    // Beside it, and in another partition, files may change.
    expect_every_change(&plus, "hdd0:__common/OPL/conf_hdd.cfg2", GUARD_FREE, "");
    expect_every_change(&plus, "hdd0:__common/OPL/x/conf_hdd.cfg", GUARD_FREE, "");
    expect_every_change(&plus, "hdd0:__common/conf_hdd.cfg", GUARD_FREE, "");
    expect_every_change(&plus, "hdd0:+MEDIA/OPL/conf_hdd.cfg", GUARD_FREE, "");
    expect_class(&plus, "hdd0:+OPL/conf_hdd.cfg", GUARD_WRITE, GUARD_CONFIRM); // OPL's settings, at its partition's root
    // With OPL in __common, OPL's other settings files there still ask.
    expect_reason(&common, "hdd0:__common/OPL/conf_opl.cfg", GUARD_WRITE, GUARD_CONFIRM, "OPL keeps its settings in this file.");
    expect_reason(&common, "hdd0:__common/OPL/conf_network.cfg", GUARD_DELETE, GUARD_CONFIRM,
                  "OPL keeps its settings in this file.");
    // A driver a launcher loads keeps its own reason, as the rules' order says.
    struct guard_setup listed = new_setup();
    add_path(listed.never, &listed.never_count, "hdd0:__common/OPL/conf_hdd.cfg");
    expect_reason(&listed, "hdd0:__common/OPL/conf_hdd.cfg", GUARD_WRITE, GUARD_NEVER,
                  "A launcher loads this driver when the PS2 starts.");
}

// Loadout's record of the change of OPL's partition, and its mark at any partition's root.
#define ASKS_LINE "Loadout asks before it changes the hard disk's partitions."
static void test_opl_record(void)
{
    static const char why[] = "Loadout keeps its record of OPL's partition here.";
    struct guard_setup plus = new_setup();
    struct guard_setup jail = new_setup();
    struct guard_setup unknown = new_setup();
    jail.apa_jail = 1;
    unknown.opl_unknown = 1;
    unknown.config_unparsed = 1;
    const struct guard_setup *const setups[] = {&plus, &jail, &unknown};
    for (size_t s = 0; s < sizeof(setups) / sizeof(setups[0]); s++)
    {
        static const char *const files[] = {
            "hdd0:__common/OPL/loadout-opl.cfg", "hdd0:__common/OPL/loadout-opl.cfg.part", "hdd0:__common/OPL/loadout-opl.cfg.bak",
            "hdd0:__COMMON/opl/LOADOUT-OPL.CFG", "hdd0:__common/OPL/Loadout-Opl.cfg.BAK", "hdd0:+OPL/loadout-move.cfg",
            "hdd0:+OPL2/loadout-move.cfg", "hdd0:+opl10/LOADOUT-MOVE.CFG", "hdd0:+MEDIA/loadout-move.cfg",
            "hdd0:__common/loadout-move.cfg", "hdd0:__common/OPL/conf_hdd.cfg.lost", "hdd0:__common/OPL/conf_hdd.cfg.lost2",
            "hdd0:__common/OPL/CONF_HDD.CFG.LOST9", "hdd0:__common/loadout-opl.cfg.end", "hdd0:+OPL2/loadout-move-whole.cfg",
            "hdd0:+MEDIA/Loadout-Move-Whole.cfg", "hdd0:__common/OPL/conf_hdd.cfg.part", "hdd0:__common/opl/Conf_Hdd.cfg.PART"};
        for (size_t f = 0; f < sizeof(files) / sizeof(files[0]); f++)
        {
            expect_every_change(setups[s], files[f], GUARD_NEVER, why);
            expect_boot(setups[s], files[f], GUARD_NEVER);
            expect_class(setups[s], files[f], GUARD_READ, GUARD_FREE);
        }

        // The folder goes as little as with conf_hdd.cfg in it, and for that one's reason.
        expect_class(setups[s], "hdd0:__common/OPL", GUARD_DELETE, GUARD_NEVER);
        expect_class(setups[s], "hdd0:__common/OPL", GUARD_RENAME_FROM, GUARD_NEVER);
        // The PS2's own partitions keep their own reason.
        expect_every_change(setups[s], "hdd0:__net/loadout-move.cfg", GUARD_NEVER, SYSTEM_REASON);
    }

    // Names like them elsewhere, and what lies beside them, change as ever.
    static const char *const others[] = {"hdd0:+OPL2/x/loadout-move.cfg", "hdd0:+OPL2/loadout-move.cfg2", "hdd0:+OPL2/loadout-opl.cfg",
                                         "hdd0:__common/conf_hdd.cfg.part", "hdd0:+OPL2/OPL/conf_hdd.cfg.part",
                                         "hdd0:__common/OPL/conf_hdd.cfg.bak", "hdd0:__common/OPL/conf_hdd.cfg.lost1", "hdd0:__common/OPL/conf_hdd.cfg.lost10",
                                         "hdd0:+OPL2/x/loadout-move-whole.cfg",
                                         "hdd0:__common/loadout-opl.cfg", "hdd0:__common/OPL/loadout-opl.cfg.old",
                                         "hdd0:__common/OPL/x/loadout-opl.cfg", "mass0:/loadout-move.cfg", "mass0:/OPL/loadout-opl.cfg"};
    for (size_t i = 0; i < sizeof(others) / sizeof(others[0]); i++)
        expect_every_change(&plus, others[i], GUARD_FREE, "");
    // A partition that holds the mark can be removed.
    char reason[GUARD_REASON_MAX];
    if (guard_classify_partition(&plus, "+OPL2", GUARD_PART_FILES, reason, sizeof(reason)) != GUARD_CONFIRM)
    {
        printf("FAIL the partition with a mark: %s\n", reason);
        failures++;
    }
}

// After a move both partitions have a Loadout Bay: the menu still starts the old one's, this copy runs from the new one's.
static void test_two_bays(void)
{
    char reason[GUARD_REASON_MAX];
    struct guard_setup setup = new_setup();
    strcpy(setup.opl_partition, "+OPL2");
    add_path(setup.confirm, &setup.confirm_count, "hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf");
    guard_parse("hdd0:+OPL2/APPS/Loadout-Bay/loadout-bay.elf", &setup.bay);
    setup.bay_known = 1;
    // The new one, with its folder and its partition, is Loadout Bay's own: there is always one left.
    expect_every_change(&setup, "hdd0:+OPL2/APPS/Loadout-Bay/loadout-bay.elf", GUARD_NEVER, BAY_KEPT_REASON);
    expect_class(&setup, "hdd0:+OPL2/APPS/Loadout-Bay", GUARD_DELETE, GUARD_NEVER);
    expect_class(&setup, "hdd0:+OPL2/APPS", GUARD_RENAME_FROM, GUARD_NEVER);
    if (guard_classify_partition(&setup, "+OPL2", GUARD_PART_FILES, reason, sizeof(reason)) != GUARD_NEVER)
    {
        printf("FAIL OPL's new partition may go\n");
        failures++;
    }

    // Its partition asks too, and says what goes with it; so does any other that a launcher starts a Loadout Bay from.
    static const char *const starts[] = {"hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf", "hdd0:+opl/LOADOUT-BAY.ELF", "hdd0:+OPL/x/Loadout-Bay.elf"};
    for (size_t i = 0; i < sizeof(starts) / sizeof(starts[0]); i++)
    {
        guard_parse(starts[i], &setup.confirm[0]);
        if (guard_classify_partition(&setup, "+OPL", GUARD_PART_FILES, reason, sizeof(reason)) != GUARD_CONFIRM
            || strcmp(reason, "The PS2's start-up menu starts Loadout Bay from this partition. " ASKS_LINE) != 0)
        {
            printf("FAIL the partition of the menu's Loadout Bay, %s: %s\n", starts[i], reason);
            failures++;
        }
    }
    static const char *const others[] = {"hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF", "hdd0:+OPL/my-loadout-bay.elf", "hdd0:+MEDIA/loadout-bay.elf",
                                         "mass0:/loadout-bay.elf", "hdd0:+OPL/loadout-bay.elf/x.elf"};
    for (size_t i = 0; i < sizeof(others) / sizeof(others[0]); i++)
    {
        guard_parse(others[i], &setup.confirm[0]);
        if (guard_classify_partition(&setup, "+OPL", GUARD_PART_FILES, reason, sizeof(reason)) != GUARD_CONFIRM
            || strcmp(reason, ASKS_LINE) != 0)
        {
            printf("FAIL a partition the menu starts no Loadout Bay from, %s: %s\n", others[i], reason);
            failures++;
        }
    }
    // A launcher's settings that can't be read may name it: Loadout Bay can't tell, and removes none.
    setup.config_unparsed = 1;
    if (guard_classify_partition(&setup, "+OPL", GUARD_PART_FILES, reason, sizeof(reason)) != GUARD_NEVER
        || strcmp(reason, "Loadout couldn't read which partitions the PS2 needs, so it removes none.") != 0)
    {
        printf("FAIL a launcher's settings unread: %s\n", reason);
        failures++;
    }
    setup.config_unparsed = 0;
    guard_parse(starts[0], &setup.confirm[0]);

    // The old one asks as the menu's file it is, and so does its folder.
    expect_class(&setup, "hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf", GUARD_DELETE, GUARD_CONFIRM);
    expect_class(&setup, "hdd0:+OPL/APPS/Loadout-Bay", GUARD_DELETE, GUARD_CONFIRM);
    // Where the restart failed, this copy still runs from the old one: its partition stays, and the file asks.
    guard_parse("hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf", &setup.bay);
    expect_reason(&setup, "hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf", GUARD_DELETE, GUARD_CONFIRM, "You start Loadout Bay from this file.");
    if (guard_classify_partition(&setup, "+OPL", GUARD_PART_FILES, reason, sizeof(reason)) != GUARD_NEVER
        || strcmp(reason, "Loadout Bay runs from this partition, so Loadout keeps it.") != 0)
    {
        printf("FAIL the partition Loadout Bay runs from: %s\n", reason);
        failures++;
    }
    expect_every_change(&setup, "hdd0:+OPL2/APPS/Loadout-Bay/loadout-bay.elf", GUARD_NEVER, BAY_KEPT_REASON);
}

// On an APA-Jail disk files change only in OPL's partition, with the APA-Jail line elsewhere.
static void test_apa_jail(void)
{
    struct guard_setup setup = new_setup();
    setup.apa_jail = 1;
    add_path(setup.configs, &setup.config_count, "hdd0:__sysconf/FMCB/FREEHDB.CNF");
    add_path(setup.configs, &setup.config_count, "hdd0:+MEDIA/CFG/launcher.cnf");
    add_path(setup.confirm, &setup.confirm_count, "hdd0:+MEDIA/APPS/run.elf");
    expect_every_change(&setup, "hdd0:+MEDIA/x", GUARD_NEVER, APA_JAIL_REASON);
    expect_every_change(&setup, "hdd0:__common/x", GUARD_NEVER, APA_JAIL_REASON);
    expect_every_change(&setup, "hdd0:+MEDIA/APPS/run.elf", GUARD_NEVER, APA_JAIL_REASON);
    expect_every_change(&setup, "hdd0:+OPL2/x", GUARD_NEVER, APA_JAIL_REASON);
    expect_every_change(&setup, "hdd0:__common/OPL/conf_hdd.cfg", GUARD_NEVER, OPL_FILE_REASON);
    expect_every_change(&setup, "hdd0:__net/x", GUARD_NEVER, SYSTEM_REASON);
    // OPL's partition as before.
    expect_every_change(&setup, "hdd0:+OPL/APPS/wLaunchELF/BOOT.ELF", GUARD_FREE, "");
    expect_reason(&setup, "hdd0:+OPL/conf_opl.cfg", GUARD_WRITE, GUARD_CONFIRM, "OPL keeps its settings in this file.");
    expect_reason(&setup, "hdd0:+OPL/APPS/Loadout-Bay/x", GUARD_WRITE, GUARD_NEVER, BAY_KEPT_REASON);
    // A launcher's settings file elsewhere still asks; making things beside it doesn't.
    expect_reason(&setup, "hdd0:__sysconf/FMCB/FREEHDB.CNF", GUARD_WRITE, GUARD_CONFIRM,
                  "A launcher reads its settings from this file.");
    expect_reason(&setup, "hdd0:+MEDIA/CFG/launcher.cnf", GUARD_DELETE, GUARD_CONFIRM,
                  "A launcher reads its settings from this file.");
    expect_reason(&setup, "hdd0:+MEDIA/CFG/launcher.cnf", GUARD_MKDIR, GUARD_NEVER, APA_JAIL_REASON);
    // Memory cards and the stick as on any PS2.
    expect_class(&setup, "mass0:/APPS/x", GUARD_WRITE, GUARD_FREE);
    expect_class(&setup, "mc0:/APPS/x", GUARD_WRITE, GUARD_CONFIRM);
    // Without OPL's partition, none.
    setup.opl_partition[0] = '\0';
    expect_every_change(&setup, "hdd0:+OPL/APPS/x", GUARD_NEVER, APA_JAIL_REASON);
    check("the APA-Jail line fits", strlen(APA_JAIL_REASON) < GUARD_REASON_MAX);
}

// Loadout Bay's own file, where it was started from (bay=), and the loadout-bay.cfg beside it, ask first wherever they are.
static void test_bay_file(void)
{
    static const struct
    {
        const char *bay;
        const char *config;
        const char *folder;
    } places[] = {
        {"mass0:/loadout-bay.elf", "mass0:/loadout-bay.cfg", "mass0:/"},
        {"mass0:/APPS/BAY/loadout-bay.elf", "mass0:/APPS/BAY/loadout-bay.cfg", "mass0:/APPS"},
        {"mc0:/APPS/loadout-bay.elf", "mc0:/APPS/loadout-bay.cfg", "mc0:/APPS"},
        {"mc1:/BAY/LB.ELF", "mc1:/BAY/loadout-bay.cfg", "mc1:/BAY"},
        {"hdd0:__common/loadout-bay.elf", "hdd0:__common/loadout-bay.cfg", NULL},
        {"hdd0:__common/LB/loadout-bay.elf", "hdd0:__common/LB/loadout-bay.cfg", "hdd0:__common/LB"},
        {"hdd0:+MEDIA/APPS/loadout-bay.elf", "hdd0:+MEDIA/APPS/loadout-bay.cfg", "hdd0:+MEDIA"},
        {"hdd0:+OPL/BAY/loadout-bay.elf", "hdd0:+OPL/BAY/loadout-bay.cfg", "hdd0:+OPL/BAY"},
    };
    static const enum guard_op file_changes[] = {GUARD_WRITE, GUARD_DELETE, GUARD_RENAME_FROM, GUARD_RENAME_TO};
    for (size_t p = 0; p < sizeof(places) / sizeof(places[0]); p++)
    {
        struct guard_setup setup = new_setup();
        setup.bay = must_parse(places[p].bay);
        setup.bay_known = 1;
        for (size_t i = 0; i < sizeof(file_changes) / sizeof(file_changes[0]); i++)
        {
            expect_reason(&setup, places[p].bay, file_changes[i], GUARD_CONFIRM, BAY_FILE_REASON);
            expect_place(&setup, places[p].bay, file_changes[i], GUARD_CONFIRM);
            expect_reason(&setup, places[p].config, file_changes[i], GUARD_CONFIRM, BAY_CONFIG_REASON);
            expect_place(&setup, places[p].config, file_changes[i], GUARD_CONFIRM);
        }
        if (places[p].folder)
        {
            expect_reason(&setup, places[p].folder, GUARD_DELETE, GUARD_CONFIRM, BAY_FOLDER_REASON);
            expect_reason(&setup, places[p].folder, GUARD_RENAME_FROM, GUARD_CONFIRM, BAY_FOLDER_REASON);
            expect_place(&setup, places[p].folder, GUARD_DELETE, GUARD_CONFIRM);
        }
        // In any case; and without bay=, as before.
        struct guard_path upper = must_parse(places[p].bay);
        for (char *c = upper.inner; *c; c++)
            *c = (char)(*c >= 'a' && *c <= 'z' ? *c - 'a' + 'A' : *c);
        char text[GUARD_PATH_MAX + 1];
        check("the bay's path in upper case", guard_format(&upper, text, sizeof(text)) == 0);
        expect_reason(&setup, text, GUARD_WRITE, GUARD_CONFIRM, BAY_FILE_REASON);
        setup.bay_known = 0;
        if (setup.bay.device == GUARD_MC0 || setup.bay.device == GUARD_MC1)
            expect_reason(&setup, places[p].bay, GUARD_WRITE, GUARD_CONFIRM, CARD_REASON);
        else
            expect_class(&setup, places[p].bay, GUARD_WRITE, GUARD_FREE);
    }

    // The others beside it, and the folder's own making, stay as they are.
    struct guard_setup stick = new_setup();
    stick.bay = must_parse("mass0:/APPS/loadout-bay.elf");
    stick.bay_known = 1;
    expect_every_change(&stick, "mass0:/APPS/other.elf", GUARD_FREE, "");
    expect_every_change(&stick, "mass0:/APPS/loadout-bay.elf.txt", GUARD_FREE, "");
    expect_every_change(&stick, "mass0:/loadout-bay.cfg", GUARD_FREE, "");
    expect_every_change(&stick, "mass0:/APPS2/loadout-bay.elf", GUARD_FREE, "");
    expect_class(&stick, "mass0:/APPS", GUARD_MKDIR, GUARD_FREE);
    expect_class(&stick, "mass0:/APPS", GUARD_WRITE, GUARD_FREE);
    // A launcher's file beside it leaves the folder Loadout Bay's; a launcher's driver inside it is still Never.
    add_path(stick.confirm, &stick.confirm_count, "mass0:/APPS/NHDDL.ELF");
    expect_reason(&stick, "mass0:/APPS", GUARD_DELETE, GUARD_CONFIRM, BAY_FOLDER_REASON);
    add_path(stick.never, &stick.never_count, "mass0:/APPS/X/USBD.IRX");
    expect_reason(&stick, "mass0:/APPS", GUARD_DELETE, GUARD_NEVER, "A launcher loads a driver inside this folder.");
    expect_reason(&stick, "mass0:/APPS/X", GUARD_DELETE, GUARD_NEVER, "A launcher loads a driver inside this folder.");
    // One a launcher starts is told as Loadout Bay's.
    add_path(stick.confirm, &stick.confirm_count, "mass0:/APPS/loadout-bay.elf");
    expect_reason(&stick, "mass0:/APPS/loadout-bay.elf", GUARD_WRITE, GUARD_CONFIRM, BAY_FILE_REASON);
    // The stick's start files and the system's partitions stay Never, also as Loadout Bay's own.
    stick.bay = must_parse("mass0:/RESCUE.ELF");
    expect_reason(&stick, "mass0:/RESCUE.ELF", GUARD_DELETE, GUARD_NEVER, STICK_THERE_REASON);
    stick.bay = must_parse("hdd0:__sysconf/BAY/loadout-bay.elf");
    expect_every_change(&stick, "hdd0:__sysconf/BAY/loadout-bay.elf", GUARD_NEVER, START_REASON);
    expect_every_change(&stick, "hdd0:__sysconf/BAY/loadout-bay.cfg", GUARD_NEVER, START_REASON);
    // In OPL's partition, Loadout Bay's folder stays Never.
    struct guard_setup opl = new_setup();
    opl.bay = must_parse("hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf");
    opl.bay_known = 1;
    expect_every_change(&opl, "hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf", GUARD_NEVER, BAY_KEPT_REASON);
    expect_every_change(&opl, "hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.cfg", GUARD_NEVER, BAY_KEPT_REASON);
    expect_reason(&opl, "hdd0:+OPL/APPS", GUARD_DELETE, GUARD_NEVER, "Loadout Bay keeps itself in this folder.");
    // On a multi-install card FreeMcBoot's APPS stays its own.
    struct guard_setup multi = new_setup();
    multi.card_multi_install[0] = 1;
    multi.bay = must_parse("mc0:/APPS/loadout-bay.elf");
    multi.bay_known = 1;
    expect_class(&multi, "mc0:/APPS/loadout-bay.elf", GUARD_WRITE, GUARD_NEVER);

    check("Loadout Bay's reasons fit", strlen(BAY_FILE_REASON) < GUARD_REASON_MAX
                                           && strlen(BAY_CONFIG_REASON) < GUARD_REASON_MAX
                                           && strlen(BAY_FOLDER_REASON) < GUARD_REASON_MAX);
    check("the settings file's name", strcmp(GUARD_BAY_CONFIG, "loadout-bay.cfg") == 0);
}

// OPL's partition unknown (setup_opl_unknown: __common there and not mounted, its conf_hdd.cfg there and not read whole,
// or naming a partition Loadout Bay won't use): a change in any partition but OPL's asks first.
static void test_opl_unknown(void)
{
    // __common doesn't mount, or conf_hdd.cfg can't be read: OPL's own fallback, +OPL, is the partition known.
    struct guard_setup guessed = new_setup();
    guessed.opl_unknown = 1;
    expect_every_change(&guessed, "hdd0:+MEDIA/x", GUARD_CONFIRM, OPL_UNKNOWN_REASON);
    expect_every_change(&guessed, "hdd0:__common/x", GUARD_CONFIRM, OPL_UNKNOWN_REASON);
    expect_every_change(&guessed, "hdd0:+OPL2/APPS/Loadout-Bay/loadout-bay.elf", GUARD_CONFIRM, OPL_UNKNOWN_REASON);
    expect_every_change(&guessed, "hdd0:+OPL/APPS/wLaunchELF/BOOT.ELF", GUARD_FREE, "");
    expect_every_change(&guessed, "hdd0:+OPL/APPS/Loadout-Bay/x", GUARD_NEVER, BAY_KEPT_REASON);
    expect_every_change(&guessed, "hdd0:__net/x", GUARD_NEVER, SYSTEM_REASON);
    expect_every_change(&guessed, "hdd0:__common/OPL/conf_hdd.cfg", GUARD_NEVER, OPL_FILE_REASON);
    expect_every_change(&guessed, "mass0:/APPS/x", GUARD_FREE, "");
    expect_reason(&guessed, "mc0:/APPS/x", GUARD_WRITE, GUARD_CONFIRM, CARD_REASON);
    // A folder walk judges each place by itself: the folder's own change asks (paths.c), as for a memory card.
    expect_place(&guessed, "hdd0:+MEDIA/x", GUARD_WRITE, GUARD_FREE);
    // A stricter rule keeps its reason.
    add_path(guessed.confirm, &guessed.confirm_count, "hdd0:+MEDIA/run.elf");
    expect_reason(&guessed, "hdd0:+MEDIA/run.elf", GUARD_WRITE, GUARD_CONFIRM, "The PS2's start-up menu starts this file.");
    // On an APA-Jail disk the other partitions stay Never.
    guessed.apa_jail = 1;
    expect_every_change(&guessed, "hdd0:+MEDIA/x", GUARD_NEVER, APA_JAIL_REASON);
    expect_every_change(&guessed, "hdd0:+OPL/APPS/x", GUARD_FREE, "");

    // conf_hdd.cfg names a partition Loadout Bay won't use: none is OPL's, so every partition asks.
    struct guard_setup none = new_setup();
    none.opl_partition[0] = '\0';
    none.opl_unknown = 1;
    expect_every_change(&none, "hdd0:+OPL/APPS/x", GUARD_CONFIRM, OPL_UNKNOWN_REASON);
    expect_every_change(&none, "hdd0:+MEDIA/x", GUARD_CONFIRM, OPL_UNKNOWN_REASON);
    struct guard_setup never = new_setup();
    strcpy(never.opl_partition, "__net");
    never.opl_unknown = 1;
    expect_every_change(&never, "hdd0:+OPL/APPS/x", GUARD_CONFIRM, OPL_UNKNOWN_REASON);
    expect_every_change(&never, "hdd0:__net/APPS/x", GUARD_NEVER, SYSTEM_REASON);

    // Without OPL's partition at all (the disk not read), the same.
    struct guard_setup unread = new_setup();
    unread.opl_partition[0] = '\0';
    expect_every_change(&unread, "hdd0:+OPL/APPS/x", GUARD_CONFIRM, OPL_UNKNOWN_REASON);

    // With none of them, as before.
    struct guard_setup known = new_setup();
    expect_every_change(&known, "hdd0:+MEDIA/x", GUARD_FREE, "");
    check("the unknown partition's line fits", strlen(OPL_UNKNOWN_REASON) < GUARD_REASON_MAX);
}

// The stick's start files: made never; there already, left as they are.
static void test_stick_reasons(void)
{
    struct guard_setup setup = new_setup();
    static const char *const files[] = {"mass0:/RESCUE.ELF", "mass0:/PS2BBL/CONFIG.INI", "mass0:/freemcb.cnf",
                                        "mass0:/FREEHDB.CNF", "mass0:/FUNTUNA.CNF"};
    for (size_t i = 0; i < sizeof(files) / sizeof(files[0]); i++)
    {
        expect_reason(&setup, files[i], GUARD_WRITE, GUARD_NEVER, STICK_MADE_REASON);
        expect_reason(&setup, files[i], GUARD_MKDIR, GUARD_NEVER, STICK_MADE_REASON);
        expect_reason(&setup, files[i], GUARD_RENAME_TO, GUARD_NEVER, STICK_MADE_REASON);
        expect_reason(&setup, files[i], GUARD_DELETE, GUARD_NEVER, STICK_THERE_REASON);
        expect_reason(&setup, files[i], GUARD_RENAME_FROM, GUARD_NEVER, STICK_THERE_REASON);
    }
    // A folder that holds one, deleted, takes it along: the walk judges it so (paths.c).
    expect_place(&setup, "mass0:/PS2BBL/CONFIG.INI", GUARD_DELETE, GUARD_NEVER);
    check("the stick's lines fit", strlen(STICK_THERE_REASON) < GUARD_REASON_MAX);
}

// A partition named with a space before it: the disk's driver skips the spaces (hdd_fio.c, fioGetInput), so
// hdd0: __system would be __system. The guard takes no such name, judges a form of it as the driver reads it, and reads a
// launcher's value so too.
static void test_leading_space(void)
{
    // Its name rule: 1 to 32 bytes, no space first, no ',' (the start of a password). A space after it, a tab or a
    // case the driver keeps, so the name is that partition's own.
    check("+OPL is exact", guard_partition_exact("+OPL"));
    check("a space before +OPL", !guard_partition_exact(" +OPL"));
    check("two spaces before __system", !guard_partition_exact("  __system"));
    check("a space alone", !guard_partition_exact(" "));
    check("no name", !guard_partition_exact("") && !guard_partition_exact(NULL));
    check("a comma", !guard_partition_exact("+O,L") && !guard_partition_exact("__system,pw"));
    check("a space after", guard_partition_exact("+OPL "));
    check("a tab first", guard_partition_exact("\t+OPL"));
    check("32 bytes", guard_partition_exact("PPPPPPPPPPPPPPPPPPPPPPPPPPPPPPPP"));
    check("33 bytes", !guard_partition_exact("PPPPPPPPPPPPPPPPPPPPPPPPPPPPPPPPP"));

    // Each protected place reached so: refused by guard_parse, and by guard_decode with a space or %20.
    static const char *const places[] = {"__system/osd/osdmain.elf",  "__sysconf/FMCB/FREEHDB.CNF",
                                         "__common/OPL/conf_hdd.cfg", "+OPL/APPS/Loadout-Bay/loadout-bay.elf",
                                         "+OPL/APPS/Loadout-Bay/loadout-bay.cfg", "+MEDIA/DRV/x.irx",
                                         "PP.FHDB.APPS/x",            "__net/x",
                                         "__common"};
    static const char *const before[] = {" ", "  ", "%20", "%20%20", " %20", "%20 "};
    for (size_t p = 0; p < sizeof(places) / sizeof(places[0]); p++)
        for (size_t b = 0; b < sizeof(before) / sizeof(before[0]); b++)
        {
            char text[GUARD_PATH_MAX + 1];
            struct guard_path path;
            memset(&path, 0, sizeof(path));
            snprintf(text, sizeof(text), "hdd0:%s%s", before[b], places[p]);
            int parsed = strchr(before[b], '%') ? -EINVAL : guard_parse(text, &path);
            int decoded = guard_decode(text, &path, NULL);
            if (parsed != -EINVAL || decoded != -EINVAL)
            {
                printf("FAIL %s: parse %d, decode %d (partition \"%s\"), expected both refused\n", text, parsed, decoded,
                       path.partition);
                failures++;
            }
        }
    expect_invalid("a partition of a space", "hdd0: /x");
    expect_undecoded("a partition of %20", "hdd0:%20/x");

    // A form judged is the partition as the driver reads it, without the spaces: Never there.
    struct guard_setup setup = new_setup();
    struct guard_path forms[GUARD_FORMS];
    int count = guard_forms("hdd0:  __system/osd/osdmain.elf", forms);
    check("forms of a spaced __system", count >= 1);
    for (int i = 0; i < count; i++)
    {
        char reason[GUARD_REASON_MAX];
        enum guard_class got = guard_classify_place(&setup, &forms[i], GUARD_DELETE, reason, sizeof(reason));
        if (strcmp(forms[i].partition, "__system") != 0 || got != GUARD_NEVER)
        {
            printf("FAIL form %d of a spaced __system: partition \"%s\", class %d\n", i, forms[i].partition, (int)got);
            failures++;
        }
    }

    // A launcher's value: its partition as the driver reads it, so a driver it loads is listed at +MEDIA, and a value in
    // the system's own partitions is a Never place.
    struct guard_path launcher;
    int both = 0;
    int wild = 0;
    memset(&launcher, 0, sizeof(launcher));
    int read = guard_from_launcher("hdd0: +MEDIA:pfs:/DRV/y.irx", &launcher, &both, &wild);
    if (read != 0 || strcmp(launcher.partition, "+MEDIA") != 0 || strcmp(launcher.inner, "DRV/y.irx") != 0)
    {
        printf("FAIL a launcher's spaced +MEDIA: read %d, partition [%s]\n", read, launcher.partition);
        failures++;
    }
    setup.never[setup.never_count++] = launcher;
    expect_reason(&setup, "hdd0:+MEDIA/DRV/y.irx", GUARD_WRITE, GUARD_NEVER, "A launcher loads this driver when the PS2 starts.");
    expect_reason(&setup, "hdd0:+MEDIA/DRV", GUARD_DELETE, GUARD_NEVER, "A launcher loads a driver inside this folder.");
    check("a launcher's OSDMenu form, spaced",
          guard_from_launcher("hdd0:   +MEDIA/APPS/x.elf", &launcher, &both, &wild) == 0
              && strcmp(launcher.partition, "+MEDIA") == 0);
    check("a launcher's spaced __system", guard_from_launcher("hdd0: __system:pfs:/osd/x.elf", &launcher, &both, &wild) == 0
                                              && guard_never_place(&launcher));
    check("a launcher's spaced __sysconf, wild",
          guard_from_launcher("hdd0:  __sysconf:pfs:/FMCB/X?.ELF", &launcher, &both, &wild) == 0 && wild
              && guard_never_place(&launcher));
    check("a launcher's spaced PP.", guard_from_launcher("hdd0: PP.FHDB.APPS:pfs:/x.elf", &launcher, &both, &wild) == 0
                                         && guard_never_place(&launcher));
    check("a launcher's partition of spaces", guard_from_launcher("hdd0:   :pfs:/x.elf", &launcher, &both, &wild) == -EINVAL);
    // 32 bytes after the spaces are the driver's longest name.
    check("a launcher's 32 bytes after a space",
          guard_from_launcher("hdd0: PPPPPPPPPPPPPPPPPPPPPPPPPPPPPPPP:pfs:/X.ELF", &launcher, &both, &wild) == 0);
    check("a launcher's 33 bytes after a space",
          guard_from_launcher("hdd0: PPPPPPPPPPPPPPPPPPPPPPPPPPPPPPPPP:pfs:/X.ELF", &launcher, &both, &wild) == -EINVAL);
}

// "Loadout can't change this place yet." is gone from Loadout Bay.
static void test_no_scope_text(void)
{
    // make -C ps2 test runs this in ps2/.
    DIR *dir = opendir("src");
    struct dirent *entry;
    int files = 0;
    check("ps2/src opens", dir != NULL);
    while (dir && (entry = readdir(dir)) != NULL)
    {
        char name[512];
        static char text[1 << 20];
        size_t length = strlen(entry->d_name);
        if (length < 3 || (strcmp(entry->d_name + length - 2, ".c") != 0 && strcmp(entry->d_name + length - 2, ".h") != 0))
            continue;
        snprintf(name, sizeof(name), "src/%s", entry->d_name);
        FILE *file = fopen(name, "rb");
        size_t read = file ? fread(text, 1, sizeof(text) - 1, file) : 0;
        if (file)
            fclose(file);
        text[read] = '\0';
        files++;
        if (strstr(text, "change this place yet") != NULL)
        {
            printf("FAIL %s still says \"Loadout can't change this place yet.\"\n", name);
            failures++;
        }
    }
    if (dir)
        closedir(dir);
    check("ps2/src's files read", files >= 40);
}

// A path on the USB stick whose inner is text's bytes, as a launcher's path read converted or a name the stick lists.
static struct guard_path stick_bytes(const char *text)
{
    struct guard_path path;
    memset(&path, 0, sizeof(path));
    path.device = GUARD_MASS;
    snprintf(path.inner, sizeof(path.inner), "%s", text);
    return path;
}

// Writes code point c as UTF-8 at out and ends it there.
static void put_utf8(unsigned c, char *out)
{
    size_t n = 0;
    if (c < 0x80)
        out[n++] = (char)c;
    else if (c < 0x800)
    {
        out[n++] = (char)(0xC0 | c >> 6);
        out[n++] = (char)(0x80 | (c & 0x3F));
    }
    else
    {
        out[n++] = (char)(0xE0 | c >> 12);
        out[n++] = (char)(0x80 | (c >> 6 & 0x3F));
        out[n++] = (char)(0x80 | (c & 0x3F));
    }
    out[n] = '\0';
}

// A launcher's FatFs also finds a name by its FAT short name, which its code page 869 up-cases otherwise than ff_wtoupper in
// three letters: ΐ to Ί, ΰ to Ύ, and π to the byte 0xC6, which FatFs reads as U+0A30. The guard takes each as all it may
// be, so it only matches more.
static uint32_t short_name_upper(uint32_t c)
{
    c = ff_wtoupper(c);
    return c == 0x0390 ? 0x038A : c == 0x03B0 ? 0x038E : c == 0x0A30 ? 0x03A0 : c;
}

// The stick's driver and the launchers' (both FatFs) find a name in any case by its up-case, letter by letter
// (ff_wtoupper), Greek letters too: a launcher's stick path in code page 869, read converted to UTF-8 (launchers.c), names
// the stick's file in whatever capitals either spells it. Each letter code page 869 has, by FatFs's own table, against every
// code point of the BMP.
static void test_fatfs_case(void)
{
    struct guard_path rule;
    struct guard_path path;
    memset(&rule, 0, sizeof(rule));
    memset(&path, 0, sizeof(path));
    rule.device = GUARD_MASS;
    path.device = GUARD_MASS;
    int wrong = 0;
    for (unsigned b = 0x80; b <= 0xFF; b++)
    {
        unsigned letter = ff_oem2uni((uint16_t)b, 869);
        put_utf8(letter, rule.inner);
        for (unsigned c = 0x20; c < 0x10000; c++)
        {
            if (c == '/' || (c >= 0xD800 && c <= 0xDFFF))
                continue;
            put_utf8(c, path.inner);
            int expected = short_name_upper(c) == short_name_upper(letter);
            if (guard_same_place(&rule, &path, NULL) != expected && wrong++ < 8)
                printf("FAIL code page 869's 0x%02X (U+%04X) against U+%04X: %s\n", b, letter, c,
                       expected ? "not matched" : "matched");
        }
    }
    check("each letter of code page 869 matched as FatFs matches it", wrong == 0);

    // In a path: the stick's own capitals and the launcher's, a letter at a time, the rest and the place's suffix as they are.
    struct guard_path launcher = stick_bytes("\xce\x95\xce\x9b/OPL.ELF");
    path = stick_bytes("\xce\xb5\xce\xbb/opl.elf");
    check("small epsilon lambda/opl.elf is the launcher's capitals", guard_same_place(&launcher, &path, NULL));
    path = stick_bytes("\xce\x95\xce\xbb/OPL.ELF");
    check("capital epsilon, small lambda is the launcher's capitals", guard_same_place(&launcher, &path, NULL));
    path = stick_bytes("\xce\xb5\xce\xbc/OPL.ELF");
    check("small epsilon mu isn't", !guard_same_place(&launcher, &path, NULL));
    path = stick_bytes("\xce\xb5\xce\xbb/OPL.EL");
    check("OPL.EL isn't OPL.ELF", !guard_same_place(&launcher, &path, NULL));
    path = stick_bytes("\xce\xb5\xce\xbb/OPL");
    check("small epsilon lambda/OPL with .ELF after it", guard_same_place(&launcher, &path, ".ELF"));
    struct guard_path sigma = stick_bytes("\xce\xa3\xce\xa3");
    path = stick_bytes("\xcf\x83\xcf\x82");
    check("small sigma and final sigma are both capital sigma", guard_same_place(&sigma, &path, NULL));
    struct guard_path iota = stick_bytes("\xce\xaa");
    path = stick_bytes("\xce\x90");
    check("iota with dialytika and tonos isn't capital iota with dialytika", !guard_same_place(&iota, &path, NULL));
    path = stick_bytes("\xcf\x8a");
    check("small iota with dialytika is its capital", guard_same_place(&iota, &path, NULL));

    // The three letters code page 869's short names up-case otherwise, each its own test.
    check("code page 869's 0xC6 is U+0A30", ff_oem2uni(0xC6, 869) == 0x0A30);
    struct guard_path tonos = stick_bytes("\xce\x8a/A.ELF");
    path = stick_bytes("\xce\x90/A.ELF");
    check("small iota with dialytika and tonos is capital iota with tonos", guard_same_place(&tonos, &path, NULL));
    path = stick_bytes("\xce\xaf/A.ELF");
    check("small iota with tonos still is", guard_same_place(&tonos, &path, NULL));
    struct guard_path upsilon = stick_bytes("\xce\x8e/A.ELF");
    path = stick_bytes("\xce\xb0/A.ELF");
    check("small upsilon with dialytika and tonos is capital upsilon with tonos", guard_same_place(&upsilon, &path, NULL));
    path = stick_bytes("\xcf\x8d/A.ELF");
    check("small upsilon with tonos still is", guard_same_place(&upsilon, &path, NULL));
    struct guard_path pi = stick_bytes("\xcf\x80/OPL.ELF");
    path = stick_bytes("\xe0\xa8\xb0/OPL.ELF");
    check("U+0A30, 3 bytes, is small pi, 2", guard_same_place(&pi, &path, NULL));
    path = stick_bytes("\xce\xa0/OPL.ELF");
    check("capital pi is small pi", guard_same_place(&pi, &path, NULL));
    struct guard_path ra = stick_bytes("\xe0\xa8\xb0/OPL.ELF");
    path = stick_bytes("\xcf\x80/OPL.ELF");
    check("small pi is U+0A30", guard_same_place(&ra, &path, NULL));
    path = stick_bytes("\xce\xa0/OPL");
    check("capital pi/OPL with .ELF after it is U+0A30/OPL.ELF", guard_same_place(&ra, &path, ".ELF"));
    path = stick_bytes("\xcf\x80/OPL.EL");
    check("small pi/OPL.EL isn't U+0A30/OPL.ELF", !guard_same_place(&ra, &path, NULL));
    path = stick_bytes("\xcf\x80X/OPL.ELF");
    check("small pi and X isn't U+0A30", !guard_same_place(&ra, &path, NULL));
    // A folder holds a launcher's file by these letters too, whatever their bytes.
    struct guard_setup setup = new_setup();
    setup.confirm[0] = pi;
    setup.confirm_count = 1;
    char reason[GUARD_REASON_MAX];
    path = stick_bytes("\xe0\xa8\xb0");
    check("a folder U+0A30 holds small pi/OPL.ELF", guard_classify(&setup, &path, GUARD_DELETE, reason, sizeof(reason)) ==
                                                        GUARD_CONFIRM);
    setup.confirm[0] = ra;
    path = stick_bytes("\xcf\x80");
    check("a folder small pi holds U+0A30/OPL.ELF", guard_classify(&setup, &path, GUARD_DELETE, reason, sizeof(reason)) ==
                                                         GUARD_CONFIRM);
    path = stick_bytes("\xcf\x80X");
    check("a folder small pi and X doesn't", guard_classify(&setup, &path, GUARD_DELETE, reason, sizeof(reason)) ==
                                                  GUARD_FREE);
}

// --- A partition's own class (PART_LIST, PART_MAKE, PART_REMOVE) ---

#define SYSTEM_LINE "The PS2 starts from these files, and changing them can stop it from starting."
#define OWN_LINE "The PS2's own system keeps its data here."
#define COMMON_LINE "OPL and other programs keep settings in __common, so Loadout keeps it."
#define POPS_LINE "POPStarter keeps PS1 games here, and Loadout leaves them as they are."
#define LINUX_LINE "Another system lives here, and Loadout leaves it alone."
#define OPL_LINE "OPL keeps its apps, artwork, game settings and memory cards in this partition, so Loadout keeps it."
#define PP_LINE "HDD-OSD lists this partition among its games and apps, and Loadout leaves it as it is."
#define DRIVER_LINE "A launcher loads a driver from this partition when the PS2 starts, so Loadout keeps it."
#define SETTINGS_LINE "A launcher reads its settings from this partition, so Loadout keeps it."
#define BAY_LINE "Loadout Bay runs from this partition, so Loadout keeps it."
#define JAIL_LINE                                                                                                      \
    "This hard disk is shared with a PC's partitions, as PSBBN sets it up, so Loadout doesn't make or remove partitions on it."
#define GAME_LINE "Games are removed on Installed Games."
#define UNREAD_LINE "Loadout couldn't read which partitions the PS2 needs, so it removes none."
#define BAY_UNKNOWN_LINE "Loadout Bay can't tell which partition it was started from, so Loadout removes none."
#define BAY_UNSURE_LINE                                                                                                \
    "Loadout Bay can't tell where it was started from, and a launcher starts a program from this partition, so Loadout keeps it."
#define NAMELESS_LINE "This partition has no name, so Loadout leaves it as it is."
#define NAME_LINE "The PS2 mixes this partition's name up with another one, so Loadout leaves it as it is."

static void expect_partition(const struct guard_setup *setup, const char *name, enum guard_part kind,
                             enum guard_class expected, const char *line)
{
    char reason[GUARD_REASON_MAX] = "left over";
    enum guard_class got = guard_classify_partition(setup, name, kind, reason, sizeof(reason));
    if (got != expected || strcmp(reason, line) != 0)
    {
        printf("FAIL partition \"%s\" (%d): %d \"%s\", expected %d \"%s\"\n", name, kind, got, reason, expected, line);
        failures++;
    }
}

static void expect_kept(const struct guard_setup *setup, const char *name, const char *line)
{
    expect_partition(setup, name, GUARD_PART_FILES, GUARD_NEVER, line);
    expect_partition(setup, name, GUARD_PART_OTHER, GUARD_NEVER, line);
}

static void expect_removable(const struct guard_setup *setup, const char *name)
{
    expect_partition(setup, name, GUARD_PART_FILES, GUARD_CONFIRM, ASKS_LINE);
    expect_partition(setup, name, GUARD_PART_OTHER, GUARD_CONFIRM, ASKS_LINE);
}

static void test_partition_class(void)
{
    // The design's table, each name in its own case and another.
    struct guard_setup setup = new_setup();
    static const char *const table[][2] = {
        {"__mbr", "The PS2 can start from the disk's boot sector, and nothing may change it."},
        {"__system", SYSTEM_LINE}, {"__SYSTEM", SYSTEM_LINE}, {"__sysconf", SYSTEM_LINE}, {"__SysConf", SYSTEM_LINE},
        {"__net", OWN_LINE}, {"__NET", OWN_LINE}, {"__contents", OWN_LINE}, {"__Contents", OWN_LINE},
        {"__anything", OWN_LINE}, {"__", OWN_LINE}, {"__common2", OWN_LINE},
        {"__common", COMMON_LINE}, {"__COMMON", COMMON_LINE},
        {"__.POPS", POPS_LINE}, {"__.POPS3", POPS_LINE}, {"__.pops", POPS_LINE},
        {"__linux.1", LINUX_LINE}, {"__LINUX.8", LINUX_LINE},
        {"+OPL", OPL_LINE}, {"+opl", OPL_LINE},
        {"PP.FHDB.APPS", PP_LINE}, {"pp.fhdb.apps", PP_LINE}, {"PP.", PP_LINE},
    };
    for (size_t i = 0; i < sizeof(table) / sizeof(table[0]); i++)
        expect_kept(&setup, table[i][0], table[i][1]);

    // Every other one goes after a yes: names that only look like those above too.
    static const char *const others[] = {"+OPL2", "+OP", "+MEDIA", "_common", "_", "PP", "PPX", "APPS", "+Pok\xC3\xA9",
                                         "LOADOUT.SPEEDTEST", "+OPL ", "x__system", "+A/b"};
    for (size_t i = 0; i < sizeof(others) / sizeof(others[0]); i++)
        expect_removable(&setup, others[i]);

    // OPL's partition whatever its name is.
    strcpy(setup.opl_partition, "Games of mine");
    expect_kept(&setup, "Games of mine", OPL_LINE);
    expect_kept(&setup, "GAMES OF MINE", OPL_LINE);
    expect_removable(&setup, "+OPL");

    // A game goes on Installed Games, whatever its name.
    setup = new_setup();
    expect_partition(&setup, "PP.SLUS-20062.HDL.GTA", GUARD_PART_GAME, GUARD_NEVER, GAME_LINE);
    expect_partition(&setup, "GTA", GUARD_PART_GAME, GUARD_NEVER, GAME_LINE);

    // A name the disk's driver would read as another partition's, or that isn't one.
    static const char *const odd[] = {" +OPL2", "  +OPL2", "+OPL2,x", ",", "+123456789012345678901234567890XY"};
    for (size_t i = 0; i < sizeof(odd) / sizeof(odd[0]); i++)
        expect_kept(&setup, odd[i], NAME_LINE);
    expect_kept(&setup, "", NAMELESS_LINE);
    expect_partition(&setup, NULL, GUARD_PART_FILES, GUARD_NEVER, NAMELESS_LINE);
}

static void test_partition_holds(void)
{
    // A file a launcher starts doesn't keep its partition: the warning names it.
    struct guard_setup setup = new_setup();
    setup.confirm[0] = must_parse("hdd0:+MEDIA/APPS/wle.elf");
    setup.confirm_count = 1;
    expect_removable(&setup, "+MEDIA");

    // A driver a launcher loads, its settings file, and Loadout Bay's own do; the first of a list and the last.
    setup.never[0] = must_parse("hdd0:+DRIVERS/usbd.irx");
    setup.never[1] = must_parse("mc0:/SYS/x.irx");
    setup.never[2] = must_parse("hdd0:+MORE/x.irx");
    setup.never_count = 3;
    expect_kept(&setup, "+DRIVERS", DRIVER_LINE);
    expect_kept(&setup, "+drivers", DRIVER_LINE);
    expect_kept(&setup, "+MORE", DRIVER_LINE);
    expect_removable(&setup, "+DRIVERS2");
    expect_removable(&setup, "+DRIVER");
    setup.configs[0] = must_parse("mass0:/PS2BBL/CONFIG.INI");
    setup.configs[1] = must_parse("hdd0:+SETTINGS/PS2BBL/CONFIG.INI");
    setup.config_count = 2;
    expect_kept(&setup, "+SETTINGS", SETTINGS_LINE);
    expect_kept(&setup, "+Settings", SETTINGS_LINE);
    setup.bay = must_parse("hdd0:+BAY/loadout-bay.elf");
    setup.bay_known = 1;
    expect_kept(&setup, "+BAY", BAY_LINE);
    expect_kept(&setup, "+Bay", BAY_LINE);
    expect_removable(&setup, "+BAY2");

    // Places on a card and the stick have no partition: one without a name stays what it is, and none is matched.
    setup = new_setup();
    setup.never[0] = must_parse("mc0:/SYS/x.irx");
    setup.never_count = 1;
    setup.bay = must_parse("mass0:/loadout-bay.elf");
    setup.bay_known = 1;
    expect_removable(&setup, "+OPL2");
}

static void test_partition_unread(void)
{
    // What the launchers or OPL use isn't known: none goes, whatever it is.
    static const char *const names[] = {"+OPL2", "+OPL", "__system", "__common", "PP.X", "+MEDIA"};
    for (int cause = 0; cause < 4; cause++)
    {
        struct guard_setup setup = new_setup();
        if (cause == 0)
            setup.config_unparsed = 1;
        else if (cause == 1)
            setup.opl_unknown = 1;
        else if (cause == 2)
            setup.bay_unknown = 1; // Loadout Bay was started from the hard disk, from which partition isn't known
        else
            setup.opl_partition[0] = '\0';
        const char *line = cause == 2 ? BAY_UNKNOWN_LINE : UNREAD_LINE;
        for (size_t i = 0; i < sizeof(names) / sizeof(names[0]); i++)
            expect_kept(&setup, names[i], line);
        expect_partition(&setup, "GTA", GUARD_PART_GAME, GUARD_NEVER, line);
    }

    // An APA-Jail disk: none goes, OPL's neither.
    struct guard_setup setup = new_setup();
    setup.apa_jail = 1;
    for (size_t i = 0; i < sizeof(names) / sizeof(names[0]); i++)
        expect_kept(&setup, names[i], JAIL_LINE);
}

// Loadout Bay can't tell where it was started from (bay_unsure): it may be any file a launcher starts, so their partitions
// stay, and every other one goes as before.
static void test_partition_unsure(void)
{
    struct guard_setup setup = new_setup();
    setup.confirm[0] = must_parse("mc0:/APPS/loadout-bay.elf");
    setup.confirm[1] = must_parse("hdd0:+MEDIA/APPS/wle.elf");
    setup.confirm[2] = must_parse("hdd0:+BAY/loadout-bay.elf");
    setup.confirm_count = 3;
    static const char menu[] = "The PS2's start-up menu starts Loadout Bay from this partition. " ASKS_LINE;
    expect_partition(&setup, "+BAY", GUARD_PART_FILES, GUARD_CONFIRM, menu);
    expect_partition(&setup, "+BAY", GUARD_PART_OTHER, GUARD_CONFIRM, menu);
    setup.bay_unsure = 1;
    expect_kept(&setup, "+BAY", BAY_UNSURE_LINE);
    expect_kept(&setup, "+bay", BAY_UNSURE_LINE);
    expect_kept(&setup, "+MEDIA", BAY_UNSURE_LINE);
    expect_removable(&setup, "+BAY2");
    expect_removable(&setup, "+OPL2");
    // The lines that say more come first.
    setup.never[0] = must_parse("hdd0:+MEDIA/x.irx");
    setup.never_count = 1;
    expect_kept(&setup, "+MEDIA", DRIVER_LINE);
    expect_kept(&setup, "+OPL", OPL_LINE);
}

static void test_partition_name(void)
{
    static const char *const good[] = {"+FILES", "+", "A", "a.b", "_x", "_", ".x", "+Files_2-b.c", "PP", "PPX.", "P.P", "LOADOUT.SPEEDTEST2", "LOADOUT.SPEED",
                                       "ABCDEFGHIJKLMNOPQRSTUVWXYZ012345", "abcdefghijklmnopqrstuvwxyz6789+-"};
    static const char *const bad[] = {"", "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456", "__x", "__", "PP.", "PP.X", "pp.x", "Pp.x", "pP.x",
                                      "+A.", ".", "..", " +A", "  +A", "+A ", "+A B", "+A,x", ",", "+A/b", "+A:b", "+A%20",
                                      "+Pok\xC3\xA9", "LOADOUT.SPEEDTEST", "loadout.speedtest", "Loadout.SpeedTest", "+A\n", "+A(1)", "+A|b", "+A*", "+A?"};
    for (size_t i = 0; i < sizeof(good) / sizeof(good[0]); i++)
    {
        int expected = strcmp(good[i], "PPX.") != 0; // it ends in a dot
        if (guard_partition_name(good[i]) != expected)
        {
            printf("FAIL a new partition's name \"%s\"\n", good[i]);
            failures++;
        }
    }
    for (size_t i = 0; i < sizeof(bad) / sizeof(bad[0]); i++)
        if (guard_partition_name(bad[i]))
        {
            printf("FAIL a new partition's name \"%s\" is taken\n", bad[i]);
            failures++;
        }
    check("a new partition without a name", !guard_partition_name(NULL));
}

int main(void)
{
    test_fatfs_case();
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
    test_partitions();
    test_opl_partition_file();
    test_opl_record();
    test_two_bays();
    test_apa_jail();
    test_bay_file();
    test_opl_unknown();
    test_stick_reasons();
    test_leading_space();
    test_no_scope_text();
    test_partition_class();
    test_partition_holds();
    test_partition_unread();
    test_partition_unsure();
    test_partition_name();

    if (failures)
    {
        printf("guard: %d failure(s)\n", failures);
        return 1;
    }
    printf("guard: all passed\n");
    return 0;
}
