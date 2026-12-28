// Tests of launchers.c and guard_from_launcher built for the PC: `make -C ps2 test`.

#include "launchers.h"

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

static int has(const struct guard_path *list, int count, const char *wire)
{
    for (int i = 0; i < count; i++)
    {
        char text[GUARD_PATH_MAX + 64];
        guard_format(&list[i], text, sizeof(text));
        if (strcmp(text, wire) == 0)
            return 1;
    }
    return 0;
}

static int parse_text(enum launcher_kind kind, const char *text, struct guard_setup *setup)
{
    memset(setup, 0, sizeof(*setup));
    return launchers_parse(kind, text, strlen(text), setup, NULL);
}

static char *read_fixture(const char *name, size_t *length)
{
    char path[256];
    snprintf(path, sizeof(path), "tests/fixtures/%s", name);
    FILE *file = fopen(path, "rb");
    if (!file)
    {
        printf("FAIL cannot open %s\n", path);
        failures++;
        *length = 0;
        return NULL;
    }
    char *data = malloc(65536);
    *length = fread(data, 1, 65535, file);
    data[*length] = '\0';
    fclose(file);
    return data;
}

static void expect_from(const char *value, int result, enum guard_device device, const char *partition,
                        const char *inner, int both)
{
    struct guard_path path;
    int both_cards = 7;
    int wild = 7;
    int got = guard_from_launcher(value, &path, &both_cards, &wild);
    if (got != result)
    {
        printf("FAIL from_launcher(%s): returned %d, expected %d\n", value, got, result);
        failures++;
        return;
    }
    if (result != 0)
        return;
    if (path.device != device || strcmp(path.partition, partition) != 0 || strcmp(path.inner, inner) != 0 ||
        both_cards != both || wild != 0)
    {
        printf("FAIL from_launcher(%s): got \"%s\" \"%s\" both %d wild %d\n", value, path.partition, path.inner,
               both_cards, wild);
        failures++;
    }
}

// A path with a '?' a launcher fills in: out keeps it, and *wild is set.
static void expect_wild(const char *value, enum guard_device device, const char *partition, const char *inner)
{
    struct guard_path path;
    int both_cards = 7;
    int wild = 7;
    int got = guard_from_launcher(value, &path, &both_cards, &wild);
    if (got != 0 || path.device != device || strcmp(path.partition, partition) != 0 || strcmp(path.inner, inner) != 0 ||
        wild != 1)
    {
        printf("FAIL from_launcher(%s): returned %d, got \"%s\" \"%s\" wild %d\n", value, got,
               got == 0 ? path.partition : "", got == 0 ? path.inner : "", wild);
        failures++;
    }
}

// The class the guard gives a write to a wire path, with an empty setup.
static enum guard_class write_class(const char *wire)
{
    struct guard_setup setup;
    struct guard_path path;
    char reason[GUARD_REASON_MAX];
    memset(&setup, 0, sizeof(setup));
    if (guard_parse(wire, &path) != 0)
        return GUARD_FREE;
    return guard_classify(&setup, &path, GUARD_WRITE, reason, sizeof(reason));
}

static void test_from_launcher(void)
{
    expect_from("hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF", 0, GUARD_HDD, "+OPL", "APPS/OPL/OPNPS2LD.ELF", 0);
    expect_from("hdd0:+OPL:pfs:APPS/X.ELF", 0, GUARD_HDD, "+OPL", "APPS/X.ELF", 0);
    expect_from("HDD0:+OPL:PFS:/APPS/X.ELF", 0, GUARD_HDD, "+OPL", "APPS/X.ELF", 0);
    expect_from("mc?:/BOOT/BOOT.ELF", 0, GUARD_MC0, "", "BOOT/BOOT.ELF", 1);
    expect_from("mc0:/BOOT/BOOT.ELF", 0, GUARD_MC0, "", "BOOT/BOOT.ELF", 0);
    expect_from("MC1:/BOOT/BOOT.ELF", 0, GUARD_MC1, "", "BOOT/BOOT.ELF", 0);
    expect_from("mass:/APPS/X.ELF", 0, GUARD_MASS, "", "APPS/X.ELF", 0);
    expect_from("mass0:/APPS/X.ELF", 0, GUARD_MASS, "", "APPS/X.ELF", 0);
    expect_from("pfs0:/APPS/X.ELF", -EINVAL, GUARD_HDD, "", "", 0);
    expect_from("rom0:TESTMODE", -ENOENT, GUARD_HDD, "", "", 0);
    expect_from("cdrom", -ENOENT, GUARD_HDD, "", "", 0);
    expect_from("cdrom0:", -ENOENT, GUARD_HDD, "", "", 0);
    expect_from("$CDVD", -ENOENT, GUARD_HDD, "", "", 0);
    expect_from("$cdvd_no_ps2logo", -ENOENT, GUARD_HDD, "", "", 0);
    expect_from("$CREDITS", -ENOENT, GUARD_HDD, "", "", 0);
    expect_from("$HDDCHECKER", -ENOENT, GUARD_HDD, "", "", 0);
    expect_from("$FOO", -EINVAL, GUARD_HDD, "", "", 0);
    expect_from("$", -EINVAL, GUARD_HDD, "", "", 0);
    expect_from("$RUNKELF:mc?:/APPS/X.KELF", 0, GUARD_MC0, "", "APPS/X.KELF", 1);
    expect_from("$runkelf:mass:/APPS/X.KELF", 0, GUARD_MASS, "", "APPS/X.KELF", 0);
    expect_from("$RUNKELF:$RUNKELF:mc0:/X.KELF", -EINVAL, GUARD_HDD, "", "", 0);
    expect_from("$RUNKELF:rom0:X", -ENOENT, GUARD_HDD, "", "", 0);
    expect_from("OSDSYS", -ENOENT, GUARD_HDD, "", "", 0);
    expect_from("POWEROFF", -ENOENT, GUARD_HDD, "", "", 0);
    // OSDMenu's launcher reads hdd0:<partition>/<path> as hdd0:<partition>:pfs:/<path>, and PSBBN Definitive writes
    // its items so; hdd0:<partition>:PATINFO names a partition's own header, no file in it.
    expect_from("hdd0:+OPL/APPS/X.ELF", 0, GUARD_HDD, "+OPL", "APPS/X.ELF", 0);
    expect_from("hdd0:__system/launcher/OPNPS2LD.ELF", 0, GUARD_HDD, "__system", "launcher/OPNPS2LD.ELF", 0);
    expect_from("hdd0:__system:pfs:launcher/OPNPS2LD.ELF", 0, GUARD_HDD, "__system", "launcher/OPNPS2LD.ELF", 0);
    expect_from("hdd0:+OSDMENU:PATINFO", -ENOENT, GUARD_HDD, "", "", 0);
    expect_from("HDD0:__system:patinfo", -ENOENT, GUARD_HDD, "", "", 0);
    expect_from("hdd0:+OSDMENU:PATINFO/x", -EINVAL, GUARD_HDD, "", "", 0);
    expect_from("hdd0:+OPL:pfsx:/X.ELF", -EINVAL, GUARD_HDD, "", "", 0);
    expect_from("hdd0:+OPL", -EINVAL, GUARD_HDD, "", "", 0);
    expect_from("hdd0:/APPS/X.ELF", -EINVAL, GUARD_HDD, "", "", 0);
    expect_from("hdd0:+OPL/../X.ELF", -EINVAL, GUARD_HDD, "", "", 0);
    expect_from("hdd0:+OPL:pfs:/../X.ELF", -EINVAL, GUARD_HDD, "", "", 0);
    expect_from("mc0:BOOT/BOOT.ELF", -EINVAL, GUARD_HDD, "", "", 0);
    // A name a FAT long name may hold is kept as it is, though Loadout Bay never writes one so: FunTuna's own
    // settings name mc?:/BOOT/POWEROFF,ELF. The characters a FAT name can't hold still make the file unparsed.
    expect_from("mc?:/BOOT/POWEROFF,ELF", 0, GUARD_MC0, "", "BOOT/POWEROFF,ELF", 1);
    expect_from("mass:/APPS/PS2BBL[1.2]/A;B=C.ELF", 0, GUARD_MASS, "", "APPS/PS2BBL[1.2]/A;B=C.ELF", 0);
    expect_from("mc0:/BOOT/a*b.ELF", -EINVAL, GUARD_HDD, "", "", 0);
    expect_from("mc0:/BOOT/a:b.ELF", -EINVAL, GUARD_HDD, "", "", 0);
    expect_from("mc0:/BOOT/a\"b.ELF", -EINVAL, GUARD_HDD, "", "", 0);
    expect_from("mc0:/BOOT/a\\b.ELF", -EINVAL, GUARD_HDD, "", "", 0);
    expect_from("mc0:/BOOT/a|b.ELF", -EINVAL, GUARD_HDD, "", "", 0);
    expect_from("mc0:/BOOT/a<b>.ELF", -EINVAL, GUARD_HDD, "", "", 0);
    // A FAT short name's ~<n> stands for a long name on the stick (OPNPS2~1.ELF for "OPNPS2LD 1.2.ELF"), so a name
    // with ~ could be another file than the one it spells.
    expect_from("mass:/APPS/OPNPS2~1.ELF", -EINVAL, GUARD_HDD, "", "", 0);
    expect_from("mc?:/APPS/A~B.ELF", -EINVAL, GUARD_HDD, "", "", 0);
    expect_from("host:/x.elf", -EINVAL, GUARD_HDD, "", "", 0);
    expect_from("", -EINVAL, GUARD_HDD, "", "", 0);
}

// The values the launchers' sources treat as commands, not files: FreeMcBoot 1.8's launcher2.c (OSDSYS, FASTBOOT,
// OSDMENU) and 1.966's default settings (POWEROFF), OSDMenu's handler_osdm.c (cdrom, OSDSYS, POWEROFF) and its
// patcher README ($! starts a separator's name), OSDMenu MBR's handlers.c ($HOSDSYS, $PSBBN, $XOSD, $OSDMENU, cdrom,
// dvd) and PS2BBL's CheckPath ($CDVD, $CDVD_NO_PS2LOGO, $HDDCHECKER, $CREDITS, $OSDSYS).
static void test_commands(void)
{
    struct guard_setup setup;
    const char *commands[] = {"FASTBOOT", "fastboot", "OSDMENU", "dvd", "$HOSDSYS", "$PSBBN", "$XOSD", "$OSDMENU",
                              "$!", "$!-- Games --", "OSDSYS", "POWEROFF", "cdrom", "$OSDSYS", "$CDVD"};
    for (size_t i = 0; i < sizeof(commands) / sizeof(commands[0]); i++)
        expect_from(commands[i], -ENOENT, GUARD_HDD, "", "", 0);
    expect_from("$PSBBN2", -EINVAL, GUARD_HDD, "", "", 0);
    expect_from("$HOSDSYS:mc0:/X.ELF", -EINVAL, GUARD_HDD, "", "", 0);

    check("fmcb commands", parse_text(LAUNCHER_FMCB,
                                      "LK_Auto_E1 = OSDSYS\nLK_Triangle_E1 = FASTBOOT\nLK_Down_E1 = POWEROFF\n"
                                      "LK_Square_E1 = OSDMENU\npath1_OSDSYS_ITEM_5 = FASTBOOT\n"
                                      "path1_OSDSYS_ITEM_99 = OSDSYS\npath1_OSDSYS_ITEM_100 = POWEROFF\n",
                                      &setup) == 0 &&
                               !setup.config_unparsed && setup.confirm_count == 0 && setup.never_count == 0);
    // OSDMenu MBR's example OSDMBR.CNF
    check("osdmbr commands", parse_text(LAUNCHER_FMCB,
                                        "boot_auto = $PSBBN\nboot_auto = $HOSDSYS\nboot_auto_arg1 =\n"
                                        "boot_start = hdd0:__common:pfs:/Apps/APP_NHDDL/nhddl.elf\n"
                                        "boot_circle = mc?:/BOOT/BOOT.elf\nboot_cross = cdrom\n"
                                        "boot_square = rom0:OSDSYS\nboot_select = dvd\nboot_up = $XOSD\n"
                                        "boot_down = $OSDMENU\n",
                                        &setup) == 0 &&
                                 !setup.config_unparsed && setup.confirm_count == 3 &&
                                 has(setup.confirm, setup.confirm_count, "hdd0:__common/Apps/APP_NHDDL/nhddl.elf"));
    check("osdmenu separator", parse_text(LAUNCHER_FMCB, "name_OSDSYS_ITEM_2 = $!-- Games --\n", &setup) == 0 &&
                                   !setup.config_unparsed && setup.confirm_count == 0);
    // A bare word the launchers don't know is tried as a file and skipped (launcher2.c's file_exists, OSDMenu's
    // -ENODEV, PS2BBL's exist()): it names no device, so it adds nothing, as before.
    check("unknown word", parse_text(LAUNCHER_FMCB, "LK_Auto_E1 = SOMETHING\n", &setup) == 0 &&
                              !setup.config_unparsed && setup.confirm_count == 0);
}

// Whether two lists name the same places, in the same order.
static int same_list(const struct guard_path *a, int a_count, const struct guard_path *b, int b_count)
{
    if (a_count != b_count)
        return 0;
    for (int i = 0; i < a_count; i++)
    {
        char a_text[GUARD_PATH_MAX + 64], b_text[GUARD_PATH_MAX + 64];
        guard_format(&a[i], a_text, sizeof(a_text));
        guard_format(&b[i], b_text, sizeof(b_text));
        if (strcmp(a_text, b_text) != 0)
            return 0;
    }
    return 1;
}

// A FreeMcBoot settings file of text is read as one of expected is: the same result, drivers and launch targets.
static void expect_same_lines(const char *name, const char *text, const char *expected)
{
    static struct guard_setup got, wanted;
    int got_result = parse_text(LAUNCHER_FMCB, text, &got);
    int wanted_result = parse_text(LAUNCHER_FMCB, expected, &wanted);
    if (got_result != wanted_result || got.config_unparsed != wanted.config_unparsed ||
        !same_list(got.never, got.never_count, wanted.never, wanted.never_count) ||
        !same_list(got.confirm, got.confirm_count, wanted.confirm, wanted.confirm_count))
    {
        printf("FAIL %s: %d, %d drivers, %d targets; expected %d, %d drivers, %d targets\n", name, got_result,
               got.never_count, got.confirm_count, wanted_result, wanted.never_count, wanted.confirm_count);
        failures++;
    }
}

// OSDSYS's text formatting codes start with BEL (FreeMcBoot's and Free HDBoot's default cursors and menu
// delimiters), and the launchers' CNF reader keeps it in a value. Bytes from 0x80 (an item's name in another
// language, Latin-1 or UTF-8) are fine where they aren't in a path. Other control bytes still make the file unparsed.
static void test_bytes(void)
{
    struct guard_setup setup;
    check("bel in a value", parse_text(LAUNCHER_FMCB,
                                       "OSDSYS_left_cursor = \ao006\nOSDSYS_menu_top_delimiter = \ay-99FreeMcBoot\n"
                                       "LK_Auto_E1 = mass:/A.ELF\n",
                                       &setup) == 0 &&
                                !setup.config_unparsed && setup.confirm_count == 1);
    check("bel in a path", parse_text(LAUNCHER_FMCB, "LK_Auto_E1 = mass:/A\a.ELF\n", &setup) == -EINVAL &&
                               setup.config_unparsed == 1);
    // A BEL before a key, which the launchers' CNF reader skips there: the line is read as the one without it, so the
    // driver it names stays a driver (Never), not a file a launcher starts. In SYS-CONF,
    // a place that is Never anyway, neither line lists it.
    expect_same_lines("bel before a driver's key in SYS-CONF", "\aLOAD_IRX_E1 = mc?:/SYS-CONF/USBD.IRX\n",
                      "LOAD_IRX_E1 = mc?:/SYS-CONF/USBD.IRX\n");
    expect_same_lines("bel before a driver's key", "\aLOAD_IRX_E1 = mc?:/DRIVERS/USBD.IRX\n",
                      "LOAD_IRX_E1 = mc?:/DRIVERS/USBD.IRX\n");
    check("bel before a driver's key: a driver", parse_text(LAUNCHER_FMCB, "\aLOAD_IRX_E1 = mc?:/DRIVERS/USBD.IRX\n",
                                                            &setup) == 0 &&
                                                     has(setup.never, setup.never_count, "mc0:/DRIVERS/USBD.IRX") &&
                                                     has(setup.never, setup.never_count, "mc1:/DRIVERS/USBD.IRX") &&
                                                     setup.confirm_count == 0);
    expect_same_lines("bels and spaces before a key", " \a\t\aLK_Auto_E1 = mass:/A.ELF\n", "LK_Auto_E1 = mass:/A.ELF\n");
    expect_same_lines("bel before a comment", "\a# LOAD_IRX_E1 = mc?:/DRIVERS/USBD.IRX\nLK_Auto_E1 = mass:/A.ELF\n",
                      "LK_Auto_E1 = mass:/A.ELF\n");
    check("other control byte", parse_text(LAUNCHER_FMCB, "OSDSYS_left_cursor = \x01o006\n", &setup) == -EINVAL &&
                                    setup.config_unparsed == 1);
    check("escape byte", parse_text(LAUNCHER_FMCB, "OSDSYS_left_cursor = \x1b[0m\n", &setup) == -EINVAL &&
                             setup.config_unparsed == 1);
    check("delete byte", parse_text(LAUNCHER_FMCB, "name_OSDSYS_ITEM_1 = A\x7f\n", &setup) == -EINVAL &&
                             setup.config_unparsed == 1);

    check("high bytes in names", parse_text(LAUNCHER_FMCB,
                                            "# Men\xc3\xba de arranque\n"
                                            "name_OSDSYS_ITEM_1 = Men\xfa principal\n"
                                            "name_OSDSYS_ITEM_2 = Men\xc3\xba \xe3\x83\xa1\xe3\x83\x8b\xe3\x83\xa5\xe3\x83\xbc\n"
                                            "path1_OSDSYS_ITEM_2 = mass:/A.ELF\n",
                                            &setup) == 0 &&
                                     !setup.config_unparsed && setup.confirm_count == 1);
    check("high byte in a stick path", parse_text(LAUNCHER_FMCB, "path1_OSDSYS_ITEM_1 = mass:/Men\xc3\xba.ELF\n",
                                                  &setup) == -EINVAL &&
                                           setup.config_unparsed == 1);
    check("high byte in a card path", parse_text(LAUNCHER_FMCB, "LK_Auto_E1 = mc?:/APPS/Jeu\xe9.ELF\n", &setup) ==
                                              -EINVAL &&
                                          setup.config_unparsed == 1);
    check("high byte in a partition", parse_text(LAUNCHER_FMCB, "LK_Auto_E1 = hdd0:+J\xe9:pfs:/X.ELF\n", &setup) ==
                                              -EINVAL &&
                                          setup.config_unparsed == 1);
    check("high byte in a driver", parse_text(LAUNCHER_PS2BBL, "LOAD_IRX_E1 = mc?:/DRV/\xc3\xba.IRX\n", &setup) ==
                                           -EINVAL &&
                                       setup.config_unparsed == 1);
}

// A launch target or driver in a place the device rules keep Never whatever else is found isn't listed: nothing
// changes it anyway. A '?' a launcher fills in is fine there (FreeMcBoot's B?DATA-SYSTEM, a card's B?EXEC-SYSTEM),
// and anywhere else it still makes the file unparsed. Places that are Never only for what else is found (a card's
// BOOT with an icon exploit) are still listed, and so is the disk's __common, which is out of reach only for now.
static void test_never_places(void)
{
    struct guard_setup setup;
    const char *unlisted[] = {"mc?:/B?DATA-SYSTEM/HDLOADER.ELF", "mc0:/B?DATA-SYSTEM/ESR.ELF",
                              "MC1:/b?data-system/ESR.ELF",      "mc?:/B?EXEC-SYSTEM/osdmain.elf",
                              "mc?:/B?EXEC-DVDPLAYER/X.ELF",     "mc?:/BIEXEC-SYSTEM/osdmain.elf",
                              "mc?:/SYS-CONF/FMCB_CFG.ELF",      "mc?:/SYS-CONF/?.ELF",
                              "mc?:/OPENTUNA/X.ELF",             "mc0:/BXEXEC-FUNTUNA/X.ELF",
                              "hdd0:__sysconf:pfs:/FMCB/BOOT.ELF", "hdd0:__sysconf:pfs:/FMCB/X?.ELF",
                              "hdd0:__system:pfs:/osd/osdmain.elf", "hdd0:PP.FHDB.APPS:pfs:/OPL/OPNPS2LD.ELF",
                              "hdd0:PP.?:pfs:/X.ELF",            "mass:/RESCUE.ELF",
                              "usb:/PS2BBL/CONFIG.INI",          "$RUNKELF:mc?:/B?DATA-SYSTEM/X.KELF",
                              "hdd0:__sys?onf:pfs:/X.ELF",       "hdd0:__newname:pfs:/X.ELF"};
    const char *unparsed[] = {"mc?:/APPS/B?DATA-SYSTEM/X.ELF", "mc?:/B?DATA-SYSTEMX/X.ELF", "mc?:/BB?DATA-SYSTEM/X.ELF",
                              "mc?:/?EXEC-SYSTEM/X.ELF",       "mc?:/BOOT/X?.ELF",          "mc?:/SYS-CONF/X.EL?",
                              "mc?:/?/X.ELF",                  "mass:/B?DATA-SYSTEM/X.ELF", "mass:/RESCUE.EL?",
                              "hdd0:+OPL:pfs:/X?.ELF",         "hdd0:__comm?n:pfs:/X.ELF",  "hdd0:+MEDIA:pfs:/?.ELF"};
    const char *never_wires[] = {"mc0:/BIDATA-SYSTEM/HDLOADER.ELF", "mc1:/BCDATA-SYSTEM/ESR.ELF",
                                 "mc0:/BAEXEC-SYSTEM/osdmain.elf",  "mc1:/SYS-CONF/FMCB_CFG.ELF",
                                 "hdd0:__sysconf/FMCB/BOOT.ELF",    "hdd0:PP.FHDB.APPS/OPL/OPNPS2LD.ELF",
                                 "mass0:/RESCUE.ELF",               "hdd0:__newname/X.ELF"};
    const char *exploit_card = "LK_Auto_E1 = mc0:/BOOT/BOOT.ELF\nLK_R2_E1 = mc0:/APPS/ULE.ELF\n";

    expect_wild("mc?:/B?DATA-SYSTEM/HDLOADER.ELF", GUARD_MC0, "", "B?DATA-SYSTEM/HDLOADER.ELF");
    expect_wild("$RUNKELF:mc1:/B?EXEC-SYSTEM/X.KELF", GUARD_MC1, "", "B?EXEC-SYSTEM/X.KELF");
    expect_wild("hdd0:PP.?:pfs:/X.ELF", GUARD_HDD, "PP.?", "X.ELF");

    for (size_t i = 0; i < sizeof(unlisted) / sizeof(unlisted[0]); i++)
    {
        char line[300];
        snprintf(line, sizeof(line), "LK_Auto_E1 = %s\n", unlisted[i]);
        if (parse_text(LAUNCHER_FMCB, line, &setup) != 0 || setup.config_unparsed || setup.confirm_count != 0)
        {
            printf("FAIL not listed: %s (unparsed %d, %d listed)\n", unlisted[i], setup.config_unparsed,
                   setup.confirm_count);
            failures++;
        }
    }
    for (size_t i = 0; i < sizeof(unparsed) / sizeof(unparsed[0]); i++)
    {
        char line[300];
        snprintf(line, sizeof(line), "LK_Auto_E1 = %s\n", unparsed[i]);
        if (parse_text(LAUNCHER_FMCB, line, &setup) != -EINVAL || !setup.config_unparsed)
        {
            printf("FAIL unparsed: %s\n", unparsed[i]);
            failures++;
        }
    }
    // what isn't listed is Never anyway
    for (size_t i = 0; i < sizeof(never_wires) / sizeof(never_wires[0]); i++)
        if (write_class(never_wires[i]) != GUARD_NEVER)
        {
            printf("FAIL Never anyway: %s\n", never_wires[i]);
            failures++;
        }

    check("drivers in Never places", parse_text(LAUNCHER_PS2BBL,
                                                "LOAD_IRX_E1 = mc?:/PS2BBL/USBD.IRX\n"
                                                "LOAD_IRX_E2 = mc?:/SYS-CONF/USBHDFSD.IRX\n"
                                                "LOAD_IRX_E3 = hdd0:__sysconf:pfs:/PS2BBL/BDM.IRX\n"
                                                "LOAD_IRX_E4 = mc?:/B?DATA-SYSTEM/X.IRX\n",
                                                &setup) == 0 &&
                                         !setup.config_unparsed && setup.never_count == 0);
    check("a driver elsewhere", parse_text(LAUNCHER_PS2BBL, "LOAD_IRX_E1 = mc?:/DRV/USBD.IRX\n", &setup) == 0 &&
                                    setup.never_count == 2 && has(setup.never, setup.never_count, "mc1:/DRV/USBD.IRX"));
    // A partition with spaces before it is the one the disk's driver reads, without them: PS2BBL loads
    // this driver from +MEDIA, and one in __sysconf is in a Never place.
    check("a driver in a spaced +MEDIA", parse_text(LAUNCHER_PS2BBL, "LOAD_IRX_E1 = hdd0: +MEDIA:pfs:/DRV/y.irx\n", &setup) == 0
                                             && setup.never_count == 1
                                             && has(setup.never, setup.never_count, "hdd0:+MEDIA/DRV/y.irx"));
    check("a driver in a spaced __sysconf",
          parse_text(LAUNCHER_PS2BBL, "LOAD_IRX_E1 = hdd0:  __sysconf:pfs:/PS2BBL/BDM.IRX\n", &setup) == 0
              && !setup.config_unparsed && setup.never_count == 0);
    check("a target in a spaced +MEDIA", parse_text(LAUNCHER_PS2BBL, "LK_AUTO_E1 = hdd0: +MEDIA:pfs:/APPS/run.elf\n", &setup) == 0
                                             && has(setup.confirm, setup.confirm_count, "hdd0:+MEDIA/APPS/run.elf"));
    check("still listed", parse_text(LAUNCHER_FMCB,
                                     "LK_Auto_E1 = mc?:/BOOT/BOOT.ELF\nLK_R1_E1 = hdd0:__common:pfs:/POPS/KHN.ELF\n"
                                     "LK_R2_E1 = mc0:/APPS/ULE.ELF\n",
                                     &setup) == 0 &&
                              setup.confirm_count == 4 &&
                              has(setup.confirm, setup.confirm_count, "hdd0:__common/POPS/KHN.ELF"));
    // the same with an icon exploit and the original OpenTuna already found on the first card
    memset(&setup, 0, sizeof(setup));
    setup.card_icon_exploit[0] = 1;
    setup.card_opentuna[0] = 1;
    check("still listed with an exploit",
          launchers_parse(LAUNCHER_FMCB, exploit_card, strlen(exploit_card), &setup, NULL) == 0 &&
              setup.confirm_count == 2);
}

// OSDMenu's USB paths (its launcher's normalizePath and handleBDM): usb:, usb0:, usb?:, mass?: and any device
// letter but 1 to 9 are the stick, mass0:; usb1: to usb9: and mass1: to mass9: are another device, or the stick
// numbered otherwise, so they stay unparsed.
static void test_usb(void)
{
    struct guard_setup setup;
    const char *stick[] = {"usb:/APPS/X.ELF", "USB0:/APPS/X.ELF", "usb?:/APPS/X.ELF", "mass?:/APPS/X.ELF",
                           "massX:/APPS/X.ELF", "$RUNKELF:usb:/APPS/X.ELF"};
    for (size_t i = 0; i < sizeof(stick) / sizeof(stick[0]); i++)
        expect_from(stick[i], 0, GUARD_MASS, "", "APPS/X.ELF", 0);
    expect_from("usb1:/APPS/X.ELF", -EINVAL, GUARD_HDD, "", "", 0);
    expect_from("mass2:/APPS/X.ELF", -EINVAL, GUARD_HDD, "", "", 0);
    expect_from("usb:APPS/X.ELF", -EINVAL, GUARD_HDD, "", "", 0);
    expect_from("usb", -EINVAL, GUARD_HDD, "", "", 0);

    // OSDMenu's example OSDMENU.CNF
    check("osdmenu usb", parse_text(LAUNCHER_FMCB,
                                    "name_OSDSYS_ITEM_2 = wLaunchELF\n"
                                    "path1_OSDSYS_ITEM_2 = mc?:/BOOT/BOOT.ELF\n"
                                    "path2_OSDSYS_ITEM_2 = mmce?:/apps/wLaunchELF.elf\n"
                                    "path3_OSDSYS_ITEM_2 = usb:/apps/wLaunchELF.elf\n",
                                    &setup) == 0 &&
                             !setup.config_unparsed && setup.confirm_count == 3 &&
                             has(setup.confirm, setup.confirm_count, "mass0:/apps/wLaunchELF.elf"));
    check("osdmenu mass?", parse_text(LAUNCHER_FMCB, "path1_OSDSYS_ITEM_3 = mass?:/APPS/OPL.ELF\n", &setup) == 0 &&
                               has(setup.confirm, setup.confirm_count, "mass0:/APPS/OPL.ELF"));
    check("second usb device", parse_text(LAUNCHER_FMCB, "path1_OSDSYS_ITEM_3 = usb1:/APPS/OPL.ELF\n", &setup) ==
                                       -EINVAL &&
                                   setup.config_unparsed == 1);
    check("names that start like usb or mass", parse_text(LAUNCHER_FMCB,
                                                          "name_OSDSYS_ITEM_1 = USB Games\n"
                                                          "name_OSDSYS_ITEM_2 = Mass Effect\n"
                                                          "name_OSDSYS_ITEM_3 = usbutil\n",
                                                          &setup) == 0 &&
                                                   !setup.config_unparsed && setup.confirm_count == 0);
}

// FreeMcBoot's and Free HDBoot's own default settings parse: BEL codes, B?DATA-SYSTEM paths, FASTBOOT, OSDSYS and
// POWEROFF, and an empty slot. What they start in Never places isn't listed.
static void test_fmcb_defaults(void)
{
    struct guard_setup setup;
    size_t length;
    char *data = read_fixture("FREEHDB-1966.CNF", &length);

    memset(&setup, 0, sizeof(setup));
    check("fhdb 1.966: CRLF and BEL", data && strstr(data, "\r\n") != NULL && strchr(data, '\a') != NULL);
    check("fhdb 1.966: parsed", data && launchers_parse(LAUNCHER_FMCB, data, length, &setup, NULL) == 0 &&
                                    !setup.config_unparsed);
    check("fhdb 1.966: esr", has(setup.confirm, setup.confirm_count, "mass0:/BOOT/ESR.ELF") &&
                                 has(setup.confirm, setup.confirm_count, "mc0:/BOOT/ESR.ELF") &&
                                 has(setup.confirm, setup.confirm_count, "mc1:/BOOT/ESR.ELF"));
    check("fhdb 1.966: opl", has(setup.confirm, setup.confirm_count, "mass0:/UPDT/OPL.ELF") &&
                                 has(setup.confirm, setup.confirm_count, "mc1:/APPS/OPNPS2LD.ELF"));
    check("fhdb 1.966: launchelf", has(setup.confirm, setup.confirm_count, "mc0:/BOOT/BOOT.ELF") &&
                                       has(setup.confirm, setup.confirm_count, "mc0:/BOOT/ULE_ISR_HDD.ELF"));
    check("fhdb 1.966: pops", has(setup.confirm, setup.confirm_count, "hdd0:__common/POPS/BOOT.ELF") &&
                                  has(setup.confirm, setup.confirm_count, "hdd0:__common/POPS/KHN.ELF"));
    check("fhdb 1.966: sms", has(setup.confirm, setup.confirm_count, "mass0:/BOOT/SMS.ELF") &&
                                 has(setup.confirm, setup.confirm_count, "mc1:/BOOT/SMS.ELF"));
    check("fhdb 1.966: added items", has(setup.confirm, setup.confirm_count, "hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF") &&
                                         has(setup.confirm, setup.confirm_count,
                                             "hdd0:+OPL/APPS/HDLGameInstaller/HDLGameInstaller.elf") &&
                                         has(setup.confirm, setup.confirm_count, "mass0:/WLE_ISR.ELF"));
    check("fhdb 1.966: none in Never places",
          !has(setup.confirm, setup.confirm_count, "hdd0:__sysconf/FMCB/ESR.ELF") &&
              !has(setup.confirm, setup.confirm_count, "hdd0:__sysconf/FMCB/FMCB_CFG.ELF") &&
              !has(setup.confirm, setup.confirm_count, "hdd0:PP.FHDB.APPS/OPL/OPNPS2LD.ELF"));
    // esr 3, opl 3, launchelf 3 and 2, pops 2, sms 3, and the three added items
    check("fhdb 1.966: count", setup.confirm_count == 19);
    check("fhdb 1.966: no drivers", setup.never_count == 0);
    free(data);

    data = read_fixture("FREEMCB-1966.CNF", &length);
    memset(&setup, 0, sizeof(setup));
    check("fmcb 1.966: parsed", data && launchers_parse(LAUNCHER_FMCB, data, length, &setup, NULL) == 0 &&
                                    !setup.config_unparsed);
    check("fmcb 1.966: launchelf", has(setup.confirm, setup.confirm_count, "mass0:/BOOT/BOOT.ELF") &&
                                       has(setup.confirm, setup.confirm_count, "mc1:/BOOT/BOOT.ELF"));
    check("fmcb 1.966: opl", has(setup.confirm, setup.confirm_count, "mass0:/UPDT/OPL.ELF") &&
                                 has(setup.confirm, setup.confirm_count, "mc1:/OPL/OPNPS2LD.ELF"));
    check("fmcb 1.966: none in Never places",
          !has(setup.confirm, setup.confirm_count, "mc0:/SYS-CONF/FMCB_CFG.ELF"));
    // four programs each on the stick and both cards, OPL on the stick and in two folders of both cards
    check("fmcb 1.966: count", setup.confirm_count == 4 * 3 + 5);
    check("fmcb 1.966: no drivers", setup.never_count == 0);
    free(data);
}

// FreeMcBoot on a card, Free HDBoot on the disk and PS2BBL on the stick, each with its own default settings (Free
// HDBoot's with the added items), all fit the guard's lists.
static void test_combination(void)
{
    struct guard_setup setup;
    const char *files[] = {"FREEMCB-1966.CNF", "FREEHDB-1966.CNF", "PS2BBL.INI"};
    const enum launcher_kind kinds[] = {LAUNCHER_FMCB, LAUNCHER_FMCB, LAUNCHER_PS2BBL};
    int all = 1;

    memset(&setup, 0, sizeof(setup));
    for (size_t i = 0; i < sizeof(files) / sizeof(files[0]); i++)
    {
        size_t length;
        char *data = read_fixture(files[i], &length);
        all &= data && launchers_parse(kinds[i], data, length, &setup, NULL) == 0;
        free(data);
    }
    check("combination: each parsed", all && !setup.config_unparsed);
    // FreeMcBoot's 17, Free HDBoot's 7 more, PS2BBL's 5 more
    check("combination: count", setup.confirm_count == 29 && setup.never_count == 0);
    check("combination: PS2BBL's", has(setup.confirm, setup.confirm_count, "mass0:/APPS/OPNPS2LD.ELF") &&
                                       has(setup.confirm, setup.confirm_count, "mc1:/APPS/ULE.ELF"));
}

// FunTuna's own default settings, FreeMcBoot 1.8's format with FunTuna's file names, parse: a FunTuna card no longer
// makes the whole console unparsed (G1). Its POWEROFF,ELF, with a comma, is listed as it is.
static void test_funtuna(void)
{
    struct guard_setup setup;
    size_t length;
    char *data = read_fixture("FUNTUNA.CNF", &length);

    memset(&setup, 0, sizeof(setup));
    check("funtuna default: parsed", data && launchers_parse(LAUNCHER_FUNTUNA, data, length, &setup, NULL) == 0 &&
                                         !setup.config_unparsed);
    check("funtuna default: stick and cards", has(setup.confirm, setup.confirm_count, "mass0:/FUNTUNA/ESR.ELF") &&
                                                  has(setup.confirm, setup.confirm_count, "mc0:/BOOT/AUTOBOOT.ELF") &&
                                                  has(setup.confirm, setup.confirm_count, "mc1:/APPS/OPNPS2LD.ELF") &&
                                                  has(setup.confirm, setup.confirm_count, "mc1:/BOOT/BOOT.ELF"));
    check("funtuna default: the comma", has(setup.confirm, setup.confirm_count, "mc0:/BOOT/POWEROFF,ELF") &&
                                            has(setup.confirm, setup.confirm_count, "mc1:/BOOT/POWEROFF,ELF"));
    check("funtuna default: none in Never places", !has(setup.confirm, setup.confirm_count, "mc0:/SYS-CONF/FMCB_CFG.ELF"));
    // seven on the stick and thirteen paths on both cards
    check("funtuna default: count", setup.confirm_count == 7 + 2 * 13);
    check("funtuna default: no drivers", setup.never_count == 0);
    free(data);
}

// Parses each fixture into one setup, as setup_take does for the files it finds; 1 when every one parsed.
static int parse_all(const char *const *files, const enum launcher_kind *kinds, size_t count, struct guard_setup *setup)
{
    int all = 1;
    memset(setup, 0, sizeof(*setup));
    for (size_t i = 0; i < count; i++)
    {
        size_t length;
        char *data = read_fixture(files[i], &length);
        all &= data && launchers_parse(kinds[i], data, length, setup, NULL) == 0;
        free(data);
    }
    return all && !setup->config_unparsed;
}

// UMCS's card settings (FreeMcBoot's menu of about 50 items, and PS2BBL's buttons twice) name more than the guard
// listed before (G2); with Free HDBoot's default settings on the disk and PS2BBL's on the stick they still fit.
static void test_big_menus(void)
{
    static struct guard_setup setup;
    const char *umcs[] = {"UMCS-FREEMCB.CNF", "UMCS-PS2BBL.INI", "UMCS-CONFIG.INI"};
    const enum launcher_kind umcs_kinds[] = {LAUNCHER_FMCB, LAUNCHER_PS2BBL, LAUNCHER_PS2BBL};
    const char *all[] = {"UMCS-FREEMCB.CNF", "UMCS-PS2BBL.INI", "UMCS-CONFIG.INI", "FREEHDB-1966.CNF", "PS2BBL.INI",
                         "FUNTUNA.CNF", "PS2BBL-1.2.0.INI"};
    const enum launcher_kind all_kinds[] = {LAUNCHER_FMCB, LAUNCHER_PS2BBL, LAUNCHER_PS2BBL, LAUNCHER_FMCB,
                                            LAUNCHER_PS2BBL, LAUNCHER_FUNTUNA, LAUNCHER_PS2BBL};

    check("umcs: parsed", parse_all(umcs, umcs_kinds, 3, &setup));
    check("umcs: its menu", has(setup.confirm, setup.confirm_count, "mc1:/APP_OPL-120B2049GID/OPL-120B2049GID.ELF") &&
                                has(setup.confirm, setup.confirm_count,
                                    "mass0:/APPS/unofficial LaunchELF DESR/unofficial LaunchELF XFW (2019-11-21).elf") &&
                                has(setup.confirm, setup.confirm_count, "mc0:/FMCBD-1.966/FMCBD-1.966.ELF"));
    // far more than the 64 the guard listed before
    check("umcs: count", setup.confirm_count == 208);
    check("umcs and the rest: parsed", parse_all(all, all_kinds, sizeof(all) / sizeof(all[0]), &setup));
    check("umcs and the rest: count", setup.confirm_count == 241);
    check("room to spare", setup.confirm_count * 2 <= GUARD_LIST_MAX);
}

// PSBBN Definitive's own menus, as its PC installer writes them after a game sync: HOSDMenu's items in
// hdd0:__system/... (no :pfs:), apps on its exFAT partition (ata:, which Loadout Bay never writes) and OSDMenu MBR's
// buttons with PS2 Linux's kernel as an argument (pfs0:, the partition the MBR mounts). All of it is in places that
// are Never anyway, or on no device Loadout Bay writes, so nothing is listed, and the console stays readable.
static void test_psbbn(void)
{
    struct guard_setup setup;
    size_t length;
    char *data = read_fixture("PSBBN-OSDMENU.CNF", &length);

    memset(&setup, 0, sizeof(setup));
    check("psbbn osdmenu: parsed", data && launchers_parse(LAUNCHER_FMCB, data, length, &setup, NULL) == 0 &&
                                       !setup.config_unparsed && setup.confirm_count == 0 && setup.never_count == 0);
    free(data);

    data = read_fixture("PSBBN-OSDMBR.CNF", &length);
    memset(&setup, 0, sizeof(setup));
    check("psbbn osdmbr: parsed", data && launchers_parse(LAUNCHER_FMCB, data, length, &setup, NULL) == 0 &&
                                      !setup.config_unparsed && setup.confirm_count == 0 && setup.never_count == 0);
    free(data);

    // An argument is read as any value is: a loader may start the file it names. OSDMenu MBR's pfs0: is the partition
    // its boot path mounts, which for PSBBN's own start ($PSBBN) is __system: PS2 Linux's kernel there is in a place
    // that is Never anyway, in any order and any case, with or without the argument's number.
    check("a system start's argument", parse_text(LAUNCHER_FMCB,
                                                  "boot_circle_arg2 = pfs0:/p2lboot/ps2-linux-ntsc\n"
                                                  "boot_circle = $PSBBN\nBOOT_CROSS = $psbbn\n"
                                                  "boot_cross_arg = PFS0:/p2lboot/x\n",
                                                  &setup) == 0 &&
                                           !setup.config_unparsed && setup.confirm_count == 0);
    // Elsewhere pfs0: is a partition Loadout Bay can't tell, so the settings are unparsed, as before. That takes in
    // HDD-OSD's start ($HOSDSYS) until OSDMenu MBR's source shows its pfs0: is __system too.
    const char *unparsed[] = {"boot_circle = hdd0:+OPL:pfs:/APPS/L.ELF\nboot_circle_arg1 = pfs0:/APPS/X.ELF\n",
                              "boot_circle_arg1 = pfs0:/APPS/X.ELF\n",
                              "boot_circle = $PSBBN\nboot_circle = mc0:/BOOT/X.ELF\nboot_circle_arg1 = pfs0:/APPS/X.ELF\n",
                              "boot_square = $PSBBN\nboot_circle_arg1 = pfs0:/APPS/X.ELF\n",
                              "boot_cross = $HOSDSYS\nboot_cross_arg1 = pfs0:/osd100/x\n",
                              "BOOT_CROSS = $hosdsys\nboot_cross_arg = PFS0:/osd100/x\n",
                              "boot_cross = $PSBBN\nboot_cross = $HOSDSYS\nboot_cross_arg1 = pfs0:/p2lboot/x\n",
                              "arg_OSDSYS_ITEM_4 = pfs0:/x\n",
                              "ARG_L2_E1 = usb1:/x\n",
                              "boot_circle = pfs0:/x.elf\n"};
    for (size_t i = 0; i < sizeof(unparsed) / sizeof(unparsed[0]); i++)
        if (parse_text(LAUNCHER_FMCB, unparsed[i], &setup) != -EINVAL || !setup.config_unparsed)
        {
            printf("FAIL unparsed argument: %s", unparsed[i]);
            failures++;
        }
    check("argument it can place", parse_text(LAUNCHER_FMCB, "arg_OSDSYS_ITEM_4 = mass:/DKWDRV.ELF\n", &setup) == 0 &&
                                       has(setup.confirm, setup.confirm_count, "mass0:/DKWDRV.ELF"));
    check("an item on a partition", parse_text(LAUNCHER_FMCB, "path1_OSDSYS_ITEM_1 = hdd0:+OPL/APPS/OPL.ELF\n"
                                                              "path2_OSDSYS_ITEM_1 = hdd0:+OSDMENU:PATINFO\n",
                                               &setup) == 0 &&
                                        !setup.config_unparsed && setup.confirm_count == 1 &&
                                        has(setup.confirm, setup.confirm_count, "hdd0:+OPL/APPS/OPL.ELF"));
}

static void test_fmcb(void)
{
    struct guard_setup setup;
    size_t length;
    char *data;
    const char *text = "path1_OSDSYS_ITEM_3 = hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF\n"
                       "path2_OSDSYS_ITEM_1 = mc?:/BOOT/BOOT.ELF\n"
                       "LK_Auto_E1 = mass:/APPS/X.ELF\n"
                       "name_OSDSYS_ITEM_3 = OPL\n"
                       "arg_OSDSYS_ITEM_3 = -x\n";
    check("fmcb result", parse_text(LAUNCHER_FMCB, text, &setup) == 0);
    check("fmcb not unparsed", setup.config_unparsed == 0);
    check("fmcb hdd", has(setup.confirm, setup.confirm_count, "hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF"));
    check("fmcb mc0", has(setup.confirm, setup.confirm_count, "mc0:/BOOT/BOOT.ELF"));
    check("fmcb mc1", has(setup.confirm, setup.confirm_count, "mc1:/BOOT/BOOT.ELF"));
    check("fmcb mass", has(setup.confirm, setup.confirm_count, "mass0:/APPS/X.ELF"));
    check("fmcb count", setup.confirm_count == 4);
    check("fmcb never empty", setup.never_count == 0);

    // the sample file, with CRLF line ends
    data = read_fixture("FREEHDB-sample.CNF", &length);
    memset(&setup, 0, sizeof(setup));
    check("sample has CRLF", data && strstr(data, "\r\n") != NULL);
    check("sample result", data && launchers_parse(LAUNCHER_FMCB, data, length, &setup, NULL) == 0);
    check("sample hdd", has(setup.confirm, setup.confirm_count, "hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF"));
    check("sample mass", has(setup.confirm, setup.confirm_count, "mass0:/APPS/BROWSER.ELF"));
    check("sample count", setup.confirm_count == 4); // hdd (named twice, kept once), mc0, mc1, mass0
    free(data);
}

static void test_ps2bbl(void)
{
    struct guard_setup setup;
    size_t length;
    char *data = read_fixture("PS2BBL.INI", &length);
    memset(&setup, 0, sizeof(setup));
    check("bbl result", data && launchers_parse(LAUNCHER_PS2BBL, data, length, &setup, NULL) == 0);
    check("bbl mass", has(setup.confirm, setup.confirm_count, "mass0:/APPS/OPNPS2LD.ELF"));
    check("bbl mc0", has(setup.confirm, setup.confirm_count, "mc0:/APPS/OPNPS2LD.ELF"));
    check("bbl mc1 opl", has(setup.confirm, setup.confirm_count, "mc1:/OPL/OPNPS2LD.ELF"));
    check("bbl ule", has(setup.confirm, setup.confirm_count, "mc1:/BOOT/ULE.ELF"));
    check("bbl count", setup.confirm_count == 1 + 2 * 5); // mass, plus five mc? paths on both cards
    free(data);

    check("bbl special values", parse_text(LAUNCHER_PS2BBL,
                                           "LK_SELECT_E1 = rom0:TESTMODE\nLK_DOWN_E3 = $OSDSYS\n"
                                           "LK_CROSS_E1 = $CDVD\nLK_START_E1 = OSDSYS\n",
                                           &setup) == 0);
    check("bbl special adds nothing", setup.confirm_count == 0 && setup.never_count == 0);

    check("bbl drivers", parse_text(LAUNCHER_PS2BBL, "LOAD_IRX_E1 = mc?:/DRIVERS/USBD.IRX\n", &setup) == 0);
    check("bbl driver mc0", has(setup.never, setup.never_count, "mc0:/DRIVERS/USBD.IRX"));
    check("bbl driver mc1", has(setup.never, setup.never_count, "mc1:/DRIVERS/USBD.IRX"));
    check("bbl driver not confirm", setup.confirm_count == 0);
    // in PS2BBL's own folder a driver is Never anyway
    check("bbl driver in PS2BBL", parse_text(LAUNCHER_PS2BBL, "LOAD_IRX_E1 = mc?:/PS2BBL/USBD.IRX\n", &setup) == 0 &&
                                      setup.never_count == 0 && !setup.config_unparsed);
}

static void test_robustness(void)
{
    struct guard_setup setup;
    static char big[12000];
    size_t used = 0;
    const char binary[] = {'\x7f', 'E', 'L', 'F', 0, 1, 2, '=', '\xff'};
    const char nul[] = "LK_Auto_E1 = mass:/A.ELF\n\0LK_R1_E1 = mass:/B.ELF\n";

    check("crlf", parse_text(LAUNCHER_FMCB, "LK_Auto_E1 = mass:/A.ELF\r\nLK_R1_E1 = mass:/B.ELF\r\n", &setup) == 0 &&
                      setup.confirm_count == 2 && has(setup.confirm, setup.confirm_count, "mass0:/B.ELF"));
    check("comments", parse_text(LAUNCHER_FMCB,
                                 "# LK_Auto_E1 = mass:/A.ELF\n  ; LK_R1_E1 = mass:/B.ELF\nSKIP = 0\n", &setup) == 0 &&
                          setup.confirm_count == 0);
    check("spacing",
          parse_text(LAUNCHER_FMCB, "  lk_auto_e1=mass:/A.ELF  \nLK_R1_E1\t=\tmass:/B.ELF\n", &setup) == 0 &&
              setup.confirm_count == 2);
    check("empty value", parse_text(LAUNCHER_FMCB, "LK_Auto_E1 =\nLK_R1_E1 = mass:/B.ELF\n", &setup) == 0 &&
                             setup.confirm_count == 1);
    check("key twice",
          parse_text(LAUNCHER_FMCB, "LK_Auto_E1 = mass:/A.ELF\nLK_Auto_E1 = mass:/B.ELF\n", &setup) == 0 &&
              setup.confirm_count == 2);
    check("same path twice",
          parse_text(LAUNCHER_FMCB, "LK_Auto_E1 = mass:/A.ELF\nLK_R1_E1 = MASS0:/a.elf\n", &setup) == 0 &&
              setup.confirm_count == 1);
    check("no trailing newline",
          parse_text(LAUNCHER_FMCB, "LK_Auto_E1 = mass:/A.ELF", &setup) == 0 && setup.confirm_count == 1);

    // 10 KB of settings and comments, then a target
    while (used < 10000)
        used += (size_t)snprintf(big + used, sizeof(big) - used, "# a comment that fills space\nSETTING_%zu = 1\n", used);
    snprintf(big + used, sizeof(big) - used, "LK_Auto_E1 = mass:/A.ELF\n");
    check("10 KB", parse_text(LAUNCHER_FMCB, big, &setup) == 0 && setup.confirm_count == 1 && !setup.config_unparsed);

    check("malformed path", parse_text(LAUNCHER_FMCB, "LK_Auto_E1 = mc0:/a/../b.ELF\n", &setup) == -EINVAL &&
                                setup.config_unparsed == 1);
    check("malformed driver", parse_text(LAUNCHER_PS2BBL, "LOAD_IRX_E1 = nonsense\n", &setup) == -EINVAL &&
                                  setup.config_unparsed == 1);
    check("malformed other key", parse_text(LAUNCHER_FMCB, "name_OSDSYS_ITEM_1 = we/ird:\n", &setup) == 0 &&
                                     setup.config_unparsed == 0);
    check("no equals", parse_text(LAUNCHER_FMCB, "just some text\nand more\n", &setup) == -EINVAL &&
                           setup.config_unparsed == 1);
    check("empty", parse_text(LAUNCHER_FMCB, "", &setup) == -EINVAL && setup.config_unparsed == 1);

    memset(&setup, 0, sizeof(setup));
    check("binary", launchers_parse(LAUNCHER_FMCB, binary, sizeof(binary), &setup, NULL) == -EINVAL &&
                        setup.config_unparsed == 1);
    memset(&setup, 0, sizeof(setup));
    check("embedded NUL", launchers_parse(LAUNCHER_FMCB, nul, sizeof(nul), &setup, NULL) == -EINVAL &&
                              setup.config_unparsed == 1);
    // FunTuna's settings are FreeMcBoot 1.8's, read by the same rules.
    check("funtuna", parse_text(LAUNCHER_FUNTUNA, "LK_Auto_E1 = mass:/A.ELF\n", &setup) == 0 &&
                         setup.config_unparsed == 0 && has(setup.confirm, setup.confirm_count, "mass0:/A.ELF"));
    check("funtuna malformed", parse_text(LAUNCHER_FUNTUNA, "LK_Auto_E1 = mc0:/a/../b.ELF\n", &setup) == -EINVAL &&
                                   setup.config_unparsed == 1);
}

static void test_limits(void)
{
    static struct guard_setup setup;
    static char text[GUARD_LIST_MAX * 96];
    size_t used = 0;

    for (int i = 0; i < GUARD_LIST_MAX; i++)
        used += (size_t)snprintf(text + used, sizeof(text) - used, "LK_Auto_E%d = mass:/APPS/F%d.ELF\n", i, i);
    check("exactly max", parse_text(LAUNCHER_FMCB, text, &setup) == 0 && setup.confirm_count == GUARD_LIST_MAX);
    snprintf(text + used, sizeof(text) - used, "LK_Auto_E99 = mass:/APPS/ONE-TOO-MANY.ELF\n");
    check("over max", parse_text(LAUNCHER_FMCB, text, &setup) == -EINVAL && setup.config_unparsed == 1);

    used = 0;
    for (int i = 0; i < GUARD_DRIVER_MAX / 2; i++)
        used += (size_t)snprintf(text + used, sizeof(text) - used, "LOAD_IRX_E%d = mc?:/D%d.IRX\n", i, i);
    check("drivers at max", parse_text(LAUNCHER_PS2BBL, text, &setup) == 0 && setup.never_count == GUARD_DRIVER_MAX);
    snprintf(text + used, sizeof(text) - used, "LOAD_IRX_E99 = mass:/ONE-TOO-MANY.IRX\n");
    check("drivers over max", parse_text(LAUNCHER_PS2BBL, text, &setup) == -EINVAL && setup.config_unparsed == 1);

    // targets in Never places don't count
    used = 0;
    for (int i = 0; i < GUARD_LIST_MAX; i++)
        used += (size_t)snprintf(text + used, sizeof(text) - used, "LK_Auto_E%d = mc?:/B?DATA-SYSTEM/F%d.ELF\n", i, i);
    for (int i = 0; i < GUARD_LIST_MAX; i++)
        used += (size_t)snprintf(text + used, sizeof(text) - used, "LK_R1_E%d = mass:/APPS/F%d.ELF\n", i, i);
    check("Never places don't count", parse_text(LAUNCHER_FMCB, text, &setup) == 0 &&
                                          setup.confirm_count == GUARD_LIST_MAX);
}

// A buffer of exactly length bytes (no NUL after it), so a read past the end is a bug the tool can see.
static int parse_exact(const char *text, size_t length, struct guard_setup *setup)
{
    char *copy = malloc(length);
    int result;
    memcpy(copy, text, length);
    memset(setup, 0, sizeof(*setup));
    result = launchers_parse(LAUNCHER_FMCB, copy, length, setup, NULL);
    free(copy);
    return result;
}

static void test_lone_cr(void)
{
    struct guard_setup setup;
    check("lone CR", parse_text(LAUNCHER_PS2BBL,
                                "SKIP_PS2LOGO = 0\rLK_AUTO_E1 = mass:/APPS/X.ELF\rLOAD_IRX_E1 = mc0:/DRV/X.IRX\r",
                                &setup) == 0);
    check("lone CR target", has(setup.confirm, setup.confirm_count, "mass0:/APPS/X.ELF"));
    check("lone CR driver", has(setup.never, setup.never_count, "mc0:/DRV/X.IRX"));
}

static void test_overlong(void)
{
    struct guard_setup setup;
    char line[700];
    size_t n;

    memset(line, 'a', sizeof(line));
    memcpy(line, "LK_", 3);
    check("long LK_ line, no equals", parse_exact(line, 600, &setup) == -EINVAL && setup.config_unparsed == 1);

    n = (size_t)snprintf(line, sizeof(line), "LK_AUTO_E1 = mass:/");
    memset(line + n, 'a', 600);
    check("long target value", parse_exact(line, n + 600, &setup) == -EINVAL && setup.config_unparsed == 1);

    n = (size_t)snprintf(line, sizeof(line), "SETTING = ");
    memset(line + n, 'a', 600);
    line[n + 600] = '\n';
    memcpy(line + n + 601, "X = 1", 5);
    check("long other value ignored", parse_exact(line, n + 606, &setup) == 0 && setup.config_unparsed == 0 &&
                                          setup.confirm_count == 0);

    memcpy(line, "LOAD_IRX_E1 = ", 14);
    memset(line + 14, 'a', 600);
    check("long driver value", parse_exact(line, 614, &setup) == -EINVAL && setup.config_unparsed == 1);

    memset(line, 'k', 600);
    memcpy(line + 600, " = mass:/A.ELF", 14);
    check("long key, launch value", parse_exact(line, 614, &setup) == -EINVAL && setup.config_unparsed == 1);
}

static void test_by_value(void)
{
    struct guard_setup setup;
    check("runkelf", parse_text(LAUNCHER_PS2BBL, "LK_AUTO_E1 = $RUNKELF:mc?:/APPS/X.KELF\n", &setup) == 0 &&
                         has(setup.confirm, setup.confirm_count, "mc0:/APPS/X.KELF") &&
                         has(setup.confirm, setup.confirm_count, "mc1:/APPS/X.KELF") && setup.confirm_count == 2);
    check("dkwdrv", parse_text(LAUNCHER_FMCB, "path_DKWDRV_ELF = mc?:/BOOT/DKWDRV.ELF\n", &setup) == 0 &&
                        has(setup.confirm, setup.confirm_count, "mc0:/BOOT/DKWDRV.ELF") &&
                        has(setup.confirm, setup.confirm_count, "mc1:/BOOT/DKWDRV.ELF"));
    check("esr", parse_text(LAUNCHER_FMCB, "ESR_Path_E1 = mass:/ESR.ELF\n", &setup) == 0 &&
                     has(setup.confirm, setup.confirm_count, "mass0:/ESR.ELF"));
    check("unknown $", parse_text(LAUNCHER_PS2BBL, "LK_R2_E1 = $FOO\n", &setup) == -EINVAL &&
                           setup.config_unparsed == 1);
    check("pfs0", parse_text(LAUNCHER_PS2BBL, "LK_R2_E1 = pfs0:/x.elf\n", &setup) == -EINVAL &&
                      setup.config_unparsed == 1);
    check("rom0 and $CDVD", parse_text(LAUNCHER_PS2BBL, "LK_SELECT_E1 = rom0:TESTMODE\nLK_CROSS_E1 = $CDVD\n", &setup) == 0 &&
                                setup.confirm_count == 0 && setup.never_count == 0);
    check("name adds nothing", parse_text(LAUNCHER_FMCB, "name_OSDSYS_ITEM_1 = OPL\nSKIP_PS2LOGO = 0\n", &setup) == 0 &&
                                   setup.confirm_count == 0 && setup.never_count == 0);
}

// Which launch targets a config names: named[i] for setup->confirm[i], also a target an earlier config added,
// for both cards from mc?, and never a driver.
static void test_named(void)
{
    struct guard_setup setup;
    unsigned char named[GUARD_LIST_MAX];
    const char *freehdb = "path1_OSDSYS_ITEM_1 = hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF\n"
                          "path1_OSDSYS_ITEM_2 = mass:/APPS/WLE.ELF\n"
                          "LOAD_IRX_E1 = mc?:/DRV/USBD.IRX\n";
    const char *ps2bbl = "LK_L2_E1 = mc?:/BOOT/BOOT.ELF\n"
                         "LK_R1_E1 = hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF\n";
    const char *region_line = "LK_L1_E3 = mc?:/B?DATA-SYSTEM/X.ELF\nLK_R1_E1 = mc0:/APPS/X.ELF\n";
    memset(&setup, 0, sizeof(setup));
    memset(named, 0, sizeof(named));
    check("named: first", launchers_parse(LAUNCHER_FMCB, freehdb, strlen(freehdb), &setup, named) == 0);
    check("named: first's targets", setup.confirm_count == 2 && named[0] == 1 && named[1] == 1);
    check("named: a driver is not", setup.never_count == 2 && named[2] == 0 && named[3] == 0);

    memset(named, 0, sizeof(named));
    check("named: second", launchers_parse(LAUNCHER_PS2BBL, ps2bbl, strlen(ps2bbl), &setup, named) == 0);
    check("named: the guard's list", setup.confirm_count == 4 && has(setup.confirm, 4, "mc0:/BOOT/BOOT.ELF") &&
                                         has(setup.confirm, 4, "mc1:/BOOT/BOOT.ELF"));
    check("named: OPL, which the first added", named[0] == 1);
    check("named: not the first's other target", named[1] == 0);
    check("named: both cards", named[2] == 1 && named[3] == 1);

    // a line in a Never place names nothing
    memset(&setup, 0, sizeof(setup));
    memset(named, 0, sizeof(named));
    check("named: a Never place", launchers_parse(LAUNCHER_FMCB, region_line, strlen(region_line), &setup, named) == 0 &&
                                      setup.confirm_count == 1 && named[0] == 1 && named[1] == 0);
}

static void test_menu_names(void)
{
    struct guard_setup setup;
    const char *names[] = {"USB: OPL", "USB1: Games", "MassX: Games", "mass: x", "mc0: Saves", "$5 Game"};
    for (size_t i = 0; i < sizeof(names) / sizeof(names[0]); i++)
    {
        char text[128];
        snprintf(text, sizeof(text), "name_OSDSYS_ITEM_3 = %s\n", names[i]);
        check(names[i], parse_text(LAUNCHER_FMCB, text, &setup) == 0 && setup.confirm_count == 0 &&
                            setup.never_count == 0);
    }
    check("name key in any case", parse_text(LAUNCHER_FMCB, "NAME_osdsys_item_1 = USB: OPL\n", &setup) == 0 &&
                                      setup.confirm_count == 0);
    check("a path key still judged", parse_text(LAUNCHER_FMCB, "path1_OSDSYS_ITEM_1 = USB: x\n", &setup) == -EINVAL);
}

// GUARD-VALUES.txt, the table of launcher values the .NET suite's LauncherValueTests reads too: guard_from_launcher
// gives each value the answer the table names (file, wild, command, invalid), and a value with a '?' is wild-never
// where guard_never_place holds on each card it names, as add_value reads it, so Loadout's twins of the guard
// (LauncherValue.Reads and NeverPlace) and the guard answer alike.
static void test_shared_values(void)
{
    size_t length;
    char *text = read_fixture("GUARD-VALUES.txt", &length);
    char *line = text;
    int count = 0;
    if (!text)
        return;
    while (line && *line)
    {
        char *end = strchr(line, '\n');
        char *tab;
        if (end)
            *end = '\0';
        tab = strchr(line, '\t');
        if (line[0] != '\0' && line[0] != '#')
        {
            if (!tab)
            {
                printf("FAIL GUARD-VALUES.txt: a line without its answer: %s\n", line);
                failures++;
            }
            else
            {
                struct guard_path path;
                int both_cards = 0;
                int wild = 0;
                int got;
                const char *answer;
                *tab = '\0';
                got = guard_from_launcher(line, &path, &both_cards, &wild);
                answer = got == 0 ? (wild ? "wild" : "file") : got == -ENOENT ? "command" : got == -EINVAL ? "invalid" : "other";
                if (got == 0 && wild)
                {
                    int never = guard_never_place(&path);
                    if (both_cards)
                    {
                        path.device = GUARD_MC1;
                        never = never && guard_never_place(&path);
                    }
                    if (never)
                        answer = "wild-never";
                }
                if (strcmp(answer, tab + 1) != 0)
                {
                    printf("FAIL GUARD-VALUES.txt: %s is %s, the table says %s\n", line, answer, tab + 1);
                    failures++;
                }
                count++;
            }
        }
        line = end ? end + 1 : NULL;
    }
    check("GUARD-VALUES.txt holds its values", count >= 120);
    free(text);
}

// The strictest class of op on the stick path text, given as its bytes, in each form the guard judges it in (guard_forms).
static enum guard_class stick_class(const struct guard_setup *setup, const char *text, enum guard_op op)
{
    struct guard_path forms[GUARD_FORMS];
    char reason[GUARD_REASON_MAX];
    enum guard_class worst = GUARD_FREE;
    int count = guard_forms(text, forms);
    for (int i = 0; i < count; i++)
    {
        enum guard_class class = guard_classify(setup, &forms[i], op, reason, sizeof(reason));
        worst = class > worst ? class : worst;
    }
    return count > 0 ? worst : GUARD_NEVER;
}

// A launcher's settings that other tools wrote for the launchers' own stick driver, which reads names in code page 869
// (ps2sdk's): a stick path in those bytes, which aren't valid UTF-8, is read converted to UTF-8, as Loadout Bay's stick
// driver names that folder, so a Greek-named launch target and driver keep their class.
static void test_code_page_869(void)
{
    struct guard_setup setup;
    const char *item = "mass0:/APPS/\xce\x91\xce\x92/RUN.BIN";
    const char *driver = "mass0:/\xce\x91\xce\x92/USBD.IRX";
    check("code page 869 on the stick: read", parse_text(LAUNCHER_FMCB,
                                                         "path1_OSDSYS_ITEM_1 = mass:/APPS/\xa4\xa5/RUN.BIN\n"
                                                         "LOAD_IRX_E1 = mass:/\xa4\xa5/USBD.IRX\n",
                                                         &setup) == 0 &&
                                                  !setup.config_unparsed);
    check("code page 869: the item in UTF-8", has(setup.confirm, setup.confirm_count, item));
    check("code page 869: the driver in UTF-8", has(setup.never, setup.never_count, driver));
    check("code page 869: the item is Confirm", stick_class(&setup, item, GUARD_DELETE) == GUARD_CONFIRM);
    check("code page 869: the item in other capitals is Confirm",
          stick_class(&setup, "mass0:/apps/\xce\x91\xce\x92/run.bin", GUARD_DELETE) == GUARD_CONFIRM);
    check("code page 869: its folder is Confirm", stick_class(&setup, "mass0:/APPS/\xce\x91\xce\x92", GUARD_DELETE) ==
                                                     GUARD_CONFIRM);
    check("code page 869: the driver is Never", stick_class(&setup, driver, GUARD_DELETE) == GUARD_NEVER);
    check("code page 869: another file there is Free",
          stick_class(&setup, "mass0:/APPS/\xce\x91\xce\x92/README.TXT", GUARD_DELETE) == GUARD_FREE);

    // usb: and $RUNKELF: as OSDMenu and PS2BBL write them; a letter of 3 bytes (FatFs's table gives 0xC4 U+2500).
    check("code page 869: usb:", parse_text(LAUNCHER_FMCB, "path1_OSDSYS_ITEM_1 = usb:/\xa4\xc4/RUN.ELF\n", &setup) == 0 &&
                                     has(setup.confirm, setup.confirm_count, "mass0:/\xce\x91\xe2\x94\x80/RUN.ELF"));
    check("code page 869: $RUNKELF:", parse_text(LAUNCHER_PS2BBL, "LK_Auto_E1 = $RUNKELF:mass:/\xa4/X.KELF\n", &setup) == 0 &&
                                          has(setup.confirm, setup.confirm_count, "mass0:/\xce\x91/X.KELF"));

    // Valid UTF-8, which the launchers' driver would read as other letters, stays unparsed; so do other devices' paths,
    // whose drivers take bytes, and a name too long once converted.
    check("UTF-8 on the stick: unparsed", parse_text(LAUNCHER_FMCB, "path1_OSDSYS_ITEM_1 = mass:/\xce\x91/RUN.ELF\n", &setup) ==
                                              -EINVAL &&
                                          setup.config_unparsed == 1);
    check("code page 869 on a card: unparsed", parse_text(LAUNCHER_FMCB, "LK_Auto_E1 = mc?:/APPS/\xa4.ELF\n", &setup) ==
                                                   -EINVAL &&
                                               setup.config_unparsed == 1);
    check("code page 869 on the disk: unparsed",
          parse_text(LAUNCHER_FMCB, "LK_Auto_E1 = hdd0:+OPL:pfs:/\xa4.ELF\n", &setup) == -EINVAL && setup.config_unparsed == 1);
    char line[200] = "LK_Auto_E1 = mass:/";
    size_t used = strlen(line);
    for (int i = 0; i < 33; i++)
        line[used++] = (char)0xa4; // 33 letters, 66 bytes in UTF-8: past a name's 64
    strcpy(line + used, ".ELF\n");
    check("a name too long once converted: unparsed", parse_text(LAUNCHER_FMCB, line, &setup) == -EINVAL &&
                                                          setup.config_unparsed == 1);
}

// FatFs, the launchers' stick driver as Loadout Bay's, finds a name in any case by its up-case, Greek letters too: a
// launcher's path in code page 869 names the stick's folder in other Greek capitals, so the program it starts stays
// Confirm and the driver it loads Never, as when the settings were unparsed.
static void test_greek_capitals(void)
{
    struct guard_setup setup;
    check("P4: read", parse_text(LAUNCHER_PS2BBL, "LK_Auto_E1 = mass:/\xa8\xb6/OPL.ELF\n", &setup) == 0 &&
                          !setup.config_unparsed);
    check("P4: the stick's small letters are Confirm",
          stick_class(&setup, "mass0:/\xce\xb5\xce\xbb/OPL.ELF", GUARD_DELETE) == GUARD_CONFIRM);
    check("P4: capital and small letters mixed, ASCII small too",
          stick_class(&setup, "mass0:/\xce\x95\xce\xbb/opl.elf", GUARD_DELETE) == GUARD_CONFIRM);
    check("P4: its folder in small letters is Confirm", stick_class(&setup, "mass0:/\xce\xb5\xce\xbb", GUARD_DELETE) ==
                                                         GUARD_CONFIRM);
    check("P4: another folder is Free", stick_class(&setup, "mass0:/\xce\xb5\xce\xbc/OPL.ELF", GUARD_DELETE) == GUARD_FREE);
    check("a driver read", parse_text(LAUNCHER_FMCB, "LOAD_IRX_E1 = mass:/\xa8\xb6/USBD.IRX\n", &setup) == 0);
    check("a driver in small letters is Never",
          stick_class(&setup, "mass0:/\xce\xb5\xce\xbb/usbd.irx", GUARD_DELETE) == GUARD_NEVER);
    // Final sigma: both small sigmas are capital sigma's (code page 869's 0xCF).
    check("sigma read", parse_text(LAUNCHER_PS2BBL, "LK_Auto_E1 = mass:/\xcf/X.ELF\n", &setup) == 0);
    check("final sigma is Confirm", stick_class(&setup, "mass0:/\xcf\x82/X.ELF", GUARD_DELETE) == GUARD_CONFIRM);
    check("small sigma is Confirm", stick_class(&setup, "mass0:/\xcf\x83/X.ELF", GUARD_DELETE) == GUARD_CONFIRM);
}

int main(void)
{
    test_code_page_869();
    test_greek_capitals();
    test_menu_names();
    test_named();
    test_lone_cr();
    test_overlong();
    test_by_value();
    test_from_launcher();
    test_commands();
    test_bytes();
    test_never_places();
    test_usb();
    test_fmcb_defaults();
    test_funtuna();
    test_big_menus();
    test_psbbn();
    test_combination();
    test_fmcb();
    test_ps2bbl();
    test_robustness();
    test_limits();
    test_shared_values();

    if (failures)
    {
        printf("launchers: %d failure(s)\n", failures);
        return 1;
    }
    printf("launchers: all passed\n");
    return 0;
}
