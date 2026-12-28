// A small file system in memory for the host tests of paths.c and browse.c (`make -C ps2 test`): like PFS may, it
// moves a renamed entry to the end of its folder's listing; a memory card's side counts free room in clusters of 1 KiB.
// Its folders are read as the console's io_entry reads them (fake_listing), and with fake_slots a deleted entry keeps its
// place, as on the stick's FatFs, so what a walk reads can be counted (fake_reads).
// Included by one test file each, so its functions are static, but for upgrade_progress, which paths.c calls.

#ifndef LOADOUT_FAKE_FS_H
#define LOADOUT_FAKE_FS_H

#include "paths.h"
#include "upgrade.h"

#include <errno.h>
#include <stdio.h>
#include <string.h>
#include <strings.h>

#define FAKE_MAX 4096
#define FAKE_PATH 1400

// Each file has a size and a tag that stands for its bytes, which a copy takes along.
static __attribute__((unused)) struct
{
    char path[FAKE_PATH];
    int folder;
    u64 size;
    int tag;
    u32 cluster; // the stick's first cluster of a file's chain: 0 for a file of 0 bytes, else its own unless a test says so
                 // (a file open_write made gets one with its first bytes)
    int gone;    // deleted, its place kept in its folder's listing (fake_slots)
    int marked;  // read-only, which the stick's driver never deletes
} fake[FAKE_MAX];
static __attribute__((unused)) int fake_count;
static __attribute__((unused)) int fake_changes;
static __attribute__((unused)) int fake_entry_error;
// The memory card's side: free bytes, which files take in clusters of 1 KiB, the copy that fails, and the copy from which
// on every one fails.
static __attribute__((unused)) u32 fake_free;
static __attribute__((unused)) int fake_copies;
static __attribute__((unused)) int fake_copy_fails_at;
static __attribute__((unused)) int fake_copy_fails_from;
// A chunk's write: a write that comes short, what a write answers instead when not 0, and what a close answers.
static __attribute__((unused)) int fake_write_short;
static __attribute__((unused)) int fake_write_status;
static __attribute__((unused)) int fake_close_status;
// The looks at a name's kind (paths_fs's kind), which on the console read the name's folder.
static __attribute__((unused)) int fake_kinds;
// The files open, by handle from FAKE_HANDLE_FIRST on: the path opened, whether to write, the position, and the bytes a
// write put in that the folder doesn't list yet, as FatFs writes a file's size into its folder entry only as it closes it
// (a close that fails lists none of them). Opens, closes, and changes asked of a file a handle has open (a delete, a
// rename, an open that makes it new), which this FatFs, locking no file, would let a later close write over.
#define FAKE_HANDLES 8
#define FAKE_HANDLE_FIRST 3
static __attribute__((unused)) struct
{
    int open;
    int writing;
    char path[FAKE_PATH];
    u64 position;
    u64 pending;
} fake_handle[FAKE_HANDLES];
static __attribute__((unused)) int fake_read_opens;
static __attribute__((unused)) int fake_write_opens;
static __attribute__((unused)) int fake_closes;
static __attribute__((unused)) int fake_busy_changes;
// Reads: each one asked, the one that fails with -EIO and the one that comes short (half), when not 0. A file's bytes are
// fake_byte of its tag and their place; with fake_check_bytes, a tag, each byte written is checked against fake_byte of
// it, and the bytes that differ counted.
static __attribute__((unused)) int fake_reads_asked;
static __attribute__((unused)) int fake_read_fails_at;
static __attribute__((unused)) int fake_read_short_at;
static __attribute__((unused)) int fake_check_bytes;
static __attribute__((unused)) long fake_byte_errors;
// What opening a file for writing answers instead, when not 0.
static __attribute__((unused)) int fake_open_status;
// A driver that finds a name in any case, as the stick's FatFs does a long name.
static __attribute__((unused)) int fake_fold;
// A folder whose listing fails, when not NULL, with fake_failing_status (-EIO unless a test says otherwise).
static __attribute__((unused)) const char *fake_failing_folder;
static __attribute__((unused)) int fake_failing_status;
// What asking for the room answers instead of it, when not 0, such as -ESTALE for a card swapped meanwhile.
static __attribute__((unused)) int fake_room_status;
// The stick's short name of a long-named folder, when not NULL: FatFs takes a path through fake_short to fake_long.
static __attribute__((unused)) const char *fake_short;
static __attribute__((unused)) const char *fake_long;
// The device ("mc0:") a look doesn't find as it was, when not NULL: the look's answer there, and how often the driver was
// asked about a name on it.
static __attribute__((unused)) const char *fake_unready;
static __attribute__((unused)) int fake_unready_status;
static __attribute__((unused)) int fake_unready_asked;
// What a delete answers instead, when not 0.
static __attribute__((unused)) int fake_remove_status;
// The entries asked for, and the stamps of progress for Loadout Bay's watchdog (upgrade.h), which a long walk gives at each
// of its steps: counted here, as no watchdog runs on the PC.
static __attribute__((unused)) int fake_entries;
static __attribute__((unused)) int fake_progress;
// A listing that fails part-way: each folder gives -EIO in place of its last entry, as the stick's driver now gives a read
// error in a folder where ps2sdk's gave the folder's end.
static __attribute__((unused)) int fake_cut_listings;
// A driver that answers a delete, a folder's delete or a rename with 0 but leaves the entry as it was.
static __attribute__((unused)) int fake_lies;
// The first clusters asked for (paths_fs's cluster), and the cluster the next file made gets.
static __attribute__((unused)) int fake_cluster_asks;
static __attribute__((unused)) u32 fake_next_cluster = 100;
// The stick's driver's longest name in UTF-16 code units (FatFs's FF_MAX_LFN, 255), when not 0: a look at a file of a
// longer name gets what the driver answers for an invalid name, FR_INVALID_NAME, which reads as no stick (-ENODEV).
static __attribute__((unused)) size_t fake_name_units_max;
// The folder a listing has open, as paths.c's io_entry keeps it on the console between its calls: the next index reads on
// from where it was (at, the place in fake past the entry read last), any other opens the folder again and reads it from
// its start. A change (a delete, a folder's delete, a rename, a copy, a file opened to write, a drop), a first cluster's
// look and a card's look at a name close it, as io_* do, and so do a listing that ends or fails and end_listing.
static __attribute__((unused)) struct
{
    int open;
    char folder[FAKE_PATH];
    u32 next;
    int at;
} fake_listing;
// What reading folders costs, as the stick's FatFs reads them: each place a listing reads or passes, an entry or the place
// of one deleted (fake_slots), and each folder's end. The entries read since the listing was opened, and the most.
static __attribute__((unused)) long fake_reads;
static __attribute__((unused)) int fake_run;
static __attribute__((unused)) int fake_run_most;
// A deleted entry keeps its place in its folder, marked gone, as FatFs keeps it, so a listing opened again reads past it.
static __attribute__((unused)) int fake_slots;
// end_listing's calls, and the deletes, folders' deletes and renames asked for while a listing was open.
static __attribute__((unused)) int fake_listing_ends;
static __attribute__((unused)) int fake_open_changes;
// The entry asked for (fake_entries) that fails with -EIO, when not 0; the deletes asked for, and the one the driver
// answers with 0 but doesn't make, when not 0.
static __attribute__((unused)) int fake_entry_fails_at;
static __attribute__((unused)) int fake_removes;
static __attribute__((unused)) int fake_lies_at;

void upgrade_progress(void)
{
    fake_progress++;
}

static __attribute__((unused)) void fake_end(void)
{
    fake_listing.open = 0;
}

static __attribute__((unused)) void fake_end_listing(void)
{
    fake_listing_ends++;
    fake_end();
}

// A change asked for: whether a listing was open, then closed, as io_remove, io_rmdir and io_rename close it first.
static __attribute__((unused)) void fake_change_asked(void)
{
    fake_open_changes += fake_listing.open ? 1 : 0;
    fake_end();
}

static __attribute__((unused)) void fake_reset(void)
{
    fake_end();
    fake_reads = 0;
    fake_run = 0;
    fake_run_most = 0;
    fake_slots = 0;
    fake_listing_ends = 0;
    fake_open_changes = 0;
    fake_entry_fails_at = 0;
    fake_removes = 0;
    fake_lies_at = 0;
    fake_count = 0;
    fake_changes = 0;
    fake_entry_error = 0;
    fake_failing_folder = NULL;
    fake_failing_status = -EIO;
    fake_room_status = 0;
    fake_short = NULL;
    fake_long = NULL;
    fake_unready = NULL;
    fake_unready_status = 0;
    fake_unready_asked = 0;
    fake_remove_status = 0;
    fake_fold = 0;
    fake_free = 0;
    fake_copies = 0;
    fake_copy_fails_at = 0;
    fake_copy_fails_from = 0;
    memset(fake_handle, 0, sizeof(fake_handle));
    fake_read_opens = 0;
    fake_write_opens = 0;
    fake_closes = 0;
    fake_busy_changes = 0;
    fake_reads_asked = 0;
    fake_read_fails_at = 0;
    fake_read_short_at = 0;
    fake_check_bytes = 0;
    fake_byte_errors = 0;
    fake_write_short = 0;
    fake_write_status = 0;
    fake_close_status = 0;
    fake_kinds = 0;
    fake_open_status = 0;
    fake_cut_listings = 0;
    fake_lies = 0;
    fake_cluster_asks = 0;
    fake_name_units_max = 0;
}

static __attribute__((unused)) void fake_add_file(const char *path, u64 size, int tag)
{
    snprintf(fake[fake_count].path, FAKE_PATH, "%s", path);
    fake[fake_count].folder = 0;
    fake[fake_count].size = size;
    fake[fake_count].cluster = size > 0 ? fake_next_cluster++ : 0;
    fake[fake_count].gone = 0;
    fake[fake_count].marked = 0;
    fake[fake_count++].tag = tag;
}

static __attribute__((unused)) void fake_add(const char *path, int folder)
{
    fake_add_file(path, 0, 0);
    fake[fake_count - 1].folder = folder;
}

static __attribute__((unused)) u32 fake_clusters(u32 size)
{
    return (size + PATHS_CARD_CLUSTER - 1) / PATHS_CARD_CLUSTER * PATHS_CARD_CLUSTER;
}

// Whether path is prefix or a path under it.
static __attribute__((unused)) int starts(const char *path, const char *prefix)
{
    size_t length = strlen(prefix);
    return strncmp(path, prefix, length) == 0 && (path[length] == '\0' || path[length] == '/');
}

// The path the stick's driver takes path to: a folder's short name is its long one.
static __attribute__((unused)) const char *fake_resolve(const char *path)
{
    static char named[2 * FAKE_PATH];
    if (fake_short == NULL || !starts(path, fake_short))
        return path;
    snprintf(named, sizeof(named), "%s%s", fake_long, path + strlen(fake_short));
    return named;
}

static __attribute__((unused)) int fake_find(const char *asked)
{
    const char *path = fake_resolve(asked);
    if (fake_unready != NULL && strncmp(path, fake_unready, strlen(fake_unready)) == 0)
        fake_unready_asked++;
    for (int i = 0; i < fake_count; i++)
        if (!fake[i].gone && (fake_fold ? strcasecmp(fake[i].path, path) : strcmp(fake[i].path, path)) == 0)
            return i;
    return -1;
}

static __attribute__((unused)) int fake_has(const char *path)
{
    return fake_find(path) >= 0;
}

// The files open: how many, and whether one is the file at path (by the name it was opened with, in any case where the
// driver folds them).
static __attribute__((unused)) int fake_handles_open(void)
{
    int open = 0;
    for (int i = 0; i < FAKE_HANDLES; i++)
        open += fake_handle[i].open ? 1 : 0;
    return open;
}

static __attribute__((unused)) int fake_is_open(const char *path)
{
    for (int i = 0; i < FAKE_HANDLES; i++)
        if (fake_handle[i].open && (fake_fold ? strcasecmp(fake_handle[i].path, path) : strcmp(fake_handle[i].path, path)) == 0)
            return 1;
    return 0;
}

// A change asked of the file at path: counted when a handle has it open.
static __attribute__((unused)) void fake_busy_check(const char *path)
{
    fake_busy_changes += fake_is_open(path) ? 1 : 0;
}

// The byte at place of a file whose bytes stand for tag.
static __attribute__((unused)) u8 fake_byte(u64 place, int tag)
{
    return (u8)(place * 7u + place / 251u + (u64)tag * 13u);
}

// A drop is a change: the listing closes.
static __attribute__((unused)) void fake_drop(int i)
{
    fake_end();
    fake_free += fake[i].folder ? 0 : fake_clusters(fake[i].size);
    if (fake_slots)
        fake[i].gone = 1;
    else
    {
        memmove(&fake[i], &fake[i + 1], (size_t)(fake_count - i - 1) * sizeof(fake[0]));
        fake_count--;
    }
    fake_changes++;
}

// The tag of the file at path, or -1.
static __attribute__((unused)) int fake_tag(const char *path)
{
    for (int i = 0; i < fake_count; i++)
        if (!fake[i].gone && strcmp(fake[i].path, path) == 0 && !fake[i].folder)
            return fake[i].tag;
    return -1;
}

// The length of folder with the '/' after it: a device's root ("mc0:/") ends in its own.
static __attribute__((unused)) size_t folder_length(const char *folder)
{
    size_t length = strlen(folder);
    return length > 0 && folder[length - 1] == '/' ? length : length + 1;
}

static __attribute__((unused)) int child_of(const char *path, const char *folder)
{
    size_t length = folder_length(folder);
    return strncmp(path, folder, length - 1) == 0 && path[length - 1] == '/' && path[length] != '\0'
           && strchr(path + length, '/') == NULL;
}

// Whether the entry fake_entry gave last is marked read-only.
static __attribute__((unused)) int fake_listed_marked;

static __attribute__((unused)) int fake_marked(const char *path)
{
    int i = path == NULL ? -1 : fake_find(path);
    return path == NULL ? fake_listed_marked : i < 0 ? -ENOENT : fake[i].marked;
}

// The index-th entry of folder through the listing (fake_listing): read on from where the open listing is at that index,
// else from the folder's start, each place read or passed counted in fake_reads.
static __attribute__((unused)) int fake_entry(const char *asked, u32 index, char *name, size_t name_size, int *is_folder, u64 *size)
{
    const char *folder = fake_resolve(asked);
    fake_entries++;
    // A walk a lying driver would keep going for good stops here, so a test fails rather than hangs.
    int status = fake_lies && fake_entries > 1000                          ? -ELOOP
                 : fake_entry_fails_at > 0 && fake_entries == fake_entry_fails_at ? -EIO
                 : fake_entry_error                                       ? fake_entry_error
                 : fake_failing_folder != NULL && strcmp(folder, fake_failing_folder) == 0 ? fake_failing_status
                 : !fake_has(folder)                                                       ? -ENOENT
                                                                                           : 0;
    u32 children = 0;
    for (int i = 0; status == 0 && i < fake_count; i++)
        children += !fake[i].gone && child_of(fake[i].path, folder) ? 1 : 0;
    if (status == 0 && fake_cut_listings && children > 0 && index + 1 >= children)
        status = -EIO;
    if (status < 0)
    {
        fake_end();
        return status;
    }

    int from = 0;
    u32 seen = 0;
    if (fake_listing.open && fake_listing.next == index && strcmp(fake_listing.folder, folder) == 0)
    {
        from = fake_listing.at;
        seen = index;
    }
    else
    {
        fake_listing.open = 1;
        snprintf(fake_listing.folder, sizeof(fake_listing.folder), "%s", folder);
        fake_run = 0;
    }

    for (int i = from; i < fake_count; i++)
    {
        if (!child_of(fake[i].path, folder))
            continue;
        fake_reads++;
        if (fake[i].gone || seen++ != index)
            continue;
        snprintf(name, name_size, "%s", fake[i].path + folder_length(folder));
        *is_folder = fake[i].folder;
        *size = fake[i].size;
        fake_listing.next = index + 1;
        fake_listing.at = i + 1;
        fake_listed_marked = fake[i].marked;
        fake_run_most = ++fake_run > fake_run_most ? fake_run : fake_run_most;
        return 1;
    }

    fake_reads++;
    fake_end();
    return 0;
}

// Whether the folder at path has an entry.
static __attribute__((unused)) int fake_holds(const char *path)
{
    for (int j = 0; j < fake_count; j++)
        if (!fake[j].gone && child_of(fake[j].path, path))
            return 1;
    return 0;
}

static __attribute__((unused)) int fake_remove(const char *path)
{
    fake_change_asked();
    fake_busy_check(path);
    int i = fake_find(path);
    if (i < 0)
        return -ENOENT;
    // PFS deletes no folder as a file; FatFs and a memory card's MCMAN take an empty one.
    if (fake[i].folder && strncmp(path, "pfs", 3) == 0)
        return -EISDIR;
    if (fake[i].folder && fake_holds(path))
        return strncmp(path, "mc", 2) == 0 ? -ENOTEMPTY : -EIO;
    if (fake[i].marked)
        return PATHS_MARKED;
    if (fake_remove_status)
        return fake_remove_status;
    if (fake_lies || ++fake_removes == fake_lies_at)
        return 0;
    fake_drop(i);
    return 0;
}

static __attribute__((unused)) int fake_rmdir(const char *path)
{
    fake_change_asked();
    int i = fake_find(path);
    if (i < 0)
        return -ENOENT;
    if (!fake[i].folder)
        return -ENOTDIR;
    if (fake_holds(path))
        return -ENOTEMPTY;
    if (fake[i].marked)
        return PATHS_MARKED;
    if (fake_lies)
        return 0;
    fake_drop(i);
    return 0;
}

// The renamed entry goes to the end of the listing.
static __attribute__((unused)) int fake_rename(const char *from, const char *to)
{
    fake_change_asked();
    fake_busy_check(from);
    fake_busy_check(to);
    int i = fake_find(from);
    if (i < 0)
        return -ENOENT;
    if (fake_lies)
        return 0;
    if (fake_has(to))
        return -EEXIST;
    int folder = fake[i].folder;
    u64 size = fake[i].size;
    int tag = fake[i].tag;
    u32 cluster = fake[i].cluster;
    fake_drop(i);
    fake_add_file(to, size, tag);
    fake[fake_count - 1].folder = folder;
    fake[fake_count - 1].cluster = cluster;
    fake_free -= folder ? 0 : fake_clusters(size);
    return 0;
}

static __attribute__((unused)) int fake_kind(const char *path, u32 *size)
{
    fake_kinds++;
    int i = fake_find(path);
    if (i < 0)
        return 0;
    *size = fake[i].size > 0xFFFFFFFFu ? 0xFFFFFFFFu : (u32)fake[i].size;
    return fake[i].folder ? 2 : 1;
}

// A memory card's look at a name reads its folder's listing, which closes the open one (paths.c's card_kind).
static __attribute__((unused)) int fake_card_kind(const char *path, u32 *size)
{
    fake_end();
    return fake_kind(path, size);
}

// Replaces a file at to; a copy that fails leaves nothing at to.
static __attribute__((unused)) int fake_copy(const char *from, const char *to)
{
    fake_end();
    int i = fake_find(from);
    if (i < 0 || fake[i].folder)
        return -ENOENT;
    u32 size = (u32)fake[i].size;
    int tag = fake[i].tag;
    int there = fake_find(to);
    if (there >= 0)
    {
        if (fake[there].folder)
            return -EISDIR;
        fake_drop(there);
    }
    if (++fake_copies == fake_copy_fails_at || (fake_copy_fails_from > 0 && fake_copies >= fake_copy_fails_from))
        return -EIO;
    if (fake_clusters(size) > fake_free)
        return -ENOSPC;
    fake_add_file(to, size, tag);
    fake_free -= fake_clusters(size);
    fake_changes++;
    return 0;
}

static __attribute__((unused)) int fake_room(const char *path, u32 *free_bytes)
{
    (void)path;
    *free_bytes = fake_free;
    return fake_room_status;
}

// A handle for path, opened to write or not at position, or -EMFILE.
static __attribute__((unused)) int fake_handle_new(const char *path, int writing, u64 position)
{
    for (int h = 0; h < FAKE_HANDLES; h++)
        if (!fake_handle[h].open)
        {
            fake_handle[h].open = 1;
            fake_handle[h].writing = writing;
            snprintf(fake_handle[h].path, FAKE_PATH, "%s", path);
            fake_handle[h].position = position;
            fake_handle[h].pending = 0;
            return FAKE_HANDLE_FIRST + h;
        }
    return -EMFILE;
}

// The open handle's slot, or -1 for one that isn't open (a close or a use after its close).
static __attribute__((unused)) int fake_slot(int handle)
{
    int h = handle - FAKE_HANDLE_FIRST;
    return h >= 0 && h < FAKE_HANDLES && fake_handle[h].open ? h : -1;
}

// create makes the file new; without it, it must be there.
static __attribute__((unused)) int fake_open_write(const char *path, int create)
{
    fake_end();
    if (fake_open_status)
        return fake_open_status;
    fake_busy_check(path);
    int i = fake_find(path);
    if (i < 0 && !create)
        return -ENOENT;
    if (i >= 0 && create)
        fake_drop(i);
    if (i < 0 || create)
    {
        fake_add_file(path, 0, 0);
        fake_changes++;
        i = fake_count - 1;
    }
    fake_write_opens++;
    return fake_handle_new(path, 1, fake[i].size);
}

// The size so far: what the folder lists and what this handle wrote since its open.
static __attribute__((unused)) s64 fake_size_so_far(int handle)
{
    int h = fake_slot(handle);
    int i = h < 0 ? -1 : fake_find(fake_handle[h].path);
    return h < 0 || i < 0 ? -EBADF : (s64)(fake[i].size + fake_handle[h].pending);
}

static __attribute__((unused)) int fake_write(int handle, const u8 *data, u32 length)
{
    int h = fake_slot(handle);
    int i = h < 0 ? -1 : fake_find(fake_handle[h].path);
    if (h < 0 || i < 0 || !fake_handle[h].writing)
        return -EBADF;
    if (fake_write_status)
        return fake_write_status;
    u32 written = fake_write_short ? length / 2 : length;
    for (u32 b = 0; fake_check_bytes && b < written; b++)
        fake_byte_errors += data[b] != fake_byte(fake_handle[h].position + b, fake_check_bytes) ? 1 : 0;
    // A file's first bytes give it its chain, as FatFs allocates its first cluster then.
    if (fake[i].cluster == 0 && written > 0)
        fake[i].cluster = fake_next_cluster++;
    fake_handle[h].position += written;
    fake_handle[h].pending += written;
    fake_changes++;
    return (int)written;
}

// The folder lists what a write put in, unless the close fails; the handle goes either way, as the stick's driver frees
// its slot.
static __attribute__((unused)) int fake_close(int handle)
{
    int h = fake_slot(handle);
    if (h < 0)
        return -EBADF;
    int i = fake_find(fake_handle[h].path);
    if (i >= 0 && fake_close_status == 0)
        fake[i].size += fake_handle[h].pending;
    fake_handle[h].open = 0;
    fake_closes++;
    return fake_close_status;
}

// A file opened to read at offset, which may be past its end (a read there gives nothing).
static __attribute__((unused)) int fake_open_read(const char *path, u64 offset)
{
    fake_end();
    if (fake_open_status)
        return fake_open_status;
    int i = fake_find(path);
    if (i < 0)
        return -ENOENT;
    if (fake[i].folder)
        return -EISDIR;
    fake_read_opens++;
    return fake_handle_new(path, 0, offset);
}

// The file's bytes from the handle's position: fake_byte of its tag, up to its listed size.
static __attribute__((unused)) int fake_read(int handle, u8 *out, u32 length)
{
    int h = fake_slot(handle);
    int i = h < 0 ? -1 : fake_find(fake_handle[h].path);
    if (h < 0 || i < 0 || fake_handle[h].writing)
        return -EBADF;
    if (++fake_reads_asked == fake_read_fails_at)
        return -EIO;
    u64 at = fake_handle[h].position;
    u64 left = fake[i].size > at ? fake[i].size - at : 0;
    u32 count = left < length ? (u32)left : length;
    if (fake_reads_asked == fake_read_short_at)
        count /= 2;
    for (u32 b = 0; b < count; b++)
        out[b] = fake_byte(at + b, fake[i].tag);
    fake_handle[h].position += count;
    return (int)count;
}

// The first cluster of the file at path, as the stick's driver tells it: 0 for a file of 0 bytes.
// The UTF-16 code units of the UTF-8 name at name: one for each letter, two for one of 4 bytes.
static __attribute__((unused)) size_t fake_units(const char *name)
{
    size_t units = 0;
    for (const unsigned char *s = (const unsigned char *)name; *s; s++)
        if (*s < 0x80 || *s >= 0xC0)
            units += *s >= 0xF0 ? 2 : 1;
    return units;
}

// The look opens the file, which closes the open listing (paths.c's io_cluster).
static __attribute__((unused)) int fake_cluster(const char *path, u32 *cluster)
{
    fake_end();
    fake_cluster_asks++;
    if (fake_failing_folder != NULL && starts(path, fake_failing_folder))
        return fake_failing_status;
    if (fake_name_units_max > 0 && fake_units(strrchr(path, '/') + 1) > fake_name_units_max)
        return -ENODEV;
    int i = fake_find(path);
    if (i < 0)
        return -ENOENT;
    if (fake[i].folder)
        return -EISDIR;
    *cluster = fake[i].cluster;
    return 0;
}

// Gives the file at path the first cluster of the file at other: a rename on the stick cut between FatFs's two writes.
static __attribute__((unused)) void fake_same_chain(const char *path, const char *other)
{
    fake[fake_find(path)].cluster = fake[fake_find(other)].cluster;
}

// A look at the slot of a path on a memory card.
static __attribute__((unused)) int fake_ready(const char *path)
{
    return fake_unready != NULL && strncmp(path, fake_unready, strlen(fake_unready)) == 0 ? fake_unready_status : 0;
}

static __attribute__((unused)) const struct paths_fs fake_fs = {
    fake_entry, fake_remove, fake_rmdir, fake_rename, fake_kind, NULL, NULL,
    fake_open_write, fake_size_so_far, fake_write, fake_close, NULL, fake_cluster, fake_end_listing,
    fake_open_read, fake_read, fake_marked};
// A memory card: no rename.
static __attribute__((unused)) const struct paths_fs fake_card = {
    fake_entry, fake_remove, fake_rmdir, NULL, fake_card_kind, fake_copy, fake_room,
    fake_open_write, fake_size_so_far, fake_write, fake_close, fake_ready, NULL, fake_end_listing,
    fake_open_read, fake_read, NULL};

// The size of the file at path, or -1.
static __attribute__((unused)) long fake_size(const char *path)
{
    int i = fake_find(path);
    return i < 0 || fake[i].folder ? -1 : (long)fake[i].size;
}

#endif
