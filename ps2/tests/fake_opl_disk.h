// A hard disk in memory for the tests of OPL's move, which counts every call (struct oplmove_io), with the PS2 it begins with.
//
// The disk can lose its power after any call, with what was written since the last settle_disk lost or kept, and any call can
// fail: without doing anything, though it did it, or (a write, a rename, a removal) by saying that it did.

#ifndef LOADOUT_TEST_FAKE_OPL_DISK_H
#define LOADOUT_TEST_FAKE_OPL_DISK_H

#include "config.h"
#include "loadout-hdd.h"
#include "oplmove.h"

#include <errno.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

// Each test uses a part of it.
#pragma GCC diagnostic ignored "-Wunused-function"

static int failures;
// What is being tested, for a loop's failures.
static char about[160];

static void fail(const char *name)
{
    if (failures++ < 200)
    {
        printf("FAIL %s: %s\n", about, name);
    }
}

static void expect(const char *name, long long got, long long expected)
{
    if (got != expected)
    {
        char text[200];
        snprintf(text, sizeof(text), "%s: %lld, expected %lld", name, got, expected);
        fail(text);
    }
}

static void expect_text(const char *name, const char *got, const char *expected)
{
    if (strcmp(got, expected) != 0)
    {
        char text[700];
        snprintf(text, sizeof(text), "%s: [%s], expected [%s]", name, got, expected);
        fail(text);
    }
}

// --- The disk ---

struct node
{
    char *path;
    u32 hash;
    int kind;
    u8 *data;
    u32 size;
    u64 claims; // a size its folder gives instead of its own, or 0
    u8 time[8];
    int dirty; // written since the last settle_disk
    int pieces;
    int lost;  // its bytes never came to the disk: they are gone with the mount
    int loose; // on blocks that count as free: the next file written in the partition goes over it
    int id;    // its own on the disk
    int owner; // the id of the file that took its blocks: both lie there, and what frees them for one frees them for the other
    int bad;   // it has a sector that can't be read, from bad_at on
    u32 bad_at;
};

struct part
{
    char name[40];
    int there;
    int opens;
    struct node *nodes;
    int count, room;
};

enum
{
    PARTS = 12,
    HANDLES = 4,
    PIECE = 16384, // what fileXio asks PFS for, or gives it, at a time
};

enum fault
{
    FAULT_NOTHING_DONE, // an error, and nothing done
    FAULT_DONE,         // an error, though it was done
    FAULT_LIES,         // no error, and nothing done
    FAULT_HALF,         // of a rename: a write the disk refused in the middle of it
};

struct handle
{
    int open;
    int at;
    int part;
    char path[300];
    u32 offset;
    int writing;
    int stale; // PFS has noted the bad sector as the one its buffer holds, though the read of it failed
};

struct disk
{
    struct part parts[PARTS];
    int mounted[2]; // a part's place and one, or 0
    int writable[2];
    int poisoned[2];
    struct handle handles[HANDLES];
    int listing; // a part's place and one
    int listing_at;
    char folder[300];
    int next;

    int calls;
    int cut; // the last call that is made, or -1
    int fail_at; // the call that fails, or 0
    enum fault fault;
    // Or the nth call of this name on this path.
    const char *fail_call;
    const char *fail_path;
    int fail_nth;
    int fail_status;
    int fail_on; // and every later one
    int hits;
    char failed_call[40];

    int make_leaves; // what a make that fails, or that the power's end cuts, leaves: 0 nothing, 1 no file system, 2 an empty
                     // one, 3 one with an older partition's files
    int make_fails;
    u32 free_zones;
    int short_write; // the partition is full once this many bytes of a write are in it, or 0
    int full;        // the partition that is, its mount and one
    void (*at_compare)(struct disk *disk, struct part *made); // as the new partition is mounted to be compared
    void (*at_make)(struct disk *disk);
    int is_new; // of the parts, the one a make made
    int next_dots;
    u32 freed;       // zones that replaced files gave back in __common
    int no_poison;   // an error isn't kept in the mount, as one in a file's own bytes isn't
    int no_dots;     // a folder's listing leaves its own entry out
    int hidden;      // __common neither mounts nor is listed
    int no_zone;     // the zones' size is told as 0
    u64 folder_bytes; // what __common/OPL takes, or 0 for what its names need
    int stale;       // the partitions or OPL's setting changed, and forget wasn't called since
    void (*after_switch)(struct disk *disk); // right after conf_hdd.cfg was replaced
    void (*after_removal)(struct disk *disk); // as a partition is removed
    const char *goes; // a partition that a change the disk still waits with takes away: opened only to be read
    int waits;       // the disk's driver holds a change of its list (LOADOUT_HDD_WAITS)
    int any_size;    // a move may ask for another size than 1024 MiB

    int moved; // a rename since the last settle_disk
    int violations;
    long long bytes_read[2], bytes_written; // in this step
    int nexts, changes;
    int written_before_cards; // files written before a card
    int cards_written;
    int files_opened_to_write;
};

static u32 hash_of(const char *path)
{
    u32 hash = 5381;
    for (; *path != '\0'; path++)
    {
        hash = hash * 33 + (u8)*path;
    }

    return hash;
}

static int find_node(const struct part *part, const char *path)
{
    u32 hash = hash_of(path);
    for (int i = 0; i < part->count; i++)
    {
        if (part->nodes[i].hash == hash && strcmp(part->nodes[i].path, path) == 0)
        {
            return i;
        }
    }

    return -1;
}

static struct part *find_part(struct disk *disk, const char *name)
{
    for (int i = 0; i < PARTS; i++)
    {
        if (disk->parts[i].there && strcmp(disk->parts[i].name, name) == 0)
        {
            return &disk->parts[i];
        }
    }

    return NULL;
}

static struct node *put(struct part *part, const char *path, int kind, const void *data, u32 size)
{
    int at = find_node(part, path);
    if (at < 0)
    {
        if (part->count == part->room)
        {
            part->room = part->room * 2 + 16;
            part->nodes = realloc(part->nodes, (size_t)part->room * sizeof(struct node));
        }

        at = part->count++;
        memset(&part->nodes[at], 0, sizeof(struct node));
        part->nodes[at].path = strdup(path);
        part->nodes[at].hash = hash_of(path);
        part->nodes[at].pieces = 1;
        static int ids;
        part->nodes[at].id = ++ids;
    }

    struct node *node = &part->nodes[at];
    node->kind = kind;
    free(node->data);
    node->data = malloc(size + 1);
    if (size > 0)
    {
        memcpy(node->data, data, size);
    }

    node->size = size;
    return node;
}

static void put_text(struct disk *disk, const char *part, const char *path, const char *text)
{
    put(find_part(disk, part), path, OPLMOVE_FILE, text, (u32)strlen(text));
}

// A file with bytes of its own: they go by its path.
static struct node *put_file(struct part *part, const char *path, u32 size)
{
    u8 *data = malloc(size + 1);
    u32 seed = hash_of(path) | 1;
    for (u32 i = 0; i < size; i++)
    {
        seed = seed * 1103515245 + 12345;
        data[i] = (u8)(seed >> 16);
    }

    struct node *node = put(part, path, OPLMOVE_FILE, data, size);
    memcpy(node->time, &seed, 4);
    free(data);
    return node;
}

static void take_node(struct part *part, int at)
{
    free(part->nodes[at].path);
    free(part->nodes[at].data);
    part->count--;
    memmove(&part->nodes[at], &part->nodes[at + 1], (size_t)(part->count - at) * sizeof(struct node));
}

static void empty_part(struct part *part)
{
    while (part->count > 0)
    {
        take_node(part, part->count - 1);
    }

    free(part->nodes);
    memset(part, 0, sizeof(*part));
}

static struct part *add_part(struct disk *disk, const char *name)
{
    for (int i = 0; i < PARTS; i++)
    {
        if (!disk->parts[i].there)
        {
            struct part *part = &disk->parts[i];
            snprintf(part->name, sizeof(part->name), "%s", name);
            part->there = 1;
            part->opens = 1;
            return part;
        }
    }

    printf("FAIL no room for a partition in the test\n");
    exit(1);
}

static void copy_part(struct part *to, const struct part *from)
{
    empty_part(to);
    *to = *from;
    to->nodes = malloc((size_t)(from->count + 1) * sizeof(struct node));
    to->room = from->count + 1;
    for (int i = 0; i < from->count; i++)
    {
        to->nodes[i] = from->nodes[i];
        to->nodes[i].path = strdup(from->nodes[i].path);
        to->nodes[i].data = malloc(from->nodes[i].size + 1);
        memcpy(to->nodes[i].data, from->nodes[i].data, from->nodes[i].size);
    }
}

static void free_disk(struct disk *disk)
{
    for (int i = 0; i < PARTS; i++)
    {
        empty_part(&disk->parts[i]);
    }

    memset(disk, 0, sizeof(*disk));
}

static void copy_disk(struct disk *to, const struct disk *from)
{
    free_disk(to);
    *to = *from;
    memset(to->parts, 0, sizeof(to->parts));
    for (int i = 0; i < PARTS; i++)
    {
        copy_part(&to->parts[i], &from->parts[i]);
    }
}

// Whether a path is Loadout's mark, or the one of a whole copy.
static int is_mark(const char *path)
{
    return strcmp(path, OPLMOVE_MARK) == 0 || strcmp(path, OPLMOVE_WHOLE) == 0;
}

static int marks_in(const struct part *part)
{
    return (find_node(part, OPLMOVE_MARK) >= 0) + (find_node(part, OPLMOVE_WHOLE) >= 0);
}

// Whether two partitions hold the same: names, kinds and bytes, but for the marks at the root of either.
static int same(const struct part *one, const struct part *other)
{
    if (!one->opens || !other->opens || one->count - marks_in(one) != other->count - marks_in(other))
    {
        return 0;
    }

    for (int i = 0; i < one->count; i++)
    {
        const struct node *node = &one->nodes[i];
        if (is_mark(node->path))
        {
            continue;
        }

        int at = i < other->count && strcmp(other->nodes[i].path, node->path) == 0 ? i : find_node(other, node->path);
        if (at < 0 || other->nodes[at].kind != node->kind || other->nodes[at].size != node->size
            || memcmp(other->nodes[at].data, node->data, node->size) != 0)
        {
            return 0;
        }
    }

    return 1;
}

static void violation(struct disk *disk, const char *what)
{
    disk->violations++;
    fail(what);
}

enum entered
{
    GO,
    OFF,
    FAILS,      // nothing done, an error
    FAILS_DONE, // done, an error
    LIES,       // nothing done, no error
    HALF,       // a write refused in the middle of a rename: an error, the old file whole, its blocks taken for free
};

static enum entered enter(struct disk *disk, const char *call, const char *path)
{
    disk->calls++;
    if (disk->cut >= 0 && disk->calls > disk->cut)
    {
        return OFF;
    }

    int hit = disk->fail_at != 0 && disk->calls == disk->fail_at;
    if (disk->fail_call != NULL && strcmp(disk->fail_call, call) == 0
        && (disk->fail_path == NULL || strcmp(disk->fail_path, path) == 0))
    {
        disk->hits++;
        hit = hit || disk->hits == disk->fail_nth || (disk->fail_on && disk->hits > disk->fail_nth);
    }

    if (!hit)
    {
        return GO;
    }

    snprintf(disk->failed_call, sizeof(disk->failed_call), "%s", call);
    if (disk->fault == FAULT_LIES
        && (strcmp(call, "rename") == 0 || strcmp(call, "write") == 0 || strcmp(call, "remove_file") == 0 || strcmp(call, "remove_partition") == 0))
    {
        return LIES;
    }

    if (disk->fault == FAULT_HALF && strcmp(call, "rename") == 0)
    {
        return HALF;
    }

    return disk->fault == FAULT_DONE ? FAILS_DONE : FAILS;
}

// Whether no fault is asked for: what a fault may leave out is then a violation.
static int sound(const struct disk *disk)
{
    return disk->fail_at == 0 && disk->fail_call == NULL;
}

static int error_of(const struct disk *disk)
{
    return disk->fail_status != 0 ? disk->fail_status : -EIO;
}

// The error of a call on what is mounted at at: PFS keeps it in the mount.
static int poison(struct disk *disk, int at)
{
    disk->poisoned[at] = disk->no_poison ? 0 : error_of(disk);
    return error_of(disk);
}

static int io_mount(void *context, int at, const char *partition, int writable)
{
    struct disk *disk = context;
    enum entered entered = enter(disk, "mount", partition);
    if (entered == OFF)
    {
        return -ENODEV;
    }

    if (at == 0 && writable && strcmp(partition, "__common") != 0)
    {
        violation(disk, "the old partition was mounted to be written");
    }

    if (disk->mounted[at])
    {
        violation(disk, "a mount over another");
        return -EBUSY;
    }

    if (entered != GO)
    {
        return error_of(disk);
    }

    struct part *part = find_part(disk, partition);
    if (part == NULL || (disk->hidden && strcmp(partition, "__common") == 0))
    {
        return -ENOENT;
    }

    if (!part->opens)
    {
        return -EINVAL;
    }

    if (writable && disk->goes != NULL && strcmp(disk->goes, partition) == 0)
    {
        return LOADOUT_HDD_CHANGE_HELD;
    }

    if (at == 1 && !writable && disk->at_compare != NULL)
    {
        disk->at_compare(disk, part);
        disk->at_compare = NULL;
    }

    for (int i = 0; at == 1 && !writable && sound(disk) && i < part->count; i++)
    {
        if (part->nodes[i].dirty)
        {
            violation(disk, "the copy is read back before it was settled");
            break;
        }
    }

    disk->mounted[at] = (int)(part - disk->parts) + 1;
    disk->writable[at] = writable;
    disk->poisoned[at] = 0;
    return 0;
}

static int io_unmount(void *context, int at)
{
    struct disk *disk = context;
    enum entered entered = enter(disk, "unmount", at == 0 ? "0" : "1");
    if (entered == OFF)
    {
        return -ENODEV;
    }

    if (!disk->mounted[at])
    {
        violation(disk, "an unmount of nothing");
        return -ENODEV;
    }

    int busy = disk->listing && disk->listing_at == at;
    for (int i = 0; i < HANDLES; i++)
    {
        busy = busy || (disk->handles[i].open && disk->handles[i].at == at);
    }

    if (busy)
    {
        violation(disk, "an unmount with something open");
        return -EBUSY;
    }

    if (entered != GO)
    {
        return error_of(disk);
    }

    if (disk->moved && sound(disk))
    {
        violation(disk, "a rename that wasn't settled");
    }

    struct part *part = &disk->parts[disk->mounted[at] - 1];
    for (int i = 0; i < part->count; i++)
    {
        part->nodes[i].size = part->nodes[i].lost ? 0 : part->nodes[i].size;
        part->nodes[i].lost = 0;
    }

    disk->mounted[at] = 0;
    return 0;
}

// A file is gone from the partition, and its blocks count as free: a file that lay on the same ones lies loose there.
static void free_node(struct part *part, int at)
{
    int id = part->nodes[at].loose ? 0 : part->nodes[at].id;
    int owner = part->nodes[at].owner;
    take_node(part, at);
    for (int i = 0; i < part->count; i++)
    {
        if ((id != 0 && part->nodes[i].owner == id) || (owner != 0 && part->nodes[i].id == owner))
        {
            part->nodes[i].loose = 1;
            part->nodes[i].owner = 0;
        }
    }
}

static struct part *at_mount(struct disk *disk, int at)
{
    if (!disk->mounted[at])
    {
        violation(disk, "a call where nothing is mounted");
        return NULL;
    }

    return &disk->parts[disk->mounted[at] - 1];
}

// A change at at: only in __common, or in the new partition.
static int may_change(struct disk *disk, int at)
{
    if (at == 0 && strcmp(disk->parts[disk->mounted[0] - 1].name, "__common") != 0)
    {
        violation(disk, "the old partition was written to");
        return -EROFS;
    }

    disk->changes++;
    return disk->writable[at] ? 0 : -EROFS;
}

// What a folder takes: sectors of 512 bytes, its names one after another, none across two.
static u64 folder_size(const struct disk *disk, const struct part *part, const char *folder)
{
    if (disk->folder_bytes != 0 && strcmp(part->name, "__common") == 0 && strcmp(folder, "OPL") == 0)
    {
        return disk->folder_bytes;
    }

    size_t length = strlen(folder);
    u32 used = 24;
    for (int i = 0; i < part->count; i++)
    {
        const char *path = part->nodes[i].path;
        const char *slash = strrchr(path, '/');
        size_t in = slash != NULL ? (size_t)(slash - path) : 0;
        if (in == length && strncmp(path, folder, length) == 0)
        {
            u32 takes = (u32)(strlen(slash != NULL ? slash + 1 : path) + 11) & ~3u;
            used = used % 512 + takes > 512 ? (used + 511) / 512 * 512 + takes : used + takes;
        }
    }

    return (used + 511) / 512 * 512;
}

static int io_first(void *context, int at, const char *folder)
{
    struct disk *disk = context;
    enum entered entered = enter(disk, "first", folder);
    if (entered == OFF)
    {
        return -ENODEV;
    }

    struct part *part = at_mount(disk, at);
    if (part == NULL || disk->listing)
    {
        violation(disk, "two folders open");
        return -EMFILE;
    }

    if (disk->poisoned[at] || entered != GO)
    {
        return disk->poisoned[at] ? disk->poisoned[at] : poison(disk, at);
    }

    int node = find_node(part, folder);
    if (folder[0] != '\0' && (node < 0 || part->nodes[node].kind != OPLMOVE_FOLDER))
    {
        return -ENOENT;
    }

    disk->listing = disk->mounted[at];
    disk->listing_at = at;
    snprintf(disk->folder, sizeof(disk->folder), "%s", folder);
    disk->next = 0;
    disk->next_dots = disk->no_dots ? 0 : 2;
    return 0;
}

static int io_next(void *context, char *name, size_t size, int *kind, u64 *bytes, u8 time[8])
{
    struct disk *disk = context;
    enum entered entered = enter(disk, "next", disk->folder);
    if (entered == OFF)
    {
        return -ENODEV;
    }

    if (!disk->listing)
    {
        violation(disk, "a listing that isn't open");
        return -EBADF;
    }

    disk->nexts++;
    if (disk->poisoned[disk->listing_at] || entered != GO)
    {
        return disk->poisoned[disk->listing_at] ? disk->poisoned[disk->listing_at] : poison(disk, disk->listing_at);
    }

    if (disk->next_dots > 0)
    {
        snprintf(name, size, "%s", disk->next_dots-- == 2 ? "." : "..");
        *kind = OPLMOVE_FOLDER;
        *bytes = folder_size(disk, &disk->parts[disk->listing - 1], disk->folder);
        return 1;
    }

    const struct part *part = &disk->parts[disk->listing - 1];
    size_t length = strlen(disk->folder);
    while (disk->next < part->count)
    {
        const struct node *node = &part->nodes[disk->next++];
        const char *rest = node->path;
        if (length > 0)
        {
            if (strncmp(rest, disk->folder, length) != 0 || rest[length] != '/')
            {
                continue;
            }

            rest += length + 1;
        }

        // A name with a '\\' stands for one with a '/' in it.
        if (strchr(rest, '/') != NULL)
        {
            continue;
        }

        if (strlen(rest) >= size)
        {
            return -ENAMETOOLONG;
        }

        strcpy(name, rest);
        for (char *c = name; *c != '\0'; c++)
        {
            *c = *c == '\\' ? '/' : *c;
        }

        *kind = node->kind;
        *bytes = node->claims != 0 ? node->claims : node->size;
        memcpy(time, node->time, 8);
        return 1;
    }

    return 0;
}

static int io_shut(void *context)
{
    struct disk *disk = context;
    enum entered entered = enter(disk, "shut", disk->folder);
    if (!disk->listing)
    {
        violation(disk, "a folder shut that isn't open");
    }

    disk->listing = 0;
    return entered == OFF ? -ENODEV : entered != GO ? error_of(disk) : 0;
}

static int io_make_folder(void *context, int at, const char *path)
{
    struct disk *disk = context;
    enum entered entered = enter(disk, "make_folder", path);
    if (entered == OFF)
    {
        return -ENODEV;
    }

    struct part *part = at_mount(disk, at);
    int status = part == NULL ? -ENODEV : may_change(disk, at);
    if (status < 0 || disk->poisoned[at])
    {
        return status < 0 ? status : disk->poisoned[at];
    }

    if (entered == FAILS)
    {
        return poison(disk, at);
    }

    if (find_node(part, path) >= 0)
    {
        return -EEXIST;
    }

    put(part, path, OPLMOVE_FOLDER, NULL, 0);
    return entered == FAILS_DONE ? poison(disk, at) : 0;
}

static int io_open(void *context, int at, const char *path, int writing)
{
    struct disk *disk = context;
    enum entered entered = enter(disk, writing ? "open to write" : "open", path);
    if (entered == OFF)
    {
        return -ENODEV;
    }

    struct part *part = at_mount(disk, at);
    int status = part == NULL ? -ENODEV : writing ? may_change(disk, at) : 0;
    if (status < 0 || disk->poisoned[at])
    {
        return status < 0 ? status : disk->poisoned[at];
    }

    int node = find_node(part, path);
    if (writing && (entered == GO || entered == FAILS_DONE))
    {
        put(part, path, OPLMOVE_FILE, NULL, 0)->dirty = 1;
        if (at == 1 && !is_mark(path))
        {
            disk->files_opened_to_write++;
            int card = strncmp(path, "VMC/", 4) == 0;
            disk->cards_written += card;
            disk->written_before_cards += card && disk->files_opened_to_write != disk->cards_written;
        }
    }

    if (entered != GO)
    {
        return poison(disk, at);
    }

    if (!writing && (node < 0 || part->nodes[node].kind != OPLMOVE_FILE))
    {
        return -ENOENT;
    }

    for (int i = 0; i < HANDLES; i++)
    {
        if (!disk->handles[i].open)
        {
            struct handle *handle = &disk->handles[i];
            memset(handle, 0, sizeof(*handle));
            handle->open = 1;
            handle->at = at;
            handle->part = disk->mounted[at] - 1;
            handle->writing = writing;
            snprintf(handle->path, sizeof(handle->path), "%s", path);
            return i + 3;
        }
    }

    violation(disk, "too many files open");
    return -EMFILE;
}

static struct handle *handle_of(struct disk *disk, int number)
{
    if (number < 3 || number >= HANDLES + 3 || !disk->handles[number - 3].open)
    {
        violation(disk, "a file that isn't open");
        return NULL;
    }

    return &disk->handles[number - 3];
}

// As ps2sdk's fileXio, whose read and write answer the bytes that went well and never the error that ended them
// (fileXio_iop.c's fileXio_Read_RPC and fileXio_Write_RPC): PFS is asked piece by piece, and a piece that fails counts nothing.
static int io_read(void *context, int number, u8 *to, u32 length)
{
    struct disk *disk = context;
    struct handle *handle = handle_of(disk, number);
    enum entered entered = enter(disk, "read", handle != NULL ? handle->path : "");
    if (entered == OFF || handle == NULL)
    {
        return -ENODEV;
    }

    const struct part *part = &disk->parts[handle->part];
    const struct node *node = &part->nodes[find_node(part, handle->path)];
    u32 left = node->size - handle->offset;
    length = length < left ? length : left;
    if (disk->poisoned[handle->at])
    {
        // PFS reads the piece, then answers with the mount's first error.
        handle->offset += length < PIECE ? length : PIECE;
        return 0;
    }

    int fails = entered != GO;
    u32 came = 0;
    while (came < length)
    {
        u32 piece = length - came < PIECE ? length - came : PIECE;
        int bad = node->bad && handle->offset < node->bad_at + 512 && handle->offset + piece > node->bad_at;
        if (bad && handle->stale)
        {
            // The buffer that was never filled, taken for the sector.
            piece = handle->offset + piece > node->bad_at + 512 ? node->bad_at + 512 - handle->offset : piece;
            memset(to + came, 0, piece);
        }
        else if (bad || (fails && came + piece == length))
        {
            fails = 1;
            if (bad)
            {
                handle->offset = node->bad_at > handle->offset ? node->bad_at : handle->offset;
                handle->stale = node->size - node->bad_at < 512;
            }
            else if (entered == FAILS_DONE)
            {
                handle->offset += piece; // as after an error that isn't the file's own
            }

            break;
        }
        else
        {
            memcpy(to + came, node->data + handle->offset, piece);
        }

        came += piece;
        handle->offset += piece;
    }

    if (fails && !node->bad)
    {
        poison(disk, handle->at);
    }

    disk->bytes_read[handle->at] += came;
    return (int)came;
}

static int io_place(void *context, int number, u64 *at, u64 *size)
{
    struct disk *disk = context;
    struct handle *handle = handle_of(disk, number);
    enum entered entered = enter(disk, "place", handle != NULL ? handle->path : "");
    if (entered != GO || handle == NULL)
    {
        return entered == OFF || handle == NULL ? -ENODEV : error_of(disk);
    }

    const struct part *part = &disk->parts[handle->part];
    *at = handle->offset;
    *size = part->nodes[find_node(part, handle->path)].size;
    handle->offset = (u32)*size;
    return 0;
}

// A file written to a partition takes the blocks that count as free, also those a file still lies on.
static void write_over_loose(struct part *part, int id, const u8 *from, u32 length)
{
    for (int i = 0; i < part->count; i++)
    {
        struct node *node = &part->nodes[i];
        if (node->loose && node->size > 0 && node->id != id)
        {
            memcpy(node->data, from, length < node->size ? length : node->size);
            node->loose = 0;
            node->owner = id;
        }
    }
}

static int io_write(void *context, int number, const u8 *from, u32 length)
{
    struct disk *disk = context;
    struct handle *handle = handle_of(disk, number);
    enum entered entered = enter(disk, "write", handle != NULL ? handle->path : "");
    if (entered == OFF || handle == NULL)
    {
        return -ENODEV;
    }

    if (!handle->writing)
    {
        violation(disk, "a write to a file opened to be read");
        return -EBADF;
    }

    if (disk->poisoned[handle->at])
    {
        return 0;
    }

    if (entered == FAILS && disk->fail_status == -ENOSPC)
    {
        // The partition is full: no error of the disk's, so the mount keeps none.
        disk->full = handle->at + 1;
        return 0;
    }

    // What the pieces before the one that failed put in the file.
    u32 last = length % PIECE != 0 ? length % PIECE : PIECE;
    u32 answered = entered == FAILS || entered == FAILS_DONE ? length - last : length;
    length = entered == FAILS ? answered : length;
    struct part *part = &disk->parts[handle->part];
    struct node *node = &part->nodes[find_node(part, handle->path)];
    write_over_loose(part, node->id, from, length);
    if (disk->short_write != 0 && length > (u32)disk->short_write)
    {
        length = (u32)disk->short_write;
        answered = length;
        disk->full = handle->at + 1;
    }

    node->data = realloc(node->data, handle->offset + length + 1);
    memcpy(node->data + handle->offset, from, length);
    handle->offset += length;
    node->size = handle->offset;
    node->dirty = 1;
    node->lost |= entered == LIES;
    disk->bytes_written += length;
    if (entered == FAILS || entered == FAILS_DONE)
    {
        poison(disk, handle->at);
    }

    return (int)answered;
}

static int io_close(void *context, int number)
{
    struct disk *disk = context;
    struct handle *handle = handle_of(disk, number);
    enum entered entered = enter(disk, "close", handle != NULL ? handle->path : "");
    if (handle != NULL)
    {
        handle->open = 0;
    }

    return entered == OFF ? -ENODEV : entered != GO ? error_of(disk) : 0;
}

static int io_set_time(void *context, int at, const char *path, const u8 time[8])
{
    struct disk *disk = context;
    enum entered entered = enter(disk, "set_time", path);
    if (entered == OFF)
    {
        return -ENODEV;
    }

    struct part *part = at_mount(disk, at);
    int status = part == NULL ? -ENODEV : may_change(disk, at);
    if (status < 0 || entered != GO)
    {
        return status < 0 ? status : error_of(disk);
    }

    int node = find_node(part, path);
    if (node < 0)
    {
        return -ENOENT;
    }

    memcpy(part->nodes[node].time, time, 8);
    return 0;
}

static int io_pieces(void *context, int at, const char *path)
{
    struct disk *disk = context;
    enum entered entered = enter(disk, "pieces", path);
    if (entered == OFF)
    {
        return -ENODEV;
    }

    struct part *part = at_mount(disk, at);
    if (part == NULL || disk->poisoned[at] || entered != GO)
    {
        return part == NULL ? -ENODEV : disk->poisoned[at] ? disk->poisoned[at] : poison(disk, at);
    }

    if (at != 1 || strncmp(path, "VMC/", 4) != 0 || strcmp(path + strlen(path) - 4, ".bin") != 0)
    {
        violation(disk, "the pieces of something else than a card's copy");
    }

    int node = find_node(part, path);
    return node < 0 ? -ENOENT : part->nodes[node].pieces;
}

static int io_room(void *context, int at, u32 *zone_bytes, u32 *free_zones)
{
    struct disk *disk = context;
    enum entered entered = enter(disk, "room", "");
    if (entered == OFF)
    {
        return -ENODEV;
    }

    struct part *part = at_mount(disk, at);
    if (part == NULL || entered != GO)
    {
        return error_of(disk);
    }

    *zone_bytes = disk->no_zone ? 0 : 8192;
    *free_zones = disk->free_zones + (at == 0 ? disk->freed : 0);
    // What a rename that broke off set free, though a name still stands for it.
    for (int i = 0; i < part->count; i++)
    {
        *free_zones += part->nodes[i].loose ? 2 : 0;
    }

    *free_zones = disk->full == at + 1 ? 0 : *free_zones;

    return 0;
}

static int io_rename(void *context, int at, const char *from, const char *to)
{
    struct disk *disk = context;
    enum entered entered = enter(disk, "rename", to);
    if (entered == OFF)
    {
        return -ENODEV;
    }

    struct part *part = at_mount(disk, at);
    int status = part == NULL ? -ENODEV : may_change(disk, at);
    if (status < 0 || disk->poisoned[at])
    {
        return status < 0 ? status : disk->poisoned[at];
    }

    if (entered == FAILS)
    {
        return poison(disk, at);
    }

    int node = find_node(part, from);
    if (node < 0)
    {
        return -ENOENT;
    }

    if (entered == LIES)
    {
        return 0;
    }

    if (entered == HALF)
    {
        int over = find_node(part, to);
        if (over >= 0)
        {
            part->nodes[over].loose = 1;
        }

        return poison(disk, at);
    }

    if (folder_size(disk, part, "OPL") > 1024)
    {
        violation(disk, "a rename in a folder of two blocks");
    }

    if (part->nodes[node].dirty)
    {
        violation(disk, "a rename of a file that isn't on the disk yet");
    }

    if (strcmp(to, OPLMOVE_SETTING) == 0)
    {
        // The switch: what it names must be whole on the disk by now.
        char name[OPLREC_NAME_BYTES] = "";
        config_opl_partition((const char *)part->nodes[node].data, part->nodes[node].size, name, sizeof(name));
        const struct part *next = find_part(disk, name);
        for (int i = 0; next != NULL && i < next->count; i++)
        {
            if (next->nodes[i].dirty)
            {
                violation(disk, "the switch came before the copy was on the disk");
                break;
            }
        }

        if (disk->mounted[1])
        {
            violation(disk, "the switch came with the new partition mounted");
        }
    }

    // As pfsFioRename: the old name's file goes, the new one takes its place, in one change of the disk.
    int old = find_node(part, to);
    if (old >= 0)
    {
        disk->freed += 2;
        free_node(part, old);
        node = find_node(part, from);
    }

    free(part->nodes[node].path);
    part->nodes[node].path = strdup(to);
    part->nodes[node].hash = hash_of(to);
    disk->moved = 1;
    if (strcmp(to, OPLMOVE_SETTING) == 0)
    {
        disk->stale = 1;
        if (disk->after_switch != NULL)
        {
            disk->after_switch(disk);
            return 0;
        }
    }

    return entered == FAILS_DONE ? poison(disk, at) : 0;
}

static int io_remove_file(void *context, int at, const char *path)
{
    struct disk *disk = context;
    enum entered entered = enter(disk, "remove_file", path);
    if (entered == OFF)
    {
        return -ENODEV;
    }

    struct part *part = at_mount(disk, at);
    int status = part == NULL ? -ENODEV : may_change(disk, at);
    if (status < 0 || disk->poisoned[at])
    {
        return status < 0 ? status : disk->poisoned[at];
    }

    if (strcmp(path, OPLMOVE_SETTING) == 0)
    {
        violation(disk, "conf_hdd.cfg was removed");
    }

    int node = find_node(part, path);
    if (node >= 0 && entered != FAILS && entered != LIES)
    {
        free_node(part, node);
    }

    return entered == FAILS || entered == FAILS_DONE ? poison(disk, at) : node < 0 ? -ENOENT : 0;
}

static int io_settle_disk(void *context)
{
    struct disk *disk = context;
    enum entered entered = enter(disk, "settle_disk", "");
    if (entered == OFF)
    {
        return -ENODEV;
    }

    if (entered == GO)
    {
        disk->moved = 0;
        for (int i = 0; i < PARTS; i++)
        {
            for (int j = 0; j < disk->parts[i].count; j++)
            {
                disk->parts[i].nodes[j].dirty = 0;
            }
        }
    }

    return entered != GO ? error_of(disk) : 0;
}

static int io_make_partition(void *context, const char *name, u32 mib)
{
    struct disk *disk = context;
    enum entered entered = enter(disk, "make_partition", name);
    if (entered == OFF)
    {
        return -ENODEV;
    }

    disk->changes++;
    if (disk->mounted[0] || disk->mounted[1])
    {
        violation(disk, "a partition made with another mounted");
    }

    if (!disk->any_size)
    {
        expect("the size made", mib, 1024);
    }

    if (find_part(disk, name) != NULL)
    {
        return -EEXIST;
    }

    disk->stale = 1;
    int cut = disk->cut == disk->calls;
    int fails = disk->make_fails || entered == FAILS;
    int leaves = cut || fails ? disk->make_leaves : 2;
    if (disk->at_make != NULL)
    {
        disk->at_make(disk);
    }

    if (cut && disk->make_leaves == 0)
    {
        leaves = 2;
    }

    if (leaves > 0)
    {
        struct part *part = add_part(disk, name);
        part->opens = leaves > 1;
        if (leaves == 3)
        {
            put_file(part, "somebody's.txt", 100);
        }
    }

    return fails || entered == FAILS_DONE ? error_of(disk) : 0;
}

static int io_remove_partition(void *context, const char *name)
{
    struct disk *disk = context;
    enum entered entered = enter(disk, "remove_partition", name);
    if (entered == OFF)
    {
        return -ENODEV;
    }

    disk->changes++;
    if (disk->mounted[0] || disk->mounted[1])
    {
        violation(disk, "a partition removed with one mounted");
    }

    struct part *part = find_part(disk, name);
    if (part == NULL)
    {
        return -ENOENT;
    }

    disk->stale = 1;
    if (disk->after_removal != NULL)
    {
        disk->after_removal(disk);
    }

    if (entered != FAILS && entered != LIES)
    {
        empty_part(part);
    }

    return entered == GO || entered == LIES ? 0 : error_of(disk);
}

static int io_listed(void *context, const char *name)
{
    struct disk *disk = context;
    enum entered entered = enter(disk, "listed", name);
    return entered == OFF ? -ENODEV : entered != GO ? error_of(disk) : find_part(disk, name) != NULL && !(disk->hidden && strcmp(name, "__common") == 0);
}

static int io_forget(void *context)
{
    ((struct disk *)context)->stale = 0;
    return enter(context, "forget", "") == GO ? 0 : -EIO;
}

static int io_waits(void *context)
{
    return ((struct disk *)context)->waits;
}

static struct oplmove_io io_of(struct disk *disk)
{
    struct oplmove_io io = {
        disk,     io_mount, io_unmount, io_first,    io_next,   io_shut, io_make_folder,
        io_open,  io_read,  io_write,   io_place,    io_close,  io_set_time, io_pieces, io_room,
        io_rename, io_remove_file, io_settle_disk, io_make_partition, io_remove_partition, io_listed, io_forget, io_waits};
    return io;
}

static void fault_on(struct disk *on, const char *call, const char *path, int nth, enum fault fault)
{
    on->fail_call = call;
    on->fail_path = path;
    on->fail_nth = nth;
    on->fault = fault;
    on->hits = 0;
}

// --- The PS2s the tests begin with ---

#define ID "0123456789abcdef"
#define ID2 "fedcba9876543210"
#define CONF "# Loadout's test\r\nhdd_partition=+OPL\r\nother=1\r\n"

static void fill_small(struct part *part)
{
    put(part, "ART", OPLMOVE_FOLDER, NULL, 0);
    put_file(part, "ART/SLUS_200.01_COV.png", 700);
    put(part, "VMC", OPLMOVE_FOLDER, NULL, 0);
    put_file(part, "OPNPS2LD.ELF", 3000);
    put_file(part, "VMC/SLUS_200.01_0.bin", OPLMOVE_CHUNK + 1);
    put(part, "APPS", OPLMOVE_FOLDER, NULL, 0);
    put(part, "APPS/Loadout-Bay", OPLMOVE_FOLDER, NULL, 0);
    put_file(part, "APPS/Loadout-Bay/loadout-bay.elf", 900);
    put_file(part, "empty", 0);
}

static void begin_disk(struct disk *disk)
{
    free_disk(disk);
    disk->cut = -1;
    disk->free_zones = 100000;
    struct part *common = add_part(disk, "__common");
    put(common, "OPL", OPLMOVE_FOLDER, NULL, 0);
    put_text(disk, "__common", OPLMOVE_SETTING, CONF);
    fill_small(add_part(disk, "+OPL"));
    put_file(add_part(disk, "+MEDIA"), "a.txt", 10);
}

static struct oplrec job_of(const char *id, const char *from, const char *to)
{
    struct oplrec record;
    memset(&record, 0, sizeof(record));
    strcpy(record.id, id);
    strcpy(record.from, from);
    strcpy(record.to, to);
    record.mib = 1024;
    strcpy(record.date, "2027-01-04");
    return record;
}

// The partition OPL finds, as it reads the disk itself.
static const char *opl_uses(struct disk *disk)
{
    static char name[OPLREC_NAME_BYTES];
    struct part *common = find_part(disk, "__common");
    int node = common != NULL ? find_node(common, OPLMOVE_SETTING) : -1;
    strcpy(name, "+OPL");
    if (node >= 0
        && config_opl_partition((const char *)common->nodes[node].data, common->nodes[node].size, name, sizeof(name)) != 0)
    {
        strcpy(name, "?");
    }

    return name;
}

#endif
