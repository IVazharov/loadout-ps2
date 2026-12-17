// Files and folders by path, through the guard. See paths.h.
// Listing, renaming and removing on PFS have no POSIX form here, so the console part calls fileXio directly.
#define NEWLIB_PORT_AWARE

#include "paths.h"

#include "config.h"

#include <ctype.h>
#include <errno.h>
#include <stdio.h>
#include <string.h>
#include <strings.h>

#ifdef _EE
#include "bench.h"
#include "disk.h"
#include "files.h"
#include "install.h"
#include "setup.h"
#include "wire.h"

#include <io_common.h>
#include <iox_stat.h>
#include <unistd.h>

#include <fileXio_rpc.h>
#include <libmc.h>
#endif

#define COUNT(list) (sizeof(list) / sizeof((list)[0]))
#define MOUNT_ROOT "pfs0:/"
#define BAY_ELF "loadout-bay.elf"
#define BAY_FOLDER "APPS/Loadout-Bay"
#define SEGMENT_MAX 64
// The paths a folder walk builds may be as long as PFS's own limit, and as deep.
#define WALK_PATH_BYTES 1024
#define WALK_DEPTH_MAX 256
// A PFS name is at most 255 bytes.
#define WALK_NAME_BYTES 256
// "mcN:/" or "mass0:/" and a path of at most 255 bytes.
#define PLACE_IO_BYTES (8 + GUARD_PATH_MAX + 1)

// --- Requests and classes ---

static u32 read_u32(const u8 *bytes)
{
    return (u32)bytes[0] | (u32)bytes[1] << 8 | (u32)bytes[2] << 16 | (u32)bytes[3] << 24;
}

static void put_u32(u8 *bytes, u32 value)
{
    bytes[0] = (u8)value;
    bytes[1] = (u8)(value >> 8);
    bytes[2] = (u8)(value >> 16);
    bytes[3] = (u8)(value >> 24);
}

static void set_reason(char *reason, const char *text)
{
    snprintf(reason, GUARD_REASON_MAX, "%s", text);
}

const char *paths_field(const u8 *field)
{
    return memchr(field, '\0', PATHS_PATH_BYTES) != NULL ? (const char *)field : NULL;
}

int paths_request(const u8 *payload, u32 length, u32 fields, int exact, u32 known, u32 *flags, const char **path)
{
    u32 wanted = PATHS_FIELDS_BYTES + fields;
    *flags = 0;
    *path = NULL;
    if (length < wanted || (exact && length != wanted))
    {
        return -EINVAL;
    }

    *flags = read_u32(payload);
    *path = paths_field(payload + 4);
    // A flag this copy doesn't know may be one that should hold a change back: refused, never ignored.
    return *path == NULL || (*flags & ~known) != 0 ? -EINVAL : 0;
}

int paths_status(enum guard_class class, u32 flags)
{
    if (class == GUARD_NEVER)
    {
        return -EACCES;
    }

    return class == GUARD_CONFIRM && (flags & PATHS_FLAG_CONFIRMED) == 0 ? -ECANCELED : 0;
}

void paths_strictest(enum guard_class *class, char *reason, enum guard_class found, const char *found_reason)
{
    if (found > *class)
    {
        *class = found;
        set_reason(reason, found_reason);
    }
}

static int on_card(const struct guard_path *path)
{
    return path->device == GUARD_MC0 || path->device == GUARD_MC1;
}

int paths_io(const struct guard_path *path, const char *suffix, char *out, size_t size)
{
    static const char *const roots[] = {MOUNT_ROOT, "mc0:/", "mc1:/", "mass0:/"};
    int written = snprintf(out, size, "%s%s%s", roots[path->device], path->inner, suffix);
    return written < 0 || (size_t)written >= size ? -ENAMETOOLONG : 0;
}

int paths_names_fit(const struct guard_path *path)
{
    const char *name = path->inner;
    while (on_card(path) && *name != '\0')
    {
        const char *slash = strchr(name, '/');
        size_t length = slash != NULL ? (size_t)(slash - name) : strlen(name);
        if (length > PATHS_CARD_NAME_MAX)
        {
            return -ENAMETOOLONG;
        }

        name += slash != NULL ? length + 1 : length;
    }

    return 0;
}

static const char *last_name(const char *inner)
{
    const char *slash = strrchr(inner, '/');
    return slash != NULL ? slash + 1 : inner;
}

int paths_write_name(const struct guard_path *path)
{
    if (path->inner[0] == '\0')
    {
        return -EINVAL;
    }

    size_t most = on_card(path) ? PATHS_CARD_WRITE_NAME_MAX : PATHS_WRITE_NAME_MAX;
    return strlen(last_name(path->inner)) <= most ? 0 : -ENAMETOOLONG;
}

int paths_parse(const char *text, int made, struct guard_path *path, int *exact)
{
    int escaped = 0;
    if (exact != NULL)
    {
        *exact = 0;
    }

    if (guard_decode(text, path, &escaped) != 0)
    {
        return -EINVAL;
    }

    // Loadout Bay makes no name a driver would make another way: one it makes keeps guard_parse's rules. A memory card's
    // driver keeps a name's bytes as they are, so there a save's folder and its files may also take any name within the
    // card's rules, which guard_decode has checked (paths_names_fit then takes at most PATHS_CARD_NAME_MAX bytes).
    int odd_allowed = made == PATHS_MADE_ON_CARD && on_card(path);
    if (made != PATHS_EXISTING && !odd_allowed && path->inner[0] != '\0'
        && (escaped || !guard_name_ok(last_name(path->inner))))
    {
        return -EINVAL;
    }

    if (exact != NULL)
    {
        *exact = escaped;
    }

    return 0;
}

int paths_card_status(int status)
{
    switch (status)
    {
    case -1: // another card was put in: what the command meant may not be there
        return -ESTALE;
    case -5: // denied
    case -8: // failed
        return -EIO;
    case -2:
        return PATHS_NOT_FORMATTED;
    case -4:
        return -ENOENT;
    case -3:
        return -ENOSPC;
    case -6:
        return -ENOTEMPTY;
    case -7:
        return -EMFILE;
    case -10:
    case -11:
    case -12:
        return -ENODEV;
    default:
        return status;
    }
}

int paths_stick_status(int status)
{
    switch (status)
    {
    case -1:  // FR_DISK_ERR
    case -2:  // FR_INT_ERR
    case -7:  // FR_DENIED: a folder full or not empty, or no room for a folder
    case -9:  // FR_INVALID_OBJECT
    case -14: // FR_MKFS_ABORTED
    case -15: // FR_TIMEOUT
        return -EIO;
    case -3:  // FR_NOT_READY
    case -6:  // no volume (-ENXIO), or FR_INVALID_NAME, which no path the guard takes gives
    case -11: // FR_INVALID_DRIVE
    case -12: // FR_NOT_ENABLED: no stick
    case -13: // FR_NO_FILESYSTEM
    case -19: // FR_INVALID_PARAMETER, or iomanX's -ENODEV
        return -ENODEV;
    case -4: // FR_NO_FILE
    case -5: // FR_NO_PATH
        return -ENOENT;
    case -8:
        return -EEXIST;
    case -10:
        return -EROFS;
    case -16:
        return -EBUSY;
    case -17:
        return -ENOMEM;
    case -18:
        return -EMFILE;
    default:
        return status;
    }
}

u32 paths_entry_seconds(enum guard_device device, const u8 time[8])
{
    return device == GUARD_MASS ? 0 : paths_seconds(time);
}

int paths_is_part(const struct guard_path *file, const struct guard_path *path)
{
    size_t length = strlen(file->inner);
    return file->device == path->device && strcmp(file->partition, path->partition) == 0
           && strncmp(file->inner, path->inner, length) == 0 && strcmp(path->inner + length, PATHS_PART) == 0;
}

int paths_same_folder(const struct guard_path *from, const struct guard_path *to)
{
    size_t from_folder = (size_t)(last_name(from->inner) - from->inner);
    size_t to_folder = (size_t)(last_name(to->inner) - to->inner);
    return from->device == to->device && strcmp(from->partition, to->partition) == 0 && from_folder == to_folder
           && strncmp(from->inner, to->inner, from_folder) == 0;
}

static int in_opl_partition(const struct guard_setup *setup, const struct guard_path *path)
{
    return path->device == GUARD_HDD && setup->opl_partition[0] != '\0'
           && strcasecmp(path->partition, setup->opl_partition) == 0;
}

// Where OPL keeps its folders in its partition: at the root of one named +..., else in OPL/ (as files.c).
static const char *opl_prefix(const struct guard_setup *setup)
{
    return setup->opl_partition[0] == '+' ? "" : "OPL/";
}

int paths_in_app(const struct guard_setup *setup, const struct guard_path *path)
{
    const char *prefix = opl_prefix(setup);
    size_t length = strlen(prefix);
    if (!in_opl_partition(setup, path) || strncasecmp(path->inner, prefix, length) != 0)
    {
        return 0;
    }

    // inner has no empty segments, so a character after "APPS/" starts an app's folder name.
    return strncasecmp(path->inner + length, "APPS/", 5) == 0 && path->inner[length + 5] != '\0';
}

// The counts come from detection; a list holds no more than its room.
static int list_count(int count, size_t room)
{
    return count < 0 ? 0 : (size_t)count > room ? (int)room : count;
}

static int same_ignoring_case(const struct guard_path *a, const struct guard_path *b)
{
    return a->device == b->device && strcasecmp(a->partition, b->partition) == 0
           && strcasecmp(a->inner, b->inner) == 0;
}

void paths_canonical(const struct guard_setup *setup, struct guard_path *path)
{
    const struct guard_path *lists[] = {setup->configs, setup->confirm};
    const int counts[] = {list_count(setup->config_count, COUNT(setup->configs)),
                          list_count(setup->confirm_count, COUNT(setup->confirm))};
    for (size_t l = 0; l < COUNT(lists); l++)
    {
        for (int i = 0; i < counts[l]; i++)
        {
            if (same_ignoring_case(&lists[l][i], path))
            {
                *path = lists[l][i];
                return;
            }
        }
    }

    if (in_opl_partition(setup, path))
    {
        memcpy(path->partition, setup->opl_partition, sizeof(path->partition));
    }
}

int paths_spelling(const struct guard_setup *setup, const char *text, int change, struct guard_path *path)
{
    struct guard_path spelled = *path;
    paths_canonical(setup, &spelled);
    if (strchr(text, '%') == NULL)
    {
        *path = spelled;
        return 0;
    }

    // An escaped path names entries by the bytes Loadout read in their folders, so it keeps them; OPL's partition is
    // always used by its own name, as files.c mounts a partition by its exact name.
    if (in_opl_partition(setup, path))
    {
        memcpy(path->partition, setup->opl_partition, sizeof(path->partition));
    }

    // The guard takes a launcher's settings file (Confirm even in a folder that is Never) and a file a launcher starts
    // in any case, but a card, and PFS, tell cases apart: changing other bytes under that judgement would reach where
    // the guard keeps everything else, so such a change is refused.
    int respelled = strcmp(spelled.partition, path->partition) != 0 || strcmp(spelled.inner, path->inner) != 0;
    return change && respelled ? -EINVAL : 0;
}

// Whether the list holds path's name with suffix after it, in any case (guard_same_place).
static int listed_as(const struct guard_path *list, int count, const struct guard_path *path, const char *suffix)
{
    for (int i = 0; i < count; i++)
    {
        if (guard_same_place(&list[i], path, suffix))
        {
            return 1;
        }
    }

    return 0;
}

// A change makes a file beside path, named path's name and suffix (.part or .bak). The guard judges the name
// it was asked about, so a launcher's settings file in a partition that is otherwise Never can still be
// written through its .part; what the launchers' lists say about the other name is taken too.
static void take_sibling(const struct guard_setup *setup, const struct guard_path *path, const char *suffix,
                         enum guard_class *class, char *reason)
{
    if (listed_as(setup->never, list_count(setup->never_count, COUNT(setup->never)), path, suffix))
    {
        paths_strictest(class, reason, GUARD_NEVER, "A launcher loads a driver under a name this change would use.");
    }
    else if (listed_as(setup->confirm, list_count(setup->confirm_count, COUNT(setup->confirm)), path, suffix)
             || listed_as(setup->configs, list_count(setup->config_count, COUNT(setup->configs)), path, suffix))
    {
        paths_strictest(class, reason, GUARD_CONFIRM, "A launcher uses a file under a name this change would use.");
    }
}

// The forms of the path judged now (guard_forms): each judgement fills them anew.
static struct guard_path judged[GUARD_FORMS];

// Fills judged with the forms of path, which holds its names' bytes, and gives their number. A request's path always
// has them; a path that couldn't, which none is, would be judged as it is.
static int forms_of(const struct guard_path *path)
{
    char text[GUARD_PATH_MAX + 1];
    int count = guard_format(path, text, sizeof(text)) == 0 ? guard_forms(text, judged) : -ENAMETOOLONG;
    if (count <= 0)
    {
        judged[0] = *path;
        count = 1;
    }

    return count;
}

// The strictest class of op among the first count of judged, by guard_classify_place; when every one is Free there,
// and place is 0, with the memory card's question as guard_classify asks it.
static enum guard_class judge(const struct guard_setup *setup, int count, enum guard_op op, int place, char *reason)
{
    char why[GUARD_REASON_MAX];
    enum guard_class class = GUARD_FREE;
    set_reason(reason, "");
    for (int i = 0; i < count && class != GUARD_NEVER; i++)
    {
        paths_strictest(&class, reason, guard_classify_place(setup, &judged[i], op, why, sizeof(why)), why);
    }

    return class == GUARD_FREE && !place ? guard_classify(setup, &judged[0], op, reason, GUARD_REASON_MAX) : class;
}

enum guard_class paths_classify(const struct guard_setup *setup, const struct guard_path *path, enum guard_op op,
                                char *reason)
{
    return judge(setup, forms_of(path), op, 0, reason);
}

void paths_list_add(const char *name, u32 flags, int is_folder, u32 size, u32 modified, u32 first, u8 *out, u32 *total,
                    u32 *count)
{
    // A name a path can't carry as it is (and "." and "..") is left out, unless every name is asked for: then only one
    // the entry has no room for, and "." and "..".
    size_t length = strlen(name);
    int odd = !guard_name_ok(name);
    if (odd && ((flags & PATHS_FLAG_ALL_NAMES) == 0 || length == 0 || length >= PATHS_NAME_BYTES
                || strcmp(name, ".") == 0 || strcmp(name, "..") == 0))
    {
        return;
    }

    if (*total >= first && *count < PATHS_LIST_PAGE)
    {
        u8 *slot = out + *count * PATHS_ENTRY_BYTES;
        memset(slot, 0, PATHS_ENTRY_BYTES);
        memcpy(slot, name, length);
        put_u32(slot + PATHS_NAME_BYTES, (is_folder ? PATHS_ENTRY_FOLDER : 0) | (odd ? PATHS_ENTRY_ODD : 0));
        put_u32(slot + PATHS_NAME_BYTES + 4, size);
        put_u32(slot + PATHS_NAME_BYTES + 8, modified);
        (*count)++;
    }

    (*total)++;
}

void paths_list_mode(enum guard_device device, u8 *out, u32 count, const char *name, u32 mode, u32 *cursor)
{
    size_t length = strlen(name);
    if ((device != GUARD_MC0 && device != GUARD_MC1) || length == 0 || length >= PATHS_NAME_BYTES)
    {
        return;
    }

    for (u32 n = 0; n < count; n++)
    {
        u32 i = (*cursor + n) % count;
        u8 *slot = out + i * PATHS_ENTRY_BYTES;
        if (memcmp(slot, name, length) == 0 && slot[length] == '\0')
        {
            u32 flags = read_u32(slot + PATHS_NAME_BYTES) & 0xFFFFu;
            put_u32(slot + PATHS_NAME_BYTES, flags | (mode & 0xFFFFu) << PATHS_ENTRY_MODE_SHIFT);
            *cursor = i + 1;
            return;
        }
    }
}

enum guard_class paths_write_class(const struct guard_setup *setup, const struct guard_path *path, char *reason)
{
    int count = forms_of(path);
    enum guard_class class = judge(setup, count, GUARD_WRITE, 0, reason);
    for (int i = 0; i < count; i++)
    {
        take_sibling(setup, &judged[i], PATHS_PART, &class, reason);
        take_sibling(setup, &judged[i], PATHS_BAK, &class, reason);
    }

    // What is written is a file.
    paths_file_rule(setup, path, &class, reason);
    return class;
}

enum guard_class paths_delete_class(const struct guard_setup *setup, const struct guard_path *path, int *keep,
                                    char *reason)
{
    char why[GUARD_REASON_MAX];
    int count = forms_of(path);
    enum guard_class class = judge(setup, count, GUARD_DELETE, 0, reason);
    // Kept for what the place is, not for the memory card's own question: a save deleted with a yes goes.
    *keep = class == GUARD_CONFIRM && judge(setup, count, GUARD_DELETE, 1, why) == GUARD_CONFIRM;
    for (int i = 0; *keep && i < count; i++)
    {
        take_sibling(setup, &judged[i], PATHS_BAK, &class, reason);
    }

    // The spec's Confirm list: deleting anything outside the app being removed.
    if (in_opl_partition(setup, path) && !paths_in_app(setup, path))
    {
        paths_strictest(&class, reason, GUARD_CONFIRM, "Loadout asks before deleting anything that isn't part of an app.");
    }

    return class;
}

void paths_file_rule(const struct guard_setup *setup, const struct guard_path *path, enum guard_class *class,
                     char *reason)
{
    char why[GUARD_REASON_MAX];
    paths_strictest(class, reason, guard_root_file(setup, path, why, sizeof(why)), why);
}

int paths_found_rule(const struct guard_setup *setup, const struct guard_path *path, int kind, char *reason)
{
    enum guard_class class = GUARD_FREE;
    if (kind == 1)
    {
        paths_file_rule(setup, path, &class, reason);
    }

    return class == GUARD_NEVER ? -EACCES : 0;
}

// iomanX's kind bits and folder kind (iox_stat.h FIO_S_IFMT, FIO_S_IFDIR): the console part checks they are the SDK's.
#define MODE_KINDS 0xF000u
#define MODE_FOLDER 0x1000u

int paths_is_folder(int on_card, u32 mode)
{
    if (!on_card)
    {
        return (mode & MODE_KINDS) == MODE_FOLDER;
    }

    // iomanX converts an older driver's mode bit by bit, so its folder bit decides, with or without the link bit a
    // copy-protected folder comes with; an entry with neither kind (a damaged card's) is a file, as MCMAN takes it.
    return (mode & MODE_FOLDER) != 0;
}

enum guard_class paths_walk_class(const struct guard_setup *setup, const char *wire, enum guard_op op, char *reason)
{
    int count = guard_forms(wire, judged);
    if (count <= 0)
    {
        set_reason(reason, "Loadout can't check a path this long, so it asks first.");
        return GUARD_CONFIRM;
    }

    // The walked folder's own change asked the memory card's question, so each place inside is judged by what it is.
    enum guard_class class = judge(setup, count, op, 1, reason);
    for (int i = 0; op == GUARD_DELETE && class == GUARD_CONFIRM && i < count; i++)
    {
        take_sibling(setup, &judged[i], PATHS_BAK, &class, reason);
    }

    return class;
}

// --- Folder walks ---

// The walk looks at one entry at a time and opens no folder while another is open (PFS has room for few
// open files), so it reopens a folder for each entry, counting past the ones it has done or kept. A delete
// keeps the order of the entries left; a rename may not, so a folder is looked through again after one.
static struct
{
    char path[WALK_PATH_BYTES];      // the PFS path of the place looked at now
    size_t top;                      // the length of the walked folder's own PFS path
    size_t length[WALK_DEPTH_MAX];   // the PFS path's length at each depth
    u32 index[WALK_DEPTH_MAX];       // the entry looked at in each folder
    unsigned char kept[WALK_DEPTH_MAX]; // something in the folder stays
    int depth;
} walk;
static char walk_name[WALK_NAME_BYTES];
static char walk_wire[GUARD_PATH_MAX + WALK_PATH_BYTES + 2];
static char walk_backup[WALK_PATH_BYTES + sizeof(PATHS_BAK)];

// A device's root ("mc0:/", "mass0:/", "pfs0:/", which only PATH_TREE walks) ends in its own '/': the places in it add
// none, and their wire form starts at that '/'.
static int ends_in_slash(const char *path, size_t length)
{
    return length > 0 && path[length - 1] == '/';
}

static int walk_start(const char *io)
{
    size_t length = strlen(io);
    if (length >= sizeof(walk.path))
    {
        return -ENAMETOOLONG;
    }

    memcpy(walk.path, io, length + 1);
    walk.top = ends_in_slash(io, length) ? length - 1 : length;
    walk.depth = 0;
    walk.length[0] = length;
    walk.index[0] = 0;
    walk.kept[0] = 0;
    return 0;
}

// The path of the entry walk_name in the folder at the current depth.
static int walk_append(void)
{
    size_t length = walk.length[walk.depth];
    size_t slash = ends_in_slash(walk.path, length) ? 0 : 1;
    size_t name = strlen(walk_name);
    if (length + slash + name >= sizeof(walk.path))
    {
        return -ENAMETOOLONG;
    }

    if (slash)
    {
        walk.path[length] = '/';
    }

    memcpy(walk.path + length + slash, walk_name, name + 1);
    return 0;
}

// Back to the folder at the current depth.
static void walk_back(void)
{
    walk.path[walk.length[walk.depth]] = '\0';
}

// Into the folder the path now names.
static int walk_down(void)
{
    if (walk.depth + 1 >= WALK_DEPTH_MAX)
    {
        return -ENAMETOOLONG;
    }

    walk.depth++;
    walk.length[walk.depth] = strlen(walk.path);
    walk.index[walk.depth] = 0;
    walk.kept[walk.depth] = 0;
    return 0;
}

// Out of a folder that is done: back to its parent.
static void walk_up(void)
{
    walk.depth--;
    walk_back();
}

// The wire form of the path now looked at, under base, the walked folder's wire form.
static const char *walk_wire_of(const char *base)
{
    snprintf(walk_wire, sizeof(walk_wire), "%s%s", base, walk.path + walk.top);
    return walk_wire;
}

int paths_walk_classify(const struct paths_fs *fs, const struct guard_setup *setup, const char *io, const char *wire,
                        const char *to_wire, enum guard_op op, enum guard_class *class, char *reason)
{
    int status = walk_start(io);
    while (status == 0 && *class != GUARD_NEVER)
    {
        int is_folder = 0;
        u64 size = 0;
        int found = fs->entry(walk.path, walk.index[walk.depth], walk_name, sizeof(walk_name), &is_folder, &size);
        if (found <= 0)
        {
            if (found < 0 || walk.depth == 0)
            {
                return found;
            }

            walk_up();
            walk.index[walk.depth]++;
            continue;
        }

        status = walk_append();
        if (status < 0)
        {
            break;
        }

        char why[GUARD_REASON_MAX];
        enum guard_class here = paths_walk_class(setup, walk_wire_of(wire), op, why);
        paths_strictest(class, reason, here, why);
        if (to_wire != NULL)
        {
            here = paths_walk_class(setup, walk_wire_of(to_wire), GUARD_RENAME_TO, why);
            paths_strictest(class, reason, here, why);
        }

        if (is_folder)
        {
            status = walk_down();
        }
        else
        {
            walk_back();
            walk.index[walk.depth]++;
        }
    }

    return status;
}

static int ends_with(const char *name, const char *suffix)
{
    size_t length = strlen(name);
    size_t suffix_length = strlen(suffix);
    return length >= suffix_length && strcasecmp(name + length - suffix_length, suffix) == 0;
}

// --- The exact entry ---

static char exact_folder[WALK_PATH_BYTES];
static char exact_name[WALK_NAME_BYTES];

int paths_exact_kind(const struct paths_fs *fs, const char *io)
{
    const char *slash = strrchr(io, '/');
    if (slash == NULL || slash[1] == '\0')
    {
        return -EINVAL;
    }

    // The folder: "mc0:/", "mass0:/" or "pfs0:/" itself for a name at the root, whose '/' follows the device's ':', the
    // path's first; a folder on a memory card may end in a ':' of its own.
    const char *device = strchr(io, ':');
    size_t length = (size_t)(slash - io) + (device != NULL && slash == device + 1 ? 1 : 0);
    if (length >= sizeof(exact_folder))
    {
        return -ENAMETOOLONG;
    }

    memcpy(exact_folder, io, length);
    exact_folder[length] = '\0';
    for (u32 index = 0;; index++)
    {
        int is_folder = 0;
        u64 size = 0;
        int found = fs->entry(exact_folder, index, exact_name, sizeof(exact_name), &is_folder, &size);
        if (found <= 0)
        {
            return found;
        }

        if (strcmp(exact_name, slash + 1) == 0)
        {
            return is_folder ? 2 : 1;
        }
    }
}

int paths_exact_names(const struct paths_fs *fs, const char *text, const struct guard_path *path, int last)
{
    if (path->device != GUARD_MASS)
    {
        return 0;
    }

    // The names of the text and those of path->inner go together, as an escape never makes a '/'; empty ones are skipped.
    const char *name = strchr(text, '/');
    size_t end = 0; // the length of inner up to the end of the name looked at
    while (name != NULL)
    {
        name += strspn(name, "/");
        size_t length = strcspn(name, "/");
        if (length == 0)
        {
            break;
        }

        end += path->inner[end] == '/' ? 1 : 0;
        end += strcspn(path->inner + end, "/");
        if (memchr(name, '%', length) != NULL && (last || path->inner[end] != '\0'))
        {
            struct guard_path folder = *path;
            folder.inner[end] = '\0';
            char io[PLACE_IO_BYTES];
            int status = paths_io(&folder, "", io, sizeof(io));
            int kind = status < 0 ? status : paths_exact_kind(fs, io);
            if (kind <= 0)
            {
                return kind == 0 ? -ENOENT : kind;
            }
        }

        name += length;
    }

    return 0;
}

// --- Moves where a device has no rename ---

// The bytes a file of size takes on a memory card: whole clusters.
static u64 card_bytes(u32 size)
{
    return ((u64)size + PATHS_CARD_CLUSTER - 1) / PATHS_CARD_CLUSTER * PATHS_CARD_CLUSTER;
}

// Whether a copy of size bytes fits on the device of path once freed bytes are given back: the copy's clusters
// and one more for its entry in its folder. 0, -ENOSPC, or the error reading the room.
static int room_for(const struct paths_fs *fs, const char *path, u32 size, u32 freed)
{
    u32 free_bytes = 0;
    int status = fs->room(path, &free_bytes);
    if (status < 0)
    {
        return status;
    }

    return (u64)free_bytes + card_bytes(freed) >= card_bytes(size) + PATHS_CARD_CLUSTER ? 0 : -ENOSPC;
}

int paths_move(const struct paths_fs *fs, const char *from, const char *to)
{
    if (fs->rename != NULL)
    {
        return fs->rename(from, to);
    }

    u32 size = 0;
    int kind = fs->kind(from, &size);
    if (kind <= 0)
    {
        return kind == 0 ? -ENOENT : kind;
    }

    if (kind == 2)
    {
        return -ENOTSUP; // a folder would be copied file by file: not done
    }

    // Until the copy is whole and checked, the original stays as it was.
    int status = room_for(fs, to, size, 0);
    if (status == 0)
    {
        status = fs->copy(from, to);
    }

    return status < 0 ? status : fs->remove(from);
}

int paths_write_part(const struct paths_fs *fs, const char *part, u32 offset, const u8 *data, u32 length)
{
    int status;
    if (offset == 0)
    {
        status = fs->remove(part);
        if (status < 0 && status != -ENOENT)
        {
            return status;
        }
    }

    int handle = fs->open_write(part, offset == 0);
    if (handle < 0)
    {
        if (handle != -ESTALE)
        {
            fs->remove(part);
        }

        return offset > 0 && handle == -ENOENT ? -EINVAL : handle;
    }

    // Chunks come in order, so a gap or an overlap means one went missing.
    int end = fs->size_so_far(handle);
    if (end < 0)
    {
        status = end;
    }
    else if ((u32)end != offset)
    {
        status = -EINVAL;
    }
    else
    {
        // A full partition, card or stick writes short, which Loadout tells as no room rather than a disk error.
        int written = fs->write(handle, data, length);
        status = written < 0 ? written : (u32)written == length ? 0 : -ENOSPC;
    }

    // A memory card's driver writes the file's last bytes and its folder entry when it closes it: a chunk whose
    // close fails may not be on the card, so it fails too, and a commit never takes that .part.
    int closed = fs->close(handle);
    if (status == 0 && closed < 0)
    {
        status = closed;
    }

    // Another memory card put in meanwhile: a file of the .part's name there is that card's.
    if (status < 0 && status != -ESTALE)
    {
        fs->remove(part);
    }

    return status;
}

// <io>.bak into out (WALK_PATH_BYTES + sizeof(PATHS_BAK) bytes).
static int backup_name(const char *io, char *out)
{
    int written = snprintf(out, WALK_PATH_BYTES + sizeof(PATHS_BAK), "%s" PATHS_BAK, io);
    return written < 0 || (size_t)written >= WALK_PATH_BYTES + sizeof(PATHS_BAK) ? -ENAMETOOLONG : 0;
}

// Where the device has no rename: whether a copy of size bytes fits beside the file at io once its older .bak,
// which goes first, gives its room back. 0, or a negative errno; a folder in the .bak's place is -EISDIR.
static int room_beside(const struct paths_fs *fs, const char *io, const char *backup, u32 size)
{
    u32 backup_size = 0;
    int backup_kind = fs->kind(backup, &backup_size);
    if (backup_kind < 0 || backup_kind == 2)
    {
        return backup_kind < 0 ? backup_kind : -EISDIR;
    }

    return room_for(fs, io, size, backup_kind == 1 ? backup_size : 0);
}

int paths_keep_as_backup(const struct paths_fs *fs, const char *io)
{
    int status = backup_name(io, walk_backup);
    if (status < 0)
    {
        return status;
    }

    if (fs->rename == NULL)
    {
        u32 size = 0;
        int kind = fs->kind(io, &size);
        status = kind < 0 ? kind : kind == 0 ? -ENOENT : kind == 2 ? -ENOTSUP : room_beside(fs, io, walk_backup, size);
        if (status < 0)
        {
            return status;
        }
    }

    // One generation: an older backup goes. Until the move, the file stays whole under its name.
    status = fs->remove(walk_backup);
    if (status < 0 && status != -ENOENT)
    {
        return status;
    }

    return paths_move(fs, io, walk_backup);
}

static char replace_backup[WALK_PATH_BYTES + sizeof(PATHS_BAK)];

int paths_replace(const struct paths_fs *fs, const char *io, const char *part)
{
    u32 part_size = 0;
    u32 old_size = 0;
    int status = backup_name(io, replace_backup);
    int new = status < 0 ? status : fs->kind(part, &part_size);
    if (new <= 0 || new == 2)
    {
        return new < 0 ? new : new == 0 ? -ENOENT : -EISDIR;
    }

    int old = fs->kind(io, &old_size);
    if (old < 0 || old == 2)
    {
        return old < 0 ? old : -EISDIR;
    }

    // A memory card: room for the copy of the old file as its .bak and then of the part in its place, one after
    // the other, before anything changes.
    if (fs->rename == NULL)
    {
        u32 larger = old == 1 && old_size > part_size ? old_size : part_size;
        status = old == 1 ? room_beside(fs, io, replace_backup, larger) : room_for(fs, io, larger, 0);
        if (status < 0)
        {
            return status;
        }
    }

    if (old == 1)
    {
        status = paths_keep_as_backup(fs, io);
        if (status < 0)
        {
            return status;
        }
    }

    status = paths_move(fs, part, io);
    if (status < 0 && old == 1)
    {
        // The old file gets its name back.
        paths_move(fs, replace_backup, io);
    }

    return status;
}

int paths_commit_part(const struct paths_fs *fs, const char *io, const char *part)
{
    u32 size = 0;
    int old = fs->kind(io, &size);
    int status = paths_replace(fs, io, part);
    // An old file that lost its name and couldn't get it back: the .part is the new file and the .bak the old one, so both
    // stay. A new file's name is never there after a failure, and there is no old file to keep: its .part goes. A card
    // swapped meanwhile (the room's -ESTALE) is another card's, and nothing on it is touched.
    if (status < 0 && status != -ESTALE && !(old == 1 && fs->kind(io, &size) != 1))
    {
        fs->remove(part);
    }

    return status;
}

// --- The new card file flag ---

int paths_new_card_file(const struct guard_setup *setup, const struct guard_path *path, u32 flags, char *reason)
{
    char why[GUARD_REASON_MAX];
    set_reason(reason, "");
    if (!on_card(path) || path->inner[0] == '\0')
    {
        return -EINVAL;
    }

    if (strlen(last_name(path->inner)) > PATHS_CARD_NAME_MAX)
    {
        return -ENAMETOOLONG;
    }

    // A file a launcher starts or reads, OPL's settings and every protected place keep their own way of writing: a .part,
    // the old file kept as .bak. Only a place that is nothing but the card's question takes a file straight to its name.
    enum guard_class place = judge(setup, forms_of(path), GUARD_WRITE, 1, why);
    paths_file_rule(setup, path, &place, why);
    if (place != GUARD_FREE)
    {
        return -EINVAL;
    }

    return paths_status(paths_classify(setup, path, GUARD_WRITE, reason), flags);
}

static int same_path(const struct guard_path *a, const struct guard_path *b)
{
    return a->device == b->device && strcmp(a->partition, b->partition) == 0 && strcmp(a->inner, b->inner) == 0;
}

int paths_is_new_file(const struct paths_new_file *file, const struct guard_path *path)
{
    return file->open && same_path(&file->path, path);
}

int paths_drop_new(const struct paths_fs *fs, struct paths_new_file *file)
{
    if (!file->open)
    {
        return 0;
    }

    char io[PLACE_IO_BYTES];
    u32 size = 0;
    int status = paths_io(&file->path, "", io, sizeof(io));
    // The slot is looked at first, as the command that ends the transfer may be on another: on a card swapped since, a file
    // of that name is that card's, and a driver's call would use up its "another card", which the slot's sign is made of.
    if (status == 0)
    {
        status = fs->ready(io);
    }

    int kind = status < 0 ? status : fs->kind(io, &size);
    if (kind == 1 && size == file->written)
    {
        status = fs->remove(io);
        kind = status < 0 && status != -ENOENT ? status : 0;
    }

    // A file a failure left stays this connection's, so that its end tries again; one of another size has come by other
    // means since, and isn't this transfer's.
    file->open = kind < 0 && kind != -ESTALE;
    return kind < 0 ? kind : 0;
}

// Another transfer starts at path while *file's was left without its commit, cut short: its file would only take room. One
// that can't be removed, as on a card that isn't there any more, is left to its card. 0, or -ESTALE when its slot is path's
// and holds another card.
static int drop_before(const struct paths_fs *fs, struct paths_new_file *file, const struct guard_path *path)
{
    int status = paths_drop_new(fs, file);
    return status == -ESTALE && file->path.device == path->device ? status : 0;
}

int paths_write_new(const struct paths_fs *fs, struct paths_new_file *file, const struct guard_path *path, u32 offset,
                    const u8 *data, u32 length)
{
    char io[PLACE_IO_BYTES];
    int status = paths_io(path, "", io, sizeof(io));
    if (status < 0)
    {
        return status;
    }

    u32 size = 0;
    int ours = paths_is_new_file(file, path);
    if (offset == 0)
    {
        status = ours ? 0 : drop_before(fs, file, path);
        if (status < 0)
        {
            return status;
        }

        int kind = fs->kind(io, &size);
        if (kind < 0)
        {
            return kind;
        }

        if (kind != 0 && !ours)
        {
            return -EEXIST; // only a new file goes straight to its name
        }
    }
    else if (!ours)
    {
        return -EINVAL; // not this connection's file: nothing of that name is touched
    }

    // The name itself is written as a .part is: offset 0 starts it again, and a failed chunk removes it.
    status = paths_write_part(fs, io, offset, data, length);
    file->path = *path;
    if (status == 0)
    {
        file->open = 1;
        file->written = offset + length;
        return 0;
    }

    // A file the failure couldn't remove stays this connection's, so its end tries again; after -ESTALE the file of that
    // name is another card's.
    size = 0;
    file->open = status != -ESTALE && fs->kind(io, &size) == 1;
    file->written = size;
    return status;
}

// A file of 0 bytes, which no chunk writes: its commit makes it, where nothing has its name.
static int make_empty(const struct paths_fs *fs, struct paths_new_file *file, const struct guard_path *path,
                      const char *io)
{
    int status = drop_before(fs, file, path);
    if (status < 0)
    {
        return status;
    }

    u32 size = 0;
    int kind = fs->kind(io, &size);
    if (kind != 0)
    {
        return kind < 0 ? kind : -EEXIST;
    }

    int handle = fs->open_write(io, 1);
    status = handle < 0 ? handle : fs->close(handle);
    if (status == 0)
    {
        kind = fs->kind(io, &size);
        status = kind < 0 ? kind : kind != 1 || size != 0 ? -EIO : 0;
    }

    if (status < 0 && status != -ESTALE)
    {
        fs->remove(io);
    }

    return status;
}

int paths_commit_new(const struct paths_fs *fs, struct paths_new_file *file, const struct guard_path *path, u32 size)
{
    char io[PLACE_IO_BYTES];
    int status = paths_io(path, "", io, sizeof(io));
    if (status < 0)
    {
        return status;
    }

    if (!paths_is_new_file(file, path))
    {
        return size == 0 ? make_empty(fs, file, path, io) : -ENOENT;
    }

    // Each chunk counted only once its close answered, as the card's driver writes a file's last bytes and its folder
    // entry then; so the file holds what came, and its size says whether that is all of it.
    u32 now = 0;
    int kind = fs->kind(io, &now);
    if (kind < 0)
    {
        file->open = kind != -ESTALE;
        return kind;
    }

    if (kind != 1)
    {
        file->open = 0;
        return -ENOENT;
    }

    if (now != size)
    {
        paths_drop_new(fs, file);
        return -EPIPE;
    }

    file->open = 0;
    return 0;
}

int paths_walk_delete(const struct paths_fs *fs, const struct guard_setup *setup, const char *io, const char *wire,
                      int keep)
{
    int status = walk_start(io);
    while (status == 0)
    {
        int is_folder = 0;
        u64 size = 0;
        int found = fs->entry(walk.path, walk.index[walk.depth], walk_name, sizeof(walk_name), &is_folder, &size);
        if (found < 0)
        {
            return found;
        }

        if (found == 0)
        {
            // The folder is done: it goes unless something in it stays.
            int stays = walk.kept[walk.depth];
            if (!stays && (status = fs->rmdir(walk.path)) < 0)
            {
                return status;
            }

            if (walk.depth == 0)
            {
                return stays;
            }

            walk_up();
            if (stays)
            {
                walk.kept[walk.depth] = 1;
                walk.index[walk.depth]++;
            }

            continue;
        }

        status = walk_append();
        if (status < 0)
        {
            break;
        }

        if (is_folder)
        {
            status = walk_down();
            continue;
        }

        char why[GUARD_REASON_MAX];
        enum guard_class here = keep && !ends_with(walk_name, PATHS_BAK)
                                    ? paths_walk_class(setup, walk_wire_of(wire), GUARD_DELETE, why)
                                    : GUARD_FREE;
        if (here == GUARD_NEVER)
        {
            // paths_walk_classify found none before anything was changed; this is never deleted or moved.
            return -EACCES;
        }

        if (keep && (here == GUARD_CONFIRM || ends_with(walk_name, PATHS_BAK)))
        {
            status = here == GUARD_CONFIRM ? paths_keep_as_backup(fs, walk.path) : 0;
            walk_back();
            walk.kept[walk.depth] = 1;
            // A rename may move entries in the listing, so the folder is looked through again from its start;
            // what it finds kept there is passed over again.
            walk.index[walk.depth] = here == GUARD_CONFIRM ? 0 : walk.index[walk.depth] + 1;
        }
        else
        {
            status = fs->remove(walk.path);
            walk_back();
        }
    }

    return status;
}

// --- PATH_TREE ---

static void put_u64(u8 *bytes, u64 value)
{
    put_u32(bytes, (u32)value);
    put_u32(bytes + 4, (u32)(value >> 32));
}

// The wire form of text, a path with its names' bytes (guard_format) into out, which has size bytes: the device as it is,
// each byte of a name but letters, digits, space and _ . - + ( ) as %XX with upper-case hex, as Loadout sends it. 0, or
// -ENAMETOOLONG when it doesn't fit.
static int escape(const char *text, char *out, size_t size)
{
    static const char hex[] = "0123456789ABCDEF";
    const char *colon = strchr(text, ':');
    size_t used = colon != NULL ? (size_t)(colon - text) + 1 : 0;
    if (used >= size)
    {
        return -ENAMETOOLONG;
    }

    memcpy(out, text, used);
    for (const char *c = text + used; *c != '\0'; c++)
    {
        int plain = *c == '/' || guard_char_ok(*c);
        if (used + (plain ? 1 : 3) >= size)
        {
            return -ENAMETOOLONG;
        }

        if (plain)
        {
            out[used++] = *c;
        }
        else
        {
            out[used++] = '%';
            out[used++] = hex[(unsigned char)*c >> 4];
            out[used++] = hex[(unsigned char)*c & 0xF];
        }
    }

    out[used] = '\0';
    return 0;
}

// Whether the PATH commands can name the place whose text (with its names' bytes) is text: its wire form, escaped into
// out (PATHS_PATH_BYTES bytes), is at most 255 bytes, and each name in it keeps the rules for existing names.
static int nameable(const char *text, char *out)
{
    static struct guard_path parsed;
    return escape(text, out, PATHS_PATH_BYTES) == 0 && paths_parse(out, 0, &parsed, NULL) == 0
           && paths_names_fit(&parsed) == 0;
}

static char tree_escaped[PATHS_PATH_BYTES];

// Counts the place whose text is text: a folder as one, a file with its bytes, a big file as big too; one the PATH
// commands can't name only as left out.
static void tree_add(struct paths_tree *tree, const char *text, int is_folder, u64 size)
{
    if (!nameable(text, tree_escaped))
    {
        tree->left_out++;
    }
    else if (is_folder)
    {
        tree->folders++;
    }
    else
    {
        tree->files++;
        tree->bytes += size;
        if (size >= PATHS_BIG_FILE && tree->big_files++ == 0)
        {
            memcpy(tree->first_big, tree_escaped, sizeof(tree->first_big));
        }
    }
}

int paths_tree_start(const struct guard_setup *setup, const char *text, const struct guard_path *path, const char *io,
                     int kind, u64 size, struct paths_tree *tree)
{
    int keep;
    memset(tree, 0, sizeof(*tree));
    tree->class = paths_delete_class(setup, path, &keep, tree->reason);
    if (kind == 1)
    {
        paths_file_rule(setup, path, &tree->class, tree->reason);
    }

    int written = snprintf(tree->text, sizeof(tree->text), "%s", text);
    if (written < 0 || (size_t)written >= sizeof(tree->text) || guard_format(path, tree->wire, sizeof(tree->wire)) != 0)
    {
        return -ENAMETOOLONG;
    }

    // "mc0:/" is the card's root: each place in it adds its '/' and name.
    size_t length = strlen(tree->wire);
    if (ends_in_slash(tree->wire, length))
    {
        tree->wire[length - 1] = '\0';
    }

    if (kind != 2)
    {
        tree_add(tree, tree->wire, 0, size);
        tree->done = 1;
        return 0;
    }

    int status = walk_start(io);
    tree->open = status == 0;
    return status;
}

int paths_tree_walk(const struct paths_fs *fs, const struct guard_setup *setup, struct paths_tree *tree,
                    int (*pause)(void *context, u32 places), void *context)
{
    u32 places = 0;
    int status = 0;
    while (status == 0 && !tree->done)
    {
        int is_folder = 0;
        u64 size = 0;
        int found = fs->entry(walk.path, walk.index[walk.depth], walk_name, sizeof(walk_name), &is_folder, &size);
        if (found <= 0)
        {
            if (found == 0 && walk.depth > 0)
            {
                walk_up();
                walk.index[walk.depth]++;
            }
            else
            {
                status = found;
                tree->done = found == 0;
            }

            continue;
        }

        status = walk_append();
        if (status < 0)
        {
            break;
        }

        // Judged as a delete takes it along, until one is Never; counted whatever its class.
        const char *text = walk_wire_of(tree->wire);
        if (tree->class != GUARD_NEVER)
        {
            char why[GUARD_REASON_MAX];
            enum guard_class here = paths_walk_class(setup, text, GUARD_DELETE, why);
            paths_strictest(&tree->class, tree->reason, here, why);
        }

        tree_add(tree, text, is_folder, size);
        if (is_folder)
        {
            status = walk_down();
        }
        else
        {
            walk_back();
            walk.index[walk.depth]++;
        }

        if (status == 0 && pause != NULL && pause(context, ++places))
        {
            break;
        }
    }

    tree->open = status == 0 && !tree->done;
    return status;
}

int paths_tree_go_on(const struct paths_tree *tree, const char *text, u32 go_on)
{
    if (go_on == 0)
    {
        return 0;
    }

    return go_on == 1 && tree->open && strcmp(tree->text, text) == 0 ? 1 : -EINVAL;
}

void paths_tree_end(struct paths_tree *tree)
{
    tree->open = 0;
}

void paths_tree_reply(const struct paths_tree *tree, u8 *out)
{
    memset(out, 0, PATHS_TREE_REPLY_BYTES);
    put_u64(out, tree->files);
    put_u64(out + 8, tree->folders);
    put_u64(out + 16, tree->bytes);
    put_u32(out + 24, tree->left_out);
    put_u32(out + 28, tree->big_files);
    put_u32(out + 32, tree->done ? 1 : 0);
    put_u32(out + 36, (u32)tree->class);
    memcpy(out + 40, tree->reason, strnlen(tree->reason, PATHS_REASON_BYTES - 1));
    memcpy(out + 40 + PATHS_REASON_BYTES, tree->first_big, strnlen(tree->first_big, PATHS_PATH_BYTES - 1));
}

// --- Memory cards ---

// libmc's sceMcType*: what mcGetInfo says is in a slot. Any other, such as a PocketStation's 3, is another kind.
#define CARD_TYPE_NONE 0
#define CARD_TYPE_PS1 1
#define CARD_TYPE_PS2 2

int paths_card_kind(int result, int type, int *unformatted)
{
    if (type == CARD_TYPE_PS2 && result >= -2)
    {
        // -1 and -2 come once, when a card is put in; 0 is the card the last look found.
        if (result == -1 || result == -2)
        {
            *unformatted = result == -2;
        }

        return *unformatted ? PATHS_CARD_UNFORMATTED : PATHS_CARD_PS2;
    }

    // A PS2 card whose look failed otherwise, as when MCSERV's free count fails. A slot MCMAN finds no card in answers -10
    // and less.
    if (type == CARD_TYPE_PS2 && result > -10)
    {
        return -EIO;
    }

    *unformatted = 0;
    if (type == CARD_TYPE_PS1)
    {
        return PATHS_CARD_PLAYSTATION;
    }

    return type == CARD_TYPE_NONE || type == CARD_TYPE_PS2 ? PATHS_CARD_NONE : PATHS_CARD_OTHER;
}

int paths_card_swapped(int held, int info_result)
{
    switch (info_result)
    {
    case -1:
        return 1;
    case -2:
        return held != PATHS_HELD_UNFORMATTED;
    case 0:
        return held == PATHS_HELD_NONE;
    default:
        return 0;
    }
}

void paths_card_seen(struct paths_cards *cards, int slot, int info_result, int kind)
{
    if (kind < 0)
    {
        return;
    }

    if (cards->seen[slot] && paths_card_swapped(cards->held[slot], info_result))
    {
        cards->swapped[slot] = 1;
    }

    cards->seen[slot] = 1;
    cards->held[slot] = kind == PATHS_CARD_NONE          ? PATHS_HELD_NONE
                        : kind == PATHS_CARD_UNFORMATTED ? PATHS_HELD_UNFORMATTED
                                                         : PATHS_HELD_CARD;
}

void paths_card_changed(struct paths_cards *cards, int slot)
{
    if (cards->seen[slot])
    {
        cards->swapped[slot] = 1;
    }
}

int paths_card_op_status(struct paths_cards *cards, int slot, int status)
{
    if (status == -1)
    {
        paths_card_changed(cards, slot);
    }

    return paths_card_status(status);
}

int paths_card_formattable(const struct paths_cards *cards, int slot, int kind)
{
    if (kind < 0)
    {
        return kind;
    }

    if (kind != PATHS_CARD_PS2 && kind != PATHS_CARD_UNFORMATTED)
    {
        return -ENODEV;
    }

    return paths_card_stale(cards, slot ? GUARD_MC1 : GUARD_MC0);
}

int paths_card_stale(const struct paths_cards *cards, enum guard_device device)
{
    return (device == GUARD_MC0 || device == GUARD_MC1) && cards->swapped[device == GUARD_MC1] ? -ESTALE : 0;
}

void paths_cards_forget(struct paths_cards *cards)
{
    memset(cards, 0, sizeof(*cards));
}

// The setup's look at each slot: one that fails leaves its slot unknown, which the swap sign stands for too.
static void look_at_slots(const struct paths_steps *steps, struct paths_cards *cards, int baseline)
{
    for (int slot = 0; slot < 2; slot++)
    {
        if (steps->look(slot, baseline) < 0)
        {
            cards->swapped[slot] = 1;
        }
    }
}

int paths_find_setup(const struct paths_steps *steps, struct paths_cards *cards)
{
    look_at_slots(steps, cards, 1);
    int status = steps->detect();
    if (status == 0)
    {
        look_at_slots(steps, cards, 0);
    }

    return status;
}

int paths_find_device(const struct paths_steps *steps, struct paths_cards *cards, const struct guard_path *path,
                      int change)
{
    int status = steps->ready(path, change);
    if (status == 0)
    {
        // An install writes through the same driver; path commands wait until it is over, as file commands do.
        status = steps->busy() ? -EBUSY : steps->setup();
    }

    // The setup may have been found just now, after the command's own look at the card.
    return status == 0 && change ? paths_card_stale(cards, path->device) : status;
}

int paths_prepare(const struct paths_steps *steps, struct paths_cards *cards, const struct guard_setup *setup,
                  const char *text, int made, int change, struct guard_path *path, int *exact)
{
    if (paths_parse(text, made, path, exact) != 0)
    {
        return -EINVAL;
    }

    int status = paths_names_fit(path);
    if (status == 0)
    {
        status = paths_find_device(steps, cards, path, change);
    }

    if (status == 0)
    {
        status = steps->exact(text, path, exact == NULL);
    }

    return status < 0 ? status : paths_spelling(setup, text, change, path);
}

void paths_card_info_reply(const int kind[2], const u32 free_kb[2], const struct paths_cards *cards, u8 *out)
{
    memset(out, 0, PATHS_CARD_INFO_BYTES);
    for (int slot = 0; slot < 2; slot++)
    {
        u8 *at = out + slot * 16;
        put_u32(at, (u32)kind[slot]);
        put_u32(at + 4, free_kb[slot]);
        put_u32(at + 12, cards->swapped[slot] ? PATHS_CARD_SWAPPED : 0);
    }
}

int paths_card_request(const u8 *payload, u32 length, u32 *flags, u32 *slot)
{
    *flags = 0;
    *slot = 0;
    if (length != PATHS_CARD_FORMAT_BYTES)
    {
        return -EINVAL;
    }

    *flags = read_u32(payload);
    *slot = read_u32(payload + 4);
    return (*flags & ~PATHS_FLAG_CONFIRMED) != 0 || *slot > 1 ? -EINVAL : 0;
}

#define FORMAT_FMCB "FreeMcBoot starts the PS2 from this card."
#define FORMAT_OSDMENU "OSDMenu starts the PS2 from this card."
#define FORMAT_PS2BBL "PS2BBL starts the PS2 from this card."
#define FORMAT_FUNTUNA "FunTuna starts the PS2 from this card."
#define FORMAT_OPENTUNA "OpenTuna starts the PS2 from this card."
#define FORMAT_START "The PS2 can start from this card: its start-up files are on it."
#define FORMAT_UNREAD "Loadout can't read this card's folders, so it can't be sure nothing on it starts the PS2."

// What stops a card's format, by the folder it is in ("" for the card's root, else SYS-CONF or BOOT) and its name in any
// case, where '?' stands for any one character and a leading '*' for any start. The first row a card holds gives the
// reason: a launcher's own files before the folders several of them use.
static const struct
{
    const char *folder;
    const char *name;
    const char *reason;
} format_stops[] = {
    {"SYS-CONF", "FREEMCB.CNF", FORMAT_FMCB},
    {"SYS-CONF", "*.dat", FORMAT_FMCB}, // a multi-install's records
    {"SYS-CONF", "OSDMENU.CNF", FORMAT_OSDMENU},
    {"SYS-CONF", "osdsys.bin", FORMAT_OSDMENU},
    {"SYS-CONF", "PS2BBL.INI", FORMAT_PS2BBL},
    {"", "PS2BBL.INI", FORMAT_PS2BBL},
    {"", "PS2BBL", FORMAT_PS2BBL},
    {"BOOT", "CONFIG.INI", FORMAT_PS2BBL},
    {"BOOT", "FUNTUNA.CNF", FORMAT_FUNTUNA},
    {"", "BXEXEC-FUNTUNA", FORMAT_FUNTUNA},
    {"", "OPENTUNA", FORMAT_OPENTUNA},
    {"", "BXEXEC-OPENTUNA", FORMAT_OPENTUNA},
    {"", "FORTUNA", "FortuNa starts the PS2 from this card."},
    {"SYS-CONF", "FREEHDB.CNF", "Free HDBoot reads its settings from this card."},
    {"SYS-CONF", "*.IRX", FORMAT_FMCB},
    {"SYS-CONF", "*.ELF", FORMAT_FMCB},
    {"", "B?EXEC-DVDPLAYER", "The PS2's DVD player update is on this card, and the PS2 starts it from there."},
    {"", "B?EXEC-SYSTEM", FORMAT_START}, // ProtoPwn's OSBROWS is in BIEXEC-SYSTEM
};

// The folders of a card the rule looks into.
static const char *const format_folders[] = {"SYS-CONF", "BOOT"};

// Whether a card's name is pattern (a row's name, or a folder's of format_folders), judged without the dots and spaces the
// name ends in (guard_bare_length), as the guard judges a card's names in that form too, so BAEXEC-SYSTEM. is the row's.
static int format_name_is(const char *name, const char *pattern)
{
    size_t length = guard_bare_length(name, strlen(name));
    if (pattern[0] == '*')
    {
        size_t suffix = strlen(pattern + 1);
        return length >= suffix && strncasecmp(name + length - suffix, pattern + 1, suffix) == 0;
    }

    size_t at = 0;
    for (; pattern[at] != '\0'; at++)
    {
        if (at == length
            || (pattern[at] != '?' && tolower((unsigned char)name[at]) != tolower((unsigned char)pattern[at])))
        {
            return 0;
        }
    }

    return at == length;
}

static char format_io[WALK_PATH_BYTES];
static char format_name[WALK_NAME_BYTES];

// Looks through the folder at io, folder being "" for the card's root or a name in format_folders: *best keeps the first
// row of format_stops an entry matches (format_name_is), and the root's folders of those names (in any case, as a card
// tells cases apart and "sys-conf" is a folder of its own, and with dots or spaces after them) are looked through at
// once. 0; 1 when such a folder can't be listed, or -ESTALE when its listing answers so; or the negative errno of io's
// own listing, with *listed the entries it gave before.
static int format_scan(const struct paths_fs *fs, const char *io, const char *folder, size_t *best, u32 *listed)
{
    for (*listed = 0;; (*listed)++)
    {
        int is_folder = 0;
        u64 size = 0;
        int found = fs->entry(io, *listed, format_name, sizeof(format_name), &is_folder, &size);
        if (found <= 0)
        {
            return found;
        }

        for (size_t i = 0; i < *best; i++)
        {
            if (strcmp(format_stops[i].folder, folder) == 0 && format_name_is(format_name, format_stops[i].name))
            {
                *best = i;
            }
        }

        for (size_t i = 0; folder[0] == '\0' && is_folder && i < COUNT(format_folders); i++)
        {
            if (format_name_is(format_name, format_folders[i]))
            {
                char inner[WALK_PATH_BYTES];
                u32 inside = 0;
                int written = snprintf(inner, sizeof(inner), "%s%s", io, format_name);
                int status = written < 0 || (size_t)written >= sizeof(inner)
                                 ? 1
                                 : format_scan(fs, inner, format_folders[i], best, &inside);
                if (status != 0)
                {
                    return status == -ESTALE ? -ESTALE : 1;
                }

                break;
            }
        }
    }
}

// Whether a path the setup lists is on the card at device: 1 when one is, 0 when none is. With fs, the path must also be
// there now (fs->kind): one whose look fails counts as there, and a look that answers -ESTALE (another card put in) is
// the answer.
static int format_listed(const struct paths_fs *fs, const struct guard_path *list, int count, enum guard_device device)
{
    for (int i = 0; i < count; i++)
    {
        u32 size = 0;
        if (list[i].device != device)
        {
            continue;
        }

        int kind = 1;
        if (fs != NULL && paths_io(&list[i], "", format_io, sizeof(format_io)) == 0)
        {
            kind = fs->kind(format_io, &size);
        }

        if (kind != 0)
        {
            return kind == -ESTALE ? -ESTALE : 1;
        }
    }

    return 0;
}

// What the setup found on the card in slot: a reason that refuses its format, or NULL.
static const char *format_setup_finds(const struct guard_setup *setup, int slot)
{
    if (setup->card_multi_install[slot])
    {
        return FORMAT_FMCB;
    }

    return setup->card_icon_exploit[slot] || setup->card_opentuna[slot] || setup->card_system_update[slot] ? FORMAT_START
                                                                                                           : NULL;
}

int paths_card_format_rule(const struct paths_fs *fs, const struct guard_setup *setup, int slot, int *unformatted,
                           char *reason)
{
    static const char *const roots[] = {"mc0:/", "mc1:/"};
    set_reason(reason, "");
    if (slot != 0 && slot != 1)
    {
        return -EINVAL;
    }

    enum guard_device device = slot ? GUARD_MC1 : GUARD_MC0;
    int configs = list_count(setup->config_count, COUNT(setup->configs));
    const char *found = format_setup_finds(setup, slot);
    size_t best = COUNT(format_stops);
    u32 listed = 0;
    int status = format_scan(fs, roots[slot], "", &best, &listed);
    if (status == -ESTALE)
    {
        return -ESTALE;
    }

    // A card the slot holds as unformatted, whose top folder MCMAN answers so, holds nothing the PS2 could start; but what
    // the setup found on the slot's card, which an unformatted card can't hold, comes first, and a launcher's settings
    // the setup read there say the card then was another.
    if (*unformatted && status == PATHS_NOT_FORMATTED && listed == 0)
    {
        if (found != NULL)
        {
            set_reason(reason, found);
            return -EACCES;
        }

        return format_listed(NULL, setup->configs, configs, device) ? -ESTALE : 0;
    }

    // A card held as unformatted whose top folder lists is another card, whose -1 went to another of MCMAN's answers.
    if (*unformatted && status >= 0)
    {
        *unformatted = 0;
        return -ESTALE;
    }

    if (status != 0)
    {
        set_reason(reason, FORMAT_UNREAD);
        return -EACCES;
    }

    if (best < COUNT(format_stops))
    {
        set_reason(reason, format_stops[best].reason);
        return -EACCES;
    }

    // What the setup found on this card, and the launchers' files it names there.
    if (found != NULL)
    {
        set_reason(reason, found);
        return -EACCES;
    }

    int there = format_listed(fs, setup->never, list_count(setup->never_count, COUNT(setup->never)), device);
    if (there == 1)
    {
        set_reason(reason, "A launcher loads a driver from this card when the PS2 starts.");
    }
    else if (there == 0 && (there = format_listed(fs, setup->configs, configs, device)) == 1)
    {
        set_reason(reason, "A launcher reads its settings from this card.");
    }

    return there < 0 ? there : reason[0] != '\0' ? -EACCES : 0;
}

// --- Times ---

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

u32 paths_seconds(const u8 time[8])
{
    unsigned second = time[1], minute = time[2], hour = time[3], day = time[4], month = time[5];
    unsigned year = (unsigned)time[6] | (unsigned)time[7] << 8;
    if (year < 2000 || year > 2136 || month < 1 || month > 12 || day < 1 || day > month_days(month, year)
        || hour > 23 || minute > 59 || second > 59)
    {
        return 0;
    }

    unsigned long long days = day - 1;
    for (unsigned y = 2000; y < year; y++)
    {
        days += leap(y) ? 366 : 365;
    }

    for (unsigned m = 1; m < month; m++)
    {
        days += month_days(m, year);
    }

    unsigned long long seconds = ((days * 24 + hour) * 60 + minute) * 60 + second;
    const unsigned long long japan = 9 * 60 * 60;
    if (seconds < japan)
    {
        return 0;
    }

    seconds -= japan;
    return seconds > 0xFFFFFFFFull ? 0xFFFFFFFFu : (u32)seconds;
}

void paths_card_time(u32 seconds, u8 time[8])
{
    unsigned long long left = (unsigned long long)seconds + 9 * 60 * 60;
    unsigned second = (unsigned)(left % 60);
    left /= 60;
    unsigned minute = (unsigned)(left % 60);
    left /= 60;
    unsigned hour = (unsigned)(left % 24);
    left /= 24;
    unsigned year = 2000;
    while (left >= (leap(year) ? 366u : 365u))
    {
        left -= leap(year) ? 366u : 365u;
        year++;
    }

    unsigned month = 1;
    while (left >= month_days(month, year))
    {
        left -= month_days(month, year);
        month++;
    }

    time[0] = 0;
    time[1] = (u8)second;
    time[2] = (u8)minute;
    time[3] = (u8)hour;
    time[4] = (u8)(left + 1);
    time[5] = (u8)month;
    time[6] = (u8)(year & 0xFF);
    time[7] = (u8)(year >> 8);
}

// --- PATH_SETINFO ---

int paths_setinfo_rule(const struct guard_setup *setup, const struct guard_path *path, u32 mode, u32 flags, char *reason)
{
    set_reason(reason, "");
    if (!on_card(path))
    {
        return -ENOTSUP;
    }

    if (path->inner[0] == '\0' || (mode & ~PATHS_CARD_PERMISSIONS) != 0)
    {
        return -EINVAL;
    }

    // A mode decides whether the entry, and all a folder holds, can be read: it is set only where the place is nothing but
    // the card's question, judged as a delete takes the place along (a folder with the strictest protected place the
    // launchers' lists name inside it), so no launcher's file loses its read bit, even with a yes.
    if (mode != 0 && judge(setup, forms_of(path), GUARD_DELETE, 1, reason) != GUARD_FREE)
    {
        return -EACCES;
    }

    return paths_status(paths_classify(setup, path, GUARD_WRITE, reason), flags);
}

int paths_setinfo_found(const struct guard_setup *setup, const struct guard_path *path, int kind, u32 mode, u32 flags,
                        char *reason)
{
    // What was found first: a file at a multi-install card's root is Never whatever the flags say.
    int status = paths_found_rule(setup, path, kind, reason);
    return status < 0 ? status : paths_setinfo_rule(setup, path, mode, flags, reason);
}

int paths_setinfo_inside(const struct paths_fs *fs, const struct guard_setup *setup, const struct guard_path *path,
                         const char *io, char *reason)
{
    char wire[GUARD_PATH_MAX + 1];
    enum guard_class inside = GUARD_FREE;
    set_reason(reason, "");
    if (guard_format(path, wire, sizeof(wire)) != 0)
    {
        return -ENAMETOOLONG;
    }

    int status = paths_walk_classify(fs, setup, io, wire, NULL, GUARD_DELETE, &inside, reason);
    if (status < 0)
    {
        return status;
    }

    return inside == GUARD_FREE ? 0 : -EACCES;
}

u16 paths_card_mode(u16 now, u32 mode)
{
    return (u16)((now & ~PATHS_CARD_PERMISSIONS) | (mode & PATHS_CARD_PERMISSIONS));
}

// --- ELF_SAVE ---

// The file sits directly in Loadout Bay's folder in OPL's partition, where files.c puts it.
static int in_bay_folder(const struct guard_setup *setup, const struct guard_path *path)
{
    char folder[16 + sizeof(BAY_FOLDER)];
    snprintf(folder, sizeof(folder), "%s" BAY_FOLDER "/", opl_prefix(setup));
    size_t length = (size_t)(last_name(path->inner) - path->inner);
    return in_opl_partition(setup, path) && length == strlen(folder) && strncasecmp(path->inner, folder, length) == 0;
}

int paths_save_target(const struct guard_setup *setup, const char *start_path)
{
    // On the hard disk or the stick only, not on a memory card.
    char wire[GUARD_PATH_MAX + 64];
    struct guard_path target;
    if (!config_wire_path(start_path, wire, sizeof(wire)) || guard_parse(wire, &target) != 0 || target.inner[0] == '\0' ||
        (target.device != GUARD_HDD && target.device != GUARD_MASS))
    {
        return -EPERM;
    }

    if (strcasecmp(last_name(target.inner), BAY_ELF) != 0 && !in_bay_folder(setup, &target))
    {
        return -EPERM;
    }

    // Not the scope rule of the PATH commands, nor the protection of Loadout Bay's own folder: the boot rules,
    // of which only Never refuses. Loadout Bay's own file is Confirm when a launcher starts it (its own launcher
    // entry) or a launcher's settings couldn't be read; saving over it is safe, as the new copy has already
    // started and the old one stays as the .bak.
    return guard_classify_boot(setup, &target, NULL, 0) != GUARD_NEVER ? 0 : -EPERM;
}

// --- On the console ---

#ifdef _EE

_Static_assert(MODE_KINDS == FIO_S_IFMT && MODE_FOLDER == FIO_S_IFDIR,
               "paths_is_folder's bits are iox_stat.h's");

// "pfs0:/" or "mass0:/", a path of at most 255 bytes, and a suffix.
#define IO_BYTES 288

static int known;
static struct guard_setup setup;
static char info[SETUP_INFO_MAX];
// The swap sign of each memory card slot, for this connection (paths_card_seen).
static struct paths_cards cards;

static int card_look(int port, u32 *free_kb, int baseline);
static void card_changed(int port);

// The file whose <name>.part the last PATH_WRITE of this connection started, until its commit or a failed write:
// paths_close deletes that .part when the connection ends without its commit, and PATH_DELETE takes it without a
// yes, as the write that made it was judged with it.
static struct guard_path part_file;
static int part_open;
// The file this connection's PATH_WRITE writes with the new card file flag, until its commit (paths_write_new): the
// connection's end and PATH_DELETE take it as they take the .part.
static struct paths_new_file new_file;

// A look at a slot as the setup is found (paths_find_setup).
static int setup_look(int slot, int baseline)
{
    return card_look(slot, NULL, baseline);
}

// Reads the setup. A read that met MCMAN's "another card" is its slot's swap sign (setup_card_changed), as a later look's
// or a command's operation's on the card (card_status) is.
static int detect_setup(void)
{
    int status = setup_detect(&setup, info, sizeof(info));
    for (int port = 0; status == 0 && port < 2; port++)
    {
        if (setup_card_changed(port))
        {
            card_changed(port);
        }
    }

    return status;
}

static int device_ready(const struct guard_path *path, int change);
static int ensure_setup(void);
static int exact_names(const char *text, const struct guard_path *path, int last);
static const struct paths_steps steps = {device_ready, install_busy, ensure_setup, setup_look, detect_setup, exact_names};

// The setup is found at the first PATH command of a connection and kept until paths_close.
static int ensure_setup(void)
{
    if (known)
    {
        return 0;
    }

    int status = paths_find_setup(&steps, &cards);
    known = status == 0;
    return status;
}

// fileXio's own -EACCES or -ECANCELED would read as the guard's refusal, which carries a reason; a memory card that
// isn't formatted is no formatted card in the slot.
static int io_status(int status)
{
    if (status == PATHS_NOT_FORMATTED)
    {
        return -ENODEV;
    }

    return status == -EACCES || status == -ECANCELED ? -EIO : status;
}

// --- Devices ---

// libmc's answers land here when its call ends, so they are not on a stack.
static int card_ready;
static int card_type;
static int card_free;
static int card_format;
// Per slot, whether the card there was last found unformatted (paths_card_kind). MCMAN may say so only at the first look
// after the card is put in, which may have been in an earlier connection, so it is kept as long as Loadout Bay runs.
static int card_unformatted[2];

// Another card is in the slot (port 0 or 1), as an operation found: the slot's swap sign (paths_card_changed). MCMAN's
// -1 means a formatted card, so the slot doesn't hold an unformatted one any more.
static void card_changed(int port)
{
    card_unformatted[port] = 0;
    paths_card_changed(&cards, port);
}

// A memory card file operation's result in the slot as an errno (paths_card_op_status): MCMAN's -1, another card put in,
// is the slot's swap sign and -ESTALE.
static int card_status(int port, int status)
{
    if (status == -1)
    {
        card_unformatted[port] = 0;
    }

    return paths_card_op_status(&cards, port, status);
}

// A driver's result as an errno, by the name fileXio was given: memory cards and the stick have their own codes.
static int device_status(const char *io, int status)
{
    if (strncmp(io, "mc", 2) == 0)
    {
        return card_status(io[2] == '1', status);
    }

    return strncmp(io, "mass", 4) == 0 ? paths_stick_status(status) : status;
}

// Looks at the slot (port 0 or 1) with libmc's mcGetInfo through the BIOS's MCSERV, which main.c loads: the kind of card
// there (PATHS_CARD_*), with its free KB in *free_kb (0 but on a formatted PS2 card) when free_kb isn't NULL; MCSERV
// counts the free clusters (PATHS_CARD_CLUSTER, 1 KiB each) over the card's FAT only then. A negative errno when the
// look fails. The answer counts for the swap sign once the slot has its baseline, which a look with baseline (the
// setup's) takes; before, nothing was read from the card in this connection.
static int card_look(int port, u32 *free_kb, int baseline)
{
    if (!card_ready)
    {
        if (mcInit(MC_TYPE_MC) < 0)
        {
            return -ENODEV;
        }

        card_ready = 1;
    }

    // 0 the same card as at the last look, -1 another formatted one, -2 an unformatted one, -10 and less none. The format
    // flag the BIOS's MCSERV gives through libmc is that answer's, so it says nothing more.
    int result = 0;
    card_type = 0;
    card_free = 0;
    if (mcGetInfo(port, 0, &card_type, free_kb != NULL ? &card_free : NULL, &card_format) != 0
        || mcSync(0, NULL, &result) < 0)
    {
        return -EIO;
    }

    int kind = paths_card_kind(result, card_type, &card_unformatted[port]);
    if (baseline || cards.seen[port])
    {
        paths_card_seen(&cards, port, result, kind);
    }

    if (free_kb != NULL)
    {
        *free_kb = kind == PATHS_CARD_PS2 && card_free > 0 ? (u32)card_free : 0;
    }

    return kind;
}

// Whether a formatted PS2 memory card is in the slot: -ENODEV for no card, an unformatted one or another kind; with
// change, -ESTALE for one swapped since the setup was found.
static int card_ready_for(int port, int change, u32 *free_kb)
{
    int kind = card_look(port, free_kb, 0);
    if (kind < 0)
    {
        return kind;
    }

    if (kind != PATHS_CARD_PS2)
    {
        return -ENODEV;
    }

    return change ? paths_card_stale(&cards, port ? GUARD_MC1 : GUARD_MC0) : 0;
}

// Whether path's device is there: the hard disk, a formatted PS2 memory card (not swapped since the setup was found when
// the command changes something there), or a stick whose root opens.
static int device_ready(const struct guard_path *path, int change)
{
    if (path->device == GUARD_HDD)
    {
        return disk_ready() ? 0 : -ENODEV;
    }

    if (path->device != GUARD_MASS)
    {
        return card_ready_for(path->device == GUARD_MC1, change, NULL);
    }

    int dir = fileXioDopen("mass0:/");
    if (dir < 0)
    {
        return -ENODEV;
    }

    fileXioDclose(dir);
    return 0;
}

// How a command takes its path: it only reads there, it changes what is there, or it makes the path's last name, which
// on a memory card may be odd for PATH_MKDIR and the new card file flag (PATHS_MADE_ON_CARD).
enum use
{
    USE_READ,
    USE_CHANGE,
    USE_MAKE,
    USE_MAKE_ON_CARD
};

// Parses a path for a command, finds its device and the setup, its escaped names on the stick (the last one too unless
// exact says the command finds it itself) and the spelling it acts on (paths_prepare).
static int prepare(const char *text, enum use use, struct guard_path *path, int *exact)
{
    int made = use == USE_MAKE ? PATHS_MADE : use == USE_MAKE_ON_CARD ? PATHS_MADE_ON_CARD : PATHS_EXISTING;
    return paths_prepare(&steps, &cards, &setup, text, made, use != USE_READ, path, exact);
}

// Mounts path's partition at pfs0:, read-only unless the command changes something there or it is OPL's,
// which the file commands mount read-write too. files.c keeps a mount that is already right. Memory cards and
// the stick need no mount.
static int mount_for(const struct guard_path *path, int change)
{
    if (path->device != GUARD_HDD)
    {
        return 0;
    }

    return files_mount_partition(path->partition, change || strcmp(path->partition, setup.opl_partition) == 0);
}

// PFS keeps writes in its buffers until it is flushed. The memory card's driver writes a file's last bytes when
// it is closed, and FatFs at each close and name change.
static void sync_device(const struct guard_path *path)
{
    if (path->device == GUARD_HDD)
    {
        fileXioSync("pfs0:", FXIO_WAIT);
    }
}

// Whether path is the file whose .part this connection has open.
static int is_part_file(const struct guard_path *path)
{
    return part_open && path->device == part_file.device && strcmp(path->partition, part_file.partition) == 0
           && strcmp(path->inner, part_file.inner) == 0;
}

// A write that fails ends its transfer, as Loadout sends no more chunks of it: the .part would only take room.
static void remove_part(const struct guard_path *path, const char *part)
{
    fileXioRemove(part);
    sync_device(path);
    if (is_part_file(path))
    {
        part_open = 0;
    }
}

// --- Files ---

// The folder a walk reads, kept open while it asks for the entries in order, so a folder of many files is
// read once; asking for another folder or another entry, or changing anything, closes it first.
static struct
{
    int dir;
    u32 next;
    char folder[1024];
} listing = {-1, 0, ""};

static void listing_close(void)
{
    if (listing.dir >= 0)
    {
        fileXioDclose(listing.dir);
        listing.dir = -1;
    }
}

static int io_entry(const char *folder, u32 index, char *name, size_t name_size, int *is_folder, u64 *size)
{
    if (listing.dir < 0 || index != listing.next || strcmp(folder, listing.folder) != 0)
    {
        listing_close();
        if (strlen(folder) >= sizeof(listing.folder))
        {
            return -ENAMETOOLONG;
        }

        listing.dir = fileXioDopen(folder);
        if (listing.dir < 0)
        {
            int status = listing.dir;
            listing.dir = -1;
            return device_status(folder, status);
        }

        strcpy(listing.folder, folder);
        listing.next = 0;
    }

    iox_dirent_t entry;
    int result;
    while ((result = fileXioDread(listing.dir, &entry)) > 0)
    {
        if (strcmp(entry.name, ".") == 0 || strcmp(entry.name, "..") == 0 || listing.next++ < index)
        {
            continue;
        }

        snprintf(name, name_size, "%s", entry.name);
        *is_folder = paths_is_folder(strncmp(folder, "mc", 2) == 0, entry.stat.mode);
        *size = (u64)entry.stat.hisize << 32 | entry.stat.size;
        return 1;
    }

    listing_close();
    return device_status(folder, result);
}

// A name on a memory card, looked up in its folder's listing: the BIOS's MCMAN answers a stat of a name that
// isn't there with 0 and no data (PCSX2, 2026-11-26), and opens a folder as a file and a file as a folder.
static int card_kind(const char *io, u32 *size)
{
    const char *slash = strrchr(io, '/');
    if (slash == NULL || slash[1] == '\0')
    {
        return 2; // "mcN:/", the card's root
    }

    // The folder, "mcN:/" itself for a name at the root, and the name.
    char folder[IO_BYTES];
    size_t length = (size_t)(slash - io) + (slash == io + 4 ? 1 : 0);
    if (length >= sizeof(folder))
    {
        return -ENAMETOOLONG;
    }

    memcpy(folder, io, length);
    folder[length] = '\0';
    listing_close();
    int dir = fileXioDopen(folder);
    if (dir < 0)
    {
        int status = device_status(io, dir);
        return status == -ENOENT ? 0 : status;
    }

    int found = 0;
    int result;
    iox_dirent_t entry;
    while (found == 0 && (result = fileXioDread(dir, &entry)) > 0)
    {
        if (strcmp(entry.name, slash + 1) == 0)
        {
            found = paths_is_folder(1, entry.stat.mode) ? 2 : 1;
            *size = entry.stat.size;
        }
    }

    fileXioDclose(dir);
    return found != 0 ? found : result < 0 ? device_status(io, result) : 0;
}

// 0 when nothing has that name, 1 for a file (with its size, 64-bit), 2 for a folder, or a negative errno.
static int io_kind_size(const char *io, u64 *size)
{
    if (strncmp(io, "mc", 2) == 0)
    {
        u32 card_size = 0;
        int kind = card_kind(io, &card_size);
        *size = card_size;
        return kind;
    }

    iox_stat_t stat;
    int status = device_status(io, fileXioGetStat(io, &stat));
    if (status == -ENOENT)
    {
        return 0;
    }

    if (status < 0)
    {
        return status;
    }

    *size = (u64)stat.hisize << 32 | stat.size;
    return FIO_S_ISDIR(stat.mode) ? 2 : 1;
}

// As io_kind_size, with a size of 4 GiB or more as 0xFFFFFFFF.
static int io_kind(const char *io, u32 *size)
{
    u64 whole = 0;
    int kind = io_kind_size(io, &whole);
    *size = whole > 0xFFFFFFFFu ? 0xFFFFFFFFu : (u32)whole;
    return kind;
}

static int io_remove(const char *path)
{
    listing_close();
    return device_status(path, fileXioRemove(path));
}

static int io_rmdir(const char *path)
{
    listing_close();
    return device_status(path, fileXioRmdir(path));
}

static int io_rename(const char *from, const char *to)
{
    listing_close();
    return device_status(from, fileXioRename(from, to));
}

static u8 copy_buffer[PATHS_CHUNK_MAX] __attribute__((aligned(64)));

// A memory card's copy of a file: a new file (the card's driver cuts a file opened for writing short anyway),
// whose bytes and size are checked; on a failure it is deleted.
static int io_copy(const char *from, const char *to)
{
    listing_close();
    u32 size = 0;
    int kind = io_kind(from, &size);
    if (kind != 1)
    {
        return kind < 0 ? kind : kind == 0 ? -ENOENT : -EISDIR;
    }

    int status = io_remove(to);
    if (status < 0 && status != -ENOENT)
    {
        return status;
    }

    int in = fileXioOpen(from, FIO_O_RDONLY);
    if (in < 0)
    {
        return device_status(from, in);
    }

    int out = fileXioOpen(to, FIO_O_WRONLY | FIO_O_CREAT, 0666);
    if (out < 0)
    {
        fileXioClose(in);
        return device_status(to, out);
    }

    u32 copied = 0;
    status = 0;
    for (;;)
    {
        int count = fileXioRead(in, copy_buffer, sizeof(copy_buffer));
        if (count <= 0)
        {
            status = count < 0 ? device_status(from, count) : 0;
            break;
        }

        // A full card writes short.
        int written = fileXioWrite(out, copy_buffer, count);
        if (written != count)
        {
            status = written < 0 ? device_status(to, written) : -ENOSPC;
            break;
        }

        copied += (u32)count;
    }

    fileXioClose(in);
    int closed = fileXioClose(out);
    if (status == 0 && closed < 0)
    {
        status = device_status(to, closed);
    }

    // The copy has every byte of the file, and its folder lists it with that size.
    u32 copy_size = 0;
    if (status == 0 && (copied != size || io_kind(to, &copy_size) != 1 || copy_size != size))
    {
        status = -EIO;
    }

    if (status < 0)
    {
        fileXioRemove(to);
    }

    return status;
}

// The room is asked for only before a change on a card, which a card swapped meanwhile doesn't get.
static int io_room(const char *path, u32 *free_bytes)
{
    u32 free_kb = 0;
    int status = card_ready_for(path[2] == '1', 1, &free_kb);
    *free_bytes = free_kb * PATHS_CARD_CLUSTER;
    return status;
}

// A look at the slot of a path on a memory card, before a change there.
static int io_ready(const char *path)
{
    return card_ready_for(path[2] == '1', 1, NULL);
}

// The name of the file open for writing, whose device's statuses its handle's calls give.
static char write_io[IO_BYTES];

static int io_open_write(const char *path, int create)
{
    listing_close();
    snprintf(write_io, sizeof(write_io), "%s", path);
    int fd = fileXioOpen(path, FIO_O_WRONLY | (create ? FIO_O_CREAT : 0), 0666);
    return fd < 0 ? device_status(path, fd) : fd;
}

static int io_size_so_far(int handle)
{
    int end = fileXioLseek(handle, 0, SEEK_END);
    return end < 0 ? device_status(write_io, end) : end;
}

_Static_assert(FILEXIO_DEFAULT_RW_BUFFER_SIZE == PATHS_CARD_PIECE, "fileXio's buffer is a memory card's piece.");

static int io_write(int handle, const u8 *data, u32 length)
{
    int written = fileXioWrite(handle, (void *)data, (int)length);
    return written < 0 ? device_status(write_io, written) : written;
}

// A memory card's driver answers a close with a count; only a negative answer is a failure.
static int io_close(int handle)
{
    int closed = fileXioClose(handle);
    return closed < 0 ? device_status(write_io, closed) : 0;
}

// The hard disk and the stick rename; a memory card copies, with its room checked first.
static const struct paths_fs disk_access = {io_entry, io_remove, io_rmdir, io_rename, io_kind, NULL, NULL,
                                            io_open_write, io_size_so_far, io_write, io_close, NULL};
static const struct paths_fs card_access = {io_entry, io_remove, io_rmdir, NULL, io_kind, io_copy, io_room,
                                            io_open_write, io_size_so_far, io_write, io_close, io_ready};

static const struct paths_fs *access_for(const struct guard_path *path)
{
    return path->device == GUARD_MC0 || path->device == GUARD_MC1 ? &card_access : &disk_access;
}

// The kind of the entry at io found by its exact bytes in its folder's listing (paths_exact_kind), for a path whose
// last name is escaped; the listing is closed after.
static int exact_kind(const struct guard_path *path, const char *io)
{
    int kind = paths_exact_kind(access_for(path), io);
    listing_close();
    return kind;
}

// Whether the stick lists each escaped name of a path by its exact bytes (paths_exact_names); the listing is closed after.
static int exact_names(const char *text, const struct guard_path *path, int last)
{
    int status = paths_exact_names(access_for(path), text, path, last);
    listing_close();
    return io_status(status);
}

// libmc's name of a path on a memory card: '/', the path in the card, and suffix. 0, or -ENAMETOOLONG.
static int card_name(const struct guard_path *path, const char *suffix, char *out, size_t size)
{
    int written = snprintf(out, size, "/%s%s", path->inner, suffix);
    return written < 0 || (size_t)written >= size ? -ENAMETOOLONG : 0;
}

// The entries one mcGetDir call gives a listing's modes; libmc's RPC writes them in the EE's memory, 64 bytes each.
#define CARD_TABLE_ENTRIES 32
static sceMcTblGetDir card_table[CARD_TABLE_ENTRIES];

// Gives the count entries at out, a page of the card folder at path, their modes (paths_list_mode) from libmc's mcGetDir
// through the BIOS's MCSERV, as fileXio keeps only the kind and the read, write and execute bits of an older driver's
// modes. 0; -ESTALE when the card's driver says another card was put in (the slot's swap sign), as for any read; any other
// failure leaves the modes 0, which Loadout reads as not given.
static int card_modes(const struct guard_path *path, u8 *out, u32 count)
{
    int port = path->device == GUARD_MC1;
    char pattern[IO_BYTES];
    if (count == 0 || card_name(path, path->inner[0] != '\0' ? "/*" : "*", pattern, sizeof(pattern)) < 0)
    {
        return 0;
    }

    u32 cursor = 0;
    for (unsigned more = 0;; more = 1)
    {
        int result = 0;
        if (mcGetDir(port, 0, pattern, more, CARD_TABLE_ENTRIES, card_table) != 0 || mcSync(0, NULL, &result) < 0)
        {
            return 0;
        }

        if (result < 0)
        {
            int status = card_status(port, result);
            return status == -ESTALE ? status : 0;
        }

        for (int i = 0; i < result && i < CARD_TABLE_ENTRIES; i++)
        {
            // A name of 32 bytes fills the field without a NUL.
            char name[sizeof(card_table[i].EntryName) + 1];
            memcpy(name, card_table[i].EntryName, sizeof(card_table[i].EntryName));
            name[sizeof(name) - 1] = '\0';
            paths_list_mode(path->device, out, count, name, card_table[i].AttrFile, &cursor);
        }

        if (result < CARD_TABLE_ENTRIES)
        {
            return 0;
        }
    }
}

// The mode MCMAN keeps for the entry at path, by mcGetDir of its own name, or a negative errno.
static int card_entry_mode(const struct guard_path *path)
{
    int port = path->device == GUARD_MC1;
    char name[IO_BYTES];
    int result = 0;
    int status = card_name(path, "", name, sizeof(name));
    if (status == 0 && (mcGetDir(port, 0, name, 0, 1, card_table) != 0 || mcSync(0, NULL, &result) < 0))
    {
        status = -EIO;
    }

    if (status < 0)
    {
        return status;
    }

    return result < 0 ? card_status(port, result) : result == 0 ? -ENOENT : card_table[0].AttrFile;
}

int paths_console_info(u8 *out, u32 *out_length)
{
    int status = ensure_setup();
    if (status < 0)
    {
        return status;
    }

    size_t length = strlen(info);
    memcpy(out, info, length);
    *out_length = (u32)length;
    return 0;
}

int paths_list(const char *text, u32 flags, u32 first, u8 *out, u32 *total, u32 *count)
{
    *total = 0;
    *count = 0;
    struct guard_path path;
    char folder[IO_BYTES];
    int status = prepare(text, USE_READ, &path, NULL);
    if (status == 0)
    {
        status = paths_io(&path, "", folder, sizeof(folder));
    }

    if (status == 0)
    {
        status = mount_for(&path, 0);
    }

    // A memory card opens a file as a folder, which then can't be read: a file is no folder.
    u32 size = 0;
    int kind = status < 0 || path.device == GUARD_HDD || path.device == GUARD_MASS ? 2 : io_kind(folder, &size);
    if (status == 0 && kind != 2)
    {
        status = kind < 0 ? kind : kind == 0 ? -ENOENT : -ENOTDIR;
    }

    if (status < 0)
    {
        return io_status(status);
    }

    int dir = fileXioDopen(folder);
    if (dir < 0)
    {
        return io_status(device_status(folder, dir));
    }

    int result;
    iox_dirent_t entry;
    while ((result = fileXioDread(dir, &entry)) > 0)
    {
        paths_list_add(entry.name, flags, paths_is_folder(on_card(&path), entry.stat.mode),
                       entry.stat.hisize != 0 ? 0xFFFFFFFFu : entry.stat.size,
                       paths_entry_seconds(path.device, entry.stat.mtime), first, out, total, count);
    }

    fileXioDclose(dir);
    if (result < 0)
    {
        return io_status(device_status(folder, result));
    }

    return on_card(&path) ? io_status(card_modes(&path, out, *count)) : 0;
}

int paths_class(const char *text, u8 *out, u32 *out_length)
{
    struct guard_path path;
    if (paths_parse(text, 0, &path, NULL) != 0)
    {
        return -EINVAL;
    }

    int status = ensure_setup();
    if (status < 0)
    {
        return status;
    }

    // The class of a write, which the write itself would refuse when it gets -EINVAL here.
    status = paths_spelling(&setup, text, 1, &path);
    if (status < 0)
    {
        return status;
    }

    char reason[GUARD_REASON_MAX];
    enum guard_class class = paths_write_class(&setup, &path, reason);
    memset(out, 0, PATHS_CLASS_REPLY_BYTES);
    wire_write_u32(out, (u32)class);
    memcpy(out + 4, reason, strnlen(reason, PATHS_REASON_BYTES - 1));
    *out_length = PATHS_CLASS_REPLY_BYTES;
    return 0;
}

int paths_read(const char *text, u32 offset, u32 length, u8 *out)
{
    if (length > PATHS_CHUNK_MAX)
    {
        return -EINVAL;
    }

    struct guard_path path;
    char file[IO_BYTES];
    int exact = 0;
    int status = prepare(text, USE_READ, &path, &exact);
    if (status == 0)
    {
        status = path.inner[0] != '\0' ? paths_io(&path, "", file, sizeof(file)) : -EISDIR;
    }

    if (status == 0)
    {
        status = mount_for(&path, 0);
    }

    // A memory card and the stick open what isn't a file in their own ways: it is looked at first, and an escaped
    // name is found by its exact bytes.
    u32 size = 0;
    int kind = 1;
    if (status == 0 && exact)
    {
        kind = exact_kind(&path, file);
    }
    else if (status == 0 && path.device != GUARD_HDD)
    {
        kind = io_kind(file, &size);
    }

    if (status == 0 && kind != 1)
    {
        status = kind < 0 ? kind : kind == 0 ? -ENOENT : -EISDIR;
    }

    if (status < 0)
    {
        return io_status(status);
    }

    int fd = fileXioOpen(file, FIO_O_RDONLY);
    if (fd < 0)
    {
        return io_status(device_status(file, fd));
    }

    status = fileXioLseek(fd, (int)offset, SEEK_SET);
    if (status >= 0)
    {
        status = fileXioRead(fd, out, (int)length);
    }

    fileXioClose(fd);
    return io_status(device_status(file, status));
}

// What PATH_WRITE and PATH_COMMIT share: the path parsed and judged, the partition mounted read-write, and
// the names fileXio opens of the file and its .part. 0, the guard's -EACCES or -ECANCELED, or another negative
// errno. With the new card file flag, the path is judged by paths_new_card_file and has no .part.
static int prepare_write(const char *text, u32 flags, struct guard_path *path, char *file, char *part, char *reason)
{
    // The new card file flag is for a memory card alone, whatever else is plugged in.
    int new_card_file = (flags & PATHS_FLAG_NEW_CARD_FILE) != 0;
    if (new_card_file && (paths_parse(text, PATHS_MADE_ON_CARD, path, NULL) != 0 || !on_card(path)))
    {
        return -EINVAL;
    }

    int status = prepare(text, new_card_file ? USE_MAKE_ON_CARD : USE_MAKE, path, NULL);
    if (status == 0 && new_card_file)
    {
        status = paths_new_card_file(&setup, path, flags, reason);
        return status < 0 ? status : paths_io(path, "", file, IO_BYTES);
    }

    if (status == 0)
    {
        status = paths_write_name(path);
    }

    if (status < 0)
    {
        return status;
    }

    status = paths_status(paths_write_class(&setup, path, reason), flags);
    if (status < 0)
    {
        return status;
    }

    status = paths_io(path, "", file, IO_BYTES);
    if (status == 0)
    {
        status = paths_io(path, PATHS_PART, part, IO_BYTES);
    }

    return status < 0 ? status : io_status(mount_for(path, 1));
}

int paths_write(const char *text, u32 flags, u32 offset, const u8 *data, u32 length, char *reason)
{
    reason[0] = '\0';
    if (length == 0 || length > PATHS_CHUNK_MAX)
    {
        return -EINVAL;
    }

    struct guard_path path;
    char file[IO_BYTES];
    char part[IO_BYTES];
    int status = prepare_write(text, flags, &path, file, part, reason);
    if (status < 0)
    {
        return status;
    }

    // Straight to the name: no .part, no .bak, no copy at the commit.
    if ((flags & PATHS_FLAG_NEW_CARD_FILE) != 0)
    {
        return io_status(paths_write_new(&card_access, &new_file, &path, offset, data, length));
    }

    // A write of the name without the flag is another transfer: the new file the flag wrote there is no longer this one's.
    if (paths_is_new_file(&new_file, &path))
    {
        new_file.open = 0;
    }

    // A folder is never put aside for a file of its name.
    u32 size = 0;
    int kind = offset == 0 ? io_kind(file, &size) : 1;
    if (kind < 0 || kind == 2)
    {
        return kind < 0 ? io_status(kind) : -EISDIR;
    }

    // A failed chunk, its close included, has deleted the .part: the transfer is over.
    status = paths_write_part(access_for(&path), part, offset, data, length);
    if (status < 0)
    {
        sync_device(&path);
        if (is_part_file(&path))
        {
            part_open = 0;
        }

        return io_status(status);
    }

    part_file = path;
    part_open = 1;
    return 0;
}

int paths_commit(const char *text, u32 flags, u32 size, char *reason)
{
    reason[0] = '\0';
    struct guard_path path;
    char file[IO_BYTES];
    char part[IO_BYTES];
    int status = prepare_write(text, flags, &path, file, part, reason);
    if (status < 0)
    {
        return status;
    }

    if ((flags & PATHS_FLAG_NEW_CARD_FILE) != 0)
    {
        return io_status(paths_commit_new(&card_access, &new_file, &path, size));
    }

    if (paths_is_new_file(&new_file, &path))
    {
        new_file.open = 0;
    }

    u32 part_size = 0;
    int kind = io_kind(part, &part_size);
    if (kind <= 0 || kind == 2)
    {
        return kind < 0 ? io_status(kind) : kind == 0 ? -ENOENT : -EISDIR;
    }

    if (part_size != size)
    {
        remove_part(&path, part);
        return -EPIPE;
    }

    // The new file's data is on the disk before any name changes. After a failure the .part goes, unless an old file lost
    // its name and couldn't get it back: then it is the new file, beside the old one's .bak, and the connection's end
    // leaves it too.
    sync_device(&path);
    status = paths_commit_part(access_for(&path), file, part);
    sync_device(&path);
    if (is_part_file(&path))
    {
        part_open = 0;
    }

    return io_status(status);
}

int paths_mkdir(const char *text, u32 flags, char *reason)
{
    reason[0] = '\0';
    struct guard_path path;
    char folder[IO_BYTES];
    // A save's folder on a memory card may have an odd name, as real saves do.
    int status = prepare(text, USE_MAKE_ON_CARD, &path, NULL);
    if (status == 0 && path.inner[0] == '\0')
    {
        status = -EINVAL; // a partition's or device's root is there already, and partitions are never made
    }

    if (status < 0)
    {
        return status;
    }

    status = paths_status(paths_classify(&setup, &path, GUARD_MKDIR, reason), flags);
    if (status < 0)
    {
        return status;
    }

    status = paths_io(&path, "", folder, sizeof(folder));
    if (status == 0)
    {
        status = mount_for(&path, 1);
    }

    u32 size = 0;
    int kind = status < 0 ? status : io_kind(folder, &size);
    if (kind != 0)
    {
        return kind == 2 ? 0 : kind == 1 ? -EEXIST : io_status(kind);
    }

    status = device_status(folder, fileXioMkdir(folder, 0777));
    sync_device(&path);
    return io_status(status);
}

// The .part this connection's PATH_WRITE started: deleted without a yes, as its write was judged with it.
static int delete_open_part(const struct guard_path *path)
{
    char part[IO_BYTES];
    int status = paths_io(path, "", part, sizeof(part));
    if (status == 0)
    {
        status = mount_for(path, 1);
    }

    if (status == 0)
    {
        status = io_remove(part);
        sync_device(path);
        part_open = 0;
    }

    return io_status(status);
}

int paths_delete(const char *text, u32 flags, char *reason)
{
    reason[0] = '\0';
    struct guard_path path;
    char file[IO_BYTES];
    char wire[GUARD_PATH_MAX + 1];
    int exact = 0;
    int status = prepare(text, USE_CHANGE, &path, &exact);
    if (status == 0 && path.inner[0] == '\0')
    {
        status = -EINVAL; // a partition or a device itself is never deleted
    }

    if (status < 0)
    {
        return status;
    }

    if (part_open && paths_is_part(&part_file, &path))
    {
        return delete_open_part(&path);
    }

    // The file this connection's PATH_WRITE is writing with the new card file flag goes without a yes too (a Cancel).
    if (paths_is_new_file(&new_file, &path))
    {
        return io_status(paths_drop_new(&card_access, &new_file));
    }

    int keep;
    enum guard_class class = paths_delete_class(&setup, &path, &keep, reason);
    if (class == GUARD_NEVER)
    {
        return -EACCES;
    }

    status = paths_io(&path, "", file, sizeof(file));
    if (status == 0)
    {
        status = guard_format(&path, wire, sizeof(wire));
    }

    if (status == 0)
    {
        status = mount_for(&path, 1);
    }

    // An escaped name is found by its exact bytes, so a driver that folds case or characters deletes no other entry.
    u32 size = 0;
    int kind = status < 0 ? status : exact ? exact_kind(&path, file) : io_kind(file, &size);
    if (kind <= 0)
    {
        return kind == 0 ? -ENOENT : io_status(kind);
    }

    // What was found, which its path alone doesn't tell: a file at the root of a multi-install card is FreeMcBoot's.
    if (paths_found_rule(&setup, &path, kind, reason) < 0)
    {
        return -EACCES;
    }

    // Everything in a folder is judged before anything is deleted; a Confirm file inside keeps it as an app
    // a launcher uses, whose files and backups stay.
    const struct paths_fs *fs = access_for(&path);
    if (kind == 2)
    {
        enum guard_class inside = GUARD_FREE;
        char why[GUARD_REASON_MAX] = "";
        status = paths_walk_classify(fs, &setup, file, wire, NULL, GUARD_DELETE, &inside, why);
        listing_close();
        if (status < 0)
        {
            return io_status(status);
        }

        keep = keep || inside != GUARD_FREE;
        paths_strictest(&class, reason, inside, why);
    }

    status = paths_status(class, flags);
    if (status < 0)
    {
        return status;
    }

    if (kind == 2)
    {
        status = paths_walk_delete(fs, &setup, file, wire, keep);
        listing_close();
    }
    else
    {
        status = keep ? paths_keep_as_backup(fs, file) : fs->remove(file);
    }

    sync_device(&path);
    return status < 0 ? io_status(status) : 0;
}

int paths_rename(const char *from_text, const char *to_text, u32 flags, char *reason)
{
    reason[0] = '\0';
    struct guard_path from;
    struct guard_path to;
    int exact = 0;
    int status = prepare(from_text, USE_CHANGE, &from, &exact);
    if (status < 0)
    {
        return status;
    }

    // The old name may be any a folder holds; the new one is a name Loadout Bay makes.
    if (paths_parse(to_text, 1, &to, NULL) != 0)
    {
        return -EINVAL;
    }

    status = paths_names_fit(&to);
    if (status == 0)
    {
        status = paths_spelling(&setup, to_text, 1, &to);
    }

    if (status < 0)
    {
        return status;
    }

    if (from.inner[0] == '\0' || to.inner[0] == '\0')
    {
        return -EINVAL; // a partition or a device itself is never renamed
    }

    if (!paths_same_folder(&from, &to))
    {
        return -EXDEV;
    }

    // Both ends: a file renamed away from a protected name, or onto one.
    char why[GUARD_REASON_MAX];
    enum guard_class class = paths_classify(&setup, &from, GUARD_RENAME_FROM, reason);
    paths_strictest(&class, reason, paths_classify(&setup, &to, GUARD_RENAME_TO, why), why);
    if (class == GUARD_NEVER)
    {
        return -EACCES;
    }

    char from_file[IO_BYTES];
    char to_file[IO_BYTES];
    char from_wire[GUARD_PATH_MAX + 1];
    char to_wire[GUARD_PATH_MAX + 1];
    status = paths_io(&from, "", from_file, sizeof(from_file));
    if (status == 0)
    {
        status = paths_io(&to, "", to_file, sizeof(to_file));
    }

    if (status == 0)
    {
        status = guard_format(&from, from_wire, sizeof(from_wire));
    }

    if (status == 0)
    {
        status = guard_format(&to, to_wire, sizeof(to_wire));
    }

    if (status == 0)
    {
        status = mount_for(&from, 1);
    }

    u32 size = 0;
    int kind = status < 0 ? status : exact ? exact_kind(&from, from_file) : io_kind(from_file, &size);
    if (kind <= 0)
    {
        return kind == 0 ? -ENOENT : io_status(kind);
    }

    // A memory card has no rename, and a folder isn't copied file by file.
    const struct paths_fs *fs = access_for(&from);
    if (kind == 2 && fs->rename == NULL)
    {
        return -ENOTSUP;
    }

    // A folder moves everything in it: each place is judged where it is and where it would go.
    if (kind == 2)
    {
        status = paths_walk_classify(fs, &setup, from_file, from_wire, to_wire, GUARD_RENAME_FROM, &class, reason);
        listing_close();
        if (status < 0)
        {
            return io_status(status);
        }
    }

    status = paths_status(class, flags);
    if (status < 0 || strcmp(from.inner, to.inner) == 0)
    {
        return status;
    }

    // PFS and FatFs find a name in any case, so one that differs only in case is the same file's new name. A
    // memory card tells cases apart, and its copy would replace a file of the new name: that is always looked for.
    if (fs->rename == NULL || strcasecmp(from.inner, to.inner) != 0)
    {
        u32 taken_size = 0;
        int taken = io_kind(to_file, &taken_size);
        if (taken != 0)
        {
            return taken > 0 ? -EEXIST : io_status(taken);
        }
    }

    status = paths_move(fs, from_file, to_file);
    sync_device(&from);
    return io_status(status);
}

int paths_setinfo(const char *text, u32 flags, u32 created, u32 modified, u32 mode, char *reason)
{
    reason[0] = '\0';
    struct guard_path path;
    if (paths_parse(text, 0, &path, NULL) != 0)
    {
        return -EINVAL;
    }

    // Off a memory card before anything is looked for: only MCMAN keeps these times and bits as files' own.
    if (!on_card(&path))
    {
        return -ENOTSUP;
    }

    // A Never place, a bad mode and the card's root before anything is read; the yes once the entry is found, as a file
    // there may be Never whatever the flags say (paths_setinfo_found).
    int status = prepare(text, USE_CHANGE, &path, NULL);
    if (status == 0)
    {
        status = paths_setinfo_rule(&setup, &path, mode, flags | PATHS_FLAG_CONFIRMED, reason);
    }

    if (status < 0)
    {
        return status;
    }

    // The entry by its exact bytes in its folder's listing, as a card's driver gives it.
    char io[IO_BYTES];
    u32 size = 0;
    status = paths_io(&path, "", io, sizeof(io));
    int kind = status < 0 ? status : io_kind(io, &size);
    if (kind <= 0)
    {
        return kind == 0 ? -ENOENT : io_status(kind);
    }

    status = paths_setinfo_found(&setup, &path, kind, mode, flags, reason);
    if (status < 0)
    {
        return status;
    }

    // A folder's mode decides whether what it holds can be read: everything inside must be Free, on a fresh listing.
    if (mode != 0 && kind == 2)
    {
        status = paths_setinfo_inside(&card_access, &setup, &path, io, reason);
        listing_close();
        if (status < 0)
        {
            return status == -EACCES ? status : io_status(status);
        }
    }

    // MCMAN takes every bit of the mode but the kind ones from the request, so the entry's own others are read first and
    // kept; 0 leaves the mode, and a time of 0 that time.
    unsigned which = (created != 0 ? sceMcFileInfoCreate : 0) | (modified != 0 ? sceMcFileInfoModify : 0);
    u16 attributes = 0;
    if (mode != 0)
    {
        int now = card_entry_mode(&path);
        if (now < 0)
        {
            return io_status(now);
        }

        attributes = paths_card_mode((u16)now, mode);
        which |= sceMcFileInfoAttr;
    }

    char name[IO_BYTES];
    status = which == 0 ? 0 : card_name(&path, "", name, sizeof(name));
    if (which == 0 || status < 0)
    {
        return status;
    }

    int port = path.device == GUARD_MC1;
    int result = 0;
    memset(&card_table[0], 0, sizeof(card_table[0]));
    paths_card_time(created, (u8 *)&card_table[0]._Create);
    paths_card_time(modified, (u8 *)&card_table[0]._Modify);
    card_table[0].AttrFile = attributes;
    if (mcSetFileInfo(port, 0, name, &card_table[0], which) != 0 || mcSync(0, NULL, &result) < 0)
    {
        return -EIO;
    }

    return result < 0 ? io_status(card_status(port, result)) : 0;
}

// PATH_TREE's count, which goes on over several requests: its walk keeps its place in the folder walks' state, so any
// other command ends it first (paths_tree_stop).
static struct paths_tree tree;
// When this reply's walk started; it replies after about a second.
static u64 tree_started;
#define TREE_REPLY_MICROSECONDS 1000000u

static int tree_pause(void *context, u32 places)
{
    (void)context;
    (void)places;
    return bench_now_microseconds() - tree_started >= TREE_REPLY_MICROSECONDS;
}

void paths_tree_stop(void)
{
    paths_tree_end(&tree);
}

// What PATH_TREE counts at path, whose PATH_TREE io names it: 2 for a folder or a root, 1 for a file with its size, 0 for
// nothing, or a negative errno. An escaped last name is found by its exact bytes; a memory card opens a folder as a file
// and a file as a folder, so its listing is asked.
static int tree_kind(const struct guard_path *path, const char *io, int exact, u64 *size)
{
    if (path->inner[0] == '\0')
    {
        return 2;
    }

    int kind = exact ? exact_kind(path, io) : io_kind_size(io, size);
    if (exact && kind == 1 && io_kind_size(io, size) != 1)
    {
        *size = 0;
    }

    return kind;
}

int paths_tree(const char *text, u32 go_on, u8 *out, u32 *out_length)
{
    tree_started = bench_now_microseconds();
    int status = paths_tree_go_on(&tree, text, go_on);
    int going_on = status == 1;

    // Only read. A "go on" finds its device and its partition's mount again.
    struct guard_path path;
    char io[IO_BYTES];
    int exact = 0;
    if (status >= 0)
    {
        status = prepare(text, USE_READ, &path, &exact);
    }

    if (status == 0)
    {
        status = paths_io(&path, "", io, sizeof(io));
    }

    if (status == 0)
    {
        status = mount_for(&path, 0);
    }

    if (status == 0 && !going_on)
    {
        u64 size = 0;
        int kind = tree_kind(&path, io, exact, &size);
        status = kind > 0 ? paths_tree_start(&setup, text, &path, io, kind, size, &tree) : kind == 0 ? -ENOENT : kind;
    }

    if (status == 0 && !tree.done)
    {
        status = paths_tree_walk(access_for(&path), &setup, &tree, tree_pause, NULL);
    }

    // The folder isn't kept open between replies: another command may unmount its partition.
    listing_close();
    if (status < 0)
    {
        paths_tree_end(&tree);
        return io_status(status);
    }

    paths_tree_reply(&tree, out);
    *out_length = PATHS_TREE_REPLY_BYTES;
    return 0;
}

int paths_save_allowed(const char *start_path)
{
    int status = ensure_setup();
    return status < 0 ? status : paths_save_target(&setup, start_path);
}

int paths_card_info(u8 *out, u32 *out_length)
{
    int kind[2];
    u32 free_kb[2];
    for (int port = 0; port < 2; port++)
    {
        kind[port] = card_look(port, &free_kb[port], 0);
        if (kind[port] < 0)
        {
            return kind[port];
        }
    }

    paths_card_info_reply(kind, free_kb, &cards, out);
    *out_length = PATHS_CARD_INFO_BYTES;
    return 0;
}

int paths_card_format(u32 flags, u32 slot, char *reason)
{
    set_reason(reason, "");
    int port = slot == 1;
    int status = ensure_setup();
    int kind = PATHS_CARD_NONE;
    if (status == 0)
    {
        kind = card_look(port, NULL, 0);
        status = paths_card_formattable(&cards, port, kind);
    }

    if (status < 0)
    {
        return status;
    }

    // The rule on a fresh listing, which a card in the slot since the setup was found never reaches. A card held as
    // unformatted that lists is another card, as is one whose listing answers MCMAN's -1.
    int unformatted = kind == PATHS_CARD_UNFORMATTED;
    listing_close();
    status = paths_card_format_rule(&card_access, &setup, port, &unformatted, reason);
    listing_close();
    if (status == -ESTALE)
    {
        card_unformatted[port] = unformatted;
        paths_card_changed(&cards, port);
    }

    if (status < 0)
    {
        return status;
    }

    if ((flags & PATHS_FLAG_CONFIRMED) == 0)
    {
        set_reason(reason, "Loadout asks before it changes a memory card.");
        return -ECANCELED;
    }

    // A card put in while the card was listed is seen here, just before the format.
    status = paths_card_formattable(&cards, port, card_look(port, NULL, 0));
    if (status < 0)
    {
        return status;
    }

    int result = 0;
    if (mcFormat(port, 0) != 0 || mcSync(0, NULL, &result) < 0)
    {
        return -EIO;
    }

    if (result < 0)
    {
        return io_status(card_status(port, result));
    }

    // The card is empty now: a .part this connection had open there is gone, and the next command finds the setup again.
    card_unformatted[port] = 0;
    if (part_open && part_file.device == (port ? GUARD_MC1 : GUARD_MC0))
    {
        part_open = 0;
    }

    if (new_file.open && new_file.path.device == (port ? GUARD_MC1 : GUARD_MC0))
    {
        new_file.open = 0;
    }

    known = 0;
    setup_forget();
    return 0;
}

void paths_close(void)
{
    paths_tree_end(&tree);
    listing_close();
    // A transfer the connection left without its commit: its .part would only take room, on a card most of all. On a card
    // swapped since, the file of that name isn't this connection's.
    if (part_open)
    {
        char part[IO_BYTES];
        if (device_ready(&part_file, 1) == 0 && paths_io(&part_file, PATHS_PART, part, sizeof(part)) == 0
            && mount_for(&part_file, 1) == 0)
        {
            fileXioRemove(part);
            sync_device(&part_file);
        }

        part_open = 0;
    }

    // A new card file the connection left without its commit is removed as a .part is, but on a card swapped since.
    paths_drop_new(&card_access, &new_file);
    new_file.open = 0;
    known = 0;
    setup_forget();
    paths_cards_forget(&cards);
    files_close();
}

#endif
