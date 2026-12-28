// The hard disk's partitions: PART_LIST (43), new in 0.12.0-dev.274, and PART_MAKE (44) and PART_REMOVE (45), new in
// 0.12.0-dev.276, and PART_REPAIR (46), new in 0.12.0-dev.280 (docs/bay-protocol.md): the one reader of the
// driver's list (parts_next), the map of what no partition holds (parts_map), where the driver would put a new partition of
// one piece (parts_fit), and the free room FREE_SPACE, the PS2's screen and PART_LIST tell from that map (parts_room,
// parts_free). Only parts_make, parts_remove and parts_repair change anything.
//
// Sizes and places are in 512-byte sectors unless a name says MiB. All but the console's part is pure C, tested on the PC
// (`make -C ps2 test`).

#ifndef LOADOUT_PARTS_H
#define LOADOUT_PARTS_H

#include "guard.h"
#include "loadout-hdd.h"

#include <stddef.h>
#include <tamtypes.h>

// The longest partition name, and its NUL.
#define PARTS_NAME_BYTES 33
// The smallest partition the driver makes, 128 MiB, and the sectors in a MiB.
#define PARTS_SMALLEST 0x40000ull
#define PARTS_MIB_SECTORS 2048u
// The partition types the driver tells apart here: none (a gap, listed as __empty), one prepared for files (PFS), a game.
#define PARTS_TYPE_EMPTY 0x0000u
#define PARTS_TYPE_FILES 0x0100u
#define PARTS_TYPE_GAME 0x1337u

// --- The list ---

// One partition of the disk's list, main or sub, or a gap between two. A sub-partition comes under its main partition's
// name. pieces and whole are a main partition's alone (0 for a sub-partition), as its own header counts them: itself and
// its sub-partitions, wherever they are on the disk, and their sectors.
struct parts_entry
{
    char name[PARTS_NAME_BYTES]; // empty for a partition without a name
    int sub;
    u32 type;
    u32 sectors;
    u32 start; // its first sector, 0 when the listing doesn't tell it
    u32 hole;  // the sectors before it that no entry holds, by start (parts_next): the driver gives them to no partition
    u32 pieces;
    u64 whole;
};

// One read of the driver's listing of hdd0: (fileXioDread) into *entry, which is all 0 before it: the length of the
// partition's name, 0 for a partition whose name is empty, 0 with *entry left as it is past the list's end, or a negative
// errno. The console's is in parts.c, the tests' reads a list in memory.
typedef int (*parts_dread)(void *context, struct parts_entry *entry);

// The disk's list as it is read, from __mbr at sector 0 through every partition, sub-partition and gap in disk order. There
// is nothing between them but a hole that a repair (PART_REPAIR) or another tool left.
struct parts_list
{
    parts_dread dread;
    void *context;
    u64 sectors; // where the entries read so far end
    int dir;     // the console's: the open listing, or negative
};

// The list's next entry: 1 with *entry, 0 past the end, or a negative errno, which is never the end. A partition without a
// name reads as 0 as the end does; its size tells it apart, so it is an entry as any other. Each entry is progress for the
// watchdog (upgrade_progress), so a list that goes round, longer than the driver's 32-bit sectors, is -EIO instead of read
// for ever.
int parts_next(struct parts_list *list, struct parts_entry *entry);

// What the driver's listing tells of an entry beyond its name, type, size and attributes: private_0 to private_5.
#define PARTS_MORE 6

// Fills *entry, all 0 before it, from what one read of the driver's listing gave, for a parts_dread.
void parts_entry_from(struct parts_entry *entry, const char *name, u32 type, u32 sectors, u32 attributes,
                      const u32 more[PARTS_MORE]);

// Reads the whole list into the room a limit leaves (jail.h), a hole before an entry being part of the way to the list's end:
// jail_walk on the console. 0, or the list's error.
struct jail_room;
int parts_jail_room(struct parts_list *list, unsigned long long limit, struct jail_room *room);

// Whether an entry is a game: a main partition of HDLoader's type. Its sub-partitions have the type too.
int parts_is_game(const struct parts_entry *entry);

// --- What no partition holds ---

// What the driver knows of a list as it looks for a place for a new partition (hddAddPartitionHere).
struct parts_map
{
    unsigned long long end;          // where the list ends
    unsigned long long unused;       // the sectors in gaps, those within the limit
    unsigned long long empty_at[32]; // the first gap of 2^i sectors, in disk order, 0 for none
};

void parts_map_start(struct parts_map *map);

// The list's next entry, after the ones before it: its length, and whether it is a gap (PARTS_TYPE_EMPTY). limit is where
// new partitions must end (setup_apa_limit), 0 for anywhere: of a gap past it only what lies before it is unused.
void parts_map_add(struct parts_map *map, unsigned long long limit, unsigned long long length, int empty);

// The same for an entry parts_next read, the hole before it included.
void parts_map_entry(struct parts_map *map, unsigned long long limit, const struct parts_entry *entry);

// Reads the whole list into map. 0, or the list's error.
int parts_map_list(struct parts_list *list, unsigned long long limit, struct parts_map *map);

// Where the driver would put a new partition of size sectors in one piece on a disk of disk sectors: at the start of the
// first gap of the smallest length that holds it, else after the list's end, on a multiple of its size (jail_append). The
// driver takes that place, whatever is free elsewhere, so it is checked against the limit and not another one looked for.
// 0 with *start; -EINVAL for a size the driver doesn't make (not a power of two, under PARTS_SMALLEST, over max_piece,
// HDIOC_MAXSECTOR); -ENOSPC when no gap holds it and the disk ends before it would, or the list doesn't end on a multiple
// of PARTS_SMALLEST, where the driver adds nothing; -EFBIG when it would end past limit.
int parts_fit(const struct parts_map *map, unsigned long long disk, unsigned long long limit,
              unsigned long long max_piece, unsigned long long size, unsigned long long *start);

// The sectors no partition holds, in gaps and after the list's end, within the limit, map made with that limit: what
// PART_LIST tells as free. After a list that doesn't end on a multiple of PARTS_SMALLEST the driver adds nothing, so there
// only the gaps count.
unsigned long long parts_free(const struct parts_map *map, unsigned long long disk, unsigned long long limit);

// The free room FREE_SPACE and the PS2's screen tell: parts_free on a disk without a limit; with one, only what is between
// the list's end and the limit, as an install there counts on nothing else (jail_check_room).
unsigned long long parts_room(const struct parts_map *map, unsigned long long disk, unsigned long long limit);

// --- PART_LIST ---

// The reply's bytes at most.
#define PARTS_REPLY_MAX (64 * 1024)

// Why no partition is made while limit_known is 0, beside parts_make's -EFBIG: a job on OPL's partition tells it, PART_MAKE has
// no payload for it.
#define PARTS_NO_LIMIT_REASON "Loadout couldn't read where new partitions are safe on this hard disk, so it makes none."

// What PART_LIST tells of the disk besides its list.
struct parts_disk
{
    unsigned long long disk;      // its sectors
    unsigned long long limit;     // where new partitions must end, 0 for anywhere
    int limit_known;              // 0 when no place is known to be safe for a new partition (setup_apa_limit's errors)
    int apa_jail;                 // an APA-Jail disk, where Loadout makes no partition
    unsigned long long max_piece; // HDIOC_MAXSECTOR
};

// PART_LIST's text into out (size bytes, no NUL at its end), one key=value line each, from the list, read to its end:
// disk=, free= (parts_free; 0 when the limit isn't known), limit=, apa_jail=0|1, max_piece= (all sectors), fits= (the sizes
// of 128 to 32768 MiB that fit in one piece now, in MiB, comma-separated; none on an APA-Jail disk or when the limit isn't
// known), games= (the games LIST_GAMES lists), then for each main partition but the games, the gaps and __mbr, in disk
// order, part=<name>|files or other|<MiB, all its pieces>|<pieces>|<may change>|<may remove>|<reason's number>. The name is
// in the wire form (paths_escape), empty for a partition without one. It may change (1) when the PATH commands can name it
// and the guard lets a new file at its top be made, asked first or not. May remove is 1 for one PART_REMOVE takes once the
// user said yes (guard_classify_partition), else 0. Each of the guard's reasons is told once, as reason=<text> before the
// first part= line it is for; they are numbered from 1 in the order they come, and a partition that may go has 0.
// 0 with *length, the list's error, or -ENOSPC when out has no room for the partitions' lines and 256 bytes more, never a
// list cut short.
int parts_text(struct parts_list *list, const struct parts_disk *disk, const struct guard_setup *setup, char *out,
               size_t size, size_t *length);

// --- PART_MAKE and PART_REMOVE ---

// The only flag: the user said yes. Any other is refused.
#define PARTS_FLAG_CONFIRMED 0x1u
// A name in a request: its bytes as they are, NUL-padded.
#define PARTS_NAME_FIELD 36
// PART_MAKE: the flags, the size in MiB, the name. PART_REMOVE: the flags, the name.
#define PARTS_MAKE_BYTES (8 + PARTS_NAME_FIELD)
#define PARTS_REMOVE_BYTES (4 + PARTS_NAME_FIELD)

// The name in a request's field, or NULL without a NUL in it or with other bytes after the first one.
const char *parts_name_field(const u8 *field);

// The hard disk's driver as parts_make, parts_remove and parts_repair ask it, each with context; the tests' is in memory.
// Each answers 0 or a negative errno, create the open partition.
struct parts_driver
{
    void *context;
    int (*open)(void *context, struct parts_list *list); // the disk's list, from its start
    void (*close)(void *context, struct parts_list *list);
    void (*begin)(void *context);                        // before the first change: unmounts, and forgets the setup
    // makes "hdd0:<name>,,,<size>,PFS" and opens it; -EEXIST for a name there is
    int (*create)(void *context, const char *path);
    int (*placed)(void *context, int fd, unsigned long long limit); // jail_check_partition
    void (*shut)(void *context, int fd);
    int (*format)(void *context, const char *path); // prepares "hdd0:<name>" for files, as OPL does its own
    int (*remove)(void *context, const char *path); // "hdd0:<name>", with its sub-partitions
    int (*check)(void *context, int repair, struct loadout_hdd_list *found); // LOADOUT_HDD_LIST_CHECK, or _REPAIR
    // 1 for an APA-Jail disk, -EINVAL for one whose mark tells no area, 0 for another (jail_limit)
    int (*jail)(void *context);
    // after a removal by parts_remove that was made: takes the name out of those OPL left (oplmove_forget), or tries to
    void (*removed)(void *context, const char *name);
    // before a removal by parts_remove, or a new partition by parts_make: whether the name must stay as it is until OPL's last
    // change is settled (oplmove_holds). NULL for the change's own new partition.
    int (*held)(void *context, const char *name);
    int (*waits)(void *context); // whether it holds a change of the list that may still be made (LOADOUT_HDD_WAITS)
};

// Makes the partition name of mib MiB, in one piece, prepared for files. In this order: -EINVAL for a flag it doesn't know,
// a name guard_partition_name refuses or a size that isn't one of 128 to 32768 MiB, doubled; -EACCES with the reason on an
// APA-Jail disk; then, by the disk's list read now, its error, -EEXIST for a name the disk has in any case, whatever holds
// it, -EFBIG where no place is known to be safe, and parts_fit's errors; -EBUSY for a name that OPL's last change has, while that
// isn't settled; -ECANCELED with the reason without the confirmed flag. Up to there nothing is changed. The partition is then made, where the driver put it is looked at against the limit,
// and it is formatted; where either fails it is removed again, and the first error is the answer. The driver's own -EACCES
// and -ECANCELED are -EIO. reason has room for GUARD_REASON_MAX bytes, empty but for the two refusals.
int parts_make(const struct parts_driver *driver, const struct parts_disk *disk, u32 flags, u32 mib, const char *name,
               char *reason);

// Removes the partition of exactly this name, byte for byte, with its sub-partitions; setup is a fresh one. In this order:
// -EINVAL for a flag it doesn't know or a name guard_partition_exact refuses; by the disk's list read now, its error, or
// -ENOENT, which is LOADOUT_HDD_CHANGE_HELD while the disk waits with a change, as that may still bring the partition; -EACCES with the reason for one the guard keeps (guard_classify_partition; a game where any partition of the name
// is one); -EBUSY for one that OPL's last change names and that change isn't settled; -ECANCELED with the reason without the
// confirmed flag. Up to there nothing is changed. The driver removes it, and
// the list is read again, as the driver answers 0 for some read errors with the partition still there: -EIO then, or the
// list's error. The driver's own -EACCES (a password), -ECANCELED and -EBUSY (still open) are -EIO. reason as parts_make's.
int parts_remove(const struct parts_driver *driver, const struct guard_setup *setup, u32 flags, const char *name,
                 char *reason);

// Removes the partition a move of OPL's made (oplmove.h), for the job itself and for the settle of one that was cut: they
// know it is theirs. The guard's own rule refuses every removal while one line of a launcher's settings can't be read
// (config_unparsed), which would leave up to 8 GB behind, so this has rules of its own. uses is the partition that
// conf_hdd.cfg names, read right before, NULL where that isn't sure. -EINVAL for a name guard_partition_name refuses;
// -EACCES with the reason while uses is NULL or this very partition, on an APA-Jail disk, for the partition Loadout Bay was
// started from or where that isn't known, and for one a launcher loads a driver or reads its settings from, as far as setup
// knows; else as parts_remove with a yes from the user.
int parts_remove_made(const struct parts_driver *driver, const struct guard_setup *setup, const char *name, const char *uses,
                      char *reason);

// --- PART_REPAIR ---

#define PARTS_REPAIR_BYTES 4
// The reply's bytes at most.
#define PARTS_REPAIR_MAX 1024

// Looks at the disk's partition list, and with the confirmed flag mends one that lost its end or an entry: the driver does
// both (loadout-hdd.h) and touches no list but one loadout_list_repairable tells; on an APA-Jail disk none is repaired.
// -EINVAL for a flag it doesn't know. The list's state isn't an error: 0 with the text in out (size bytes, no NUL at its end),
// key=value lines: list=whole, repairable or broken, as it is now; repaired=0|1, whether this call mended it; games= and
// partitions=, those in the part of the list that can be read; for one that is repairable or was mended now kind=, the
// repair: end (the last entry's link led on, LOADOUT_LIST_REPAIRABLE), last (LOADOUT_LIST_NO_LAST) or gap (LOADOUT_LIST_GAP),
// with games_back= and partitions_back= for a gap, those the repair brings, or brought, back; for one that isn't whole
// reason=, what is wrong with it, and for a repairable one warning=, what the repair may leave out, both
// for the user. After a repair the list is read to its end as every other command reads it: its error, or the driver's, is
// the answer then. -ENOSPC when out has no room.
int parts_repair(const struct parts_driver *driver, u32 flags, char *out, size_t size, size_t *length);

// --- On the console ---

// Opens the disk's partition list for parts_next. 0, or the driver's negative errno. It takes one of the driver's 4 open
// files until parts_close, which may be called again, or on a list that didn't open.
int parts_open(struct parts_list *list);
void parts_close(struct parts_list *list);

// PART_LIST's reply into out (PARTS_REPLY_MAX bytes): the disk and the setup found as for a PATH command that reads (-ENODEV
// without a usable hard disk, -EBUSY while an install is open), then parts_text. Nothing is changed.
int parts_reply(u8 *out, u32 *out_length);

// PART_MAKE and PART_REMOVE by a request's payload (parts_make, parts_remove): -EINVAL for another length or a name field
// that isn't one, then -ENODEV and -EBUSY as parts_reply. PART_REMOVE finds the setup again first. Once either changes
// something the setup is forgotten, so the next command that needs it finds it again.
int parts_make_request(const u8 *request, u32 length, char *reason);
int parts_remove_request(const u8 *request, u32 length, char *reason);

// What parts_make goes by besides the list, with the setup found. 0, or the disk's error.
int parts_facts(struct parts_disk *disk);

// parts_make on the PS2's hard disk with a yes from the user, and parts_remove_made there. disk is parts_facts' from before: the
// setup isn't looked for.
int parts_make_named(const struct parts_disk *disk, const char *name, u32 mib, char *reason);

// The same without the yes: 0 where it would begin to make the partition, else its refusal. Nothing is changed.
int parts_fits_named(const struct parts_disk *disk, const char *name, u32 mib, char *reason);
int parts_remove_named(const char *name, const char *uses, char *reason);

// PART_REPAIR by a request's payload (parts_repair), its text into out (PARTS_REPLY_MAX bytes): -EINVAL for another length,
// then -ENODEV without a usable hard disk and -EBUSY while an install is open. The setup isn't looked for: finding it reads
// the very list that may be broken.
int parts_repair_request(const u8 *request, u32 length, u8 *out, u32 *out_length);

#endif
