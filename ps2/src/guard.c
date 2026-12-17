// The never-brick guard's path model and classes. See guard.h.

#include "guard.h"

#include <errno.h>
#include <stdio.h>
#include <string.h>
#include <strings.h>

#define SEGMENT_MAX 64
#define PARTITION_MAX 32

static void set_reason(char *reason, size_t size, const char *text)
{
    if (reason && size > 0)
    {
        strncpy(reason, text, size - 1);
        reason[size - 1] = '\0';
    }
}

// Segments are letters, digits, space and _ . - + ( ), the characters a PS2 file name needs.
int guard_char_ok(char c)
{
    if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))
        return 1;
    return c == ' ' || c == '_' || c == '.' || c == '-' || c == '+' || c == '(' || c == ')';
}

// What a FAT long name may hold beside those: any printable character but \ / : * ? " < > |, and but ~, as a FAT
// short name's ~<n> on the stick stands for a long name (OPNPS2~1.ELF for "OPNPS2LD 1.2.ELF"), another file than the
// one it spells. A launcher's settings may name such a file, though Loadout Bay never writes one (FunTuna's own
// settings name mc?:/BOOT/POWEROFF,ELF).
static int fat_char_ok(char c)
{
    return guard_char_ok(c) || (c > 0x20 && c < 0x7f && strchr("\\/:*?\"<>|~", c) == NULL);
}

// A name of nothing but dots and spaces: "." and "..", the folder itself and the one above it, and any other, which would
// be one of those, or no name, if a memory card's driver dropped the dots and spaces a name ends in.
static int dots_and_spaces(const char *name, size_t length)
{
    for (size_t i = 0; i < length; i++)
        if (name[i] != '.' && name[i] != ' ')
            return 0;
    return 1;
}

size_t guard_bare_length(const char *name, size_t length)
{
    size_t bare = length;
    while (bare > 0 && (name[bare - 1] == '.' || name[bare - 1] == ' '))
        bare--;
    return bare > 0 ? bare : length;
}

// A segment of those characters, or of a FAT long name's when fat is set; when wild isn't NULL, one that may also
// hold '?', a character a launcher fills in, which sets *wild. On a memory card (card) it may end in a dot or a space.
static int segment_wild_ok(const char *s, size_t length, int *wild, int fat, int card)
{
    if (length == 0 || length > SEGMENT_MAX)
        return 0;
    // FatFs drops a name's trailing dots and spaces, so "RESCUE.ELF." would make RESCUE.ELF. "." and ".." end so too. A
    // memory card's driver keeps them, so there only a name of nothing else is refused, as guard_decode refuses it.
    if (card ? dots_and_spaces(s, length) : s[length - 1] == '.' || s[length - 1] == ' ')
        return 0;
    for (size_t i = 0; i < length; i++)
    {
        if (wild && s[i] == '?')
            *wild = 1;
        else if (!(fat ? fat_char_ok(s[i]) : guard_char_ok(s[i])))
            return 0;
    }
    return 1;
}

static int segment_ok(const char *s, size_t length)
{
    return segment_wild_ok(s, length, NULL, 0, 0);
}

int guard_name_ok(const char *name)
{
    return name != NULL && segment_ok(name, strnlen(name, SEGMENT_MAX + 1));
}

// Reads the device prefix; returns the text after it, or NULL. The device case doesn't matter.
static const char *take_device(const char *text, enum guard_device *device)
{
    static const struct
    {
        const char *prefix;
        enum guard_device device;
    } devices[] = {{"hdd0:", GUARD_HDD}, {"mc0:", GUARD_MC0}, {"mc1:", GUARD_MC1}, {"mass0:", GUARD_MASS}};
    for (size_t i = 0; i < sizeof(devices) / sizeof(devices[0]); i++)
    {
        size_t length = strlen(devices[i].prefix);
        if (strncasecmp(text, devices[i].prefix, length) == 0)
        {
            *device = devices[i].device;
            return text + length;
        }
    }
    return NULL;
}

// Copies the segments of rest into inner, joined by one '/', skipping empty ones; '?' too when wild isn't NULL, a FAT
// long name's characters when fat is set, and names ending in a dot or a space on a memory card (card).
static int parse_inner(const char *rest, char *inner, int *wild, int fat, int card)
{
    size_t used = 0;
    while (*rest)
    {
        const char *end = strchr(rest, '/');
        size_t length = end ? (size_t)(end - rest) : strlen(rest);
        if (length > 0)
        {
            if (!segment_wild_ok(rest, length, wild, fat, card))
                return -EINVAL;
            if (used > 0)
                inner[used++] = '/';
            memcpy(inner + used, rest, length);
            used += length;
        }
        if (!end)
            break;
        rest = end + 1;
    }
    inner[used] = '\0';
    return 0;
}

int guard_parse(const char *text, struct guard_path *out)
{
    enum guard_device device;
    const char *rest;
    struct guard_path path;

    if (!text || strlen(text) > GUARD_PATH_MAX)
        return -EINVAL;
    rest = take_device(text, &device);
    if (!rest)
        return -EINVAL;

    memset(&path, 0, sizeof(path));
    path.device = device;
    if (device == GUARD_HDD)
    {
        const char *slash = strchr(rest, '/');
        size_t length = slash ? (size_t)(slash - rest) : strlen(rest);
        if (!segment_ok(rest, length) || length > PARTITION_MAX)
            return -EINVAL;
        memcpy(path.partition, rest, length);
        rest = slash ? slash + 1 : rest + length;
    }
    else
    {
        if (rest[0] != '/')
            return -EINVAL;
        rest++;
    }
    if (parse_inner(rest, path.inner, NULL, 0, 0) != 0)
        return -EINVAL;
    *out = path;
    return 0;
}

int guard_format(const struct guard_path *path, char *text, size_t size)
{
    static const char *const names[] = {"hdd0:", "mc0:", "mc1:", "mass0:"};
    int written;

    if (path->device == GUARD_HDD)
        written = snprintf(text, size, "%s%s%s%s", names[path->device], path->partition, path->inner[0] ? "/" : "",
                           path->inner);
    else
        written = snprintf(text, size, "%s/%s", names[path->device], path->inner);
    return (written < 0 || (size_t)written >= size) ? -ENOSPC : 0;
}

// --- Existing names: the wire form, and the forms the guard judges them in ---

// The longest name an existing path may hold: PFS's own limit.
#define NAME_MAX_BYTES 255

static int hex_value(char c)
{
    if (c >= '0' && c <= '9')
        return c - '0';
    if (c >= 'A' && c <= 'F')
        return c - 'A' + 10;
    if (c >= 'a' && c <= 'f')
        return c - 'a' + 10;
    return -1;
}

static int on_card_device(enum guard_device device)
{
    return device == GUARD_MC0 || device == GUARD_MC1;
}

// What a memory card's and the USB stick's drivers read as a pattern or refuse in a name. A ':' inside a name is the
// stick's FAT's to refuse; a memory card's driver keeps it, as games make such files (the device's own ':' is before the
// name, and the driver finds the device by the path's first ':').
static int device_refuses(enum guard_device device, unsigned char c)
{
    return device != GUARD_HDD && (c < 0x20 || strchr("?*\"<>|\\", c) != NULL || (c == ':' && !on_card_device(device)));
}

// Decodes the length bytes of one name at s into out, which has room for size bytes and a NUL: 0 with *used, and
// *escaped set when the name carries an escape; or -EINVAL.
static int decode_name(enum guard_device device, const char *s, size_t length, char *out, size_t size, size_t *used,
                       int *escaped)
{
    size_t n = 0;

    *escaped = 0;
    for (size_t i = 0; i < length; i++)
    {
        unsigned char c = (unsigned char)s[i];
        if (c == '%')
        {
            int high = i + 2 < length ? hex_value(s[i + 1]) : -1;
            int low = i + 2 < length ? hex_value(s[i + 2]) : -1;
            if (high < 0 || low < 0)
                return -EINVAL;
            c = (unsigned char)(high << 4 | low);
            i += 2;
            *escaped = 1;
            // A NUL would end the name, and a '/' would make two of it.
            if (c == '\0' || c == '/')
                return -EINVAL;
        }
        else if (!guard_char_ok((char)c))
            return -EINVAL; // the wire form escapes every other byte
        if (device_refuses(device, c) || n >= size)
            return -EINVAL;
        out[n++] = (char)c;
    }
    // FatFs drops a name's trailing dots and spaces, so "RESCUE.ELF." would be RESCUE.ELF; "." and ".." end so too. A
    // memory card's driver keeps them, as GTA III's saves have such names: only a name of nothing else is refused there.
    if (n == 0 || (on_card_device(device) ? dots_and_spaces(out, n) : out[n - 1] == '.' || out[n - 1] == ' '))
        return -EINVAL;
    out[n] = '\0';
    *used = n;
    return 0;
}

int guard_decode(const char *text, struct guard_path *out, int *last_escaped)
{
    enum guard_device device;
    const char *rest;
    struct guard_path path;
    size_t used = 0;
    int escaped = 0;

    if (last_escaped)
        *last_escaped = 0;
    if (!text || strlen(text) > GUARD_PATH_MAX)
        return -EINVAL;
    rest = take_device(text, &device);
    if (!rest)
        return -EINVAL;

    memset(&path, 0, sizeof(path));
    path.device = device;
    if (device == GUARD_HDD)
    {
        size_t length = strcspn(rest, "/");
        if (decode_name(device, rest, length, path.partition, PARTITION_MAX, &used, &escaped) != 0)
            return -EINVAL;
        // The disk's driver reads a ',' in a partition's name as the start of its password: another partition's name.
        if (strchr(path.partition, ','))
            return -EINVAL;
        rest += length;
    }
    else if (*rest++ != '/')
        return -EINVAL;

    // The names of inner, empty ones (//, a trailing /) skipped; escaped ends as the last one's.
    used = 0;
    escaped = 0;
    while (*rest)
    {
        size_t length = strcspn(rest, "/");
        if (length > 0)
        {
            size_t name = 0;
            size_t room;
            if (used > 0)
                path.inner[used++] = '/';
            room = GUARD_PATH_MAX - used < NAME_MAX_BYTES ? GUARD_PATH_MAX - used : NAME_MAX_BYTES;
            if (decode_name(device, rest, length, path.inner + used, room, &name, &escaped) != 0)
                return -EINVAL;
            used += name;
        }
        rest += length;
        if (*rest == '/')
            rest++;
    }
    if (last_escaped)
        *last_escaped = escaped;
    *out = path;
    return 0;
}

// The forms guard_forms makes of a name: its bytes; '_' for each byte a name can't have; '?' for each such character; its
// bytes without the dots and spaces it ends in.
enum form
{
    FORM_BYTES,
    FORM_UNDERSCORE,
    FORM_WILD,
    FORM_BARE
};

// The length of the UTF-8 sequence that starts at s, which has left bytes, or 1 for a byte that doesn't start one.
static size_t utf8_length(const unsigned char *s, size_t left)
{
    size_t length = 1;
    if (s[0] >= 0xC2 && s[0] <= 0xDF)
        length = 2;
    else if (s[0] >= 0xE0 && s[0] <= 0xEF)
        length = 3;
    else if (s[0] >= 0xF0 && s[0] <= 0xF4)
        length = 4;
    if (length > left)
        return 1;
    for (size_t i = 1; i < length; i++)
        if (s[i] < 0x80 || s[i] > 0xBF)
            return 1;
    return length;
}

// Appends the name of length bytes at s, in form, to out at *used, after a '/' when *used isn't 0; out has room for
// size bytes and a NUL. The judged forms keep a name's last SEGMENT_MAX characters, which hold its extension, and
// one that ends in a dot or a space, which a path can't, ends in its odd character. 0 or -ENAMETOOLONG.
static int form_name(const char *s, size_t length, enum form form, char *out, size_t size, size_t *used)
{
    char name[NAME_MAX_BYTES];
    size_t n = 0;
    size_t start = 0;
    size_t separator = *used > 0 ? 1 : 0;
    int as_bytes = form == FORM_BYTES || form == FORM_BARE;

    if (form == FORM_BARE)
        length = guard_bare_length(s, length);

    for (size_t i = 0; i < length; n++)
    {
        size_t take = 1;
        if (n >= sizeof(name))
            return -ENAMETOOLONG;
        name[n] = s[i];
        if (!as_bytes && !guard_char_ok(s[i]))
        {
            name[n] = form == FORM_WILD ? '?' : '_';
            if (form == FORM_WILD)
                take = utf8_length((const unsigned char *)s + i, length - i);
        }
        i += take;
    }
    if (!as_bytes)
    {
        if (n > SEGMENT_MAX)
            start = n - SEGMENT_MAX;
        if (name[n - 1] == '.' || name[n - 1] == ' ')
            name[n - 1] = form == FORM_WILD ? '?' : '_';
    }
    if (*used + separator + (n - start) > size)
        return -ENAMETOOLONG;
    if (separator)
        out[(*used)++] = '/';
    memcpy(out + *used, name + start, n - start);
    *used += n - start;
    out[*used] = '\0';
    return 0;
}

// One of text's forms into out: 0, -EINVAL for a text with no device or partition, or -ENAMETOOLONG.
static int make_form(const char *text, enum form form, struct guard_path *out)
{
    enum guard_device device;
    const char *rest = take_device(text, &device);
    char whole[GUARD_PATH_MAX + 1];
    size_t used = 0;

    if (!rest)
        return -EINVAL;
    memset(out, 0, sizeof(*out));
    out->device = device;
    out->wild = form == FORM_WILD;
    if (device == GUARD_HDD)
    {
        size_t length = strcspn(rest, "/");
        if (length == 0 || form_name(rest, length, form, out->partition, PARTITION_MAX, &used) != 0)
            return -EINVAL;
        rest += length;
    }
    else if (*rest++ != '/')
        return -EINVAL;

    used = 0;
    while (*rest)
    {
        size_t length = strcspn(rest, "/");
        if (length > 0 && form_name(rest, length, form, out->inner, GUARD_PATH_MAX, &used) != 0)
            return -ENAMETOOLONG;
        rest += length;
        if (*rest == '/')
            rest++;
    }
    // The whole text is at most GUARD_PATH_MAX bytes, as guard_parse takes it.
    return guard_format(out, whole, sizeof(whole)) == 0 ? 0 : -ENAMETOOLONG;
}

int guard_forms(const char *text, struct guard_path forms[GUARD_FORMS])
{
    int count = 0;
    int status;

    if (!text)
        return -EINVAL;
    if (guard_parse(text, &forms[0]) == 0)
        return 1;
    if (make_form(text, FORM_BYTES, &forms[count]) == 0)
        count++;
    status = make_form(text, FORM_UNDERSCORE, &forms[count]);
    if (status < 0)
        return status;
    count++;
    if (forms[count - 1].device == GUARD_MASS && make_form(text, FORM_WILD, &forms[count]) == 0)
        count++;
    // A card's driver compares a name's bytes, so a protected name with dots or spaces after it is another one; it is
    // judged as the protected one too, whatever the console's own driver makes of it.
    if (on_card_device(forms[count - 1].device) && make_form(text, FORM_BARE, &forms[count]) == 0
        && strcmp(forms[count].inner, forms[0].inner) != 0)
        count++;
    return count;
}

// --- Matching ---

// All of a text, for text_matches.
#define WHOLE ((size_t)-1)

// The rules match names in any case, as strcasecmp does.
static char fold(char c)
{
    return c >= 'A' && c <= 'Z' ? (char)(c - 'A' + 'a') : c;
}

// Whether the first n characters of a path's text (all of it with WHOLE) are a rule's, in any case. In a wild form a
// '?' of the path's stands for any one character of a name: not a '/', and not none.
static int text_matches(const char *text, const char *rule, size_t n, int wild)
{
    for (size_t i = 0; i < n; i++)
    {
        int same = wild && text[i] == '?' ? rule[i] != '\0' && rule[i] != '/' : fold(text[i]) == fold(rule[i]);
        if (!same)
            return 0;
        if (text[i] == '\0')
            return 1;
    }
    return 1;
}

int guard_same_place(const struct guard_path *rule, const struct guard_path *path, const char *suffix)
{
    size_t length = strlen(path->inner);

    if (rule->device != path->device || strcasecmp(rule->partition, path->partition) != 0)
        return 0;
    if (!suffix)
        return text_matches(path->inner, rule->inner, WHOLE, path->wild);
    return text_matches(path->inner, rule->inner, length, path->wild) && strcasecmp(rule->inner + length, suffix) == 0;
}

static int listed(const struct guard_path *list, int count, const struct guard_path *path)
{
    for (int i = 0; i < count; i++)
        if (guard_same_place(&list[i], path, NULL))
            return 1;
    return 0;
}

// prefix names a folder (or file) inside inner, at a segment boundary: "APPS/X" covers "APPS/X/y" but not "APPS/X2".
static int inner_under(const char *inner, const char *prefix)
{
    size_t length = strlen(prefix);
    return strncasecmp(inner, prefix, length) == 0 && (inner[length] == '\0' || inner[length] == '/');
}

// place lies strictly inside the folder folder, the path judged (wild in a form for the USB stick).
static int inside(const struct guard_path *folder, const struct guard_path *place)
{
    size_t length = strlen(folder->inner);

    if (folder->device != place->device || strcasecmp(folder->partition, place->partition) != 0)
        return 0;
    if (text_matches(folder->inner, place->inner, WHOLE, folder->wild))
        return 0;
    // At a segment boundary: "APPS/X" holds "APPS/X/y" but not "APPS/X2".
    return length == 0 || (text_matches(folder->inner, place->inner, length, folder->wild) &&
                           (place->inner[length] == '\0' || place->inner[length] == '/'));
}

static int partition_is(const struct guard_path *path, const char *name)
{
    return strcasecmp(path->partition, name) == 0;
}

static int partition_starts(const struct guard_path *path, const char *prefix)
{
    return strncasecmp(path->partition, prefix, strlen(prefix)) == 0;
}

// The first segment of inner equals pattern, where '?' matches any one character.
static int first_segment_is(const char *inner, const char *pattern)
{
    size_t i = 0;
    for (; pattern[i]; i++)
        if (inner[i] == '\0' || inner[i] == '/' || (pattern[i] != '?' && (inner[i] | 0x20) != (pattern[i] | 0x20)))
            return 0;
    return inner[i] == '\0' || inner[i] == '/';
}

// name is a path's text, wild in a form for the USB stick.
static int has_extension(const char *name, const char *extension, int wild)
{
    size_t length = strlen(name);
    size_t ext = strlen(extension);
    return length >= ext && text_matches(name + length - ext, extension, WHOLE, wild);
}

// --- The Never rules, by device ---

// Returns the reason when a write to the hard-disk path would break a boot chain, else NULL.
static const char *hdd_never(const struct guard_path *path)
{
    if (partition_is(path, "__mbr"))
        return "The PS2 can start from the disk's boot sector, and nothing may change it.";
    if (partition_is(path, "__system") || partition_is(path, "__sysconf"))
        return "The PS2 starts from these files, and changing them can stop it from starting.";
    if (partition_is(path, "__net") || partition_is(path, "__contents"))
        return "The PS2's own system keeps its data here.";
    if (partition_starts(path, "__linux.") || partition_starts(path, "__.POPS"))
        return "Another system lives here, and Loadout leaves it alone.";
    if (partition_starts(path, "PP."))
        return "This is a game's partition, and Loadout only changes games through the games page.";
    return NULL;
}

static int is_card(const struct guard_path *path)
{
    return path->device == GUARD_MC0 || path->device == GUARD_MC1;
}

// A card that holds a FreeMcBoot multi-install: its files share their data with the other copies.
static int on_multi_install_card(const struct guard_setup *setup, const struct guard_path *path)
{
    return is_card(path) && setup->card_multi_install[path->device == GUARD_MC1];
}

// The first segment of inner starts with prefix, where '?' matches any one character of it.
static int first_segment_starts(const char *inner, const char *prefix)
{
    for (size_t i = 0; prefix[i]; i++)
        if (inner[i] == '\0' || inner[i] == '/' || (prefix[i] != '?' && (inner[i] | 0x20) != (prefix[i] | 0x20)))
            return 0;
    return 1;
}

// FreeMcBoot's folders on a multi-install card, whole: each region's B?EXEC-* (its system update, DVD player and any
// other), B?DATA-SYSTEM, and the folders its installer writes, SYS-CONF, BOOT and APPS.
static int multi_install_folder(const char *inner)
{
    static const char *const folders[] = {"B?DATA-SYSTEM", "SYS-CONF", "BOOT", "APPS"};

    if (first_segment_starts(inner, "B?EXEC-"))
        return 1;
    for (size_t i = 0; i < sizeof(folders) / sizeof(folders[0]); i++)
        if (first_segment_is(inner, folders[i]))
            return 1;
    return 0;
}

// The multi-install rule's reasons. The folders' (the spec's own words) and OPL's read right alone and with the tail
// Loadout puts after a lock's reason (", so Loadout never changes, moves or deletes it.").
#define MULTI_FOLDERS_REASON "FreeMcBoot's installer put this folder on the card for several PS2 models."
#define MULTI_ROOT_REASON                                                                                              \
    "FreeMcBoot is set up on this memory card for several PS2 models, so Loadout changes only the saves on it."
#define MULTI_OPL_FILE_REASON "OPL keeps its settings in this file, on a card set up for several PS2 models."
#define MULTI_OPL_FOLDER_REASON "OPL keeps its settings in this folder, on a card set up for several PS2 models."

// The research report's list (section 5), the part that holds whatever else is found: the folders the BIOS and the
// icon exploits start from, FreeMcBoot's drivers and records, OSDMenu's own OSDSYS and PS2BBL's drivers.
static const char *card_fixed_never(const struct guard_path *path)
{
    static const char *const boot[] = {"B?EXEC-SYSTEM", "B?EXEC-DVDPLAYER", "B?DATA-SYSTEM", "OPENTUNA", "FORTUNA",
                                       "BXEXEC-OPENTUNA", "BXEXEC-FUNTUNA"};

    for (size_t i = 0; i < sizeof(boot) / sizeof(boot[0]); i++)
        if (first_segment_is(path->inner, boot[i]))
            return "The PS2 can start from this memory card folder, and changing it can stop it from starting.";
    if (first_segment_is(path->inner, "SYS-CONF") &&
        (has_extension(path->inner, ".IRX", 0) || has_extension(path->inner, ".dat", 0) ||
         has_extension(path->inner, ".ELF", 0)))
        return "Free McBoot needs this file to start the PS2.";
    if (strcasecmp(path->inner, "SYS-CONF/osdsys.bin") == 0)
        return "OSDMenu starts the PS2's menu from this file.";
    if (first_segment_is(path->inner, "PS2BBL") && has_extension(path->inner, ".IRX", 0))
        return "PS2BBL loads this driver when the PS2 starts.";
    return NULL;
}

// The file a card with a system-update folder may start the PS2 from, though no icon exploit is on it: DEV1 modchips
// (Matrix, Modbo, DMS4) and LoadBOOTer start it.
#define CARD_BOOT_FILE "BOOT/BOOT.ELF"

// The fixed list, and what an icon exploit, the original OpenTuna or a system-update folder starts on a card that
// has one.
static const char *card_never(const struct guard_setup *setup, const struct guard_path *path)
{
    const char *fixed = card_fixed_never(path);
    int card = path->device == GUARD_MC1;

    if (fixed)
        return fixed;
    if (setup->card_icon_exploit[card] && first_segment_is(path->inner, "BOOT"))
        return "This memory card starts the PS2 through this folder.";
    if (setup->card_system_update[card] && strcasecmp(path->inner, CARD_BOOT_FILE) == 0)
        return "The PS2 can start from this file on this memory card, and changing it can stop it from starting.";
    // The original OpenTuna starts one of these two, whichever button is held.
    if (setup->card_opentuna[card] &&
        (strcasecmp(path->inner, "APPS/ULE.ELF") == 0 || strcasecmp(path->inner, "APPS/OPNPS2LD.ELF") == 0))
        return "OpenTuna starts this file from this memory card.";
    return NULL;
}

// Files on the USB stick that make a PS2 start from it; creating one could hijack the next start.
static const char *mass_never(const struct guard_path *path)
{
    static const char *const files[] = {"RESCUE.ELF", "PS2BBL/CONFIG.INI", "FREEMCB.CNF", "FREEHDB.CNF", "FUNTUNA.CNF"};
    for (size_t i = 0; i < sizeof(files) / sizeof(files[0]); i++)
        if (text_matches(path->inner, files[i], WHOLE, path->wild))
            return "The PS2 would start from this file on a USB stick, so Loadout doesn't make it.";
    return NULL;
}

static const char *device_never(const struct guard_setup *setup, const struct guard_path *path)
{
    switch (path->device)
    {
    case GUARD_HDD:
        return hdd_never(path);
    case GUARD_MC0:
    case GUARD_MC1:
        return card_never(setup, path);
    case GUARD_MASS:
        return mass_never(path);
    }
    return NULL;
}

int guard_never_place(const struct guard_path *path)
{
    switch (path->device)
    {
    case GUARD_HDD:
        return hdd_never(path) != NULL;
    case GUARD_MC0:
    case GUARD_MC1:
        return card_fixed_never(path) != NULL;
    case GUARD_MASS:
        return mass_never(path) != NULL;
    }
    return 0;
}

// --- Classes ---

// Memory cards, the USB stick and OPL's partition; the hard disk's other partitions not yet.
static int in_project_scope(const struct guard_setup *setup, const struct guard_path *path, enum guard_op op)
{
    if (path->device != GUARD_HDD)
        return 1;
    if (setup->opl_partition[0] && partition_is(path, setup->opl_partition))
        return 1;
    // A launcher's own settings file may be changed (as Confirm), though it lives elsewhere.
    return op != GUARD_MKDIR && listed(setup->configs, setup->config_count, path);
}

// Loadout Bay's own folder is APPS/Loadout-Bay among OPL's folders, which are at the root of a partition
// named +... and in OPL/ of any other (files.c). Both places are protected in any OPL partition.
static const char *const bay_folders[] = {"APPS/Loadout-Bay", "OPL/APPS/Loadout-Bay"};

static int in_bay_folder(const struct guard_setup *setup, const struct guard_path *path)
{
    if (path->device != GUARD_HDD || !setup->opl_partition[0] || !partition_is(path, setup->opl_partition))
        return 0;
    for (size_t i = 0; i < sizeof(bay_folders) / sizeof(bay_folders[0]); i++)
        if (inner_under(path->inner, bay_folders[i]))
            return 1;
    return 0;
}

// OPL's settings files, conf_*.cfg: at the root of a '+' partition, in OPL/ of any other one or of a memory card,
// and at the root of the USB stick, with a hard disk or without one.
static int is_opl_conf(const struct guard_setup *setup, const struct guard_path *path)
{
    const char *name = path->inner;

    if (path->device == GUARD_HDD)
    {
        if (!setup->opl_partition[0] || !partition_is(path, setup->opl_partition))
            return 0;
        if (setup->opl_partition[0] != '+')
        {
            if (strncasecmp(name, "OPL/", 4) != 0)
                return 0;
            name += 4;
        }
    }
    else if (path->device == GUARD_MC0 || path->device == GUARD_MC1)
    {
        if (strncasecmp(name, "OPL/", 4) != 0)
            return 0;
        name += 4;
    }
    else if (path->device != GUARD_MASS)
        return 0;
    return strchr(name, '/') == NULL && text_matches(name, "conf_", 5, path->wild) &&
           has_extension(name, ".cfg", path->wild);
}

// The multi-install rule (the spec's "Multi-install cards", the owner's answer 7): on a card that holds a FreeMcBoot
// multi-install, Never for FreeMcBoot's folders, the card's root itself and a file there, OPL's settings files and a
// delete of the folder that holds them, as a folder walk would find them inside; everything else is as on any card. A
// place at the root is judged as a save's folder, which may be made, deleted or get its times set, but for a rename, as
// a card renames only files: a command that finds a file there asks guard_root_file. The reason, or NULL.
static const char *multi_install_never(const struct guard_setup *setup, const struct guard_path *path, enum guard_op op)
{
    if (!on_multi_install_card(setup, path))
        return NULL;
    if (path->inner[0] == '\0')
        return MULTI_ROOT_REASON;
    if (multi_install_folder(path->inner))
        return MULTI_FOLDERS_REASON;
    if (is_opl_conf(setup, path))
        return MULTI_OPL_FILE_REASON;
    if (op == GUARD_DELETE || op == GUARD_RENAME_FROM)
    {
        struct guard_path settings = {path->device, "", "OPL/conf_opl.cfg", 0};
        if (inside(path, &settings))
            return MULTI_OPL_FOLDER_REASON;
    }
    if (strchr(path->inner, '/') == NULL && (op == GUARD_RENAME_FROM || op == GUARD_RENAME_TO))
        return MULTI_ROOT_REASON;
    return NULL;
}

// Deleting or renaming away a folder takes everything in it along: the folder gets the strictest class
// of the protected places inside it (Never over Confirm), with that place's reason.
static enum guard_class ancestor_class(const struct guard_setup *setup, const struct guard_path *path, int protect_bay,
                                       char *reason, size_t reason_size)
{
    enum guard_class found = GUARD_FREE;

    struct guard_path bay;
    memset(&bay, 0, sizeof(bay));
    bay.device = GUARD_HDD;
    snprintf(bay.partition, sizeof(bay.partition), "%s", setup->opl_partition);

    const struct guard_path *lists[3] = {setup->never, setup->confirm, setup->configs};
    const int counts[3] = {setup->never_count, setup->confirm_count, setup->config_count};
    const char *reasons[3] = {"A launcher loads a driver inside this folder.", "A launcher starts a file inside this folder.",
                              "A launcher reads its settings from a file inside this folder."};
    const enum guard_class classes[3] = {GUARD_NEVER, GUARD_CONFIRM, GUARD_CONFIRM};

    for (size_t i = 0; protect_bay && setup->opl_partition[0] && i < sizeof(bay_folders) / sizeof(bay_folders[0]); i++)
    {
        strcpy(bay.inner, bay_folders[i]);
        if (inside(path, &bay))
        {
            set_reason(reason, reason_size, "Loadout Bay keeps itself in this folder.");
            return GUARD_NEVER;
        }
    }
    // A card's BOOT.ELF that its system-update folder may start, in the folder or the card's root.
    if (is_card(path) && setup->card_system_update[path->device == GUARD_MC1])
    {
        struct guard_path boot_file = {path->device, "", CARD_BOOT_FILE, 0};
        if (inside(path, &boot_file))
        {
            set_reason(reason, reason_size, "The PS2 can start from this folder.");
            return GUARD_NEVER;
        }
    }
    for (int l = 0; l < 3; l++)
        for (int i = 0; i < counts[l]; i++)
            if (classes[l] > found && inside(path, &lists[l][i]))
            {
                found = classes[l];
                set_reason(reason, reason_size, reasons[l]);
            }
    return found;
}

// The rules both questions share, for a path that isn't only read. Strictest wins, in this order.
static enum guard_class classify_rules(const struct guard_setup *setup, const struct guard_path *path, enum guard_op op,
                                       int protect_bay, char *reason, size_t reason_size)
{
    const char *never = device_never(setup, path);
    const char *multi = multi_install_never(setup, path, op);

    if (listed(setup->never, setup->never_count, path))
    {
        set_reason(reason, reason_size, "A launcher loads this driver when the PS2 starts.");
        return GUARD_NEVER;
    }
    // Before the settings files: on a multi-install card FreeMcBoot's are Never too. A place every card protects keeps
    // its own reason.
    if (multi)
    {
        set_reason(reason, reason_size, never ? never : multi);
        return GUARD_NEVER;
    }
    // A launcher's settings file is Confirm even where its folder is Never; making things beside it stays Never.
    if (op != GUARD_MKDIR && listed(setup->configs, setup->config_count, path))
    {
        set_reason(reason, reason_size, "A launcher reads its settings from this file.");
        return GUARD_CONFIRM;
    }
    if (never)
    {
        set_reason(reason, reason_size, never);
        return GUARD_NEVER;
    }
    if (protect_bay && in_bay_folder(setup, path))
    {
        set_reason(reason, reason_size, "Loadout Bay keeps itself here.");
        return GUARD_NEVER;
    }
    if (op == GUARD_DELETE || op == GUARD_RENAME_FROM)
    {
        enum guard_class inside_class = ancestor_class(setup, path, protect_bay, reason, reason_size);
        if (inside_class != GUARD_FREE)
            return inside_class;
    }
    if (is_opl_conf(setup, path))
    {
        set_reason(reason, reason_size, "OPL keeps its settings in this file.");
        return GUARD_CONFIRM;
    }
    if (listed(setup->confirm, setup->confirm_count, path))
    {
        set_reason(reason, reason_size, "A launcher starts this file.");
        return GUARD_CONFIRM;
    }
    // A config we couldn't read might name any program or driver, so those need a yes too.
    if (setup->config_unparsed &&
        (has_extension(path->inner, ".ELF", path->wild) || has_extension(path->inner, ".IRX", path->wild)))
    {
        set_reason(reason, reason_size, "Loadout couldn't read the launcher's settings, so this file might start the PS2.");
        return GUARD_CONFIRM;
    }
    return GUARD_FREE;
}

enum guard_class guard_classify_place(const struct guard_setup *setup, const struct guard_path *path, enum guard_op op,
                                      char *reason, size_t reason_size)
{
    enum guard_class found;

    set_reason(reason, reason_size, "");
    if (op == GUARD_READ)
        return GUARD_FREE;
    found = classify_rules(setup, path, op, 1, reason, reason_size);
    if (found == GUARD_NEVER)
        return found;
    if (!in_project_scope(setup, path, op))
    {
        set_reason(reason, reason_size, "Loadout can't change this place yet.");
        return GUARD_NEVER;
    }
    return found;
}

enum guard_class guard_classify(const struct guard_setup *setup, const struct guard_path *path, enum guard_op op,
                                char *reason, size_t reason_size)
{
    enum guard_class found = guard_classify_place(setup, path, op, reason, reason_size);

    // A memory card holds saves and a launcher's files side by side: every change on one needs a yes.
    if (found == GUARD_FREE && op != GUARD_READ && is_card(path))
    {
        set_reason(reason, reason_size, "Loadout asks before it changes a memory card.");
        return GUARD_CONFIRM;
    }
    return found;
}

enum guard_class guard_root_file(const struct guard_setup *setup, const struct guard_path *path, char *reason,
                                 size_t reason_size)
{
    set_reason(reason, reason_size, "");
    if (!on_multi_install_card(setup, path) || strchr(path->inner, '/') != NULL)
        return GUARD_FREE;
    set_reason(reason, reason_size, MULTI_ROOT_REASON);
    return GUARD_NEVER;
}

enum guard_class guard_classify_boot(const struct guard_setup *setup, const struct guard_path *path, char *reason,
                                     size_t reason_size)
{
    char why[GUARD_REASON_MAX];
    enum guard_class found;

    set_reason(reason, reason_size, "");
    found = classify_rules(setup, path, GUARD_WRITE, 0, reason, reason_size);
    // Loadout Bay's own update is a file.
    if (found != GUARD_NEVER && guard_root_file(setup, path, why, sizeof(why)) == GUARD_NEVER)
    {
        set_reason(reason, reason_size, why);
        return GUARD_NEVER;
    }
    return found;
}

// OSDMenu's USB paths as its launcher's normalizePath reads them: mass or usb, then one character or none, then ':'.
// Any character but a digit from 1 to 9 is mass0, '?' too (handleBDM tries mass0, then mass1). Returns what follows
// the ':', or NULL: also for 1 to 9, another device than the stick Loadout Bay sees as mass0, or the same one
// numbered otherwise.
static const char *usb_rest(const char *value)
{
    size_t n = strncasecmp(value, "mass", 4) == 0 ? 4 : strncasecmp(value, "usb", 3) == 0 ? 3 : 0;
    if (n == 0)
        return NULL;
    if (value[n] == ':')
        return value + n + 1;
    if (value[n] == '\0' || value[n + 1] != ':' || (value[n] >= '1' && value[n] <= '9'))
        return NULL;
    return value + n + 2;
}

// A launcher config's path: hdd0:<partition>:pfs:/x and OSDMenu's hdd0:<partition>/x, mc?:/x (both cards), mc0:/x,
// mc1:/x, and the USB stick's mass:/x, mass0:/x, and OSDMenu's usb:/x, usb0:/x, usb?:/x and mass?:/x (any other
// device letter but 1 to 9 too), also behind $RUNKELF: (PS2BBL runs that path as a KELF). A '?' in a segment or the
// partition, a character a launcher fills in (FreeMcBoot puts the region letter in B?DATA-SYSTEM), sets *wild and
// stays in out. A file or folder name may hold what a FAT long name may (fat_char_ok), and on a memory card, whose driver
// keeps them, end in '.' or a space (not a name of nothing but those), so a command on such a file is judged as the
// launcher's. The values the launchers run as commands, and hdd0:<partition>:PATINFO (a partition's header), are
// -ENOENT: PS2BBL's $CDVD, $CDVD_NO_PS2LOGO, $CREDITS, $OSDSYS and $HDDCHECKER, OSDMenu MBR's $HOSDSYS, $PSBBN, $XOSD,
// $OSDMENU and dvd, FreeMcBoot's OSDSYS, POWEROFF, FASTBOOT and OSDMENU, rom0:, cdrom, and an OSDMenu separator's $!...
// name. Anything else that doesn't parse (any other $..., pfs0:, usb1: to usb9: and mass1: to mass9:, a bad path) is
// -EINVAL.
int guard_from_launcher(const char *value, struct guard_path *out, int *both_cards, int *wild)
{
    static const char *const specials[] = {"$CDVD",   "$CDVD_NO_PS2LOGO", "$CREDITS", "$OSDSYS", "$HDDCHECKER",
                                           "$HOSDSYS", "$PSBBN",          "$XOSD",    "$OSDMENU", "dvd",
                                           "FASTBOOT", "OSDMENU"};
    static const char *const not_files[] = {"rom0:", "cdrom", "OSDSYS", "POWEROFF", "$!"};
    struct guard_path path;
    const char *rest;
    int any = 0;

    if (!value || !out || !both_cards || !wild)
        return -EINVAL;
    *both_cards = 0;
    *wild = 0;
    if (strncasecmp(value, "$RUNKELF:", 9) == 0)
    {
        if (strncasecmp(value + 9, "$RUNKELF:", 9) == 0)
            return -EINVAL; // once only
        return guard_from_launcher(value + 9, out, both_cards, wild);
    }
    for (size_t i = 0; i < sizeof(specials) / sizeof(specials[0]); i++)
        if (strcasecmp(value, specials[i]) == 0)
            return -ENOENT;
    for (size_t i = 0; i < sizeof(not_files) / sizeof(not_files[0]); i++)
        if (strncasecmp(value, not_files[i], strlen(not_files[i])) == 0)
            return -ENOENT;
    if (strlen(value) > GUARD_PATH_MAX)
        return -EINVAL;

    memset(&path, 0, sizeof(path));
    if (strncasecmp(value, "hdd0:", 5) == 0)
    {
        const char *name = value + 5;
        size_t length = strcspn(name, ":/");
        if (!segment_wild_ok(name, length, &any, 0, 0) || length > PARTITION_MAX)
            return -EINVAL;
        if (strcasecmp(name + length, ":PATINFO") == 0)
            return -ENOENT; // the partition's own header, which Loadout Bay never writes
        if (strncasecmp(name + length, ":pfs:", 5) == 0)
            rest = name + length + 5;
        else if (name[length] == '/')
            rest = name + length; // OSDMenu's hdd0:<partition>/<path>, as PSBBN Definitive writes its items
        else
            return -EINVAL;
        path.device = GUARD_HDD;
        memcpy(path.partition, name, length);
    }
    else if (strncasecmp(value, "mc?:", 4) == 0)
    {
        path.device = GUARD_MC0;
        *both_cards = 1;
        rest = value + 4;
    }
    else if (strncasecmp(value, "mc0:", 4) == 0 || strncasecmp(value, "mc1:", 4) == 0)
    {
        path.device = value[2] == '0' ? GUARD_MC0 : GUARD_MC1;
        rest = value + 4;
    }
    else if ((rest = usb_rest(value)) != NULL)
        path.device = GUARD_MASS;
    else
        return -EINVAL;

    if (path.device != GUARD_HDD && rest[0] != '/')
        return -EINVAL;
    if (parse_inner(rest, path.inner, &any, 1, on_card_device(path.device)) != 0)
        return -EINVAL;
    *out = path;
    *wild = any;
    return 0;
}
