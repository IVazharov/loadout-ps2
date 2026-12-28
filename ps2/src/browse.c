// PATH_BROWSE and PATH_CLASSES. See browse.h.
// Listing has no POSIX form here, so the console part calls fileXio directly.
#define NEWLIB_PORT_AWARE

#include "browse.h"

#include "paths.h"
#include "paths_internal.h"

#include <errno.h>
#include <stdio.h>
#include <string.h>

// A new file or folder is judged as a name no rule names: the class of what the folder takes, whatever its name. A name's
// own rule (a program while a launcher's settings can't be read, a launcher's file) is PATH_CLASSES' to tell.
#define NEW_NAME "x"
// A folder whose path leaves no room for a name: no name makes a path there, so nothing new is made.
#define NO_ROOM_REASON "A name here would make the path too long for the PS2."
// Where a reply's entries (PATH_BROWSE) or values (PATH_CLASSES) go while it is made: after the most a table takes. The
// end moves them to just after the table.
#define BROWSE_ENTRIES_AT (BROWSE_HEADER_BYTES + BROWSE_REASONS * GUARD_REASON_MAX)
#define CLASSES_VALUES_AT (BROWSE_CLASSES_HEADER_BYTES + BROWSE_REASONS * GUARD_REASON_MAX)

static void put_u32(u8 *at, u32 value)
{
    at[0] = (u8)value;
    at[1] = (u8)(value >> 8);
    at[2] = (u8)(value >> 16);
    at[3] = (u8)(value >> 24);
}

static int on_card(const struct guard_path *path)
{
    return path->device == GUARD_MC0 || path->device == GUARD_MC1;
}

// The index of reason in a reply's table (1 on), which takes it while it has room (BROWSE_REASONS): 0 for no reason, -1
// when the table is full.
static int reason_index(char table[][GUARD_REASON_MAX], u32 *reasons, const char *reason)
{
    if (reason[0] == '\0')
    {
        return 0;
    }

    for (u32 i = 0; i < *reasons; i++)
    {
        if (strcmp(table[i], reason) == 0)
        {
            return (int)i + 1;
        }
    }

    if (*reasons >= BROWSE_REASONS)
    {
        return -1;
    }

    snprintf(table[*reasons], GUARD_REASON_MAX, "%s", reason);
    return (int)++*reasons;
}

// The table, NUL-padded, at out.
static void put_table(u8 *out, char table[][GUARD_REASON_MAX], u32 reasons)
{
    memset(out, 0, reasons * GUARD_REASON_MAX);
    for (u32 i = 0; i < reasons; i++)
    {
        memcpy(out + i * GUARD_REASON_MAX, table[i], strnlen(table[i], GUARD_REASON_MAX - 1));
    }
}

// The place named name in the page's folder: its text with its names' bytes into text, its wire form into wire
// (PATHS_PATH_BYTES) and its parsed path. 0, or -ENAMETOOLONG for a place the PATH commands can't name (paths_nameable).
static int place_in(const struct browse_page *page, const char *name, char *text, char *wire, struct guard_path *path)
{
    int written = snprintf(text, GUARD_PATH_MAX + 2, "%s/%s", page->text, name);
    if (written < 0 || written > GUARD_PATH_MAX || !paths_nameable(text, wire))
    {
        return -ENAMETOOLONG;
    }

    return paths_parse(wire, PATHS_EXISTING, path, NULL) == 0 ? 0 : -ENAMETOOLONG;
}

// The class a change to the entry at path gets: the strictest of deleting it (as a file once it is found one), renaming
// it away and, for a file, replacing it; a folder's contents aren't walked, and a folder on a memory card, which renames
// files only, is judged by its delete. An existing entry's reason is its delete's first, as it is there already. *keeps is
// 1 for a file a delete keeps as its .bak (Confirm by itself, not only by the memory card's question).
static enum guard_class judge_entry(const struct guard_setup *setup, const struct guard_path *path, int is_folder,
                                    int *keeps, char *reason)
{
    char why[GUARD_REASON_MAX];
    int keep = 0;
    enum guard_class class = paths_delete_class(setup, path, &keep, reason);
    if (!is_folder)
    {
        paths_file_rule(setup, path, &class, reason);
    }

    *keeps = !is_folder && keep && class == GUARD_CONFIRM;
    if (!is_folder || !on_card(path))
    {
        enum guard_class renamed = paths_classify(setup, path, GUARD_RENAME_FROM, why);
        if (!is_folder)
        {
            paths_file_rule(setup, path, &renamed, why);
        }

        paths_strictest(&class, reason, renamed, why);
    }

    if (!is_folder)
    {
        paths_strictest(&class, reason, paths_write_class(setup, path, why), why);
    }

    // A settings file's name in another case is refused for every change (paths_spelling), so nothing is asked.
    paths_change_refused(setup, path, &class, reason);
    *keeps = *keeps && class != GUARD_NEVER;
    return class;
}

// --- PATH_BROWSE ---

static char place_text[GUARD_PATH_MAX + 2];
static char place_wire[PATHS_PATH_BYTES];
static struct guard_path place;

int browse_start(struct browse_page *page, const struct guard_setup *setup, const struct guard_path *folder, u32 first,
                 u8 *out, u32 room)
{
    memset(page, 0, sizeof(*page));
    page->setup = setup;
    page->folder = *folder;
    page->first = first;
    page->out = out;
    page->room = room < BROWSE_REPLY_MAX ? room : BROWSE_REPLY_MAX;
    if (guard_format(folder, page->text, sizeof(page->text)) != 0)
    {
        return -ENAMETOOLONG;
    }

    // A device's root ("mc0:/") ends in its own '/': each place in it adds its '/' and name.
    size_t length = strlen(page->text);
    if (length > 0 && page->text[length - 1] == '/')
    {
        page->text[length - 1] = '\0';
    }

    // A name of one byte is the shortest: where it makes no path, no name does.
    char file_reason[GUARD_REASON_MAX] = NO_ROOM_REASON;
    char folder_reason[GUARD_REASON_MAX] = NO_ROOM_REASON;
    enum guard_class file_class = GUARD_NEVER;
    enum guard_class folder_class = GUARD_NEVER;
    if (place_in(page, NEW_NAME, place_text, place_wire, &place) == 0)
    {
        file_class = paths_write_class(setup, &place, file_reason);
        folder_class = paths_classify(setup, &place, GUARD_MKDIR, folder_reason);
    }

    // Two reasons at most: the table has room for them.
    page->new_file[0] = (u8)file_class;
    page->new_file[1] = (u8)reason_index(page->table, &page->reasons, file_reason);
    page->new_folder[0] = (u8)folder_class;
    page->new_folder[1] = (u8)reason_index(page->table, &page->reasons, folder_reason);
    return 0;
}

void browse_add(struct browse_page *page, const char *name, int is_folder, u64 size, u32 modified)
{
    if (name[0] == '\0' || strcmp(name, ".") == 0 || strcmp(name, "..") == 0)
    {
        return;
    }

    if (place_in(page, name, place_text, place_wire, &place) != 0)
    {
        page->left_out++;
        return;
    }

    u32 index = page->total++;
    if (index < page->first || page->full)
    {
        return;
    }

    // The name's wire form: the escaped path's last name.
    const char *wire = strrchr(place_wire, '/') + 1;
    u32 length = (u32)strlen(wire);
    u32 bytes = (BROWSE_ENTRY_FIXED + length + 3) & ~3u;
    if (page->count >= BROWSE_PAGE || BROWSE_ENTRIES_AT + page->used + bytes > page->room)
    {
        page->full = 1;
        return;
    }

    char reason[GUARD_REASON_MAX];
    int keeps = 0;
    enum guard_class class = judge_entry(page->setup, &place, is_folder, &keeps, reason);
    int reason_at = reason_index(page->table, &page->reasons, reason);
    if (reason_at < 0)
    {
        page->full = 1;
        return;
    }

    u8 *at = page->out + BROWSE_ENTRIES_AT + page->used;
    memset(at, 0, bytes);
    put_u32(at, (is_folder ? BROWSE_FLAG_FOLDER : 0) | (u32)class << BROWSE_CLASS_SHIFT | (keeps ? BROWSE_FLAG_KEEPS_BAK : 0)
                    | (u32)reason_at << BROWSE_REASON_SHIFT);
    put_u32(at + 4, is_folder ? 0 : size >= PATHS_BIG_FILE ? 0xFFFFFFFFu : (u32)size);
    put_u32(at + 8, modified);
    at[12] = (u8)length;
    at[13] = (u8)(length >> 8);
    memcpy(at + BROWSE_ENTRY_FIXED, wire, length);
    page->used += bytes;
    page->count++;
}

int browse_fill(struct browse_page *page, browse_next next, void *context)
{
    // A PFS name has at most 255 bytes.
    static char name[256];
    int is_folder = 0;
    u64 size = 0;
    u32 modified = 0;
    int status;
    while ((status = next(context, name, sizeof(name), &is_folder, &size, &modified)) > 0)
    {
        browse_add(page, name, is_folder, size, modified);
    }

    return status < 0 ? status : 0;
}

void browse_set_mode(struct browse_page *page, const char *name, u32 mode)
{
    // The name's wire form: paths_escape keeps what stands before a path's first ':', the device, as it is.
    static char text[GUARD_PATH_MAX + 2];
    static char wire[3 * GUARD_PATH_MAX + 2];
    int written = snprintf(text, sizeof(text), ":%s", name);
    if (written < 0 || (size_t)written >= sizeof(text) || paths_escape(text, wire, sizeof(wire)) != 0)
    {
        return;
    }

    size_t length = strlen(wire + 1);
    for (u32 used = 0; used < page->used;)
    {
        u8 *at = page->out + BROWSE_ENTRIES_AT + used;
        u32 entry_length = (u32)at[12] | (u32)at[13] << 8;
        if (entry_length == length && memcmp(at + BROWSE_ENTRY_FIXED, wire + 1, length) == 0)
        {
            u32 flags = ((u32)at[0] | (u32)at[1] << 8 | (u32)at[2] << 16 | (u32)at[3] << 24) & 0xFFFFu;
            put_u32(at, flags | (mode & 0xFFFFu) << BROWSE_MODE_SHIFT);
            return;
        }

        used += (BROWSE_ENTRY_FIXED + entry_length + 3) & ~3u;
    }
}

u32 browse_end(struct browse_page *page)
{
    u32 table_bytes = page->reasons * GUARD_REASON_MAX;
    memmove(page->out + BROWSE_HEADER_BYTES + table_bytes, page->out + BROWSE_ENTRIES_AT, page->used);
    put_u32(page->out, page->total);
    put_u32(page->out + 4, page->count);
    put_u32(page->out + 8, page->left_out);
    page->out[12] = page->new_file[0];
    page->out[13] = page->new_file[1];
    page->out[14] = page->new_folder[0];
    page->out[15] = page->new_folder[1];
    put_u32(page->out + 16, page->reasons);
    put_u32(page->out + 20, page->stick.clusters);
    put_u32(page->out + 24, page->stick.cluster);
    put_u32(page->out + 28, page->stick.serial);
    put_table(page->out + BROWSE_HEADER_BYTES, page->table, page->reasons);
    return BROWSE_HEADER_BYTES + table_bytes + page->used;
}

// --- PLACE_SPACE ---

static void put_u64(u8 *at, u64 value)
{
    put_u32(at, (u32)value);
    put_u32(at + 4, (u32)(value >> 32));
}

int browse_place_request(const u8 *payload, u32 length, struct guard_path *root)
{
    u32 flags = 0;
    const char *text = NULL;
    if (paths_request(payload, length, 0, 1, 0, &flags, &text) != 0 || paths_parse(text, PATHS_EXISTING, root, NULL) != 0)
    {
        return -EINVAL;
    }

    // A place's root: the stick's or a card's, or a partition's, which has a name.
    int partition = root->device == GUARD_HDD;
    return root->inner[0] == '\0' && (!partition || root->partition[0] != '\0') ? 0 : -EINVAL;
}

void browse_stick_room(const struct paths_mark *mark, u32 free_clusters, struct browse_room *room)
{
    room->total = (u64)mark->clusters * mark->cluster;
    room->free = (u64)free_clusters * mark->cluster;
    room->unit = mark->cluster;
    room->flags = BROWSE_PLACE_OPENS;
    room->serial = mark->serial;
}

void browse_card_room(u32 free_kb, struct browse_room *room)
{
    room->total = 0;
    room->free = (u64)free_kb * PATHS_CARD_CLUSTER;
    room->unit = PATHS_CARD_CLUSTER;
    room->flags = BROWSE_PLACE_OPENS;
    room->serial = 0;
}

void browse_partition_room(u64 total, int mounted, u32 zone_bytes, u32 free_zones, struct browse_room *room)
{
    room->total = total;
    room->free = mounted ? (u64)zone_bytes * free_zones : 0;
    room->unit = mounted ? zone_bytes : 0;
    room->flags = mounted ? BROWSE_PLACE_OPENS : 0;
    room->serial = 0;
}

int browse_partition_total(struct parts_list *list, const char *partition, u64 *total)
{
    *total = 0;
    int found = 0;
    struct parts_entry entry;
    int status;
    while ((status = parts_next(list, &entry)) > 0)
    {
        // The driver's names, exact, as it opens them: a sub-partition is listed under its main partition's.
        if (strcmp(entry.name, partition) == 0)
        {
            found |= !entry.sub;
            *total += (u64)entry.sectors * 512u;
        }
    }

    if (status < 0)
    {
        return status;
    }

    return found ? 0 : -ENOENT;
}

int browse_partition_place(struct parts_list *list, const struct browse_partition_calls *calls, void *context,
                           const char *partition, struct browse_room *room)
{
    u64 total = 0;
    int status = browse_partition_total(list, partition, &total);
    if (status < 0)
    {
        return status;
    }

    // One that doesn't mount isn't prepared for files, whatever the driver answers: no PFS, a broken one, or one of the
    // PS2's own system partitions, which wants its password.
    u32 zone = 0;
    u32 zones = 0;
    int mounted = calls->mount(context) == 0;
    if (mounted)
    {
        status = calls->zones(context, &zone, &zones);
        if (status < 0)
        {
            return status;
        }
    }

    browse_partition_room(total, mounted, zone, zones, room);
    return 0;
}

void browse_place_reply(const struct browse_room *room, u8 *out)
{
    put_u64(out, room->total);
    put_u64(out + 8, room->free);
    put_u32(out + 16, room->unit);
    put_u32(out + 20, room->flags);
    put_u32(out + 24, room->serial);
    put_u32(out + 28, 0);
}

// --- PATH_CLASSES ---

static char classes_text[GUARD_PATH_MAX + 2];
static struct guard_path classes_path;
static char classes_table[BROWSE_REASONS][GUARD_REASON_MAX];

// The class of the path relative (escaped, a folder's ending in '/') under the folder whose wire text is folder, with its
// reason: a file's as a PATH_WRITE of it, a folder's as a PATH_MKDIR. With class NULL, only whether it is a path the
// commands would take, its last name as one Loadout Bay makes (PATHS_MADE_ON_CARD), a file's off a memory card as
// PATH_WRITE takes it (paths_write_name; on a card Loadout writes a new card file, whose name may have the card's 31
// bytes). 0, or -EINVAL.
static int judge_relative(const struct guard_setup *setup, const char *folder, const char *relative,
                          enum guard_class *class, char *reason)
{
    size_t length = strlen(relative);
    int is_folder = length > 0 && relative[length - 1] == '/';
    size_t named = length - (size_t)is_folder;
    size_t folder_length = strlen(folder);
    int slash = folder_length > 0 && folder[folder_length - 1] != '/';
    if (named == 0 || relative[0] == '/' || strstr(relative, "//") != NULL
        || folder_length + (size_t)slash + named > GUARD_PATH_MAX)
    {
        return -EINVAL;
    }

    memcpy(classes_text, folder, folder_length);
    classes_text[folder_length] = '/';
    memcpy(classes_text + folder_length + slash, relative, named);
    classes_text[folder_length + (size_t)slash + named] = '\0';
    if (paths_parse(classes_text, PATHS_MADE_ON_CARD, &classes_path, NULL) != 0 || paths_names_fit(&classes_path) != 0
        || (!is_folder && !on_card(&classes_path) && paths_write_name(&classes_path) != 0))
    {
        return -EINVAL;
    }

    if (class != NULL && !paths_make_refused(setup, &classes_path, class, reason))
    {
        paths_spelling(setup, PATHS_SPELL_MAKE, &classes_path);
        *class = is_folder ? paths_classify(setup, &classes_path, GUARD_MKDIR, reason)
                           : paths_write_class(setup, &classes_path, reason);
    }

    return 0;
}

int browse_classes(const struct guard_setup *setup, const char *folder, const u8 *list, u32 length, u8 *out, u32 room,
                   u32 *out_length)
{
    *out_length = 0;
    room = room < BROWSE_REPLY_MAX ? room : BROWSE_REPLY_MAX;
    if (length > 0 && list[length - 1] != '\0')
    {
        return -EINVAL;
    }

    // Every path first, so a bad one anywhere refuses the request before anything is answered.
    for (u32 at = 0; at < length; at += (u32)strlen((const char *)list + at) + 1)
    {
        if (judge_relative(setup, folder, (const char *)list + at, NULL, NULL) != 0)
        {
            return -EINVAL;
        }
    }

    u32 count = 0;
    u32 reasons = 0;
    for (u32 at = 0; at < length && CLASSES_VALUES_AT + 4 * (count + 1) <= room;
         at += (u32)strlen((const char *)list + at) + 1)
    {
        enum guard_class class = GUARD_FREE;
        char reason[GUARD_REASON_MAX] = "";
        judge_relative(setup, folder, (const char *)list + at, &class, reason);
        int reason_at = reason_index(classes_table, &reasons, reason);
        if (reason_at < 0)
        {
            break;
        }

        put_u32(out + CLASSES_VALUES_AT + 4 * count, (u32)class | (u32)reason_at << 8);
        count++;
    }

    memmove(out + BROWSE_CLASSES_HEADER_BYTES + reasons * GUARD_REASON_MAX, out + CLASSES_VALUES_AT, 4 * count);
    put_u32(out, count);
    put_u32(out + 4, reasons);
    put_table(out + BROWSE_CLASSES_HEADER_BYTES, classes_table, reasons);
    *out_length = BROWSE_CLASSES_HEADER_BYTES + reasons * GUARD_REASON_MAX + 4 * count;
    return 0;
}

#ifdef _EE

#include <io_common.h>
#include <iox_stat.h>

#include <fileXio_rpc.h>

#include "files.h"

// "pfs0:/" or "mcN:/", a path of at most 255 bytes.
#define BROWSE_IO_BYTES 288

// The reply is made here, as it is big.
static struct browse_page page;

// The folder browse_list reads, open, and its device.
struct listing
{
    int dir;
    enum guard_device device;
};

// The folder's next entry (browse_next), with its time as PATH_LIST gives it; a folder has no size.
static int listing_next(void *context, char *name, size_t name_size, int *is_folder, u64 *size, u32 *modified)
{
    struct listing *listing = context;
    iox_dirent_t entry;
    int result = fileXioDread(listing->dir, &entry);
    if (result <= 0)
    {
        return result;
    }

    snprintf(name, name_size, "%s", entry.name);
    *is_folder = paths_is_folder(listing->device == GUARD_MC0 || listing->device == GUARD_MC1, entry.stat.mode);
    *size = *is_folder ? 0 : (u64)entry.stat.hisize << 32 | entry.stat.size;
    *modified = paths_entry_seconds(listing->device, entry.stat.mtime);
    return 1;
}

static void take_mode(void *context, const char *name, u32 mode)
{
    browse_set_mode(context, name, mode);
}

int browse_list(const char *text, u32 first, u8 *out, u32 *out_length)
{
    struct guard_path path;
    char folder[BROWSE_IO_BYTES];
    int status = paths_use(text, PATHS_USE_READ, &path, NULL);
    if (status == 0)
    {
        status = paths_io(&path, "", folder, sizeof(folder));
    }

    if (status == 0)
    {
        status = paths_mount_for(&path, 0);
    }

    // A memory card opens a file as a folder, which then can't be read: a file is no folder.
    if (status == 0 && on_card(&path))
    {
        u32 size = 0;
        int kind = paths_kind(folder, &size);
        status = kind < 0 ? kind : kind == 0 ? -ENOENT : kind == 1 ? -ENOTDIR : 0;
    }

    if (status == 0)
    {
        status = browse_start(&page, paths_setup(), &path, first, out, BROWSE_REPLY_MAX);
    }

    // The stick's mark, nothing counted, so a change Loadout makes later can be compared with the stick it showed.
    if (status == 0 && path.device == GUARD_MASS)
    {
        status = paths_stick_read(&page.stick);
    }

    if (status < 0)
    {
        return paths_errno(status);
    }

    struct listing listing = {fileXioDopen(folder), path.device};
    if (listing.dir < 0)
    {
        return paths_error(folder, listing.dir);
    }

    // A listing that fails part-way is that failure, never the folder's end.
    status = browse_fill(&page, listing_next, &listing);
    fileXioDclose(listing.dir);
    if (status < 0)
    {
        return paths_error(folder, status);
    }

    if (on_card(&path))
    {
        status = paths_card_modes(&path, take_mode, &page);
        if (status < 0)
        {
            return paths_errno(status);
        }
    }

    *out_length = browse_end(&page);
    return 0;
}

// PLACE_SPACE's look at a partition (browse_partition_place): the hard disk's partition list and the partition's path.
struct partition_look
{
    struct parts_list list;
    const struct guard_path *path;
};

// Read-only, as PATH_BROWSE mounts a partition (OPL's read-write, as the file commands mount it), once the list, read to
// its end, is closed.
static int partition_mount(void *context)
{
    struct partition_look *look = context;
    parts_close(&look->list);
    return paths_mount_for(look->path, 0);
}

static int partition_zones(void *context, u32 *zone_bytes, u32 *free_zones)
{
    (void)context;
    return files_mounted_zones(zone_bytes, free_zones);
}

int browse_place_space(const u8 *payload, u32 length, u8 *out, u32 *out_length, paths_gone_call gone, void *context)
{
    struct guard_path path;
    int status = browse_place_request(payload, length, &path);
    if (status == 0)
    {
        status = paths_use(paths_field(payload + 4), PATHS_USE_READ, &path, NULL);
    }

    if (status < 0)
    {
        return paths_errno(status);
    }

    struct browse_room room;
    if (path.device == GUARD_MASS)
    {
        struct paths_mark mark;
        u32 free_clusters = 0;
        status = paths_stick_room(&mark, &free_clusters, gone, context);
        browse_stick_room(&mark, free_clusters, &room);
    }
    else if (on_card(&path))
    {
        u32 free_kb = 0;
        status = paths_card_free(path.device == GUARD_MC1, &free_kb);
        browse_card_room(free_kb, &room);
    }
    else
    {
        // Its size by the partition list, which every partition has, a PS2 system partition that opens only with its
        // password too; then mounted for its free zones (browse_partition_place). One that doesn't mount answers 0.
        static const struct browse_partition_calls calls = {partition_mount, partition_zones};
        struct partition_look look;
        look.path = &path;
        status = parts_open(&look.list);
        if (status == 0)
        {
            status = browse_partition_place(&look.list, &calls, &look, path.partition, &room);
        }

        parts_close(&look.list);
    }

    if (status < 0)
    {
        return paths_errno(status);
    }

    browse_place_reply(&room, out);
    *out_length = BROWSE_PLACE_REPLY_BYTES;
    return 0;
}

int browse_classes_of(const char *text, const u8 *list, u32 length, u8 *out, u32 *out_length)
{
    struct guard_path path;
    int status = paths_use(text, PATHS_USE_READ, &path, NULL);
    if (status < 0)
    {
        return paths_errno(status);
    }

    return browse_classes(paths_setup(), text, list, length, out, BROWSE_REPLY_MAX, out_length);
}

#endif
