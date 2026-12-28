#include "oplmove.h"

#include "config.h"
#include "guard.h"
#include "loadout-hdd.h"

#include <errno.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>

#define COMMON "__common"
#define FOLDER "OPL"
#define PART ".part"
#define CARDS "VMC/"
// What OPL uses where no conf_hdd.cfg names a partition.
#define FALLBACK "+OPL"

enum phase
{
    PHASE_LIST,
    PHASE_RECORD,
    PHASE_MAKE,
    PHASE_MARK,
    PHASE_FOLDERS,
    PHASE_COPY,
    PHASE_TURN,    // both closed, and opened again only to be read
    PHASE_MATCH,   // the new partition's folders against the list
    PHASE_COMPARE, // its files against the old one's
    PHASE_WHOLE,   // the mark that says so, then PHASE_TURN and PHASE_MATCH again; from here on a cancel comes too late
    PHASE_READY,   // the record that says that the switch comes next
    PHASE_STAGE,
    PHASE_SWITCH,
    PHASE_DONE,
};

// The record there is as a job begins.
enum
{
    OLD_NONE,
    OLD_WHOLE,
    OLD_UNREADABLE, // there, and not one: kept as .bak
};

// --- The disk: its mounts and small files ---

static int drop(struct oplmove_disk *disk, int at)
{
    if (!disk->mounted[at])
    {
        return 0;
    }

    int status = disk->io->unmount(disk->io->context, at);
    if (status < 0)
    {
        status = disk->io->unmount(disk->io->context, at);
    }

    if (status < 0)
    {
        return status;
    }

    disk->mounted[at] = 0;
    return 0;
}

// Mounts it afresh, so that nothing the last mount held, its first error neither, is taken for what the disk has.
static int mount(struct oplmove_disk *disk, int at, const char *partition, int writable)
{
    int status = drop(disk, at);
    if (status == 0)
    {
        status = disk->io->mount(disk->io->context, at, partition, writable);
    }

    if (status < 0)
    {
        return status;
    }

    disk->mounted[at] = 1;
    disk->common |= strcmp(partition, COMMON) == 0;
    return 0;
}

// Reads length bytes at offset, where the last read ended: the bytes, fewer only where the file ends, or an error. The io's read
// may keep an error to itself, so fewer bytes are the end only where the file has no more and all that was read came. Nothing
// is asked for twice: PFS notes a sector as the one its buffer holds before it reads it, and gives that buffer the second time.
static int read_whole(struct oplmove_disk *disk, int handle, u64 offset, u8 *to, u32 length)
{
    int got = length > 0 ? disk->io->read(disk->io->context, handle, to, length) : 0;
    if (got < 0 || (u32)got == length)
    {
        return got;
    }

    u64 at = 0;
    u64 size = 0;
    int status = disk->io->place(disk->io->context, handle, &at, &size);
    return status < 0 || at != offset + (u32)got || at != size ? -EIO : got;
}

// Writes length bytes into a file of what is mounted at at: 0, or an error. The io's write keeps errors to itself too: fewer
// bytes are a full partition only where no zone is free.
static int write_whole(struct oplmove_disk *disk, int at, int handle, const u8 *from, u32 length)
{
    int gave = disk->io->write(disk->io->context, handle, from, length);
    if (gave < 0 || (u32)gave == length)
    {
        return gave < 0 ? gave : 0;
    }

    u32 zone = 0;
    u32 free_zones = 0;
    int status = disk->io->room(disk->io->context, at, &zone, &free_zones);
    return status < 0 || free_zones != 0 ? -EIO : -ENOSPC;
}

// A file of at most size bytes: its length, -EFBIG for a longer one, or an error.
static int read_text(struct oplmove_disk *disk, int at, const char *path, char *text, u32 size)
{
    int handle = disk->io->open(disk->io->context, at, path, 0);
    if (handle < 0)
    {
        return handle;
    }

    int length = read_whole(disk, handle, 0, (u8 *)text, size);
    if (length == (int)size)
    {
        u8 more;
        int status = read_whole(disk, handle, size, &more, 1);
        length = status < 0 ? status : status > 0 ? -EFBIG : length;
    }

    disk->io->close(disk->io->context, handle);
    return length;
}

static int write_text(struct oplmove_disk *disk, int at, const char *path, const char *text, u32 length)
{
    int handle = disk->io->open(disk->io->context, at, path, 1);
    if (handle < 0)
    {
        return handle;
    }

    int status = write_whole(disk, at, handle, (const u8 *)text, length);
    int closed = disk->io->close(disk->io->context, handle);
    return status < 0 ? status : closed < 0 ? closed : 0;
}

// Whether the file at path in __common, mounted afresh, holds exactly this text: 0, or an error.
static int holds(struct oplmove_disk *disk, const char *path, const char *text, u32 length)
{
    char read[OPLREC_BYTES];
    int status = mount(disk, 0, COMMON, 1);
    int got = status < 0 ? status : read_text(disk, 0, path, read, sizeof(read));
    return got < 0 ? got : (u32)got == length && memcmp(read, text, length) == 0 ? 0 : -EIO;
}

// Writes part in __common, which is mounted to be written, and reads it back from the disk.
static int stage(struct oplmove_disk *disk, const char *part, const char *text, u32 length)
{
    int status = write_text(disk, 0, part, text, length);
    if (status == 0)
    {
        status = disk->io->settle_disk(disk->io->context);
    }

    status = status < 0 ? status : holds(disk, part, text, length);
    // PFS may say nothing of a write that was refused: the text that isn't there tells it.
    disk->refused |= status == -EIO;
    return status;
}

static void remove_part(struct oplmove_disk *disk, const char *part)
{
    if (mount(disk, 0, COMMON, 1) == 0)
    {
        disk->refused |= disk->io->remove_file(disk->io->context, 0, part) == -EIO;
        disk->io->settle_disk(disk->io->context);
    }
}

// --- OPL's setting and the record ---

// Reads the partition OPL uses into uses, and conf_hdd.cfg's text (OPLREC_SETTING_BYTES) into text. 0, or -EIO where it can't
// be known for sure, by the rules of setup_opl_unknown: nothing may then be settled, switched or removed. __common stays
// mounted.
static int read_setting(struct oplmove_disk *disk, int writable, char *uses, char *text, size_t *length)
{
    *length = 0;
    strcpy(uses, FALLBACK);
    if (mount(disk, 0, COMMON, writable) < 0)
    {
        return !disk->common && disk->io->listed(disk->io->context, COMMON) == 0 ? 0 : -EIO;
    }

    int got = read_text(disk, 0, OPLMOVE_SETTING, text, OPLREC_SETTING_BYTES - 1);
    if (got == -ENOENT)
    {
        return 0;
    }

    if (got < 0 || config_opl_partition(text, (size_t)got, uses, OPLREC_NAME_BYTES) != 0)
    {
        return -EIO;
    }

    struct guard_path place;
    memset(&place, 0, sizeof(place));
    place.device = GUARD_HDD;
    snprintf(place.partition, sizeof(place.partition), "%s", uses);
    *length = (size_t)got;
    return guard_never_place(&place) ? -EIO : 0;
}

// The names Loadout puts in __common/OPL, at most, beside what is there.
static const char *const own_names[] = {"conf_hdd.cfg", "conf_hdd.cfg.part", "loadout-opl.cfg", "loadout-opl.cfg.part",
                                        "loadout-opl.cfg.bak"};
#define OWN_NAMES ((int)(sizeof(own_names) / sizeof(own_names[0])))

static int dots(const char *name)
{
    return strcmp(name, ".") == 0 || strcmp(name, "..") == 0;
}

// Whether a name in __common/OPL is OPL's setting or one of Loadout's files there.
static int is_own(const char *name)
{
    static const char lost[] = "conf_hdd.cfg.lost";
    int own = strncmp(name, lost, sizeof(lost) - 1) == 0;
    for (int i = 0; i < OWN_NAMES; i++)
    {
        own |= strcmp(name, own_names[i]) == 0;
    }

    return own;
}

// What a name takes in a PFS folder.
static u32 name_bytes(const char *name)
{
    return (u32)(strlen(name) + 11) & ~3u;
}

// Whether __common/OPL, with __common mounted, is small enough for a rename over a file (OPLMOVE_FOLDER_MAX), and as a move
// starts also for the names still to come, those of its switch back too, with some to spare for other programs' files: 0, also without the folder, -EOVERFLOW, or the listing's error.
static int folder_fits(struct oplmove_disk *disk, int starting)
{
    void *context = disk->io->context;
    char name[OPLMOVE_PATH_BYTES];
    int kind;
    u64 bytes;
    u8 time[8];
    u64 size = 0;
    u32 used = 0;
    unsigned there = 0;
    int status = disk->io->first(context, 0, FOLDER);
    if (status < 0)
    {
        return status == -ENOENT ? 0 : status;
    }

    while ((status = disk->io->next(context, name, sizeof(name), &kind, &bytes, time)) > 0)
    {
        size = strcmp(name, ".") == 0 ? bytes : size;
        used += name_bytes(name);
        for (int i = 0; i < OWN_NAMES; i++)
        {
            there |= strcmp(name, own_names[i]) == 0 ? 1u << i : 0;
        }
    }

    disk->io->shut(context);
    if (status < 0)
    {
        return status;
    }

    // Its names lie in sectors of 512 bytes that none crosses, so each of the block's two may end in a rest too short for the
    // longest of the names to come.
    for (int i = 0; i < OWN_NAMES; i++)
    {
        used += (there & 1u << i) == 0 ? name_bytes(own_names[i]) : 0;
    }

    int full = starting && used + 2 * name_bytes("loadout-opl.cfg.part") + OPLMOVE_FOLDER_SPARE > OPLMOVE_FOLDER_MAX;
    return size == 0 ? -EIO : size > OPLMOVE_FOLDER_MAX || full ? -EOVERFLOW : 0;
}

static int read_record_at(struct oplmove_disk *disk, const char *path, struct oplrec *record)
{
    char text[OPLREC_BYTES];
    memset(record, 0, sizeof(*record));
    int got = read_text(disk, 0, path, text, sizeof(text));
    if (got == -ENOENT)
    {
        return OLD_NONE;
    }

    if (got < 0 && got != -EFBIG)
    {
        return -EIO;
    }

    return got >= 0 && oplrec_parse(text, (size_t)got, record) == 0 ? OLD_WHOLE : OLD_UNREADABLE;
}

// The record in __common, as read_setting left it mounted: OLD_NONE, OLD_WHOLE, OLD_UNREADABLE, or -EIO.
static int read_record(struct oplmove_disk *disk, struct oplrec *record)
{
    struct oplrec ended;
    memset(record, 0, sizeof(*record));
    int old = disk->mounted[0] ? read_record_at(disk, OPLMOVE_RECORD, record) : OLD_NONE;
    if (old != OLD_WHOLE && disk->mounted[0])
    {
        // PFS says of a file that there is none where it couldn't read the way to it. The mount keeps that error, and tells it here.
        int status = disk->io->first(disk->io->context, 0, "");
        if (status < 0)
        {
            return -EIO;
        }

        disk->io->shut(disk->io->context);
    }

    if (old != OLD_WHOLE || record->state != OPLREC_MOVING)
    {
        return old;
    }

    // One a cut left torn says nothing: the job is settled once more.
    int beside = read_record_at(disk, OPLMOVE_ENDED, &ended);
    if (beside < 0)
    {
        return beside;
    }

    if (beside == OLD_WHOLE && ended.state != OPLREC_MOVING && strcmp(ended.id, record->id) == 0)
    {
        *record = ended;
    }

    return OLD_WHOLE;
}

static int rename_once(struct oplmove_disk *disk, const char *part, const char *path)
{
    int status = disk->io->rename(disk->io->context, 0, part, path);
    int settled = disk->io->settle_disk(disk->io->context);
    // A part that is gone is no error of its own, but what was changed must still come to the disk.
    return status < 0 && !(status == -ENOENT && settled < 0) ? status : settled;
}

// Puts part in place of the file at path: the one step both the setting and the record are changed by. ps2sdk's PFS makes a
// rename over a file as one change of the disk while the folder's names fit in one of its blocks, which folder_fits has seen.
//
// A write the disk refuses in the middle of it is another matter: PFS stops there, and then forgets the change's journal. The
// old file's room may count as free by then, though its name still stands, and the next file written there would go over it.
// More free zones than before tell that, and then the same rename once more ends it: it needs no room, as part has its own.
// Where nothing was freed it isn't tried, as a second refusal could leave more behind than the first.
//
// 0, or the error of the rename or of its way to the disk. The answer is not what to go by for what the file is now: the
// caller reads it again, from a fresh mount.
static int put_in_place(struct oplmove_disk *disk, const char *part, const char *path)
{
    u32 zone;
    u32 before = 0;
    u32 after = 0;
    int counted = disk->io->room(disk->io->context, 0, &zone, &before);
    int status = rename_once(disk, part, path);
    if (status < 0 && counted >= 0 && mount(disk, 0, COMMON, 1) == 0
        && disk->io->room(disk->io->context, 0, &zone, &after) >= 0 && after > before)
    {
        // Without part the change was whole, but for its answer.
        status = rename_once(disk, part, path);
        status = status == -ENOENT ? 0 : status;
    }

    disk->refused |= status < 0;
    return status;
}

// The reasons a record hands on: a warning of the disk outlives the job it was met in.
static int warns(const struct oplrec *record)
{
    return record->why == OPLMOVE_WHY_REFUSED || record->why == OPLMOVE_WHY_UNSURE;
}

// The end of a job that was cut, where __common/OPL has grown too big for a rename: the text as a file of its own beside the
// record, which read_record goes by. Not after a write that was refused, or may have been: the new file could then take the room
// of OPL's setting, which only a rename puts right. -EOVERFLOW there, and for any other record.
static int write_ended(struct oplmove_disk *disk, const struct oplrec *record, const char *text, u32 length)
{
    struct oplrec there;
    if (record->state == OPLREC_MOVING || disk->refused || warns(record))
    {
        return -EOVERFLOW;
    }

    int status = mount(disk, 0, COMMON, 1);
    int old = status < 0 ? status : read_record_at(disk, OPLMOVE_RECORD, &there);
    if (old < 0 || old != OLD_WHOLE || there.state != OPLREC_MOVING || strcmp(there.id, record->id) != 0)
    {
        return old < 0 ? old : -EOVERFLOW;
    }

    return stage(disk, OPLMOVE_ENDED, text, length);
}

// Puts the record in place of the one there is, whole or not at all: the new text beside it, on the disk and read back, then
// one rename, or write_ended's file where there can be none. What the disk holds after that decides, not what the rename answered. *placed is set as the rename is made.
static int write_record(struct oplmove_disk *disk, const struct oplrec *record, int keep_old, int *placed)
{
    char text[OPLREC_BYTES];
    int length = oplrec_format(record, text, sizeof(text));
    if (length < 0)
    {
        return length;
    }

    int status = mount(disk, 0, COMMON, 1);
    if (status < 0)
    {
        return status;
    }

    disk->io->make_folder(disk->io->context, 0, FOLDER); // the file's open tells whether it is there
    status = folder_fits(disk, 0);
    if (status < 0)
    {
        status = status == -EOVERFLOW ? write_ended(disk, record, text, (u32)length) : status;
        drop(disk, 0);
        return status;
    }

    if (keep_old)
    {
        char old[OPLREC_BYTES];
        status = put_in_place(disk, OPLMOVE_RECORD, OPLMOVE_RECORD ".bak");
        int again = mount(disk, 0, COMMON, 1);
        int there = again < 0 ? again : read_text(disk, 0, OPLMOVE_RECORD, old, sizeof(old));
        if (there != -ENOENT)
        {
            drop(disk, 0);
            return status < 0 ? status : there < 0 ? there : -EIO;
        }
    }

    status = stage(disk, OPLMOVE_RECORD PART, text, (u32)length);
    status = status < 0 ? status : folder_fits(disk, 0);
    if (status == 0)
    {
        *placed = 1;
        int renamed = put_in_place(disk, OPLMOVE_RECORD PART, OPLMOVE_RECORD);
        status = holds(disk, OPLMOVE_RECORD, text, (u32)length);
        status = status < 0 && renamed < 0 ? renamed : status;
    }

    if (status < 0)
    {
        remove_part(disk, OPLMOVE_RECORD PART);
        // The folder grew by that very name.
        status = status == -EOVERFLOW ? write_ended(disk, record, text, (u32)length) : status;
    }

    drop(disk, 0);
    return status;
}

// A write that the disk refused in __common is told above any other reason, however the job or the settle ends: what lies there,
// OPL's setting too, may not last.
static void refused(const struct oplmove_disk *disk, struct oplrec *record)
{
    if (disk->refused)
    {
        record->why = OPLMOVE_WHY_REFUSED;
        record->status = -EIO;
    }
}

// The record of a job whose switch was made.
static void switched(struct oplrec *record)
{
    record->state = OPLREC_DONE;
    record->removed = OPLREC_THERE;
    record->ready = 0;
    oplrec_forget(record, record->to);
    oplrec_add_left(record, record->from, record->date);
}

static int look(struct oplmove_disk *disk, struct oplrec *record, char *uses)
{
    char text[OPLREC_SETTING_BYTES];
    size_t length;
    memset(record, 0, sizeof(*record));
    int status = read_setting(disk, 0, uses, text, &length);
    int old = status < 0 ? status : read_record(disk, record);
    drop(disk, 0);
    return old == OLD_UNREADABLE || (old == OLD_WHOLE && !oplrec_knows(record, uses, text, length)) ? -EIO : old;
}

int oplmove_folder_others(const struct oplmove_io *io)
{
    struct oplmove_disk disk = {.io = io};
    char name[OPLMOVE_PATH_BYTES];
    int kind;
    u64 bytes;
    u8 time[8];
    int others = 0;
    int status = mount(&disk, 0, COMMON, 0);
    status = status < 0 ? status : io->first(io->context, 0, FOLDER);
    if (status >= 0)
    {
        while ((status = io->next(io->context, name, sizeof(name), &kind, &bytes, time)) > 0)
        {
            others |= !dots(name) && !is_own(name);
        }

        io->shut(io->context);
    }

    drop(&disk, 0);
    return status < 0 ? status : others;
}

int oplmove_look(const struct oplmove_io *io, struct oplrec *record, char *uses)
{
    struct oplmove_disk disk = {.io = io};
    return look(&disk, record, uses);
}

// --- What a partition holds ---

// Whether a name at a partition's root is one of Loadout's marks.
static int is_mark(const char *name)
{
    return strcmp(name, OPLMOVE_MARK) == 0 || strcmp(name, OPLMOVE_WHOLE) == 0;
}

// Whether the partition mounted at 1 holds nothing but, maybe, a mark: 1, 0 or an error.
static int holds_nothing(struct oplmove_disk *disk)
{
    void *context = disk->io->context;
    char name[OPLMOVE_PATH_BYTES];
    int kind;
    u64 bytes;
    u8 time[8];
    int status = disk->io->first(context, 1, "");
    if (status < 0)
    {
        return status;
    }

    while ((status = disk->io->next(context, name, sizeof(name), &kind, &bytes, time)) > 0)
    {
        if (!dots(name) && !is_mark(name))
        {
            break;
        }
    }

    disk->io->shut(context);
    return status < 0 ? status : status == 0;
}

// A mark of the partition mounted at 1 into mark (OPLREC_ID_BYTES), empty where there is none, or none of Loadout's. Whether the
// file is there, or an error.
static int read_mark(struct oplmove_disk *disk, const char *path, char *mark)
{
    char text[OPLREC_ID_BYTES];
    mark[0] = '\0';
    int got = read_text(disk, 1, path, text, OPLREC_ID_BYTES - 1);
    if (got == -ENOENT || got == -EFBIG)
    {
        return got == -EFBIG;
    }

    if (got < 0)
    {
        return got;
    }

    text[got] = '\0';
    strcpy(mark, text);
    return 1;
}

// Whether a settle may remove the record's to, which the disk has: 1, 0, or an error that says nothing of it. *unread tells of a
// 0 that is no plain one: what is there couldn't be read, or there is a mark without an id, which a read that failed can look like.
static int is_ours(struct oplmove_disk *disk, const struct oplrec *record, const char *uses, int *unread)
{
    char mark[OPLREC_ID_BYTES] = "";
    int nothing = 0;
    *unread = 0;
    int status = mount(disk, 1, record->to, 0);
    if (status == -EBUSY || status == -ENOMEM || status == -EMFILE || status == -ENODEV)
    {
        return status;
    }

    int opens = status == 0;
    if (opens)
    {
        // What can't be read is no proof: the partition then stays.
        int marked = read_mark(disk, OPLMOVE_MARK, mark);
        nothing = mount(disk, 1, record->to, 0);
        nothing = nothing < 0 ? nothing : holds_nothing(disk);
        *unread = marked < 0 || (marked > 0 && mark[0] == '\0') || nothing < 0;
    }

    status = drop(disk, 1);
    return status < 0 ? status : oplrec_is_ours(record, uses, opens, mark, nothing == 1);
}

// Whether a partition is gone for good, with nothing mounted there: 1, 0 where the list has it, or where the disk still waits
// with a change that may bring it back or take it away later, or the error of the disk's list.
static int is_gone(struct oplmove_disk *disk, const char *name)
{
    int there = disk->io->listed(disk->io->context, name);
    return there < 0 ? there : !there && !disk->io->waits(disk->io->context);
}

// What the record says of the new partition of a move that didn't end in its switch: gone, else also that it may still go, or
// still come, where the disk waits with a change. A reason's own status stays.
static void tell_removed(struct oplmove_disk *disk, struct oplrec *record, int gone)
{
    record->removed = gone ? OPLREC_GONE : OPLREC_THERE;
    if (!gone && record->status == 0 && disk->io->waits(disk->io->context))
    {
        record->status = LOADOUT_HDD_CHANGE_HELD;
    }
}

// The same as a cut move is ended later: one whose copy was whole stays, as OPL may have used it since, and is among those OPL
// left, so that it can go there again.
static void tell_left(struct oplmove_disk *disk, struct oplrec *record, int gone)
{
    tell_removed(disk, record, gone);
    if (!gone && record->ready && !disk->io->waits(disk->io->context))
    {
        record->removed = OPLREC_KEPT;
        oplrec_add_left(record, record->to, record->date);
    }
}

// Removes a partition, with nothing mounted: is_gone's answer, whatever the removal said.
static int remove_partition(struct oplmove_disk *disk, const char *name)
{
    int status = drop(disk, 0);
    status = status < 0 ? status : drop(disk, 1);
    if (status < 0)
    {
        return status;
    }

    disk->io->remove_partition(disk->io->context, name);
    disk->io->forget(disk->io->context);
    return is_gone(disk, name);
}

// --- The settle ---

// Whether conf_hdd.cfg still holds the text it had before the settle wrote beside it, and writes it again where it doesn't. After
// a write the disk refused in the middle of a switch, the file may lie on blocks that PFS takes for free, which the record just
// written was then given. 0, or an error.
static int keep_setting(struct oplmove_disk *disk, const char *text, size_t length)
{
    if (length == 0 || holds(disk, OPLMOVE_SETTING, text, (u32)length) == 0)
    {
        return 0;
    }

    int status = mount(disk, 0, COMMON, 1);
    status = status < 0 ? status : folder_fits(disk, 0);
    status = status < 0 ? status : stage(disk, OPLMOVE_SETTING PART, text, (u32)length);
    if (status == 0)
    {
        put_in_place(disk, OPLMOVE_SETTING PART, OPLMOVE_SETTING);
        disk->io->forget(disk->io->context);
        status = holds(disk, OPLMOVE_SETTING, text, (u32)length);
    }

    return status;
}

// What the texts beside the setting and the record say, in __common as read_record left it mounted: OPLMOVE_WHY_NONE where neither
// lies there whole; OPLMOVE_WHY_UNSURE where one does, as a rename was about to be made, or the disk refused a write in the middle
// of it, which look alike from here; OPLMOVE_WHY_REFUSED where the record's own text says so, from a settle that knew it and was cut.
static int sign_beside(struct oplmove_disk *disk, const struct oplrec *record)
{
    char text[OPLREC_BYTES];
    struct oplrec next;
    int length = read_text(disk, 0, OPLMOVE_RECORD PART, text, sizeof(text));
    if (length >= 0 && oplrec_parse(text, (size_t)length, &next) == 0 && strcmp(next.id, record->id) == 0)
    {
        return next.why == OPLMOVE_WHY_REFUSED ? OPLMOVE_WHY_REFUSED : OPLMOVE_WHY_UNSURE;
    }

    length = read_text(disk, 0, OPLMOVE_SETTING PART, text, OPLREC_SETTING_BYTES - 1);
    return length >= 0 && oplrec_sum(text, (size_t)length) == record->after ? OPLMOVE_WHY_UNSURE : OPLMOVE_WHY_NONE;
}

static int settle(struct oplmove_disk *disk, const char *id, struct oplrec *record)
{
    char wanted[OPLREC_ID_BYTES + 1]; // id may be record's own; one too long stays another one
    snprintf(wanted, sizeof(wanted), "%s", id);
    char uses[OPLREC_NAME_BYTES];
    char text[OPLREC_SETTING_BYTES];
    size_t length;
    int status = read_setting(disk, 0, uses, text, &length);
    int old = status < 0 ? status : read_record(disk, record);
    if (old < 0 || old == OLD_UNREADABLE)
    {
        return -EIO;
    }

    if (old == OLD_NONE)
    {
        return -ENOENT;
    }

    if (strcmp(record->id, wanted) != 0)
    {
        return -ESTALE;
    }

    if (!oplrec_knows(record, uses, text, length))
    {
        return -EIO;
    }

    enum oplrec_now now = oplrec_judge(record, uses, NULL);
    if (now != OPLREC_NOW_STOPPED && now != OPLREC_NOW_SWITCHED)
    {
        return -ENOENT;
    }

    // What is known of the disk already, by the job in this run or by the record, stands above what it looks like.
    int sign = sign_beside(disk, record);
    int unsure = record->why == OPLMOVE_WHY_UNSURE || sign != OPLMOVE_WHY_NONE;
    disk->refused |= record->why == OPLMOVE_WHY_REFUSED || sign == OPLMOVE_WHY_REFUSED;
    record->why = unsure ? OPLMOVE_WHY_UNSURE : OPLMOVE_WHY_NONE;
    record->status = 0;
    // The setting's text beside it goes last where it is a sign, as a settle that is cut goes by it when it is made again. One that
    // isn't whole says nothing, and goes first.
    if (!unsure)
    {
        remove_part(disk, OPLMOVE_SETTING PART);
    }

    if (now == OPLREC_NOW_SWITCHED)
    {
        switched(record);
    }
    else
    {
        if (record->job == OPLREC_MOVE)
        {
            int gone = is_gone(disk, record->to);
            if (gone == 0)
            {
                int unread;
                gone = is_ours(disk, record, uses, &unread);
                gone = gone > 0 ? remove_partition(disk, record->to) : gone;
            }

            if (gone < 0)
            {
                return gone;
            }

            tell_left(disk, record, gone);
        }

        record->state = OPLREC_CANCELLED;
    }

    int placed = 0;
    refused(disk, record);
    status = write_record(disk, record, 0, &placed);
    int kept = keep_setting(disk, text, length);
    if (unsure && status == 0 && kept == 0)
    {
        remove_part(disk, OPLMOVE_SETTING PART);
    }

    refused(disk, record);
    return status < 0 ? status : kept;
}

int oplmove_settle_refused(const struct oplmove_io *io, const char *id, int refused_before, struct oplrec *record)
{
    struct oplmove_disk disk = {.io = io, .refused = refused_before};
    int status = settle(&disk, id, record);
    drop(&disk, 0);
    drop(&disk, 1);
    return status;
}

int oplmove_settle(const struct oplmove_io *io, const char *id, struct oplrec *record)
{
    return oplmove_settle_refused(io, id, 0, record);
}

// Whether the record tells of a job that was cut and not settled, with uses the partition OPL's setting names.
static int unsettled(const struct oplrec *record, const char *uses)
{
    enum oplrec_now now = oplrec_judge(record, uses, NULL);
    return now == OPLREC_NOW_STOPPED || now == OPLREC_NOW_SWITCHED;
}

// How often the disk is asked before an error lets go of what a job holds: each time on a mount of its own, as PFS answers every
// call of a mount with the first error it met there.
#define HOLD_LOOKS 3

int oplmove_unsettled(const struct oplmove_io *io)
{
    struct oplrec record;
    char uses[OPLREC_NAME_BYTES];
    int old = -EIO;
    for (int i = 0; i < HOLD_LOOKS && old < 0; i++)
    {
        old = oplmove_look(io, &record, uses);
    }

    return old == 1 && unsettled(&record, uses);
}

// OPL's setting and the record as the disk has them now, with nothing left mounted. *setting is read_setting's answer, with uses
// and *length; one that can't be read, or names no partition, doesn't hide the record. The answer is read_record's; after an error
// the record has an id where its own text was read, and only the one that ends it (OPLMOVE_ENDED) wasn't.
static int read_both(struct oplmove_disk *disk, struct oplrec *record, int *setting, char *uses, size_t *length)
{
    char text[OPLREC_SETTING_BYTES];
    memset(record, 0, sizeof(*record));
    *setting = read_setting(disk, 0, uses, text, length);
    int old = *setting < 0 ? -EIO : read_record(disk, record);
    if (old < 0)
    {
        // Once more on a mount of its own: the last one answers every call with the error it met first.
        old = mount(disk, 0, COMMON, 0);
        old = old < 0 ? old : read_record(disk, record);
    }

    drop(disk, 0);
    return old;
}

// Whether a settle may still have to do with the record's job, by what read_both found: also where the setting can't be read, and
// without its file, where it is OPL's fallback and the record gainsays that. Each can be read again, or be there again.
static int may_settle(const struct oplrec *record, int setting, const char *uses, size_t length)
{
    return setting < 0 || unsettled(record, uses) || (length == 0 && oplrec_judge(record, uses, NULL) == OPLREC_NOW_ELSEWHERE);
}

int oplmove_would_remove(const struct oplmove_io *io, char *name)
{
    struct oplmove_disk disk = {.io = io};
    struct oplrec record;
    char uses[OPLREC_NAME_BYTES];
    size_t length;
    int setting;
    name[0] = '\0';
    for (int i = 0; i < HOLD_LOOKS; i++)
    {
        int old = read_both(&disk, &record, &setting, uses, &length);
        int read = record.id[0] != '\0';
        if (old < 0 && !read)
        {
            continue;
        }

        // Nothing goes by a text that is no record, by a switch, or where OPL may have used the whole copy since (oplrec_is_ours),
        // nor what OPL uses now.
        int goes = read && record.job == OPLREC_MOVE && record.state == OPLREC_MOVING && !record.ready
                   && may_settle(&record, setting, uses, length) && !(setting == 0 && strcmp(uses, record.to) == 0);
        int gone = goes ? is_gone(&disk, record.to) : 1;
        if (gone > 0)
        {
            name[0] = '\0';
            return 0;
        }

        // Only a look that says plainly that it isn't the job's lets go from here on: what can't be read now, a settle may read
        // later. It is judged as a settle judges it that finds OPL's setting where the job began.
        int unread;
        strcpy(name, record.to);
        int ours = gone < 0 ? gone : is_ours(&disk, &record, record.from, &unread);
        if (ours > 0 && old >= 0)
        {
            return 1;
        }

        if (ours == 0 && !unread)
        {
            name[0] = '\0';
            return 0;
        }
    }

    return name[0] != '\0' ? 1 : -EIO;
}

int oplmove_holds(const struct oplmove_io *io, const char *name)
{
    struct oplmove_disk disk = {.io = io};
    struct oplrec record;
    char uses[OPLREC_NAME_BYTES];
    size_t length;
    int setting = -EIO;
    int old = -EIO;
    for (int i = 0; i < HOLD_LOOKS && (setting < 0 || old < 0); i++)
    {
        old = read_both(&disk, &record, &setting, uses, &length);
    }

    if (old != OLD_WHOLE)
    {
        return 0;
    }

    int named = strcmp(record.from, name) == 0 || strcmp(record.to, name) == 0;
    for (int i = 0; i < record.left_count; i++)
    {
        named |= strcmp(record.left[i].name, name) == 0;
    }

    return named && may_settle(&record, setting, uses, length);
}

int oplmove_forget(const struct oplmove_io *io, const char *name)
{
    struct oplmove_disk disk = {.io = io};
    struct oplrec record;
    char uses[OPLREC_NAME_BYTES];
    int status = look(&disk, &record, uses);
    int filled = status > 0 && record.ready && strcmp(record.to, name) == 0;
    if (status <= 0 || !(oplrec_forget(&record, name) || filled))
    {
        return status < 0 ? status : 0;
    }

    // A partition made later under its name is another one.
    record.ready = filled && record.state != OPLREC_MOVING ? 0 : record.ready;

    // OPL's setting may lie on room that counts as free, which the record's new text could take: only a settle looks after that.
    if (unsettled(&record, uses))
    {
        return -EBUSY;
    }

    int placed = 0;
    status = write_record(&disk, &record, 0, &placed);
    if (status == 0 && disk.refused)
    {
        refused(&disk, &record);
        status = write_record(&disk, &record, 0, &placed);
    }

    return status < 0 ? status : 1;
}

// --- A setting that is lost ---

// Whether OPL's setting is lost: 1, 0, or -EIO where it can't be known. *old and record are the record's; __common stays mounted.
static int is_lost(struct oplmove_disk *disk, struct oplrec *record, int *old)
{
    static const char key[] = "hdd_partition";
    char text[OPLREC_SETTING_BYTES];
    char name[OPLREC_NAME_BYTES];
    memset(record, 0, sizeof(*record));
    *old = OLD_NONE;
    if (mount(disk, 0, COMMON, 0) < 0)
    {
        return !disk->common && disk->io->listed(disk->io->context, COMMON) == 0 ? 0 : -EIO;
    }

    int got = read_text(disk, 0, OPLMOVE_SETTING, text, OPLREC_SETTING_BYTES - 1);
    *old = got >= 0 || got == -ENOENT ? read_record(disk, record) : -EIO;
    if (*old < 0)
    {
        return -EIO;
    }

    if (got == -ENOENT)
    {
        // OPL has none until its partition is another than its fallback, so none is lost but where something tells of one: the
        // record, one that can't be read too, or the lost file kept by a choice that was cut.
        char kept[OPLREC_SETTING_BYTES];
        return *old == OLD_UNREADABLE || read_text(disk, 0, OPLMOVE_LOST, kept, sizeof(kept)) != -ENOENT
               || (*old == OLD_WHOLE
                   && (!oplrec_knows(record, FALLBACK, "", 0) || oplrec_judge(record, FALLBACK, NULL) == OPLREC_NOW_ELSEWHERE));
    }

    int named = config_opl_partition(text, (size_t)got, name, sizeof(name));
    if (named != -ENOENT && named != -EILSEQ)
    {
        return 0;
    }

    // Another file's bytes. One that names the key anywhere may still be somebody's setting.
    for (int i = 0; i + (int)sizeof(key) - 1 <= got; i++)
    {
        if (memcmp(text + i, key, sizeof(key) - 1) == 0)
        {
            return 0;
        }
    }

    return 1;
}

int oplmove_lost(const struct oplmove_io *io)
{
    struct oplmove_disk disk = {.io = io};
    struct oplrec record;
    int old;
    int lost = is_lost(&disk, &record, &old);
    drop(&disk, 0);
    return lost;
}

// Whether the partition mounted at 1 holds what OPL makes there: 1, 0 or an error.
static int holds_opl(struct oplmove_disk *disk)
{
    static const char *const folders[] = {"CFG", "ART", "VMC", "CD", "DVD", "THM", "LNG", "CHT"};
    char name[OPLMOVE_PATH_BYTES];
    int kind;
    u64 bytes;
    u8 time[8];
    int found = 0;
    int status = disk->io->first(disk->io->context, 1, "");
    if (status < 0)
    {
        return status;
    }

    while ((status = disk->io->next(disk->io->context, name, sizeof(name), &kind, &bytes, time)) > 0)
    {
        found |= kind == OPLMOVE_FILE && strcmp(name, "conf_opl.cfg") == 0;
        for (int i = 0; i < (int)(sizeof(folders) / sizeof(folders[0])); i++)
        {
            found |= kind == OPLMOVE_FOLDER && strcmp(name, folders[i]) == 0;
        }
    }

    disk->io->shut(disk->io->context);
    return status < 0 ? status : found;
}

// The record of a job that was cut, ended before OPL's setting is written anew: a settle then has nothing to do, and removes no
// partition, as nobody can tell any more whether OPL used the job's new one meanwhile.
static int end_record(struct oplmove_disk *disk, struct oplrec *record, const char *name)
{
    if (record->why != OPLMOVE_WHY_REFUSED)
    {
        record->why = OPLMOVE_WHY_UNSURE;
        record->status = 0;
    }

    if ((record->job == OPLREC_SWITCH || record->ready) && strcmp(record->to, name) == 0)
    {
        switched(record);
    }
    else
    {
        int gone = record->job == OPLREC_MOVE ? is_gone(disk, record->to) : 0;
        if (gone < 0)
        {
            return gone;
        }

        record->state = OPLREC_CANCELLED;
        if (record->job == OPLREC_MOVE)
        {
            tell_left(disk, record, gone);
        }
    }

    int placed = 0;
    return write_record(disk, record, 0, &placed);
}

// Whether the partition mounted at 1 may be chosen, by what is known of a copy in it: 0; -EACCES for one that no record says OPL
// could use, and whose mark isn't followed by the one of a whole copy; or an error. The record is NULL where there is none, or
// none to be read: then only the partition can tell.
static int may_choose(struct oplmove_disk *disk, const struct oplrec *record, const char *name)
{
    char mark[OPLREC_ID_BYTES];
    char whole[OPLREC_ID_BYTES];
    int marked = read_mark(disk, OPLMOVE_MARK, mark);
    int status = marked < 0 ? marked : read_mark(disk, OPLMOVE_WHOLE, whole);
    if (status < 0)
    {
        return status;
    }

    if (record != NULL && record->job == OPLREC_MOVE && record->state != OPLREC_DONE && !record->ready
        && strcmp(mark, record->id) == 0)
    {
        return -EACCES;
    }

    int known = record != NULL && oplrec_may_switch(record, "", name);
    return marked && !known && (mark[0] == '\0' || strcmp(mark, whole) != 0) ? -EACCES : 0;
}

// The first name free for a setting that was lost: 0, -EEXIST for none, or an error. A name whose file can't be read is taken,
// as that one's room may be another file's; the next is looked at on a fresh mount.
static int free_lost(struct oplmove_disk *disk, char *path, size_t size)
{
    char text[OPLREC_SETTING_BYTES];
    for (int i = 1; i <= OPLMOVE_LOST_MAX; i++)
    {
        snprintf(path, size, i == 1 ? OPLMOVE_LOST : OPLMOVE_LOST "%d", i);
        int got = read_text(disk, 0, path, text, sizeof(text));
        if (got == -ENOENT)
        {
            return 0;
        }

        int status = got < 0 && got != -EFBIG ? mount(disk, 0, COMMON, 1) : 0;
        if (status < 0)
        {
            return status;
        }
    }

    return -EEXIST;
}

static int choose(struct oplmove_disk *disk, const char *name, int confirmed)
{
    struct oplrec record;
    char lost[sizeof(OPLMOVE_LOST) + 1];
    char uses[OPLREC_NAME_BYTES];
    char line[OPLREC_SETTING_BYTES];
    size_t length;
    int old;
    if (!oplrec_name_ok(name) || name[0] != '+')
    {
        return -EINVAL;
    }

    int status = is_lost(disk, &record, &old);
    if (status <= 0)
    {
        return status < 0 ? status : -ESTALE;
    }

    // To be written, as in may_go_to: a partition that is about to go is refused.
    status = mount(disk, 1, name, 1);
    status = status < 0 ? status : may_choose(disk, old == OLD_WHOLE ? &record : NULL, name);
    if (status < 0)
    {
        return status;
    }

    int cut = old == OLD_WHOLE && record.state == OPLREC_MOVING;
    status = holds_opl(disk);
    status = status < 0 ? status : status == 0 ? -ENOENT : drop(disk, 1);
    if (status < 0 || !confirmed)
    {
        return status < 0 ? status : -ECANCELED;
    }

    status = mount(disk, 0, COMMON, 1);
    status = status < 0 ? status : folder_fits(disk, 0);
    int there = status < 0 ? status : read_text(disk, 0, OPLMOVE_SETTING, line, sizeof(line));
    status = there < 0 && there != -ENOENT && there != -EFBIG ? there : 0;
    status = status < 0 || there == -ENOENT ? status : free_lost(disk, lost, sizeof(lost));
    status = status < 0 || !cut ? status : end_record(disk, &record, name);
    status = status < 0 ? status : mount(disk, 0, COMMON, 1);
    if (status < 0)
    {
        return status;
    }

    // The lost file's blocks may be another file's by now, or count as free, and what replaces or removes a file frees them. So
    // it stays, under a name of its own, and the new text is written only then, on room that is its own.
    disk->io->make_folder(disk->io->context, 0, FOLDER);
    status = folder_fits(disk, 0);
    status = status < 0 || there == -ENOENT ? status : put_in_place(disk, OPLMOVE_SETTING, lost);
    status = status == -ENOENT ? 0 : status;
    // As OPL writes it, which the record of any job knows (oplrec_knows).
    snprintf(line, sizeof(line), "hdd_partition=%s\r\n", name);
    status = status < 0 ? status : stage(disk, OPLMOVE_SETTING PART, line, (u32)strlen(line));
    status = status < 0 ? status : folder_fits(disk, 0);
    if (status == 0)
    {
        status = put_in_place(disk, OPLMOVE_SETTING PART, OPLMOVE_SETTING);
        int kept = holds(disk, OPLMOVE_SETTING, line, (u32)strlen(line));
        int read = read_setting(disk, 0, uses, line, &length);
        status = status < 0 ? status : kept < 0 ? kept : read < 0 || strcmp(uses, name) != 0 ? -EIO : 0;
    }

    return status;
}

int oplmove_choose(const struct oplmove_io *io, const char *name, int confirmed)
{
    struct oplmove_disk disk = {.io = io};
    int status = choose(&disk, name, confirmed);
    drop(&disk, 0);
    drop(&disk, 1);
    if (confirmed)
    {
        io->forget(io->context);
    }

    return status;
}

// --- The start ---

static struct oplmove_entry *entry(const struct oplmove *move, u32 index)
{
    return (struct oplmove_entry *)(void *)move->list + index;
}

static const char *path_of(const struct oplmove *move, u32 index)
{
    return (const char *)move->list + entry(move, index)->path;
}

// The list's memory and the two buffers, taken once.
static int take_memory(struct oplmove *move)
{
    for (u32 bytes = OPLMOVE_LIST_BYTES; bytes >= OPLMOVE_LIST_LEAST; bytes /= 2)
    {
        move->memory = malloc(bytes + 2 * OPLMOVE_CHUNK + 64);
        if (move->memory != NULL)
        {
            // The disk's drivers take whole cache lines best.
            move->buffers[0] = move->memory + (64 - (size_t)move->memory % 64) % 64;
            move->buffers[1] = move->buffers[0] + OPLMOVE_CHUNK;
            move->list = move->buffers[1] + OPLMOVE_CHUNK;
            move->list_bytes = bytes;
            return 0;
        }
    }

    return -ENOMEM;
}

// Adds an entry to the list: 0, or -ENOMEM when it is full.
static int add(struct oplmove *move, u32 parent, const char *path, int kind, u32 bytes, const u8 *time)
{
    size_t length = strlen(path) + 1;
    if ((u64)(move->count + 1) * sizeof(struct oplmove_entry) + length > move->text)
    {
        return -ENOMEM;
    }

    move->text -= (u32)length;
    memcpy(move->list + move->text, path, length);
    struct oplmove_entry *added = entry(move, move->count++);
    memset(added, 0, sizeof(*added));
    added->path = move->text;
    added->parent = parent;
    added->kind = (u8)kind;
    added->bytes = bytes;
    memcpy(added->time, time, sizeof(added->time));
    return 0;
}

// Whether a job from record's from may begin, and what its record takes over. Nothing is changed.
static int may_start(struct oplmove *move, struct oplrec *old, char *uses)
{
    struct oplmove_disk *disk = &move->disk;
    char text[OPLREC_SETTING_BYTES];
    char out[OPLREC_SETTING_BYTES];
    size_t length;
    size_t out_length;
    if (read_setting(disk, 0, uses, text, &length) < 0)
    {
        return -EACCES;
    }

    if (strcmp(uses, move->record.from) != 0)
    {
        return -ESTALE;
    }

    move->old = read_record(disk, old);
    if (move->old < 0)
    {
        return move->old;
    }

    if (strcmp(move->record.from, move->record.to) == 0)
    {
        return 0;
    }

    if (move->old == OLD_WHOLE && !oplrec_knows(old, uses, text, length))
    {
        return -EACCES;
    }

    // Said now, not after the copy.
    int status = oplrec_setting(text, length, move->record.to, out, sizeof(out), &out_length);
    status = status < 0 || !disk->mounted[0] ? status : folder_fits(disk, move->record.job == OPLREC_MOVE);
    if (status < 0)
    {
        return status;
    }

    move->record.before = oplrec_sum(text, length);
    move->record.after = oplrec_sum(out, out_length);
    oplrec_take_over(&move->record, move->old == OLD_WHOLE ? old : NULL, uses);
    return 0;
}

// Whether the old record tells of a job that was cut and not settled: -EBUSY. A new record would forget its unfinished
// partition, and nothing could remove it as Loadout's any more. And after a refused write OPL's setting may lie on room that
// counts as free, where a new job's first file would go over it: only a settle looks after that.
static int may_forget(const struct oplmove *move, const struct oplrec *old, const char *uses)
{
    return move->old == OLD_WHOLE && unsettled(old, uses) ? -EBUSY : 0;
}

static void begin(struct oplmove *move, const struct oplmove_io *io, const struct oplrec *record, int job)
{
    memset(move, 0, sizeof(*move));
    move->io = *io;
    move->disk.io = &move->io;
    move->from = -1;
    move->to = -1;
    memcpy(move->record.id, record->id, sizeof(record->id));
    memcpy(move->record.from, record->from, sizeof(record->from));
    memcpy(move->record.to, record->to, sizeof(record->to));
    memcpy(move->record.date, record->date, sizeof(record->date));
    move->record.job = job;
    move->record.mib = job == OPLREC_MOVE ? record->mib : 0;
    move->record.state = OPLREC_MOVING;
}

int oplmove_start(struct oplmove *move, const struct oplmove_io *io, const struct oplrec *record)
{
    static const u8 no_time[8];
    char text[OPLREC_BYTES];
    char uses[OPLREC_NAME_BYTES];
    struct oplrec old;
    begin(move, io, record, OPLREC_MOVE);
    // OPL keeps its folders at the root of a partition named +..., and in a folder OPL of any other.
    if (oplrec_format(&move->record, text, sizeof(text)) < 0 || record->from[0] != '+' || record->to[0] != '+'
        || strcmp(record->to, FALLBACK) == 0 || record->mib == 0)
    {
        return -EINVAL;
    }

    int status = may_start(move, &old, uses);
    status = status < 0 ? status : may_forget(move, &old, uses);
    if (status == 0)
    {
        // Asked before the record names it: a settle could take a partition somebody else made for the job's.
        int there = move->io.listed(move->io.context, move->record.to);
        status = there < 0 ? there : there > 0 ? -EEXIST : take_memory(move);
    }

    int dropped = drop(&move->disk, 0);
    status = status < 0 ? status : dropped;
    if (status < 0)
    {
        oplmove_free(move);
        return status;
    }

    oplrec_forget(&move->record, move->record.to); // one of that name is gone
    move->text = move->list_bytes;
    add(move, 0, "", OPLMOVE_FOLDER, 0, no_time);
    move->phase = PHASE_LIST;
    move->at = OPLMOVE_AT_LIST;
    move->running = 1;
    return 0;
}

// Whether OPL may be switched to the partition: it opens, holds something, and isn't the unfinished one of the old record's
// move, whatever the names say.
static int may_go_to(struct oplmove *move, const struct oplrec *old, const char *uses)
{
    struct oplmove_disk *disk = &move->disk;
    char mark[OPLREC_ID_BYTES];
    if (!oplrec_may_switch(old, uses, move->record.to))
    {
        return -EACCES;
    }

    // Opened to be written, though nothing is: the disk's driver refuses that for a partition that a change it couldn't end yet
    // takes away (LOADOUT_HDD_CHANGE_HELD), and OPL's setting must never name one that goes.
    int status = mount(disk, 1, move->record.to, 1);
    status = status < 0 ? status : read_mark(disk, OPLMOVE_MARK, mark);
    if (status < 0)
    {
        return status;
    }

    if (old != NULL && old->job == OPLREC_MOVE && old->state != OPLREC_DONE && !old->ready && strcmp(uses, old->to) != 0
        && strcmp(mark, old->id) == 0)
    {
        return -EACCES;
    }

    status = holds_nothing(disk);
    return status < 0 ? status : status > 0 ? -ENOENT : 0;
}

int oplmove_switch(struct oplmove *move, const struct oplmove_io *io, const struct oplrec *record)
{
    char text[OPLREC_BYTES];
    char uses[OPLREC_NAME_BYTES];
    struct oplrec old;
    begin(move, io, record, OPLREC_SWITCH);
    move->at = OPLMOVE_AT_SWITCH;
    int stays = strcmp(record->from, record->to) == 0;
    if (stays ? !oplrec_name_ok(record->to) : oplrec_format(&move->record, text, sizeof(text)) < 0)
    {
        return -EINVAL;
    }

    int status = may_start(move, &old, uses);
    if (status == 0 && !stays)
    {
        status = may_go_to(move, move->old == OLD_WHOLE ? &old : NULL, uses);
        status = status < 0 ? status : may_forget(move, &old, uses);
    }

    if (status == 0 && stays && move->old == OLD_WHOLE)
    {
        status = settle(&move->disk, old.id, &old);
        status = status == -ENOENT ? 0 : status;
        if (status == 0 && warns(&old))
        {
            move->record.why = old.why;
            move->record.status = old.status;
        }
    }

    int dropped = drop(&move->disk, 0);
    dropped = dropped < 0 ? dropped : drop(&move->disk, 1);
    status = status < 0 ? status : dropped;
    if (status < 0)
    {
        oplmove_free(move);
        return status;
    }

    move->record.state = stays ? OPLREC_DONE : OPLREC_MOVING;
    move->phase = PHASE_RECORD;
    move->running = !stays;
    return 0;
}

// --- The end of a job ---

static int over(struct oplmove *move)
{
    void *context = move->io.context;
    if (move->from >= 0)
    {
        move->io.close(context, move->from);
    }

    if (move->to >= 0)
    {
        move->io.close(context, move->to);
    }

    if (move->listing)
    {
        move->io.shut(context);
    }

    move->from = -1;
    move->to = -1;
    move->listing = 0;
    drop(&move->disk, 0);
    drop(&move->disk, 1);
    free(move->memory);
    move->memory = NULL;
    move->list = NULL;
    move->running = 0;
    return 0;
}

void oplmove_free(struct oplmove *move)
{
    over(move);
}

// Ends a job whose switch wasn't made: what it made is removed, and its record says how it ended. OPL's old partition is as
// it was. The new one goes only when this job made it and conf_hdd.cfg, read now, names another.
static int undone(struct oplmove *move, int state, int why, int status)
{
    struct oplrec *record = &move->record;
    over(move);
    record->state = state;
    record->why = why;
    record->status = status;
    record->ready = 0; // OPL wasn't started meanwhile, so its new one goes
    refused(&move->disk, record);
    if (move->staged)
    {
        remove_part(&move->disk, OPLMOVE_SETTING PART);
    }

    int known = 1;
    if (record->job == OPLREC_MOVE && move->made)
    {
        char uses[OPLREC_NAME_BYTES];
        char text[OPLREC_SETTING_BYTES];
        size_t length;
        known = read_setting(&move->disk, 0, uses, text, &length) == 0;
        tell_removed(&move->disk, record, known && strcmp(uses, record->to) != 0 && remove_partition(&move->disk, record->to) == 1);
    }
    else if (record->job == OPLREC_MOVE)
    {
        // A make that failed removes what it made, and doesn't say whether it could. One the disk took only a part of isn't in
        // its list, and yet may come: it isn't said to be gone.
        tell_removed(&move->disk, record,
                     move->phase != PHASE_MAKE || (status != LOADOUT_HDD_CHANGE_HELD && is_gone(&move->disk, record->to) == 1));
    }

    // The record goes on saying "moving" where OPL's setting can't be read now: a settle removes the partition once it can.
    if (move->recorded && known)
    {
        int placed = 0;
        refused(&move->disk, record);
        write_record(&move->disk, record, 0, &placed);
    }

    refused(&move->disk, record);

    return over(move);
}

static int failed(struct oplmove *move, int why, int status, const char *path)
{
    snprintf(move->path, sizeof(move->path), "%s", path);
    return undone(move, OPLREC_FAILED, why, status);
}

// --- The list of everything in the old partition ---

static int open_folder(struct oplmove *move, int at)
{
    int status = move->io.first(move->io.context, at, path_of(move, move->folder));
    move->listing = status >= 0;
    return status < 0 ? status : 0;
}

static int shut_folder(struct oplmove *move)
{
    move->listing = 0;
    return move->io.shut(move->io.context);
}

// The next folder of the list after the one listed: 1, or 0 when it was the last.
static int next_folder(struct oplmove *move)
{
    do
    {
        move->folder++;
    } while (move->folder < move->count && entry(move, move->folder)->kind != OPLMOVE_FOLDER);

    return move->folder < move->count;
}

// The path of a name in the folder being listed: 0, or -ENAMETOOLONG with as much of it as there is room for.
static int join(const struct oplmove *move, const char *name, char *path)
{
    const char *folder = path_of(move, move->folder);
    int length = snprintf(path, OPLMOVE_PATH_BYTES, "%s%s%s", folder, folder[0] != '\0' ? "/" : "", name);
    return length > OPLMOVE_PATH_MAX ? -ENAMETOOLONG : 0;
}

// Whether the name found in the folder being listed can be copied.
static int may_copy(const struct oplmove *move, const char *name, int kind, u64 bytes)
{
    if ((kind != OPLMOVE_FILE && kind != OPLMOVE_FOLDER) || name[0] == '\0' || strchr(name, '/') != NULL)
    {
        return -EINVAL;
    }

    // A folder in a mark's place.
    if (move->folder == 0 && is_mark(name))
    {
        return -EINVAL;
    }

    return kind == OPLMOVE_FILE && bytes > 0xFFFFFFFFull ? -EFBIG : 0;
}

static int step_list(struct oplmove *move)
{
    int status = move->disk.mounted[0] ? 0 : mount(&move->disk, 0, move->record.from, 0);
    if (status == 0 && !move->listing)
    {
        status = open_folder(move, 0);
    }

    if (status < 0)
    {
        return failed(move, OPLMOVE_WHY_READ, status, path_of(move, move->folder));
    }

    for (int i = 0; i < OPLMOVE_LIST_STEP; i++)
    {
        char name[OPLMOVE_PATH_BYTES];
        char path[OPLMOVE_PATH_BYTES];
        int kind = 0;
        u64 bytes = 0;
        u8 time[8] = {0};
        status = move->io.next(move->io.context, name, sizeof(name), &kind, &bytes, time);
        if (status < 0)
        {
            return failed(move, status == -ENAMETOOLONG ? OPLMOVE_WHY_CANT_COPY : OPLMOVE_WHY_READ, status,
                          path_of(move, move->folder));
        }

        if (status == 0)
        {
            status = shut_folder(move);
            if (status < 0)
            {
                return failed(move, OPLMOVE_WHY_READ, status, path_of(move, move->folder));
            }

            if (!next_folder(move))
            {
                move->phase = PHASE_RECORD;
            }

            return 1;
        }

        // The marks an earlier move left there aren't copied.
        if (dots(name) || (move->folder == 0 && kind == OPLMOVE_FILE && is_mark(name)))
        {
            continue;
        }

        status = join(move, name, path);
        status = status < 0 ? status : may_copy(move, name, kind, bytes);
        status = status < 0 ? status : add(move, move->folder, path, kind, kind == OPLMOVE_FILE ? (u32)bytes : 0, time);
        if (status < 0)
        {
            return failed(move, OPLMOVE_WHY_CANT_COPY, status, path);
        }

        if (kind == OPLMOVE_FILE)
        {
            move->files++;
            move->bytes += bytes;
        }
    }

    return 1;
}

// --- The new partition ---

static int step_record(struct oplmove *move)
{
    int status = drop(&move->disk, 0);
    if (status == 0)
    {
        status = write_record(&move->disk, &move->record, move->old == OLD_UNREADABLE, &move->recorded);
    }

    if (status < 0)
    {
        return failed(move, OPLMOVE_WHY_RECORD, status, "");
    }

    move->phase = move->record.job == OPLREC_MOVE ? PHASE_MAKE : PHASE_STAGE;
    move->at = move->record.job == OPLREC_MOVE ? OPLMOVE_AT_MAKE : OPLMOVE_AT_SWITCH;
    return 1;
}

static int step_make(struct oplmove *move)
{
    int status = move->io.make_partition(move->io.context, move->record.to, move->record.mib);
    move->made = status >= 0;
    move->io.forget(move->io.context);
    if (status < 0)
    {
        return failed(move, OPLMOVE_WHY_MAKE, status, "");
    }

    move->phase = PHASE_MARK;
    return 1;
}

// Whether everything in the list fits, each file in its zones and one more, each folder in two.
static int fits(struct oplmove *move)
{
    u32 zone = 0;
    u32 free_zones = 0;
    int status = move->io.room(move->io.context, 1, &zone, &free_zones);
    if (status < 0 || zone == 0)
    {
        return status < 0 ? status : -EIO;
    }

    u64 need = 2; // the mark of a whole copy
    u64 names = 0;
    for (u32 i = 1; i < move->count; i++)
    {
        const struct oplmove_entry *item = entry(move, i);
        const char *slash = strrchr(path_of(move, i), '/');
        names += name_bytes(slash != NULL ? slash + 1 : path_of(move, i));
        need += item->kind == OPLMOVE_FOLDER ? 2 : ((u64)item->bytes + zone - 1) / zone + 1;
    }

    // The names of a big folder take zones of their own, at worst twice what they are long, as none crosses a sector.
    need += 2 * names / zone;
    return need > free_zones ? -ENOSPC : 0;
}

// Writes a mark into the new partition, which stays mounted to be written.
static int write_mark(struct oplmove *move, const char *path)
{
    const char *id = move->record.id;
    int status = mount(&move->disk, 1, move->record.to, 1);
    status = status < 0 ? status : write_text(&move->disk, 1, path, id, (u32)strlen(id));
    // On the disk before anything else is: what comes next goes by it.
    status = status < 0 ? status : move->io.settle_disk(move->io.context);
    // And read back from the disk: PFS can lose a file's last bytes without a word as it closes it.
    char mark[OPLREC_ID_BYTES] = "";
    status = status < 0 ? status : mount(&move->disk, 1, move->record.to, 1);
    status = status < 0 ? status : read_mark(&move->disk, path, mark);
    return status < 0 ? status : strcmp(mark, id) != 0 ? -EIO : 0;
}

static int step_mark(struct oplmove *move)
{
    int status = write_mark(move, OPLMOVE_MARK);
    if (status < 0)
    {
        return failed(move, OPLMOVE_WHY_WRITE, status, OPLMOVE_MARK);
    }

    status = fits(move);
    if (status < 0)
    {
        return failed(move, status == -ENOSPC ? OPLMOVE_WHY_ROOM : OPLMOVE_WHY_WRITE, status, "");
    }

    status = mount(&move->disk, 0, move->record.from, 0);
    if (status < 0)
    {
        return failed(move, OPLMOVE_WHY_READ, status, "");
    }

    move->phase = PHASE_FOLDERS;
    move->at = OPLMOVE_AT_COPY;
    move->cursor = 1;
    return 1;
}

// Which files next_entry gives.
enum
{
    ALL_FILES = -1,
    OTHER_FILES,
    CARD_FILES,
};

// The first entry of this kind from index on, or the list's count.
static u32 next_entry(const struct oplmove *move, u32 index, int kind, int which)
{
    for (; index < move->count; index++)
    {
        if (entry(move, index)->kind == kind
            && (which == ALL_FILES || (strncmp(path_of(move, index), CARDS, sizeof(CARDS) - 1) == 0) == which))
        {
            break;
        }
    }

    return index;
}

static int step_folders(struct oplmove *move)
{
    move->cursor = next_entry(move, move->cursor, OPLMOVE_FOLDER, ALL_FILES);
    if (move->cursor < move->count)
    {
        const char *path = path_of(move, move->cursor++);
        int status = move->io.make_folder(move->io.context, 1, path);
        return status < 0 ? failed(move, OPLMOVE_WHY_WRITE, status, path) : 1;
    }

    // The memory cards first, while the partition is empty, so that each lies in one piece.
    move->which = CARD_FILES;
    move->cursor = 1;
    move->phase = PHASE_COPY;
    return 1;
}

// Opens the file in the old partition, and in the new one.
static int open_both(struct oplmove *move, const char *path, int writing, int *why)
{
    move->offset = 0;
    *why = OPLMOVE_WHY_READ;
    move->from = move->io.open(move->io.context, 0, path, 0);
    if (move->from < 0)
    {
        return move->from;
    }

    *why = writing ? OPLMOVE_WHY_WRITE : OPLMOVE_WHY_READ;
    move->to = move->io.open(move->io.context, 1, path, writing);
    return move->to < 0 ? move->to : 0;
}

// The next chunk of the file in the old partition into the first buffer: its bytes, 0 at its end, or an error. A file that
// ends before the length its folder gives has one too: a read that fails may give the bytes before it.
static int read_chunk(struct oplmove *move, const struct oplmove_entry *item)
{
    u64 left = item->bytes - move->offset;
    u32 length = left < OPLMOVE_CHUNK ? (u32)left : OPLMOVE_CHUNK;
    int got = read_whole(&move->disk, move->from, move->offset, move->buffers[0], length);
    return got < 0 ? got : (u32)got < length ? -EIO : got;
}

static int step_copy(struct oplmove *move)
{
    move->cursor = next_entry(move, move->cursor, OPLMOVE_FILE, move->which);
    if (move->cursor >= move->count)
    {
        move->phase = move->which == CARD_FILES ? PHASE_COPY : PHASE_TURN;
        move->which = OTHER_FILES;
        move->cursor = 1;
        return 1;
    }

    const struct oplmove_entry *item = entry(move, move->cursor);
    const char *path = path_of(move, move->cursor);
    int why = OPLMOVE_WHY_READ;
    int status = move->from < 0 ? open_both(move, path, 1, &why) : 0;
    if (status < 0)
    {
        return failed(move, why, status, path);
    }

    int length = read_chunk(move, item);
    if (length < 0)
    {
        return failed(move, OPLMOVE_WHY_READ, length, path);
    }

    if (length > 0)
    {
        status = write_whole(&move->disk, 1, move->to, move->buffers[0], (u32)length);
        if (status < 0)
        {
            return failed(move, OPLMOVE_WHY_WRITE, status, path);
        }
    }

    move->offset += (u32)length;
    move->bytes_done += (u32)length;
    if (move->offset < item->bytes)
    {
        return 1;
    }

    status = move->io.close(move->io.context, move->to);
    move->to = -1;
    move->io.close(move->io.context, move->from);
    move->from = -1;
    if (status < 0)
    {
        return failed(move, OPLMOVE_WHY_WRITE, status, path);
    }

    move->io.set_time(move->io.context, 1, path, item->time); // a date that can't be kept is no reason to stop
    move->files_done++;
    move->cursor++;
    return 1;
}

// --- The compare ---

static int step_turn(struct oplmove *move)
{
    int status = move->io.settle_disk(move->io.context);
    status = status < 0 ? status : drop(&move->disk, 1);
    if (status < 0)
    {
        return failed(move, OPLMOVE_WHY_WRITE, status, "");
    }

    status = mount(&move->disk, 0, move->record.from, 0);
    status = status < 0 ? status : mount(&move->disk, 1, move->record.to, 0);
    if (status < 0)
    {
        return failed(move, OPLMOVE_WHY_READ, status, "");
    }

    move->phase = PHASE_MATCH;
    move->folder = 0;
    move->folder_end = 1;
    if (!move->whole)
    {
        move->at = OPLMOVE_AT_COMPARE;
        move->files_done = 0;
        move->bytes_done = 0;
        return 1;
    }

    move->marked = 0;
    for (u32 i = 0; i < move->count; i++)
    {
        entry(move, i)->seen = 0;
    }

    return 1;
}

// Finds a path among the list's entries in the folder being compared, which stand together, most often in the same order:
// its place, or the list's count.
static u32 match(struct oplmove *move, const char *path)
{
    u32 entries = move->folder_end - move->folder_first;
    for (u32 i = 0; i < entries; i++)
    {
        u32 index = move->folder_first + (move->matched - move->folder_first + i) % entries;
        if (strcmp(path_of(move, index), path) == 0)
        {
            move->matched = index + 1;
            return index;
        }
    }

    return move->count;
}

// The end of a folder of the new partition: all that the old one has there must have been in it.
static int matched_folder(struct oplmove *move)
{
    for (u32 index = move->folder_first; index < move->folder_end; index++)
    {
        if (!entry(move, index)->seen)
        {
            return failed(move, OPLMOVE_WHY_DIFFERS, 0, path_of(move, index));
        }
    }

    if (next_folder(move))
    {
        return 1;
    }

    if (!move->marked)
    {
        return failed(move, OPLMOVE_WHY_DIFFERS, 0, OPLMOVE_MARK);
    }

    move->phase = move->whole ? PHASE_READY : PHASE_COMPARE;
    move->cursor = 1;
    return 1;
}

static int step_match(struct oplmove *move)
{
    int status = 0;
    if (!move->listing)
    {
        // The folders come in the order they were listed in, so their entries do too.
        move->folder_first = move->folder_end;
        while (move->folder_end < move->count && entry(move, move->folder_end)->parent == move->folder)
        {
            move->folder_end++;
        }

        move->matched = move->folder_first;
        status = open_folder(move, 1);
    }

    for (int i = 0; status == 0 && i < OPLMOVE_LIST_STEP; i++)
    {
        char name[OPLMOVE_PATH_BYTES];
        char path[OPLMOVE_PATH_BYTES];
        int kind = 0;
        u64 bytes = 0;
        u8 time[8];
        int more = move->io.next(move->io.context, name, sizeof(name), &kind, &bytes, time);
        if (more <= 0)
        {
            status = more < 0 ? more : shut_folder(move);
            if (status >= 0)
            {
                return matched_folder(move);
            }

            break;
        }

        if (dots(name))
        {
            continue;
        }

        if (move->folder == 0 && kind == OPLMOVE_FILE && strcmp(name, OPLMOVE_MARK) == 0)
        {
            move->marked = 1;
            continue;
        }

        if (move->whole && move->folder == 0 && kind == OPLMOVE_FILE && strcmp(name, OPLMOVE_WHOLE) == 0)
        {
            continue;
        }

        u32 index = join(move, name, path) == 0 ? match(move, path) : move->count;
        struct oplmove_entry *item = index < move->count ? entry(move, index) : NULL;
        if (item == NULL || item->seen || item->kind != kind || (kind == OPLMOVE_FILE && item->bytes != bytes))
        {
            return failed(move, OPLMOVE_WHY_DIFFERS, 0, path);
        }

        item->seen = 1;
    }

    return status < 0 ? failed(move, OPLMOVE_WHY_READ, status, path_of(move, move->folder)) : 1;
}

// Whether the path is a memory card of OPL's: VMC/<name>.bin.
static int is_card(const char *path)
{
    size_t length = strlen(path);
    return strncmp(path, CARDS, sizeof(CARDS) - 1) == 0 && strchr(path + sizeof(CARDS) - 1, '/') == NULL
           && strcmp(path + length - 4, ".bin") == 0;
}

static int step_compare(struct oplmove *move)
{
    move->cursor = next_entry(move, move->cursor, OPLMOVE_FILE, ALL_FILES);
    if (move->cursor >= move->count)
    {
        move->phase = PHASE_WHOLE;
        move->at = OPLMOVE_AT_SWITCH;
        return 1;
    }

    const struct oplmove_entry *item = entry(move, move->cursor);
    const char *path = path_of(move, move->cursor);
    if (move->from < 0)
    {
        int why = OPLMOVE_WHY_READ;
        int pieces = is_card(path) ? move->io.pieces(move->io.context, 1, path) : 0;
        int status = pieces < 0 ? pieces : open_both(move, path, 0, &why);
        if (status < 0)
        {
            return failed(move, why, status, path);
        }

        if (pieces > OPLMOVE_PIECES_MAX)
        {
            return failed(move, OPLMOVE_WHY_PIECES, 0, path);
        }
    }

    int length = read_chunk(move, item);
    int copied = length < 0 ? length : read_whole(&move->disk, move->to, move->offset, move->buffers[1], (u32)length);
    if (copied < 0)
    {
        return failed(move, OPLMOVE_WHY_READ, copied, path);
    }

    if (copied != length || memcmp(move->buffers[0], move->buffers[1], (size_t)length) != 0)
    {
        return failed(move, OPLMOVE_WHY_DIFFERS, 0, path);
    }

    move->offset += (u32)length;
    move->bytes_done += (u32)length;
    if (move->offset < item->bytes)
    {
        return 1;
    }

    move->io.close(move->io.context, move->from);
    move->io.close(move->io.context, move->to);
    move->from = -1;
    move->to = -1;
    move->files_done++;
    move->cursor++;
    return 1;
}

// --- The switch ---

// The partition says that it is whole, for a choice of OPL's partition when the record is gone. That is one more write into it,
// and where the disk refuses one in PFS's log, the next mount can put old folders and file entries in place of the new ones: so
// all of them are looked through once more, from a fresh mount. The files' own bytes don't go through that log.
static int step_whole(struct oplmove *move)
{
    int status = write_mark(move, OPLMOVE_WHOLE);
    if (status < 0)
    {
        return failed(move, OPLMOVE_WHY_WRITE, status, OPLMOVE_WHOLE);
    }

    move->whole = 1;
    move->phase = PHASE_TURN;
    return 1;
}

// And the record, before OPL's setting names it: from here on no settle removes it, as OPL may have been started since, whatever
// its setting says by then.
static int step_ready(struct oplmove *move)
{
    int status = drop(&move->disk, 1);
    move->record.ready = 1;
    status = status < 0 ? status : write_record(&move->disk, &move->record, 0, &move->recorded);
    if (status < 0)
    {
        return failed(move, OPLMOVE_WHY_RECORD, status, "");
    }

    move->phase = PHASE_STAGE;
    return 1;
}

// OPL's setting with the new name, beside the old one.
static int step_stage(struct oplmove *move)
{
    char uses[OPLREC_NAME_BYTES];
    char text[OPLREC_SETTING_BYTES];
    size_t length;
    int status = drop(&move->disk, 0);
    status = status < 0 ? status : drop(&move->disk, 1);
    status = status < 0 ? status : read_setting(&move->disk, 1, uses, text, &length);
    // Its text too, as the record knows it: a settle goes by that.
    if (status == 0 && (strcmp(uses, move->record.from) != 0 || oplrec_sum(text, length) != move->record.before))
    {
        status = -ESTALE;
    }

    if (status == 0)
    {
        status = oplrec_setting(text, length, move->record.to, move->setting, sizeof(move->setting), &move->setting_length);
    }

    if (status == 0)
    {
        move->staged = 1;
        status = stage(&move->disk, OPLMOVE_SETTING PART, move->setting, (u32)move->setting_length);
        status = status < 0 ? status : folder_fits(&move->disk, 0);
    }

    if (status < 0)
    {
        return failed(move, OPLMOVE_WHY_SETTING, status, "");
    }

    move->phase = PHASE_SWITCH;
    return 1;
}

// The one rename. From here on only conf_hdd.cfg, read back from the disk, says what became of the job.
static int step_switch(struct oplmove *move)
{
    char uses[OPLREC_NAME_BYTES];
    char text[OPLREC_SETTING_BYTES];
    size_t length;
    int renamed = put_in_place(&move->disk, OPLMOVE_SETTING PART, OPLMOVE_SETTING);
#ifdef OPLMOVE_HOLD_AFTER_SWITCH
    // Only in a build for a test (ps2/Makefile): time to switch the PS2 off here.
    // Read, so that the text stays in the program: the build looks for it.
    static const volatile char held[] = "OPLMOVE_HOLD_AFTER_SWITCH";
    sleep(held[0] != '\0' ? OPLMOVE_HOLD_AFTER_SWITCH : 0);
#endif
    move->io.forget(move->io.context);
    int status = read_setting(&move->disk, 0, uses, text, &length);
    if (renamed < 0)
    {
        // The disk refused a write in the middle of the change. PFS then forgets the change's journal, so the setting may be
        // whole and yet lie on blocks that count as free: nothing more is written in __common, which could take them, and
        // nothing is removed. The record there goes on saying that the job isn't over, and the next look at it reads the
        // setting's own text (oplrec_knows).
        if (status == 0 && strcmp(uses, move->record.to) == 0)
        {
            switched(&move->record);
        }

        refused(&move->disk, &move->record);
        move->record.status = renamed;
        return over(move);
    }

    if (status == 0 && strcmp(uses, move->record.to) == 0)
    {
        move->phase = PHASE_DONE;
        return 1;
    }

    if (status == 0 && strcmp(uses, move->record.from) == 0)
    {
        return failed(move, OPLMOVE_WHY_SETTING, -EIO, "");
    }

    // OPL may use either: both stay, and the record on the disk goes on saying that the job isn't over.
    move->record.why = OPLMOVE_WHY_SETTING;
    move->record.status = -EIO;
    return over(move);
}

static int step_done(struct oplmove *move)
{
    switched(&move->record);
    refused(&move->disk, &move->record);
    int status = write_record(&move->disk, &move->record, 0, &move->recorded);
    if (status < 0)
    {
        // OPL is switched all the same; the next settle brings the record up to date.
        move->record.why = OPLMOVE_WHY_RECORD;
        move->record.status = status;
        refused(&move->disk, &move->record);
    }

    return over(move);
}

int oplmove_step(struct oplmove *move)
{
    if (!move->running)
    {
        return 0;
    }

    if (move->cancelled)
    {
        return undone(move, OPLREC_CANCELLED, OPLMOVE_WHY_NONE, 0);
    }

    switch ((enum phase)move->phase)
    {
    case PHASE_LIST:
        return step_list(move);
    case PHASE_RECORD:
        return step_record(move);
    case PHASE_MAKE:
        return step_make(move);
    case PHASE_MARK:
        return step_mark(move);
    case PHASE_FOLDERS:
        return step_folders(move);
    case PHASE_COPY:
        return step_copy(move);
    case PHASE_TURN:
        return step_turn(move);
    case PHASE_MATCH:
        return step_match(move);
    case PHASE_COMPARE:
        return step_compare(move);
    case PHASE_WHOLE:
        return step_whole(move);
    case PHASE_READY:
        return step_ready(move);
    case PHASE_STAGE:
        return step_stage(move);
    case PHASE_SWITCH:
        return step_switch(move);
    case PHASE_DONE:
        return step_done(move);
    }

    return over(move);
}

int oplmove_may_cancel(const struct oplmove *move)
{
    return move->running && move->record.job == OPLREC_MOVE && move->phase < PHASE_WHOLE && !move->whole;
}

int oplmove_cancel(struct oplmove *move)
{
    if (!oplmove_may_cancel(move))
    {
        return move->running ? -EBUSY : -ENOENT;
    }

    move->cancelled = 1;
    return 0;
}
