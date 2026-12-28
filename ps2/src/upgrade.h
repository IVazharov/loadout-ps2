// A new version of Loadout Bay, sent by Loadout over the network. It is started
// from memory, and once it runs, Loadout sends it again to be saved over the
// file this copy was started from. A copy started so that no PC greets gives the
// saved one back by itself (the way back, below). docs/bay-protocol.md describes
// the commands.

#ifndef LOADOUT_UPGRADE_H
#define LOADOUT_UPGRADE_H

#include <stddef.h>
#include <tamtypes.h>

#define UPGRADE_MAX_BYTES (8u * 1024u * 1024u)
// The run tag: up to 16 letters, digits, or dashes, NUL-padded on the wire.
#define UPGRADE_TAG_BYTES 16
// Room for a start path (argv[0]), with its NUL.
#define UPGRADE_PATH_BYTES 256

// The way back. A copy started with ELF_RUN (it has a run tag) starts the file in its argv[0] again, the saved Loadout
// Bay, which ELF_RUN gives the new copy as its argv[0], when no PC has greeted it within this many seconds of its start
// (upgrade_init). So a new Loadout Bay whose network never comes up, or whose driver never returns from its start in a
// group of modules after the one that holds the saved file's device (the USB stick's drivers for a Bay saved on the hard
// disk; the network adapter's and the hard disk's for one saved on the stick: the limits below), gives the saved one back
// by itself. Loadout greets the copy it started within about 100 seconds (BayUpgrade.cs).
//
// The saved copy is read into memory and checked once, as the new copy starts, while nothing new runs: right after the
// group of modules that holds its file's device, before the groups after it (upgrade_way_back_read_after, main.c): from
// the hard disk after the hard disk's modules and before the stick's; from the stick after the stick's, before the
// network adapter's and the hard disk's; from PCSX2's host: before them all. Starting it is then the IOP's reset and the
// start from memory alone, with no file read. A copy saved on a memory card is read only when it is to be started
// (upgrade_way_back_early). One that can't be read or checked turns the way back off: the new copy stays as it is, never
// worse than without a way back.
//
// The limits: a driver that never returns from its start in the group that holds the saved file's device, or in a group
// before it, keeps the saved copy from being read, so there is no way back from it: for a copy saved on the hard disk,
// the network adapter's and the hard disk's drivers; for one saved on the stick, the new copy's own USB drivers, with
// which it is read (one that fails, or a stick that doesn't appear within 5 seconds, turns the way back off). Nor from an
// IOP crash or an EE crash, which stop the way back with the rest; and should the IOP never come back from the way back's
// reset (as an IOP thread that never yields might keep it), the way back's thread waits for it for good above every
// other thread, so the PS2 stays as it is until it is switched off.
#define UPGRADE_WAY_BACK_SECONDS 180

// The watchdog: once greeted, until ELF_SAVE saves it, a copy with a run tag whose saved copy is held in memory starts
// that copy when a request (control.c) has made no progress this long, as when a driver call never returns after the
// greeting. It times no progress, not a request's length: a handler whose work may legitimately take longer stamps its
// progress at each step of its loop (upgrade_progress): the walks of PATH_DELETE, PATH_RENAME, PATH_SETINFO and
// PATH_TREE through a folder (paths.c), CARD_FORMAT's look through the card, INSTALL_END's check of the game and
// CHECKSUM_SECTORS' read (install.c); a later one of that kind must too. A step counts only when it moves on to another
// entry or chunk, so a driver that answers a change it didn't make can't keep the watchdog quiet for good: the delete
// walk ends with -EIO when it finds the entry it deleted again. PLACE_SPACE's count of the stick's free clusters calls the
// driver's LOADOUT_FATFS_ROOM in steps of PATHS_STICK_STEP sectors (paths_stick_count, third_party/ps2sdk-bdmfs-fatfs/
// include/loadout-fatfs.h), about 10 seconds each at the stick's speed, and stamps each answer that counted more sectors than
// the last, as one call over the whole FAT32 FAT of a big stick with no count of its own could pass 10 minutes; an
// answer that doesn't move on ends it with -EIO. Every other
// request's work is bounded, seconds with a driver that works; the longest single call, CARD_FORMAT's format itself,
// which Loadout waits up to 5 minutes for, ends well within the time.
#define UPGRADE_WATCHDOG_SECONDS 600

// How long starting the saved copy may keep a greeting, a speed test run, a settings save and Exit waiting: a memory
// card's copy is read only then, under 1 MB at the card's 45 to 70 KB/s. Past it they work again, and the read, should it
// ever end, starts nothing.
#define UPGRADE_WAY_BACK_START_SECONDS 180

enum upgrade_way_back
{
    // None: a launcher started this copy (no run tag), its argv[0] isn't a place the way back starts from, its saved copy
    // couldn't be read, a PC greeted it with no saved copy held, ELF_SAVE saved it, or the saved copy couldn't be started.
    UPGRADE_WAY_BACK_OFF,
    // Started with ELF_RUN and not greeted yet: the time runs.
    UPGRADE_WAY_BACK_WATCHING,
    // Starting the saved copy (and reading it first, from a memory card): nothing else may begin, as the IOP's reset
    // follows.
    UPGRADE_WAY_BACK_STARTING,
    // Greeted, not saved by ELF_SAVE, and the saved copy held in memory: the watchdog times each request.
    UPGRADE_WAY_BACK_GUARDING,
};

// What upgrade_start_file reads and how its argv[0] comes out.
struct upgrade_start
{
    // The hard disk partition to mount first, or empty.
    char partition[40];
    // What ps2sdk's loader puts before file in the started copy's argv[0]: "hdd0:<partition>:", or empty.
    char device[48];
    // The file to read: pfs:/<path> in the mounted partition, or the start path as it is.
    char file[UPGRADE_PATH_BYTES + 8];
};

// What every start of a Loadout Bay by a Loadout Bay passes when it passes no run tag, so that it never looks like a start from
// the PS2's own menu, whose argv[0] has the same form: the way back's, exit='s, and the restart from OPL's new partition. An
// older Loadout Bay ignores it.
#define RESTARTED_ARGUMENT "--restarted"
// What the restart from OPL's new partition passes beside it, or beside the tag: the copy started shows how the change ended.
#define MOVED_ARGUMENT "--moved"

// How this copy was started, for CONSOLE_INFO's bay_start=.
enum upgrade_started
{
    UPGRADE_STARTED_UNKNOWN,   // from the stick, a memory card, by wLaunchELF, or in a form nothing is known of
    UPGRADE_STARTED_TAG,       // by Loadout, with a run tag
    UPGRADE_STARTED_RESTARTED, // by a Loadout Bay, with none
    UPGRADE_STARTED_OPL,       // from OPL's Apps tab: hdd0:<partition>:pfs0:<path>
    UPGRADE_STARTED_LAUNCHER,  // in the form of a start-up menu's own line: hdd0:<partition>:pfs:/<path>
};

// How a copy with this argv[0], run tag (UPGRADE_TAG_BYTES, NUL-padded) and RESTARTED_ARGUMENT, or without, was started. The
// tag and the mark win over the form, which the restarted copies have too.
enum upgrade_started upgrade_started_by(const char *argv0, const char *tag, int restarted);

// The word CONSOLE_INFO has for it: "unknown", "tag", "restarted", "opl" or "launcher".
const char *upgrade_started_word(enum upgrade_started started);

// This copy's, by what upgrade_init got.
enum upgrade_started upgrade_started_now(void);

// Whether MOVED_ARGUMENT came with this copy's start.
int upgrade_moved(void);

// Room for the arguments of a start, and the most there are.
#define UPGRADE_ARGUMENT_BYTES (16 + UPGRADE_TAG_BYTES)
#define UPGRADE_ARGUMENTS 2

// The arguments a start by this copy passes: tag's (text has room for UPGRADE_ARGUMENT_BYTES), or RESTARTED_ARGUMENT for NULL
// or an empty one; then MOVED_ARGUMENT with moved. Their count.
int upgrade_arguments(const char *tag, int moved, char *text, char *arguments[UPGRADE_ARGUMENTS]);

// Whether the file exit= names is a Loadout Bay, by its name in any case: that one gets RESTARTED_ARGUMENT, any other program
// nothing.
int upgrade_is_bay(const char *path);

// This copy's own file in another partition, as upgrade_start_place splits it: launch_path's path there, unchanged. 0, or
// -EINVAL for a launch path that isn't in a partition, or one too long.
int upgrade_restart_place(const char *launch_path, const char *partition, struct upgrade_start *start);

// Remembers the file this copy was started from and the tag it was started with, and when it started.
void upgrade_init(int argc, char *argv[]);

// Where the way back of a copy with this run tag (UPGRADE_TAG_BYTES, NUL-padded) and argv[0] begins: watching with a tag
// and a start path on a hard disk partition (as OPL or wLaunchELF give it), a memory card (mc0:, mc1:), a USB stick
// (mass:) or PCSX2's host:; off otherwise.
enum upgrade_way_back upgrade_way_back_first(const char *tag, const char *start_path);

// Whether the saved copy at start_path is read into memory as the copy starts (main.c), for a start path the way back
// starts from: on a hard disk partition, the USB stick or PCSX2's host:. Not on a memory card, whose read would hold the
// network up by its seconds: that copy is read only when it is to be started, and gets no watchdog.
int upgrade_way_back_early(const char *start_path);

// upgrade_way_back_read_after: the saved copy is read before the first group of modules, or not as the copy starts.
#define UPGRADE_READ_FIRST (-1)
#define UPGRADE_READ_LATER (-2)

// Where main.c reads the saved copy at start_path as the copy starts: right after the group of modules (enum
// modules_group, modules.h) that holds its file's device, whatever the groups' order, so a driver of a group after it
// that fails or never returns can't keep it unread: the hard disk's for a partition, the stick's for the stick;
// UPGRADE_READ_FIRST for PCSX2's host:, which needs none; UPGRADE_READ_LATER where upgrade_way_back_early says no.
int upgrade_way_back_read_after(const char *start_path);

// The way back seconds after the copy's start, the request open with no progress for request_seconds (0 for none):
// watching turns to starting once UPGRADE_WAY_BACK_SECONDS have passed; guarding once the request has gone
// UPGRADE_WATCHDOG_SECONDS without progress.
enum upgrade_way_back upgrade_way_back_after(enum upgrade_way_back state, unsigned seconds, unsigned request_seconds);

// The way back once a PC greets the copy (a HELLO, or a speed test run), or the user saves settings on the console, with
// the saved copy held in memory or not, and starting for starting_seconds: watching turns to guarding with the copy held,
// else off for good; starting stays starting, and what began is refused, until UPGRADE_WAY_BACK_START_SECONDS have
// passed, then off for good.
enum upgrade_way_back upgrade_way_back_greeted(enum upgrade_way_back state, int held, unsigned starting_seconds);

// The way back once ELF_SAVE saved the copy (the saved file is this copy then: starting the old one would undo it), or the
// user exits on the console: off for good, but starting, as upgrade_way_back_greeted.
enum upgrade_way_back upgrade_way_back_ended(enum upgrade_way_back state, unsigned starting_seconds);

// The way back once its saved copy is ready to start, starting for starting_seconds: starting until
// UPGRADE_WAY_BACK_START_SECONDS have passed; off otherwise, as for a greeting that turned it off meanwhile.
enum upgrade_way_back upgrade_way_back_ready(enum upgrade_way_back state, unsigned starting_seconds);

// How long a request has gone without progress, seconds after the copy's start: since is the seconds at its start or its
// last progress plus 1, 0 for no request open, one word the way back's thread reads whole without a lock.
unsigned upgrade_request_seconds(unsigned since, unsigned seconds);

// The open request's mark (as upgrade_request_seconds takes it) once it stamps its progress, seconds after the copy's
// start: moved to now, so the watchdog times the time since its last progress; 0 stays 0, as a stamp between requests
// opens none.
unsigned upgrade_request_stamp(unsigned since, unsigned seconds);

// Splits a start path into what upgrade_start_file mounts and reads: an OPL app's hdd0:<partition>:pfs0:<path>, or
// wLaunchELF's hdd0:<partition>pfs0:/<path>, becomes the partition and pfs:/<path>, which the started copy gets as
// hdd0:<partition>:pfs:/<path>; any other path stays as it is. 0, or -EINVAL for an empty path or one too long.
int upgrade_start_place(const char *path, struct upgrade_start *start);

// The tag this copy was started with, NUL-padded to UPGRADE_TAG_BYTES; all
// zeros when a launcher started it.
const char *upgrade_tag(void);

// The file this copy was started from, its argv[0]: a copy started from memory
// by upgrade_run has the one of the copy that started it. Empty when not known.
// Once upgrade_start_settle took its converted form, that form.
const char *upgrade_start_path(void);

// The argv[0] this copy was given, as its launcher or the copy that started it gave it, which upgrade_start_settle never
// changes. The copies this one starts get it, the saved one by the way back and a new one by ELF_RUN: a saved Loadout Bay
// older than 0.12.0-dev.262, whose stick driver takes code page 869, finds its loadout-bay.cfg only by that form, and a
// newer one settles it itself. Empty when not known.
const char *upgrade_launch_path(void);

// A launcher whose stick driver gives names in code page 869, as ps2sdk's own FAT driver did, starts Loadout Bay from a
// stick folder whose name has letters outside ASCII with an argv[0] in that code page, which Loadout Bay's own driver,
// which takes UTF-8, can't open. Once the stick is there: when the start path doesn't open (exists answers 0) and the
// start path converted (config_stick_utf8) does, the converted one takes its place for good, so the settings and the way
// back's read go by it; the copies this one starts get the argv[0] as it was given (upgrade_launch_path). ELF_SAVE refuses
// such a path either way: its names aren't the guard's, paths_save_target. Once either opened, it looks no more. 1 when it
// changed; else 0, without a look for a start path off the stick or in ASCII.
int upgrade_start_settle(int (*exists)(const char *path));

// The way back's saved copy: read is where it reads it, by the start path (upgrade_start_path, settled), and run how it
// starts it, with the argv[0] this copy was given (upgrade_launch_path), each as upgrade_start_place splits it. 0, or
// upgrade_start_place's error with both cleared.
int upgrade_saved_places(struct upgrade_start *read, struct upgrade_start *run);

// ELF_SAVE's calls on the files beside the one it writes over (upgrade_replace), each 0 or a negative errno: write the
// ELF to a path, check what a path holds against it, remove, rename; on the USB stick paths_twin_busy, NULL elsewhere;
// whether a path is there (1 or 0); and whether the ELF would fit once the file at a path is deleted (1 or 0).
struct upgrade_files
{
    int (*write)(const char *path);
    int (*check)(const char *path);
    int (*remove)(const char *path);
    int (*rename)(const char *from, const char *to);
    int (*twin_busy)(const char *path);
    int (*there)(const char *path);
    int (*fits_without)(const char *path);
};

// Writes the ELF beside the file at elf_path as <file>.part, checks it, and swaps it in, keeping the old one as
// <file>.bak. Without room for the new file beside the old one and its backup (-ENOSPC), the backup goes first, but only
// where its room is what's missing (fits_without): until the swap the old file stays whole, and the copy running now is the
// fallback. Where the ELF wouldn't fit even then (-ENOSPC), or that look fails (its error), the backup stays. Where the file
// itself isn't there, a backup that is stays, whatever happens: it is the only Loadout Bay left there. On the stick, a .part
// or .bak on the file's own cluster chain, which a rename cut short leaves, is never deleted, as that would free the file's
// clusters: -EBUSY, or the look's error, before anything is written. 0 or a negative errno.
int upgrade_replace(const struct upgrade_files *files, const char *elf_path);

// Where ELF_SAVE writes over the copy started from elf_path, and the calls it goes through, base's into files: on a hard
// disk partition 1, with the partition to mount and path its pfs0: file, and no look at clusters; on the USB stick 0, with
// path elf_path itself and files' twin_busy stick_twin_busy, as a rename cut short there can leave the file and its .part
// or .bak on one cluster chain; else -EPERM, or -ENAMETOOLONG for a path its room can't hold.
int upgrade_save_place(const char *elf_path, const struct upgrade_files *base, int (*stick_twin_busy)(const char *path),
                       struct upgrade_files *files, char *partition, size_t partition_size, char *path, size_t path_size);

// Makes room for an ELF of size bytes, dropping one received before.
int upgrade_begin(u32 size);

// Stores the next chunk; chunks come in order.
int upgrade_data(u32 offset, const u8 *data, u32 length);

// Checks that the whole ELF is here and can be started, and keeps the tag for
// upgrade_run.
int upgrade_prepare_run(const u8 *tag);

// Whether upgrade_prepare_run accepted an ELF that waits to be started.
int upgrade_run_pending(void);

// Resets the IOP and starts the ELF from memory with the argv[0] this copy was given (upgrade_launch_path) and
// the tag. Returns only when the ELF cannot be started, which leaves the IOP
// without its modules.
void upgrade_run(void);

// Writes the ELF over the file this copy was started from, keeping the old one
// as <file>.bak. Only Loadout Bay's own file on a USB drive or the hard disk,
// where the guard's boot rules don't call it Never (paths_save_target); else -EPERM.
// Once saved, the way back is off for good (upgrade_way_back_ended).
int upgrade_save(void);

// Starts the way back's thread when upgrade_way_back_first says so (call after upgrade_init): above main's priority, so
// a main thread blocked in a module's start, a socket, the IOP or a request, or one that never stops, can't hold it up.
// When the time is up with no greeting, or the watchdog's, it starts the saved copy from memory; when that can't be
// read or started, the copy stays as it is.
void upgrade_way_back_start(void);

// Reads the saved copy into memory and prepares its start (call once, where upgrade_way_back_read_after puts it), when the
// way back watches and upgrade_way_back_early says so, after wait (when not NULL) has waited for its device to appear;
// one that can't be read or checked turns the way back off.
void upgrade_way_back_read(void (*wait)(const char *start_path));

// A PC greets the copy, or the user saves settings on the console (upgrade_way_back_greeted). 0, or -EBUSY while it
// starts the saved copy: then what the caller was to begin must not.
int upgrade_way_back_greet(void);

// The user exits on the console (upgrade_way_back_ended). 0, or -EBUSY while it starts the saved copy.
int upgrade_way_back_end(void);

// A request's start and end, for the watchdog: control.c marks each request's work, until its reply is ready.
void upgrade_request_begin(void);
void upgrade_request_end(void);

// The open request makes progress (upgrade_request_stamp): a handler whose work may legitimately pass
// UPGRADE_WATCHDOG_SECONDS calls it at each step of its loop. Nothing with no request open. Main thread only.
void upgrade_progress(void);

// Starts Loadout Bay again from partition, the file at this copy's own path there, with argv[0] in that place, tag or, for
// NULL, RESTARTED_ARGUMENT, and MOVED_ARGUMENT. The file is read and checked whole before anything is reset. Returns only when
// it can't be started: -EBUSY while the way back starts the saved copy, -EINTR when the PS2 is being left, or what is wrong with the file, nothing reset; or 1
// once the I/O processor was reset and the start failed all the same, which leaves this copy without its drivers. Nothing may
// be mounted at pfs0:.
int upgrade_restart_from(const char *partition, const char *tag);

// What is left to ask once that file is in memory, in this order: the way back stands down (upgrade_way_back_end), -EBUSY
// where it can't; then -EINTR when the PS2 is being left. 0: the reset comes next.
int upgrade_restart_last(int (*way_back_end)(void), int (*leaving)(void));

// Starts the ELF at path, a start path in any form (upgrade_start_place), with no arguments, so no run tag: exit=. A
// Loadout Bay gets RESTARTED_ARGUMENT.
// Returns only when it can't be started: the partition doesn't mount, or the file can't be opened, read whole or
// placed; then nothing was reset, and the partition is unmounted again.
int upgrade_start_file(const char *path);

#endif
