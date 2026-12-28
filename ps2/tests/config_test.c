// Tests of config.c built for the PC: `make -C ps2 test`.

#include "config.h"
// FatFs's own, for ff_oem2uni: the code page 869 table its driver converts a short name's bytes by (ffunicode.c's uc869).
#include "ff.h"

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

static void expect_split(const char *path, const char *partition, const char *inner)
{
    char got_partition[40];
    char got_inner[200];
    if (!config_split_hdd_path(path, got_partition, sizeof(got_partition), got_inner, sizeof(got_inner)))
    {
        printf("FAIL %s: not split, expected \"%s\" and \"%s\"\n", path, partition, inner);
        failures++;
    }
    else if (strcmp(got_partition, partition) != 0 || strcmp(got_inner, inner) != 0)
    {
        printf("FAIL %s: \"%s\" and \"%s\", expected \"%s\" and \"%s\"\n", path, got_partition, got_inner, partition, inner);
        failures++;
    }
}

static void expect_no_split(const char *path, size_t partition_size, size_t inner_size)
{
    char partition[64];
    char inner[200];
    if (config_split_hdd_path(path, partition, partition_size, inner, inner_size))
    {
        printf("FAIL %s: split into \"%s\" and \"%s\", expected no split\n", path, partition, inner);
        failures++;
    }
}

static void expect_beside(const char *elf_path, const char *expected)
{
    char path[128];
    config_path_beside(elf_path, path, sizeof(path));
    if (strcmp(path, expected) != 0)
    {
        printf("FAIL beside %s: \"%s\", expected \"%s\"\n", elf_path, path, expected);
        failures++;
    }
}

static void expect_wire(const char *elf_path, size_t size, const char *expected)
{
    char wire[300];
    int made = config_wire_path(elf_path, wire, size);
    if (expected == NULL ? made : !made || strcmp(wire, expected) != 0)
    {
        printf("FAIL wire %s: %s \"%s\", expected %s\n", elf_path, made ? "made" : "not made", made ? wire : "",
               expected ? expected : "none");
        failures++;
    }
}

// OPL's partition from conf_hdd.cfg's text of length bytes, as OPL reads it: the status, and the name when 0.
static void expect_opl(const char *name, const char *text, size_t length, int expected, const char *partition)
{
    char got[33] = "unset";
    int status = config_opl_partition(text, length, got, sizeof(got));
    if (status != expected || (expected == 0 && strcmp(got, partition) != 0))
    {
        printf("FAIL OPL's partition, %s: %d \"%s\", expected %d \"%s\"\n", name, status, status == 0 ? got : "",
               expected, partition ? partition : "");
        failures++;
    }
}

#define OPL(name, text, expected, partition) expect_opl(name, text, sizeof(text) - 1, expected, partition)

// OPL's src/config.c (configReadFileBuffer, splitAssignment, parsePrefix, configSetStr) and src/util.c (readFileBuffer),
// as its master branch has them.
static void test_opl_partition(void)
{
    // OPL's own file, and the line ends it may have.
    OPL("OPL's own", "hdd_partition=+OPL\n", 0, "+OPL");
    OPL("CR LF", "hdd_partition=+OPL2\r\n", 0, "+OPL2");
    OPL("no line end", "hdd_partition=__common", 0, "__common");
    OPL("a CR at the end", "hdd_partition=+OPL2\r", 0, "+OPL2");
    OPL("a UTF-8 byte order mark", "\xEF\xBB\xBFhdd_partition=+OPL2\n", 0, "+OPL2");
    OPL("spaces and a tab first", " \t hdd_partition=+OPL2\n", 0, "+OPL2");
    OPL("other keys around it", "a=1\nhdd_partition=+X.1_-a\nb=2\n", 0, "+X.1_-a");

    // The last line wins, and a line starting with # is skipped, as OPL does.
    OPL("the last wins", "hdd_partition=+OLD\nhdd_partition=+NEW\n", 0, "+NEW");
    OPL("a comment, then the line", "#hdd_partition=+OLD\nhdd_partition=+OPL2\n", 0, "+OPL2");
    OPL("the line, then a comment", "hdd_partition=+OPL2\n#hdd_partition=+OLD\n", 0, "+OPL2");
    OPL("a comment only", "#hdd_partition=+OLD\n", -ENOENT, NULL);
    OPL("a comment after spaces is another key", "  #hdd_partition=+OLD\n", -ENOENT, NULL);
    OPL("a comment after the byte order mark", "\xEF\xBB\xBF#hdd_partition=+OLD\n", -ENOENT, NULL);
    // Skipped whole: a comment neither ends a prefix nor makes one.
    OPL("a comment with a key under a prefix", "hdd:\n#note=1\n partition=+OPL2\n", 0, "+OPL2");
    OPL("a comment with a colon under a prefix", "hdd:\n#note: x\n partition=+OPL2\n", 0, "+OPL2");

    // A prefix: "x:" alone on a line, then lines starting with a space or a tab get "x_" before their keys.
    OPL("a prefix", "hdd:\n  partition=+OPL2\n", 0, "+OPL2");
    OPL("a prefix, a tab", "hdd:\n\tpartition=+OPL2\n", 0, "+OPL2");
    OPL("a prefix with a space after its colon", "hdd: \n partition=+OPL2\n", 0, "+OPL2");
    OPL("a prefix kept past a malformed line", "hdd:\nnothing here\n\n partition=+OPL2\n", 0, "+OPL2");
    OPL("a prefix ended by a line with a key", "hdd:\npartition=+X\n partition=+Y\n", -ENOENT, NULL);
    OPL("a key under another prefix", "x:\n hdd_partition=+X\n", -ENOENT, NULL);
    OPL("a prefix with spaces before it", " hdd:\n partition=+X\n", -ENOENT, NULL);
    OPL("a line starting with a colon", ":\n hdd_partition=+OPL2\n", 0, "+OPL2");
    OPL("a prefix, then the plain line", "hdd:\n partition=+A\nhdd_partition=+B\n", 0, "+B");
    OPL("a prefix of 31 bytes", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa:\n x=1\nhdd_partition=+OPL2\n", 0, "+OPL2");

    // A key is compared byte for byte, as it is.
    OPL("another case", "HDD_PARTITION=+X\n", -ENOENT, NULL);
    OPL("a space before the =", "hdd_partition =+X\n", -ENOENT, NULL);
    OPL("no =", "hdd_partition +X\n", -ENOENT, NULL);
    OPL("an empty file", "", -ENOENT, NULL);
    OPL("an empty key", "=+X\n", -ENOENT, NULL);

    // The value is all after the first '=', as it is: one Loadout Bay won't use.
    OPL("a space before the value", "hdd_partition= +OPL\n", -ENOTDIR, NULL);
    OPL("a space after the value", "hdd_partition=+OPL \n", -ENOTDIR, NULL);
    OPL("a CR left in the value", "hdd_partition=+OPL\r\r\n", -ENOTDIR, NULL);
    OPL("a comma", "hdd_partition=+O,L\n", -ENOTDIR, NULL);
    OPL("an = in the value", "hdd_partition=+OPL=x\n", -ENOTDIR, NULL);
    OPL("an empty value", "hdd_partition=\n", -ENOTDIR, NULL);
    OPL("32 bytes", "hdd_partition=PPPPPPPPPPPPPPPPPPPPPPPPPPPPPPPP\n", 0, "PPPPPPPPPPPPPPPPPPPPPPPPPPPPPPPP");
    OPL("33 bytes", "hdd_partition=PPPPPPPPPPPPPPPPPPPPPPPPPPPPPPPPP\n", -ENOTDIR, NULL);
    OPL("a later bad value wins", "hdd_partition=+OPL\nhdd_partition=+O L\n", -ENOTDIR, NULL);

    // Where OPL's own reading isn't sure.
    OPL("a NUL byte", "hdd_partition=+OPL\0\nhdd_partition=+X\n", -EILSEQ, NULL);
    OPL("a NUL in another line", "a=b\0c\nhdd_partition=+OPL\n", -EILSEQ, NULL);
    OPL("a prefix of 32 bytes", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa:\nhdd_partition=+OPL\n", -EILSEQ, NULL);

    char small[40];
    check("no room for the name", config_opl_partition("hdd_partition=+OPL2", 19, small, 5) == -ENOTDIR);
}

// A Loadout Bay started from a stick folder with a Greek name gets its argv[0] from the launcher's own stick driver, in code
// page 869 for ps2sdk's own (as Loadout Bay's was before 0.12.0-dev.262); Loadout Bay's driver names the folder in UTF-8,
// so the start path takes the converted form once that opens (upgrade_start_settle).
static void expect_utf8(const char *name, const char *path, int expected, const char *converted)
{
    char out[256] = "";
    int got = config_stick_utf8(path, out, sizeof(out));
    if (got != expected || (expected == 1 && strcmp(out, converted) != 0))
    {
        printf("FAIL %s: %d \"%s\", expected %d \"%s\"\n", name, got, out, expected, expected == 1 ? converted : "");
        failures++;
    }
}

static void test_stick_utf8(void)
{
    expect_utf8("ASCII stays", "mass:/APPS/loadout-bay.elf", 0, NULL);
    expect_utf8("a Greek folder", "mass:/APPS/\xa4\xa5\xa6/loadout-bay.elf", 1, "mass:/APPS/\xce\x91\xce\x92\xce\x93/loadout-bay.elf");
    expect_utf8("mass0:, in capitals", "MASS0:/\xd6/loadout-bay.elf", 1, "MASS0:/\xce\xb1/loadout-bay.elf");
    expect_utf8("a letter of 3 bytes", "mass:/\xc4\x41/x.elf", 1, "mass:/\xe2\x94\x80\x41/x.elf");
    expect_utf8("FatFs's own entry for 0xC6", "mass:/\xc6/x.elf", 1, "mass:/\xe0\xa8\xb0/x.elf");
    expect_utf8("not the stick", "mc0:/\xa4/x.elf", 0, NULL);
    expect_utf8("the hard disk", "hdd0:+OPL:pfs0:\xa4/x.elf", 0, NULL);
    expect_utf8("PCSX2's host", "host:\xa4/x.elf", 0, NULL);
    char small[12];
    check("no room", config_stick_utf8("mass:/\xa4\xa5\xa6\xa7", small, sizeof(small)) == -ENAMETOOLONG);
    check("just room", config_stick_utf8("mass:/\xa4\xa5", small, sizeof(small)) == 1 && strlen(small) == 10);
    check("no room for its end", config_stick_utf8("mass:/\xa4\xa5", small, 10) == -ENAMETOOLONG);
}

// The letter a UTF-8 sequence of 1 to 3 bytes at s gives, or 0xFFFFFFFF when it isn't one.
static unsigned utf8_letter(const unsigned char *s)
{
    if (s[0] < 0x80)
        return s[1] == 0 ? s[0] : 0xFFFFFFFFu;
    if ((s[0] & 0xE0) == 0xC0 && (s[1] & 0xC0) == 0x80 && s[2] == 0)
        return (s[0] & 0x1Fu) << 6 | (s[1] & 0x3Fu);
    if ((s[0] & 0xF0) == 0xE0 && (s[1] & 0xC0) == 0x80 && (s[2] & 0xC0) == 0x80 && s[3] == 0)
        return (s[0] & 0x0Fu) << 12 | (s[1] & 0x3Fu) << 6 | (s[2] & 0x3Fu);
    return 0xFFFFFFFFu;
}

// Each byte from 0x80 converts to the letter FatFs's own table gives it, so a converted start path names the folder as the
// stick's driver lists it.
static void test_cp869_table(void)
{
    int wrong = 0;
    for (unsigned byte = 0x80; byte <= 0xFF; byte++)
    {
        char path[8] = "mass:/";
        char out[16] = "";
        path[6] = (char)byte;
        int got = config_stick_utf8(path, out, sizeof(out));
        unsigned letter = got == 1 ? utf8_letter((const unsigned char *)out + 6) : 0xFFFFFFFFu;
        unsigned fatfs = ff_oem2uni((WCHAR)byte, 869);
        if (letter != fatfs)
        {
            printf("FAIL code page 869 byte 0x%02X: U+%04X, FatFs U+%04X\n", byte, letter, fatfs);
            wrong++;
        }
    }
    failures += wrong;
}

// loadout-bay.cfg as somebody typed it: how it is taken, the mistake told, and exit=, which the settings screen writes again.
static void expect_load(const char *text, enum config_result expected, const char *mistake, const char *exit_elf)
{
    const char *path = "build/test/config_test.cfg";
    FILE *file = fopen(path, "wb");
    fputs(text, file);
    fclose(file);
    struct net_config config;
    memset(&config, 0, sizeof(config));
    char error[72] = "";
    enum config_result got = config_load(path, &config, error, sizeof(error));
    remove(path);
    if (got != expected || strcmp(error, mistake) != 0 || strcmp(config.exit_elf, exit_elf) != 0)
    {
        printf("FAIL load \"%s\": %d \"%s\" exit \"%s\"\n", text, got, error, config.exit_elf);
        failures++;
    }
}

int main(void)
{
    test_opl_partition();
    test_stick_utf8();
    test_cp869_table();

    // OPL's Apps menu.
    expect_split("hdd0:+OPL:pfs0:APPS/Loadout-Bay/loadout-bay.elf", "+OPL", "APPS/Loadout-Bay/loadout-bay.elf");
    // ps2sdk's form, as in exit= lines.
    expect_split("hdd0:+OPL:pfs:/APPS/OPL/OPNPS2LD.ELF", "+OPL", "APPS/OPL/OPNPS2LD.ELF");
    // wLaunchELF: ps2sdk's loader joins "hdd0:<partition>" and "pfs0:/<path>".
    expect_split("hdd0:__commonpfs0:/loadout-bay.elf", "__common", "loadout-bay.elf");
    expect_split("hdd0:+OPLpfs0:/APPS/Loadout-Bay/loadout-bay.elf", "+OPL", "APPS/Loadout-Bay/loadout-bay.elf");
    expect_split("hdd0:+OPLpfs:/APPS/loadout-bay.elf", "+OPL", "APPS/loadout-bay.elf");
    // The partition's own digits stay with it: only "pfs" and the digits after it are the mount point.
    expect_split("hdd0:+OPL2pfs0:/APPS/Loadout-Bay/loadout-bay.elf", "+OPL2", "APPS/Loadout-Bay/loadout-bay.elf");
    expect_split("hdd0:+OPL2:pfs0:APPS/Loadout-Bay/loadout-bay.elf", "+OPL2", "APPS/Loadout-Bay/loadout-bay.elf");
    // A partition whose own name ends in "pfs" keeps it when a mount point follows.
    expect_split("hdd0:mypfs:pfs0:loadout-bay.elf", "mypfs", "loadout-bay.elf");
    expect_split("hdd0:mypfspfs0:/loadout-bay.elf", "mypfs", "loadout-bay.elf");

    // Not the hard disk.
    expect_no_split("mass:/APPS/loadout-bay.elf", 40, 200);
    expect_no_split("mc0:/APPS/loadout-bay.elf", 40, 200);
    expect_no_split("hdd1:+OPL:pfs0:loadout-bay.elf", 40, 200);
    // No partition, no mount point, or no file.
    expect_no_split("hdd0:", 40, 200);
    expect_no_split("hdd0:pfs0:/loadout-bay.elf", 40, 200);
    expect_no_split("hdd0:+OPL:/APPS/loadout-bay.elf", 40, 200);
    expect_no_split("hdd0:+OPL:APPS/loadout-bay.elf", 40, 200);
    expect_no_split("hdd0:+OPL:pfs0:", 40, 200);
    expect_no_split("hdd0:+OPL:pfs0:/", 40, 200);
    expect_no_split("hdd0:__commonpfs0:/", 40, 200);
    expect_no_split("hdd0:+OPL:pfsx:loadout-bay.elf", 40, 200);
    // A comma would start the partition's password.
    expect_no_split("hdd0:+OPL,secret:pfs0:loadout-bay.elf", 40, 200);
    expect_no_split("hdd0:+OPL,secretpfs0:/loadout-bay.elf", 40, 200);

    // The partition and the path must fit.
    expect_split("hdd0:abcdefghijklmnopqrstuvwxyz0123456789pfs0:/x.elf", "abcdefghijklmnopqrstuvwxyz0123456789", "x.elf");
    expect_no_split("hdd0:abcdefghij:pfs0:x.elf", 10, 200);
    expect_no_split("hdd0:abcdefghijpfs0:/x.elf", 10, 200);
    expect_no_split("hdd0:+OPL:pfs0:abcdefghij", 40, 10);

    // A start path in the PATH commands' wire form: the hard disk in every form config_split_hdd_path takes, the
    // stick, either memory card.
    expect_wire("hdd0:+OPL:pfs0:APPS/Loadout-Bay/loadout-bay.elf", 300, "hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf");
    expect_wire("hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf", 300, "hdd0:+OPL/APPS/Loadout-Bay/loadout-bay.elf");
    expect_wire("hdd0:__commonpfs0:/loadout-bay.elf", 300, "hdd0:__common/loadout-bay.elf");
    expect_wire("mass:/APPS/loadout-bay.elf", 300, "mass0:/APPS/loadout-bay.elf");
    expect_wire("mass0:/loadout-bay.elf", 300, "mass0:/loadout-bay.elf");
    expect_wire("MASS:loadout-bay.elf", 300, "mass0:/loadout-bay.elf");
    expect_wire("mc0:/APPS/loadout-bay.elf", 300, "mc0:/APPS/loadout-bay.elf");
    expect_wire("mc1:BOOT/loadout-bay.elf", 300, "mc1:/BOOT/loadout-bay.elf");
    // Nothing for another device, a hard disk path that doesn't split, or no room.
    expect_wire("cdrom0:\\LOADOUT.ELF;1", 300, NULL);
    expect_wire("host:loadout-bay.elf", 300, NULL);
    expect_wire("mc2:/loadout-bay.elf", 300, NULL);
    expect_wire("hdd0:+OPL:/loadout-bay.elf", 300, NULL);
    expect_wire("", 300, NULL);
    expect_wire("mass0:/loadout-bay.elf", 23, "mass0:/loadout-bay.elf");
    expect_wire("mass0:/loadout-bay.elf", 22, NULL);

    expect_beside("mass:/APPS/loadout-bay.elf", "mass:/APPS/loadout-bay.cfg");
    expect_beside("mass:loadout-bay.elf", "mass:loadout-bay.cfg");
    expect_beside("pfs0:APPS/Loadout-Bay/loadout-bay.elf", "pfs0:APPS/Loadout-Bay/loadout-bay.cfg");

    expect_load("dhcp=on\nexit=mass:/ULE.ELF\n", CONFIG_LOADED, "", "mass:/ULE.ELF");
    // exit= is kept whatever is wrong with the rest, before it or after it; the first mistake is the one told.
    expect_load("exit=mass:/ULE.ELF\ndhcp\n", CONFIG_INVALID, "Line 2 has no '='.", "mass:/ULE.ELF");
    expect_load("ip=300.1.1.1\ncolor=red\nexit=mass:/ULE.ELF\n", CONFIG_INVALID,
                "Line 1 has a wrong value: '300.1.1.1'.", "mass:/ULE.ELF");
    expect_load("color=red\nexit=mc0:/BOOT/ULE.ELF\n", CONFIG_INVALID, "Line 1 has an unknown setting: 'color'.",
                "mc0:/BOOT/ULE.ELF");
    expect_load("dhcp=off\nexit=mass:/ULE.ELF\n", CONFIG_INVALID,
                "It needs ip, netmask and gateway, or dhcp=on.", "mass:/ULE.ELF");
    expect_load("exit=ULE.ELF\n", CONFIG_INVALID, "Line 1 has a wrong value: 'ULE.ELF'.", "");

    if (failures != 0)
    {
        printf("%d failed\n", failures);
        return 1;
    }

    printf("config: all passed\n");
    return 0;
}
