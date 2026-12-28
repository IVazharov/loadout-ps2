// The hard disk's partition list, what fits on the disk, PART_LIST, PART_MAKE, PART_REMOVE and PART_REPAIR.
// See parts.h.
// Listing has no POSIX form here, so the console part calls fileXio directly.
#define NEWLIB_PORT_AWARE

#include "parts.h"

#include "jail.h"
#include "paths.h"
#include "paths_internal.h"
#include "upgrade.h"

#include <errno.h>
#include <stdio.h>
#include <string.h>
#include <strings.h>

// The bit of a listing's attributes that tells a sub-partition, the driver's APA_FLAG_SUB.
#define ATTR_SUB 0x0001u

// The most sectors the driver's 32 bits count: a list of more goes round.
#define LIST_MAX 0xFFFFFFFFull

// PART_LIST's sizes, in MiB: 128 MiB doubled up to 32 GiB, the ones the driver knows by name.
#define SIZE_FIRST 128u
#define SIZE_LAST 32768u

// Room for the lines before the partitions', which are written once the list is read: 7 keys, at most 10 digits each but
// for the nine sizes.
#define HEAD_BYTES 256
// "hdd0:" before a name's wire form, each of its 32 bytes at most 3 characters.
#define DEVICE "hdd0:"
// "hdd0:<name>,,,<size>,PFS", the longest path given to the driver.
#define PATH_BYTES (sizeof(DEVICE) + PARTS_NAME_BYTES + 16)
#define WIRE_BYTES (sizeof(DEVICE) + 3 * (PARTS_NAME_BYTES - 1))

// --- The list ---

int parts_next(struct parts_list *list, struct parts_entry *entry)
{
    memset(entry, 0, sizeof(*entry));
    int result = list->dread(list->context, entry);
    if (result < 0)
    {
        return result;
    }

    // An empty name reads as 0 too: only the list's end leaves the size as it was.
    if (entry->sectors == 0)
    {
        return 0;
    }

    entry->hole = entry->start > list->sectors ? (u32)(entry->start - list->sectors) : 0;
    list->sectors += (u64)entry->hole + entry->sectors;
    if (list->sectors > LIST_MAX)
    {
        return -EIO;
    }

    upgrade_progress();
    return 1;
}

int parts_is_game(const struct parts_entry *entry)
{
    return entry->type == PARTS_TYPE_GAME && !entry->sub;
}

// --- What no partition holds ---

void parts_entry_from(struct parts_entry *entry, const char *name, u32 type, u32 sectors, u32 attributes,
                      const u32 more[PARTS_MORE])
{
    snprintf(entry->name, sizeof(entry->name), "%.32s", name);
    entry->type = type;
    entry->sectors = sectors;
    entry->start = more[5]; // APA_STAT_RETURN_PART_LBA
    entry->sub = (attributes & ATTR_SUB) != 0;
    if (!entry->sub)
    {
        // A main partition's header counts its sub-partitions, and the driver adds up their sectors
        // (third_party/ps2sdk-apa/src/hdd_fio.c, fioGetStatFiller).
        entry->pieces = more[0] + 1;
        entry->whole = (u64)more[2] << 32 | more[1];
    }
}

int parts_jail_room(struct parts_list *list, unsigned long long limit, struct jail_room *room)
{
    struct parts_entry entry;
    int status;

    jail_room_start(room);
    while ((status = parts_next(list, &entry)) > 0)
    {
        jail_room_add(room, limit, (unsigned long long)entry.hole + entry.sectors);
    }

    jail_room_end(room, limit);
    return status;
}

void parts_map_start(struct parts_map *map)
{
    memset(map, 0, sizeof(*map));
}

void parts_map_add(struct parts_map *map, unsigned long long limit, unsigned long long length, int empty)
{
    unsigned long long start = map->end;
    map->end += length;
    if (!empty)
    {
        return;
    }

    if (limit == 0 || map->end <= limit)
    {
        map->unused += length;
    }
    else if (start < limit)
    {
        map->unused += limit - start;
    }

    // As the driver keeps them (apaAddEmptyBlock): the first of each length, whether it lies past the limit or not.
    for (int i = 0; i < 32; i++)
    {
        if (length == 1ull << i && map->empty_at[i] == 0)
        {
            map->empty_at[i] = start;
        }
    }
}

void parts_map_entry(struct parts_map *map, unsigned long long limit, const struct parts_entry *entry)
{
    parts_map_add(map, limit, entry->hole, 0);
    parts_map_add(map, limit, entry->sectors, entry->type == PARTS_TYPE_EMPTY);
}

int parts_map_list(struct parts_list *list, unsigned long long limit, struct parts_map *map)
{
    parts_map_start(map);
    struct parts_entry entry;
    int status;
    while ((status = parts_next(list, &entry)) > 0)
    {
        parts_map_entry(map, limit, &entry);
    }

    return status;
}

int parts_fit(const struct parts_map *map, unsigned long long disk, unsigned long long limit,
              unsigned long long max_piece, unsigned long long size, unsigned long long *start)
{
    *start = 0;
    if (size < PARTS_SMALLEST || (size & (size - 1)) != 0 || size > max_piece)
    {
        return -EINVAL;
    }

    unsigned long long at = 0;
    for (int i = 0; i < 32 && at == 0; i++)
    {
        if (1ull << i >= size)
        {
            at = map->empty_at[i];
        }
    }

    if (at == 0)
    {
        if (map->end % PARTS_SMALLEST != 0 || jail_append(map->end, size) > disk)
        {
            return -ENOSPC;
        }

        at = jail_append(map->end, size) - size;
    }

    if (limit != 0 && at + size > limit)
    {
        return -EFBIG;
    }

    *start = at;
    return 0;
}

// The sectors between the list's end and the disk's, or the limit before it: none where the driver adds nothing.
static unsigned long long after_end(const struct parts_map *map, unsigned long long disk, unsigned long long limit)
{
    unsigned long long last = limit != 0 && limit < disk ? limit : disk;
    return map->end % PARTS_SMALLEST == 0 && map->end < last ? last - map->end : 0;
}

unsigned long long parts_free(const struct parts_map *map, unsigned long long disk, unsigned long long limit)
{
    return map->unused + after_end(map, disk, limit);
}

unsigned long long parts_room(const struct parts_map *map, unsigned long long disk, unsigned long long limit)
{
    return limit == 0 ? parts_free(map, disk, 0) : after_end(map, disk, limit);
}

// --- PART_LIST ---

// Whether the PATH commands can name the partition, whose path's wire form is wire, and the guard lets a new file be made
// at its top, asked first or not (as PATH_BROWSE judges a new file there).
static int may_change(const struct guard_setup *setup, const char *name, const char *wire)
{
    static struct guard_path place;
    char reason[GUARD_REASON_MAX];
    if (paths_parse(wire, PATHS_EXISTING, &place, NULL) != 0 || place.inner[0] != '\0'
        || strcmp(place.partition, name) != 0)
    {
        return 0;
    }

    strcpy(place.inner, "x");
    return paths_write_class(setup, &place, reason) != GUARD_NEVER;
}

static enum guard_part part_kind(const struct parts_entry *entry)
{
    return entry->type == PARTS_TYPE_GAME    ? GUARD_PART_GAME
           : entry->type == PARTS_TYPE_FILES ? GUARD_PART_FILES
                                             : GUARD_PART_OTHER;
}

// The most reasons one list can give: more than guard_classify_partition has.
#define REASONS_MAX 32

// The reasons told so far, each by the first partition it was for.
struct reasons
{
    char text[REASONS_MAX][GUARD_REASON_MAX];
    int count;
};

// A partition's line at out, with room for size bytes and a NUL, after its reason's where no line before had it. Their length,
// or -ENOSPC.
static int part_line(const struct parts_entry *entry, const struct guard_setup *setup, struct reasons *reasons, char *out,
                     size_t size)
{
    char text[sizeof(DEVICE) + PARTS_NAME_BYTES];
    char wire[WIRE_BYTES];
    snprintf(text, sizeof(text), DEVICE "%s", entry->name);
    if (paths_escape(text, wire, sizeof(wire)) != 0)
    {
        return -ENOSPC; // can't happen: wire has room for every byte escaped
    }

    char reason[GUARD_REASON_MAX];
    int stays = guard_classify_partition(setup, entry->name, part_kind(entry), reason, sizeof(reason)) == GUARD_NEVER;
    int number = 0;
    int told = 0;
    if (stays)
    {
        while (number < reasons->count && strcmp(reasons->text[number], reason) != 0)
        {
            number++;
        }

        if (number == reasons->count)
        {
            told = number < REASONS_MAX ? snprintf(out, size, "reason=%s\n", reason) : -1;
            if (told < 0 || (size_t)told >= size)
            {
                return -ENOSPC;
            }

            strcpy(reasons->text[reasons->count++], reason);
        }

        number++;
    }

    size -= (size_t)told;
    int length = snprintf(out + told, size, "part=%s|%s|%u|%u|%d|%d|%d\n", wire + strlen(DEVICE),
                          entry->type == PARTS_TYPE_FILES ? "files" : "other", (unsigned)(entry->whole / PARTS_MIB_SECTORS),
                          (unsigned)entry->pieces, may_change(setup, entry->name, wire), !stays, number);
    return length > 0 && (size_t)length < size ? told + length : -ENOSPC;
}

// The lines before the partitions' into head (HEAD_BYTES). Their length.
static size_t head_lines(const struct parts_map *map, const struct parts_disk *disk, unsigned games, char *head)
{
    char fits[64] = "";
    size_t used = 0;
    for (unsigned size = SIZE_FIRST; disk->limit_known && !disk->apa_jail && size <= SIZE_LAST; size *= 2)
    {
        unsigned long long start;
        if (parts_fit(map, disk->disk, disk->limit, disk->max_piece, (unsigned long long)size * PARTS_MIB_SECTORS, &start) == 0)
        {
            used += (size_t)snprintf(fits + used, sizeof(fits) - used, "%s%u", used > 0 ? "," : "", size);
        }
    }

    // Each count of sectors is at most the disk's, which has 32 bits.
    int length = snprintf(head, HEAD_BYTES, "disk=%u\nfree=%u\nlimit=%u\napa_jail=%d\nmax_piece=%u\nfits=%s\ngames=%u\n",
                          (unsigned)disk->disk, (unsigned)(disk->limit_known ? parts_free(map, disk->disk, disk->limit) : 0),
                          (unsigned)disk->limit, disk->apa_jail != 0, (unsigned)disk->max_piece, fits, games);
    return (size_t)length;
}

int parts_text(struct parts_list *list, const struct parts_disk *disk, const struct guard_setup *setup, char *out,
               size_t size, size_t *length)
{
    *length = 0;
    struct parts_map map;
    parts_map_start(&map);
    unsigned games = 0;
    static struct reasons reasons;
    reasons.count = 0;
    // The partitions' lines are written after room for the lines before them, and moved up to them at the end.
    size_t at = HEAD_BYTES;
    int fits = 1;
    struct parts_entry entry;
    int status;
    while ((status = parts_next(list, &entry)) > 0)
    {
        parts_map_entry(&map, disk->limit, &entry);
        if (parts_is_game(&entry))
        {
            games += entry.name[0] != '\0'; // as LIST_GAMES counts them
            continue;
        }

        if (entry.type == PARTS_TYPE_EMPTY || entry.sub || strcmp(entry.name, "__mbr") == 0)
        {
            continue;
        }

        int written = fits && at < size ? part_line(&entry, setup, &reasons, out + at, size - at) : -ENOSPC;
        fits &= written > 0;
        at += written > 0 ? (size_t)written : 0;
    }

    if (status < 0)
    {
        return status;
    }

    char head[HEAD_BYTES];
    size_t head_length = head_lines(&map, disk, games, head);
    if (!fits || size < HEAD_BYTES)
    {
        return -ENOSPC;
    }

    memmove(out + head_length, out + HEAD_BYTES, at - HEAD_BYTES);
    memcpy(out, head, head_length);
    *length = head_length + at - HEAD_BYTES;
    return 0;
}

// --- PART_MAKE and PART_REMOVE ---

const char *parts_name_field(const u8 *field)
{
    size_t length = strnlen((const char *)field, PARTS_NAME_FIELD);
    for (size_t i = length; i < PARTS_NAME_FIELD; i++)
    {
        if (field[i] != 0)
        {
            return NULL;
        }
    }

    return length < PARTS_NAME_FIELD ? (const char *)field : NULL;
}

// The driver's -EACCES (a partition with a password, or __) and -ECANCELED would read as the guard's refusals, which carry
// a reason, and its -EBUSY (the partition is still open) as an install's.
static int driver_status(int status)
{
    return status == -EACCES || status == -ECANCELED || status == -EBUSY ? -EIO : status;
}

// The driver's name for a size, or NULL for one it doesn't make.
static const char *size_name(u32 mib)
{
    static const char *const names[] = {"128M", "256M", "512M", "1G", "2G", "4G", "8G", "16G", "32G"};
    for (size_t i = 0; i < sizeof(names) / sizeof(names[0]); i++)
    {
        if (mib == SIZE_FIRST << i)
        {
            return names[i];
        }
    }

    return NULL;
}

// The disk's list for a new partition name: the map, and whether a partition has the name, in any case.
static int read_for_make(const struct parts_driver *driver, unsigned long long limit, const char *name, struct parts_map *map,
                         int *taken)
{
    struct parts_list list;
    struct parts_entry entry;
    parts_map_start(map);
    *taken = 0;
    int status = driver->open(driver->context, &list);
    if (status < 0)
    {
        return status;
    }

    while ((status = parts_next(&list, &entry)) > 0)
    {
        parts_map_entry(map, limit, &entry);
        *taken |= strcasecmp(entry.name, name) == 0;
    }

    driver->close(driver->context, &list);
    return status;
}

int parts_make(const struct parts_driver *driver, const struct parts_disk *disk, u32 flags, u32 mib, const char *name,
               char *reason)
{
    reason[0] = '\0';
    const char *size = size_name(mib);
    if ((flags & ~PARTS_FLAG_CONFIRMED) != 0 || !guard_partition_name(name) || size == NULL)
    {
        return -EINVAL;
    }

    if (disk->apa_jail)
    {
        strcpy(reason, GUARD_JAIL_PARTITIONS_REASON);
        return -EACCES;
    }

    struct parts_map map;
    int taken;
    unsigned long long start;
    int status = read_for_make(driver, disk->limit, name, &map, &taken);
    if (status == 0)
    {
        unsigned long long sectors = (unsigned long long)mib * PARTS_MIB_SECTORS;
        status = taken                ? -EEXIST
                 : !disk->limit_known ? -EFBIG
                                      : parts_fit(&map, disk->disk, disk->limit, disk->max_piece, sectors, &start);
    }

    if (status < 0)
    {
        if (status == -EFBIG && !disk->limit_known)
        {
            strcpy(reason, PARTS_NO_LIMIT_REASON);
        }

        return driver_status(status);
    }

    // Empty as it is made, it would pass for the new partition of a move that was cut, which the settle removes.
    if (driver->held != NULL && driver->held(driver->context, name))
    {
        return -EBUSY;
    }

    if ((flags & PARTS_FLAG_CONFIRMED) == 0)
    {
        strcpy(reason, GUARD_PARTITIONS_REASON);
        return -ECANCELED;
    }

    // Both paths from the name guard_partition_name took: the driver reads it as it is, with nothing after it but this.
    char partition[PATH_BYTES];
    char path[PATH_BYTES];
    snprintf(partition, sizeof(partition), DEVICE "%s", name);
    snprintf(path, sizeof(path), DEVICE "%s,,,%s,PFS", name, size);
    driver->begin(driver->context);
    upgrade_progress();
    int fd = driver->create(driver->context, path);
    if (fd == LOADOUT_HDD_CHANGE_HELD)
    {
        // The disk may take it the next time: then it is gone again at once, and nothing waits.
        fd = loadout_hdd_undone(fd, driver->remove(driver->context, partition));
    }

    if (fd < 0)
    {
        // As an install's: the driver's -EINVAL is a list that ends off 128 MiB, with no gap for it.
        return fd == -EINVAL ? -ENOSPC : driver_status(fd);
    }

    status = driver->placed(driver->context, fd, disk->limit);
    driver->shut(driver->context, fd);
    upgrade_progress();
    if (status >= 0)
    {
        status = driver->format(driver->context, partition);
    }

    if (status < 0)
    {
        return driver_status(loadout_hdd_undone(status, driver->remove(driver->context, partition)));
    }

    return 0;
}

// Counts the main partitions of exactly this name in the disk's list, and *kind is the first one's, or a game's where one
// of them is a game. The count, or the list's error.
static int count_named(const struct parts_driver *driver, const char *name, enum guard_part *kind)
{
    struct parts_list list;
    struct parts_entry entry;
    int count = 0;
    int status = driver->open(driver->context, &list);
    if (status < 0)
    {
        return status;
    }

    while ((status = parts_next(&list, &entry)) > 0)
    {
        if (!entry.sub && entry.type != PARTS_TYPE_EMPTY && strcmp(entry.name, name) == 0)
        {
            enum guard_part found = part_kind(&entry);
            *kind = count == 0 || found == GUARD_PART_GAME ? found : *kind;
            count++;
        }
    }

    driver->close(driver->context, &list);
    return status < 0 ? status : count;
}

// Removes the count partitions of this name, one the caller judged, and looks at the list again. 0 or a negative errno.
static int remove_judged(const struct parts_driver *driver, const char *name, int count)
{
    enum guard_part kind;
    char path[PATH_BYTES];
    snprintf(path, sizeof(path), DEVICE "%s", name);
    driver->begin(driver->context);
    upgrade_progress();
    int status = driver->remove(driver->context, path);
    upgrade_progress();
    if (status < 0)
    {
        return driver_status(status);
    }

    int left = count_named(driver, name, &kind);
    return left < 0 ? driver_status(left) : left < count ? 0 : -EIO;
}

// Whether list names a place in the hard disk's partition name.
static int names_partition(const struct guard_path *list, int count, const char *name)
{
    for (int i = 0; i < count; i++)
    {
        if (list[i].device == GUARD_HDD && strcasecmp(list[i].partition, name) == 0)
        {
            return 1;
        }
    }

    return 0;
}

// Why the partition a move made stays, or NULL.
static const char *made_never(const struct guard_setup *setup, const char *name, const char *uses)
{
    if (uses == NULL)
    {
        return "Loadout couldn't read which partition OPL uses, so it removes none.";
    }

    if (strcasecmp(uses, name) == 0)
    {
        return "OPL uses this partition, so Loadout keeps it.";
    }

    if (setup->apa_jail)
    {
        return GUARD_JAIL_PARTITIONS_REASON;
    }

    if (setup->bay_unknown || (setup->bay_unsure && names_partition(setup->confirm, setup->confirm_count, name)))
    {
        return "Loadout Bay can't tell which partition it was started from, so Loadout removes none.";
    }

    if (setup->bay_known && names_partition(&setup->bay, 1, name))
    {
        return "Loadout Bay runs from this partition, so Loadout keeps it.";
    }

    return names_partition(setup->never, setup->never_count, name)
                   || names_partition(setup->configs, setup->config_count, name)
               ? "A launcher reads this partition when the PS2 starts, so Loadout keeps it."
               : NULL;
}

int parts_remove_made(const struct parts_driver *driver, const struct guard_setup *setup, const char *name, const char *uses,
                      char *reason)
{
    reason[0] = '\0';
    if (!guard_partition_name(name))
    {
        return -EINVAL;
    }

    const char *never = made_never(setup, name, uses);
    if (never != NULL)
    {
        snprintf(reason, GUARD_REASON_MAX, "%s", never);
        return -EACCES;
    }

    enum guard_part kind = GUARD_PART_OTHER;
    int count = count_named(driver, name, &kind);
    if (count > 0 && kind == GUARD_PART_GAME)
    {
        snprintf(reason, GUARD_REASON_MAX, "%s", "Games are removed on Installed Games.");
        return -EACCES;
    }

    return count < 0 ? driver_status(count) : count == 0 ? -ENOENT : remove_judged(driver, name, count);
}

int parts_remove(const struct parts_driver *driver, const struct guard_setup *setup, u32 flags, const char *name,
                 char *reason)
{
    reason[0] = '\0';
    if ((flags & ~PARTS_FLAG_CONFIRMED) != 0 || !guard_partition_exact(name))
    {
        return -EINVAL;
    }

    enum guard_part kind = GUARD_PART_OTHER;
    int count = count_named(driver, name, &kind);
    if (count <= 0)
    {
        // One the disk took only a part of isn't in the list, and may still come.
        return count < 0 ? driver_status(count) : driver->waits(driver->context) ? LOADOUT_HDD_CHANGE_HELD : -ENOENT;
    }

    if (guard_classify_partition(setup, name, kind, reason, GUARD_REASON_MAX) == GUARD_NEVER)
    {
        return -EACCES;
    }

    // It may be the way back of a switch the disk refused, and taking it out of the record would write beside OPL's setting.
    if (driver->held(driver->context, name))
    {
        reason[0] = '\0';
        return -EBUSY;
    }

    if ((flags & PARTS_FLAG_CONFIRMED) == 0)
    {
        return -ECANCELED;
    }

    reason[0] = '\0';
    int status = remove_judged(driver, name, count);
    if (status == 0)
    {
        driver->removed(driver->context, name);
    }

    return status;
}

// --- PART_REPAIR ---

// What is wrong with a list, by its state, in the user's words; the app shows them.
static const char *const state_reasons[LOADOUT_LIST_STATES] = {
    [LOADOUT_LIST_WHOLE] = "",
    [LOADOUT_LIST_REPAIRABLE] = "The end of the hard disk's list of games and partitions is damaged, as the PS2 going off during an "
                                "install or a delete can leave it. The games and partitions in the list are all there, and Loadout "
                                "can repair its end.",
    [LOADOUT_LIST_UNREADABLE] = "A part of the hard disk's list of games and partitions can't be read, so Loadout leaves it as it "
                                "is. Try again, and if it stays so, the hard disk may be failing.",
    [LOADOUT_LIST_SHORT] = "The hard disk's list of games and partitions stops before its last entry, so a game or a partition may "
                           "be missing from it. Loadout leaves it as it is, as a repair could lose that one for good.",
    [LOADOUT_LIST_ROUND] = "The hard disk's list of games and partitions goes round in a circle. Loadout can't tell where it should end, "
                           "so it leaves it as it is.",
    [LOADOUT_LIST_MORE] = "The hard disk's list of games and partitions goes on past the place where it should end, and there may "
                          "be a game or a partition there. Loadout leaves it as it is, as a repair could lose it.",
    [LOADOUT_LIST_DAMAGED] = "The hard disk's list of games and partitions is damaged in a way Loadout can't repair safely, so it "
                             "leaves it as it is.",
    [LOADOUT_LIST_PIECE_LOST] = "A piece of a game or a partition is missing from the hard disk's list of games and partitions. "
                                "Loadout leaves the list as it is, as a repair could lose that piece for good.",
    [LOADOUT_LIST_NO_LAST] = "The last entry of the hard disk's list of games and partitions isn't there, as the PS2 going off during "
                             "an install or a delete can leave it. The games and partitions before it are all there, and Loadout can "
                             "repair the list's end.",
    [LOADOUT_LIST_GAP] = "The hard disk's list of games and partitions has a gap, as the PS2 going off during an install or a delete "
                         "can leave it. The games and partitions after the gap are still on the hard disk, but nothing shows them, OPL "
                         "included. Loadout can close the gap and bring them back.",
};

// The same for a gap with nothing after it but free room and pieces.
#define EMPTY_GAP_REASON                                                                                                \
    "The hard disk's list of games and partitions has a gap, as the PS2 going off during an install or a delete can "   \
    "leave it. No game and no partition comes after it, but Loadout can't list, install or delete games until it is "   \
    "closed. Loadout can close it."

static const char *list_reason(const struct loadout_hdd_list *found)
{
    return found->state == LOADOUT_LIST_GAP && found->games_back == 0 && found->partitions_back == 0 ? EMPTY_GAP_REASON
                                                                                                     : state_reasons[found->state];
}

// What a repair can't bring back or can't know, for the question before it. Where the list's end is mended, a partition past it
// can be one that was never used or is of a kind not known here, or one in use whose links another cut left wrong.
static const char *list_warning(const struct loadout_hdd_list *found)
{
    if (found->state == LOADOUT_LIST_NO_LAST)
    {
        return "Loadout found no game and no PS2 files where the last entry should be. If one that Loadout can't see is there or "
               "further on, it would stay out of the list for good, and a later install may write over it.";
    }

    if (found->state != LOADOUT_LIST_GAP)
    {
        return "If a game or a partition that Loadout can't see lies further on, it would stay out of the list for good, and a "
               "later install may write over it.";
    }

    return found->signs ? "The gap itself shows signs of a game or of PS2 files. They may be left from one deleted earlier. If not, "
                          "the repair doesn't bring that one back, and a later install may write over it."
                        : "If a game or a partition was in the gap itself, the repair doesn't bring that one back, and a later "
                          "install may write over it.";
}

// Which repair a list needs, or had.
static const char *state_kind(unsigned state)
{
    return state == LOADOUT_LIST_NO_LAST ? "last" : state == LOADOUT_LIST_GAP ? "gap" : "end";
}

#define JAIL_REPAIR_REASON                                                                                             \
    "This hard disk is shared with a PC's partitions, as PSBBN sets it up, so Loadout doesn't repair its list of games " \
    "and partitions."

// The driver's look, or its repair. 0, or its error; a state this doesn't know is -EIO. The driver stamps no progress for the
// watchdog, so each of its calls has the watchdog's 10 minutes for itself: a repair, the longest, reads at most 6 headers for
// each entry of the list, 5 minutes for 4,000 of them at 12 ms a read, and up to 4,096 places in a gap, 50 s more.
static int check_list(const struct parts_driver *driver, int repair, struct loadout_hdd_list *found)
{
    memset(found, 0, sizeof(*found));
    upgrade_progress();
    int status = driver->check(driver->context, repair, found);
    upgrade_progress();
    return status < 0 ? driver_status(status) : status > 0 || found->state >= LOADOUT_LIST_STATES ? -EIO : 0;
}

// Reads the list to its end as every command does (parts_next). 0, or its error.
static int read_whole(const struct parts_driver *driver)
{
    struct parts_list list;
    struct parts_map map;
    int status = driver->open(driver->context, &list);
    if (status < 0)
    {
        return driver_status(status);
    }

    status = parts_map_list(&list, 0, &map);
    driver->close(driver->context, &list);
    return status < 0 ? driver_status(status) : 0;
}

int parts_repair(const struct parts_driver *driver, u32 flags, char *out, size_t size, size_t *length)
{
    *length = 0;
    if ((flags & ~PARTS_FLAG_CONFIRMED) != 0)
    {
        return -EINVAL;
    }

    struct loadout_hdd_list found;
    int jail = 0;
    int status = check_list(driver, 0, &found);
    if (status == 0 && loadout_list_repairable(found.state))
    {
        jail = driver->jail(driver->context);
        status = jail < 0 && jail != -EINVAL ? driver_status(jail) : 0;
        if (status == 0 && jail == 0 && (flags & PARTS_FLAG_CONFIRMED) != 0)
        {
            // The driver looks again itself, right before it writes.
            driver->begin(driver->context);
            status = check_list(driver, 1, &found);
            if (status == 0 && found.repaired)
            {
                status = found.state == LOADOUT_LIST_WHOLE ? read_whole(driver) : -EIO;
            }
        }
    }

    if (status < 0)
    {
        return status;
    }

    int whole = found.state == LOADOUT_LIST_WHOLE;
    int repairable = jail == 0 && loadout_list_repairable(found.state);
    unsigned kind = repairable ? found.state : found.repaired; // 0 for neither
    const char *reason = jail != 0 ? JAIL_REPAIR_REASON : list_reason(&found);
    const char *warning = repairable ? list_warning(&found) : NULL;
    char back[64] = "";
    if (kind == LOADOUT_LIST_GAP)
    {
        snprintf(back, sizeof(back), "games_back=%u\npartitions_back=%u\n", found.games_back, found.partitions_back);
    }

    int written = snprintf(out, size, "list=%s\nrepaired=%d\ngames=%u\npartitions=%u\n%s%s%s%s%s%s%s%s%s%s",
                           whole ? "whole" : repairable ? "repairable" : "broken", found.repaired != 0, found.games,
                           found.partitions, kind != 0 ? "kind=" : "", kind != 0 ? state_kind(kind) : "", kind != 0 ? "\n" : "", back,
                           whole ? "" : "reason=", whole ? "" : reason, whole ? "" : "\n", warning != NULL ? "warning=" : "",
                           warning != NULL ? warning : "", warning != NULL ? "\n" : "");
    if (written < 0 || (size_t)written >= size)
    {
        return -ENOSPC;
    }

    *length = (size_t)written;
    return 0;
}

// --- On the console ---

#ifdef _EE

#include "disk.h"
#include "files.h"
#include "install.h"
#include "opljob.h"
#include "setup.h"
#include "wire.h"

#include <hdd-ioctl.h>
#include <io_common.h>
#include <iox_stat.h>

#include <fileXio_rpc.h>

_Static_assert(PARTS_TYPE_EMPTY == APA_TYPE_FREE && PARTS_TYPE_FILES == APA_TYPE_PFS && PARTS_TYPE_GAME == APA_TYPE_HDL
                   && ATTR_SUB == APA_FLAG_SUB,
               "The partition types and the flag are hdd-ioctl.h's.");

// The driver's read (parts_dread) of the listing open at context's dir.
static int driver_read(void *context, struct parts_entry *entry)
{
    iox_dirent_t found;
    // The driver leaves the entry as it was past the list's end.
    found.stat.size = 0;
    int result = fileXioDread(((struct parts_list *)context)->dir, &found);
    if (result < 0 || found.stat.size == 0)
    {
        return result;
    }

    const u32 more[PARTS_MORE] = {found.stat.private_0, found.stat.private_1, found.stat.private_2,
                                  found.stat.private_3, found.stat.private_4, found.stat.private_5};
    parts_entry_from(entry, found.name, found.stat.mode, found.stat.size, found.stat.attr, more);
    return result;
}

int parts_open(struct parts_list *list)
{
    memset(list, 0, sizeof(*list));
    list->dread = driver_read;
    list->context = list;
    list->dir = fileXioDopen("hdd0:");
    return list->dir < 0 ? list->dir : 0;
}

void parts_close(struct parts_list *list)
{
    if (list->dir >= 0)
    {
        fileXioDclose(list->dir);
        list->dir = -1;
    }
}

int parts_facts(struct parts_disk *disk)
{
    memset(disk, 0, sizeof(*disk));
    u64 total = 0;
    u32 max_piece = 0;
    int status = disk_total(&total);
    if (status == 0)
    {
        status = disk_max_piece(&max_piece);
    }

    if (status < 0)
    {
        return status;
    }

    // As FREE_SPACE (disk_room): without a place known to be safe, no room at all.
    unsigned long long limit = 0;
    int jail = 0;
    disk->limit_known = setup_apa_limit(&limit, &jail) == 0;
    disk->limit = limit < total ? limit : 0;
    disk->apa_jail = jail || paths_setup()->apa_jail;
    disk->disk = total;
    disk->max_piece = max_piece;
    return 0;
}

int parts_reply(u8 *out, u32 *out_length)
{
    struct parts_disk disk;
    int status = paths_disk_setup();
    if (status == 0)
    {
        status = parts_facts(&disk);
    }

    if (status < 0)
    {
        return paths_errno(status);
    }

    struct parts_list list;
    size_t length = 0;
    status = parts_open(&list);
    if (status == 0)
    {
        status = parts_text(&list, &disk, paths_setup(), (char *)out, PARTS_REPLY_MAX, &length);
        parts_close(&list);
    }

    *out_length = (u32)length;
    return paths_errno(status);
}

static int hdd_open(void *context, struct parts_list *list)
{
    (void)context;
    return parts_open(list);
}

static void hdd_close(void *context, struct parts_list *list)
{
    (void)context;
    parts_close(list);
}

// The driver removes and formats no partition that is mounted; the setup may name one that goes, or lack one that comes.
static void hdd_begin(void *context)
{
    (void)context;
    // First, as it closes the folder a command may have left open in the mounted partition, which keeps it mounted.
    paths_setup_forget();
    files_close();
}

// With FIO_O_EXCL the driver answers -EEXIST for a name it finds, where it would open the partition that is there: only one this
// command made is ever formatted, or removed again.
static int hdd_create(void *context, const char *path)
{
    (void)context;
    return fileXioOpen(path, FIO_O_RDWR | FIO_O_CREAT | FIO_O_EXCL);
}

static int hdd_placed(void *context, int fd, unsigned long long limit)
{
    (void)context;
    return jail_check_partition(fd, limit);
}

static void hdd_shut(void *context, int fd)
{
    (void)context;
    fileXioClose(fd);
}

static int hdd_format(void *context, const char *path)
{
    (void)context;
    // As OPL prepares its own: zones of 8 KiB, and "-f" (0x2d66) with no fragment pattern.
    int arguments[3] = {8192, 0x2d66, 0};
    return fileXioFormat("pfs:", path, (const char *)arguments, sizeof(arguments));
}

static int hdd_remove(void *context, const char *path)
{
    (void)context;
    return fileXioRemove(path);
}

static int hdd_check(void *context, int repair, struct loadout_hdd_list *found)
{
    (void)context;
    static u8 reply[64] __attribute__((aligned(64)));
    _Static_assert(sizeof(*found) <= sizeof(reply), "The driver's reply.");
    int status = fileXioDevctl("hdd0:", repair ? LOADOUT_HDD_LIST_REPAIR : LOADOUT_HDD_LIST_CHECK, NULL, 0, reply, sizeof(reply));
    memcpy(found, reply, sizeof(*found));
    return status;
}

static int hdd_jail(void *context)
{
    (void)context;
    unsigned long long end;
    return jail_limit(&end);
}

static void hdd_removed(void *context, const char *name)
{
    (void)context;
    // The job's calls mount __common themselves, where nothing may be mounted. A record that can't be written goes on naming a
    // partition that is gone: the removal was made all the same.
    files_close();
    oplmove_forget(opljob_io(), name);
}

static int hdd_waits(void *context)
{
    (void)context;
    return opljob_io()->waits(NULL);
}

static int hdd_held(void *context, const char *name)
{
    (void)context;
    files_close(); // as for hdd_removed
    return oplmove_holds(opljob_io(), name);
}

static const struct parts_driver hdd = {NULL,     hdd_open,   hdd_close,  hdd_begin, hdd_create, hdd_placed,
                                        hdd_shut, hdd_format, hdd_remove, hdd_check, hdd_jail,   hdd_removed, hdd_held, hdd_waits};

// The driver for the job that moves OPL's partition: the record names its new one from before that is made.
static struct parts_driver of_the_job(void)
{
    struct parts_driver driver = hdd;
    driver.held = NULL;
    return driver;
}

int parts_make_named(const struct parts_disk *disk, const char *name, u32 mib, char *reason)
{
    struct parts_driver driver = of_the_job();
    return parts_make(&driver, disk, PARTS_FLAG_CONFIRMED, mib, name, reason);
}

int parts_fits_named(const struct parts_disk *disk, const char *name, u32 mib, char *reason)
{
    struct parts_driver driver = of_the_job();
    int status = parts_make(&driver, disk, 0, mib, name, reason);
    if (status != -ECANCELED)
    {
        return status;
    }

    reason[0] = '\0'; // the question's
    return 0;
}

int parts_remove_named(const char *name, const char *uses, char *reason)
{
    return parts_remove_made(&hdd, paths_setup(), name, uses, reason);
}

int parts_make_request(const u8 *request, u32 length, char *reason)
{
    const char *name = length == PARTS_MAKE_BYTES ? parts_name_field(request + 8) : NULL;
    if (name == NULL)
    {
        return -EINVAL;
    }

    struct parts_disk disk;
    int status = paths_disk_setup();
    if (status == 0)
    {
        status = parts_facts(&disk);
    }

    return status < 0 ? paths_errno(status)
                      : parts_make(&hdd, &disk, wire_read_u32(request), wire_read_u32(request + 4), name, reason);
}

int parts_remove_request(const u8 *request, u32 length, char *reason)
{
    const char *name = length == PARTS_REMOVE_BYTES ? parts_name_field(request + 4) : NULL;
    if (name == NULL)
    {
        return -EINVAL;
    }

    if (install_busy())
    {
        return -EBUSY; // the setup an install's connection found is kept
    }

    // What the launchers and OPL use as the disk is now, not as the connection's first command found it.
    paths_setup_forget();
    int status = paths_disk_setup();
    return status < 0 ? paths_errno(status) : parts_remove(&hdd, paths_setup(), wire_read_u32(request), name, reason);
}

int parts_repair_request(const u8 *request, u32 length, u8 *out, u32 *out_length)
{
    if (length != PARTS_REPAIR_BYTES)
    {
        return -EINVAL;
    }

    if (!disk_ready())
    {
        return -ENODEV;
    }

    if (install_busy())
    {
        return -EBUSY;
    }

    size_t used = 0;
    int status = parts_repair(&hdd, wire_read_u32(request), (char *)out, PARTS_REPAIR_MAX, &used);
    *out_length = (u32)used;
    return paths_errno(status);
}

#endif
