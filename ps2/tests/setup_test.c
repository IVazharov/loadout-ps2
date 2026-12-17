// Tests of setup.c's pure part built for the PC: `make -C ps2 test`.

#include "setup.h"

#include <errno.h>
#include <stdio.h>
#include <string.h>

static int failures;

// Big structs live here, as on the PS2, not on the stack.
static struct guard_setup setup;
static struct setup_found found;
static char info[SETUP_INFO_MAX];
static char text[SETUP_CONFIG_MAX_BYTES + 2];

static void check(const char *name, int condition)
{
    if (!condition)
    {
        printf("FAIL %s\n", name);
        failures++;
    }
}

static void reset(void)
{
    memset(&setup, 0, sizeof(setup));
    memset(&found, 0, sizeof(found));
    found.hdd_boot = -1;
}

static int has(const struct guard_path *list, int count, const char *wire)
{
    for (int i = 0; i < count; i++)
    {
        char path[GUARD_PATH_MAX + 64];
        if (guard_format(&list[i], path, sizeof(path)) == 0 && strcmp(path, wire) == 0)
            return 1;
    }
    return 0;
}

static const struct setup_file *entry(enum guard_device device, const char *partition, const char *folder,
                                      const char *name)
{
    size_t count;
    const struct setup_file *files = setup_files(device, &count);
    for (size_t i = 0; i < count; i++)
        if (strcmp(files[i].partition, partition) == 0 && strcmp(files[i].folder, folder) == 0 &&
            strcmp(files[i].name, name) == 0)
            return &files[i];
    printf("FAIL no entry %s/%s/%s on device %d\n", partition, folder, name, (int)device);
    failures++;
    return NULL;
}

static void expect_entry(enum guard_device device, const char *partition, const char *folder, const char *name,
                         enum setup_role role, const char *kind, enum launcher_kind parser)
{
    const struct setup_file *file = entry(device, partition, folder, name);
    if (!file)
        return;
    if (file->role != role || (kind && (!file->kind || strcmp(file->kind, kind) != 0 || file->parser != parser)))
    {
        printf("FAIL entry %s/%s/%s: role %d kind %s parser %d\n", partition, folder, name, (int)file->role,
               file->kind ? file->kind : "(none)", (int)file->parser);
        failures++;
    }
}

static int count_role(enum guard_device device, enum setup_role role)
{
    size_t count;
    const struct setup_file *files = setup_files(device, &count);
    int n = 0;
    for (size_t i = 0; i < count; i++)
        n += files[i].role == role;
    return n;
}

static int same_group(const struct setup_file *a, const struct setup_file *b)
{
    return strcmp(a->partition, b->partition) == 0 && strcmp(a->folder, b->folder) == 0;
}

static void test_tables(void)
{
    static const enum guard_device devices[] = {GUARD_HDD, GUARD_MC0, GUARD_MC1, GUARD_MASS};
    size_t count0, count1;
    int configs = 0, markers = 0;

    check("cards share a list", setup_files(GUARD_MC0, &count0) == setup_files(GUARD_MC1, &count1) && count0 == count1);

    for (size_t d = 0; d < sizeof(devices) / sizeof(devices[0]); d++)
    {
        size_t count;
        const struct setup_file *files = setup_files(devices[d], &count);
        check("a list for each device", files != NULL && count > 0);
        for (size_t i = 0; i < count; i++)
        {
            // A folder's entries come together, so setup_detect lists it once.
            for (size_t j = i + 1; j < count; j++)
                if (!same_group(&files[i], &files[j]))
                    for (size_t k = j + 1; k < count; k++)
                        if (same_group(&files[i], &files[k]))
                        {
                            printf("FAIL %s/%s is split in device %d's list\n", files[i].partition, files[i].folder,
                                   (int)devices[d]);
                            failures++;
                        }
            check("partition only on the hard disk", (devices[d] == GUARD_HDD) == (files[i].partition[0] != '\0'));
            check("a config has a kind", (files[i].role == SETUP_CONFIG) == (files[i].kind != NULL));

            // Each name makes a path the guard reads back.
            reset();
            if (setup_take(&files[i], devices[d], files[i].name, NULL, -5, &setup, &found) != 0)
            {
                printf("FAIL %s/%s/%s makes no path\n", files[i].partition, files[i].folder, files[i].name);
                failures++;
            }
            configs += files[i].role == SETUP_CONFIG;
            markers += files[i].role != SETUP_CONFIG;
        }
    }
    check("every config found fits in setup_found", configs <= SETUP_FOUND_MAX);
    check("every marker found fits in setup_found", markers <= SETUP_FOUND_MAX);

    expect_entry(GUARD_HDD, "__sysconf", "FMCB", "FREEHDB.CNF", SETUP_CONFIG, "fmcb", LAUNCHER_FMCB);
    expect_entry(GUARD_HDD, "__sysconf", "PS2BBL", "CONFIG.INI", SETUP_CONFIG, "ps2bbl", LAUNCHER_PS2BBL);
    expect_entry(GUARD_HDD, "__sysconf", "osdmenu", "OSDMENU.CNF", SETUP_CONFIG, "fmcb", LAUNCHER_FMCB);
    expect_entry(GUARD_HDD, "__sysconf", "osdmenu", "OSDMBR.CNF", SETUP_CONFIG, "osdmbr", LAUNCHER_FMCB);
    check("4 configs on the hard disk", count_role(GUARD_HDD, SETUP_CONFIG) == 4);
    expect_entry(GUARD_HDD, "__system", "osd", "osdmain.elf", SETUP_MARKER, NULL, LAUNCHER_FMCB);
    expect_entry(GUARD_HDD, "__system", "osd100", "hosdsys.elf", SETUP_MARKER, NULL, LAUNCHER_FMCB);
    expect_entry(GUARD_HDD, "__system", "osdmenu", "hosdmenu.elf", SETUP_MARKER, NULL, LAUNCHER_FMCB);
    expect_entry(GUARD_HDD, "__system", "p2lboot", "osdboot.elf", SETUP_MARKER, NULL, LAUNCHER_FMCB);

    expect_entry(GUARD_MC0, "", "SYS-CONF", "FREEMCB.CNF", SETUP_CONFIG, "fmcb", LAUNCHER_FMCB);
    expect_entry(GUARD_MC0, "", "SYS-CONF", "PS2BBL.INI", SETUP_CONFIG, "ps2bbl", LAUNCHER_PS2BBL);
    expect_entry(GUARD_MC0, "", "BOOT", "CONFIG.INI", SETUP_CONFIG, "ps2bbl", LAUNCHER_PS2BBL);
    expect_entry(GUARD_MC0, "", "SYS-CONF", "OSDMENU.CNF", SETUP_CONFIG, "fmcb", LAUNCHER_FMCB);
    expect_entry(GUARD_MC0, "", "BOOT", "FUNTUNA.CNF", SETUP_CONFIG, "funtuna", LAUNCHER_FUNTUNA);
    // Free HDBoot's card settings (G7) and PS2BBL 1.2.0's (G8)
    expect_entry(GUARD_MC0, "", "SYS-CONF", "FREEHDB.CNF", SETUP_CONFIG, "fmcb", LAUNCHER_FMCB);
    expect_entry(GUARD_MC0, "", "PS2BBL", "CONFIG.INI", SETUP_CONFIG, "ps2bbl", LAUNCHER_PS2BBL);
    check("7 configs on a card", count_role(GUARD_MC0, SETUP_CONFIG) == 7);
    expect_entry(GUARD_MC0, "", "SYS-CONF", "FMCBUINST.dat", SETUP_MULTI_INSTALL, NULL, LAUNCHER_FMCB);
    expect_entry(GUARD_MC0, "", "SYS-CONF", "uninstall.dat", SETUP_MULTI_INSTALL, NULL, LAUNCHER_FMCB);
    expect_entry(GUARD_MC0, "", "", "OPENTUNA", SETUP_OPENTUNA, NULL, LAUNCHER_FMCB);
    expect_entry(GUARD_MC0, "", "BIEXEC-SYSTEM", "OSBROWS", SETUP_ICON_EXPLOIT, NULL, LAUNCHER_FMCB);
    expect_entry(GUARD_MC0, "", "", "FORTUNA", SETUP_ICON_EXPLOIT, NULL, LAUNCHER_FMCB);
    expect_entry(GUARD_MC0, "", "", "BXEXEC-OPENTUNA", SETUP_ICON_EXPLOIT, NULL, LAUNCHER_FMCB);
    expect_entry(GUARD_MC0, "", "", "BXEXEC-FUNTUNA", SETUP_ICON_EXPLOIT, NULL, LAUNCHER_FMCB);
    expect_entry(GUARD_MC0, "", "", "BIEXEC-SYSTEM", SETUP_SYSTEM_UPDATE, NULL, LAUNCHER_FMCB);
    expect_entry(GUARD_MC0, "", "", "BAEXEC-SYSTEM", SETUP_SYSTEM_UPDATE, NULL, LAUNCHER_FMCB);
    expect_entry(GUARD_MC0, "", "", "BEEXEC-SYSTEM", SETUP_SYSTEM_UPDATE, NULL, LAUNCHER_FMCB);
    expect_entry(GUARD_MC0, "", "", "BCEXEC-SYSTEM", SETUP_SYSTEM_UPDATE, NULL, LAUNCHER_FMCB);

    expect_entry(GUARD_MASS, "", "PS2BBL", "CONFIG.INI", SETUP_CONFIG, "ps2bbl", LAUNCHER_PS2BBL);
    expect_entry(GUARD_MASS, "", "", "FREEMCB.CNF", SETUP_CONFIG, "fmcb", LAUNCHER_FMCB);
    expect_entry(GUARD_MASS, "", "", "FUNTUNA.CNF", SETUP_CONFIG, "funtuna", LAUNCHER_FUNTUNA);
    // Free HDBoot reads the stick's settings first (G7).
    expect_entry(GUARD_MASS, "", "", "FREEHDB.CNF", SETUP_CONFIG, "fmcb", LAUNCHER_FMCB);
    check("4 configs on the stick", count_role(GUARD_MASS, SETUP_CONFIG) == 4);
}

static void test_take(void)
{
    const struct setup_file *freehdb = entry(GUARD_HDD, "__sysconf", "FMCB", "FREEHDB.CNF");
    const struct setup_file *stick = entry(GUARD_MASS, "", "", "FREEMCB.CNF");
    const struct setup_file *funtuna = entry(GUARD_MC0, "", "BOOT", "FUNTUNA.CNF");
    const struct setup_file *multi = entry(GUARD_MC1, "", "SYS-CONF", "FMCBUINST.dat");
    const struct setup_file *icon = entry(GUARD_MC0, "", "", "OPENTUNA");
    const struct setup_file *osdmain = entry(GUARD_HDD, "__system", "osd", "osdmain.elf");
    char reason[GUARD_REASON_MAX];
    struct guard_path path;
    if (!freehdb || !stick || !funtuna || !multi || !icon || !osdmain)
        return;

    // Free HDBoot as on the owner's console: OPL in the menu, a driver it loads.
    reset();
    strcpy(setup.opl_partition, "+OPL");
    const char *cnf = "path1_OSDSYS_ITEM_1 = hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF\r\n"
                      "LOAD_IRX_E1 = hdd0:__sysconf:pfs:/FMCB/USBD.IRX\r\n";
    check("config taken", setup_take(freehdb, GUARD_HDD, "FREEHDB.CNF", cnf, (long)strlen(cnf), &setup, &found) == 0);
    check("config listed", setup.config_count == 1 && has(setup.configs, 1, "hdd0:__sysconf/FMCB/FREEHDB.CNF"));
    check("launcher told", found.launcher_count == 1 && strcmp(found.launcher_kinds[0], "fmcb") == 0 &&
                               has(found.launchers, 1, "hdd0:__sysconf/FMCB/FREEHDB.CNF"));
    check("launch target", has(setup.confirm, setup.confirm_count, "hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF"));
    // __sysconf is Never anyway, so its driver isn't listed
    check("driver in __sysconf: not listed", setup.never_count == 0);
    check("parsed", setup.config_unparsed == 0);
    check("not a marker", found.marker_count == 0);
    guard_parse("hdd0:__sysconf/FMCB/FREEHDB.CNF", &path);
    check("the config is Confirm", guard_classify(&setup, &path, GUARD_WRITE, reason, sizeof(reason)) == GUARD_CONFIRM);
    guard_parse("hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF", &path);
    check("its target is Confirm", guard_classify(&setup, &path, GUARD_WRITE, reason, sizeof(reason)) == GUARD_CONFIRM);
    guard_parse("hdd0:__sysconf/FMCB/USBD.IRX", &path);
    check("its driver is Never", guard_classify(&setup, &path, GUARD_WRITE, reason, sizeof(reason)) == GUARD_NEVER);

    // The name the file has on the device, in its own case.
    reset();
    check("stick config", setup_take(stick, GUARD_MASS, "freemcb.cnf", "x = 1\n", 6, &setup, &found) == 0);
    check("stick config in its case", has(setup.configs, setup.config_count, "mass0:/freemcb.cnf"));

    // A config that can't be read, or is too big, is listed and counts as unparsed.
    reset();
    check("read failed", setup_take(freehdb, GUARD_HDD, "FREEHDB.CNF", NULL, -5, &setup, &found) == 0);
    check("read failed: unparsed", setup.config_unparsed == 1 && setup.config_count == 1 && found.launcher_count == 1);

    reset();
    memset(text, '#', SETUP_CONFIG_MAX_BYTES + 1);
    int result = setup_take(freehdb, GUARD_HDD, "FREEHDB.CNF", text, SETUP_CONFIG_MAX_BYTES + 1, &setup, &found);
    check("too big", result == 0);
    check("too big: unparsed", setup.config_unparsed == 1 && setup.config_count == 1);

    // Exactly the limit is read: a target at the top, comments to fill it.
    reset();
    const char *line = "path1_OSDSYS_ITEM_1 = mc?:/BOOT/BOOT.ELF\n";
    memset(text, '#', SETUP_CONFIG_MAX_BYTES);
    memcpy(text, line, strlen(line));
    for (size_t at = 100; at < SETUP_CONFIG_MAX_BYTES; at += 100)
        text[at] = '\n';
    result = setup_take(freehdb, GUARD_HDD, "FREEHDB.CNF", text, SETUP_CONFIG_MAX_BYTES, &setup, &found);
    check("at the limit", result == 0 && setup.config_unparsed == 0);
    check("at the limit: both cards' targets", has(setup.confirm, setup.confirm_count, "mc0:/BOOT/BOOT.ELF") &&
                                                   has(setup.confirm, setup.confirm_count, "mc1:/BOOT/BOOT.ELF"));

    // FunTuna's settings are FreeMcBoot 1.8's.
    reset();
    check("funtuna", setup_take(funtuna, GUARD_MC0, "FUNTUNA.CNF", "LK_Auto_E1 = mc?:/BOOT/AUTOBOOT.ELF\n", 36, &setup,
                                &found) == 0);
    check("funtuna: parsed", setup.config_unparsed == 0 && has(setup.confirm, setup.confirm_count, "mc1:/BOOT/AUTOBOOT.ELF"));
    check("funtuna: listed", has(setup.configs, setup.config_count, "mc0:/BOOT/FUNTUNA.CNF") &&
                                 strcmp(found.launcher_kinds[0], "funtuna") == 0);

    // A multi-install card is read-only; only that card.
    reset();
    check("multi", setup_take(multi, GUARD_MC1, "FMCBUINST.dat", NULL, 0, &setup, &found) == 0);
    check("multi: card 1 only", setup.card_multi_install[1] == 1 && setup.card_multi_install[0] == 0);
    check("multi: a marker, not a config", setup.config_count == 0 && found.marker_count == 1 &&
                                               has(found.markers, 1, "mc1:/SYS-CONF/FMCBUINST.dat"));

    // An icon-exploit card: its BOOT folder starts the PS2. The original OpenTuna's starts APPS/ULE.ELF or
    // APPS/OPNPS2LD.ELF.
    reset();
    check("icon", setup_take(icon, GUARD_MC0, "OPENTUNA", NULL, 0, &setup, &found) == 0);
    check("icon: card 0 only", setup.card_icon_exploit[0] == 1 && setup.card_icon_exploit[1] == 0);
    check("icon: OpenTuna on card 0 only", setup.card_opentuna[0] == 1 && setup.card_opentuna[1] == 0);
    check("icon: marker", has(found.markers, found.marker_count, "mc0:/OPENTUNA"));
    guard_parse("mc0:/BOOT/BOOT.ELF", &path);
    check("icon: BOOT is Never", guard_classify_boot(&setup, &path, reason, sizeof(reason)) == GUARD_NEVER);
    guard_parse("mc0:/APPS/ULE.ELF", &path);
    check("OpenTuna: ULE is Never", guard_classify_boot(&setup, &path, reason, sizeof(reason)) == GUARD_NEVER);

    // Fortuna, FunTuna and ProtoPwn start BOOT/BOOT.ELF, not APPS.
    const struct setup_file *fortuna = entry(GUARD_MC1, "", "", "FORTUNA");
    const struct setup_file *protopwn = entry(GUARD_MC1, "", "BIEXEC-SYSTEM", "OSBROWS");
    if (!fortuna || !protopwn)
        return;
    reset();
    check("fortuna", setup_take(fortuna, GUARD_MC1, "FORTUNA", NULL, 0, &setup, &found) == 0);
    check("fortuna: an icon exploit, not OpenTuna", setup.card_icon_exploit[1] == 1 && setup.card_opentuna[1] == 0);
    reset();
    check("protopwn", setup_take(protopwn, GUARD_MC1, "OSBROWS", NULL, 0, &setup, &found) == 0);
    check("protopwn: card 1's BOOT starts it", setup.card_icon_exploit[1] == 1 && setup.card_icon_exploit[0] == 0);
    check("protopwn: marker", has(found.markers, found.marker_count, "mc1:/BIEXEC-SYSTEM/OSBROWS"));
    guard_parse("mc1:/BOOT/BOOT.ELF", &path);
    check("protopwn: BOOT is Never", guard_classify_boot(&setup, &path, reason, sizeof(reason)) == GUARD_NEVER);

    reset();
    check("hdd marker", setup_take(osdmain, GUARD_HDD, "OSDMAIN.ELF", NULL, 0, &setup, &found) == 0);
    check("hdd marker told", has(found.markers, found.marker_count, "hdd0:__system/osd/OSDMAIN.ELF"));

    // Every config the lists can find is listed: 22 (4 + 7 + 7 + 4) leave the setup parsed.
    reset();
    for (int i = 0; i < 22; i++)
    {
        char name[16];
        snprintf(name, sizeof(name), "C%d.CNF", i);
        setup_take(stick, GUARD_MASS, name, "x = 1\n", 6, &setup, &found);
    }
    check("22 configs listed", setup.config_count == 22 && has(setup.configs, 22, "mass0:/C21.CNF"));
    check("22 configs: parsed", setup.config_unparsed == 0);
    check("all 22 told", found.launcher_count == 22);

    // More configs than the guard lists: the rest can't be changed, and every ELF and IRX needs a yes.
    reset();
    for (int i = 0; i < GUARD_CONFIG_MAX + 1; i++)
    {
        char name[16];
        snprintf(name, sizeof(name), "C%d.CNF", i);
        setup_take(stick, GUARD_MASS, name, "x = 1\n", 6, &setup, &found);
    }
    check("a full list", setup.config_count == GUARD_CONFIG_MAX);
    check("one more makes it unparsed", setup.config_unparsed == 1);

    // A card's launcher under its name with dots or spaces after it (setup_name_is) is found as under the plain name, and
    // listed so, as the guard judges such a name also without them.
    const struct setup_file *fmcb = entry(GUARD_MC1, "", "SYS-CONF", "FREEMCB.CNF");
    const struct setup_file *update = entry(GUARD_MC0, "", "", "BAEXEC-SYSTEM");
    if (!fmcb || !update)
        return;
    const char *menu = "path1_OSDSYS_ITEM_1 = mc1:/APPS/ULE.ELF\n";
    reset();
    check("a card's settings with a dot after their name",
          setup_take(fmcb, GUARD_MC1, "freemcb.cnf. ", menu, (long)strlen(menu), &setup, &found) == 0);
    check("listed under the plain name", setup.config_count == 1 && has(setup.configs, 1, "mc1:/SYS-CONF/freemcb.cnf")
                                             && found.launcher_count == 1 && has(found.launchers, 1, "mc1:/SYS-CONF/freemcb.cnf"));
    check("read as the plain name's", setup.config_unparsed == 0 && has(setup.confirm, setup.confirm_count, "mc1:/APPS/ULE.ELF"));
    struct guard_path forms[GUARD_FORMS];
    check("the file itself is the launcher's settings, in its bare form",
          guard_forms("mc1:/SYS-CONF/freemcb.cnf. ", forms) == 3
              && guard_classify(&setup, &forms[2], GUARD_WRITE, reason, sizeof(reason)) == GUARD_CONFIRM
              && strcmp(reason, "A launcher reads its settings from this file.") == 0);
    guard_parse("mc1:/SYS-CONF/FREEMCB.CNF", &path);
    check("and so is the plain name", guard_classify(&setup, &path, GUARD_WRITE, reason, sizeof(reason)) == GUARD_CONFIRM
                                          && strcmp(reason, "A launcher reads its settings from this file.") == 0);
    reset();
    check("a system-update folder with a dot after its name",
          setup_take(update, GUARD_MC0, "BAEXEC-SYSTEM.", NULL, 0, &setup, &found) == 0 && setup.card_system_update[0] == 1
              && setup.card_system_update[1] == 0 && has(found.markers, found.marker_count, "mc0:/BAEXEC-SYSTEM"));
    reset();
    check("off a card, no such name", setup_take(stick, GUARD_MASS, "FREEMCB.CNF.", "x = 1\n", 6, &setup, &found) == -EINVAL);

    // A name that makes no path changes nothing.
    reset();
    check("bad name", setup_take(stick, GUARD_MASS, "a/b", "x = 1\n", 6, &setup, &found) == -EINVAL);
    check("bad name: nothing", setup.config_count == 0 && found.launcher_count == 0 && setup.config_unparsed == 0);
    check("empty name", setup_take(stick, GUARD_MASS, "", "x = 1\n", 6, &setup, &found) == -EINVAL);
}

// A fixture's text in the shared buffer: its length, or -1.
static long read_fixture(const char *name)
{
    char path[256];
    snprintf(path, sizeof(path), "tests/fixtures/%s", name);
    FILE *file = fopen(path, "rb");
    if (!file)
    {
        printf("FAIL cannot open %s\n", path);
        failures++;
        return -1;
    }
    long length = (long)fread(text, 1, SETUP_CONFIG_MAX_BYTES + 1, file);
    fclose(file);
    return length;
}

// Takes a fixture as the file setup_detect found at folder/name on device.
static int take_fixture(enum guard_device device, const char *partition, const char *folder, const char *name,
                        const char *fixture)
{
    const struct setup_file *file = entry(device, partition, folder, name);
    long length = read_fixture(fixture);
    return file != NULL && length >= 0 && setup_take(file, device, name, text, length, &setup, &found) == 0;
}

// A card's system-update folder makes its BOOT/BOOT.ELF Never: DEV1 modchips and LoadBOOTer start it, though the
// card has no icon exploit (G13). Only that card's, and only that file.
static void test_system_update(void)
{
    const struct setup_file *update = entry(GUARD_MC1, "", "", "BIEXEC-SYSTEM");
    char reason[GUARD_REASON_MAX];
    struct guard_path path;
    if (!update)
        return;

    reset();
    check("system update", setup_take(update, GUARD_MC1, "BIEXEC-SYSTEM", NULL, 0, &setup, &found) == 0);
    check("system update: told", has(found.markers, found.marker_count, "mc1:/BIEXEC-SYSTEM"));
    guard_parse("mc1:/BOOT/BOOT.ELF", &path);
    check("system update: BOOT.ELF", guard_classify(&setup, &path, GUARD_WRITE, reason, sizeof(reason)) == GUARD_NEVER);
    check("system update: BOOT.ELF deleted", guard_classify(&setup, &path, GUARD_DELETE, reason, sizeof(reason)) == GUARD_NEVER);
    check("system update: BOOT.ELF for an update", guard_classify_boot(&setup, &path, reason, sizeof(reason)) == GUARD_NEVER);
    guard_parse("mc1:/boot/boot.elf", &path);
    check("system update: in any case", guard_classify(&setup, &path, GUARD_RENAME_TO, reason, sizeof(reason)) == GUARD_NEVER);
    guard_parse("mc1:/BOOT", &path);
    check("system update: its folder deleted", guard_classify(&setup, &path, GUARD_DELETE, reason, sizeof(reason)) == GUARD_NEVER);
    check("system update: its folder renamed", guard_classify(&setup, &path, GUARD_RENAME_FROM, reason, sizeof(reason)) == GUARD_NEVER);
    guard_parse("mc1:/BOOT/OTHER.ELF", &path);
    check("system update: another file", guard_classify(&setup, &path, GUARD_WRITE, reason, sizeof(reason)) == GUARD_CONFIRM);
    guard_parse("mc0:/BOOT/BOOT.ELF", &path);
    check("system update: the other card", guard_classify(&setup, &path, GUARD_WRITE, reason, sizeof(reason)) == GUARD_CONFIRM);
}

// UMCS's three card settings on both cards, Free HDBoot's on the disk, PS2BBL's on the stick and PS2BBL 1.2.0's
// in its own card folder: all parsed, every pair told (G2, G8).
static void test_big_card(void)
{
    static const enum guard_device cards[] = {GUARD_MC0, GUARD_MC1};
    reset();
    for (size_t c = 0; c < 2; c++)
    {
        check("umcs: freemcb", take_fixture(cards[c], "", "SYS-CONF", "FREEMCB.CNF", "UMCS-FREEMCB.CNF"));
        check("umcs: ps2bbl", take_fixture(cards[c], "", "SYS-CONF", "PS2BBL.INI", "UMCS-PS2BBL.INI"));
        check("umcs: boot", take_fixture(cards[c], "", "BOOT", "CONFIG.INI", "UMCS-CONFIG.INI"));
    }
    check("fhdb on the disk", take_fixture(GUARD_HDD, "__sysconf", "FMCB", "FREEHDB.CNF", "FREEHDB-1966.CNF"));
    check("ps2bbl on the stick", take_fixture(GUARD_MASS, "", "PS2BBL", "CONFIG.INI", "PS2BBL.INI"));
    check("ps2bbl 1.2.0 on a card", take_fixture(GUARD_MC1, "", "PS2BBL", "CONFIG.INI", "PS2BBL-1.2.0.INI"));
    check("big card: parsed", setup.config_unparsed == 0 && setup.config_count == 9);
    check("big card: ps2bbl 1.2.0's config", has(setup.configs, setup.config_count, "mc1:/PS2BBL/CONFIG.INI"));
    int length = setup_format_info(&found, &setup, info, sizeof(info));
    check("big card: fits", length > 0 && length < SETUP_INFO_MAX);
    check("big card: every pair told", strstr(info, "launch_by=mc1:/PS2BBL/CONFIG.INI|mc0:/APPS/ULE.ELF\n") != NULL &&
                                           strstr(info, "launch_by=mc0:/SYS-CONF/FREEMCB.CNF|mc1:/APP_OPL-110/OPL-110.ELF\n") != NULL);
    // 222 targets, in 43,135 bytes with every pair
    check("big card: count", setup.confirm_count == 222 && length == 43135);
}

// Free HDBoot's settings on the stick and on a card are read like the disk's (G7): what they start is guarded.
static void test_more_places(void)
{
    char reason[GUARD_REASON_MAX];
    struct guard_path path;
    reset();
    check("fhdb on the stick", take_fixture(GUARD_MASS, "", "", "FREEHDB.CNF", "FREEHDB-1966.CNF"));
    check("fhdb on a card", take_fixture(GUARD_MC0, "", "SYS-CONF", "FREEHDB.CNF", "FREEHDB-sample.CNF"));
    check("more places: parsed", setup.config_unparsed == 0 && setup.config_count == 2 &&
                                     has(found.launchers, found.launcher_count, "mass0:/FREEHDB.CNF") &&
                                     has(found.launchers, found.launcher_count, "mc0:/SYS-CONF/FREEHDB.CNF"));
    check("more places: kinds", found.launcher_count == 2 && strcmp(found.launcher_kinds[0], "fmcb") == 0 &&
                                    strcmp(found.launcher_kinds[1], "fmcb") == 0);
    guard_parse("mass0:/WLE_ISR.ELF", &path);
    check("the stick's target", guard_classify(&setup, &path, GUARD_WRITE, reason, sizeof(reason)) == GUARD_CONFIRM);
    guard_parse("mass0:/APPS/BROWSER.ELF", &path);
    check("the card's target", guard_classify(&setup, &path, GUARD_WRITE, reason, sizeof(reason)) == GUARD_CONFIRM);
    guard_parse("mass0:/FREEHDB.CNF", &path);
    check("the stick's settings", guard_classify(&setup, &path, GUARD_WRITE, reason, sizeof(reason)) == GUARD_CONFIRM);
    // with none there, the stick's FREEHDB.CNF is never made: Free HDBoot would read it first
    reset();
    check("no stick settings made", guard_classify(&setup, &path, GUARD_WRITE, reason, sizeof(reason)) == GUARD_NEVER);
}

static void test_format(void)
{
    const struct setup_file *freehdb = entry(GUARD_HDD, "__sysconf", "FMCB", "FREEHDB.CNF");
    const struct setup_file *osdmain = entry(GUARD_HDD, "__system", "osd", "osdmain.elf");
    if (!freehdb || !osdmain)
        return;

    reset();
    strcpy(found.romver, "0220EC20060210");
    found.opl_free = 66060288;
    strcpy(setup.opl_partition, "+OPL");
    const char *cnf = "path1_OSDSYS_ITEM_1 = hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF\n";
    setup_take(freehdb, GUARD_HDD, "FREEHDB.CNF", cnf, (long)strlen(cnf), &setup, &found);
    setup_take(osdmain, GUARD_HDD, "osdmain.elf", NULL, 0, &setup, &found);
    setup_take_start("hdd0:+OPL:pfs0:APPS/Loadout-Bay/loadout-bay.elf", &found);
    const char *pair = "launch_by=hdd0:__sysconf/FMCB/FREEHDB.CNF|hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF\n";
    const char *expected = "romver=0220EC20060210\n"
                           "hdd_boot=unknown\n"
                           "opl_partition=+OPL\n"
                           "opl_free=66060288\n"
                           "apa_jail=0\n"
                           "apa_limit=0\n"
                           "apa_past_limit=0\n"
                           "config_unparsed=0\n"
                           "bay=hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf\n"
                           "launcher=fmcb|hdd0:__sysconf/FMCB/FREEHDB.CNF\n"
                           "launch=hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF\n"
                           "launch_by=hdd0:__sysconf/FMCB/FREEHDB.CNF|hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF\n"
                           "marker=hdd0:__system/osd/osdmain.elf\n";
    int length = setup_format_info(&found, &setup, info, sizeof(info));
    check("format length", length == (int)strlen(expected));
    if (strcmp(info, expected) != 0)
    {
        printf("FAIL format:\n%s---\nexpected:\n%s---\n", info, expected);
        failures++;
    }

    // Exactly room for the text and its NUL. With one byte less, the launch_by= lines are all left out, as Loadout
    // then counts every launcher; with less still, the launch= lines too, and Loadout is told the settings weren't
    // read, so it counts every file as one a launcher may start; without room for the rest either, the text is too
    // long.
    const char *target = "launch=hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF\n";
    check("exact room", setup_format_info(&found, &setup, info, strlen(expected) + 1) == (int)strlen(expected));
    length = setup_format_info(&found, &setup, info, strlen(expected));
    check("no room for the pairs", length == (int)(strlen(expected) - strlen(pair)) && strstr(info, "launch_by=") == NULL &&
                                       strstr(info, "\nlaunch=hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF\nmarker=") != NULL &&
                                       strstr(info, "\nconfig_unparsed=0\n") != NULL);
    length = setup_format_info(&found, &setup, info, strlen(expected) - strlen(pair));
    check("no room for the targets", length == (int)(strlen(expected) - strlen(pair) - strlen(target)) &&
                                         strstr(info, "launch") == strstr(info, "launcher=") &&
                                         strstr(info, "\nlaunch=") == NULL && strstr(info, "\nconfig_unparsed=1\n") != NULL &&
                                         strstr(info, "\nmarker=hdd0:__system/osd/osdmain.elf\n") != NULL);
    check("no room", setup_format_info(&found, &setup, info, strlen(expected) - strlen(pair) - strlen(target)) == -ENOSPC);

    // Where new partitions must end, and whether one already ends past it.
    found.apa_limit = 268435456ull;
    found.apa_past_limit = 1;
    setup_format_info(&found, &setup, info, sizeof(info));
    check("apa_limit", strstr(info, "\napa_jail=0\napa_limit=268435456\napa_past_limit=1\nconfig_unparsed=0\n") != NULL);

    reset();
    found.hdd_boot = 1;
    found.opl_free = 18446744073709551615ULL;
    setup.apa_jail = 1;
    setup_format_info(&found, &setup, info, sizeof(info));
    check("hdd_boot=1", strstr(info, "\nhdd_boot=1\n") != NULL);
    check("a big free space", strstr(info, "\nopl_free=18446744073709551615\n") != NULL);
    check("apa_jail=1", strstr(info, "\napa_jail=1\n") != NULL);
    check("config_unparsed=0", strstr(info, "\napa_past_limit=0\nconfig_unparsed=0\n") != NULL);
    setup.config_unparsed = 1;
    setup_format_info(&found, &setup, info, sizeof(info));
    check("config_unparsed=1", strstr(info, "\napa_past_limit=0\nconfig_unparsed=1\n") != NULL);
    check("bay= empty when not known", strstr(info, "\nconfig_unparsed=1\nbay=\n") != NULL);
    check("nothing read: romver empty", strncmp(info, "romver=\n", 8) == 0);
    check("no partition", strstr(info, "\nopl_partition=\n") != NULL);
    found.hdd_boot = 0;
    found.opl_free = 0;
    setup_format_info(&found, &setup, info, sizeof(info));
    check("hdd_boot=0", strstr(info, "\nhdd_boot=0\n") != NULL && strstr(info, "\nopl_free=0\n") != NULL);
}

// Each launch target with each config that names it: one pair per config, also when an earlier config named the
// target, a pair for each card from mc?, and none for a config that names no target. The guard's lists don't change.
static void test_pairs(void)
{
    const struct setup_file *freehdb = entry(GUARD_HDD, "__sysconf", "FMCB", "FREEHDB.CNF");
    const struct setup_file *stick = entry(GUARD_MASS, "", "", "FREEMCB.CNF");
    const struct setup_file *ps2bbl = entry(GUARD_MC0, "", "SYS-CONF", "PS2BBL.INI");
    if (!freehdb || !stick || !ps2bbl)
        return;

    reset();
    const char *cnf = "path1_OSDSYS_ITEM_1 = hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF\n"
                      "path1_OSDSYS_ITEM_2 = mass:/APPS/WLE.ELF\n";
    const char *ini = "LK_L2_E1 = mc?:/BOOT/BOOT.ELF\n"
                      "LK_R1_E1 = hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF\n";
    setup_take(freehdb, GUARD_HDD, "FREEHDB.CNF", cnf, (long)strlen(cnf), &setup, &found);
    setup_take(stick, GUARD_MASS, "FREEMCB.CNF", "SKIP_PS2LOGO = 1\n", 17, &setup, &found);
    setup_take(ps2bbl, GUARD_MC0, "PS2BBL.INI", ini, (long)strlen(ini), &setup, &found);
    check("pairs: the guard's list", setup.confirm_count == 4 && setup.config_unparsed == 0);
    check("pairs: OPL by both", found.launch_by[0] == ((1u << 0) | (1u << 2)));
    check("pairs: WLE by Free HDBoot", found.launch_by[1] == (1u << 0));
    check("pairs: both cards' BOOT.ELF by PS2BBL", found.launch_by[2] == (1u << 2) && found.launch_by[3] == (1u << 2));

    const char *lines = "launch=hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF\n"
                        "launch=mass0:/APPS/WLE.ELF\n"
                        "launch=mc0:/BOOT/BOOT.ELF\n"
                        "launch=mc1:/BOOT/BOOT.ELF\n"
                        "launch_by=hdd0:__sysconf/FMCB/FREEHDB.CNF|hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF\n"
                        "launch_by=hdd0:__sysconf/FMCB/FREEHDB.CNF|mass0:/APPS/WLE.ELF\n"
                        "launch_by=mc0:/SYS-CONF/PS2BBL.INI|hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF\n"
                        "launch_by=mc0:/SYS-CONF/PS2BBL.INI|mc0:/BOOT/BOOT.ELF\n"
                        "launch_by=mc0:/SYS-CONF/PS2BBL.INI|mc1:/BOOT/BOOT.ELF\n";
    int length = setup_format_info(&found, &setup, info, sizeof(info));
    const char *at = strstr(info, lines);
    check("pairs: after the launch= lines, at the end", length > 0 && at != NULL && strcmp(at, lines) == 0);
    if (at == NULL)
        printf("pairs:\n%s---\n", info);
}

static void expect_start(const char *start_path, const char *expected)
{
    reset();
    strcpy(found.bay, "left over");
    setup_take_start(start_path, &found);
    if (strcmp(found.bay, expected) != 0)
    {
        printf("FAIL start %s: \"%s\", expected \"%s\"\n", start_path ? start_path : "(null)", found.bay, expected);
        failures++;
    }
}

// Loadout Bay's start path, its argv[0], in wire form for bay=, or empty.
static void test_start(void)
{
    expect_start("hdd0:+OPL:pfs0:APPS/Loadout-Bay/loadout-bay.elf", "hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf");
    expect_start("hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf", "hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf");
    // wLaunchELF's start from a partition, with the partition and the mount point joined.
    expect_start("hdd0:__commonpfs0:/loadout-bay.elf", "hdd0:__common/loadout-bay.elf");
    expect_start("mass:/APPS/loadout-bay.elf", "mass0:/APPS/loadout-bay.elf");
    expect_start("mass0://loadout-bay.elf", "mass0:/loadout-bay.elf");
    expect_start("mc0:/APPS/loadout-bay.elf", "mc0:/APPS/loadout-bay.elf");
    expect_start("MC1:/BOOT/LOADOUT.ELF", "mc1:/BOOT/LOADOUT.ELF");
    // Nothing that can't be told: another device, no file, a name or partition the wire form can't carry.
    expect_start("cdrom0:\\LOADOUT.ELF;1", "");
    expect_start("host:loadout-bay.elf", "");
    expect_start("mass:/", "");
    expect_start("mass:/APPS/loadout*bay.elf", "");
    expect_start("hdd0:abcdefghijklmnopqrstuvwxyz0123456789pfs0:/x.elf", "");
    expect_start("", "");
    expect_start(NULL, "");
}

// The longest text setup_detect can make fits in SETUP_INFO_MAX: everything in every list found, the
// longest ROMVER and partition, and as many launch targets as the guard keeps, each as long as a path can be, which
// leaves the targets out.
static void test_worst_case(void)
{
    static const enum guard_device devices[] = {GUARD_HDD, GUARD_MC0, GUARD_MC1, GUARD_MASS};
    reset();
    memset(found.romver, '9', SETUP_ROMVER_BYTES);
    found.opl_free = 18446744073709551615ULL;
    memset(setup.opl_partition, 'P', sizeof(setup.opl_partition) - 1);
    for (size_t d = 0; d < sizeof(devices) / sizeof(devices[0]); d++)
    {
        size_t count;
        const struct setup_file *files = setup_files(devices[d], &count);
        for (size_t i = 0; i < count; i++)
            setup_take(&files[i], devices[d], files[i].name, NULL, -5, &setup, &found);
    }
    for (int i = 0; i < GUARD_LIST_MAX; i++)
    {
        setup.confirm[i].device = GUARD_HDD;
        memset(setup.confirm[i].partition, 'P', sizeof(setup.confirm[i].partition) - 1);
        memset(setup.confirm[i].inner, 'a', GUARD_PATH_MAX);
    }
    setup.confirm_count = GUARD_LIST_MAX;
    memset(found.bay, 'b', GUARD_PATH_MAX);
    found.apa_limit = 18446744073709551615ULL;
    memset(found.console_id, 'F', SETUP_CONSOLE_ID_BYTES);
    found.bay_started = 4294967295u;
    int length = setup_format_info(&found, &setup, info, sizeof(info));
    check("the worst case fits", length > 0 && length < SETUP_INFO_MAX);
    check("the worst case: the console's ID and start told",
          strstr(info, "\nconsole_id=FFFFFFFFFFFFFFFF\nbay_started=4294967295\n") != NULL);
    // So many so long don't fit: no target is told, and Loadout is told the settings weren't read.
    check("the worst case: no target told", strstr(info, "\nlaunch=") == NULL && strstr(info, "\nconfig_unparsed=1\n") != NULL &&
                                                strstr(info, "\nmarker=") != NULL);

    // Every launcher naming every target: the pairs can't all fit, so none is told, and the rest still is: 200
    // targets as long as a path can be, 60 KB, more than UMCS's menus take with Free HDBoot's and PS2BBL's.
    setup.confirm_count = 200;
    for (int i = 0; i < GUARD_LIST_MAX; i++)
        found.launch_by[i] = found.launcher_count >= 32 ? 0xffffffffu : (1u << found.launcher_count) - 1;
    length = setup_format_info(&found, &setup, info, sizeof(info));
    check("every pair: fits", length > 0 && length < SETUP_INFO_MAX);
    check("every pair: none told", strstr(info, "launch_by=") == NULL && strstr(info, "\nlaunch=") != NULL &&
                                       strstr(info, "\nmarker=") != NULL);
}

static void expect_id(const char *name, const unsigned char *ilink, int ilink_read, const unsigned char *mac, int mac_read,
                      const char *expected)
{
    char id[SETUP_CONSOLE_ID_BYTES + 1];
    memset(id, 'x', sizeof(id));
    setup_console_id(ilink, ilink_read, mac, mac_read, id);
    if (strcmp(id, expected) != 0)
    {
        printf("FAIL console id %s: \"%.*s\", expected \"%s\"\n", name, (int)sizeof(id), id, expected);
        failures++;
    }
}

static void expect_clock(const char *name, const unsigned char clock[8], unsigned int expected)
{
    unsigned int got = setup_clock_seconds(clock);
    if (got != expected)
    {
        printf("FAIL clock %s: %u, expected %u\n", name, got, expected);
        failures++;
    }
}

// CONSOLE_INFO's console_id= and bay_started=: after the nine keys that come first, each left out when not known.
static void test_console(void)
{
    reset();
    strcpy(found.console_id, "0123456789ABCDEF");
    found.bay_started = 123;
    setup_format_info(&found, &setup, info, sizeof(info));
    const char *fixed = "romver=\nhdd_boot=unknown\nopl_partition=\nopl_free=0\napa_jail=0\napa_limit=0\napa_past_limit=0\n"
                        "config_unparsed=0\nbay=\nconsole_id=0123456789ABCDEF\nbay_started=123\n";
    check("after the nine keys", strcmp(info, fixed) == 0);
    if (strcmp(info, fixed) != 0)
        printf("console:\n%s---\n", info);

    const struct setup_file *freehdb = entry(GUARD_HDD, "__sysconf", "FMCB", "FREEHDB.CNF");
    if (freehdb)
    {
        setup_take(freehdb, GUARD_HDD, "FREEHDB.CNF", "", 0, &setup, &found);
        setup_format_info(&found, &setup, info, sizeof(info));
        check("before the launchers", strstr(info, "\nbay_started=123\nlauncher=fmcb|hdd0:__sysconf/FMCB/FREEHDB.CNF\n") != NULL);
    }

    found.console_id[0] = '\0';
    setup_format_info(&found, &setup, info, sizeof(info));
    check("an empty ID leaves its key out", strstr(info, "console_id=") == NULL && strstr(info, "\nbay=\nbay_started=123\n") != NULL);
    found.bay_started = 0;
    setup_format_info(&found, &setup, info, sizeof(info));
    check("a start not known leaves its key out", strstr(info, "bay_started=") == NULL && strstr(info, "console_id=") == NULL);

    // The ID: the drive controller's i.LINK ID in 16 hex digits, else the network adapter's MAC in 12, else none. An ID
    // of only zeros or only 0xFF bytes identifies nothing.
    static const unsigned char ilink[8] = {0x01, 0x23, 0x45, 0x67, 0x89, 0xAB, 0xCD, 0xEF};
    static const unsigned char zeros[8] = {0};
    static const unsigned char ones[8] = {0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF};
    static const unsigned char mac[6] = {0x00, 0x04, 0x1F, 0x8A, 0xB2, 0x0C};
    expect_id("i.LINK", ilink, 1, mac, 1, "0123456789ABCDEF");
    expect_id("i.LINK without the MAC", ilink, 1, mac, 0, "0123456789ABCDEF");
    expect_id("i.LINK not read", ilink, 0, mac, 1, "00041F8AB20C");
    expect_id("i.LINK of zeros", zeros, 1, mac, 1, "00041F8AB20C");
    expect_id("i.LINK of 0xFF", ones, 1, mac, 1, "00041F8AB20C");
    expect_id("a MAC of zeros", zeros, 0, zeros, 1, "");
    expect_id("neither", ilink, 0, mac, 0, "");

    // The clock's time as sceCdReadClock gives it (stat, second, minute, hour, pad, day, month, year in BCD), in seconds
    // since 2000-01-01 as the clock keeps it: no zone taken off. The old CDVDMAN leaves the month's top bit.
    static const unsigned char today[8] = {0, 0x56, 0x34, 0x12, 0, 0x27, 0x11, 0x26};
    static const unsigned char top_bit[8] = {0, 0x56, 0x34, 0x12, 0, 0x27, 0x91, 0x26};
    static const unsigned char start[8] = {0, 0, 0, 0, 0, 0x01, 0x01, 0x00};
    static const unsigned char stopped[8] = {1, 0x56, 0x34, 0x12, 0, 0x27, 0x11, 0x26};
    static const unsigned char not_bcd[8] = {0, 0x5A, 0x34, 0x12, 0, 0x27, 0x11, 0x26};
    static const unsigned char february_30[8] = {0, 0, 0, 0, 0, 0x30, 0x02, 0x25};
    expect_clock("today", today, 849098096u);
    expect_clock("the month's top bit", top_bit, 849098096u);
    expect_clock("the clock's start", start, 0);
    expect_clock("a stopped clock", stopped, 0);
    expect_clock("not BCD", not_bcd, 0);
    expect_clock("February 30", february_30, 0);
}

// The range of the hard disk's list in one partition.
static void partition_range(const char *partition, const struct setup_file **first, const struct setup_file **last)
{
    size_t count;
    const struct setup_file *files = setup_files(GUARD_HDD, &count);
    *first = *last = NULL;
    for (size_t i = 0; i < count; i++)
        if (strcmp(files[i].partition, partition) == 0)
        {
            if (!*first)
                *first = &files[i];
            *last = &files[i + 1];
        }
}

static void expect_subfolder(enum guard_device device, const struct setup_file *first, const struct setup_file *last,
                             const char *name, const char *expected)
{
    const char *got = setup_subfolder(device, first, last, name);
    if ((got == NULL) != (expected == NULL) || (got && strcmp(got, expected) != 0))
    {
        printf("FAIL subfolder %s: got %s, expected %s\n", name, got ? got : "(none)", expected ? expected : "(none)");
        failures++;
    }
}

// A config that comes short of its size, as fileXio gives a read its driver failed: never its whole text, so the guard
// asks for every ELF and IRX, and the launcher is still told.
static void test_read_length(void)
{
    check("read whole", setup_read_length(213, 213) == 213 && setup_read_length(0, 0) == 0 &&
                            setup_read_length(SETUP_CONFIG_MAX_BYTES, SETUP_CONFIG_MAX_BYTES) == SETUP_CONFIG_MAX_BYTES);
    check("read short", setup_read_length(100, 213) == -EIO && setup_read_length(0, 213) == -EIO &&
                            setup_read_length(212, 213) == -EIO);
    check("read failed", setup_read_length(-ENODEV, 213) == -ENODEV && setup_read_length(213, -EINVAL) == -EINVAL);
    check("too long to read", setup_read_length(SETUP_CONFIG_MAX_BYTES + 1, 900000) == SETUP_CONFIG_MAX_BYTES + 1);

    const char *cnf = "name_OSDSYS_ITEM_1 = OPL\npath1_OSDSYS_ITEM_1 = hdd0:+OPL:pfs:/APPS/OPL.ELF\npath1_OSDSYS_ITEM_2 = ";
    const struct setup_file *freehdb = entry(GUARD_HDD, "__sysconf", "FMCB", "FREEHDB.CNF");
    long whole = (long)strlen(cnf) + 40;
    reset();
    check("config read short taken", setup_take(freehdb, GUARD_HDD, "FREEHDB.CNF", cnf,
                                                setup_read_length((long)strlen(cnf), whole), &setup, &found) == 0);
    check("config read short", setup.config_unparsed == 1 && setup.config_count == 1 && found.launcher_count == 1);
}

static void test_places(void)
{
    // Opened: a folder handle, or a mount's 0.
    check("opened root", setup_place(0, 0) == SETUP_LISTED && setup_place(0, 3) == SETUP_LISTED);
    check("opened folder", setup_place(1, 0) == SETUP_LISTED && setup_place(1, 7) == SETUP_LISTED);
    // No card or stick behind a root, whatever MCMAN or BDM says (-2 is MCMAN's "no format").
    check("no card", setup_place(0, -2) == SETUP_ABSENT && setup_place(0, -ENODEV) == SETUP_ABSENT &&
                         setup_place(0, -EIO) == SETUP_ABSENT);
    // A partition the disk lists, or a folder a listing showed, that doesn't open: never "not there".
    check("expected, -ENOENT", setup_place(1, -ENOENT) == SETUP_UNREADABLE);
    check("expected, -EIO", setup_place(1, -EIO) == SETUP_UNREADABLE);
    check("expected, MCMAN's -2 and -1", setup_place(1, -2) == SETUP_UNREADABLE && setup_place(1, -1) == SETUP_UNREADABLE);

    // A read inside a card whose root opened, while the setup is found: another card there, or none. MCMAN's own codes come
    // through fileXio as they are: -1 another card, -10 to -14 no card (-14 the PlayStation card's probe), -4 nothing there,
    // which says the card is another only as the answer of an open of what the card's listing just showed.
    check("another card", setup_card_moved(-1, 1) && setup_card_moved(-1, 0));
    check("no card", setup_card_moved(-10, 0) && setup_card_moved(-11, 1) && setup_card_moved(-12, 0)
                         && setup_card_moved(-13, 1) && setup_card_moved(-14, 0));
    check("what the card's listing just showed doesn't open", setup_card_moved(-4, 1));
    // A damaged card's errors are the same card: a read's or a folder's listing's nothing there (a folder's chain shorter
    // than its length), a page that can't be read, the repair of a cut write, a bad folder cluster.
    check("a read's nothing there is the same card", !setup_card_moved(-4, 0));
    check("a page that can't be read is the same card", !setup_card_moved(-21, 0) && !setup_card_moved(-21, 1));
    check("a cut write's repair is the same card", !setup_card_moved(-42, 1) && !setup_card_moved(-45, 0)
                                                       && !setup_card_moved(-48, 0) && !setup_card_moved(-48, 1));
    check("a bad folder cluster is the same card", !setup_card_moved(-70, 1) && !setup_card_moved(-71, 0)
                                                       && !setup_card_moved(-71, 1));
    // iomanX's own -ENODEV, no driver for the device: no card's answer either.
    check("no such device is the same card", !setup_card_moved(-19, 0) && !setup_card_moved(-19, 1));
    check("another failure is the same card", !setup_card_moved(-5, 1) && !setup_card_moved(-8, 0) && !setup_card_moved(-7, 1)
                                                  && !setup_card_moved(-2, 1) && !setup_card_moved(-9, 0)
                                                  && !setup_card_moved(-15, 1));
    check("a handle, a count and the end", !setup_card_moved(3, 1) && !setup_card_moved(0, 0) && !setup_card_moved(512, 0));

    // A list's name in any case, and on a memory card also with dots or spaces after it, as the guard judges a card's names.
    check("a card's name with dots or spaces after it", setup_name_is(GUARD_MC0, "SYS-CONF ", "SYS-CONF")
                                                            && setup_name_is(GUARD_MC1, "boot.", "BOOT")
                                                            && setup_name_is(GUARD_MC0, "FREEMCB.CNF. .", "FREEMCB.CNF"));
    check("a card's name as it is", setup_name_is(GUARD_MC0, "sys-conf", "SYS-CONF"));
    check("another card's name", !setup_name_is(GUARD_MC0, "SYS-CONF2", "SYS-CONF") && !setup_name_is(GUARD_MC0, "SYS-CON", "SYS-CONF")
                                     && !setup_name_is(GUARD_MC0, ".SYS-CONF", "SYS-CONF")
                                     && !setup_name_is(GUARD_MC0, "...", "SYS-CONF"));
    check("off a card, a name as it is", setup_name_is(GUARD_MASS, "ps2bbl", "PS2BBL") && !setup_name_is(GUARD_MASS, "PS2BBL.", "PS2BBL")
                                             && !setup_name_is(GUARD_HDD, "osd ", "osd"));

    // Subfolders a root listing shows, in any case; root entries and other partitions' folders are not.
    size_t count;
    const struct setup_file *card = setup_files(GUARD_MC0, &count);
    expect_subfolder(GUARD_MC0, card, card + count, "sys-conf", "SYS-CONF");
    expect_subfolder(GUARD_MC0, card, card + count, "BOOT", "BOOT");
    expect_subfolder(GUARD_MC0, card, card + count, "SYS-CONF2", NULL);
    expect_subfolder(GUARD_MC0, card, card + count, "OPENTUNA", NULL);
    expect_subfolder(GUARD_MC0, card, card + count, "biexec-system", "BIEXEC-SYSTEM");
    expect_subfolder(GUARD_MC0, card, card + count, "BAEXEC-SYSTEM", NULL);
    expect_subfolder(GUARD_MC0, card, card + count, "", NULL);
    expect_subfolder(GUARD_MC1, card, card + count, "SYS-CONF ", "SYS-CONF");
    expect_subfolder(GUARD_MC0, card, card + count, "BOOT.", "BOOT");
    expect_subfolder(GUARD_MC1, card, card + count, "biexec-system. ", "BIEXEC-SYSTEM");
    const struct setup_file *stick = setup_files(GUARD_MASS, &count);
    expect_subfolder(GUARD_MASS, stick, stick + count, "ps2bbl", "PS2BBL");
    expect_subfolder(GUARD_MASS, stick, stick + count, "FREEMCB.CNF", NULL);
    expect_subfolder(GUARD_MASS, stick, stick + count, "PS2BBL.", NULL);
    const struct setup_file *first, *last;
    partition_range("__sysconf", &first, &last);
    expect_subfolder(GUARD_HDD, first, last, "fmcb", "FMCB");
    expect_subfolder(GUARD_HDD, first, last, "OSDMENU", "osdmenu");
    expect_subfolder(GUARD_HDD, first, last, "osd", NULL);
    expect_subfolder(GUARD_HDD, first, last, "softdev2", NULL);
    expect_subfolder(GUARD_HDD, first, last, "FMCB.", NULL);
    partition_range("__system", &first, &last);
    expect_subfolder(GUARD_HDD, first, last, "OSD100", "osd100");
    expect_subfolder(GUARD_HDD, first, last, "FMCB", NULL);

    // What an unreadable place does to the owner's console: OPL, which Free HDBoot starts, needs a yes.
    struct guard_path path;
    char reason[GUARD_REASON_MAX];
    reset();
    strcpy(setup.opl_partition, "+OPL");
    guard_parse("hdd0:+OPL/APPS/OPL/OPNPS2LD.ELF", &path);
    check("readable and empty: OPL is Free", guard_classify(&setup, &path, GUARD_WRITE, reason, sizeof(reason)) ==
                                                 GUARD_FREE);
    setup.config_unparsed = 1;
    check("unreadable: OPL is Confirm", guard_classify(&setup, &path, GUARD_WRITE, reason, sizeof(reason)) ==
                                            GUARD_CONFIRM);
}

int main(void)
{
    test_tables();
    test_take();
    test_system_update();
    test_big_card();
    test_more_places();
    test_format();
    test_pairs();
    test_start();
    test_worst_case();
    test_console();
    test_read_length();
    test_places();
    if (failures)
    {
        printf("%d failure(s)\n", failures);
        return 1;
    }
    printf("setup_test: all passed\n");
    return 0;
}
