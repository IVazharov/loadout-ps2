// OPL's own files on the hard disk: the ART, CFG, VMC, and APPS/Loadout-Bay
// folders in the partition Open PS2 Loader keeps them in. Loadout sends
// artwork, game settings, virtual memory cards, and Loadout Bay itself here.
//
// The partition is found the way OPL finds it: hdd0:__common/OPL/conf_hdd.cfg
// names it in hdd_partition, read line by line as OPL reads it (config_opl_partition), and without that file it is
// +OPL, as it is while the file names none or OPL's reading of it isn't sure (setup.c then counts it unknown). A name that
// starts with '+' holds OPL's folders at its root; any other name holds them in
// an OPL folder. The partition is mounted for the first file command and
// unmounted by files_close. docs/bay-protocol.md describes the commands.

#ifndef LOADOUT_FILES_H
#define LOADOUT_FILES_H

#include <stddef.h>
#include <tamtypes.h>

#define FILES_FOLDER_ART 0
#define FILES_FOLDER_CFG 1
// Virtual memory cards: only names ending in .bin, and a commit never replaces a card.
#define FILES_FOLDER_VMC 2
// Loadout Bay itself, as an OPL app: APPS/Loadout-Bay with title.cfg and the ELF.
#define FILES_FOLDER_APP 3

// A file name: letters, digits, '_', '.' and '-', 1 to 64 bytes, in a 68-byte NUL-padded field.
#define FILES_NAME_MAX 64
#define FILES_NAME_BYTES 68

// The most bytes one FILE_READ or FILE_WRITE carries.
#define FILES_CHUNK_MAX (64 * 1024)

// One FILE_LIST entry: the name field, then the size in bytes.
#define FILES_ENTRY_BYTES (FILES_NAME_BYTES + 4)
#define FILES_LIST_PAGE 512

// Fills out with up to FILES_LIST_PAGE entries for the regular files in the
// folder, from the first-th on. Returns 0 or a negative errno: a read of the
// folder that fails part-way too (since 0.12.0-dev.257; before, its end).
int files_list(u32 folder, u32 first, u8 *out, u32 *total, u32 *count);

// The next entry of a folder as files_page reads it, through context: 1 with its name, whether it is a regular file and
// its size; 0 past the last; or a negative errno.
typedef int (*files_next)(void *context, char *name, size_t name_size, int *regular, u32 *size);

// files_list's page, from the entries next gives: the regular files whose names keep the rules, from the first-th on. An
// error next gives in the middle of the folder is the page's status, never the folder's end. Pure C, tested on the PC.
int files_page(files_next next, void *context, u32 first, u8 *out, u32 *total, u32 *count);

// Reads up to length bytes (at most FILES_CHUNK_MAX) of a file from offset on.
// Fewer bytes than asked means the file ends there. Returns the bytes read or a
// negative errno.
int files_read(u32 folder, const char *name, u32 offset, u32 length, u8 *out);

// Writes a chunk into <name>.part at offset, which must be the .part file's
// size so far; offset 0 starts it again. Returns 0 or a negative errno.
int files_write(u32 folder, const char *name, u32 offset, const u8 *data, u32 length);

// When <name>.part holds exactly size bytes, puts it in place of the file.
// Returns 0, -EPIPE when the size differs, -EEXIST for a card already in the
// VMC folder, or a negative errno.
int files_commit(u32 folder, const char *name, u32 size);

// The number of block runs the file's PFS inode lists, its own block included.
// OPL refuses a VMC as fragmented when this is 11 or more. Returns 0 or a
// negative errno.
int files_runs(u32 folder, const char *name, u32 *runs);

// The free space in OPL's partition, in bytes, where new memory cards go.
// Returns 0 or a negative errno.
int files_space(u64 *free_bytes);

// The free space in a partition, in bytes, with it mounted read-only and then unmounted (closing a
// mounted one first). Returns 0 or a negative errno.
int files_partition_space(const char *partition, u64 *free_bytes);

// The partition files_mount_partition mounted at pfs0:: the bytes in one of its zones and its free zones (PFS's
// PDIOC_ZONESZ and PDIOC_ZONEFREE). Returns 0 or a negative errno.
int files_mounted_zones(u32 *zone_bytes, u32 *free_zones);

// What a write to the mounted partition that came left bytes short was: -ENOSPC where the partition has no room for them,
// else -EIO. fileXio tells a write that failed only by the bytes before it, and PFS answers the file's close with 0.
int files_short_write(u32 left);

// Deletes a file. Returns 0, -ENOENT, or a negative errno.
int files_delete(u32 folder, const char *name);

// Unmounts OPL's partition, if a file command mounted it.
void files_close(void);

// Puts what was written in the partition mounted at pfs0: on the disk. For a file that is read back in the same mount: PFS hands
// its last bytes to the drive as it is closed, but flushes the drive only here and as it unmounts, and until then a read may give
// what the file's place held before. PCSX2's drive does that when it is asked at once; a real one should answer from its cache.
// Returns 0, or the first error the mount met.
int files_sync(void);

// PFS keeps the first read of a folder, an inode or a file's block list that fails in the mount (libpfs's lastError), and
// answers every open, listing and read with it from then on, of good files too, until the partition is unmounted. So the
// next command mounts it afresh: files_after_error unmounts it after a command that answered an error, and files_after_short_read
// after a read there that gave less than asked, as fileXio hides such an error behind the bytes before it. No file or folder may
// be open there, or PFS doesn't unmount.
// Which error is the disk's, and kept, its number doesn't say: a list that points outside the partition gives -ENXIO or -EINVAL,
// as a wrong request does, and an open whose way can't be read -ENOENT, as for no such file. So the partition is asked: with an
// error kept, a stat of its top folder gives that one. A file that isn't there, a wrong request, no room, a file's end and an
// error in its bytes alone keep nothing, and leave the mount.
int files_error_kept(int status);
void files_after_error(int status);
void files_after_short_read(void);

// Shows OPL's partition on the screen, its free space of its size, or that OPL
// hasn't made it yet, and then unmounts it as files_close does. Shows nothing
// new while an install has the disk.
void files_show_space(void);

// What files_opl_partition met as it read hdd0:__common/OPL/conf_hdd.cfg, for setup_opl_unknown: __common's mount and the
// file's open, 0 or a negative errno each; the bytes its read gave, or a negative errno; its size by a seek to its end;
// and named, what config_opl_partition made of the bytes read, as OPL reads them: 0 for a partition, -ENOENT for none,
// -EILSEQ where OPL's own reading isn't sure, -ENOTDIR for one Loadout Bay won't use. A step not taken stays 0.
struct files_opl_read
{
    int mount;
    int open;
    int read;
    int size;
    int named;
};

// The name of OPL's partition, found as the top of this file says, into name (room for 33 bytes),
// closing a mounted partition first; "+OPL" also when OPL hasn't made it yet. met (when not NULL) gets what the read
// of conf_hdd.cfg met, all 0 during an install.
// Returns 0, -ENOTDIR when conf_hdd.cfg names one OPL's files can't be put in, or -EBUSY during an install.
int files_opl_partition(char *name, struct files_opl_read *met);

// How files_mount_partition mounts: to read, to write anything, or only to delete files.
enum files_mode
{
    FILES_READ,
    FILES_WRITE,
    FILES_DELETE,
};

// Mounts a hard disk partition at pfs0:, closing OPL's first, so a path on it
// reads "pfs0:<path>". files_close unmounts it. A partition this mounted before,
// in the same mode, stays mounted. A name the disk's driver would read as another
// partition's (guard_partition_exact: a space first, a ',', none, over 32 bytes)
// gets -EINVAL. While a job of OPL's partition isn't settled, __common isn't mounted to be written (oplmove_unsettled), nor is the
// partition the settle would remove (oplmove_would_remove): -EBUSY. A delete goes on in both: it takes no room, so nothing can go
// over OPL's setting, and it is the way out of a __common that is full.
// Returns 0 or a negative errno.
int files_mount_partition(const char *partition, enum files_mode mode);

// Writes the network settings that the TV's screen saves, length bytes of text (at most CONFIG_SAVED_BYTES), and reads them back:
// into the file at path, in partition, which it mounts at pfs0: for that ("" for a file that isn't on the hard disk). NULL, or
// what went wrong, in words that fit the screen's one line for them.
const char *files_save_settings(const char *partition, const char *path, const char *text, int length);

// Forgets which partition a settle would remove, which files_mount_partition asks once: the connection ends, or a job begins.
void files_forget(void);

#endif
