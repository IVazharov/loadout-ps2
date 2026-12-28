// The parts of paths.c that browse.c (PATH_BROWSE, PATH_CLASSES), parts.c (PART_LIST) and upgrade.c (ELF_SAVE's files) use
// too. Not for the commands' callers: control.c uses paths.h, browse.h and parts.h.

#ifndef LOADOUT_PATHS_INTERNAL_H
#define LOADOUT_PATHS_INTERNAL_H

#include "paths.h"

#include <stddef.h>

// --- Pure C ---

// The wire form of text, a path with its names' bytes (guard_format), into out of size bytes: the device as it is, each
// byte of a name but letters, digits, space and _ . - + ( ) as %XX with upper-case hex, as Loadout sends it. 0, or
// -ENAMETOOLONG when it doesn't fit.
int paths_escape(const char *text, char *out, size_t size);

// Whether the PATH commands can name the place whose text (with its names' bytes) is text: its wire form, escaped into
// out (PATHS_PATH_BYTES bytes), is at most 255 bytes, and each name in it keeps the rules for existing names.
int paths_nameable(const char *text, char *out);

// The rest is the PS2's alone, but for the declarations: opljob.c's tests play some of it.

// How a command takes its path: it only reads there, it changes what is there, or it makes the path's last name, which
// on a memory card may be odd for PATH_MKDIR and the new card file flag (PATHS_MADE_ON_CARD).
enum paths_use_kind
{
    PATHS_USE_READ,
    PATHS_USE_CHANGE,
    PATHS_USE_MAKE,
    PATHS_USE_MAKE_ON_CARD
};

// Parses a path for a command, finds its device and the setup (-EBUSY while an install is open, -ENODEV without the
// device), its escaped names on the stick (the last one too unless exact says the command finds it itself) and the spelling
// it acts on (paths_prepare).
int paths_use(const char *text, enum paths_use_kind use, struct guard_path *path, int *exact);

// The hard disk and the setup for a command that only reads and names no path (PART_LIST), found as for one that does: 0,
// -ENODEV without a usable hard disk, -EBUSY while an install is open, or the setup's error.
int paths_disk_setup(void);

// The connection's setup, once paths_use or paths_disk_setup found it.
const struct guard_setup *paths_setup(void);

// Forgets the setup, so the next command that needs it finds it again: before PART_REMOVE judges, and before the disk's
// partitions change.
void paths_setup_forget(void);

// Mounts path's partition at pfs0:, read-only unless change (or OPL's partition, which the file commands mount
// read-write); memory cards and the stick need no mount.
int paths_mount_for(const struct guard_path *path, int change);

// The kind of the entry at io (paths_io): 0 nothing there, 1 a file (with its size, 0xFFFFFFFF from 4 GiB), 2 a folder,
// or a negative errno; on a memory card by its folder's listing.
int paths_kind(const char *io, u32 *size);

// A driver's result for io as the errno a command answers: a memory card's and the stick's own codes as errnos, and
// fileXio's own -EACCES or -ECANCELED, which would read as the guard's refusals, as -EIO.
int paths_error(const char *io, int status);

// The same of a call that makes the entry at io, or its new name (paths_stick_made), and of a delete of it, -EACCES where
// the stick keeps it for its read-only mark (paths_stick_removed).
int paths_made_error(const char *io, int status);
int paths_removed_error(const char *io, int status);

// An errno as a command answers it: -EACCES or -ECANCELED, which would read as the guard's refusals, as -EIO, and a memory
// card that isn't formatted as -ENODEV.
int paths_errno(int status);

// Each entry's mode in the memory card folder at path, from libmc's mcGetDir: take gets its name and mode. 0; -ESTALE when
// the card's driver says another card was put in; any other failure gives no modes.
int paths_card_modes(const struct guard_path *path, void (*take)(void *context, const char *name, u32 mode), void *context);

// The USB stick's mark for a command that reads (PATH_BROWSE, PLACE_SPACE), taken as a look of the connection
// (paths_stick_look), so another stick sets the swap sign; a swapped stick is read as it is. 0 with the mark, -ENODEV
// without a stick, or the look's error.
int paths_stick_read(struct paths_mark *mark);

// The USB stick's mark (paths_stick_read) and its free clusters, counted by its driver in steps (paths_stick_count), each
// step only while gone (asked with context, NULL for never) says Loadout still waits. 0, -ESTALE for a stick swapped while
// it was counted, -ENODEV, -EIO once Loadout left (paths_stick_count's -ECANCELED through io_status, which would read as
// the guard's refusal; nobody reads that reply), or the driver's error.
int paths_stick_room(struct paths_mark *mark, u32 *free_clusters, paths_gone_call gone, void *context);

// Whether a file of size bytes would fit on the USB stick, or in the mounted partition, once the file at io (mass... or
// pfs0:) is deleted (paths_fits): 1 or 0, 0 also where no file is at io, or a negative errno where its size or the free room
// can't be read. The stick's free clusters are counted first where its driver keeps no count (paths_stick_room).
int paths_fits_without(const char *io, u32 size);

// The free KB of the formatted PS2 memory card in slot port (0 or 1), by mcGetInfo: 0, -ENODEV for no card, an
// unformatted one or another kind, or the look's error.
int paths_card_free(int port, u32 *free_kb);

#endif
