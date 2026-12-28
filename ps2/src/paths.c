// Files and folders by path, through the guard. See paths.h.
// Listing, renaming and removing on PFS have no POSIX form here, so the console part calls fileXio directly.
#define NEWLIB_PORT_AWARE

#include "paths.h"
#include "paths_internal.h"

#include "config.h"
#include "upgrade.h"

#include <ctype.h>
#include <errno.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <strings.h>

#ifdef _EE
#include "bench.h"
#include "disk.h"
#include "files.h"
#include "install.h"
#include "setup.h"
#include "wire.h"

#include "loadout-fatfs.h"

#include <io_common.h>
#include <iox_stat.h>
#include <unistd.h>
#include <usbhdfsd-common.h>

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
    // No card, or one that doesn't answer.
    case -10:
    case -11:
    case -12:
    case -13:
    case -14:
    case -15:
        return -ENODEV;
    // Not MCMAN's: iomanX's own, and a newer driver's.
    case -ENODEV:
    case -EMFILE:
    case -ENOSPC:
        return status;
    default:
        return status < 0 ? -EIO : status;
    }
}

int paths_card_short(int status, int look, u32 free_bytes, u32 left)
{
    if (look == -ESTALE)
    {
        return look;
    }

    return look == 0 && free_bytes < left ? -ENOSPC : status != -ENOSPC ? status : look < 0 ? look : -EIO;
}

int paths_stick_status(int status)
{
    switch (status)
    {
    case -1:  // FR_DISK_ERR
    case -2:  // FR_INT_ERR
    case -7:  // FR_DENIED, which paths_stick_made and paths_stick_removed tell apart
    case -9:  // FR_INVALID_OBJECT
    case -14: // FR_MKFS_ABORTED
    case -15: // FR_TIMEOUT
        return -EIO;
    case -3:  // FR_NOT_READY
    case -6:  // no volume (-ENXIO), or FR_INVALID_NAME, which paths_prepare keeps from the driver (a name not in UTF-8)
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

int paths_stick_made(int status)
{
    return status == -7 ? -ENOSPC : paths_stick_status(status);
}

int paths_stick_removed(int status, int marked)
{
    return status == -7 && marked > 0 ? PATHS_MARKED : paths_stick_status(status);
}

int paths_closed(int status, int closed)
{
    return closed < 0 && (status == 0 || status == -ENOSPC) ? closed : status;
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

int paths_tells_case(enum guard_device device)
{
    return device != GUARD_MASS;
}

int paths_is_own_file(const struct guard_path *file, const struct guard_path *path)
{
    // The disk's driver tells a partition's name apart by its case too.
    return file->device == path->device && strcmp(file->partition, path->partition) == 0
           && (paths_tells_case(path->device) ? strcmp(file->inner, path->inner) : strcasecmp(file->inner, path->inner)) == 0;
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
    // PFS tells cases apart (paths_tells_case), and OPL reads only the folders of these very names.
    if (!in_opl_partition(setup, path) || strncmp(path->inner, prefix, length) != 0)
    {
        return 0;
    }

    // inner has no empty segments, so a character after "APPS/" starts an app's folder name.
    return strncmp(path->inner + length, "APPS/", 5) == 0 && path->inner[length + 5] != '\0';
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

// OPL's partition is always used by its own name, however the path or a launcher's settings write it, as files.c mounts a
// partition by its exact name.
static void own_partition(const struct guard_setup *setup, struct guard_path *path)
{
    if (in_opl_partition(setup, path))
    {
        memcpy(path->partition, setup->opl_partition, sizeof(path->partition));
    }
}

// Whether path matches a launcher's settings file as the guard matches it (guard_same_place), but only in another case, its
// folders' or its partition's too.
static int config_respelled(const struct guard_setup *setup, const struct guard_path *path)
{
    int respelled = 0;
    for (int i = 0; i < list_count(setup->config_count, COUNT(setup->configs)); i++)
    {
        if (guard_same_place(&setup->configs[i], path, NULL))
        {
            struct guard_path own = setup->configs[i];
            own_partition(setup, &own);
            if (strcmp(own.partition, path->partition) == 0 && strcmp(own.inner, path->inner) == 0)
            {
                return 0;
            }

            respelled = 1;
        }
    }

    return respelled;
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
                own_partition(setup, path);
                return;
            }
        }
    }

    own_partition(setup, path);
}

int paths_spelling(const struct guard_setup *setup, enum paths_spell spell, struct guard_path *path)
{
    own_partition(setup, path);
    if (paths_tells_case(path->device))
    {
        // The name given, there or not, never the launcher's file beside it. The guard takes a Never place before a file a
        // launcher starts, but after its settings file: changing other bytes under that judgement would reach where the
        // guard keeps everything else, so a settings file's name in another case is refused.
        return spell != PATHS_SPELL_READ && config_respelled(setup, path) ? -EINVAL : 0;
    }

    // One file by either name: what is made there takes the name the launcher looks for.
    if (spell == PATHS_SPELL_MAKE)
    {
        paths_canonical(setup, path);
    }

    return 0;
}

// Whether paths_spelling refuses path for spell: Never then, with why as the reason.
static int spelling_refused(const struct guard_setup *setup, enum paths_spell spell, const struct guard_path *path,
                            enum guard_class *class, char *reason, const char *why)
{
    struct guard_path spelled = *path;
    if (paths_spelling(setup, spell, &spelled) == 0)
    {
        return 0;
    }

    *class = GUARD_NEVER;
    set_reason(reason, why);
    return 1;
}

int paths_make_refused(const struct guard_setup *setup, const struct guard_path *path, enum guard_class *class,
                       char *reason)
{
    return spelling_refused(setup, PATHS_SPELL_MAKE, path, class, reason,
                            "A launcher's settings file has this name with other capital letters, so Loadout doesn't write it.");
}

int paths_change_refused(const struct guard_setup *setup, const struct guard_path *path, enum guard_class *class,
                         char *reason)
{
    return spelling_refused(setup, PATHS_SPELL_CHANGE, path, class, reason,
                            "A launcher's settings file has this name with other capital letters, so Loadout doesn't change it.");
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

int paths_list_fill(paths_next next, void *context, u32 flags, u32 first, u8 *out, u32 *total, u32 *count)
{
    static char name[WALK_NAME_BYTES];
    int is_folder = 0;
    u64 size = 0;
    u32 modified = 0;
    int status;
    while ((status = next(context, name, sizeof(name), &is_folder, &size, &modified)) > 0)
    {
        paths_list_add(name, flags, is_folder, size > 0xFFFFFFFFu ? 0xFFFFFFFFu : (u32)size, modified, first, out, total,
                       count);
    }

    return status;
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

    // Deleting anything outside the app being removed.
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

// The walk opens no folder while another is open (PFS has room for few open files): it reads a folder from the entry it
// looks at on (its index), counting past the ones it has done or kept, and a folder it opens again is read from its
// start. A delete keeps the order of the entries left; a rename may not, so a folder is looked through again after one.
static struct
{
    char path[WALK_PATH_BYTES];      // the PFS path of the place looked at now
    size_t top;                      // the length of the walked folder's own PFS path
    size_t length[WALK_DEPTH_MAX];   // the PFS path's length at each depth
    u32 index[WALK_DEPTH_MAX];       // the entry looked at in each folder
    unsigned char kept[WALK_DEPTH_MAX]; // something in the folder stays
    u32 batch[WALK_DEPTH_MAX];       // the entries the folder's next batch reads at most (batch_read)
    int depth;
} walk;
static char walk_name[WALK_NAME_BYTES];
static char walk_wire[GUARD_PATH_MAX + WALK_PATH_BYTES + 2];
static char walk_backup[WALK_PATH_BYTES + sizeof(PATHS_BAK)];
// The sub-folder the delete walk removed last, its path, until its folder is read again: the entry found first then must be
// another.
static char walk_gone[WALK_PATH_BYTES];

// A device's root ("mc0:/", "mass0:/", "pfs0:/", which only PATH_TREE walks) ends in its own '/': the places in it add
// none, and their wire form starts at that '/'.
static int ends_in_slash(const char *path, size_t length)
{
    return length > 0 && path[length - 1] == '/';
}

// The longest path a walk takes: fileXio's whole path (PATHS_IO_MAX) with room for the ".part" or ".bak" its twin look and a
// keep add to it.
#define WALK_IO_MAX (PATHS_IO_MAX - (sizeof(PATHS_PART) - 1))

static int walk_start(const char *io)
{
    size_t length = strlen(io);
    if (length > WALK_IO_MAX)
    {
        return -ENAMETOOLONG;
    }

    memcpy(walk.path, io, length + 1);
    walk.top = ends_in_slash(io, length) ? length - 1 : length;
    walk.depth = 0;
    walk.length[0] = length;
    walk.index[0] = 0;
    walk.kept[0] = 0;
    walk.batch[0] = 1;
    return 0;
}

// The path of the entry walk_name in the folder at the current depth.
static int walk_append(void)
{
    size_t length = walk.length[walk.depth];
    size_t slash = ends_in_slash(walk.path, length) ? 0 : 1;
    size_t name = strlen(walk_name);
    if (length + slash + name > WALK_IO_MAX)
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
    walk.batch[walk.depth] = 1;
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

static int ends_with(const char *name, const char *suffix);

// --- Batches ---

// The entries a folder walk has read ahead (PATHS_BATCH_MAX, PATHS_BATCH_BYTES): of the folder at depth, from the entry the
// walk looked at as it read them on, in the folder's order, which the walk takes them in (batch_take). A delete marks
// those it removed, and keeps the class it judged a file by as it read it. Each walk empties it first (batch_drop), so
// it needs no first value (and takes no room in the ELF).
static struct
{
    int depth;  // the depth whose folder they are of, -1 for none
    u32 count;  // the entries read
    u32 taken;  // the entries the walk has taken
    u32 used;   // the bytes of their names
    int ended;  // the folder's end was read after them
    u32 name[PATHS_BATCH_MAX]; // where each one's name starts in names
    unsigned char folder[PATHS_BATCH_MAX];
    unsigned char removed[PATHS_BATCH_MAX];
    unsigned char class[PATHS_BATCH_MAX];
    u32 place[PATHS_BATCH_MAX]; // where a delete in steps found it among the places judged (judged_places)
    char names[PATHS_BATCH_BYTES + WALK_NAME_BYTES]; // a name read while fewer than PATHS_BATCH_BYTES are used fits
} batch;

static void batch_drop(void)
{
    batch.depth = -1;
    batch.count = 0;
    batch.taken = 0;
    batch.used = 0;
    batch.ended = 0;
}

// Whether the batch removed the entry named name.
static int batch_removed(const char *name)
{
    for (u32 i = 0; i < batch.count; i++)
    {
        if (batch.removed[i] && strcmp(batch.names + batch.name[i], name) == 0)
        {
            return 1;
        }
    }

    return 0;
}

// --- What a delete in steps was judged with (paths.h, struct paths_delete) ---

// Each place the judging walk read, as a 64-bit hash of its path in the walked folder, its kind and its size, in the
// walk's order, which the delete finds them in again: next is where the last one found was. 0 is a file the delete
// removed or kept as its .bak. on while a delete in steps runs; no other walk notes or asks anything.
static struct
{
    u64 *places;
    u32 count;
    u32 room;
    u32 next;
    int on;
} judged_places;

static void judged_drop(void)
{
    free(judged_places.places);
    memset(&judged_places, 0, sizeof(judged_places));
}

// FNV-1a, 64 bits, of the place the walk's path names.
static u64 judged_hash(int is_folder, u64 size)
{
    u64 hash = 0xCBF29CE484222325ull;
    for (const char *c = walk.path + walk.top; *c != '\0'; c++)
    {
        hash = (hash ^ (u8)*c) * 0x100000001B3ull;
    }

    u64 rest = is_folder ? ~(u64)0 : size;
    for (int i = 0; i < 8; i++)
    {
        hash = (hash ^ (u8)(rest >> (8 * i))) * 0x100000001B3ull;
    }

    return hash != 0 ? hash : 1;
}

static int judged_add(u64 hash)
{
    if (judged_places.count == judged_places.room)
    {
        u32 room = judged_places.room == 0 ? 256 : judged_places.room * 2;
        u64 *places = realloc(judged_places.places, room * sizeof(*places));
        if (places == NULL)
        {
            return -ENOMEM;
        }

        judged_places.places = places;
        judged_places.room = room;
    }

    judged_places.places[judged_places.count++] = hash;
    return 0;
}

// The place of hash among those judged, or -ESTALE.
static int judged_find(u64 hash)
{
    for (u32 i = 0; i < judged_places.count; i++)
    {
        u32 at = (judged_places.next + i) % judged_places.count;
        if (judged_places.places[at] == hash)
        {
            judged_places.next = at;
            return (int)at;
        }
    }

    return -ESTALE;
}

// Notes the entry walk_name a judging walk read, or finds it among those noted as a delete reads it: its place there, or a
// negative errno. A .bak a delete with keep passes over isn't looked for: the delete made it itself, or leaves it.
static int judged_entry(int delete, int keep, int is_folder, u64 size)
{
    if (!judged_places.on || (delete && keep && !is_folder && ends_with(walk_name, PATHS_BAK)))
    {
        return 0;
    }

    int status = walk_append();
    if (status == 0)
    {
        u64 hash = judged_hash(is_folder, size);
        status = delete ? judged_find(hash) : judged_add(hash);
    }

    walk_back();
    return status;
}

// The file a delete's batch holds at i is gone from its name.
static void judged_gone(u32 i)
{
    if (judged_places.on)
    {
        judged_places.places[batch.place[i]] = 0;
    }
}

// Whether the entry fs listed last is marked read-only on the USB stick, whose driver deletes no such entry.
static int marked_entry(const struct paths_fs *fs)
{
    return fs->marked != NULL && fs->marked(NULL) > 0;
}

// Why a folder's delete deletes nothing: the place the walk looks at, by its path in the folder, is marked. A path the
// reason can't hold isn't told.
static void marked_inside(enum guard_class *class, char *reason)
{
    char why[GUARD_REASON_MAX];
    if (snprintf(why, sizeof(why), "%s" PATHS_MARKED_INSIDE, walk.path + walk.top + 1) >= (int)sizeof(why))
    {
        snprintf(why, sizeof(why), "%s", "Something" PATHS_MARKED_INSIDE);
    }

    paths_strictest(class, reason, GUARD_NEVER, why);
}

// Reads the next batch of the folder at the current depth, from its entry walk.index[depth] on, with one listing: at most
// walk.batch[depth] entries, which doubles for the folder's next batch up to PATHS_BATCH_MAX, and no name more once
// PATHS_BATCH_BYTES of names are read. A sub-folder ends it, as the walk goes into it after the entries before it: a judging
// walk's as its last entry; a delete's alone, one read after files being left for the next batch, so that the files a batch
// removed are at hand when their folder is read again. A judging walk's batch notes what is marked read-only on the stick as
// Never (marked_entry), which only a delete's judging looks at. A file a delete keeps as .bak ends a delete's (with keep, each file
// but a .bak is judged as it is read, under wire, the walked folder's wire form), as its folder is read again from its
// start after the rename. A delete's first entry read must not be one the batch before removed in this folder, nor
// walk_gone, the sub-folder it removed last: -EIO then, as the driver answered a delete it didn't make. Each read is a
// stamp of progress, but that of an entry the batch holds, which the walk stamps as it takes it (batch_take), and the one
// that finds a removed entry again. 1 with entries, 0 at the folder's end with none, or a negative errno with none: a
// listing that fails part-way leaves nothing of its batch to take, nor does a place a delete in steps finds that its judging
// didn't (judged_entry, -ESTALE).
static int batch_read(const struct paths_fs *fs, const struct guard_setup *setup, const char *wire, int delete, int keep)
{
    u32 index = walk.index[walk.depth];
    int before = batch.depth == walk.depth;
    for (u32 at = 0;; at++)
    {
        int is_folder = 0;
        u64 size = 0;
        int found = fs->entry(walk.path, index + at, walk_name, sizeof(walk_name), &is_folder, &size);
        if (found > 0 && delete && at == 0)
        {
            int status = walk_append();
            if (status == 0 && (strcmp(walk.path, walk_gone) == 0 || (before && batch_removed(walk_name))))
            {
                status = -EIO;
            }

            walk_back();
            if (status < 0)
            {
                batch_drop();
                return status;
            }
        }

        // The batch before goes only now, once it was compared with.
        if (at == 0)
        {
            batch_drop();
            batch.depth = walk.depth;
        }

        if (found < 0)
        {
            batch_drop();
            return found;
        }

        if (found == 0 || (delete && is_folder && at > 0))
        {
            upgrade_progress();
            batch.ended = found == 0;
            break;
        }

        int place = judged_entry(delete, keep, is_folder, size);
        if (place < 0)
        {
            batch_drop();
            return place;
        }

        u32 i = batch.count++;
        batch.place[i] = (u32)place;
        size_t length = strlen(walk_name) + 1;
        memcpy(batch.names + batch.used, walk_name, length);
        batch.name[i] = batch.used;
        batch.used += (u32)length;
        batch.folder[i] = (unsigned char)(is_folder != 0);
        batch.removed[i] = 0;
        batch.class[i] = !delete && marked_entry(fs) ? GUARD_NEVER : GUARD_FREE;
        if (delete && keep && !is_folder && !ends_with(walk_name, PATHS_BAK))
        {
            int status = walk_append();
            if (status < 0)
            {
                batch_drop();
                return status;
            }

            char why[GUARD_REASON_MAX];
            batch.class[i] = (unsigned char)paths_walk_class(setup, walk_wire_of(wire), GUARD_DELETE, why);
            walk_back();
        }

        if (is_folder || batch.class[i] == GUARD_CONFIRM || batch.count >= walk.batch[walk.depth]
            || batch.used >= PATHS_BATCH_BYTES)
        {
            break;
        }
    }

    if (walk.batch[walk.depth] < PATHS_BATCH_MAX)
    {
        walk.batch[walk.depth] *= 2;
    }

    return batch.count > 0;
}

// The batch's next entry, its name into walk_name: a stamp of progress, as each entry asked for is one. Its place in the
// batch.
static u32 batch_take(int *is_folder)
{
    u32 i = batch.taken++;
    strcpy(walk_name, batch.names + batch.name[i]);
    *is_folder = batch.folder[i];
    upgrade_progress();
    return i;
}

// Whether a delete with keep keeps the batch's next entry: a file it judged Confirm as it read it, kept as its .bak, or a
// .bak.
static int batch_keeps_next(void)
{
    u32 i = batch.taken;
    return !batch.folder[i]
           && (batch.class[i] == GUARD_CONFIRM || ends_with(batch.names + batch.name[i], PATHS_BAK));
}

// Ends a delete's batch before its next entry, which the next read reads again: each entry it holds that the walk didn't
// take was asked for, so each is a stamp of progress, as one taken is (batch_take).
static void batch_cut(void)
{
    while (batch.taken < batch.count)
    {
        batch.taken++;
        upgrade_progress();
    }
}

// A walk that paused for its step's reply (paths_delete_step).
#define WALK_PAUSED 2

// Goes on with paths_walk_classify's walk, already started: WALK_PAUSED when pause says so after a place, else its answer.
// With counts, each place judged counts there.
static int classify_on(const struct paths_fs *fs, const struct guard_setup *setup, const char *wire, const char *to_wire,
                       enum guard_op op, enum guard_class *class, char *reason, struct paths_delete *counts,
                       int (*pause)(void *context, int deleted), void *context)
{
    int status = 0;
    int places = 0;
    while (status == 0 && *class != GUARD_NEVER)
    {
        // Only read so far: a pause keeps the listing open and what the batch holds, as the delete reads it all again.
        if (places > 0 && pause != NULL && pause(context, 1))
        {
            return WALK_PAUSED;
        }

        // The folder's next batch once the walk has taken the one before (each entry asked for is progress for Loadout Bay's
        // watchdog, upgrade.h, which a folder of many files may need); a batch that read the folder's end is its last, as
        // nothing here changes the folder.
        if (batch.taken == batch.count)
        {
            int found = batch.ended ? 0 : batch_read(fs, setup, wire, 0, 0);
            if (found <= 0)
            {
                if (found < 0 || walk.depth == 0)
                {
                    return found;
                }

                walk_up();
                walk.index[walk.depth]++;
                batch_drop();
                continue;
            }
        }

        int is_folder = 0;
        u32 taken = batch_take(&is_folder);
        places++;
        if (counts != NULL)
        {
            counts->files += !is_folder;
            counts->folders += is_folder != 0;
        }

        status = walk_append();
        if (status < 0)
        {
            break;
        }

        if (op == GUARD_DELETE && batch.class[taken] == GUARD_NEVER)
        {
            marked_inside(class, reason);
        }

        char why[GUARD_REASON_MAX];
        enum guard_class here = paths_walk_class(setup, walk_wire_of(wire), op, why);
        paths_strictest(class, reason, here, why);
        if (to_wire != NULL)
        {
            here = paths_walk_class(setup, walk_wire_of(to_wire), GUARD_RENAME_TO, why);
            paths_strictest(class, reason, here, why);
        }

        // A delete on the stick deletes nothing of a folder that holds a name and its .part or .bak on one cluster chain,
        // which a rename cut short leaves: it would delete one and keep the other on freed clusters, or delete both, which
        // FatFs's exFAT answers with an error half-way. Every pair has a .part or .bak, so only those are looked at.
        if (!is_folder && op == GUARD_DELETE && fs->cluster != NULL
            && (ends_with(walk_name, PATHS_PART) || ends_with(walk_name, PATHS_BAK)))
        {
            status = paths_twin_busy(fs, walk.path);
            if (status < 0)
            {
                return status;
            }
        }

        if (is_folder)
        {
            status = walk_down();
            batch_drop();
        }
        else
        {
            walk_back();
            walk.index[walk.depth]++;
        }
    }

    return status;
}

int paths_walk_classify(const struct paths_fs *fs, const struct guard_setup *setup, const char *io, const char *wire,
                        const char *to_wire, enum guard_op op, enum guard_class *class, char *reason)
{
    judged_drop();
    batch_drop();
    int status = walk_start(io);
    return status < 0 ? status : classify_on(fs, setup, wire, to_wire, op, class, reason, NULL, NULL, NULL);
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

int paths_write_part(const struct paths_fs *fs, const char *part, u32 offset, const u8 *data, u32 length, int own)
{
    return paths_write_on(fs, NULL, 0, part, offset, data, length, own);
}

// A file a chunk finds open in *kept that it doesn't go on with: the caller ends a transfer first (paths_transfer_end), so
// this only keeps a slip from leaving a handle open.
static void close_other(const struct paths_fs *fs, struct paths_transfer *kept)
{
    if (kept != NULL && kept->handle >= 0)
    {
        fs->close(kept->handle);
        kept->handle = -1;
    }
}

int paths_read_on(const struct paths_fs *fs, struct paths_transfer *kept, int keep, const char *io, u64 offset, u32 length,
                  u8 *out)
{
    keep = keep && kept != NULL && strlen(io) < sizeof(kept->io);
    // The file kept open, at the place its last chunk ended: no open, no seek, which on the stick follows its chain.
    int on = keep && kept->handle >= 0 && !kept->writing && strcmp(kept->io, io) == 0 && kept->position == offset;
    if (!on)
    {
        close_other(fs, kept);
    }

    int handle = on ? kept->handle : fs->open_read(io, offset);
    if (handle < 0)
    {
        return handle;
    }

    // A read that comes short or fails closes the file: FatFs keeps a read's error on its handle, so every later read of it
    // would give 0 bytes, and the next chunk opens it again.
    int got = fs->read(handle, out, length);
    if (keep && got >= 0 && (u32)got == length)
    {
        if (!on)
        {
            strcpy(kept->io, io);
        }

        kept->handle = handle;
        kept->writing = 0;
        kept->position = offset + (u32)got;
        return got;
    }

    if (on)
    {
        kept->handle = -1;
    }

    fs->close(handle);
    return got;
}

int paths_write_on(const struct paths_fs *fs, struct paths_transfer *kept, int keep, const char *part, u32 offset,
                   const u8 *data, u32 length, int own)
{
    if (kept != NULL)
    {
        kept->made = 0;
    }

    keep = keep && kept != NULL && strlen(part) < sizeof(kept->io);
    // The .part kept open, at its size so far, of this connection's own transfer: written on, with no open and no look at
    // its size, which on the stick follows its chain.
    int on = keep && own && kept->handle >= 0 && kept->writing && strcmp(kept->io, part) == 0 && kept->position == offset;
    if (!on)
    {
        close_other(fs, kept);
    }

    // A later chunk goes only where this connection's first chunk wrote: a .part another transfer left may be one a commit's
    // last rename cut short, on its name's chain, which the chunk would grow past the name's size.
    if (!on && offset > 0 && !own)
    {
        return -EINVAL;
    }

    int status = 0;
    if (!on && offset == 0)
    {
        // An older .part goes first: never one on its name's chain, which a commit's last rename cut short leaves.
        status = paths_remove_checked(fs, part);
        if (status < 0 && status != -ENOENT)
        {
            return status;
        }

        status = 0;
        if (kept != NULL)
        {
            kept->made = 1;
        }
    }

    // A chunk that fails never deletes a .part on its name's chain either.
    int handle = on ? kept->handle : fs->open_write(part, offset == 0);
    if (handle < 0)
    {
        if (handle != -ESTALE)
        {
            paths_remove_checked(fs, part);
        }

        return offset > 0 && handle == -ENOENT ? -EINVAL : handle;
    }

    // Chunks come in order, so a gap or an overlap means one went missing. The size is 64-bit: from 2 GiB on, an int
    // read it as an error.
    if (!on)
    {
        s64 end = fs->size_so_far(handle);
        status = end < 0 ? (int)end : end != (s64)offset ? -EINVAL : 0;
    }

    u32 left = 0;
    if (status == 0)
    {
        // A full partition, card or stick writes short, which Loadout tells as no room, unless the close below fails.
        int written = fs->write(handle, data, length);
        left = written < 0 ? length : length - (u32)written;
        status = written < 0 ? written : left == 0 ? 0 : -ENOSPC;
    }

    // On the stick the .part stays open for the next chunk until a stretch went in since its open.
    u64 since = (on ? kept->since_open : 0) + length;
    if (status == 0 && keep && since < kept->stretch)
    {
        if (!on)
        {
            strcpy(kept->io, part);
        }

        kept->handle = handle;
        kept->writing = 1;
        kept->position = (u64)offset + length;
        kept->since_open = since;
        return 0;
    }

    if (on)
    {
        kept->handle = -1;
    }

    // A memory card's driver writes the file's last bytes and its folder entry when it closes it, FatFs the stick's folder
    // entry: a chunk whose close fails may not be on the device, so it fails too, and a commit never takes that .part.
    status = paths_closed(status, fs->close(handle));
    if (left > 0 && fs->room != NULL)
    {
        u32 free_bytes = 0;
        int look = fs->room(part, &free_bytes);
        status = paths_card_short(status, look, free_bytes, left);
    }

    // Another memory card put in meanwhile: a file of the .part's name there is that card's.
    if (status < 0 && status != -ESTALE)
    {
        paths_remove_checked(fs, part);
    }

    return status;
}

// <io>.bak into out (WALK_PATH_BYTES + sizeof(PATHS_BAK) bytes): -ENAMETOOLONG past what fileXio carries whole.
static int backup_name(const char *io, char *out)
{
    int written = snprintf(out, WALK_PATH_BYTES + sizeof(PATHS_BAK), "%s" PATHS_BAK, io);
    return written < 0 || (size_t)written > PATHS_IO_MAX ? -ENAMETOOLONG : 0;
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

static char twin_path[WALK_PATH_BYTES + sizeof(PATHS_PART)];

// FatFs's longest name, in UTF-16 code units (FF_MAX_LFN): a longer one can't be on the stick, and the driver answers a look
// at it as an invalid name, which reads as no stick.
#define FAT_NAME_UNITS 255

// The UTF-16 code units of the last name of the UTF-8 path at path: one for each letter, two for one of 4 bytes.
static size_t name_units(const char *path)
{
    size_t units = 0;
    for (const unsigned char *s = (const unsigned char *)last_name(path); *s != '\0'; s++)
    {
        if (*s < 0x80 || *s >= 0xC0)
        {
            units += *s >= 0xF0 ? 2 : 1;
        }
    }

    return units;
}

int paths_twin_busy(const struct paths_fs *fs, const char *io)
{
    if (fs->cluster == NULL)
    {
        return 0;
    }

    u32 own = 0;
    int status = fs->cluster(io, &own);
    if (status < 0 || own == 0)
    {
        return status == -ENOENT || status == -EISDIR ? 0 : status;
    }

    // A rename cut on the stick pairs a name with its .bak (a replace or a delete that keeps it) or with its .part (a
    // commit's last rename): the name without its .part or .bak, when it ends in one, and the name with each, as a name
    // that ends in one may be a pair's first name too (save.bak and save.bak.part, a commit of save.bak cut).
    static const char *const suffixes[] = {"", PATHS_PART, PATHS_BAK};
    size_t length = strlen(io);
    size_t bare = ends_with(io, PATHS_PART) ? length - strlen(PATHS_PART)
                  : ends_with(io, PATHS_BAK) ? length - strlen(PATHS_BAK)
                                              : length;
    for (int i = bare < length ? 0 : 1; i < 3; i++)
    {
        int written = i == 0 ? snprintf(twin_path, sizeof(twin_path), "%.*s", (int)bare, io)
                             : snprintf(twin_path, sizeof(twin_path), "%s%s", io, suffixes[i]);
        if (written < 0 || (size_t)written > PATHS_IO_MAX)
        {
            return -ENAMETOOLONG;
        }

        // A file named .part or .bak alone has no name without it; a twin longer than FatFs takes can't be there.
        if ((i == 0 && (bare == 0 || io[bare - 1] == '/')) || name_units(twin_path) > FAT_NAME_UNITS)
        {
            continue;
        }

        u32 cluster = 0;
        status = fs->cluster(twin_path, &cluster);
        if (status == -ENOENT || status == -EISDIR)
        {
            continue;
        }

        if (status < 0)
        {
            return status;
        }

        if (cluster == own)
        {
            return -EBUSY;
        }
    }

    return 0;
}

int paths_remove_checked(const struct paths_fs *fs, const char *io)
{
    // The stick's and the cards' drivers delete an empty folder as they delete a file.
    u32 size = 0;
    int kind = fs->kind(io, &size);
    int status = kind < 0 ? kind : kind == 0 ? -ENOENT : kind == 2 ? -EISDIR : paths_twin_busy(fs, io);
    return status < 0 ? status : fs->remove(io);
}

void paths_fs_for(enum guard_device device, const struct paths_fs *all, struct paths_fs *out)
{
    *out = *all;
    if (device == GUARD_MC0 || device == GUARD_MC1)
    {
        out->rename = NULL;
    }
    else
    {
        out->copy = NULL;
        out->room = NULL;
        out->ready = NULL;
    }

    if (device != GUARD_MASS)
    {
        out->cluster = NULL;
        out->marked = NULL;
    }
}

int paths_keep_as_backup(const struct paths_fs *fs, const char *io)
{
    int status = backup_name(io, walk_backup);
    if (status == 0)
    {
        // Its older .bak goes first: never one on the file's own chain.
        status = paths_twin_busy(fs, io);
    }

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

    // One generation: an older backup goes, but never one on a chain with its own .part or .bak. Until the move, the file
    // stays whole under its name.
    status = paths_remove_checked(fs, walk_backup);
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

int paths_commit_ready(const struct paths_fs *fs, const char *part, u32 size, int own)
{
    u32 part_size = 0;
    int kind = fs->kind(part, &part_size);
    if (kind < 0 || kind == 2)
    {
        return kind < 0 ? kind : -EISDIR;
    }

    // A file of 0 bytes has no chunk: its commit makes it, from an empty .part, as a new card file's commit makes its file.
    // A .part another write left goes first; the .part of this connection's own transfer holds what it sent, which a
    // commit of 0 bytes never empties.
    if (size == 0 && !own)
    {
        // Never one on its name's chain, as a commit's last rename cut short leaves it: -EBUSY, nothing changed.
        int status = kind == 1 ? paths_remove_checked(fs, part) : 0;
        if (status < 0)
        {
            return status;
        }

        int handle = fs->open_write(part, 1);
        status = handle < 0 ? handle : fs->close(handle);
        if (status == 0)
        {
            kind = fs->kind(part, &part_size);
            status = kind < 0 ? kind : kind != 1 || part_size != 0 ? -EIO : 0;
        }

        // Another memory card put in meanwhile: a file of the .part's name there is that card's.
        if (status < 0 && status != -ESTALE)
        {
            paths_remove_checked(fs, part);
        }

        return status;
    }

    if (kind == 0)
    {
        return -ENOENT;
    }

    // Another size: the .part goes, unless it is on its name's chain (-EBUSY) or the look fails: then nothing changes.
    if (part_size != size)
    {
        int status = paths_twin_busy(fs, part);
        if (status < 0)
        {
            return status;
        }

        fs->remove(part);
        return -EPIPE;
    }

    return 0;
}

int paths_commit_part(const struct paths_fs *fs, const char *io, const char *part)
{
    u32 size = 0;
    int old = fs->kind(io, &size);
    int status = paths_replace(fs, io, part);
    // An old file that lost its name and couldn't get it back: the .part is the new file and the .bak the old one, so both
    // stay. A new file's name is never there after a failure, and there is no old file to keep: its .part goes. A card
    // swapped meanwhile (the room's -ESTALE) is another card's, and nothing on it is touched.
    // Never a .part on its name's chain, whose swap paths_replace refused (-EBUSY): it is the name's file too.
    if (status < 0 && status != -ESTALE && !(old == 1 && fs->kind(io, &size) != 1))
    {
        paths_remove_checked(fs, part);
    }

    return status;
}

int paths_drop_cut(const struct paths_fs *fs, const char *io)
{
    if (fs->rename != NULL)
    {
        return -EINVAL;
    }

    int status = paths_remove_checked(fs, io);
    return status == -ENOENT ? 0 : status;
}

int paths_rename_entry(const struct paths_fs *fs, const char *from, const char *to, int kind)
{
    // Renamed, either name of a pair on one cluster chain would no longer tell the pair: a delete of the new name would free
    // the other's clusters, and so would a new transfer of the old name, whose first chunk deletes the older .part.
    int status = kind == 1 ? paths_twin_busy(fs, from) : 0;
    return status < 0 ? status : paths_move(fs, from, to);
}

int paths_rename_found(const struct paths_fs *fs, const struct guard_path *from, const struct guard_path *to,
                       const char *from_io, const char *to_io, int kind)
{
    if (strcmp(from->inner, to->inner) == 0)
    {
        return 0;
    }

    if (paths_tells_case(from->device) || strcasecmp(from->inner, to->inner) != 0)
    {
        u32 size = 0;
        int taken = fs->kind(to_io, &size);
        if (taken != 0)
        {
            return taken > 0 ? -EEXIST : taken;
        }
    }

    return paths_rename_entry(fs, from_io, to_io, kind);
}

int paths_end_part(const struct paths_fs *fs, const struct guard_path *file)
{
    char part[PLACE_IO_BYTES + sizeof(PATHS_PART)];
    int status = paths_io(file, PATHS_PART, part, sizeof(part));
    return status < 0 ? status : paths_remove_checked(fs, part);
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

    // The name itself is written as a .part is: offset 0 starts it again, and a failed chunk removes it. A later chunk is
    // this connection's (ours, above).
    status = paths_write_part(fs, io, offset, data, length, 1);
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

// Goes on with paths_walk_delete's walk, already started: WALK_PAUSED when pause says so after a place, else its answer.
// With counts, each place deleted counts there.
static int delete_on(const struct paths_fs *fs, const struct guard_setup *setup, const char *wire, int keep,
                     struct paths_delete *counts, int (*pause)(void *context, int deleted), void *context)
{
    int status = 0;
    int places = 0;
    while (status == 0)
    {
        // What the batch read ahead is dropped at a pause, as another file may have its name by the next step; those it
        // removed stay at hand for the next read (batch_read), so a delete the driver didn't make is found across a pause.
        if (places > 0 && pause != NULL && pause(context, 2))
        {
            batch_cut();
            return WALK_PAUSED;
        }

        if (batch.taken == batch.count)
        {
            // The walk reads its folder again from the entry it looks at, after the batch before: what it finds first is
            // another entry, or the folder's end. An entry the batch before removed, found again, is one the driver answered
            // but didn't delete, which would come back at every batch: an error (batch_read), as each step counts as
            // progress for Loadout Bay's watchdog (upgrade.h) only when it moves on to another entry.
            int found = batch_read(fs, setup, wire, 1, keep);
            walk_gone[0] = '\0';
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

                places++;
                if (counts != NULL)
                {
                    counts->folders_gone += !stays;
                }

                if (!stays)
                {
                    snprintf(walk_gone, sizeof(walk_gone), "%s", walk.path);
                }

                walk_up();
                batch_drop();
                if (stays)
                {
                    walk.kept[walk.depth] = 1;
                    walk.index[walk.depth]++;
                }

                continue;
            }

            // Nothing is removed while the listing the batch was read with is open.
            if (fs->end_listing != NULL)
            {
                fs->end_listing();
            }

            if (places == 0 && pause != NULL)
            {
                pause(context, 0);
            }
        }

        // A file the walk keeps is taken only before its batch removes anything (a batch takes the files it keeps, then
        // those it removes): after a remove the batch ends there, so the next read starts at the walk's place as it was
        // when the batch began, and finds first the earliest entry of the batch the driver answered but didn't remove,
        // if there is one (-EIO, batch_read), else that file, read again. Kept first, it would move the walk's place past
        // such an entry, which no read would find again, and the delete would end with the entry left and nothing said.
        if (keep && batch.taken > 0 && batch.removed[batch.taken - 1] && batch_keeps_next())
        {
            batch_cut();
            continue;
        }

        int is_folder = 0;
        u32 taken = batch_take(&is_folder);
        status = walk_append();
        if (status < 0)
        {
            break;
        }

        if (is_folder)
        {
            status = walk_down();
            batch_drop();
            continue;
        }

        places++;
        // Judged as it was read (batch_read): with keep, each file but a .bak; else everything goes.
        enum guard_class here = (enum guard_class)batch.class[taken];
        if (here == GUARD_NEVER)
        {
            // paths_walk_classify found none before anything was changed; this is never deleted or moved.
            return -EACCES;
        }

        if (keep && (here == GUARD_CONFIRM || ends_with(walk_name, PATHS_BAK)))
        {
            status = here == GUARD_CONFIRM ? paths_keep_as_backup(fs, walk.path) : 0;
            if (status == 0 && here == GUARD_CONFIRM)
            {
                // The folder is looked through again from its start: the file must be gone from its name, else the
                // driver answered a rename it didn't make, and the walk would keep it again for good.
                u32 left = 0;
                int there = fs->kind(walk.path, &left);
                status = there < 0 ? there : there != 0 ? -EIO : 0;
                judged_gone(taken);
            }

            walk_back();
            walk.kept[walk.depth] = 1;
            // A rename may move entries in the listing, so the folder is looked through again from its start (the file
            // kept ended its batch); what it finds kept there is passed over again.
            walk.index[walk.depth] = here == GUARD_CONFIRM ? 0 : walk.index[walk.depth] + 1;
        }
        else
        {
            status = fs->remove(walk.path);
            batch.removed[taken] = status == 0;
            walk_back();
            if (status == 0)
            {
                judged_gone(taken);
                if (counts != NULL)
                {
                    counts->files_gone++;
                }
            }
        }
    }

    return status;
}

int paths_walk_delete(const struct paths_fs *fs, const struct guard_setup *setup, const char *io, const char *wire,
                      int keep)
{
    judged_drop();
    batch_drop();
    walk_gone[0] = '\0';
    int status = walk_start(io);
    return status < 0 ? status : delete_on(fs, setup, wire, keep, NULL, NULL, NULL);
}

// --- A folder's delete in steps ---

int paths_delete_start(struct paths_delete *delete, const char *text, u32 flags, const char *io, const char *wire,
                       enum guard_class class, const char *reason, int keep)
{
    memset(delete, 0, sizeof(*delete));
    judged_drop();
    batch_drop();
    int status = walk_start(io);
    if (status < 0 || strlen(text) >= sizeof(delete->text) || strlen(wire) >= sizeof(delete->wire))
    {
        return -ENAMETOOLONG;
    }

    strcpy(delete->text, text);
    strcpy(delete->wire, wire);
    delete->flags = flags & ~PATHS_FLAG_GO_ON;
    delete->class = class;
    set_reason(delete->reason, reason);
    delete->keep = keep;
    delete->open = 1;
    judged_places.on = (flags & PATHS_FLAG_STEPS) != 0;
    return 0;
}

// The judging's part of a step, then, once it is over, the guard's answer and the delete's walk at the folder's start.
static int judge_step(const struct paths_fs *fs, const struct guard_setup *setup, struct paths_delete *delete,
                      int (*pause)(void *context, int deleted), void *context)
{
    enum guard_class inside = GUARD_FREE;
    char why[GUARD_REASON_MAX] = "";
    int status = classify_on(fs, setup, delete->wire, NULL, GUARD_DELETE, &inside, why, delete, pause, context);
    // A Confirm file inside keeps the folder as an app a launcher uses, whose files and backups stay.
    delete->keep = delete->keep || inside != GUARD_FREE;
    paths_strictest(&delete->class, delete->reason, inside, why);
    if (status != 0)
    {
        return status;
    }

    if (fs->end_listing != NULL)
    {
        fs->end_listing();
    }

    status = paths_status(delete->class, delete->flags);
    delete->refused = status < 0;
    if (status == 0)
    {
        // The judging came back to the folder itself.
        delete->deleting = 1;
        batch_drop();
        walk_gone[0] = '\0';
        walk.index[0] = 0;
        walk.kept[0] = 0;
        walk.batch[0] = 1;
    }

    return status;
}

int paths_delete_step(const struct paths_fs *fs, const struct guard_setup *setup, struct paths_delete *delete,
                      int (*pause)(void *context, int deleted), void *context)
{
    int status = delete->deleting ? 0 : judge_step(fs, setup, delete, pause, context);
    if (status == 0)
    {
        status = delete_on(fs, setup, delete->wire, delete->keep, delete, pause, context);
    }

    if (status == WALK_PAUSED)
    {
        return 0;
    }

    if (fs->end_listing != NULL)
    {
        fs->end_listing();
    }

    paths_delete_end(delete);
    return status < 0 ? status : 0;
}

#define DELETE_REPLY_MICROSECONDS 3000000u
#define DELETE_REPLY_MOST 10000000u

u64 paths_delete_least(u64 read)
{
    return read >= DELETE_REPLY_MOST / 4         ? DELETE_REPLY_MOST
           : read > DELETE_REPLY_MICROSECONDS / 4 ? read * 4
                                                  : DELETE_REPLY_MICROSECONDS;
}

int paths_delete_go_on(const struct paths_delete *delete, const char *text, u32 flags)
{
    if ((flags & PATHS_FLAG_GO_ON) == 0)
    {
        return 0;
    }

    return delete->open && (flags & PATHS_FLAG_STEPS) != 0 && delete->flags == (flags & ~PATHS_FLAG_GO_ON)
                   && strcmp(delete->text, text) == 0
               ? 1
               : -EINVAL;
}

void paths_delete_end(struct paths_delete *delete)
{
    delete->open = 0;
    judged_drop();
}

void paths_delete_reply(const struct paths_delete *delete, u8 *out)
{
    put_u32(out, delete->files_gone);
    put_u32(out + 4, delete->folders_gone);
    put_u32(out + 8, delete->files);
    put_u32(out + 12, delete->folders);
    put_u32(out + 16, delete->open ? 0 : 1);
}

int paths_delete_entry(const struct paths_fs *fs, const struct guard_setup *setup, const char *io, const char *wire,
                       int kind, int keep)
{
    if (kind == 2)
    {
        return paths_walk_delete(fs, setup, io, wire, keep);
    }

    // A file on one cluster chain with its .part or .bak, which a rename cut short leaves on the stick, is never deleted:
    // that would free the other name's clusters (paths_keep_as_backup looks too).
    return keep ? paths_keep_as_backup(fs, io) : paths_remove_checked(fs, io);
}

// --- PATH_TREE ---

static void put_u64(u8 *bytes, u64 value)
{
    put_u32(bytes, (u32)value);
    put_u32(bytes + 4, (u32)(value >> 32));
}

int paths_escape(const char *text, char *out, size_t size)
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

int paths_nameable(const char *text, char *out)
{
    static struct guard_path parsed;
    return paths_escape(text, out, PATHS_PATH_BYTES) == 0 && paths_parse(out, 0, &parsed, NULL) == 0
           && paths_names_fit(&parsed) == 0;
}

static char tree_escaped[PATHS_PATH_BYTES];

// Counts the place whose text is text: a folder as one, a file with its bytes, a big file as big too; one the PATH
// commands can't name only as left out.
static void tree_add(struct paths_tree *tree, const char *text, int is_folder, u64 size)
{
    if (!paths_nameable(text, tree_escaped))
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
                     int kind, u64 size, int marked, struct paths_tree *tree)
{
    int keep;
    memset(tree, 0, sizeof(*tree));
    tree->class = paths_delete_class(setup, path, &keep, tree->reason);
    if (kind == 1)
    {
        paths_file_rule(setup, path, &tree->class, tree->reason);
    }

    if (marked && !(kind == 1 && keep))
    {
        paths_strictest(&tree->class, tree->reason, GUARD_NEVER, PATHS_MARKED_ITSELF);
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
        // Progress for Loadout Bay's watchdog (upgrade.h).
        upgrade_progress();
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
        if (tree->class != GUARD_NEVER && marked_entry(fs))
        {
            marked_inside(&tree->class, tree->reason);
        }
        else if (tree->class != GUARD_NEVER)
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

    // A pause keeps the folder open, so the next reply reads on from where this one paused (paths.h).
    tree->open = status == 0 && !tree->done;
    if (!tree->open && fs->end_listing != NULL)
    {
        fs->end_listing();
    }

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

// --- The USB stick's mark ---

static int same_mark(const struct paths_mark *a, const struct paths_mark *b)
{
    return a->clusters == b->clusters && a->cluster == b->cluster && a->serial == b->serial;
}

int paths_stick_swapped(struct paths_stick *stick, u32 clusters, u32 cluster, u32 serial)
{
    struct paths_mark mark = {clusters, cluster, serial};
    if (!stick->seen)
    {
        stick->seen = 1;
        stick->mark = mark;
    }
    else if (clusters != 0 && !same_mark(&stick->mark, &mark))
    {
        // Another stick, or one where there was none. A stick taken out is no swap: every command answers -ENODEV then,
        // and the same stick put back is the same mark.
        stick->swapped = 1;
    }

    return stick->swapped ? -ESTALE : clusters == 0 ? -ENODEV : 0;
}

void paths_stick_unread(struct paths_stick *stick)
{
    if (!stick->seen)
    {
        stick->seen = 1;
        stick->swapped = 1;
    }
}

void paths_count_drop(struct paths_count *count)
{
    if (count != NULL)
    {
        memset(count, 0, sizeof(*count));
    }
}

void paths_stick_forget(struct paths_stick *stick)
{
    memset(stick, 0, sizeof(*stick));
}

int paths_stick_look(const struct paths_steps *steps, struct paths_mark *mark)
{
    struct paths_mark found = {0, 0, 0};
    int status = steps->mark(&found);
    if (status < 0 && status != -ENODEV)
    {
        paths_stick_unread(steps->stick);
    }
    else
    {
        if (status < 0 || found.clusters == 0)
        {
            memset(&found, 0, sizeof(found));
        }

        status = paths_stick_swapped(steps->stick, found.clusters, found.cluster, found.serial);
    }

    // A count cut short is of the stick it counted: a look that finds no stick, another or none it can read drops it, as a
    // stick taken out may come back changed by a PC with the same mark.
    if (steps->count != NULL && (found.clusters == 0 || !same_mark(&found, &steps->count->mark)))
    {
        paths_count_drop(steps->count);
    }

    if (mark != NULL)
    {
        *mark = found;
    }

    return status;
}

// The most sectors a FAT of clusters data clusters can take: FAT32's, 4 bytes an entry with its 2 reserved ones; FAT16's
// and exFAT's bitmap take fewer.
static u64 most_table_sectors(u32 clusters)
{
    return (((u64)clusters + 2) * 4 + 511) / 512;
}

int paths_fits(u32 size, u32 given_back, u32 unit, u32 free_units)
{
    return unit > 0 && ((u64)size + unit - 1) / unit <= ((u64)given_back + unit - 1) / unit + free_units;
}

int paths_stick_count(struct paths_stick *stick, struct paths_count *count, const struct paths_mark *mark,
                      paths_room_call room, paths_gone_call gone, void *context, u32 *free_clusters)
{
    u64 most = most_table_sectors(mark->clusters);
    u32 done = 0;
    u32 free = 0;
    u32 since = 0;
    // A count Loadout left goes on where it stopped, on the same stick (the driver's change count tells whether anything
    // changed there since).
    if (count->kept && same_mark(&count->mark, mark))
    {
        done = count->done;
        free = count->free;
        since = count->since;
    }

    paths_count_drop(count);
    int again = 0;
    for (;;)
    {
        // Nobody waits for the answer any more: what was counted is kept for the next ask, and Loadout Bay serves again.
        if (gone != NULL && gone(context))
        {
            if (done != 0)
            {
                count->kept = 1;
                count->mark = *mark;
                count->since = since;
                count->done = done;
                count->free = free;
            }

            return -ECANCELED;
        }

        struct paths_volume volume;
        memset(&volume, 0, sizeof(volume));
        int status = room(context, PATHS_STICK_STEP, done, free, since, &volume);
        if (status < 0)
        {
            return status;
        }

        // The stick changed while it was counted: what was counted may be two sticks'.
        if (!same_mark(&volume.mark, mark))
        {
            paths_stick_swapped(stick, volume.mark.clusters, volume.mark.cluster, volume.mark.serial);
            return -ESTALE;
        }

        // Something changed on the stick since the count's first call, as between two asks: what was counted no longer
        // holds, and the driver wouldn't keep the count. It starts again, once; changes that go on while it is counted
        // would never let it end.
        if (done != 0 && volume.changes != since)
        {
            if (again)
            {
                return -EIO;
            }

            again = 1;
            done = 0;
            free = 0;
            since = 0;
            continue;
        }

        if (done == 0)
        {
            since = volume.changes;
        }

        if (volume.free > mark->clusters)
        {
            return -EIO;
        }

        if (status == 0)
        {
            *free_clusters = volume.free;
            return 0;
        }

        // A count that doesn't move on, or moves past where it could, would keep the watchdog quiet for good.
        if ((u32)status <= done || (u32)status - done > PATHS_STICK_STEP || (u64)(u32)status > most)
        {
            return -EIO;
        }

        done = (u32)status;
        free = volume.free;
        upgrade_progress();
    }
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
    paths_stick_look(steps, NULL);
    int status = steps->detect();
    if (status == 0)
    {
        look_at_slots(steps, cards, 0);
        paths_stick_look(steps, NULL);
    }

    return status;
}

int paths_setup_kept(int known, int found_stick, int (*stick_there)(void))
{
    return known && (found_stick || !stick_there());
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
    if (status == 0 && change)
    {
        status = paths_card_stale(cards, path->device);
    }

    // The stick is looked at again before each change there, which a count of its free clusters cut short doesn't follow.
    if (status == 0 && change && path->device == GUARD_MASS)
    {
        paths_count_drop(steps->count);
        status = paths_stick_look(steps, NULL);
    }

    return status;
}

int paths_tree_stick(const struct paths_steps *steps, const struct guard_path *path, int going_on,
                     struct paths_mark *mark)
{
    if (path->device != GUARD_MASS)
    {
        return 0;
    }

    struct paths_mark found;
    int status = paths_stick_look(steps, &found);
    // The swap sign is for the changes; a read goes on with the stick that is there (paths_stick_read), if one is.
    if (status == -ESTALE)
    {
        status = found.clusters == 0 ? -ENODEV : 0;
    }

    if (status < 0)
    {
        return status;
    }

    if (!going_on)
    {
        *mark = found;
        return 0;
    }

    return same_mark(&found, mark) ? 0 : -ESTALE;
}

// paths_prepare, whose names are looked up in their folders (steps->exact) with look; a chunk that goes on with the file a
// transfer keeps open looks up none (paths_transfer_check).
static int prepare_path(const struct paths_steps *steps, struct paths_cards *cards, const struct guard_setup *setup,
                        const char *text, int made, int change, struct guard_path *path, int *exact, int look)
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

    // The stick's driver names everything there in UTF-8, so a path whose names aren't names nothing: FatFs would answer
    // FR_INVALID_NAME, whose -6 reads as no stick (paths_stick_status).
    if (status == 0 && path->device == GUARD_MASS && !config_utf8_ok(path->inner))
    {
        status = -ENOENT;
    }

    if (status == 0 && look)
    {
        status = steps->exact(text, path, exact == NULL);
    }

    enum paths_spell spell = made != PATHS_EXISTING ? PATHS_SPELL_MAKE : change ? PATHS_SPELL_CHANGE : PATHS_SPELL_READ;
    return status < 0 ? status : paths_spelling(setup, spell, path);
}

int paths_prepare(const struct paths_steps *steps, struct paths_cards *cards, const struct guard_setup *setup,
                  const char *text, int made, int change, struct guard_path *path, int *exact)
{
    return prepare_path(steps, cards, setup, text, made, change, path, exact, 1);
}

// --- The file a transfer on the USB stick keeps open ---

int paths_transfer_goes_on(const struct paths_transfer *kept, int writing, const char *text, u64 offset)
{
    return kept->handle >= 0 && kept->writing == writing && strcmp(kept->text, text) == 0 && kept->position == offset;
}

int paths_transfer_check(const struct paths_steps *steps, struct paths_cards *cards, const struct guard_setup *setup,
                         struct paths_transfer *kept, u32 flags, struct guard_path *path, char *reason)
{
    // No name looked up, no kind asked: the handle is the entry those looks found as the file was opened.
    int writing = kept->writing;
    int made = writing ? PATHS_MADE : PATHS_EXISTING;
    int status = prepare_path(steps, cards, setup, kept->text, made, writing, path, NULL, 0);
    char io[PATHS_TRANSFER_IO_BYTES];
    if (status == 0)
    {
        status = paths_io(path, writing ? PATHS_PART : "", io, sizeof(io));
    }

    // The spelling the setup gives a name may have changed with it: the request is made anew.
    if (status == 0 && strcmp(io, kept->io) != 0)
    {
        return PATHS_TRANSFER_ANEW;
    }

    // Every chunk is judged; the stick's look was paths_find_device's, against the connection's first, which a write's
    // .part was opened on.
    if (status == 0 && writing)
    {
        status = paths_write_name(path);
        if (status == 0)
        {
            status = paths_status(paths_write_class(setup, path, reason), flags);
        }
    }
    else if (status == 0)
    {
        status = paths_tree_stick(steps, path, 1, &kept->mark);
    }

    return status;
}

int paths_transfer_end(const struct paths_steps *steps, const struct paths_fs *fs, struct paths_transfer *kept,
                       int *removed)
{
    if (removed != NULL)
    {
        *removed = 0;
    }

    if (kept->handle < 0)
    {
        return 0;
    }

    // A read's file is the user's own: whatever its close answers, nothing is deleted.
    int closed = fs->close(kept->handle);
    kept->handle = -1;
    if (!kept->writing)
    {
        return 0;
    }

    // Its folder entry may not be on the stick: the .part goes, as a failed chunk's, but only on the stick it was written on,
    // as a file of its name on another is that stick's.
    struct paths_mark found;
    if (closed < 0 && paths_stick_look(steps, &found) == 0 && same_mark(&found, &kept->mark)
        && paths_remove_checked(fs, kept->io) == 0 && removed != NULL)
    {
        *removed = 1;
    }

    return closed;
}

int paths_read_kept(const struct paths_steps *steps, struct paths_cards *cards, const struct guard_setup *setup,
                    const struct paths_fs *stick, struct paths_transfer *kept, const char *text, u32 offset, u32 length,
                    u8 *out, int *taken)
{
    *taken = 0;
    if (!paths_transfer_goes_on(kept, 0, text, offset))
    {
        return 0;
    }

    struct guard_path path;
    int status = paths_transfer_check(steps, cards, setup, kept, 0, &path, NULL);
    if (status == PATHS_TRANSFER_ANEW)
    {
        return 0;
    }

    *taken = 1;
    if (status < 0)
    {
        paths_transfer_end(steps, stick, kept, NULL);
        return status;
    }

    return paths_read_on(stick, kept, 1, kept->io, offset, length, out);
}

int paths_write_kept(const struct paths_steps *steps, struct paths_cards *cards, const struct guard_setup *setup,
                     const struct paths_fs *stick, struct paths_transfer *kept, const struct guard_path *own_file,
                     const char *text, u32 flags, u32 offset, const u8 *data, u32 length, char *reason, int *taken,
                     int *over)
{
    *taken = 0;
    *over = 0;
    if (own_file == NULL || !paths_transfer_goes_on(kept, 1, text, offset))
    {
        return 0;
    }

    // Only this connection's own transfer goes on (paths_write_part's own).
    struct guard_path path;
    int status = paths_transfer_check(steps, cards, setup, kept, flags, &path, reason);
    if (status == PATHS_TRANSFER_ANEW || (status == 0 && !paths_is_own_file(own_file, &path)))
    {
        return 0;
    }

    *taken = 1;
    if (status < 0)
    {
        // Refused before the write: the .part stays, closed, for a later chunk, unless its close failed and deleted it.
        paths_transfer_end(steps, stick, kept, over);
        return status;
    }

    status = paths_write_on(stick, kept, 1, kept->io, offset, data, length, 1);
    *over = status < 0;
    return status;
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
        // Progress for Loadout Bay's watchdog (upgrade.h).
        upgrade_progress();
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
// The file a transfer on the stick keeps open between its chunks (paths.h, "The file a transfer on the USB stick keeps
// open"): a PATH_READ's file, or the .part of part_file this connection's PATH_WRITE writes.
static struct paths_transfer transfer = {.handle = -1, .stretch = PATHS_STICK_STRETCH};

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
static int stick_mark(struct paths_mark *mark);
static void listing_close(void);
// The USB stick's baseline and sign for this connection.
static struct paths_stick stick;
// PLACE_SPACE's count of the stick's free clusters cut short as Loadout left, for the next ask in any connection.
static struct paths_count count;
static const struct paths_steps steps = {device_ready, install_busy, ensure_setup, setup_look, detect_setup,
                                         exact_names,  stick_mark,   &stick,       &count};

// Whether the USB stick's root opens: a stick is plugged in and its drivers loaded.
static int stick_there(void)
{
    int dir = fileXioDopen("mass0:/");
    if (dir < 0)
    {
        return 0;
    }

    fileXioDclose(dir);
    return 1;
}

static int io_status(int status);

// The USB stick's mark by its driver's LOADOUT_FATFS_MARK (third_party/ps2sdk-bdmfs-fatfs), nothing counted: -ENODEV
// without a stick (its driver answers -ENXIO, iomanX -ENODEV when the driver didn't load).
static int stick_mark(struct paths_mark *mark)
{
    u8 reply[LOADOUT_FATFS_MARK_BYTES] __attribute__((aligned(64)));
    int status = fileXioDevctl("mass0:", LOADOUT_FATFS_MARK, NULL, 0, reply, sizeof(reply));
    if (status < 0)
    {
        return paths_stick_status(status);
    }

    struct loadout_fatfs_volume volume;
    loadout_fatfs_mark_get(reply, &volume);
    mark->clusters = volume.clusters;
    mark->cluster = volume.cluster_bytes;
    mark->serial = volume.serial;
    return 0;
}

// One step of the stick's count (paths_room_call) by its driver's LOADOUT_FATFS_ROOM.
static int stick_room_step(void *context, u32 sectors, u32 done, u32 free, u32 since, struct paths_volume *volume)
{
    (void)context;
    u8 argument[LOADOUT_FATFS_STEP_BYTES] __attribute__((aligned(64)));
    u8 reply[LOADOUT_FATFS_ROOM_BYTES] __attribute__((aligned(64)));
    struct loadout_fatfs_step step = {sectors, done, free, since};
    loadout_fatfs_step_put(argument, &step);
    int status = fileXioDevctl("mass0:", LOADOUT_FATFS_ROOM, argument, sizeof(argument), reply, sizeof(reply));
    if (status < 0)
    {
        return paths_stick_status(status);
    }

    struct loadout_fatfs_volume found;
    loadout_fatfs_room_get(reply, &found);
    volume->mark.clusters = found.clusters;
    volume->mark.cluster = found.cluster_bytes;
    volume->mark.serial = found.serial;
    volume->free = found.free;
    volume->changes = found.changes;
    return status;
}

int paths_stick_read(struct paths_mark *mark)
{
    // A read takes a swapped stick as it is: its mark is in the reply, and only a change is refused.
    int status = paths_stick_look(&steps, mark);
    return status == -ESTALE ? 0 : io_status(status);
}

int paths_stick_room(struct paths_mark *mark, u32 *free_clusters, paths_gone_call gone, void *context)
{
    int status = paths_stick_read(mark);
    if (status == 0)
    {
        status = paths_stick_count(&stick, &count, mark, stick_room_step, gone, context, free_clusters);
    }

    return io_status(status);
}

static int io_kind(const char *io, u32 *size);

int paths_fits_without(const char *io, u32 size)
{
    u32 given_back = 0;
    int kind = io_kind(io, &given_back);
    if (kind != 1)
    {
        return kind < 0 ? kind : 0;
    }

    u32 unit = 0;
    u32 units = 0;
    int status;
    if (strncmp(io, "pfs", 3) == 0)
    {
        status = files_mounted_zones(&unit, &units);
    }
    else
    {
        struct paths_mark mark;
        status = paths_stick_room(&mark, &units, NULL, NULL);
        unit = mark.cluster;
    }

    return status < 0 ? status : paths_fits(size, given_back, unit, units);
}

// Whether the stick was there as the setup was found.
static int setup_stick;
// How often the setup was looked for: a folder's delete in steps goes on only by the one it was judged by.
static u32 setup_finds;

// The setup is found at the first PATH command of a connection and kept until paths_close, but found again once a stick
// appears that wasn't there then (paths_setup_kept).
static int ensure_setup(void)
{
    if (paths_setup_kept(known, setup_stick, stick_there))
    {
        return 0;
    }

    if (known)
    {
        known = 0;
        setup_forget();
    }

    // The search lists folders and mounts each partition in turn: a folder PATH_TREE's count keeps open between its replies
    // is closed first, and read again from its place.
    listing_close();
    setup_finds++;
    setup_stick = stick_there();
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

    return status == -EACCES || status == -ECANCELED || status == PATHS_MARKED ? -EIO : status;
}

// io_status, but -EACCES with why in reason for a delete the stick's driver refused as what it names is marked read-only.
static int marked_status(int status, const char *why, char *reason)
{
    if (status != PATHS_MARKED)
    {
        return io_status(status);
    }

    set_reason(reason, why);
    return -EACCES;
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

// device_status of a call that makes the entry at io, or its new name.
static int made_status(const char *io, int status)
{
    return strncmp(io, "mass", 4) == 0 ? paths_stick_made(status) : device_status(io, status);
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

    // MCMAN's "full" comes from the free count alone, of a card with no free cluster left: ps2sdk's gives 0 free for it.
    if (result == -3)
    {
        result = 0;
        card_free = 0;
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

int paths_card_free(int port, u32 *free_kb)
{
    int kind = card_look(port, free_kb, 0);
    return kind < 0 ? kind : kind != PATHS_CARD_PS2 ? -ENODEV : 0;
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

    return stick_there() ? 0 : -ENODEV;
}

// Parses a path for a command, finds its device and the setup, its escaped names on the stick (the last one too unless
// exact says the command finds it itself) and the spelling it acts on (paths_prepare).
static int prepare(const char *text, enum paths_use_kind use, struct guard_path *path, int *exact)
{
    int made = use == PATHS_USE_MAKE ? PATHS_MADE : use == PATHS_USE_MAKE_ON_CARD ? PATHS_MADE_ON_CARD : PATHS_EXISTING;
    return paths_prepare(&steps, &cards, &setup, text, made, use != PATHS_USE_READ, path, exact);
}

// Mounts path's partition at pfs0:, read-only unless the command changes something there or it is OPL's,
// which the file commands mount read-write too. files.c keeps a mount that is already right. Memory cards and
// the stick need no mount.
static int mount_as(const struct guard_path *path, enum files_mode mode)
{
    if (path->device != GUARD_HDD)
    {
        return 0;
    }

    int opl = mode == FILES_READ && strcmp(path->partition, setup.opl_partition) == 0;
    return files_mount_partition(path->partition, opl ? FILES_WRITE : mode);
}

static int mount_for(const struct guard_path *path, int change)
{
    return mount_as(path, change ? FILES_WRITE : FILES_READ);
}

int paths_use(const char *text, enum paths_use_kind use, struct guard_path *path, int *exact)
{
    return prepare(text, use, path, exact);
}

int paths_disk_setup(void)
{
    static const struct guard_path disk = {.device = GUARD_HDD};
    return paths_find_device(&steps, &cards, &disk, 0);
}

const struct guard_setup *paths_setup(void)
{
    return &setup;
}

void paths_setup_forget(void)
{
    listing_close();
    known = 0;
    setup_forget();
}

int paths_mount_for(const struct guard_path *path, int change)
{
    return mount_for(path, change);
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
    return part_open && paths_is_own_file(&part_file, path);
}

// --- Files ---

// The folder a walk reads, kept open while it asks for the entries in order, so a folder of many files is
// read once; asking for another folder or another entry, or changing anything, closes it first.
static struct
{
    int dir;
    u32 next;
    char folder[1024];
    int marked; // the entry read last is marked read-only
} listing = {-1, 0, "", 0};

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
        listing.marked = (entry.stat.mode & FIO_S_IWOTH) == 0;
        return 1;
    }

    listing_close();
    return device_status(folder, result);
}

// A name on a memory card, looked up in its folder's listing: the BIOS's MCMAN answers a stat of a name that
// isn't there with 0 and no data, and opens a folder as a file and a file as a folder.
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

// The stick's driver gives a file or folder marked read-only no write bit. A root has no entry.
static int io_marked(const char *path)
{
    iox_stat_t stat;
    if (path == NULL)
    {
        return listing.marked;
    }

    int status = paths_stick_status(fileXioGetStat(path, &stat));
    return status < 0 ? status : (stat.mode & FIO_S_IWOTH) == 0;
}

static int removed_status(const char *path, int status)
{
    return status < 0 && strncmp(path, "mass", 4) == 0 ? paths_stick_removed(status, io_marked(path))
                                                        : device_status(path, status);
}

static int io_remove(const char *path)
{
    listing_close();
    return removed_status(path, fileXioRemove(path));
}

static int io_rmdir(const char *path)
{
    listing_close();
    return removed_status(path, fileXioRmdir(path));
}

static int io_rename(const char *from, const char *to)
{
    listing_close();
    return made_status(from, fileXioRename(from, to));
}

static u8 copy_buffer[PATHS_CHUNK_MAX] __attribute__((aligned(64)));

static int io_room(const char *path, u32 *free_bytes);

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
    u32 left = 0;
    status = 0;
    for (;;)
    {
        int count = fileXioRead(in, copy_buffer, sizeof(copy_buffer));
        if (count <= 0)
        {
            status = count < 0 ? device_status(from, count) : 0;
            break;
        }

        // A full card writes short, and so does one that failed: the close and the card's free room below tell.
        int written = fileXioWrite(out, copy_buffer, count);
        if (written != count)
        {
            left = (u32)(written < 0 ? count : count - written);
            status = written < 0 ? device_status(to, written) : -ENOSPC;
            break;
        }

        copied += (u32)count;
        // Progress for the watchdog (upgrade.h): a big card's file takes minutes.
        upgrade_progress();
    }

    fileXioClose(in);
    status = paths_closed(status, device_status(to, fileXioClose(out)));
    if (left > 0)
    {
        u32 free_bytes = 0;
        int look = io_room(to, &free_bytes);
        status = paths_card_short(status, look, free_bytes, left);
    }

    // The copy has every byte of the file, and its folder lists it with that size.
    u32 copy_size = 0;
    if (status == 0 && (copied != size || io_kind(to, &copy_size) != 1 || copy_size != size))
    {
        status = -EIO;
    }

    if (status < 0 && status != -ESTALE)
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

// The device each open file's handle is on, by the start of the name it was opened with ("mc0:/", "mc1:/", "mass0",
// "pfs0:"), whose statuses its calls give (device_status): a file the stick's transfer keeps open may be closed after
// another was opened, and a stick's FR_DISK_ERR (-1) read as a memory card's would be that card's swap sign. fileXio's
// handles are iomanX's slots, the lowest free one first, and Loadout Bay holds a few files at most; a handle past this
// table, whose device nothing would tell, is closed at once and its open answers -EMFILE, so no call on a file goes by
// another device's rules (a card's file would seek with fileXioLseek64, which MCMAN lacks).
#define HANDLES 64
static char handle_device[HANDLES][8];

// fd, a handle just opened on path, noted with its device; or -EMFILE.
static int handle_opened(int fd, const char *path)
{
    if (fd >= HANDLES)
    {
        fileXioClose(fd);
        return -EMFILE;
    }

    snprintf(handle_device[fd], sizeof(handle_device[fd]), "%.7s", path);
    return fd;
}

static const char *handle_io(int handle)
{
    return handle >= 0 && handle < HANDLES ? handle_device[handle] : "";
}

// The handle calls' statuses as a command answers them (io_status), so a chunk that goes on with the stick's kept file
// gives what any chunk gives.
static int handle_status(int handle, int status)
{
    return io_status(device_status(handle_io(handle), status));
}

static int io_open_write(const char *path, int create)
{
    listing_close();
    int fd = fileXioOpen(path, FIO_O_WRONLY | (create ? FIO_O_CREAT : 0), 0666);
    return fd < 0 ? io_status(create ? made_status(path, fd) : device_status(path, fd)) : handle_opened(fd, path);
}

// 64-bit on the stick and the hard disk, whose files may hold up to 4 GiB less a byte: fileXioLseek's int is negative from
// 2 GiB on. A memory card's MCMAN, an older kind of driver, has no 64-bit call.
static s64 io_size_so_far(int handle)
{
    s64 end = strncmp(handle_io(handle), "mc", 2) == 0 ? fileXioLseek(handle, 0, SEEK_END)
                                                        : fileXioLseek64(handle, 0, SEEK_END);
    return end < 0 ? handle_status(handle, (int)end) : end;
}

_Static_assert(FILEXIO_DEFAULT_RW_BUFFER_SIZE == PATHS_CARD_PIECE, "fileXio's buffer is a memory card's piece.");

static int io_write(int handle, const u8 *data, u32 length)
{
    int written = fileXioWrite(handle, (void *)data, (int)length);
    if (written < 0)
    {
        return handle_status(handle, written);
    }

    // The hard disk's driver tells a write's error at no call after it, so its partition's free room is asked.
    return (u32)written < length && strncmp(handle_io(handle), "pfs", 3) == 0 ? files_short_write(length - (u32)written)
                                                                              : written;
}

// A memory card's driver answers a close with a count; only a negative answer is a failure.
static int io_close(int handle)
{
    int closed = fileXioClose(handle);
    return closed < 0 ? handle_status(handle, closed) : 0;
}

// A file opened to read at offset: 64-bit on the stick and the hard disk, as io_size_so_far. A seek past the end is no error
// (a read there gives 0 bytes); a seek that fails closes the file.
static int io_open_read(const char *path, u64 offset)
{
    listing_close();
    int fd = fileXioOpen(path, FIO_O_RDONLY);
    if (fd < 0)
    {
        return io_status(device_status(path, fd));
    }

    fd = handle_opened(fd, path);
    if (fd < 0 || offset == 0)
    {
        return fd;
    }

    s64 at = strncmp(path, "mc", 2) == 0 ? fileXioLseek(fd, (int)offset, SEEK_SET)
                                          : fileXioLseek64(fd, (s64)offset, SEEK_SET);
    if (at < 0)
    {
        fileXioClose(fd);
        return io_status(device_status(path, (int)at));
    }

    return fd;
}

static int io_read(int handle, u8 *out, u32 length)
{
    int got = fileXioRead(handle, out, (int)length);
    return got < 0 ? handle_status(handle, got) : got;
}

// The first cluster of a file on the stick, as its FAT driver tells it for an open file (USBMASS_IOCTL_GET_CLUSTER).
// fileXioIoctl sends IOCTL_BUF_SIZE bytes of its argument, which the call doesn't read.
static int io_cluster(const char *path, u32 *cluster)
{
    static u8 unread[IOCTL_BUF_SIZE];
    listing_close();
    int fd = fileXioOpen(path, FIO_O_RDONLY);
    if (fd < 0)
    {
        return device_status(path, fd);
    }

    int first = fileXioIoctl(fd, USBMASS_IOCTL_GET_CLUSTER, unread);
    fileXioClose(fd);
    if (first < 0)
    {
        return device_status(path, first);
    }

    *cluster = (u32)first;
    return 0;
}

// Every call, from which paths_fs_for takes each device's: the hard disk and the stick rename; a memory card copies, with
// its room checked first. On the stick, a rename cut short can leave two names on one cluster chain, which its first
// cluster tells (paths_twin_busy).
static const struct paths_fs io_access = {io_entry,      io_remove,      io_rmdir, io_rename, io_kind,    io_copy,      io_room,
                                          io_open_write, io_size_so_far, io_write, io_close,  io_ready,   io_cluster,
                                          listing_close, io_open_read,   io_read,  io_marked};
static struct paths_fs device_access[GUARD_MASS + 1];

static const struct paths_fs *access_of(enum guard_device device)
{
    struct paths_fs *fs = &device_access[device];
    if (fs->entry == NULL)
    {
        paths_fs_for(device, &io_access, fs);
    }

    return fs;
}

static const struct paths_fs *access_for(const struct guard_path *path)
{
    return access_of(path->device);
}

// Closes the file the stick's transfer keeps open (paths_transfer_end): a .part whose close failed and that went, as a
// failed chunk's, ends its transfer, so no later chunk goes into it. One that stays, with no stick there or another, stays
// this connection's (part_open), so a later chunk, the connection's end or a PATH_DELETE without the yes removes it once
// the same stick is back. The close's status for a write.
static int end_transfer(void)
{
    int removed = 0;
    int closed = paths_transfer_end(&steps, access_of(GUARD_MASS), &transfer, &removed);
    if (removed)
    {
        part_open = 0;
    }

    return closed;
}

void paths_end_transfer(void)
{
    end_transfer();
}

int paths_stick_twin_busy(const char *io)
{
    return paths_twin_busy(access_of(GUARD_MASS), io);
}

int paths_kind(const char *io, u32 *size)
{
    return io_kind(io, size);
}

int paths_errno(int status)
{
    return io_status(status);
}

int paths_error(const char *io, int status)
{
    return io_status(device_status(io, status));
}

int paths_made_error(const char *io, int status)
{
    return io_status(made_status(io, status));
}

int paths_removed_error(const char *io, int status)
{
    status = removed_status(io, status);
    return status == PATHS_MARKED ? -EACCES : io_status(status);
}

// Whether the .part of file, whose delete was asked, may still be there: it stays this connection's then, whose end deletes
// it once its device answers again.
static int part_left(const struct guard_path *file)
{
    char part[IO_BYTES];
    u32 size = 0;
    return paths_io(file, PATHS_PART, part, sizeof(part)) == 0 && io_kind(part, &size) != 0;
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

int paths_card_modes(const struct guard_path *path, void (*take)(void *context, const char *name, u32 mode), void *context)
{
    int port = path->device == GUARD_MC1;
    char pattern[IO_BYTES];
    if (card_name(path, path->inner[0] != '\0' ? "/*" : "*", pattern, sizeof(pattern)) < 0)
    {
        return 0;
    }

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
            take(context, name, card_table[i].AttrFile);
        }

        if (result < CARD_TABLE_ENTRIES)
        {
            return 0;
        }
    }
}

// A PATH_LIST page's entries at out and their count, which take_list_mode gives their modes.
struct list_modes
{
    u8 *out;
    u32 count;
    u32 cursor;
    enum guard_device device;
};

static void take_list_mode(void *context, const char *name, u32 mode)
{
    struct list_modes *page = context;
    paths_list_mode(page->device, page->out, page->count, name, mode, &page->cursor);
}

// Gives the count entries at out, a page of the card folder at path, their modes (paths_list_mode) from libmc's mcGetDir
// through the BIOS's MCSERV, as fileXio keeps only the kind and the read, write and execute bits of an older driver's
// modes. 0; -ESTALE when the card's driver says another card was put in (the slot's swap sign), as for any read; any other
// failure leaves the modes 0, which Loadout reads as not given.
static int card_modes(const struct guard_path *path, u8 *out, u32 count)
{
    struct list_modes page = {out, count, 0, path->device};
    return count == 0 ? 0 : paths_card_modes(path, take_list_mode, &page);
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
    if (status == 0)
    {
        // With the IOP's free memory as it is now, which the setup's own read doesn't measure.
        status = setup_console_info(info, sizeof(info));
    }

    if (status < 0)
    {
        return status;
    }

    size_t length = strlen(info);
    memcpy(out, info, length);
    *out_length = (u32)length;
    return 0;
}

// The folder PATH_LIST reads, open, and its device.
struct list_folder
{
    int dir;
    enum guard_device device;
};

// Its next entry (paths_next).
static int list_next(void *context, char *name, size_t name_size, int *is_folder, u64 *size, u32 *modified)
{
    struct list_folder *listing = context;
    iox_dirent_t entry;
    int result = fileXioDread(listing->dir, &entry);
    if (result <= 0)
    {
        return result;
    }

    snprintf(name, name_size, "%s", entry.name);
    *is_folder = paths_is_folder(listing->device == GUARD_MC0 || listing->device == GUARD_MC1, entry.stat.mode);
    *size = (u64)entry.stat.hisize << 32 | entry.stat.size;
    *modified = paths_entry_seconds(listing->device, entry.stat.mtime);
    return 1;
}

int paths_list(const char *text, u32 flags, u32 first, u8 *out, u32 *total, u32 *count)
{
    *total = 0;
    *count = 0;
    struct guard_path path;
    char folder[IO_BYTES];
    int status = prepare(text, PATHS_USE_READ, &path, NULL);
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

    struct list_folder listing = {fileXioDopen(folder), path.device};
    if (listing.dir < 0)
    {
        return io_status(device_status(folder, listing.dir));
    }

    // A listing that fails part-way is that failure, never the folder's end.
    int result = paths_list_fill(list_next, &listing, flags, first, out, total, count);
    fileXioDclose(listing.dir);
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
    status = paths_spelling(&setup, PATHS_SPELL_MAKE, &path);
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
        end_transfer();
        return -EINVAL;
    }

    // A chunk that goes on with the file the stick's transfer keeps open: no name looked up, no kind asked, no open.
    int taken = 0;
    int got = paths_read_kept(&steps, &cards, &setup, access_of(GUARD_MASS), &transfer, text, offset, length, out, &taken);
    if (taken)
    {
        return io_status(got);
    }

    end_transfer();
    struct guard_path path;
    char file[IO_BYTES];
    int exact = 0;
    int status = prepare(text, PATHS_USE_READ, &path, &exact);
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

    // On the stick the file stays open for the next chunk, noted with the request's text and the stick it is read on (a read
    // takes a stick swapped since the connection's first look as it is, but goes on only on the one it opened the file on).
    int keep = path.device == GUARD_MASS;
    if (status == 0 && keep)
    {
        status = paths_tree_stick(&steps, &path, 0, &transfer.mark);
        snprintf(transfer.text, sizeof(transfer.text), "%s", text);
    }

    if (status < 0)
    {
        return io_status(status);
    }

    // Opened at offset, 64-bit on the stick and the hard disk (io_open_read), and closed at once there and on a memory card.
    status = paths_read_on(access_for(&path), &transfer, keep, file, offset, length, out);
    if (path.device == GUARD_HDD && status >= 0 && (u32)status < length)
    {
        files_after_short_read();
    }

    return io_status(status);
}

// A count or a delete that failed has ended by now (paths_tree, paths_delete), the hard disk's files are closed after each
// chunk, and a .part this connection writes there is found again by its name: only the folder walks' listing may be open.
void paths_after_error(int status)
{
    if (status == -EIO || files_error_kept(status))
    {
        paths_tree_stop();
        files_close();
    }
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

    int status = prepare(text, new_card_file ? PATHS_USE_MAKE_ON_CARD : PATHS_USE_MAKE, path, NULL);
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

    status = io_status(mount_for(path, 1));
    if (status < 0)
    {
        return status;
    }

    status = paths_io(path, "", file, IO_BYTES);
    return status < 0 ? status : paths_io(path, PATHS_PART, part, IO_BYTES);
}

int paths_write(const char *text, u32 flags, u32 offset, const u8 *data, u32 length, char *reason)
{
    reason[0] = '\0';
    if (length == 0 || length > PATHS_CHUNK_MAX)
    {
        end_transfer();
        return -EINVAL;
    }

    // A chunk that goes on with the .part the stick's transfer keeps open: judged as every chunk, but no name looked up, no
    // kind asked, no open. Its statuses are the ones below (the handle's calls give io_status's); a failed chunk, its
    // .part gone, ends the transfer, as does a refused one whose close failed and deleted the .part (over).
    if ((flags & PATHS_FLAG_NEW_CARD_FILE) == 0)
    {
        int taken = 0;
        int over = 0;
        const struct guard_path *own_file = part_open ? &part_file : NULL;
        int status = paths_write_kept(&steps, &cards, &setup, access_of(GUARD_MASS), &transfer, own_file, text, flags, offset,
                                      data, length, reason, &taken, &over);
        if (over)
        {
            part_open = part_left(&part_file);
        }

        if (taken)
        {
            return status;
        }
    }

    end_transfer();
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
        return io_status(paths_write_new(access_of(GUARD_MC0), &new_file, &path, offset, data, length));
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

    // A failed chunk, its close included, has deleted the .part: the transfer is over. A later chunk goes only into this
    // connection's own .part (-EINVAL otherwise, nothing touched). On the stick the .part stays open for the next chunk,
    // noted with the request's text and the stick it is on, the connection's first (paths_find_device looked).
    int keep = path.device == GUARD_MASS;
    if (keep)
    {
        snprintf(transfer.text, sizeof(transfer.text), "%s", text);
        transfer.mark = stick.mark;
    }

    status = paths_write_on(access_for(&path), &transfer, keep, part, offset, data, length, is_part_file(&path));
    if (status < 0)
    {
        sync_device(&path);
        // A .part whose delete failed too is still this connection's, the first chunk's own as well: its end tries again.
        int ours = is_part_file(&path);
        int left = (ours || transfer.made) && part_left(&path);
        if (ours || left)
        {
            part_file = path;
            part_open = left;
        }

        return marked_status(status, PATHS_MARKED_PART, reason);
    }

    part_file = path;
    part_open = 1;
    return 0;
}

int paths_commit(const char *text, u32 flags, u32 size, char *reason)
{
    const u32 both = PATHS_FLAG_NEW_CARD_FILE | PATHS_FLAG_CUT;
    reason[0] = '\0';
    // The .part the stick's transfer keeps open is closed first, whatever the path, before anything else looks at the
    // stick: FatFs writes its folder entry, with its size, as it closes it, and a rename of a file still open would have
    // that entry written over. A close of this commit's own .part that failed answers the close's error, the .part gone
    // on the stick it was written on and otherwise still this connection's (end_transfer).
    struct guard_path kept_file = part_file;
    int kept_write = transfer.handle >= 0 && transfer.writing && part_open;
    int closed = end_transfer();
    struct guard_path path;
    char file[IO_BYTES];
    char part[IO_BYTES];
    int status = prepare_write(text, flags, &path, file, part, reason);
    if (status < 0 || (flags & both) == both)
    {
        return status < 0 ? status : -EINVAL;
    }

    if ((flags & PATHS_FLAG_NEW_CARD_FILE) != 0)
    {
        return io_status(paths_commit_new(access_of(GUARD_MC0), &new_file, &path, size));
    }

    if (closed < 0 && kept_write && paths_is_own_file(&kept_file, &path))
    {
        return closed;
    }

    if (paths_is_new_file(&new_file, &path))
    {
        new_file.open = 0;
    }

    // A size this connection's own .part doesn't hold deletes it (-EPIPE): its transfer is over. A file of 0 bytes is made
    // here, from an empty .part.
    int own = is_part_file(&path);
    status = paths_commit_ready(access_for(&path), part, size, own);
    if (status < 0)
    {
        sync_device(&path);
        if (own && status == -EPIPE)
        {
            part_open = part_left(&path);
        }

        return marked_status(status, PATHS_MARKED_PART, reason);
    }

    // The new file's data is on the disk before any name changes. After a failure the .part goes, unless an old file lost
    // its name and couldn't get it back: then it is the new file, beside the old one's .bak, and the connection's end
    // leaves it too.
    sync_device(&path);
    status = (flags & PATHS_FLAG_CUT) != 0 ? paths_drop_cut(access_for(&path), file) : 0;
    if (status < 0)
    {
        // Nothing changed, and the .part is still this connection's.
        return io_status(status);
    }

    status = paths_commit_part(access_for(&path), file, part);
    sync_device(&path);
    if (is_part_file(&path))
    {
        part_open = 0;
    }

    return marked_status(status, PATHS_MARKED_BAK, reason);
}

int paths_mkdir(const char *text, u32 flags, char *reason)
{
    reason[0] = '\0';
    struct guard_path path;
    char folder[IO_BYTES];
    // A save's folder on a memory card may have an odd name, as real saves do.
    int status = prepare(text, PATHS_USE_MAKE_ON_CARD, &path, NULL);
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

    status = made_status(folder, fileXioMkdir(folder, 0777));
    sync_device(&path);
    return io_status(status);
}

// The .part this connection's PATH_WRITE started, path: deleted without a yes, as its write was judged with it, but never
// one on its name's cluster chain (paths_end_part).
static int delete_open_part(const struct guard_path *path)
{
    int status = mount_for(path, 1);
    if (status == 0)
    {
        status = paths_end_part(access_for(path), &part_file);
        sync_device(path);
        part_open = part_left(&part_file);
    }

    return io_status(status);
}

// A folder's delete, which goes on over several requests with PATHS_FLAG_STEPS, its path as it was prepared, and the look
// for the setup it was judged by (setup_finds).
static struct paths_delete deletion;
static struct guard_path deletion_path;
static u32 deletion_setup;

// The clock of one step. It answers once its judging has taken DELETE_REPLY_MICROSECONDS, or its deletes have taken
// paths_delete_least of the read before them: on the stick that read passes the places of every entry deleted before, which
// in a folder of 10,000 files takes a second or two, and would else be most of each step.
struct delete_clock
{
    u64 since; // the step's start, then its first delete
    u64 least; // how long the deletes go on
    int deleting;
};

static int delete_pause(void *context, int deleted)
{
    struct delete_clock *clock = context;
    u64 now = bench_now_microseconds();
    if (deleted == 0)
    {
        clock->least = paths_delete_least(clock->deleting ? now - clock->since : 0);
        clock->since = now;
        clock->deleting = 1;
        return 0;
    }

    return now - clock->since >= clock->least;
}

void paths_delete_stop(void)
{
    if (deletion.open)
    {
        paths_delete_end(&deletion);
        listing_close();
    }
}

// A step of the folder's delete, at the path it began with: what it deleted is on the disk before the answer.
static int delete_step(char *reason)
{
    struct delete_clock clock = {bench_now_microseconds(), DELETE_REPLY_MICROSECONDS, deletion.deleting};
    int steps_asked = (deletion.flags & PATHS_FLAG_STEPS) != 0;
    int status = paths_delete_step(access_for(&deletion_path), &setup, &deletion, steps_asked ? delete_pause : NULL, &clock);
    if (deletion.deleting)
    {
        listing_close();
        sync_device(&deletion_path);
    }

    set_reason(reason, deletion.reason);
    return status < 0 && !deletion.refused ? io_status(status) : status;
}

// What a PATH_DELETE that doesn't go on does: 0 once a file is gone (*kept when it stays as its .bak), a negative errno, or
// 1 with a folder's delete started.
static int delete_begin(const char *text, u32 flags, char *reason, int *kept)
{
    struct guard_path path;
    char file[IO_BYTES];
    char wire[GUARD_PATH_MAX + 1];
    int exact = 0;
    int status = prepare(text, PATHS_USE_CHANGE, &path, &exact);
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
        return io_status(paths_drop_new(access_of(GUARD_MC0), &new_file));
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

    // A file kept as its .bak is renamed, which writes.
    if (status == 0)
    {
        status = mount_as(&path, keep ? FILES_WRITE : FILES_DELETE);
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

    // What is marked read-only stays, but a file kept as its .bak is only renamed.
    int marked = path.device == GUARD_MASS && !(kind == 1 && keep) ? io_marked(file) : 0;
    if (marked != 0)
    {
        return marked_status(marked > 0 ? PATHS_MARKED : marked, PATHS_MARKED_ITSELF, reason);
    }

    // Everything in a folder is judged before anything is deleted (paths_delete_step).
    if (kind == 2)
    {
        listing_close();
        deletion_path = path;
        deletion_setup = setup_finds;
        // Files in it may be kept as their .bak too.
        status = io_status(mount_for(&path, 1));
        if (status < 0)
        {
            return status;
        }

        status = paths_delete_start(&deletion, text, flags, file, wire, class, reason, keep);
        return status < 0 ? status : 1;
    }

    status = paths_status(class, flags);
    if (status < 0)
    {
        return status;
    }

    *kept = keep;
    status = paths_delete_entry(access_for(&path), &setup, file, wire, kind, keep);
    listing_close();
    sync_device(&path);
    return status < 0 ? marked_status(status, keep ? PATHS_MARKED_BAK : PATHS_MARKED_ITSELF, reason) : 0;
}

int paths_delete(const char *text, u32 flags, char *reason, u8 *out, u32 *out_length)
{
    reason[0] = '\0';
    int kept = 0;
    int status = paths_delete_go_on(&deletion, text, flags);
    if (status == 1)
    {
        // As PATH_TREE's "go on": the device and the setup are looked at again, as for any change, and the partition's
        // mount, but not the path's names, as any command that could change them ends the delete first.
        status = paths_find_device(&steps, &cards, &deletion_path, 1);
        if (status == 0 && deletion_setup != setup_finds)
        {
            status = -ESTALE;
        }

        if (status == 0)
        {
            status = mount_for(&deletion_path, 1);
        }

        status = status < 0 ? io_status(status) : 1;
    }
    else
    {
        // A delete that starts, or a request that isn't its "go on", ends the one before it.
        paths_tree_stop();
        paths_delete_stop();
        memset(&deletion, 0, sizeof(deletion));
        status = status < 0 ? status : delete_begin(text, flags, reason, &kept);
    }

    int folder = deletion.open;
    if (status == 1)
    {
        status = delete_step(reason);
    }

    if (status < 0)
    {
        paths_delete_stop();
    }
    else if (!folder)
    {
        // A file is one of one, unless it stays as its .bak.
        deletion.files = 1;
        deletion.files_gone = !kept;
    }

    if ((flags & PATHS_FLAG_STEPS) != 0 && (status == 0 || folder))
    {
        paths_delete_reply(&deletion, out);
        *out_length = PATHS_DELETE_REPLY_BYTES;
    }

    return status;
}

int paths_rename(const char *from_text, const char *to_text, u32 flags, char *reason)
{
    reason[0] = '\0';
    struct guard_path from;
    struct guard_path to;
    int exact = 0;
    int status = prepare(from_text, PATHS_USE_CHANGE, &from, &exact);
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
        status = paths_spelling(&setup, PATHS_SPELL_CHANGE, &to);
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
    if (status < 0)
    {
        return status;
    }

    // Never onto a name that is taken; on the stick, never either name of a pair a rename cut short left on one cluster
    // chain (-EBUSY).
    status = paths_rename_found(fs, &from, &to, from_file, to_file, kind);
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
    int status = prepare(text, PATHS_USE_CHANGE, &path, NULL);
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
        status = paths_setinfo_inside(access_of(GUARD_MC0), &setup, &path, io, reason);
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

// PATH_TREE's count, which goes on over several requests: its walk keeps its place in the folder walks' state, and the
// folder it reads stays open between its replies (listing), so any other command ends it first (paths_tree_stop), as that
// command may walk, change or unmount what the count reads; so does the connection's end (paths_close).
static struct paths_tree tree;
// The count's path as it began, prepared for the command: a "go on" reads on there.
static struct guard_path tree_path;
// The mark of the USB stick a count there began on, which each "go on" looks for again (paths_tree_stick).
static struct paths_mark tree_mark;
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
    listing_close();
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
    if (!going_on)
    {
        // A count that starts, or a request that isn't its "go on", ends the one before it and closes its folder.
        paths_tree_stop();
    }

    // Only read. A "go on" reads on in the folder its count left open, from where it paused, at the path the count began
    // with: it looks at the device again and finds the setup, as prepare does (paths_find_device: -EBUSY while an install
    // is open, -ENODEV for a stick taken out; a setup found again closes the folder first, ensure_setup), looks at the
    // stick's mark (below) and the partition's mount, but doesn't look up the path's names again (prepare's exact_names),
    // which would close the folder, to be read again from its start: a reply for each file, once that read alone took a
    // reply's second (task-03b-debug.md). The count began on those names, and any command that could change them ends it
    // first.
    struct guard_path path;
    char io[IO_BYTES];
    int exact = 0;
    if (going_on)
    {
        path = tree_path;
        status = paths_find_device(&steps, &cards, &path, 0);
    }
    else if (status == 0)
    {
        status = prepare(text, PATHS_USE_READ, &path, &exact);
    }

    // On the USB stick the count takes the stick's mark as it starts, and each "go on" looks for it again before it
    // reads on: a stick swapped between two replies ends the count (-ESTALE), also where the reply before paused right
    // after a folder's entry, whose next read opens that folder fresh on whatever stick is there, as no stale listing of
    // the stick before then tells it.
    if (status == 0)
    {
        status = paths_tree_stick(&steps, &path, going_on, &tree_mark);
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
        int marked = kind > 0 && path.device == GUARD_MASS && path.inner[0] != '\0' && io_marked(io) > 0;
        status = kind > 0 ? paths_tree_start(&setup, text, &path, io, kind, size, marked, &tree) : kind == 0 ? -ENOENT : kind;
        tree_path = path;
    }

    // The walk closes its folder as the count ends, done or failed, and keeps it open while it pauses for the reply.
    if (status == 0 && !tree.done)
    {
        status = paths_tree_walk(access_for(&path), &setup, &tree, tree_pause, NULL);
    }

    if (status < 0)
    {
        paths_tree_stop();
        return io_status(status);
    }

    paths_tree_reply(&tree, out);
    *out_length = PATHS_TREE_REPLY_BYTES;
    return 0;
}

int paths_save_allowed(const char *start_path)
{
    // ELF_SAVE may write on the stick: a count of its free clusters cut short would no longer hold. A stick swapped since
    // the connection's first look at it is refused; one swapped before the connection is its baseline (paths.h).
    paths_count_drop(&count);
    int status = ensure_setup();
    if (status == 0 && strncasecmp(start_path, "mass", 4) == 0)
    {
        status = io_status(paths_stick_look(&steps, NULL));
    }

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
    status = paths_card_format_rule(access_of(GUARD_MC0), &setup, port, &unformatted, reason);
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
    paths_delete_end(&deletion);
    listing_close();
    // The file the stick's transfer keeps open is closed before its .part goes below: this FatFs locks no file, and the
    // close of a file deleted while it was open would write its folder entry over another's.
    end_transfer();
    // A transfer the connection left without its commit: its .part would only take room, on a card most of all. On a card
    // swapped since, the file of that name isn't this connection's.
    if (part_open)
    {
        // Never one on its name's cluster chain (paths_end_part); on the stick, never on another stick than the one the
        // .part was written to.
        if (device_ready(&part_file, 1) == 0 && (part_file.device != GUARD_MASS || paths_stick_look(&steps, NULL) == 0)
            && mount_for(&part_file, 1) == 0)
        {
            paths_end_part(access_for(&part_file), &part_file);
            sync_device(&part_file);
        }

        part_open = 0;
    }

    // A new card file the connection left without its commit is removed as a .part is, but on a card swapped since.
    paths_drop_new(access_of(GUARD_MC0), &new_file);
    new_file.open = 0;
    known = 0;
    setup_forget();
    paths_cards_forget(&cards);
    paths_stick_forget(&stick);
    files_close();
    files_forget();
}

#endif
