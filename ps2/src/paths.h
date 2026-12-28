// Files and folders on the console by path, for the PATH commands (docs/bay-protocol.md, "Paths and the
// guard"): hdd0:<partition>/<path>, mc0:/<path>, mc1:/<path> and mass0:/<path>, all through fileXio. Every
// change goes through the never-brick guard (guard.h) with the setup setup_detect finds at the first PATH
// command of a connection; paths_close forgets it at the connection's end.
//
// Writing safely: a write goes to <name>.part; the commit checks its size, flushes, keeps the old file as
// <name>.bak (one generation) and puts the .part in its place. A new file in a place on a memory card that is only the
// card's question may go straight to its name instead (the new card file flag), which a cut write removes as it removes a
// .part. Deleting a Confirm file keeps it as <name>.bak.
// A folder delete or rename looks through everything inside first: the strictest class found wins, and a
// Never anywhere refuses it before anything changes. A memory card has no rename (the BIOS's MCMAN is an old
// ioman driver, and iomanX answers a rename there -EUNSUP), so there a file is copied, the copy checked, and
// the original deleted, once the card has room for the whole change.
//
// The request parsing, the classes, the folder walks, the commit's and rename's steps and the new card file's (through
// struct paths_fs), the drivers' statuses, the cards' modes and times, and ELF_SAVE's target are pure C, tested on the PC
// (`make -C ps2 test`).

#ifndef LOADOUT_PATHS_H
#define LOADOUT_PATHS_H

#include "guard.h"

#include <errno.h>
#include <stddef.h>
#include <tamtypes.h>

// MCMAN's answer for a memory card that isn't formatted (its -2), as paths_card_status gives it: newlib's EFTYPE,
// "inappropriate file type or format", told apart from a name that isn't there. The commands answer it as -ENODEV, no
// formatted card in the slot. The PC's C library, which builds the tests, may not have EFTYPE.
#ifndef EFTYPE
#define EFTYPE 79
#endif
#define PATHS_NOT_FORMATTED (-EFTYPE)

// A delete the USB stick's driver refused as the entry is marked read-only: no errno. A command answers it as the guard's
// refusal, -EACCES with the reason, one of those below, which Loadout knows by their words (FilesTexts.Delete.cs) and an
// older Loadout shows as they are.
#define PATHS_MARKED (-1000)
#define PATHS_MARKED_OFF " Take the mark off on a PC, then try again."
#define PATHS_MARKED_ITSELF "It's marked read-only on the USB stick, so the PS2 can't delete it." PATHS_MARKED_OFF
#define PATHS_MARKED_INSIDE " in it is marked read-only." PATHS_MARKED_OFF // after its path in the folder
#define PATHS_MARKED_BAK "Its older .bak file is marked read-only." PATHS_MARKED_OFF
#define PATHS_MARKED_PART "Its older .part file is marked read-only." PATHS_MARKED_OFF

// A PATH request's flags word: bit 0 is a yes from the user to a Confirm change; bit 1, on PATH_WRITE and PATH_COMMIT only,
// writes a new file on a memory card straight to its name (paths_new_card_file); bit 2, on PATH_LIST only, asks for
// every name the folder holds; bits 3 and 4, on PATH_DELETE only, take a folder's delete in steps and go on with it
// (struct paths_delete); bit 5, on PATH_COMMIT only, says that what has the name on a memory card is a copy cut short
// (paths_drop_cut). A bit the command doesn't take is refused.
#define PATHS_FLAG_CONFIRMED 0x1u
#define PATHS_FLAG_NEW_CARD_FILE 0x2u
#define PATHS_FLAG_ALL_NAMES 0x4u
#define PATHS_FLAG_STEPS 0x8u
#define PATHS_FLAG_GO_ON 0x10u
#define PATHS_FLAG_CUT 0x20u
// The flags each PATH command takes, as paths_request's known: PATH_LIST's, PATH_WRITE's, PATH_COMMIT's, PATH_DELETE's,
// and every other command's.
#define PATHS_LIST_FLAGS (PATHS_FLAG_CONFIRMED | PATHS_FLAG_ALL_NAMES)
#define PATHS_WRITE_FLAGS (PATHS_FLAG_CONFIRMED | PATHS_FLAG_NEW_CARD_FILE)
#define PATHS_COMMIT_FLAGS (PATHS_WRITE_FLAGS | PATHS_FLAG_CUT)
#define PATHS_DELETE_FLAGS (PATHS_FLAG_CONFIRMED | PATHS_FLAG_STEPS | PATHS_FLAG_GO_ON)
#define PATHS_CHANGE_FLAGS PATHS_FLAG_CONFIRMED
// The path field: wire text, NUL-padded, with at least one NUL.
#define PATHS_PATH_BYTES 256
// Every PATH request starts with the flags word and the path field.
#define PATHS_FIELDS_BYTES (4 + PATHS_PATH_BYTES)
// The reason a refusal (-EACCES, -ECANCELED) carries, NUL-padded.
#define PATHS_REASON_BYTES GUARD_REASON_MAX
// PATH_CLASS's reply: the class, then the reason.
#define PATHS_CLASS_REPLY_BYTES (4 + PATHS_REASON_BYTES)

// One PATH_LIST entry: name[68] NUL-padded, u32 flags (bit 0: a folder; bit 1, with PATHS_FLAG_ALL_NAMES: a name
// guard_parse doesn't take; on a memory card, the entry's mode in the upper 16 bits), u32 size, u32 modified.
#define PATHS_NAME_BYTES 68
#define PATHS_ENTRY_BYTES 80
#define PATHS_ENTRY_FOLDER 0x1u
#define PATHS_ENTRY_ODD 0x2u
#define PATHS_ENTRY_MODE_SHIFT 16
#define PATHS_LIST_PAGE 512

// PATH_SETINFO's own fields after the path's: u32 created, u32 modified,
// u32 mode (the permission bits, 0 to leave them).
#define PATHS_SETINFO_FIELDS 12
// A memory card entry's permission bits, which PATH_SETINFO sets: read, write, execute, protected (from copying) and
// hidden. The others (a file, a folder, the entry is there, and MCMAN's own) stay the card's.
#define PATHS_CARD_PERMISSIONS 0x200Fu

// A file written keeps room for ".part" in its name, so its .part and .bak are paths too.
#define PATHS_WRITE_NAME_MAX 59
// A memory card keeps names of up to 32 bytes and cuts a longer one short: Loadout Bay
// takes 31 there, and a file it writes keeps room for ".part" (a new card file, which has none, may have 31).
#define PATHS_CARD_NAME_MAX 31
#define PATHS_CARD_WRITE_NAME_MAX 26
// A memory card gives room in clusters of 1 KiB; a file takes whole clusters, and its entry in its folder may
// take one more.
#define PATHS_CARD_CLUSTER 1024
#define PATHS_PART ".part"
#define PATHS_BAK ".bak"

// The longest path fileXio carries whole: libfileXio copies a path into its 512-byte request with strlcpy, so a longer one
// reaches the driver cut short, and a cut one may spell another entry's name. A folder walk (paths_walk_classify,
// paths_walk_delete, paths_tree_walk) refuses a place whose path, with the ".part" or ".bak" the twin look and a keep add to
// it, would be longer (-ENAMETOOLONG), so its delete judges the whole folder first and changes nothing then.
#define PATHS_IO_MAX 511

// The most bytes one PATH_READ or PATH_WRITE carries.
#define PATHS_CHUNK_MAX (64 * 1024)

// The writes a memory card's driver gets of one PATH_WRITE chunk: fileXio sends what stands before the next 64-byte
// boundary of the chunk's memory by itself, 56 bytes as control.c holds a request, then 16 KiB at a time. The driver
// writes the file's size in its folder at each of them, so these are the sizes a write leaves a file at when the PS2 goes
// off meanwhile, by which Loadout knows such a file for its own (BayWire.CardFileCuts): they change only together.
#define PATHS_CARD_FIRST_PIECE 56
#define PATHS_CARD_PIECE (16 * 1024)

// PATH_TREE's reply: u64 files, u64 folders, u64 bytes, u32 names left out, u32 files of 4 GiB or more, u32 done (1 when
// the walk ended), u32 the strictest class a delete gets, its reason, then the first file of 4 GiB or more's path in the
// wire form (escaped), NUL-padded.
#define PATHS_TREE_REPLY_BYTES (40 + PATHS_REASON_BYTES + PATHS_PATH_BYTES)
// A file of this many bytes or more doesn't fit a FAT32 file on the PC, nor PATH_LIST's 32-bit size.
#define PATHS_BIG_FILE (4ull << 30)

// --- Pure C ---

// The path field at field: its text, or NULL when its PATHS_PATH_BYTES bytes hold no NUL.
const char *paths_field(const u8 *field);

// A PATH request: the flags word, the path field, then the command's own fields bytes (exactly, or at
// least when exact is 0). 0 with *flags and *path; -EINVAL for another size, a path field without a NUL,
// or a flag outside known, the ones the command takes.
int paths_request(const u8 *payload, u32 length, u32 fields, int exact, u32 known, u32 *flags, const char **path);

// How paths_parse takes a path's last name: one already on the console (PATHS_EXISTING); one Loadout Bay makes
// (PATHS_MADE: the last name of PATH_WRITE's, PATH_COMMIT's and PATH_RENAME's new path), which keeps guard_parse's rules,
// no escape and at most 64 bytes; or one it makes where a memory card may take an odd name (PATHS_MADE_ON_CARD: PATH_MKDIR,
// and PATH_WRITE and PATH_COMMIT with the new card file flag), which on a memory card may also carry escapes within the
// card's rules (guard_decode's: none of ? * " < > | \, no byte below 0x20, not "." or ".."; a ':' is one; at most
// PATHS_CARD_NAME_MAX bytes by paths_names_fit), as real saves have such names, and elsewhere is PATHS_MADE.
#define PATHS_EXISTING 0
#define PATHS_MADE 1
#define PATHS_MADE_ON_CARD 2

// A PATH command's path, decoded into path (guard_decode), its last name taken as made says (PATHS_EXISTING, PATHS_MADE
// or PATHS_MADE_ON_CARD); the folders above it are existing names. *exact (when not NULL) is 1 when the last name carries
// an escape, so the command first finds the entry of exactly those bytes (paths_exact_kind). 0, or -EINVAL.
int paths_parse(const char *text, int made, struct guard_path *path, int *exact);

// The status a class gives a change: 0 for Free, and for Confirm with the confirmed flag; -EACCES for
// Never; -ECANCELED for Confirm without the flag.
int paths_status(enum guard_class class, u32 flags);

// Keeps the stricter class in *class, with its reason (GUARD_REASON_MAX bytes): found replaces it only
// when stricter, so the first reason of a class stays.
void paths_strictest(enum guard_class *class, char *reason, enum guard_class found, const char *found_reason);

// The name fileXio opens: "pfs0:/<inner><suffix>" for a path on the mounted partition, "mc0:/", "mc1:/" or
// "mass0:/" and "<inner><suffix>" for the others. 0, or -ENAMETOOLONG when size is too small.
int paths_io(const struct guard_path *path, const char *suffix, char *out, size_t size);

// Whether every name in path fits its device: on a memory card at most PATHS_CARD_NAME_MAX bytes. 0 or
// -ENAMETOOLONG.
int paths_names_fit(const struct guard_path *path);

// What PATH_WRITE and PATH_COMMIT may make: a file, not a partition's or device's root (-EINVAL), whose name
// has at most PATHS_WRITE_NAME_MAX bytes, PATHS_CARD_WRITE_NAME_MAX on a memory card (-ENAMETOOLONG). 0 otherwise.
int paths_write_name(const struct guard_path *path);

// A memory card's status as an errno. The BIOS's MCMAN gives its own codes through iomanX:
// -4 nothing there (a missing parent and a folder that is already there too), -3 full, -5 denied,
// -6 not empty, -7 too many open, -8 failed, -10 and less no card; -1, another card was put in since MCMAN last looked,
// is -ESTALE, and -2, a card that isn't formatted, PATHS_NOT_FORMATTED. ps2sdk's MCMAN also gives -13 to -15 for a card
// that doesn't answer (-ENODEV) and, for a cluster, a check or the card itself that couldn't be read or written, any of
// -21, -31, -37, -40 to -58, -70 to -79 and -90: those and every other negative are -EIO, so that none reaches Loadout as a
// number it has no words for. Counts stay, and iomanX's -ENODEV and -EMFILE and a newer driver's -ENOSPC.
int paths_card_status(int status);

// The status of a write to a memory card that came left bytes short, its close counted in (paths_closed): MCMAN ends the
// handle of a full card's write as of one that failed, so the close fails after either, and the card's free room, looked at
// after it (look, 0 with free_bytes), tells them apart: less than what was left to write is -ENOSPC. Where the look fails
// the error stays, and a card swapped since is -ESTALE; a card is never told as full without its free room.
int paths_card_short(int status, int look, u32 free_bytes, u32 left);

// The USB stick's status as an errno: bdmfs_fatfs gives FatFs's FRESULT negated (-4 no file, -5 no path, -8
// there already, -7 denied, -12 no volume: no stick), and since 0.12.0-dev.262 (third_party/ps2sdk-bdmfs-fatfs) a read's
// or a listing's too, where ps2sdk's gave its end (-1, a disk error: -EIO). Counts and other errnos stay.
int paths_stick_status(int status);

// FatFs's -7, denied, by the call that got it. Making a file, a folder or a name (paths_stick_made): the stick has no room
// for one more entry, -ENOSPC. A delete (paths_stick_removed, with whether the entry is marked read-only): PATHS_MARKED for
// a marked one, else -EIO. Any other status as paths_stick_status gives it.
int paths_stick_made(int status);
int paths_stick_removed(int status, int marked);

// A write's status once its file is closed, which answered closed (an errno or a count). fileXio tells a write that failed
// only by the bytes before it, as it tells a full device: the stick's and the cards' drivers then fail the close, so a
// short write (-ENOSPC) is no room only when the close worked (on a card, paths_card_short). Another error of the write stays.
int paths_closed(int status, int closed);

// The time PATH_LIST gives an entry: paths_seconds on the disk and on memory cards, which keep the PS2 clock's
// Japan time; 0 (not known) on the USB stick, where FatFs keeps local time without its zone, the PS2's Japan time
// for what the PS2 wrote and the PC's for what a PC wrote.
u32 paths_entry_seconds(enum guard_device device, const u8 time[8]);

// Whether path is file's <name>.part, exactly: the one file's PATH_WRITE has open.
int paths_is_part(const struct guard_path *file, const struct guard_path *path);

// Whether a PATH_COMMIT of path is of file, the file whose .part this connection's PATH_WRITE has open: by its
// exact bytes where the place tells cases apart (paths_tells_case); on the USB stick in any case, as FatFs finds the .part
// so, so that a commit of 0 bytes in another case of the name is the write's own (-EPIPE), never an empty file over what it
// sent. A partition's name is always exact.
int paths_is_own_file(const struct guard_path *file, const struct guard_path *path);

// Whether from and to are in the same folder of the same partition, as PATH_RENAME needs.
int paths_same_folder(const struct guard_path *from, const struct guard_path *to);

// Whether path is in an app's folder (APPS/<name>, or OPL/APPS/<name> in a partition whose name doesn't
// start with '+') in OPL's partition, or is that folder.
int paths_in_app(const struct guard_setup *setup, const struct guard_path *path);

// Whether the files and folders on device are told apart by the case of their letters: on the hard disk, whose PFS compares
// a name's bytes, and on a memory card; the USB stick's FatFs finds a name in any case. The one place that says so: every
// command that compares two names of a device goes by it.
int paths_tells_case(enum guard_device device);

// A path the guard matched to a launcher's settings file or launch target takes that one's spelling, and OPL's partition its
// own name: for the USB stick, where the two are one file (paths_spelling).
void paths_canonical(const struct guard_setup *setup, struct guard_path *path);

// What a command does at its path, for the spelling it acts on (paths_spelling): it only reads there; it changes what is
// there, or gives it a new name; or it makes what the path names (PATH_WRITE, PATH_COMMIT, PATH_MKDIR, and PATH_CLASS and
// PATH_CLASSES, which judge those).
enum paths_spell
{
    PATHS_SPELL_READ,
    PATHS_SPELL_CHANGE,
    PATHS_SPELL_MAKE
};

// The spelling a command acts on, from path as paths_parse gave it. OPL's partition always takes its own name.
// Where the place tells cases apart, path keeps its names, there or not: a launcher's file in another case is another file,
// which may lie beside it, so what is written there can be read back under the name it was given. But the guard takes a name
// that matches a launcher's settings file only in another case, its folders' too, for that file (Confirm, even in a folder
// that is Never), so a change or a make of one is refused, whether it is there or not. On the USB stick both are one file:
// what a command makes takes paths_canonical's spelling, so its .bak has the launcher's file's name, and any other command
// keeps the one it was given. An escape in the path's text changes none of this. 0, or -EINVAL.
int paths_spelling(const struct guard_setup *setup, enum paths_spell spell, struct guard_path *path);

// Whether paths_spelling refuses making path, for PATH_CLASSES, which answers for many paths at once: 1 with *class Never
// and its reason (GUARD_REASON_MAX bytes), so that a copy's other items are judged all the same; 0 with both as they were.
int paths_make_refused(const struct guard_setup *setup, const struct guard_path *path, enum guard_class *class,
                       char *reason);

// The same for a change of an entry that is there (PATHS_SPELL_CHANGE), as PATH_BROWSE tells it.
int paths_change_refused(const struct guard_setup *setup, const struct guard_path *path, enum guard_class *class,
                         char *reason);

// The guard's class of op on path, which holds its names' bytes (paths_parse): the strictest of its forms
// (guard_forms), so a name with bytes a path can't have is judged as each name of the rules it could be taken for.
// reason has GUARD_REASON_MAX bytes. The classes below judge so too.
enum guard_class paths_classify(const struct guard_setup *setup, const struct guard_path *path, enum guard_op op,
                                char *reason);

// The class of writing path: the guard's, and also, from the launchers' lists, that of <name>.part and
// <name>.bak, which the write makes, and what a file adds (paths_file_rule). reason has GUARD_REASON_MAX bytes.
enum guard_class paths_write_class(const struct guard_setup *setup, const struct guard_path *path, char *reason);

// The class of deleting path: the guard's (a folder takes the strictest of the protected places inside
// it), and Confirm for anything in OPL's partition outside an app's folder. *keep is 1 when the place itself
// is Confirm (guard_classify_place: not only the memory card's question): the file is then kept as <name>.bak
// (whose class in the lists is taken too), and a folder keeps its Confirm files and its .bak files.
enum guard_class paths_delete_class(const struct guard_setup *setup, const struct guard_path *path, int *keep,
                                    char *reason);

// What a change of path adds once a command has found it is a file, which its path alone doesn't tell: on a memory card
// that holds a FreeMcBoot multi-install, Never for a file at the card's root (guard_root_file), which the classes above
// judge as a save's folder there. Keeps the stricter in *class, with its reason (GUARD_REASON_MAX bytes).
void paths_file_rule(const struct guard_setup *setup, const struct guard_path *path, enum guard_class *class,
                     char *reason);

// What a change of path adds once the command has found the entry there, kind 1 a file or 2 a folder (paths_is_folder):
// for a file, paths_file_rule. -EACCES with its reason when that is Never, whatever the flags say; else 0, the reason
// left as it was.
int paths_found_rule(const struct guard_setup *setup, const struct guard_path *path, int kind, char *reason);

// Whether an entry whose mode fileXio gives as mode is a folder: off a memory card, iomanX's folder kind (FIO_S_ISDIR). On
// a card, the BIOS's MCMAN is an older driver, whose mode iomanX converts bit by bit, the card's copy-protect bit (0x0008)
// becoming a link's: a copy-protected folder comes as link and folder (0x5000), a copy-protected file as link and file
// (0x6000), and FIO_S_ISDIR takes such a folder for a file. There iomanX's folder bit (0x1000) alone decides; an entry with
// neither kind (a damaged card's) is a file, as MCMAN takes it.
int paths_is_folder(int on_card, u32 mode);

// The class of op on a place a folder walk found, given as its text with the names' bytes: GUARD_DELETE as a file
// the folder's delete takes along (the place's class, and that of its .bak when Confirm), else as guard_classify_place:
// the folder's own change asked the memory card's question. A name the guard doesn't take (another tool's, with
// characters a path can't have, ending in '.' or a space, or longer than 64) is judged in its forms (guard_forms): as
// it is, with each such character as '_' and its last 64 characters, on the USB stick with each such character
// as any one, and on a memory card without the dots and spaces it ends in; a path too long to judge is Confirm.
enum guard_class paths_walk_class(const struct guard_setup *setup, const char *wire, enum guard_op op, char *reason);

// Adds one entry a folder holds to PATH_LIST's reply: a name guard_parse takes, or with PATHS_FLAG_ALL_NAMES in flags
// any name of 1 to PATHS_NAME_BYTES - 1 bytes but "." and "..", its bytes as they are, with PATHS_ENTRY_ODD when
// guard_parse doesn't take it. Any other name is left out and not counted. *total counts the entries added; those from
// the first-th on, up to PATHS_LIST_PAGE, are written at out, and *count counts them.
void paths_list_add(const char *name, u32 flags, int is_folder, u32 size, u32 modified, u32 first, u8 *out, u32 *total,
                    u32 *count);

// Gives an entry of a PATH_LIST page on a memory card its mode, MCMAN's as mcGetDir tells it, in the upper 16 bits of its
// flags: the entry named name among the count entries at out, looked for from *cursor on and then from the page's start
// (the folder's order, which both listings keep), *cursor then pointing past it. A name the page doesn't hold, and any
// entry on another device, change nothing.
void paths_list_mode(enum guard_device device, u8 *out, u32 count, const char *name, u32 mode, u32 *cursor);

// The file access the walks, the commit and the renames need, so they run on the PC too. entry: the index-th
// entry of a folder ('.' and '..' left out) gives 1, its name, whether it is a folder and its size (a file's bytes, 64-bit);
// 0 past the last; or a negative errno. Statuses are errnos.
struct paths_fs
{
    int (*entry)(const char *folder, u32 index, char *name, size_t name_size, int *is_folder, u64 *size);
    int (*remove)(const char *path);
    int (*rmdir)(const char *path);
    // NULL on a device without one (a memory card): copy and room are used instead.
    int (*rename)(const char *from, const char *to);
    // 0 when nothing has that name, 1 for a file (with its size), 2 for a folder, or a negative errno.
    int (*kind)(const char *path, u32 *size);
    // Copies the file at from to to, replacing a file there, and checks the copy's size; when it fails, nothing
    // is left at to. 0 or a negative errno.
    int (*copy)(const char *from, const char *to);
    // The free bytes on path's device. 0 or a negative errno.
    int (*room)(const char *path, u32 *free_bytes);
    // A file opened for writing, made new with create, else one that is there: a handle, or a negative errno.
    int (*open_write)(const char *path, int create);
    // The open file's size so far (64-bit: on the stick and the hard disk through fileXioLseek64, as a file there may hold
    // up to 4 GiB less a byte; a memory card's driver has no 64-bit call), or a negative errno.
    s64 (*size_so_far)(int handle);
    // Writes at the open file's end: the bytes written (fewer when the device is full, or where the stick or a card failed,
    // which the close then tells), or a negative errno.
    int (*write)(int handle, const u8 *data, u32 length);
    // Closes the file: 0 or a negative errno. A memory card's driver writes the file's last bytes and its folder
    // entry here, so a failure means they may not be on the card.
    int (*close)(int handle);
    // A look at the memory card slot of path, before a change there that no look of the command's own came before
    // (paths_drop_new): 0, -ESTALE for a card swapped since the setup was found, or another negative errno. NULL off a
    // memory card.
    int (*ready)(const char *path);
    // The first cluster of the file at path, as the USB stick's driver tells it (USBMASS_IOCTL_GET_CLUSTER): 0 with it in
    // *cluster (0 for a file of 0 bytes, which has no chain), or a negative errno (-ENOENT when nothing has that name).
    // NULL off the stick.
    int (*cluster)(const char *path, u32 *cluster);
    // Closes the folder entry keeps open between its calls, if one is (on the console it reads on in the same folder at the
    // next index, and opens a folder again from its start otherwise): a walk ends with it, and a delete's batch closes it
    // before it removes anything. NULL where nothing is kept open.
    void (*end_listing)(void);
    // A file opened for reading, its position put at offset (64-bit, as size_so_far): a handle, or a negative errno with
    // nothing left open. Closed with close.
    int (*open_read)(const char *path, u64 offset);
    // Reads up to length bytes at the open file's position, which moves past them: the bytes read (fewer at the file's end,
    // or where the driver failed part-way), or a negative errno.
    int (*read)(int handle, u8 *out, u32 length);
    // Whether the entry at path is marked read-only, as a PC marks it, so that the driver deletes it for nobody; with NULL,
    // whether the one entry gave last is. 1, 0 or a negative errno. NULL off the USB stick.
    int (*marked)(const char *path);
};

// Whether the file at io lies on one cluster chain with its twin, the same name with or without .part or .bak (paths_fs's
// cluster): a rename on the stick cut between FatFs's two writes leaves both names on the chain, and deleting either one
// frees the other's clusters. A name that ends in .part or .bak is looked at both ways, as it may be a pair's first name
// too (save.bak with save.bak.part, a commit of save.bak cut). -EBUSY then, before anything is deleted; 0 when not, or off
// the stick, or for a file of 0 bytes; or the negative errno of a look that failed, as a delete can't be sure then. A twin
// that isn't there is none, and so is one whose name is longer than FatFs's 255 letters, which can't be.
int paths_twin_busy(const struct paths_fs *fs, const char *io);

// Deletes the file at io unless it lies on one cluster chain with its twin (paths_twin_busy): -EBUSY then, or the look's
// error, with nothing deleted; else the delete's status. A folder is never deleted for a file (-EISDIR), as the stick's and
// the cards' drivers would delete an empty one; -ENOENT for nothing there.
int paths_remove_checked(const struct paths_fs *fs, const char *io);

// The calls a device's commands go through, taken from all, which holds every one: a memory card copies, with its room
// checked first, and looks at its slot, and has no rename; the hard disk and the USB stick rename; only the stick tells a
// file's first cluster (paths_twin_busy), as only its driver can leave two names on one chain, and what is marked read-only.
void paths_fs_for(enum guard_device device, const struct paths_fs *all, struct paths_fs *out);

// The next entry of a folder PATH_LIST lists, through context: 1 with its name (its bytes), whether it is a folder, its
// size (64-bit) and PATH_LIST's time; 0 past the last; or a negative errno.
typedef int (*paths_next)(void *context, char *name, size_t name_size, int *is_folder, u64 *size, u32 *modified);

// PATH_LIST's page of a folder through next (paths_list_add with flags and first, from *total and *count on): 0 at the
// folder's end, or next's error, as a listing that fails part-way is never the folder's end.
int paths_list_fill(paths_next next, void *context, u32 flags, u32 first, u8 *out, u32 *total, u32 *count);

// Looks through everything inside the folder at io (as paths_io gives it, not a partition's root) whose wire
// form is wire: each place gets the class of op (GUARD_DELETE or GUARD_RENAME_FROM), and with to_wire (a
// rename), the place it moves to the class of GUARD_RENAME_TO. The strictest goes into *class and reason, which
// start as the caller's. Stops at the first Never. 0, or a negative errno: nothing is changed. For GUARD_DELETE on the
// stick (fs's cluster) also -EBUSY for a file inside on one cluster chain with its twin (paths_twin_busy), looked at from
// each .part and .bak, as every pair has one: the delete would delete one name and keep the other, or delete both, which
// FatFs's exFAT answers with an error half-way. A folder's entries are read in batches (PATHS_BATCH_MAX), a sub-folder
// ending one, so a twin look between two entries, which closes the listing, doesn't open it again for each entry. For
// GUARD_DELETE an entry marked read-only on the stick (fs's marked) is Never, with its name in the reason. Each
// entry asked for is progress for Loadout Bay's watchdog (upgrade.h): one the batch holds as the walk takes it.
int paths_walk_classify(const struct paths_fs *fs, const struct guard_setup *setup, const char *io, const char *wire,
                        const char *to_wire, enum guard_op op, enum guard_class *class, char *reason);

// The most entries a folder walk reads ahead with one open listing, and the bytes of their names it reads on to: 1,024
// names of up to 63 bytes, or 256 of the longest a driver gives (255): 77,056 bytes with what is kept of each (1,024 x 11
// + 65,792), about 75 KiB of the EE's 32 MiB. A folder's first batch holds one entry and each next one twice as many, so
// a folder of a few entries is read an entry at a time, as before, and one of thousands in batches of 1,024: what a walk
// reads again, as each listing it opens again is read from the folder's start (on the stick past every entry deleted
// there too, whose places FatFs keeps), is then about n²/2048 entries for a folder of n, where an entry at a time read
// n²/2.
#define PATHS_BATCH_MAX 1024
#define PATHS_BATCH_BYTES (64 * 1024)

// Deletes everything inside the folder at io, then the folder. With keep, each file the guard says is
// Confirm is kept as <name>.bak (an older one goes) and every .bak file stays, and so do the folders that
// hold them; without, everything goes, .bak files too. 0 when the folder went, 1 when it stays, or a
// negative errno (what was done before the error stays done): -EIO when the driver answered a delete or a keep it didn't
// make, as the entry is still there, which would keep the walk at it for good; -EBUSY for a launcher's file on one
// cluster chain with its .bak or .part (paths_twin_busy). The folder is judged first (paths_walk_classify with
// GUARD_DELETE), which also finds every other twin pair inside before anything is deleted.
// A folder's files are read in batches (PATHS_BATCH_MAX) with one open listing, which is closed (fs's end_listing) before
// any of them is removed; a listing that fails part-way removes nothing of its batch. A sub-folder is a batch of its own,
// a file kept as .bak ends one (a rename may move entries, so the folder is read again from its start after it), and a
// file the walk keeps (a .bak, or one it keeps as .bak) is taken only before its batch removes anything: after a remove
// the batch ends before it, and the next read reads it again. So the next read starts at the walk's place as it was when
// the batch began, and the first entry it finds must not be one the batch before removed (-EIO), as an entry a delete
// removed is no longer listed: with the order of the entries left kept, the earliest the driver answered but didn't
// remove is the first. Each entry asked for is progress for Loadout Bay's watchdog (upgrade.h), one the batch holds as
// the walk takes it (or as the batch ends before it), so a remove never waits behind a batch of others for its stamp, and
// the read that finds a removed entry again stamps nothing.
int paths_walk_delete(const struct paths_fs *fs, const struct guard_setup *setup, const char *io, const char *wire,
                      int keep);

// PATH_DELETE of what it found at io (paths_io's form; wire its wire form), kind 1 a file or 2 a folder, once judged (a
// folder by paths_walk_classify) and asked (paths_status): a folder by its walk (paths_walk_delete), a file kept as its
// .bak with keep (paths_keep_as_backup), else deleted unless it is on one cluster chain with its twin
// (paths_remove_checked). 0, 1 when a folder stays with what it keeps, or a negative errno.
int paths_delete_entry(const struct paths_fs *fs, const struct guard_setup *setup, const char *io, const char *wire,
                       int kind, int keep);

// A folder's PATH_DELETE, over one request or, with PATHS_FLAG_STEPS, several (docs/bay-protocol.md, "34: PATH_DELETE").
// The whole folder is judged once, before the first remove (paths_walk_classify), and only then deleted
// (paths_walk_delete); either may pause for a reply. Between two steps only this and the folder walks' state hold the
// delete's place: any other command, and the connection's end, end it (paths_delete_end).
//
// With steps the judging notes each place it judged (its path, kind and size), and the delete takes no other: one whose
// folder meanwhile holds something the judging didn't see, as a USB stick changed on a PC between two steps may, ends
// with -ESTALE before anything of the batch that holds it is removed. A pause drops what the walk had read ahead, so what
// a step removes was read, and compared, in that step. A file removed is no longer noted, so one made again in its place
// is another.
struct paths_delete
{
    int open;     // a "go on" may follow: the delete paused
    int deleting; // the judging is over, and the guard allows the delete
    int refused;  // the guard refused it: the step's status is paths_status's, with its reason
    int keep;     // paths_walk_delete's keep
    u32 flags;    // the request's, without PATHS_FLAG_GO_ON
    enum guard_class class; // the strictest class found, with its reason
    u32 files;    // the files and folders in the folder as judged, itself not counted
    u32 folders;
    u32 files_gone; // those deleted; a file kept as its .bak isn't
    u32 folders_gone;
    char reason[GUARD_REASON_MAX];
    char text[PATHS_PATH_BYTES]; // the request's path
    char wire[GUARD_PATH_MAX + 1]; // the folder's wire form
};

// PATH_DELETE's reply with PATHS_FLAG_STEPS: u32 the files gone, the folders gone, the files and the folders in all (of a
// folder still being judged, those judged so far), and 1 once the delete is done, 0 when a "go on" comes next.
#define PATHS_DELETE_REPLY_BYTES 20

// Starts the delete of the folder at io (paths_io's form; wire its wire form) for a request of text and flags, whose own
// class is class, with its reason, and keep (paths_delete_class). Nothing is read yet. 0 or -ENAMETOOLONG.
int paths_delete_start(struct paths_delete *delete, const char *text, u32 flags, const char *io, const char *wire,
                       enum guard_class class, const char *reason, int keep);

// How long the deletes of one step go on, in microseconds, by how long the step's read before them took: 3 seconds, and at
// least four times the read, but no longer than 10 seconds, so that a caller knows how long an answer may take.
u64 paths_delete_least(u64 read);

// Goes on with *delete until it is done or pause says to answer, which is asked after each place judged (with 1) or
// deleted (with 2), and as the step has read what it deletes first (with 0, its answer not used); so each step takes one
// place at least. NULL never pauses. 0 with delete->open 1 while it isn't done; else the delete is over: 0 when all that
// goes is gone, or a negative errno: the guard's (refused), with nothing deleted, the walks' (what was deleted stays
// deleted), -ESTALE for a place the judging didn't see, and -ENOMEM, with nothing deleted, without the memory to note the
// places. No listing stays open after a step that deleted.
int paths_delete_step(const struct paths_fs *fs, const struct guard_setup *setup, struct paths_delete *delete,
                      int (*pause)(void *context, int deleted), void *context);

// What a PATH_DELETE request with flags and text does: 1 to go on with *delete, which must have paused and be of that text
// and those flags, 0 to start one; -EINVAL for a "go on" without such a delete or without PATHS_FLAG_STEPS.
int paths_delete_go_on(const struct paths_delete *delete, const char *text, u32 flags);

// The delete is over, whether done or not asked to go on: what it noted is given back, and no "go on" finds it.
void paths_delete_end(struct paths_delete *delete);

// PATH_DELETE's reply with PATHS_FLAG_STEPS (PATHS_DELETE_REPLY_BYTES) from the delete so far.
void paths_delete_reply(const struct paths_delete *delete, u8 *out);

// PATH_RENAME's move of what it found at from (paths_io's form) to to, kind 1 a file or 2 a folder, once judged and asked: a
// file on the stick on one cluster chain with its twin (paths_twin_busy) is never renamed, -EBUSY or the look's error with
// nothing changed, as either name renamed would no longer tell the pair (a later delete of it, or a new transfer of the
// other name, would free the clusters both hold); a folder moves whole, the pairs inside keeping their names. Else
// paths_move's status.
int paths_rename_entry(const struct paths_fs *fs, const char *from, const char *to, int kind);

// PATH_RENAME of what it found at from (kind 1 a file or 2 a folder; from_io and to_io their paths_io forms) to to, in the
// same folder, once judged and asked: 0 with nothing done when both are one name; -EEXIST, nothing changed, when anything
// has the new name, as PFS's rename deletes the file of the new name first and says nothing; else paths_rename_entry. A new
// name that differs from the old one only in case is the entry itself where the place finds names in any case (the USB
// stick), so there alone it isn't looked for (paths_tells_case).
int paths_rename_found(const struct paths_fs *fs, const struct guard_path *from, const struct guard_path *to,
                       const char *from_io, const char *to_io, int kind);

// The .part of file that this connection's PATH_WRITE started, deleted as the connection ends without its commit
// (paths_close) or by PATH_DELETE without the confirmed flag: never one on its name's cluster chain (paths_remove_checked),
// as a transfer's .part has none of its own once a commit's last rename was cut. 0 or a negative errno.
int paths_end_part(const struct paths_fs *fs, const struct guard_path *file);

// One PATH_WRITE chunk into the .part at part, which must hold offset bytes so far: offset 0 starts it new (an
// older one goes first; a memory card's driver cuts a file opened with "create" short, so later chunks open it
// without). A later chunk goes only into the .part this connection's own first chunk made (own): another .part, which
// another client's transfer left, gets -EINVAL and is never touched, as one a commit's last rename cut short shares its
// name's cluster chain on the stick, which a chunk would grow; this connection's own was made new, on a chain of its own,
// and stops being its own at every commit, the only rename. The chunk counts only once its file is closed. The .part's size
// so far is read 64-bit (size_so_far), so a chunk at 2 GiB or more goes on (0.12.0-dev.269; before, it read as an error and
// the .part went). 0, or a negative errno with the .part deleted: -EINVAL for a chunk at another offset or a later chunk
// without its .part, -ENOSPC for a short write whose close works, and a failed close's error, a memory card's as
// paths_card_short tells it. An older .part that can't be deleted is the error, and nothing is written; so is one on its
// name's cluster chain on the stick (-EBUSY, paths_twin_busy). After
// -ESTALE (another memory card put in) nothing is deleted, as a file of that name there is the other card's; nor is a .part
// on its name's chain (paths_remove_checked): the chunk's error stays.
int paths_write_part(const struct paths_fs *fs, const char *part, u32 offset, const u8 *data, u32 length, int own);

// The kind of the entry at io (as paths_io gives it, not a device's or partition's root) by its folder's listing:
// the entry whose name is exactly io's last name, byte for byte. A command through a path whose last name is escaped
// looks so first (docs/bay-protocol.md, "the exact entry"), so a driver that finds names in any case or folds
// characters can't take it to another entry. 1 for a file, 2 for a folder, 0 when the folder lists none of those
// bytes, or a negative errno.
int paths_exact_kind(const struct paths_fs *fs, const char *io);

// On the USB stick, whether each escaped name of a path is an entry of its folder: the path's text text, which
// paths_parse made path of. Its driver (FatFs) finds a name also by its short one (WLAUNC~1 for wLaunchELF), another name
// than the guard judges, so every escaped name, a folder's above the last one too, is found by its exact bytes in its
// folder's listing (paths_exact_kind) before a command goes through it; a name the listing shows as its short one, as the
// driver does where its code page can't hold the long one, is that name. last says whether the path's last name is looked
// up too: not where the command looks it up itself. 0, -ENOENT when a folder lists none of those bytes, or a listing's
// error; 0 on another device, whose driver has one name for each entry.
int paths_exact_names(const struct paths_fs *fs, const char *text, const struct guard_path *path, int last);

// Moves the file or folder at from to the name to: a rename, or where the device has none, a file's copy and
// then the original's delete, once the device has room for the copy (-ENOSPC and nothing changed when it
// hasn't); a folder there gets -ENOTSUP. 0 or a negative errno.
int paths_move(const struct paths_fs *fs, const char *from, const char *to);

// Keeps the file at io as <io>.bak: an older .bak goes first. Where the device has no rename, the room for the
// copy (with the older .bak's given back) is checked before anything changes. 0 or a negative errno: -EBUSY, nothing
// changed, for a file on one cluster chain with its .bak or .part (paths_twin_busy), or an older .bak on one with its own
// (paths_remove_checked).
int paths_keep_as_backup(const struct paths_fs *fs, const char *io);

// PATH_COMMIT's swap: the file at io, if there is one, is kept as its .bak, then part takes its name; if that
// fails, the old file gets its name back. Where the device has no rename, the room for the whole change is
// checked first: a copy of the larger of the old file and part, with an older .bak's room given back (-ENOSPC,
// nothing changed). 0 or a negative errno; part stays on a failure. -EISDIR when a folder has the name, -ENOENT
// without a part.
int paths_replace(const struct paths_fs *fs, const char *io, const char *part);

// PATH_COMMIT's .part before its swap (paths_commit_part): it must hold exactly size bytes (-EPIPE otherwise, and it goes);
// -ENOENT without one, -EISDIR for a folder of its name. A file of 0 bytes has no chunk, so its commit (size 0) makes an
// empty .part first, where a .part another write left (not own, the .part of this connection's own transfer) goes for it:
// a commit of 0 bytes never takes the bytes this connection sent for an empty file. 0 when the .part is ready, or a
// negative errno; a .part an empty one couldn't replace stays as it was, and after -ESTALE (another memory card in the
// slot) nothing is touched. On the stick a .part on its name's cluster chain (a commit's last rename cut short) is never
// deleted, for a commit of 0 bytes nor for another size: -EBUSY, or the look's error, with nothing changed.
int paths_commit_ready(const struct paths_fs *fs, const char *part, u32 size, int own);

// PATH_COMMIT's swap (paths_replace), and after a failure its part goes, unless an old file was there and its name is
// missing now: the old file's way back failed too, so the part (the new file) stays beside the .bak (the old one), and
// neither is lost. A failure before anything changed, one whose old file got its name back, and any failure of a new
// file (no old one) delete the part, but for -ESTALE (another card in the slot: nothing there is touched), and but for a
// part on its name's cluster chain on the stick, whose swap paths_replace refuses (-EBUSY): it stays as it was
// (paths_remove_checked). paths_replace's status.
int paths_commit_part(const struct paths_fs *fs, const char *io, const char *part);

// PATH_COMMIT with PATHS_FLAG_CUT, before that swap: what has the name on a memory card is a copy cut short, as a commit
// whose last copy was cut leaves it, beside the .bak, the last whole version. It goes, so that the swap finds no old file:
// kept as the .bak it would take the whole one's place. 0 also where nothing has the name; -EINVAL off a card, where a
// file has its name only once it is whole; or a negative errno, with nothing changed.
int paths_drop_cut(const struct paths_fs *fs, const char *io);

// --- The new card file flag (docs/bay-protocol.md, "31: PATH_WRITE") ---

// Whether PATH_WRITE's and PATH_COMMIT's new card file flag takes path (paths_parse, PATHS_MADE_ON_CARD): a file on
// a memory card, not its root, in a place Free by what it is in each of its forms (guard_classify_place: no launcher's
// file, settings file or OPL's settings, nothing Never, nor a file at a multi-install card's root: paths_file_rule),
// with a name of at most PATHS_CARD_NAME_MAX bytes; then the card's question, as for every card change. 0; -EINVAL for
// another device or place; -ENAMETOOLONG; -ECANCELED without the confirmed flag, with the reason (GUARD_REASON_MAX
// bytes).
int paths_new_card_file(const struct guard_setup *setup, const struct guard_path *path, u32 flags, char *reason);

// The file the new card file flag writes straight to its name, from its first chunk until its commit: this connection's,
// as a .part is, so a failed chunk, a Cancel's PATH_DELETE and the connection's end remove it.
struct paths_new_file
{
    int open;               // a chunk made it, and its commit hasn't come
    u32 written;            // its bytes so far
    struct guard_path path; // as the command spelled it
};

// Whether path is the file *file is writing.
int paths_is_new_file(const struct paths_new_file *file, const struct guard_path *path);

// One chunk of a new card file into path's own name, through fs (as paths_write_part writes a .part): offset 0 makes the
// file, where nothing may have the name (-EEXIST) unless it is the file *file is writing, which starts again, and another
// file *file was writing is removed first (paths_drop_new; a card found swapped there is -ESTALE when path is on it, and
// left alone otherwise); a later chunk must be *file's (-EINVAL, nothing touched). 0,
// with *file tracking path; or a negative errno with the file removed, as paths_write_part removes a .part, but after
// -ESTALE (another card in the slot: the file of that name is that card's). A file a failure couldn't remove stays
// *file's, so the connection's end tries again.
int paths_write_new(const struct paths_fs *fs, struct paths_new_file *file, const struct guard_path *path, u32 offset,
                    const u8 *data, u32 length);

// PATH_COMMIT with the new card file flag: the file *file is writing at path, whose chunks each counted only once their
// close answered, must hold exactly size bytes (-EPIPE, and it goes); then it stays, no longer *file's. A file of 0 bytes
// has no chunk: its commit makes it, where nothing has its name (-EEXIST). Without a file *file is writing at path,
// -ENOENT; -ESTALE (another card) touches nothing.
int paths_commit_new(const struct paths_fs *fs, struct paths_new_file *file, const struct guard_path *path, u32 size);

// The end of *file's transfer without its commit: the connection's end, a Cancel's PATH_DELETE, or another transfer's
// start. The file's slot is looked at first (ready), as that other transfer may be on the other card: on a card swapped
// since (-ESTALE) nothing is touched. The file goes when its name still holds a file of the bytes this transfer wrote (one
// put there since by other means stays), and *file is cleared; a failure but -ESTALE keeps it *file's, so the connection's
// end tries again. 0, or the error looking or removing.
int paths_drop_new(const struct paths_fs *fs, struct paths_new_file *file);

// What PATH_TREE has counted under a path so far (docs/bay-protocol.md, "36: PATH_TREE").
struct paths_tree
{
    u64 files;
    u64 folders;
    u64 bytes;
    u32 left_out;  // places the PATH commands can't name: a name outside the rules for existing names, a path too long
    u32 big_files; // files of PATHS_BIG_FILE bytes or more, counted in files and bytes too
    int done;      // the walk ended
    enum guard_class class; // the strictest class a delete of the path gets, with its reason
    char reason[GUARD_REASON_MAX];
    char first_big[PATHS_PATH_BYTES]; // the first big file's path in the wire form, "" without one
    // The request's path text, which a "go on" names again; the path's text with its names' bytes (guard_format, without
    // a root's last '/'), each place inside judged under it; and whether the walk goes on.
    char text[PATHS_PATH_BYTES];
    char wire[GUARD_PATH_MAX + 1];
    int open;
};

// Starts PATH_TREE's count of path (paths_parse, as spelled for the command), whose text text is the request's: kind is
// 1 for a file of size bytes, 2 for a folder or a root, at io (paths_io). It takes the class a delete of path gets
// (paths_delete_class, and for a file paths_file_rule) with its reason; with marked (read-only on the stick) Never, unless
// it is a file a delete only renames to its .bak. A file is counted whole and the count is done; a folder's walk starts
// (open). 0, or -ENAMETOOLONG.
int paths_tree_start(const struct guard_setup *setup, const char *text, const struct guard_path *path, const char *io,
                     int kind, u64 size, int marked, struct paths_tree *tree);

// Goes on with the count's walk, from where it was (the folder walks keep their place by depth and index): each place
// inside counts, a folder as one and a file with its bytes, one of PATHS_BIG_FILE or more as big too (the first one's
// path kept); a place the PATH commands can't name (a name outside the rules for existing names, or a path over 255 bytes
// once escaped), and so everything inside such a folder, counts only as left out. Each place is judged as a delete takes
// it along (paths_walk_class) until one is Never; the count goes on. pause, when not NULL, is asked after each place with
// the places counted in this call, and a non-zero answer pauses the walk there. 0, with done set when the walk ended, or a
// negative errno: either ends it, and closes the folder it read (fs's end_listing). A pause keeps it open, so the next
// call reads on from where the walk paused: opened again from its start at each reply, a folder of thousands of files
// took a reply for each file once that read alone took the reply's second.
int paths_tree_walk(const struct paths_fs *fs, const struct guard_setup *setup, struct paths_tree *tree,
                    int (*pause)(void *context, u32 places), void *context);

// What a PATH_TREE request with go_on (0 starts a count, 1 goes on with one) and text does: 1 to go on with the walk, which
// must be open and of that text, 0 to start one; -EINVAL for a "go on" without such a walk, or another go_on.
int paths_tree_go_on(const struct paths_tree *tree, const char *text, u32 go_on);

// Any other command ends the walk: the next "go on" gets -EINVAL, and Loadout starts the count again.
void paths_tree_end(struct paths_tree *tree);

// PATH_TREE's reply (PATHS_TREE_REPLY_BYTES) from the count so far.
void paths_tree_reply(const struct paths_tree *tree, u8 *out);

// --- Memory cards (docs/bay-protocol.md, "37: CARD_INFO" and "38: CARD_FORMAT") ---

// What is in a slot, as CARD_INFO gives it.
#define PATHS_CARD_NONE 0
#define PATHS_CARD_PS2 1         // a formatted PS2 memory card
#define PATHS_CARD_UNFORMATTED 2 // a PS2 memory card not formatted
#define PATHS_CARD_PLAYSTATION 3
#define PATHS_CARD_OTHER 4
// CARD_INFO's reply: for slot 1, then slot 2, u32 kind, free KB, size KB (0 when not known) and flags.
#define PATHS_CARD_INFO_BYTES 32
// A CARD_INFO flag: another card was put in, or a card where there was none, since the connection's setup was found.
#define PATHS_CARD_SWAPPED 0x1u
// CARD_FORMAT's request: u32 flags (the confirmed one only), u32 slot (0 or 1).
#define PATHS_CARD_FORMAT_BYTES 8

// The kind of card in a slot (PATHS_CARD_*) by libmc's mcGetInfo: its result and the card's type (libmc's sceMcType*).
// MCMAN may answer -2 for an unformatted card only at the first look after it is put in, and 0 after, so *unformatted
// keeps what the last -1 (formatted) or -2 said, until the slot is empty or holds another kind. -EIO for a PS2 card
// whose look failed otherwise (such as its free count).
int paths_card_kind(int result, int type, int *unformatted);

// What a slot held at its last look that answered (paths_card_seen).
#define PATHS_HELD_NONE 0
#define PATHS_HELD_CARD 1        // a formatted PS2 card, or another kind
#define PATHS_HELD_UNFORMATTED 2 // a PS2 card that isn't formatted

// Whether mcGetInfo's result says another card is in the slot than at the look before, which held held (PATHS_HELD_*):
// -1 (a formatted card put in); -2 (an unformatted one put in) but where an unformatted card was, as MCMAN may answer
// -2 at every look of such a card, and two unformatted cards hold nothing to tell apart; or a card (0) where there was
// none. A card taken out (-10 and less) is no swap, as every command answers -ENODEV without one.
int paths_card_swapped(int held, int info_result);

// The swap sign of each slot (0 for memory card 1, 1 for memory card 2) during one connection.
struct paths_cards
{
    int seen[2];    // the slot's first look of the connection was taken: the baseline
    int held[2];    // what the slot held at its last look that answered (PATHS_HELD_*)
    int swapped[2]; // the sign, kept until the connection ends
};

// Takes a look at slot (mcGetInfo's result, and the kind paths_card_kind made of it): the connection's first is the
// baseline (the setup takes it before it reads the cards), each later one sets the sign when paths_card_swapped says so,
// and each keeps what the slot holds. A look that failed (kind < 0) says nothing and changes nothing. Once set, the sign
// stays.
void paths_card_seen(struct paths_cards *cards, int slot, int info_result, int kind);

// Another card is in slot, as a card operation found (MCMAN's -1) or a listing showed: the slot gets the sign, when it
// has its baseline (before, nothing was read from the card in this connection).
void paths_card_changed(struct paths_cards *cards, int slot);

// A memory card file operation's status in slot as an errno (paths_card_status). MCMAN answers -1 once, to whichever
// operation or look comes first after another card was put in, so a -1 here is the slot's swap sign
// (paths_card_changed) and -ESTALE.
int paths_card_op_status(struct paths_cards *cards, int slot, int status);

// Whether a command may change something on device: -ESTALE on a memory card whose slot has the swap sign, else 0.
int paths_card_stale(const struct paths_cards *cards, enum guard_device device);

// Whether CARD_FORMAT takes the card a look found in slot (kind, PATHS_CARD_*): 0 for a PS2 card, formatted or not, not
// swapped; -ENODEV for no card, a PlayStation card or another kind; -ESTALE for a swapped one; a failed look's error.
int paths_card_formattable(const struct paths_cards *cards, int slot, int kind);

// The connection's end: every slot's sign and baseline go.
void paths_cards_forget(struct paths_cards *cards);

// --- The USB stick's mark (docs/bay-protocol.md, "The USB stick's mark") ---

// What tells one stick from another, as its driver's LOADOUT_FATFS_MARK gives it without counting anything
// (third_party/ps2sdk-bdmfs-fatfs/include/loadout-fatfs.h): the volume's clusters, the bytes in a cluster and its serial
// number, which a PC's format writes. All 0 for no stick: a FAT volume has at least one cluster.
struct paths_mark
{
    u32 clusters;
    u32 cluster;
    u32 serial;
};

// The stick during one connection: the mark of its first look and the swap sign.
struct paths_stick
{
    int seen;               // the connection's first look was taken: the baseline
    struct paths_mark mark; // the baseline's mark, all 0 when no stick was there
    int swapped;            // the sign, kept until the connection ends
};

// PLACE_SPACE's count of the stick's free clusters as Loadout left it, cut short (paths_stick_count): kept for the next ask,
// in any connection, which goes on from there while the stick is the same and its driver's change count hasn't moved.
struct paths_count
{
    int kept;               // a count cut short is kept
    struct paths_mark mark; // of this stick
    u32 since;              // the driver's change count its first call answered
    u32 done;               // the sectors of the FAT counted
    u32 free;               // the free clusters among them
};

// Takes a look at the stick's mark, clusters 0 for no stick there: the connection's first look is the baseline, and a
// later one with another mark (another stick, or a stick where there was none) sets the sign, which stays until the
// connection ends (paths_stick_forget), whatever later looks find. A stick taken out is no swap, as every command answers
// -ENODEV without one; the same stick put back is the same mark. -ESTALE while the sign is set, else -ENODEV with no stick
// there now, else 0.
int paths_stick_swapped(struct paths_stick *stick, u32 clusters, u32 cluster, u32 serial);

// A look whose mark couldn't be read: at the baseline the sign, as nothing then tells whether the stick is the one the
// setup was read from; later, nothing (the command that looked answers the look's error).
void paths_stick_unread(struct paths_stick *stick);

// A count cut short goes (count may be NULL): a change on the stick follows, or a look didn't find its stick.
void paths_count_drop(struct paths_count *count);

// The connection's end: the baseline and the sign go.
void paths_stick_forget(struct paths_stick *stick);

// The sectors of its FAT (exFAT: of its allocation bitmap) one call of the driver's LOADOUT_FATFS_ROOM counts at most for
// PLACE_SPACE: 4 MiB, about 10 seconds at the 0.4 MB/s the PS2 reads a stick, so a count is stamped as progress for
// Loadout Bay's watchdog (upgrade.h) well within its 10 minutes even on a stick 40 times slower, and a count Loadout left
// stops within that (paths_stick_count). The driver keeps a whole count in FatFs, which answers at once from then on, kept
// up to date by every change: one made in one call (a FAT of up to that many sectors: FAT32 of a million clusters, any
// exFAT stick's bitmap of up to 32 million), and one made in steps with no change on the stick since their first.
#define PATHS_STICK_STEP 8192u

// What LOADOUT_FATFS_ROOM tells of the volume: its mark, its free clusters (so far, while a count goes on) and the driver's
// change count.
struct paths_volume
{
    struct paths_mark mark;
    u32 free;
    u32 changes;
};

// One call of the driver's LOADOUT_FATFS_ROOM, as paths_stick_count makes it: at most sectors of the FAT counted from
// done on, the free clusters before them free, since the change count the count's first call answered; 0 once the count
// is whole, else the sectors counted so far, with the volume in *volume; or a negative errno.
typedef int (*paths_room_call)(void *context, u32 sectors, u32 done, u32 free, u32 since, struct paths_volume *volume);

// Whether nobody waits for PLACE_SPACE's answer any more: Loadout's connection closed. Asked before each call of a count.
typedef int (*paths_gone_call)(void *context);

// The stick's free clusters into *free_clusters, mark being the stick a look has just found. room is called with
// PATHS_STICK_STEP sectors from 0 on, or from where *count stopped when it was kept of this stick, again with what each
// answer counted and the change count the first answered until one answers the count whole; each answer must tell mark
// (else the sign is noted and the answer is -ESTALE, as the stick changed while it was counted), at most mark's clusters
// free, and from the second call on more sectors than the call before and at most PATHS_STICK_STEP more, within the most
// sectors a table of the volume's clusters can take (else -EIO, as a count that doesn't move on would keep Loadout Bay's
// watchdog quiet for good). An answer whose change count isn't the first one's, as after a change on the stick between
// two asks, starts the count again from 0, once (-EIO the second time). Each answer that moved on is progress for the
// watchdog (upgrade_progress). Before each call, gone (when not NULL) is asked whether Loadout still waits: once it has
// left, the count stops there with -ECANCELED, what it counted kept in *count for the next ask, in any connection, so
// Loadout Bay serves again within a step and no count is made twice. The driver keeps a whole count (PATHS_STICK_STEP);
// Loadout Bay keeps only one cut short. 0, -ESTALE, -EIO, -ECANCELED or room's error.
int paths_stick_count(struct paths_stick *stick, struct paths_count *count, const struct paths_mark *mark,
                      paths_room_call room, paths_gone_call gone, void *context, u32 *free_clusters);

// Whether a file of size bytes fits in the free units of a stick or partition (its clusters or zones, unit bytes each)
// and those a file of given_back bytes takes until it is deleted: 1 or 0, 0 also for a unit that isn't known.
int paths_fits(u32 size, u32 given_back, u32 unit, u32 free_units);

// What a command does before it touches its path, on the console, so that the order runs on the PC too.
struct paths_steps
{
    // Whether path's device is there; a memory card's slot is looked at, and with change a swapped card is -ESTALE. 0 or a
    // negative errno.
    int (*ready)(const struct guard_path *path, int change);
    // Whether an install is open.
    int (*busy)(void);
    // The connection's setup, found when it isn't known (paths_find_setup). 0 or a negative errno.
    int (*setup)(void);
    // A look at a memory card slot (paths_card_seen), the swap sign's baseline with baseline: what is there (PATHS_CARD_*),
    // or a negative errno when the look fails.
    int (*look)(int slot, int baseline);
    // Reads the setup, a read that meets MCMAN's -1 setting its slot's sign (paths_card_changed). 0 or a negative errno.
    int (*detect)(void);
    // Finds each escaped name of path on the USB stick by its exact bytes, the last one too with last (paths_exact_names).
    // 0 or a negative errno.
    int (*exact)(const char *text, const struct guard_path *path, int last);
    // The USB stick's mark, by its driver's LOADOUT_FATFS_MARK: 0 with it in *mark, -ENODEV for no stick, or another
    // negative errno when it can't be read.
    int (*mark)(struct paths_mark *mark);
    // The connection's stick: its baseline and sign.
    struct paths_stick *stick;
    // PLACE_SPACE's count cut short, kept between connections; NULL for none.
    struct paths_count *count;
};

// A look at the USB stick (steps->mark), noted in steps->stick: paths_stick_swapped's answer (-ESTALE, -ENODEV or 0), or
// the look's error (paths_stick_unread). The mark found goes into *mark when it isn't NULL, all 0 without one. A look that
// doesn't find the stick of the count steps->count keeps drops it (no stick, another, or one it can't read).
int paths_stick_look(const struct paths_steps *steps, struct paths_mark *mark);

// A command's path before it acts on it, in this order: text parsed (paths_parse: made, *exact when exact isn't NULL;
// -EINVAL), its names' lengths (paths_names_fit), its device and the setup (paths_find_device: change), on the stick
// names in UTF-8, as its driver gives every name (-ENOENT, as such a path names nothing there), its escaped names on the
// stick by their exact bytes (steps->exact), the last one only when exact is NULL, as a command that takes *exact looks
// it up itself, and the spelling it acts on (paths_spelling, with setup). 0, or the first negative errno.
int paths_prepare(const struct paths_steps *steps, struct paths_cards *cards, const struct guard_setup *setup,
                  const char *text, int made, int change, struct guard_path *path, int *exact);

// Finds the connection's setup: both slots are looked at before the cards are read (the baseline) and again after, as
// MCMAN tells another card put in once, to whichever look or operation comes first, and not at all to a file operation
// that goes on, so one put in after its slot was read would be used up by the command's own first open. A slot whose look
// failed here gets the swap sign, as nothing then tells whether its card is the one the setup was read from. The USB
// stick's mark is taken the same way, before the setup is read (the baseline) and again after (paths_stick_look). The
// detect's status.
int paths_find_setup(const struct paths_steps *steps, struct paths_cards *cards);

// Whether the connection's setup, when known, is kept for the next command: always, but when it was found with no USB
// stick (found_stick 0, its root didn't open) and one is there now (stick_there, asked only then). The stick's drivers
// load last since 0.12.0-dev.259, and a stick appears a moment after them, so a Connect in Loadout Bay's first seconds
// may find the setup before the stick; the setup is then found again with it, its launchers' files and all.
int paths_setup_kept(int known, int found_stick, int (*stick_there)(void));

// A command's device and setup, in this order: the device (ready), no install open (-EBUSY), the setup, and for a command
// that changes something (change) the swap sign of path's slot once more, as finding the setup may have set it (-ESTALE);
// on the USB stick another look at its mark (paths_stick_look: -ESTALE for a stick swapped since the setup's look, -ENODEV
// for one taken out, or the look's error), before which a count of its free clusters cut short goes (paths_count_drop).
// 0, or the first negative errno.
int paths_find_device(const struct paths_steps *steps, struct paths_cards *cards, const struct guard_path *path,
                      int change);

// PATH_TREE's look at the USB stick its count reads, for a path there (nothing elsewhere: 0): as the count starts
// (going_on 0), the stick's mark (paths_stick_look) goes into *mark; at each "go on", before its folder is read on or
// a next one opened, the stick must give that mark again, else -ESTALE, which ends the count, as the folder the reply
// before left open, or the next one it opens, would be another stick's. A read takes a stick swapped since the
// connection's first look as it is (the look notes the sign for the changes). -ENODEV without a stick, or the look's
// error.
int paths_tree_stick(const struct paths_steps *steps, const struct guard_path *path, int going_on,
                     struct paths_mark *mark);

// --- The file a transfer on the USB stick keeps open (docs/bay-protocol.md, "30: PATH_READ" and "31: PATH_WRITE") ---

// FatFs follows a file's cluster chain from its start at each open and at each seek back (f_lseek), so a chunk opened at 1 GB
// of a FAT32 stick with 4 KiB clusters first reads about 2,000 sectors of its FAT: seconds a chunk. On the stick a transfer
// keeps its file open between its chunks instead: a PATH_READ of the same path at the offset the last one ended at, and a
// PATH_WRITE of this connection's .part at its size so far, go on with it. Every other command, another path or offset, a
// commit, any error and the connection's end close it first (paths_end_transfer), as this FatFs locks no file: a rename or
// delete of a file still open would have its folder entry written over by its close. The hard disk and the memory cards open
// and close the file at each chunk, as before.

// A write closes its .part once this many bytes went in since it opened it, so FatFs writes its folder entry (its size and
// first cluster), and the next chunk opens it again: a PS2 that goes off meanwhile leaves at most this much of the stick's
// room in clusters no folder entry counts, which only a PC's check of the stick gives back.
#define PATHS_STICK_STRETCH (16ull << 20)

// The longest name of a file on the stick fileXio opens, with ".part": "mass0:/", 255 bytes, ".part" and the NUL.
#define PATHS_TRANSFER_IO_BYTES (8 + GUARD_PATH_MAX + sizeof(PATHS_PART))

struct paths_transfer
{
    int handle;                       // the file kept open, -1 for none
    int writing;                      // 1: this connection's .part, written; 0: a file, read
    char text[PATHS_PATH_BYTES];      // the request's path text, which a chunk that goes on names again
    char io[PATHS_TRANSFER_IO_BYTES]; // the name fileXio opened
    struct paths_mark mark;           // the stick the file was opened on
    u64 position;                     // where the next chunk goes on: the bytes read so far, or the .part's size
    u64 since_open;                   // a write's bytes since it opened the .part
    u64 stretch;                      // a write closes the .part once since_open reaches this: PATHS_STICK_STRETCH
    int made;                         // the last chunk written began a .part: one of its name that is there is its own
};

// Whether a PATH_READ (writing 0) or PATH_WRITE (writing 1) of the path text at offset goes on with the file *kept keeps
// open: one is open, for the same command and the same text byte for byte, and offset is where its last chunk ended.
int paths_transfer_goes_on(const struct paths_transfer *kept, int writing, const char *text, u64 offset);

// What a chunk that goes on with *kept's file (paths_transfer_goes_on) does before it touches it, in this order: its text
// parsed and its device and the setup found as paths_prepare does it (paths_find_device, with change for a write: -ENODEV for
// a stick taken out, -EBUSY while an install is open, and for a write -ESTALE for a stick swapped since the connection's first
// look), in UTF-8, and its spelling, but none of its names looked up in their folders (steps->exact), nor its kind, as the
// handle is the entry those looks found; then the name fileXio opens must be the kept file's (else PATHS_TRANSFER_ANEW: the
// path names another file now, and the request is made as any other once the kept file is closed). A write is then judged as
// every chunk is (paths_write_name, and paths_write_class's status with flags: -EACCES, -ECANCELED with the reason in reason,
// GUARD_REASON_MAX bytes); a read looks at the stick (paths_tree_stick): another stick than the one the file was opened on is
// -ESTALE, none -ENODEV. 0 with *path, PATHS_TRANSFER_ANEW, or a negative errno.
#define PATHS_TRANSFER_ANEW 1
int paths_transfer_check(const struct paths_steps *steps, struct paths_cards *cards, const struct guard_setup *setup,
                         struct paths_transfer *kept, u32 flags, struct guard_path *path, char *reason);

// Closes the file *kept keeps open, if one is, so it is kept no more. A .part whose close failed (its folder entry, with its
// size, may not be on the stick) goes, as a failed chunk's does: only on the stick it was written on (paths_stick_look finds
// kept->mark; another stick, none, or one that can't be read keeps everything), and never one on its name's cluster chain
// (paths_remove_checked). A read's file is the user's own, never deleted, whatever its close answers. *removed (when not
// NULL) is 1 when the .part went, so its transfer is over; a .part that stays is still the connection's, which deletes it
// once the same stick is back. A write's close status: 0 also with no file open, and for
// a read.
int paths_transfer_end(const struct paths_steps *steps, const struct paths_fs *fs, struct paths_transfer *kept,
                       int *removed);

// One PATH_READ chunk of the file at io: up to length bytes (at most PATHS_CHUNK_MAX) from offset into out. A chunk at the
// file *kept keeps open, at offset, reads on with no open and no seek; any other opens the file at offset (fs's open_read),
// after the caller ended *kept's transfer (paths_transfer_end; a file still open is closed here). With keep (the stick), a
// chunk that read all it asked keeps the file open in *kept for the next one, kept->text and kept->mark as the caller set
// them; one that read fewer bytes, or failed, closes it, as FatFs keeps a failed read's error on its handle and every later
// read would give 0 bytes. Without keep, the file is opened and closed for each chunk. The bytes read, or a negative errno.
int paths_read_on(const struct paths_fs *fs, struct paths_transfer *kept, int keep, const char *io, u64 offset, u32 length,
                  u8 *out);

// One PATH_WRITE chunk into the .part at part, as paths_write_part writes it, through *kept. With keep (the stick) the .part
// stays open for the next chunk: one at the .part *kept keeps open, at its size so far, of this connection's own transfer
// (own), writes on with no open and no look at the size; it is closed once kept->stretch bytes went in since its open, and
// opened again by the next chunk. A chunk that doesn't go on opens it as paths_write_part does, after the caller ended *kept's
// transfer (paths_transfer_end; a file still open is closed here). Any failure closes it and deletes the .part, as
// paths_write_part's: -ENOSPC for a short write whose close works, the write's error, a failed close's error. Without
// keep, paths_write_part. 0, or a negative errno.
int paths_write_on(const struct paths_fs *fs, struct paths_transfer *kept, int keep, const char *part, u32 offset,
                   const u8 *data, u32 length, int own);

// PATH_READ's chunk of text at offset through *kept, the stick's file stick (paths.c's paths_read): one that goes on with the
// file kept open (paths_transfer_goes_on) is checked (paths_transfer_check) and read on (paths_read_on), *taken 1, and any
// failure closes the file (paths_transfer_end). Otherwise *taken is 0 and *kept is left as it is: the caller closes it and
// makes the request as any other (PATHS_TRANSFER_ANEW too). The bytes read, or a negative errno.
int paths_read_kept(const struct paths_steps *steps, struct paths_cards *cards, const struct guard_setup *setup,
                    const struct paths_fs *stick, struct paths_transfer *kept, const char *text, u32 offset, u32 length,
                    u8 *out, int *taken);

// PATH_WRITE's chunk of text at offset through *kept (paths.c's paths_write), own_file the file whose .part this connection's
// transfer writes (NULL for none): as paths_read_kept, but it goes on only with own_file's .part (paths_is_own_file), is
// judged as every chunk (paths_transfer_check with flags, reason filled on a refusal) and written on (paths_write_on).
// *over is 1 when the transfer is over, its .part gone as a failed chunk's: the chunk's write or the stretch's close failed,
// or the close of the .part a refusal closes did and the .part went (paths_transfer_end). A refusal before the write
// (-ENODEV, -EBUSY, -ESTALE, the guard's) keeps the .part, closed, for a later chunk, which opens it again; so does one
// whose close failed with no stick there or another, the .part still the connection's. 0, or a negative errno.
int paths_write_kept(const struct paths_steps *steps, struct paths_cards *cards, const struct guard_setup *setup,
                     const struct paths_fs *stick, struct paths_transfer *kept, const struct guard_path *own_file,
                     const char *text, u32 flags, u32 offset, const u8 *data, u32 length, char *reason, int *taken,
                     int *over);

// CARD_INFO's reply (PATHS_CARD_INFO_BYTES) from each slot's kind and free KB, and the swap sign; the size is 0, as the
// BIOS's MCSERV doesn't tell it.
void paths_card_info_reply(const int kind[2], const u32 free_kb[2], const struct paths_cards *cards, u8 *out);

// A CARD_FORMAT request: exactly PATHS_CARD_FORMAT_BYTES, no flag but the confirmed one, and slot 0 or 1. 0 with *flags
// and *slot, or -EINVAL.
int paths_card_request(const u8 *payload, u32 length, u32 *flags, u32 *slot);

// Whether the memory card in slot (0 or 1) may be formatted, by a fresh listing of its top folder (and of SYS-CONF and
// BOOT in it) through fs: refused for anything the PS2 starts from or that stops it starting, each region's
// B?EXEC-SYSTEM (ProtoPwn's file included) and B?EXEC-DVDPLAYER, a launcher's settings file (SYS-CONF/FREEMCB.CNF,
// FREEHDB.CNF, OSDMENU.CNF and PS2BBL.INI, PS2BBL.INI at the root, BOOT/CONFIG.INI, BOOT/FUNTUNA.CNF), SYS-CONF's
// drivers, programs, .dat files (a multi-install's) and osdsys.bin, the PS2BBL folder and the icon-exploit folders
// (OPENTUNA, FORTUNA, BXEXEC-OPENTUNA, BXEXEC-FUNTUNA), each name in any case; for what setup found on that card (a
// multi-install, an icon exploit, a system-update folder), first; for a driver a launcher loads or a launcher settings
// file the setup names on it, while it is there; and for a top folder or a folder in it that can't be listed. Only a card
// the slot holds as unformatted (*unformatted) whose top folder answers MCMAN's not-formatted (PATHS_NOT_FORMATTED) holds
// nothing to list: it is allowed, unless the setup read a launcher's settings from that slot's card, which then was
// another (-ESTALE). A card held as unformatted whose top folder lists, even empty, is another card too: -ESTALE, and
// *unformatted is cleared. A listing that answers -ESTALE (another card put in) gives it too. B?DATA-SYSTEM, saves and
// the folders other tabs own (OPL, APPS) don't stop it. 0, -EACCES with the reason (GUARD_REASON_MAX bytes), -ESTALE, or
// -EINVAL for another slot.
int paths_card_format_rule(const struct paths_fs *fs, const struct guard_setup *setup, int slot, int *unformatted,
                           char *reason);

// Seconds since 2000-01-01 00:00 UTC of a PFS time (unused, second, minute, hour, day, month, then the
// year in two bytes, little-endian), which the PS2's clock keeps in Japan's time (UTC+9). 0 for a time
// before 2000 or one that isn't a date.
u32 paths_seconds(const u8 time[8]);

// The card's time (sceMcStDateTime: unused, second, minute, hour, day, month, the year in two bytes, little-endian) of
// seconds since 2000-01-01 00:00 UTC, in Japan's time as the PS2's clock keeps it: paths_seconds' way back.
void paths_card_time(u32 seconds, u8 time[8]);

// --- PATH_SETINFO (docs/bay-protocol.md, "39: PATH_SETINFO") ---

// Whether PATH_SETINFO may set path's times and mode (paths_parse, an existing name): -ENOTSUP off a memory card; -EINVAL
// for the card's root, or a mode with a bit outside PATHS_CARD_PERMISSIONS; with a mode (not 0), -EACCES unless the place
// is Free by what it is, judged as a delete takes it along (a launcher's file, a settings file, a Never place, a folder the
// launchers' lists name something inside), as the mode decides whether it, and all a folder holds, can be read; else the
// guard's status of writing path (paths_classify, the card's question included): -EACCES for a Never place, -ECANCELED
// without the confirmed flag, with the reason (GUARD_REASON_MAX bytes), or 0. Times alone are judged as a write.
int paths_setinfo_rule(const struct guard_setup *setup, const struct guard_path *path, u32 mode, u32 flags, char *reason);

// PATH_SETINFO's rule once the entry at path is found, kind 1 a file or 2 a folder: paths_found_rule's -EACCES first,
// whatever the flags say, then paths_setinfo_rule's status. The command asks paths_setinfo_rule with the confirmed flag
// before it looks for the entry, so a Never place, a bad mode and the root are refused before anything is read.
int paths_setinfo_found(const struct guard_setup *setup, const struct guard_path *path, int kind, u32 mode, u32 flags,
                        char *reason);

// For a mode on the folder at io (as paths_io gives it) whose path is path: everything inside it, on a fresh listing
// through fs, judged as the folder's delete takes it along (paths_walk_classify), must be Free, as the fixed rules' drivers
// (FreeMcBoot's, PS2BBL's) and the files an icon exploit or OpenTuna starts are named in no list. 0, -EACCES with the
// first protected place's reason, or a listing's error.
int paths_setinfo_inside(const struct paths_fs *fs, const struct guard_setup *setup, const struct guard_path *path,
                         const char *io, char *reason);

// The mode PATH_SETINFO gives an entry whose mode is now: its own bits, but the permission ones, which mode gives.
u16 paths_card_mode(u16 now, u32 mode);

// Whether ELF_SAVE may write over start_path, this copy's argv[0]: it must be Loadout Bay's own file,
// named loadout-bay.elf or in OPL's APPS/Loadout-Bay, on the hard disk or the USB stick (mass: or mass0:),
// and the guard's boot rules must not call it Never (Confirm is fine for this file). 0 or -EPERM.
int paths_save_target(const struct guard_setup *setup, const char *start_path);

// --- On the console ---

// The CONSOLE_INFO text (setup.h), without a NUL, into out, which has room for SETUP_INFO_MAX bytes.
int paths_console_info(u8 *out, u32 *out_length);

// paths_twin_busy for the file at io on the USB stick (fileXio's form, mass: or mass0:), for ELF_SAVE (upgrade.c).
int paths_stick_twin_busy(const char *io);

// Every command on a memory card or the stick first finds its device: no card, an unformatted one or another
// kind of card, and no stick, are -ENODEV. A command that changes something on a memory card whose slot has the swap
// sign (paths_card_seen, and MCMAN's -1 to any operation on the card, the setup's reads included) gets -ESTALE until the
// connection ends; the operation that met the -1 gets it too.

// Up to PATHS_LIST_PAGE entries of the folder at path, from the first-th on; *total counts them all.
// Names that can't be a path segment are left out, and with PATHS_FLAG_ALL_NAMES only those paths_list_add leaves out.
// On a memory card each entry also gets its mode, from mcGetDir (paths_list_mode), 0 where the card's driver gives none.
int paths_list(const char *path, u32 flags, u32 first, u8 *out, u32 *total, u32 *count);

// PATH_CLASS's reply: the class a PATH_WRITE of path gets (u32), then its reason.
int paths_class(const char *path, u8 *out, u32 *out_length);

// Up to length bytes (at most PATHS_CHUNK_MAX) of the file from offset on. The bytes read, or a negative errno. On the
// stick the file stays open for the next chunk at the offset this one ended at (paths_read_on, paths_transfer_check).
int paths_read(const char *path, u32 offset, u32 length, u8 *out);

// Writes a chunk into <name>.part at offset, which must be the .part's size so far; offset 0 starts it
// again. A failed or short write deletes the .part. reason is filled on -EACCES and -ECANCELED. The .part is
// this connection's until its commit (paths_delete, paths_close). With PATHS_FLAG_NEW_CARD_FILE the chunk goes straight
// to the name of a new file on a memory card, which may be odd (PATHS_MADE_ON_CARD; paths_new_card_file, paths_write_new),
// and is the connection's as its .part would be. On the stick the .part stays open for the next chunk (paths_write_on).
int paths_write(const char *path, u32 flags, u32 offset, const u8 *data, u32 length, char *reason);

// When <name>.part holds exactly size bytes: flushes it, keeps the old file as <name>.bak (replacing an
// older .bak), puts the .part in its place, and flushes the partition (paths_replace). -EPIPE for another size.
// With PATHS_FLAG_NEW_CARD_FILE, paths_commit_new; with PATHS_FLAG_CUT the .bak stays as it is (paths_drop_cut), and the
// two together are -EINVAL. The file a transfer on the stick keeps open is closed first, whatever
// the path (paths_end_transfer), so the size is read of the closed file; a close of this commit's own .part that failed
// answers the close's error, the .part gone on the stick it was written on (paths_transfer_end).
int paths_commit(const char *path, u32 flags, u32 size, char *reason);

// PATH_SETINFO: sets the created and modified times and the
// permission bits (mode, PATHS_CARD_PERMISSIONS only, 0 to leave them) of a file or folder on a memory card with libmc's
// mcSetFileInfo, judged as a write of the path, and a mode only where the place, and all a folder holds, is Free
// (paths_setinfo_rule, paths_setinfo_inside); the entry's other mode bits stay. -ENOTSUP off a memory card, -ENOENT for
// nothing there. reason is filled on -EACCES and -ECANCELED.
int paths_setinfo(const char *path, u32 flags, u32 created, u32 modified, u32 mode, char *reason);

// Makes a folder; one that is already there is 0. Its parent must be there. On a memory card its name may be odd
// (PATHS_MADE_ON_CARD).
int paths_mkdir(const char *path, u32 flags, char *reason);

// Deletes a file, or a folder with everything in it (see paths_delete_class and paths_walk_delete). The .part
// this connection's last PATH_WRITE started and didn't commit goes without a yes: its write was judged with it; and so
// does the new card file a PATH_WRITE with the flag is writing (paths_drop_new). With PATHS_FLAG_STEPS out gets the reply
// (paths_delete_reply), also beside an error once a folder's delete began, and a folder's delete pauses after a few
// seconds: PATHS_FLAG_GO_ON then goes on with it, after a look at the device, as every change takes (another memory card or
// USB stick is -ESTALE), and at the setup: one looked for again since is -ESTALE, as the one before judged the folder.
int paths_delete(const char *path, u32 flags, char *reason, u8 *out, u32 *out_length);

// Every command but PATH_DELETE ends a folder's delete that paused (control.c), as it may walk or change folders itself:
// what is left stays. Nothing without one.
void paths_delete_stop(void);

// Renames a file or a folder within its folder (-EXDEV otherwise); both names, and everything a folder
// holds, are judged. -EEXIST when the new name is taken. On a memory card a file is copied (paths_move) and a
// folder gets -ENOTSUP.
int paths_rename(const char *from, const char *to, u32 flags, char *reason);

// PATH_TREE: with go_on 0 starts the count of what is under the path (a file, a folder, or a partition's or device's root),
// with go_on 1 goes on with the count of the same path; it walks for about a second, then writes the reply
// (PATHS_TREE_REPLY_BYTES) into out with what it has counted. An escaped last name is found by its exact bytes. On the USB
// stick each "go on" first looks for the stick the count began on (paths_tree_stick): another ends it with -ESTALE.
int paths_tree(const char *path, u32 go_on, u8 *out, u32 *out_length);

// Every command but PATH_TREE ends PATH_TREE's walk first (control.c), as it may walk or change folders itself.
void paths_tree_stop(void);

// Every command but PATH_READ, PATH_WRITE and PATH_COMMIT closes the file a transfer on the stick keeps open first
// (control.c, beside paths_tree_stop), as it may change or unmount what the file is on, and a command those three can't
// parse closes it too; they close it themselves when they don't go on with it (paths_transfer_end: a .part whose close
// failed goes on the stick it was written on, and its transfer is over; else it stays the connection's .part).
void paths_end_transfer(void);

// CARD_INFO: looks at both slots, which takes the swap sign's news, and writes the reply (PATHS_CARD_INFO_BYTES) into
// out. A slot's sign counts only once the connection's setup was found.
int paths_card_info(u8 *out, u32 *out_length);

// CARD_FORMAT of slot (0 or 1, paths_card_request): -ENODEV with no PS2 card there, -ESTALE for one swapped since the
// setup was found (paths_card_formattable), -EACCES or -ESTALE by paths_card_format_rule on a fresh listing (its -ESTALE
// is the slot's swap sign too), -ECANCELED without the confirmed flag (reason filled for both refusals); the slot is
// looked at again just before mcFormat, so a card put in while it was listed is -ESTALE too. After the format the setup
// is forgotten, so the next command finds it again.
int paths_card_format(u32 flags, u32 slot, char *reason);

// Whether ELF_SAVE may write over start_path (paths_save_target), with the setup found as for a PATH
// command, and on the USB stick another look at its mark (-ESTALE for a stick swapped since the connection's first look,
// -ENODEV for none). A stick swapped before the connection, between the start of the copy that runs and Loadout's
// Connect, is the connection's baseline, so ELF_SAVE writes at the same path there, as before 0.12.0-dev.265. 0, -EPERM,
// or -EBUSY while an install has the disk.
int paths_save_allowed(const char *start_path);

// At the end of a connection: closes the file a transfer on the stick keeps open (paths_end_transfer), then deletes the
// .part a transfer left without its commit, and a new card file too (paths_drop_new), forgets the setup and unmounts the
// partition, with PFS flushed.
void paths_close(void);

// After a command that answered status: for -EIO, or another error the mounted partition keeps (files_error_kept), it is
// unmounted, so that the next command mounts it afresh, with the folder walks' open folder closed first.
void paths_after_error(int status);

#endif
