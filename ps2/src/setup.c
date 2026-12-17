// Finding the console's setup. See setup.h.
// Listing folders on memory cards, the USB stick and PFS has no POSIX form, so setup_detect calls fileXio
// directly. Memory cards go through the BIOS's MCMAN, which fileXio reaches: in PCSX2 (2026-11-26) a
// listing of mc0:/ and of a folder in it, a stat (mode 0x11ff: a folder, in iomanX's form) and a read
// all worked, so libmc isn't needed.
#define NEWLIB_PORT_AWARE

#include "setup.h"
#include "config.h"

#include <errno.h>
#include <stdio.h>
#include <string.h>
#include <strings.h>

#ifdef _EE
#include "disk.h"
#include "files.h"
#include "install.h"
#include "jail.h"
#include "upgrade.h"

#include "sha256.h"

#include <hdd-ioctl.h>
#include <io_common.h>
#include <iox_stat.h>
#include <rom0_info.h>
#include <tamtypes.h>

#include <fileXio_rpc.h>
#endif

// --- What to look for (research report, section 3) ---

#define CONFIG(partition, folder, name, kind, parser) {partition, folder, name, SETUP_CONFIG, kind, parser}
#define FLAG(partition, folder, name, role) {partition, folder, name, role, NULL, LAUNCHER_FMCB}
#define COUNT(list) (sizeof(list) / sizeof((list)[0]))

// The hard disk: the boot files of Free HDBoot and PS2BBL's HDD install (osd/osdmain.elf), Sony's HDD-OSD,
// HOSDMenu, PSBBN and SoftDev2 in __system and __sysconf, and the launchers' settings in __sysconf.
static const struct setup_file hdd_files[] = {
    FLAG("__system", "osd", "osdmain.elf", SETUP_MARKER),
    FLAG("__system", "osd", "hosdsys.elf", SETUP_MARKER),
    FLAG("__system", "osd100", "hosdsys.elf", SETUP_MARKER),
    FLAG("__system", "osd100", "OSDSYS_A.XLF", SETUP_MARKER),
    FLAG("__system", "osdmenu", "hosdmenu.elf", SETUP_MARKER),
    FLAG("__system", "p2lboot", "osdboot.elf", SETUP_MARKER),
    FLAG("__sysconf", "", "softdev2", SETUP_MARKER),
    CONFIG("__sysconf", "FMCB", "FREEHDB.CNF", "fmcb", LAUNCHER_FMCB),
    CONFIG("__sysconf", "PS2BBL", "CONFIG.INI", "ps2bbl", LAUNCHER_PS2BBL),
    // OSDMenu's menu uses FreeMcBoot's keys; its MBR's own file names what the disk starts.
    CONFIG("__sysconf", "osdmenu", "OSDMENU.CNF", "fmcb", LAUNCHER_FMCB),
    CONFIG("__sysconf", "osdmenu", "OSDMBR.CNF", "osdmbr", LAUNCHER_FMCB),
};

// A memory card: the system-update folders the BIOS starts (any region's), the icon-exploit folders and
// ProtoPwn's file (in the Japanese system-update folder of an SCPH-10000 or 15000), FreeMcBoot's multi-install
// records, and the settings of FreeMcBoot, Free HDBoot, PS2BBL (SYS-CONF/PS2BBL.INI, and PS2BBL/CONFIG.INI of its
// 1.2.0), OSDMenu and FunTuna.
static const struct setup_file card_files[] = {
    FLAG("", "", "BIEXEC-SYSTEM", SETUP_SYSTEM_UPDATE),
    FLAG("", "", "BAEXEC-SYSTEM", SETUP_SYSTEM_UPDATE),
    FLAG("", "", "BEEXEC-SYSTEM", SETUP_SYSTEM_UPDATE),
    FLAG("", "", "BCEXEC-SYSTEM", SETUP_SYSTEM_UPDATE),
    FLAG("", "", "OPENTUNA", SETUP_OPENTUNA),
    FLAG("", "", "FORTUNA", SETUP_ICON_EXPLOIT),
    FLAG("", "", "BXEXEC-OPENTUNA", SETUP_ICON_EXPLOIT),
    FLAG("", "", "BXEXEC-FUNTUNA", SETUP_ICON_EXPLOIT),
    FLAG("", "BIEXEC-SYSTEM", "OSBROWS", SETUP_ICON_EXPLOIT),
    CONFIG("", "SYS-CONF", "FREEMCB.CNF", "fmcb", LAUNCHER_FMCB),
    CONFIG("", "SYS-CONF", "PS2BBL.INI", "ps2bbl", LAUNCHER_PS2BBL),
    CONFIG("", "SYS-CONF", "OSDMENU.CNF", "fmcb", LAUNCHER_FMCB),
    CONFIG("", "SYS-CONF", "FREEHDB.CNF", "fmcb", LAUNCHER_FMCB),
    FLAG("", "SYS-CONF", "FMCBUINST.dat", SETUP_MULTI_INSTALL),
    FLAG("", "SYS-CONF", "uninstall.dat", SETUP_MULTI_INSTALL),
    CONFIG("", "BOOT", "CONFIG.INI", "ps2bbl", LAUNCHER_PS2BBL),
    CONFIG("", "BOOT", "FUNTUNA.CNF", "funtuna", LAUNCHER_FUNTUNA),
    CONFIG("", "PS2BBL", "CONFIG.INI", "ps2bbl", LAUNCHER_PS2BBL),
};

// The USB stick: settings that PS2BBL, FreeMcBoot, Free HDBoot and FunTuna read before the card's (and Free
// HDBoot before the disk's).
static const struct setup_file stick_files[] = {
    CONFIG("", "", "FREEMCB.CNF", "fmcb", LAUNCHER_FMCB),
    CONFIG("", "", "FREEHDB.CNF", "fmcb", LAUNCHER_FMCB),
    CONFIG("", "", "FUNTUNA.CNF", "funtuna", LAUNCHER_FUNTUNA),
    CONFIG("", "PS2BBL", "CONFIG.INI", "ps2bbl", LAUNCHER_PS2BBL),
};

const struct setup_file *setup_files(enum guard_device device, size_t *count)
{
    switch (device)
    {
    case GUARD_HDD:
        *count = COUNT(hdd_files);
        return hdd_files;
    case GUARD_MC0:
    case GUARD_MC1:
        *count = COUNT(card_files);
        return card_files;
    case GUARD_MASS:
        *count = COUNT(stick_files);
        return stick_files;
    }

    *count = 0;
    return hdd_files;
}

// --- Taking what was found ---

// The path the guard lists for file, found as name on device. A card's name with dots or spaces after it, which is the
// list's (setup_name_is), is listed without them, as the launcher names it: the guard judges the name with them in that
// bare form too, so both are the launcher's.
static int make_path(const struct setup_file *file, enum guard_device device, const char *name, struct guard_path *path)
{
    static const char *const devices[] = {"hdd0:", "mc0:/", "mc1:/", "mass0:/"};
    char text[GUARD_PATH_MAX + 2];
    if (name[0] == '\0' || strchr(name, '/') != NULL || (size_t)device >= COUNT(devices))
    {
        return -EINVAL;
    }

    size_t length = strlen(name);
    if (device == GUARD_MC0 || device == GUARD_MC1)
    {
        length = guard_bare_length(name, length);
    }

    int written = snprintf(text, sizeof(text), "%s%s%s%s%s%.*s", devices[device], file->partition,
                           device == GUARD_HDD ? "/" : "", file->folder, file->folder[0] != '\0' ? "/" : "",
                           (int)length, name);
    if (written < 0 || (size_t)written >= sizeof(text))
    {
        return -EINVAL;
    }

    return guard_parse(text, path);
}

int setup_take(const struct setup_file *file, enum guard_device device, const char *name, const char *text,
               long length, struct guard_setup *setup, struct setup_found *found)
{
    struct guard_path path;
    if (make_path(file, device, name, &path) != 0)
    {
        return -EINVAL;
    }

    int card = device == GUARD_MC1 ? 1 : 0;
    int on_card = device == GUARD_MC0 || device == GUARD_MC1;
    if (file->role != SETUP_CONFIG)
    {
        if (file->role == SETUP_MULTI_INSTALL && on_card)
        {
            setup->card_multi_install[card] = 1;
        }

        if ((file->role == SETUP_ICON_EXPLOIT || file->role == SETUP_OPENTUNA) && on_card)
        {
            setup->card_icon_exploit[card] = 1;
        }

        if (file->role == SETUP_OPENTUNA && on_card)
        {
            setup->card_opentuna[card] = 1;
        }

        if (file->role == SETUP_SYSTEM_UPDATE && on_card)
        {
            setup->card_system_update[card] = 1;
        }

        if (found->marker_count < SETUP_FOUND_MAX)
        {
            found->markers[found->marker_count++] = path;
        }

        return 0;
    }

    // A config the guard can't list can't be changed, and what it might start needs a yes.
    if (setup->config_count < (int)COUNT(setup->configs))
    {
        setup->configs[setup->config_count++] = path;
    }
    else
    {
        setup->config_unparsed = 1;
    }

    int launcher = -1;
    if (found->launcher_count < SETUP_FOUND_MAX)
    {
        launcher = found->launcher_count;
        found->launcher_kinds[found->launcher_count] = file->kind;
        found->launchers[found->launcher_count++] = path;
    }

    if (text == NULL || length < 0 || length > SETUP_CONFIG_MAX_BYTES)
    {
        setup->config_unparsed = 1;
        return 0;
    }

    // launchers_parse marks the setup unparsed itself when the text isn't a config it reads.
    unsigned char named[GUARD_LIST_MAX] = {0};
    launchers_parse(file->parser, text, (size_t)length, setup, named);
    for (int i = 0; launcher >= 0 && i < setup->confirm_count; i++)
    {
        if (named[i])
        {
            found->launch_by[i] |= 1u << launcher;
        }
    }

    return 0;
}

void setup_take_start(const char *start_path, struct setup_found *found)
{
    char wire[GUARD_PATH_MAX + 64];
    struct guard_path path;
    if (!config_wire_path(start_path, wire, sizeof(wire)) || guard_parse(wire, &path) != 0 || path.inner[0] == '\0' ||
        guard_format(&path, found->bay, sizeof(found->bay)) != 0)
    {
        found->bay[0] = '\0';
    }
}

// --- The CONSOLE_INFO text ---

// Appends "key=value" and a line end at *used. *used goes past size when it doesn't fit, so one check at
// the end covers every line.
static void append(char *info, size_t size, size_t *used, const char *key, const char *value)
{
    size_t room = *used < size ? size - *used : 0;
    int written = snprintf(room > 0 ? info + *used : NULL, room, "%s=%s\n", key, value);
    *used += written > 0 ? (size_t)written : size;
}

// A path in wire form, after "<before>|" when before (a kind or a path) is given.
static void append_path(char *info, size_t size, size_t *used, const char *key, const char *before,
                        const struct guard_path *path)
{
    char text[2 * GUARD_PATH_MAX + 64];
    int start = before != NULL ? snprintf(text, sizeof(text), "%s|", before) : 0;
    if (start < 0 || (size_t)start >= sizeof(text) || guard_format(path, text + start, sizeof(text) - (size_t)start) != 0)
    {
        *used += size; // can't happen for a path the guard parsed; never send half a line
        return;
    }

    append(info, size, used, key, text);
}

// The EE's C library may print 64-bit numbers or not, so they are written out here.
static const char *decimal(unsigned long long value, char *text, size_t size)
{
    char *end = text + size - 1;
    *end = '\0';
    do
    {
        *--end = (char)('0' + value % 10);
        value /= 10;
    } while (value != 0 && end > text);
    return end;
}

// What the CONSOLE_INFO text tells of the launch targets: every pair and target, the targets alone, or neither.
enum told
{
    TOLD_PAIRS,
    TOLD_TARGETS,
    TOLD_NEITHER
};

// The CONSOLE_INFO text, with as much of the launch targets as told says. Returns the bytes it takes, which go past
// size when it doesn't fit.
static size_t format_info(const struct setup_found *found, const struct guard_setup *setup, char *info, size_t size,
                          enum told told)
{
    char number[24];
    size_t used = 0;
    int pairs = told == TOLD_PAIRS;
    append(info, size, &used, "romver", found->romver);
    append(info, size, &used, "hdd_boot", found->hdd_boot < 0 ? "unknown" : found->hdd_boot ? "1" : "0");
    append(info, size, &used, "opl_partition", setup->opl_partition);
    append(info, size, &used, "opl_free", decimal(found->opl_free, number, sizeof(number)));
    append(info, size, &used, "apa_jail", setup->apa_jail ? "1" : "0");
    append(info, size, &used, "apa_limit", decimal(found->apa_limit, number, sizeof(number)));
    append(info, size, &used, "apa_past_limit", found->apa_past_limit ? "1" : "0");
    append(info, size, &used, "config_unparsed", setup->config_unparsed || told == TOLD_NEITHER ? "1" : "0");
    append(info, size, &used, "bay", found->bay);
    if (found->console_id[0] != '\0')
    {
        append(info, size, &used, "console_id", found->console_id);
    }

    if (found->bay_started != 0)
    {
        append(info, size, &used, "bay_started", decimal(found->bay_started, number, sizeof(number)));
    }

    for (int i = 0; i < found->launcher_count; i++)
    {
        append_path(info, size, &used, "launcher", found->launcher_kinds[i], &found->launchers[i]);
    }

    for (int i = 0; told != TOLD_NEITHER && i < setup->confirm_count; i++)
    {
        append_path(info, size, &used, "launch", NULL, &setup->confirm[i]);
    }

    for (int n = 0; pairs && n < found->launcher_count; n++)
    {
        char config[GUARD_PATH_MAX + 64];
        if (guard_format(&found->launchers[n], config, sizeof(config)) != 0)
        {
            used += size; // can't happen for a path the guard parsed; never send half a line
            continue;
        }

        for (int i = 0; i < setup->confirm_count; i++)
        {
            if ((found->launch_by[i] & (1u << n)) != 0)
            {
                append_path(info, size, &used, "launch_by", config, &setup->confirm[i]);
            }
        }
    }

    for (int i = 0; i < found->marker_count; i++)
    {
        append_path(info, size, &used, "marker", NULL, &found->markers[i]);
    }

    return used;
}

int setup_format_info(const struct setup_found *found, const struct guard_setup *setup, char *info, size_t size)
{
    // Every pair or none: Loadout reads a text without them as one from an older Loadout Bay and counts every
    // launcher for each launch target, which is safe, where some of the pairs alone would name too few. Without the
    // targets, Loadout is told the settings weren't read, so it counts every file as one a launcher may start.
    size_t used = format_info(found, setup, info, size, TOLD_PAIRS);
    if (used >= size)
    {
        used = format_info(found, setup, info, size, TOLD_TARGETS);
    }

    if (used >= size)
    {
        used = format_info(found, setup, info, size, TOLD_NEITHER);
    }

    return used < size ? (int)used : -ENOSPC;
}

// --- The console's ID and Loadout Bay's start ---

// Whether bytes can tell one console from another: not only zeros, not only 0xFF.
static int identifies(const unsigned char *bytes, size_t count)
{
    int zeros = 1;
    int ones = 1;
    for (size_t i = 0; i < count; i++)
    {
        zeros = zeros && bytes[i] == 0x00;
        ones = ones && bytes[i] == 0xFF;
    }

    return !zeros && !ones;
}

static void hex(const unsigned char *bytes, size_t count, char *out)
{
    static const char digits[] = "0123456789ABCDEF";
    for (size_t i = 0; i < count; i++)
    {
        out[2 * i] = digits[bytes[i] >> 4];
        out[2 * i + 1] = digits[bytes[i] & 0x0F];
    }

    out[2 * count] = '\0';
}

void setup_console_id(const unsigned char ilink[8], int ilink_read, const unsigned char mac[6], int mac_read, char *out)
{
    out[0] = '\0';
    if (ilink_read && identifies(ilink, 8))
    {
        hex(ilink, 8, out);
    }
    else if (mac_read && identifies(mac, 6))
    {
        hex(mac, 6, out);
    }
}

static int leap(unsigned year)
{
    return (year % 4 == 0 && year % 100 != 0) || year % 400 == 0;
}

// month is 1 to 12.
static unsigned month_days(unsigned month, unsigned year)
{
    static const unsigned char days[12] = {31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31};
    return days[month - 1] + (month == 2 && leap(year) ? 1u : 0u);
}

// A BCD byte's value, or -1 when it isn't BCD.
static int bcd(unsigned char byte)
{
    return (byte & 0x0F) > 9 || (byte >> 4) > 9 ? -1 : (byte >> 4) * 10 + (byte & 0x0F);
}

unsigned int setup_clock_seconds(const unsigned char clock[8])
{
    int second = bcd(clock[1]), minute = bcd(clock[2]), hour = bcd(clock[3]);
    int day = bcd(clock[5]), month = bcd(clock[6] & 0x7F), year = bcd(clock[7]);
    if (clock[0] != 0 || second < 0 || second > 59 || minute < 0 || minute > 59 || hour < 0 || hour > 23 || month < 1 ||
        month > 12 || year < 0 || day < 1 || (unsigned)day > month_days((unsigned)month, 2000u + (unsigned)year))
    {
        return 0;
    }

    unsigned long long days = (unsigned)day - 1;
    for (unsigned y = 2000; y < 2000u + (unsigned)year; y++)
    {
        days += leap(y) ? 366 : 365;
    }

    for (unsigned m = 1; m < (unsigned)month; m++)
    {
        days += month_days(m, 2000u + (unsigned)year);
    }

    return (unsigned int)(((days * 24 + (unsigned)hour) * 60 + (unsigned)minute) * 60 + (unsigned)second);
}

// --- Places that can't be read ---

int setup_card_moved(int status, int open)
{
    return status == -1 || (status <= -10 && status >= -14) || (open && status == -4);
}

int setup_name_is(enum guard_device device, const char *name, const char *list_name)
{
    size_t length = strlen(name);
    if (device == GUARD_MC0 || device == GUARD_MC1)
    {
        length = guard_bare_length(name, length);
    }

    return length == strlen(list_name) && strncasecmp(name, list_name, length) == 0;
}

long setup_read_length(long read, long size)
{
    if (read < 0 || read > SETUP_CONFIG_MAX_BYTES)
    {
        return read;
    }

    return size < 0 ? size : read < size ? -EIO : read;
}

enum setup_place setup_place(int expected, int status)
{
    if (status >= 0)
    {
        return SETUP_LISTED;
    }

    return expected ? SETUP_UNREADABLE : SETUP_ABSENT;
}

const char *setup_subfolder(enum guard_device device, const struct setup_file *first, const struct setup_file *last,
                            const char *name)
{
    for (const struct setup_file *file = first; file < last; file++)
    {
        if (file->folder[0] != '\0' && setup_name_is(device, name, file->folder))
        {
            return file->folder;
        }
    }

    return NULL;
}

// --- On the console ---

#ifdef _EE

// Room for any name in the lists above.
#define NAME_BYTES 32
// More matches in one folder than its list has entries: names in other cases, on a memory card.
#define MATCHES_MAX 16
// Every subfolder one device's list names, and room for the same names in other cases.
#define FOLDERS_MAX 16

struct match
{
    const struct setup_file *file;
    char name[NAME_BYTES];
};

// A subfolder of the lists that a root listing showed, in the list's spelling and the device's.
struct shown
{
    const char *folder;
    char name[NAME_BYTES];
};

static int known;
static struct guard_setup cache;
static struct setup_found facts;
// setup_apa_limit's: the limit last found, and whether it was found with everything read, so it holds for the run.
static int limit_known;
static unsigned long long limit_found;
static int limit_jail;
static char cache_info[SETUP_INFO_MAX];
static char config_text[SETUP_CONFIG_MAX_BYTES + 1] __attribute__((aligned(64)));
static struct match matches[MATCHES_MAX];
static struct shown shown[FOLDERS_MAX];
static int shown_count;
// Per memory card slot, whether a read of the last detect said that another card is there, or none (setup_card_changed).
static int card_changed[2];
// What main.c read when Loadout Bay started (setup_set_console).
static char console_id[SETUP_CONSOLE_ID_BYTES + 1];
static unsigned int bay_started;

// What gave a status note_card takes: the open of a card's root, an open of what a listing inside the card just
// showed, or a folder's or a file's read after its open.
enum card_answer
{
    NOTE_ROOT_OPEN,
    NOTE_SHOWN_OPEN,
    NOTE_READ
};

// A read's status at path, noting on a memory card that another one is there, or none: by MCMAN's -1, and inside the
// card (after its root opened) by the other answers that say so (setup_card_moved).
static int note_card(const char *path, enum card_answer answer, int status)
{
    int moved = answer == NOTE_ROOT_OPEN ? status == -1 : setup_card_moved(status, answer == NOTE_SHOWN_OPEN);
    if (moved && strncmp(path, "mc", 2) == 0 && (path[2] == '0' || path[2] == '1'))
    {
        card_changed[path[2] - '0'] = 1;
    }

    return status;
}

// ROMVER's first 14 bytes, as ps2sdk's GetRomName reads them (LOADFILE copies rom0:ROMVER into the
// IOP's memory), when they are all letters and digits.
static void read_romver(char *romver)
{
    char name[SETUP_ROMVER_BYTES];
    memset(name, 0, sizeof(name));
    GetRomName(name);
    romver[0] = '\0';
    for (int i = 0; i < SETUP_ROMVER_BYTES; i++)
    {
        char c = name[i];
        if (!((c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z')))
        {
            return;
        }
    }

    memcpy(romver, name, SETUP_ROMVER_BYTES);
    romver[SETUP_ROMVER_BYTES] = '\0';
}

// Opens a place to list. Something that should be there and doesn't open might hold any config, so
// the guard then treats every ELF and IRX as Confirm. Returns the open folder, or a negative value.
static int open_place(const char *path, int expected, struct guard_setup *setup)
{
    int dir = note_card(path, expected ? NOTE_SHOWN_OPEN : NOTE_ROOT_OPEN, fileXioDopen(path));
    if (setup_place(expected, dir) == SETUP_UNREADABLE)
    {
        setup->config_unparsed = 1;
    }

    return dir;
}

// A listing that stops on an error may have missed a config.
static void close_place(int dir, int last_read, struct guard_setup *setup)
{
    fileXioDclose(dir);
    if (last_read < 0)
    {
        setup->config_unparsed = 1;
    }
}

// Which of the hard disk's list partitions the disk has, as main partitions, one bit each in list order.
// The disk is ready, so a listing that fails is unreadable.
static unsigned list_partitions(const struct setup_file *files, size_t count, struct guard_setup *setup)
{
    unsigned present = 0;
    int dir = open_place("hdd0:", 1, setup);
    if (dir < 0)
    {
        return 0;
    }

    int result;
    iox_dirent_t entry;
    while ((result = fileXioDread(dir, &entry)) > 0)
    {
        for (size_t i = 0; i < count && i < 32; i++)
        {
            if ((entry.stat.attr & APA_FLAG_SUB) == 0 && strcmp(entry.name, files[i].partition) == 0)
            {
                present |= 1u << i;
            }
        }
    }

    close_place(dir, result, setup);
    return present;
}

// Reads a whole file into config_text, up to one byte more than a config may have. Returns its length
// or a negative errno (setup_read_length).
static long read_file(const char *path)
{
    int fd = note_card(path, NOTE_SHOWN_OPEN, fileXioOpen(path, FIO_O_RDONLY));
    if (fd < 0)
    {
        return fd;
    }

    long length = 0;
    while (length <= SETUP_CONFIG_MAX_BYTES)
    {
        int count = fileXioRead(fd, config_text + length, (int)(SETUP_CONFIG_MAX_BYTES + 1 - length));
        note_card(path, NOTE_READ, count);
        if (count <= 0)
        {
            length = count < 0 ? count : length;
            break;
        }

        length += count;
    }

    length = setup_read_length(length, fileXioLseek(fd, 0, SEEK_END));
    fileXioClose(fd);
    return length;
}

// Lists the folder at path and takes the files of [first, last) in folder ("" for the root) found in it.
// A root listing also notes the subfolders the list names that it shows. A failure to open path is
// unreadable when expected, else the place isn't there.
static void list_place(const char *path, int expected, const char *folder, enum guard_device device,
                       const struct setup_file *first, const struct setup_file *last, struct guard_setup *setup)
{
    int dir = open_place(path, expected, setup);
    if (dir < 0)
    {
        return;
    }

    int count = 0;
    int result;
    iox_dirent_t entry;
    while ((result = fileXioDread(dir, &entry)) > 0)
    {
        // The name is the list's but for case and, on a card, the dots and spaces after it: it fits, as a card's name has
        // at most 31 bytes.
        size_t length = strlen(entry.name);
        const char *sub = folder[0] == '\0' ? setup_subfolder(device, first, last, entry.name) : NULL;
        if (sub != NULL && shown_count < FOLDERS_MAX && length < NAME_BYTES)
        {
            shown[shown_count].folder = sub;
            memcpy(shown[shown_count].name, entry.name, length + 1);
            shown_count++;
        }
        else if (sub != NULL)
        {
            setup->config_unparsed = 1;
        }

        for (const struct setup_file *file = first; file < last; file++)
        {
            if (strcmp(file->folder, folder) != 0 || !setup_name_is(device, entry.name, file->name))
            {
                continue;
            }

            // Not listed, so not writable; and what it might start needs a yes.
            if (count == MATCHES_MAX || length >= NAME_BYTES)
            {
                setup->config_unparsed = 1;
                continue;
            }

            matches[count].file = file;
            memcpy(matches[count].name, entry.name, length + 1);
            count++;
        }
    }

    // The folder is closed before any file in it is read: PFS has room for 4 open files.
    close_place(dir, note_card(path, NOTE_READ, result), setup);
    size_t length = strlen(path);
    const char *separator = length > 0 && path[length - 1] == '/' ? "" : "/";
    for (int i = 0; i < count; i++)
    {
        long read = 0;
        if (matches[i].file->role == SETUP_CONFIG)
        {
            char file_path[160];
            snprintf(file_path, sizeof(file_path), "%s%s%s", path, separator, matches[i].name);
            read = read_file(file_path);
        }

        setup_take(matches[i].file, device, matches[i].name, config_text, read, setup, &facts);
    }
}

// Looks for the files of [first, last), which share a partition (or a device): lists the root, then each
// subfolder the root listing showed. root is "mc0:/", "mass0:/", or "pfs0:/" for a mounted partition.
static void scan_volume(const char *root, int expected, enum guard_device device, const struct setup_file *first,
                        const struct setup_file *last, struct guard_setup *setup)
{
    shown_count = 0;
    list_place(root, expected, "", device, first, last, setup);
    // A listing shows a name once, so each subfolder is listed once (on a memory card, names in other cases
    // are other folders, and each is listed).
    for (int i = 0; i < shown_count; i++)
    {
        char path[96];
        snprintf(path, sizeof(path), "%s%s", root, shown[i].name);
        list_place(path, 1, shown[i].folder, device, first, last, setup);
    }
}

// The hard disk's list, a partition at a time: each one the disk has is mounted read-only at pfs0:,
// looked through, and unmounted. One that is there and doesn't mount is unreadable.
static void scan_disk(struct guard_setup *setup)
{
    size_t count;
    const struct setup_file *files = setup_files(GUARD_HDD, &count);
    unsigned present = list_partitions(files, count, setup);
    for (size_t i = 0; i < count;)
    {
        size_t end = i + 1;
        while (end < count && strcmp(files[i].partition, files[end].partition) == 0)
        {
            end++;
        }

        if ((present & (1u << i)) != 0)
        {
            int status = files_mount_partition(files[i].partition, 0);
            if (setup_place(1, status) == SETUP_UNREADABLE)
            {
                setup->config_unparsed = 1;
            }
            else
            {
                scan_volume("pfs0:/", 1, GUARD_HDD, &files[i], &files[end], setup);
            }

            files_close();
        }

        i = end;
    }
}

// A memory card or the stick: a root that doesn't open is no card or stick there.
static void scan_removable(enum guard_device device, const char *root, struct guard_setup *setup)
{
    size_t count;
    const struct setup_file *files = setup_files(device, &count);
    scan_volume(root, 0, device, files, files + count, setup);
}

static void detect(struct guard_setup *setup)
{
    memset(setup, 0, sizeof(*setup));
    memset(&facts, 0, sizeof(facts));
    memset(card_changed, 0, sizeof(card_changed));
    read_romver(facts.romver);
    memcpy(facts.console_id, console_id, sizeof(facts.console_id));
    facts.bay_started = bay_started;

    // libcdvd's sceCdReadConfig is the only reader of the hard-disk-boot flag, which Loadout Bay doesn't read yet, so the
    // flag is told as not known.
    facts.hdd_boot = -1;

    if (disk_ready())
    {
        // A mark whose APA area can't be read counts as APA-Jail, as it does for the install fence.
        unsigned long long apa_end;
        setup->apa_jail = jail_limit(&apa_end) != 0;
        struct jail_room room;
        if (setup_apa_limit(&facts.apa_limit, NULL) == 0 && facts.apa_limit != 0 && jail_walk(facts.apa_limit, &room) == 0)
        {
            facts.apa_past_limit = room.past;
        }

        scan_disk(setup);

        // OPL's partition as OPL finds it, even before OPL has made it; none when conf_hdd.cfg names a bad
        // one. Its free space is read with the partition mounted read-only, as everything here is.
        char partition[sizeof(setup->opl_partition)];
        u64 free_bytes = 0;
        if (files_opl_partition(partition) == 0)
        {
            memcpy(setup->opl_partition, partition, sizeof(partition));
            facts.opl_free = files_partition_space(partition, &free_bytes) == 0 ? free_bytes : 0;
        }

        files_close();
    }

    scan_removable(GUARD_MC0, "mc0:/", setup);
    scan_removable(GUARD_MC1, "mc1:/", setup);
    scan_removable(GUARD_MASS, "mass0:/", setup);
}

int setup_detect(struct guard_setup *setup, char *info, size_t info_size)
{
    if (!known)
    {
        if (install_busy())
        {
            return -EBUSY;
        }

        detect(&cache);
        setup_take_start(upgrade_start_path(), &facts);
        if (setup_format_info(&facts, &cache, cache_info, sizeof(cache_info)) < 0)
        {
            return -ENOSPC;
        }

        known = 1;
    }

    *setup = cache;
    size_t length = strlen(cache_info);
    if (length >= info_size)
    {
        return -ENOSPC;
    }

    memcpy(info, cache_info, length + 1);
    return 0;
}

void setup_forget(void)
{
    known = 0;
}

void setup_set_console(const char *id, unsigned int started)
{
    snprintf(console_id, sizeof(console_id), "%s", id);
    bay_started = started;
}

int setup_card_changed(int slot)
{
    return slot == 0 || slot == 1 ? card_changed[slot] : 0;
}

// --- Where new partitions must end ---

// The files in __system that show what starts the PS2 from the disk, by folder, as jail_fence weighs them.
static const struct
{
    const char *folder;
    const char *name;
    unsigned flag;
} system_files[] = {
    {"osd", "hosdsys.elf", JAIL_HDD_OSD},       {"osd100", "hosdsys.elf", JAIL_HDD_OSD},
    {"osd100", "OSDSYS_A.XLF", JAIL_HDD_OSD},   {"osdmenu", "hosdmenu.elf", JAIL_HOSDMENU},
    {"p2lboot", "osdboot.elf", JAIL_PSBBN},
};

// Whether the disk has a main partition of this name: 1, 0, or a negative errno when its list can't be read.
static int has_partition(const char *name)
{
    int dir = fileXioDopen("hdd0:");
    if (dir < 0)
    {
        return dir;
    }

    int found = 0;
    int result;
    iox_dirent_t entry;
    for (;;)
    {
        // An empty name reads as 0 too: the size tells it from the list's end (jail_walk).
        entry.stat.size = 0;
        result = fileXioDread(dir, &entry);
        if (result < 0 || entry.stat.size == 0)
        {
            break;
        }

        found |= (entry.stat.attr & APA_FLAG_SUB) == 0 && strcmp(entry.name, name) == 0;
    }

    fileXioDclose(dir);
    return result < 0 ? result : found;
}

// 1 when the file is a copy of HDD-OSD known to use a 48-bit driver, by its SHA-256; 0 for any other, and for one
// that can't be read.
static int hdd_osd_48bit(const char *path)
{
    int fd = fileXioOpen(path, FIO_O_RDONLY);
    if (fd < 0)
    {
        return 0;
    }

    struct sha256 sum;
    int count;
    sha256_start(&sum);
    while ((count = fileXioRead(fd, config_text, SETUP_CONFIG_MAX_BYTES)) > 0)
    {
        sha256_add(&sum, config_text, (size_t)count);
    }

    fileXioClose(fd);
    unsigned char hash[SHA256_BYTES];
    sha256_end(&sum, hash);
    return count == 0 && jail_hdd_osd_48bit(hash);
}

// Lists pfs0:/<name>, the folder of system_files named folder, and adds the flags of the files found in it, any case
// matching; an HDD-OSD file is left out when it is a known 48-bit copy and hashing is set. 0, or a negative errno when
// the folder can't be read.
static int read_system_folder(const char *folder, const char *name, int hashing, unsigned *found)
{
    char path[64];
    snprintf(path, sizeof(path), "pfs0:/%.*s", NAME_BYTES - 1, name);
    int dir = fileXioDopen(path);
    if (dir < 0)
    {
        return dir;
    }

    // The names first, then the files: PFS has room for 4 open files.
    char names[COUNT(system_files)][NAME_BYTES];
    unsigned flags[COUNT(system_files)];
    int count = 0;
    int result;
    iox_dirent_t entry;
    while ((result = fileXioDread(dir, &entry)) > 0)
    {
        for (size_t i = 0; i < COUNT(system_files) && count < (int)COUNT(system_files); i++)
        {
            if (strcmp(system_files[i].folder, folder) == 0 && strcasecmp(system_files[i].name, entry.name) == 0)
            {
                memcpy(names[count], entry.name, strlen(system_files[i].name) + 1);
                flags[count++] = system_files[i].flag;
            }
        }
    }

    fileXioDclose(dir);
    for (int i = 0; i < count; i++)
    {
        char file[sizeof(path) + sizeof(names) + 1];
        snprintf(file, sizeof(file), "%s/%s", path, names[i]);
        if (!(flags[i] == JAIL_HDD_OSD && hashing && hdd_osd_48bit(file)))
        {
            *found |= flags[i];
        }
    }

    return result < 0 ? result : 0;
}

// The JAIL_ flags of what __system holds, read only; JAIL_SYSTEM_UNREAD when it is there and can't be read. Its root
// is listed and the folders of system_files it shows are read, in any case, as setup_detect finds its markers. HDD-OSD's
// files are hashed only where it decides: no PSBBN, and not an APA-Jail disk with HOSDMenu.
static unsigned read_system(int jail)
{
    int present = has_partition("__system");
    if (present <= 0)
    {
        return present < 0 ? JAIL_SYSTEM_UNREAD : 0;
    }

    if (files_mount_partition("__system", 0) < 0)
    {
        files_close();
        return JAIL_SYSTEM_UNREAD;
    }

    // The folders in the order that decides the hashing: HOSDMenu's and PSBBN's before HDD-OSD's.
    static const char *const folders[] = {"osdmenu", "p2lboot", "osd", "osd100"};
    char names[COUNT(folders)][NAME_BYTES];
    int shows[COUNT(folders)] = {0};
    unsigned found = 0;
    int dir = fileXioDopen("pfs0:/");
    int result = dir;
    iox_dirent_t entry;
    while (dir >= 0 && (result = fileXioDread(dir, &entry)) > 0)
    {
        for (size_t i = 0; i < COUNT(folders); i++)
        {
            if (!shows[i] && strcasecmp(entry.name, folders[i]) == 0)
            {
                memcpy(names[i], entry.name, strlen(folders[i]) + 1);
                shows[i] = 1;
            }
        }
    }

    if (dir >= 0)
    {
        fileXioDclose(dir);
    }

    for (size_t i = 0; result >= 0 && i < COUNT(folders); i++)
    {
        int hashing = (found & JAIL_PSBBN) == 0 && !(jail && (found & JAIL_HOSDMENU) != 0);
        if (shows[i] && read_system_folder(folders[i], names[i], hashing, &found) < 0)
        {
            found |= JAIL_SYSTEM_UNREAD;
        }
    }

    files_close();
    return result < 0 ? found | JAIL_SYSTEM_UNREAD : found;
}

int setup_apa_limit(unsigned long long *limit, int *jail)
{
    int ignored;
    jail = jail != NULL ? jail : &ignored;
    *limit = limit_found;
    *jail = limit_jail;
    if (limit_known || install_busy())
    {
        return 0;
    }

    *limit = 0;
    *jail = 0;
    if (!disk_ready())
    {
        return 0;
    }

    unsigned long long jail_end;
    int status = jail_limit(&jail_end);
    if (status < 0)
    {
        return status == -EINVAL ? -EFBIG : status;
    }

    // A limit at or past the disk's end is none; a size that can't be read keeps it, and it is looked for again.
    unsigned found = read_system(status);
    u64 total = 0, free_sectors;
    int sized = disk_space(&total, &free_sectors) == 0;
    *limit = jail_fence(jail_end, found, sized ? (unsigned long long)total : 0);
    *jail = status;
    limit_found = *limit;
    limit_jail = status;
    limit_known = (found & JAIL_SYSTEM_UNREAD) == 0 && sized;
    return 0;
}

#endif
