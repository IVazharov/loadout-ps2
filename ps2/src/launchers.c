// Launcher config parsing. See launchers.h.

#include "launchers.h"

#include "config.h"

#include <errno.h>
#include <stdio.h>
#include <string.h>
#include <strings.h>

#define LINE_MAX_BYTES 512

// Printable ASCII, tabs and line ends; BEL, as OSDSYS's text formatting codes start with it (FreeMcBoot's and Free
// HDBoot's default cursors and menu delimiters) and the launchers' CNF reader keeps it in a value; and bytes from
// 0x80, an item's name in another language (Latin-1 or UTF-8), which a path can't hold (guard_char_ok), so a path
// with one still makes the file unparsed, but a stick path in code page 869 (add_value). Any other byte (NUL, the other
// control bytes, 0x7f) is a file the parser doesn't read.
static int text_ok(const char *text, size_t length)
{
    for (size_t i = 0; i < length; i++)
    {
        unsigned char c = (unsigned char)text[i];
        if (!((c >= 0x20 && c != 0x7f) || c == '\t' || c == '\r' || c == '\n' || c == '\a'))
            return 0;
    }
    return 1;
}

// text has at least length bytes and is not NUL-terminated: never read past length.
static int starts_n(const char *text, size_t length, const char *prefix)
{
    size_t prefix_length = strlen(prefix);
    return length >= prefix_length && strncasecmp(text, prefix, prefix_length) == 0;
}

// A value that names a file on a device the guard covers, or that the guard must judge ($..., pfs0:).
// Anything else (rom0:, OSDSYS, FASTBOOT, numbers, names) is a plain setting or no file at all: a word a launcher
// doesn't know it tries as a file and skips (FreeMcBoot 1.8's file_exists, OSDMenu's -ENODEV, PS2BBL's exist()),
// and with no device it names none Loadout Bay changes.
static int launch_like_n(const char *value, size_t length)
{
    static const char *const prefixes[] = {"hdd0:", "mc?:", "mc0:", "mc1:", "pfs0:", "$"};
    // the USB stick in any form guard_from_launcher reads, or another USB device: mass or usb, one character or
    // none, then ':'
    size_t usb = starts_n(value, length, "mass") ? 4 : starts_n(value, length, "usb") ? 3 : 0;
    if (usb > 0 && ((length > usb && value[usb] == ':') || (length > usb + 1 && value[usb + 1] == ':')))
        return 1;
    for (size_t i = 0; i < sizeof(prefixes) / sizeof(prefixes[0]); i++)
        if (starts_n(value, length, prefixes[i]))
            return 1;
    return 0;
}

// Adds path to list, which holds up to capacity, once (names in any case are the same) and returns its index, or
// -EINVAL when the list is full.
static int add_path(struct guard_path *list, int *count, int capacity, const struct guard_path *path)
{
    for (int i = 0; i < *count; i++)
        if (list[i].device == path->device && strcasecmp(list[i].partition, path->partition) == 0 &&
            strcasecmp(list[i].inner, path->inner) == 0)
            return i;
    if (*count >= capacity)
        return -EINVAL;
    list[*count] = *path;
    return (*count)++;
}

// Adds the file value names to list, both cards' for mc?, and marks each in named when it isn't NULL. A file in a
// place the guard never lets change isn't listed, as nothing changes it anyway, and there a '?' a launcher fills in
// (FreeMcBoot's B?DATA-SYSTEM) stands for any file; elsewhere such a file could be any, so it is unparsed.
static int add_value(const char *value, struct guard_path *list, int *count, int capacity, unsigned char *named)
{
    struct guard_path path;
    int both_cards = 0;
    int wild = 0;
    int result;
    if (value[0] == '\0')
        return 0; // an empty slot
    // Bytes from 0x80 that aren't UTF-8: a stick path in code page 869, which the launchers' stick driver (ps2sdk's) reads
    // and other tools write. Loadout Bay's stick driver names that place in UTF-8, so it is read converted, and keeps its
    // class. UTF-8, which the launchers' driver would read as other letters, and another device's path stay unparsed.
    if (!config_utf8_ok(value))
    {
        char converted[GUARD_PATH_MAX + 1];
        if (config_cp869_utf8(value, converted, sizeof(converted)) != 1)
            return -EINVAL;
        result = guard_from_launcher_utf8(converted, &path, &both_cards, &wild);
    }
    else
        result = guard_from_launcher(value, &path, &both_cards, &wild);
    if (result == -ENOENT)
        return 0;
    if (result != 0)
        return -EINVAL;
    for (int card = 0; card <= both_cards; card++)
    {
        int at;
        if (card == 1)
            path.device = GUARD_MC1;
        if (guard_never_place(&path))
            continue;
        if (wild)
            return -EINVAL;
        at = add_path(list, count, capacity, &path);
        if (at < 0)
            return -EINVAL;
        if (named)
            named[at] = 1;
    }
    return 0;
}

// Skips what comes before a line's key: spaces and tabs, and BELs, which the launchers' CNF reader skips there too (OSDSYS's
// text formatting codes start with one, so a file edited around them may hold one before a key). A BEL before
// LOAD_IRX_E1 still names a driver.
static void skip_to_key(const char **line, size_t *length)
{
    while (*length > 0 && (**line == ' ' || **line == '\t' || **line == '\a'))
    {
        (*line)++;
        (*length)--;
    }
}

// Trims spaces, tabs and CRs from both ends of [begin, end) and copies the result into out.
static int trimmed(const char *begin, const char *end, char *out, size_t size)
{
    while (begin < end && (*begin == ' ' || *begin == '\t' || *begin == '\r'))
        begin++;
    while (end > begin && (end[-1] == ' ' || end[-1] == '\t' || end[-1] == '\r'))
        end--;
    if ((size_t)(end - begin) >= size)
        return -EINVAL;
    memcpy(out, begin, (size_t)(end - begin));
    out[end - begin] = '\0';
    return 0;
}

// The boot key an OSDMenu MBR argument key belongs to: boot_<button>_arg or boot_<button>_arg<n> gives
// boot_<button> in out (size bytes). 1, or 0 for any other key.
static int boot_argument(const char *key, char *out, size_t size)
{
    size_t length = strlen(key);
    while (length > 0 && key[length - 1] >= '0' && key[length - 1] <= '9')
        length--;
    if (strncasecmp(key, "boot_", 5) != 0 || length < 9 || strncasecmp(key + length - 4, "_arg", 4) != 0 ||
        length - 4 >= size)
        return 0;
    memcpy(out, key, length - 4);
    out[length - 4] = '\0';
    return 1;
}

// 1 when the text sets boot_key, in any case, and every value it gives it is OSDMenu MBR's start of PSBBN ($PSBBN),
// which runs from __system: then the pfs0: of its arguments is __system (PSBBN Definitive passes PS2 Linux's kernel
// so). 0 otherwise, and when a line can't be read. HDD-OSD's start ($HOSDSYS) isn't counted until OSDMenu MBR's source
// shows its pfs0: is __system too, so its pfs0: arguments leave the settings unparsed.
static int boot_starts_system(const char *text, size_t length, const char *boot_key)
{
    int starts = 0;
    size_t at = 0;
    while (at < length)
    {
        const char *line = text + at;
        size_t line_length = 0;
        const char *equals;
        char key[LINE_MAX_BYTES], value[LINE_MAX_BYTES];
        while (at + line_length < length && line[line_length] != '\n' && line[line_length] != '\r')
            line_length++;
        at += line_length + 1;
        skip_to_key(&line, &line_length);
        equals = memchr(line, '=', line_length);
        if (!equals)
            continue;
        if (trimmed(line, equals, key, sizeof(key)) != 0 || trimmed(equals + 1, line + line_length, value, sizeof(value)) != 0)
            return 0;
        if (strcasecmp(key, boot_key) != 0)
            continue;
        if (strcasecmp(value, "$PSBBN") != 0)
            return 0;
        starts++;
    }
    return starts > 0;
}

// One key = value pair of the text. Every key whose value names a file we cover is a launch target (Confirm),
// whatever its name, an argument too, as a loader may start the file it names; LOAD_IRX_E* keys are drivers (Never).
// An OSDMenu MBR argument on pfs0: is a file in the partition its boot path mounts, known only for PSBBN's own start:
// __system (PSBBN Definitive passes PS2 Linux's kernel so, pfs0:/p2lboot/ps2-linux-ntsc).
static int handle_pair(const char *key, const char *value, struct guard_setup *setup, unsigned char *named,
                       const char *text, size_t length)
{
    char boot_key[LINE_MAX_BYTES];
    if (strncasecmp(key, "LOAD_IRX_E", 10) == 0)
        return add_value(value, setup->never, &setup->never_count, GUARD_DRIVER_MAX, NULL);
    // no launcher runs a menu name: FreeMcBoot uses it as the label and OSDMenu gives only $! a meaning there, so
    // "USB: OPL" or "mc0: Saves" is text
    if (strncasecmp(key, "name_OSDSYS_ITEM_", 17) == 0)
        return 0;
    if (strncasecmp(value, "pfs0:", 5) == 0 && boot_argument(key, boot_key, sizeof(boot_key)) &&
        boot_starts_system(text, length, boot_key))
    {
        char system[LINE_MAX_BYTES + 32];
        snprintf(system, sizeof(system), "hdd0:__system:pfs:%s", value + 5);
        return add_value(system, setup->confirm, &setup->confirm_count, GUARD_LIST_MAX, named);
    }
    if (launch_like_n(value, strlen(value)))
        return add_value(value, setup->confirm, &setup->confirm_count, GUARD_LIST_MAX, named);
    return 0; // a plain setting (SKIP_PS2LOGO = 0, name_OSDSYS_ITEM_1 = OPL, rom0:..., $... was caught above)
}

static int parse_lines(const char *text, size_t length, struct guard_setup *setup, unsigned char *named)
{
    int pairs = 0;
    size_t at = 0;
    while (at < length)
    {
        // a line ends at LF or CR (CRLF is a line and an empty one)
        const char *line = text + at;
        size_t line_length = 0;
        const char *equals;
        char key[LINE_MAX_BYTES], value[LINE_MAX_BYTES];
        while (at + line_length < length && line[line_length] != '\n' && line[line_length] != '\r')
            line_length++;
        at += line_length + 1;

        skip_to_key(&line, &line_length);
        if (line_length == 0 || *line == '#' || *line == ';')
            continue;
        equals = memchr(line, '=', line_length);
        if (!equals)
            continue;
        pairs++;
        if (trimmed(line, equals, key, sizeof(key)) != 0 ||
            trimmed(equals + 1, line + line_length, value, sizeof(value)) != 0)
        {
            // too long to read as a path: matters only if it is a driver or could name a file
            const char *v = equals + 1;
            size_t v_length = (size_t)(line + line_length - v);
            while (v_length > 0 && (*v == ' ' || *v == '\t'))
            {
                v++;
                v_length--;
            }
            if (starts_n(line, (size_t)(equals - line), "LOAD_IRX_E") || launch_like_n(v, v_length))
                return -EINVAL;
            continue;
        }
        if (handle_pair(key, value, setup, named, text, length) != 0)
            return -EINVAL;
    }
    return pairs > 0 ? 0 : -EINVAL;
}

int launchers_parse(enum launcher_kind kind, const char *text, size_t length, struct guard_setup *setup,
                    unsigned char *named)
{
    // FunTuna's launcher is FreeMcBoot 1.8's with its own file names (Funtuna-Fork's FreeMcBoot/launcher2.c), so
    // every kind is read by the same rules.
    if ((kind != LAUNCHER_FMCB && kind != LAUNCHER_PS2BBL && kind != LAUNCHER_FUNTUNA) || !text ||
        !text_ok(text, length) || parse_lines(text, length, setup, named) != 0)
    {
        setup->config_unparsed = 1;
        return -EINVAL;
    }
    return 0;
}
