// PATH_BROWSE (40) and PATH_CLASSES (41), new in 0.12.0-dev.257 (docs/bay-protocol.md): a folder's listing as PS2 Setup's
// Files tab shows it, each entry with the class the guard gives a change to it and its reason, and the class a new file or
// folder made there would get; and the classes a copy's items would get, settled in one request before anything is sent.
// They only read, and judge through paths.c's classes (paths_write_class, paths_delete_class, paths_classify). PLACE_SPACE
// (42), new in 0.12.0-dev.265: a place's free room, the USB stick's counted by its driver (paths_stick_count).
//
// The reply's page, the entries and the reasons' table, and PLACE_SPACE's request and reply, are pure C, tested on the PC
// (`make -C ps2 test`).

#ifndef LOADOUT_BROWSE_H
#define LOADOUT_BROWSE_H

#include "guard.h"
#include "parts.h"
#include "paths.h"

#include <stddef.h>
#include <tamtypes.h>

// PATH_BROWSE's own field after the path's: the number of the first entry to send.
#define BROWSE_FIELDS 4
// A reply's bytes at most, its header and table included, and its entries at most.
#define BROWSE_REPLY_MAX (64 * 1024)
#define BROWSE_PAGE 512
// The reasons a reply's table holds at most, each PATHS_REASON_BYTES (GUARD_REASON_MAX) bytes, NUL-padded: index 1 is the
// first; 0 is none (Free).
#define BROWSE_REASONS 15
// PATH_BROWSE's reply header: u32 total, u32 count, u32 names left out; u8 class and u8 reason index of a new file, the same
// of a new folder; u32 reasons in the table; then on the USB stick its mark (paths_mark: u32 clusters, u32 bytes in a
// cluster, u32 serial; all 0 off the stick), since 0.12.0-dev.265. The table follows, then the entries.
#define BROWSE_HEADER_BYTES 32
// An entry: u32 flags, u32 size (0xFFFFFFFF from 4 GiB), u32 modified (as PATH_LIST's), u16 the length of its escaped name,
// the name, padded to 4 bytes.
#define BROWSE_ENTRY_FIXED 14
#define BROWSE_FLAG_FOLDER 0x1u
#define BROWSE_CLASS_SHIFT 1 // bits 1 and 2: the class a change to it gets (0 Free, 1 Confirm, 2 Never)
#define BROWSE_FLAG_KEEPS_BAK 0x8u // a delete keeps the file as <name>.bak (Confirm by itself)
#define BROWSE_REASON_SHIFT 8 // bits 8 to 15: its reason's index in the table
#define BROWSE_MODE_SHIFT 16 // bits 16 to 31: a memory card entry's mode, as PATH_LIST's
// PATH_CLASSES' reply: u32 count, u32 reasons, the table, then a u32 for each path answered, in order (class in the low
// byte, reason index in the next).
#define BROWSE_CLASSES_HEADER_BYTES 8

// The next entry of the folder a page lists, through context: 1 with its name (its bytes), whether it is a folder, its size
// and when it was last changed (PATH_LIST's seconds); 0 past the last; or a negative errno, which ends the page with it, as
// a listing that fails part-way is never the folder's end.
typedef int (*browse_next)(void *context, char *name, size_t name_size, int *is_folder, u64 *size, u32 *modified);

// A PATH_BROWSE reply as it is made. Big: one lives in static memory, as on the PS2.
struct browse_page
{
    const struct guard_setup *setup;
    struct guard_path folder;
    char text[GUARD_PATH_MAX + 1]; // the folder's path with its names' bytes (guard_format), without a root's last '/'
    u8 *out;
    u32 room;
    u32 first;
    u32 total;    // the entries a path can name
    u32 count;    // those in this reply
    u32 left_out; // names a path can't carry, or paths over 255 bytes once escaped: not in the total
    u32 used;     // the entries' bytes so far
    int full;     // the reply had no room for the next entry, or its table for its reason: no more are written
    u8 new_file[2];   // the class and reason index of a new file here, then of a new folder
    u8 new_folder[2];
    u32 reasons;
    char table[BROWSE_REASONS][GUARD_REASON_MAX];
    struct paths_mark stick; // on the USB stick its mark as it was read for this reply, else all 0
};

// Starts PATH_BROWSE's reply for the folder path (paths_parse, as spelled for the command) from its first-th entry, in out
// of room bytes (at most BROWSE_REPLY_MAX): the class a new file there would get (paths_write_class) and a new folder
// (GUARD_MKDIR), each judged as a name no rule names, with their reasons first in the table; a folder whose path leaves no
// room for a name, where nothing can be made, gets Never for both. 0, or -ENAMETOOLONG.
int browse_start(struct browse_page *page, const struct guard_setup *setup, const struct guard_path *folder, u32 first,
                 u8 *out, u32 room);

// Lists the folder through next (browse_add for each entry; "." and ".." left out). 0, or next's error.
int browse_fill(struct browse_page *page, browse_next next, void *context);

// One entry of the folder: a name the PATH commands can't name (paths_nameable) counts as left out; any other counts in the
// total, and from the first-th on is written, with the class a change to it gets (the strictest of replacing, deleting and
// renaming it, a file found as a file, a folder's contents not walked, a folder on a memory card not renamed there) and its
// reason, and for a file whether a delete keeps it as .bak, until the reply has no room for it or its table for its reason.
void browse_add(struct browse_page *page, const char *name, int is_folder, u64 size, u32 modified);

// Gives the written entry named name (its bytes) its memory card mode, in the upper 16 bits of its flags.
void browse_set_mode(struct browse_page *page, const char *name, u32 mode);

// Ends the reply: the header (with page->stick), the table and the entries after it. Its length.
u32 browse_end(struct browse_page *page);

// --- PLACE_SPACE (42), new in 0.12.0-dev.265 ---

// PLACE_SPACE's reply: u64 total bytes (0 when not known, as on a memory card), u64 free bytes, u32 the unit room is
// counted in (a PFS zone, a card's 1 KiB cluster, the stick's cluster; 0 for a partition that doesn't mount), u32 flags,
// u32 the stick's serial (0 elsewhere), u32 0.
#define BROWSE_PLACE_REPLY_BYTES 32
#define BROWSE_PLACE_OPENS 0x1u // the place can be opened: a partition PFS mounts, and every stick and card answered

// A place's room as PLACE_SPACE answers it.
struct browse_room
{
    u64 total;
    u64 free;
    u32 unit;
    u32 flags;
    u32 serial;
};

// A PLACE_SPACE request: exactly the flags word, which must be 0, and the path field, naming a place's root: the USB
// stick's (mass0:/), a memory card's (mc0:/, mc1:/) or a partition's (hdd0:<partition>), as paths_parse takes them. 0 with
// the root in *root, or -EINVAL for any other request or path.
int browse_place_request(const u8 *payload, u32 length, struct guard_path *root);

// The USB stick's room from its mark and its free clusters: its clusters and its free ones times the bytes in a cluster,
// the cluster as its unit, its serial, and it opens.
void browse_stick_room(const struct paths_mark *mark, u32 free_clusters, struct browse_room *room);

// A memory card's room from its free KB (mcGetInfo's): no total, as the BIOS's MCSERV doesn't tell it, the free bytes,
// 1 KiB clusters, and it opens.
void browse_card_room(u32 free_kb, struct browse_room *room);

// A partition's room: its total bytes by the disk's partition table; when PFS mounted it, its free zones times the bytes in
// a zone, the zone as its unit, and it opens; else nothing free, no unit, and it doesn't open.
void browse_partition_room(u64 total, int mounted, u32 zone_bytes, u32 free_zones, struct browse_room *room);

// A partition's total bytes by the partition list: its main part's sectors and its sub-partitions', 512 bytes each, the
// list read to its end. The partition itself isn't opened, which the PS2's own system partitions (__mbr, __system and the
// like) refuse without their password. 0 with *total, -ENOENT where no main partition has exactly that name, or the
// list's error.
int browse_partition_total(struct parts_list *list, const char *partition, u64 *total);

// What PLACE_SPACE asks about a partition beside the partition list (browse_partition_place): a mount of the partition,
// read-only (OPL's as the file commands mount it), 0 or the driver's negative errno; and the mounted partition's bytes in
// a zone and free zones, 0 or a negative errno.
struct browse_partition_calls
{
    int (*mount)(void *context);
    int (*zones)(void *context, u32 *zone_bytes, u32 *free_zones);
};

// PLACE_SPACE's room of a partition (browse_partition_room): its total by the partition list, open at its start
// (browse_partition_total), read whole first; then the partition is mounted for its free zones. One that doesn't mount,
// whatever its driver answers (no PFS, a broken one, one of the PS2's own system partitions), answers 0 with its total and
// BROWSE_PLACE_OPENS clear. 0 with *room, or the list's error (-ENOENT for no such partition; nothing is mounted then) or
// the zones'.
int browse_partition_place(struct parts_list *list, const struct browse_partition_calls *calls, void *context,
                           const char *partition, struct browse_room *room);

// PLACE_SPACE's reply (BROWSE_PLACE_REPLY_BYTES) into out.
void browse_place_reply(const struct browse_room *room, u8 *out);

// PATH_CLASSES' reply in out (room bytes, at most BROWSE_REPLY_MAX) for the folder whose wire text is folder and the
// request's paths under it at list (length bytes): each relative, escaped, ending in a NUL, a folder's in '/' too. A file
// is judged as a PATH_WRITE of it (paths_write_class: with its .part and .bak), a folder as a PATH_MKDIR. Every path is
// checked first: one that isn't one (empty, past 255 bytes with the folder, or a name the command would refuse, a file's
// over PATHS_WRITE_NAME_MAX bytes off a memory card among them), or a list that doesn't end in a NUL, is -EINVAL for the
// request. A name that is a launcher's settings file's only in another case, where the place tells cases apart, is Never, as
// its write is refused (paths_make_refused). The paths are answered in order until the reply has no room or its table no
// index for the next one's reason; the count says how many, and Loadout asks again for the rest. 0 with *out_length, or
// -EINVAL.
int browse_classes(const struct guard_setup *setup, const char *folder, const u8 *list, u32 length, u8 *out, u32 room,
                   u32 *out_length);

// --- On the console ---

// PATH_BROWSE: up to BROWSE_PAGE entries of the folder at path from the first-th on (browse_start), into out, its length in
// *out_length. -ENOTDIR for a file, -ENOENT for nothing there; a listing that fails part-way is that failure. On the USB
// stick its mark goes into the header, read with nothing counted (paths_stick_read); its look's error is the reply's.
int browse_list(const char *path, u32 first, u8 *out, u32 *out_length);

// PLACE_SPACE of the request at payload (browse_place_request), its reply into out: the device and the setup found as for a
// PATH command that reads (-EBUSY while an install is open, -ENODEV without the device). The stick's free clusters are
// counted by its driver in steps (paths_stick_room), which may take a minute or two the first time on a big FAT32 stick
// with no count of its own, each step only while gone (asked with context) says Loadout still waits: once it has left,
// the count stops (its reply -EIO, which nobody reads) and the next ask goes on from there. A card's free room is
// mcGetInfo's; a partition's total is the partition list's, and it is mounted read-only, as PATH_BROWSE mounts it, for its
// free zones, and one that doesn't mount answers 0 with its total, BROWSE_PLACE_OPENS clear (browse_partition_place).
// Nothing is changed.
int browse_place_space(const u8 *payload, u32 length, u8 *out, u32 *out_length, paths_gone_call gone, void *context);

// PATH_CLASSES for the folder at path and the paths at list (browse_classes): the device and the setup are found as for a
// PATH command.
int browse_classes_of(const char *path, const u8 *list, u32 length, u8 *out, u32 *out_length);

#endif
