// OPL's partition made bigger, as one job in small steps: everything in the partition OPL uses is copied into a new one and
// compared, then one rename of OPL's setting (hdd0:__common/OPL/conf_hdd.cfg) switches OPL to it. The old partition is only
// read, and stays whole as the way back. Going back, or to any partition OPL left, is the same rename without a copy.
//
// The one rule: conf_hdd.cfg names a whole partition at any moment, wherever a power cut, an error or a cancel ends the job.
// Before the rename that is the old partition, and what the job made is removed; from the rename on it is whichever one
// conf_hdd.cfg names when it is read back, and nothing is removed unless that is the old one. oplrec.h has the record that
// tells the next start how far a job came.
//
// And a settle removes no partition OPL may have used: only the new one of a move cut before its copy was whole, which OPL's
// setting never named. The record says when it was (ready), before the rename, as OPL's setting can be lost, and be written by
// OPL itself with its old name, before the next start.
//
// Pure C over struct oplmove_io, tested on the PC with a disk in memory (`make -C ps2 test`).

#ifndef LOADOUT_OPLMOVE_H
#define LOADOUT_OPLMOVE_H

#include "oplrec.h"

#include <stddef.h>
#include <tamtypes.h>

// Loadout's mark in a partition a move made: at its root, holding the record's id.
#define OPLMOVE_MARK "loadout-move.cfg"
// Beside it once the partition was found to be the old one's copy, the id its text too: a file of its own, as a mark that is
// written again could be lost by a cut.
#define OPLMOVE_WHOLE "loadout-move-whole.cfg"
// In __common.
#define OPLMOVE_SETTING "OPL/conf_hdd.cfg"
// A setting that was lost, kept as it is by oplmove_choose: its blocks may be another file's, or the new setting's.
// The next ones go beside it, with a digit from 2 to 9: none is ever replaced.
#define OPLMOVE_LOST "OPL/conf_hdd.cfg.lost"
#define OPLMOVE_LOST_MAX 9
#define OPLMOVE_RECORD "OPL/loadout-opl.cfg"
// The record as a settle ended it where the folder is too big for a rename (OPLMOVE_FOLDER_MAX): it stands above the record
// of the same id that says "moving", so it means nothing any more once another record is in place, and stays there. At __common's root, as a name in that folder's last sector would keep it from ever getting
// smaller.
#define OPLMOVE_ENDED "loadout-opl.cfg.end"

// The most a step reads, or compares, of each side.
#define OPLMOVE_CHUNK (256 * 1024)
// The entries of a folder that one step lists.
#define OPLMOVE_LIST_STEP 128
// The longest path in a partition, and the room for one.
#define OPLMOVE_PATH_MAX 255
#define OPLMOVE_PATH_BYTES (OPLMOVE_PATH_MAX + 1)
// The memory for the list of what is in the partition: at most this much, less where the heap hasn't it.
#define OPLMOVE_LIST_BYTES (8u * 1024 * 1024)
#define OPLMOVE_LIST_LEAST (1u * 1024 * 1024)
// OPL opens no memory card in more pieces, its own block counted (files_runs).
#define OPLMOVE_PIECES_MAX 10

enum oplmove_kind
{
    OPLMOVE_FILE = 1,
    OPLMOVE_FOLDER,
    OPLMOVE_OTHER, // a link, or anything else that can't be copied
};

// The disk as the job asks it. at is 0 for the partition OPL uses and for __common, 1 for the new one; a path is the one in
// the partition, "" for its root, with no '/' at its start. Each call answers 0 or more, or a negative errno.
//
// PFS keeps the first error it meets in a mount and answers every later call there with it: the job goes on with a disk that
// gave an error only after an unmount. An unmount with a file or folder open does nothing and answers -EBUSY.
struct oplmove_io
{
    void *context;
    int (*mount)(void *context, int at, const char *partition, int writable);
    int (*unmount)(void *context, int at);
    // The one folder that is open at a time. next gives an entry's name (OPLMOVE_PATH_BYTES), its kind, a file's bytes and
    // its time: 1, 0 past the last, or an error, never taken for the end. "." and ".." may come. -ENAMETOOLONG for a name
    // that doesn't fit.
    int (*first)(void *context, int at, const char *folder);
    int (*next)(void *context, char *name, size_t size, int *kind, u64 *bytes, u8 time[8]);
    int (*shut)(void *context);
    int (*make_folder)(void *context, int at, const char *path); // -EEXIST for one that is there
    int (*open)(void *context, int at, const char *path, int writing); // a handle; writing makes the file, or empties it
    // The bytes that were read or written. Fewer than asked for tell nothing yet: fileXio answers so at a file's end, on a full
    // partition, and after an error, which it keeps to itself.
    int (*read)(void *context, int handle, u8 *to, u32 length);
    int (*write)(void *context, int handle, const u8 *from, u32 length);
    // Where the next read of the file would begin, and the file's size. The handle may stand at the end afterwards.
    int (*place)(void *context, int handle, u64 *at, u64 *size);
    int (*close)(void *context, int handle);
    int (*set_time)(void *context, int at, const char *path, const u8 time[8]);
    int (*pieces)(void *context, int at, const char *path);
    int (*room)(void *context, int at, u32 *zone_bytes, u32 *free_zones);
    int (*rename)(void *context, int at, const char *from, const char *to); // over a file that is there
    int (*remove_file)(void *context, int at, const char *path);
    // Everything written to what is mounted is on the disk once it answers 0, the drive's own cache too.
    int (*settle_disk)(void *context);
    // Nothing is mounted at either of these. A make that fails removes what it made itself, where it can.
    int (*make_partition)(void *context, const char *name, u32 mib);
    int (*remove_partition)(void *context, const char *name);
    int (*listed)(void *context, const char *name); // whether the disk's list has a partition of this name, byte for byte
    int (*forget)(void *context);                   // what the commands know of the disk has changed
    // Whether the disk took only a part of a change of its list, which may still be made (LOADOUT_HDD_WAITS): 1 or 0. The list
    // then doesn't tell for sure what will be there.
    int (*waits)(void *context);
};

enum oplmove_why
{
    OPLMOVE_WHY_NONE,
    OPLMOVE_WHY_READ,      // the old partition, or the new one read back
    OPLMOVE_WHY_WRITE,     // the new partition
    OPLMOVE_WHY_DIFFERS,   // the new partition isn't the old one's copy
    OPLMOVE_WHY_PIECES,    // a memory card's copy lies in more pieces than OPL opens
    OPLMOVE_WHY_CANT_COPY, // a link, a file of 4 GiB or more, a path too long, or more files than the list holds
    OPLMOVE_WHY_ROOM,      // the new partition is too small
    OPLMOVE_WHY_MAKE,      // the new partition wasn't made
    OPLMOVE_WHY_SETTING,   // OPL's setting: it couldn't be read or changed, or something else changed it
    OPLMOVE_WHY_RECORD,    // the record
    OPLMOVE_WHY_REFUSED,   // the hard disk refused a write in __common: OPL's setting may not last there
    OPLMOVE_WHY_UNSURE,    // a settle can't tell: a cut right before a rename in __common, or a refused write in it
};

// What a job does now, as OPL_STATUS tells it.
enum oplmove_at
{
    OPLMOVE_AT_LIST = 1,
    OPLMOVE_AT_MAKE,
    OPLMOVE_AT_COPY,
    OPLMOVE_AT_COMPARE,
    OPLMOVE_AT_SWITCH,
};

struct oplmove_entry
{
    u32 path;   // where its path begins in the list's memory
    u32 parent; // its folder's place in the list; the root is entry 0, its own parent
    u32 bytes;
    u8 time[8];
    u8 kind;
    u8 seen; // found in the new partition
};

// What is mounted, and how: the job's own mounts.
struct oplmove_disk
{
    const struct oplmove_io *io;
    int mounted[2];
    int refused; // the disk refused a write in __common, and trying again didn't mend it
    int common;  // __common was mounted once: one that doesn't mount any more is there all the same
};

struct oplmove
{
    struct oplmove_io io;
    struct oplmove_disk disk;
    // The job's record: at the end state, why, status and removed say how it ended. A state still OPLREC_MOVING at the end is
    // one that isn't known: after the rename conf_hdd.cfg couldn't be read back, or named neither partition, or the disk refused
    // a write in the middle of it.
    struct oplrec record;
    char path[OPLMOVE_PATH_BYTES]; // the file or folder that why is about, or empty

    // For OPL_STATUS. The files and bytes done are the step's own: copied while it copies, compared while it compares.
    int at;
    int running;
    u32 files_done, files;
    u64 bytes_done, bytes;

    // The job's own.
    int phase;
    int cancelled;
    int made;     // make_partition answered 0
    int recorded; // the job's record was put in place, or may have been
    int staged;   // conf_hdd.cfg.part may be there
    int old;      // the record there was as it began
    u8 *memory;
    u8 *list; // the entries from its start, their paths from its end
    u32 list_bytes;
    u32 text;
    u32 count;
    u32 folder; // the folder being listed
    int listing;
    u32 cursor;  // the entry being copied or compared
    int which;   // the files being copied: the cards first
    u32 matched; // where the next name of the new partition's folder is looked for first
    u32 folder_first, folder_end; // the entries in the folder being compared
    int marked; // the new partition has its mark
    int whole;  // and the one of a whole copy: its folders are looked through once more
    int from, to; // open files, or -1
    u64 offset;
    u8 *buffers[2];
    char setting[OPLREC_SETTING_BYTES]; // conf_hdd.cfg's new text
    size_t setting_length;
};

// The most __common/OPL may take on the disk. ps2sdk's PFS renames over a file in one change of the disk only where all of the
// folder's names lie in one of its blocks: past that it can leave the old name beside the new one, on blocks that count as
// free, and a later write there breaks the whole folder. So no job begins with a bigger folder, or one without room for the
// names Loadout puts there, and nothing is renamed in one that grew meanwhile: -EOVERFLOW.
#define OPLMOVE_FOLDER_MAX 1024
// What a move leaves free there beside its own names, about five files' names: its switch back must still fit when other
// programs have added some, so that one asks only for what it needs.
#define OPLMOVE_FOLDER_SPARE 128

// Begins a move: record has its id, from, to, mib and date, and the rest is the job's. Nothing is changed. 0; -EINVAL for a
// record that isn't one, a from or a to that doesn't start with '+', or "+OPL" as to: OPL falls back to that name without its
// setting, so a half-made partition of it would be taken for a finished one; -EACCES when it can't be known for sure which
// partition OPL uses; -ESTALE when that isn't from; -EEXIST when the disk has a partition named to; -EBUSY while a
// job that was cut isn't settled; -EOVERFLOW for a __common/OPL with too many files
// (OPLMOVE_FOLDER_MAX); -ENOMEM; what oplrec_setting says of conf_hdd.cfg's text; or the disk's error. After 0, oplmove_free
// ends it.
int oplmove_start(struct oplmove *move, const struct oplmove_io *io, const struct oplrec *record);

// Begins a switch of OPL to a partition that is there, record's to, with no copy. As oplmove_start's answers, and -EACCES
// too for one that oplrec_may_switch refuses, by the record and the conf_hdd.cfg on the disk now, or whose mark is that of a
// move that didn't finish, whatever the names say; the error of a partition that doesn't open,
// LOADOUT_HDD_CHANGE_HELD (loadout-hdd.h) for one that a change the disk still waits with takes away; -ENOENT for one that
// holds nothing. to and from may be the same partition, the one OPL uses: then only a job that was cut is settled, and the
// job is over at once, done.
int oplmove_switch(struct oplmove *move, const struct oplmove_io *io, const struct oplrec *record);

// Does the next piece of the job: at most OPLMOVE_LIST_STEP entries listed, a chunk copied or compared, or one change of the
// disk. 1 while more is left, 0 once the job is over, with nothing open or mounted.
int oplmove_step(struct oplmove *move);

// Asks the job to stop: 0, and its next step ends it, the new partition removed; -EBUSY from the switch on; -ENOENT when it
// is over.
int oplmove_cancel(struct oplmove *move);

// Whether a cancel would still stop the job: 1 or 0.
int oplmove_may_cancel(const struct oplmove *move);

// Ends the job's hold on the disk and its memory, wherever it is: files and folder closed, both partitions unmounted, and
// nothing else done. After a job that isn't over the disk is as after a power cut.
void oplmove_free(struct oplmove *move);

// Settles a job that a power cut, or anything else, ended before it was over; id is the record's as the asker knows it. 0,
// with the record as it is then: OPLREC_CANCELLED for one cut before its switch, a move's new partition removed when it is
// the job's and was never whole (oplrec_is_ours), which removed tells: OPLREC_KEPT for a whole copy, which stays and is among
// those OPL left; OPLREC_DONE for one cut after it. In a __common/OPL too big for a rename the record's end goes into a file of
// its own (OPLMOVE_ENDED), but -EOVERFLOW after a write that was refused, or may have been: then the job stays unsettled. -ENOENT when there is nothing to
// settle; -ESTALE for another id; -EIO when the record or the partition OPL uses can't be read for sure; the disk's error.
// removed stays 0, with status LOADOUT_HDD_CHANGE_HELD beside no reason or OPLMOVE_WHY_UNSURE, while the disk's driver holds a
// change of its list: the partition may still go, or still come. Settled again after any of them it goes on from where it was. Its why is OPLMOVE_WHY_REFUSED where a write is known to have
// been refused, by the record or in the settle itself, OPLMOVE_WHY_UNSURE where that may be so, else none.
int oplmove_settle(const struct oplmove_io *io, const char *id, struct oplrec *record);

// The same after a job of this run that met a refused write (refused_before 1), which the disk may not show any more.
int oplmove_settle_refused(const struct oplmove_io *io, const char *id, int refused_before, struct oplrec *record);

// The record and the partition OPL uses as the disk has them now, for oplrec_judge: 1 with a record, 0 without one; uses
// (OPLREC_NAME_BYTES) is the name, "+OPL" also where OPL's own fallback holds. -EIO when either can't be known for sure.
int oplmove_look(const struct oplmove_io *io, struct oplrec *record, char *uses);

// Whether __common/OPL has anything beside OPL's setting and Loadout's own files, which the guard keeps: 1, 0, or an error.
// Without that nobody can delete a file there, which could make the folder smaller.
int oplmove_folder_others(const struct oplmove_io *io);

// Takes a partition that was just removed out of those OPL left, so that one made later under its name isn't called OPL's
// old one. 1 when it was among them and the record is written, 0 when it wasn't, or an error, the record as it was: -EBUSY while
// a job that was cut isn't settled, as for every writer into __common.
int oplmove_forget(const struct oplmove_io *io, const char *name);

// Whether a job that was cut isn't settled: 1 or 0, 0 also where three looks in a row can't tell. After a write the disk refused, OPL's setting may then lie on room that
// counts as free, and the next file written in __common, whoever writes it, would go over it.
int oplmove_unsettled(const struct oplmove_io *io);

// The partition the settle would remove, with all that is in it: the new one of a move that was cut before its copy was whole,
// where it is the job's own (oplrec_is_ours). So too where three looks in a row can't tell whose it is, as its mark can't be read
// or has no id in it, and while OPL's setting can't be read, names no partition OPL can use or is gone: what can't be read now, a
// settle may read later. 1 with its name in name (OPLREC_NAME_BYTES); 0 with none where nothing would go, also by a text that is
// no record; or an error where the record itself can't be read. A file written there would go with it.
int oplmove_would_remove(const struct oplmove_io *io, char *name);

// Whether the partition name must stay for now: 1 where the record names it and a job isn't settled, or where which partition
// OPL uses isn't known, its setting's file gone or lost. Else 0.
int oplmove_holds(const struct oplmove_io *io, const char *name);

// Whether OPL's setting is lost: 1 where conf_hdd.cfg can be read and holds no setting, another file's bytes or none, or where
// it is gone though Loadout's files beside it tell that OPL used another partition than its fallback; 0 where it names one, any
// one, or OPL never had one; -EIO where it can't be read.
int oplmove_lost(const struct oplmove_io *io);

// Gives OPL its setting again where it is lost: the partition name, which the person chose, as the one line OPL itself writes.
// Before anything is changed: -EINVAL for a name OPL can't have or one that doesn't start with '+'; -ESTALE where the setting
// isn't lost, -EIO where it can't be read; the error of a partition that doesn't open; -EACCES for the new partition of a move
// whose copy wasn't whole, by the record, or where that can't be read or knows nothing of it by the partition's marks (one with
// OPLMOVE_MARK and no OPLMOVE_WHOLE of the same id); -ENOENT for one that holds none of OPL's files; -ECANCELED without confirmed; -EOVERFLOW for a __common/OPL with too many files; -EEXIST where
// OPLMOVE_LOST_MAX lost files are there already. Then a record
// still "moving" is ended, with no partition removed, the lost file kept as OPLMOVE_LOST or beside it, and the new one written beside, read
// back and put in place. 0 once the disk gives it back; an error else, and the same choice can be made again.
int oplmove_choose(const struct oplmove_io *io, const char *name, int confirmed);

#endif
