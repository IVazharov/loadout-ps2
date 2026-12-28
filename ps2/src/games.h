// Reads the HDLoader game partitions on the hard disk. Nothing is written here:
// partitions are opened read-only, and the header is passed on as it is.

#ifndef LOADOUT_GAMES_H
#define LOADOUT_GAMES_H

#include "parts.h"

#include <stddef.h>
#include <tamtypes.h>

// An entry is the partition name, NUL-padded, then the game's 1024-byte HDLoader header.
#define GAMES_NAME_BYTES 40
#define GAMES_HEADER_BYTES 1024
#define GAMES_ENTRY_BYTES (GAMES_NAME_BYTES + GAMES_HEADER_BYTES)
// The last byte of the name field holds flags; a name is at most 32 bytes.
#define GAMES_ENTRY_FLAGS 39
// The header could not be read, so the zeros sent in its place say nothing.
#define GAMES_FLAG_UNREADABLE 0x1

// Fills up to max entries, starting with game number first in the disk's
// partition order. Sets the total number of games and the number of entries
// written. A header that cannot be read is sent as zeros, with
// GAMES_FLAG_UNREADABLE set. Returns 0 or a negative errno.
int games_list(u32 first, u32 max, u8 *out, u32 *total, u32 *count);

// A game's header, GAMES_HEADER_BYTES, read into out: 0 or a negative errno.
typedef int (*games_header)(void *context, const char *name, u8 *out);

// games_list's page, from the disk's partition list: as games_list says. A partition without a name is no game a command
// could name, and is passed over. A game whose name the disk's driver would read as another partition's
// (guard_partition_exact: a space before it, or a ',') is listed as one whose header can't be read, and no header is asked
// for. An error in the middle of the list is the page's status, never the list's end, which would tell Loadout of fewer
// games than the disk holds (before 0.12.0-dev.257 it was). Pure C, tested on the PC.
int games_page(struct parts_list *list, games_header header, void *context, u32 first, u32 max, u8 *out, u32 *total,
               u32 *count);

// Whether the disk's list has a game partition of exactly this name: 0, -ENOENT when it hasn't, the list's error, or
// -EINVAL, with nothing read, for a name the disk's driver would read as another partition's (guard_partition_exact), so
// that hdd0:<name> always opens the partition found. Pure C, tested on the PC.
int games_find_name(struct parts_list *list, const char *name);

// games_check_new's answer from the disk's list, and games_find's. Pure C, tested on the PC.
int games_check_list(struct parts_list *list, const char *name, const char *disc_id);
int games_of_disc(struct parts_list *list, const char *disc_id, char names[][PARTS_NAME_BYTES], int max);

// Whether a game partition has this name (games_find_name), for a command that opens it whether its header can be read or
// not. 0 or a negative errno.
int games_there(const char *name);

// Fills one entry for the game partition with this name. Returns 0, -ENOENT
// when no game partition has that name, -EINVAL for a name games_find_name
// refuses, or another negative errno.
int games_read(const char *name, u8 *out);

// Checks that a new game can take this partition name: no partition has the
// name, and no game partition belongs to the same disc ID, whole or not.
// Returns 0, -EEXIST, or another negative errno.
int games_check_new(const char *name, const char *disc_id);

// Copies the names of up to max game partitions of this disc ID, whole or not,
// but those games_find_name refuses. Returns how many were copied, or a negative errno.
int games_find(const char *disc_id, char names[][PARTS_NAME_BYTES], int max);

#endif
