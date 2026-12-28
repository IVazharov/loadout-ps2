#include "opljob.h"

#include "bench.h"
#include "config.h"
#include "disk.h"
#include "files.h"
#include "guard.h"
#include "install.h"
#include "parts.h"
#include "paths.h"
#include "paths_internal.h"
#include "upgrade.h"
#include "wire.h"
#include "work.h"

#include <errno.h>
#include <kernel.h>
#include <stdio.h>
#include <string.h>
#include <unistd.h>

// OPL_STATUS' step after oplmove.h's own.
#define OPLJOB_RESTART_STEP 6u

// The reasons -EACCES and -ECANCELED carry; the app shows them.
#define UNKNOWN_REASON "Loadout couldn't read which partition OPL uses, so it leaves OPL's partitions as they are."
#define FOLDER_REASON                                                                                                  \
    "OPL keeps its files in a folder of a partition that other programs may share, so Loadout doesn't move them."
#define START_REASON "Loadout Bay can't tell which partition it was started from, so Loadout leaves OPL's partitions as they are."
#define TARGET_REASON "OPL goes back only to a partition it used before, or to one that Loadout finished copying."
#define HALF_REASON "Loadout didn't finish copying OPL's files to this partition, so choose the one OPL used before."
#define CHOICE_REASON "OPL's setting is lost, so OPL can't find its files. Loadout writes it anew, and OPL then uses this partition."
// The folder's size, not only its files, stands in the way (OPLMOVE_FOLDER_MAX), and PFS makes a folder smaller only from its
// end: so the first says what can help, and the second, where nobody can delete a file there any more, that nothing does.
#define FULL_REASON                                                                                                    \
    "OPL's settings folder, __common/OPL, has no safe room for this change. Deleting files there can help, the newest first."
#define STUCK_REASON                                                                                                   \
    "OPL's settings folder, __common/OPL, grew too big to change OPL's partition safely. Deleting files there no longer helps."
#define TOO_BIG_REASON "This hard disk can't have a partition of that size."
#define NO_PLACE_REASON "The hard disk has no free place in one piece for a partition of that size."
#define MOVE_REASON "This copies everything OPL has into a new partition, then switches OPL to it."
#define SWITCH_REASON "This switches OPL to another partition, with the apps, artwork, settings and memory cards that are there."

// Too big for a stack, and it points into itself.
static struct oplmove job;
static int running;
// The job is over but for Loadout Bay's own restart.
static int restarts;
// When a PC last asked OPL_STATUS, or began the job, and whether it was told step 6.
static u64 asked_at;
static int told;
// A job has run since Loadout Bay started: OPL_STATUS tells of it, not of the record.
static int known;
// How the last job ended is still to be shown, until a PC greets.
static int shown_end;
// What the screen was last told, so that it is told only what changed.
static struct
{
    enum status status;
    int permille;
} shown;

// --- What the screen says ---

// The copy and the compare share one bar, so no MB of the one stand beside it.
static int permille(void)
{
    u64 done = job.at == OPLMOVE_AT_COPY ? job.bytes_done : job.bytes + job.bytes_done;
    return job.at != OPLMOVE_AT_COPY && job.at != OPLMOVE_AT_COMPARE ? STATUS_NO_PROGRESS
           : job.bytes == 0                                          ? 0
                                                                     : (int)(done * 500 / job.bytes);
}

// How far the job is, when that changed, or whenever again asks for it.
static void show_job(status_report report, int again)
{
    enum status status = job.at == OPLMOVE_AT_COPY      ? STATUS_OPL_COPY
                         : job.at == OPLMOVE_AT_COMPARE ? STATUS_OPL_CHECK
                         : job.at == OPLMOVE_AT_SWITCH  ? STATUS_OPL_SWITCH
                                                        : STATUS_OPL_MAKE;
    int bar = permille();
    if (!again && status == shown.status && bar == shown.permille)
    {
        return;
    }

    shown.status = status;
    shown.permille = bar;
    report(status, NULL, bar);
}

// How a job ended, by its record: as OPL stands now, not which step stopped.
static void show_end(status_report report)
{
    const struct oplrec *record = &job.record;
    char size[24] = "";
    if (record->mib != 0)
    {
        int gb = record->mib % 1024 == 0;
        snprintf(size, sizeof(size), "%u %s", (unsigned)(gb ? record->mib / 1024 : record->mib), gb ? "GB" : "MB");
    }

    // A job of this run is cancelled only where somebody asked it to stop (oplmove_cancel).
    enum status status = record->why == OPLMOVE_WHY_REFUSED    ? STATUS_OPL_REFUSED
                         : record->state == OPLREC_MOVING    ? STATUS_OPL_UNKNOWN
                         : record->state == OPLREC_CANCELLED ? STATUS_OPL_STOPPED
                         : record->state != OPLREC_DONE      ? STATUS_OPL_UNCHANGED
                         : size[0] == '\0'                   ? STATUS_OPL_SWITCHED
                                                             : STATUS_OPL_DONE;
    // The others have a line of their own there, such as what to do next.
    report(status, status == STATUS_OPL_DONE ? size : NULL, STATUS_NO_PROGRESS);
}

int opljob_show(status_report report)
{
    if (restarts)
    {
        report(STATUS_OPL_RESTART, NULL, STATUS_NO_PROGRESS);
        return 1;
    }

    if (running)
    {
        show_job(report, 1);
        return 1;
    }

    if (shown_end)
    {
        show_end(report);
    }

    return shown_end;
}

void opljob_end_seen(void)
{
    shown_end = 0;
}

// --- The requests ---

// The date in a request's field into date (OPLREC_DATE_BYTES): 0, or -EINVAL without a NUL in its place. Whether it is one,
// the record's own rule says.
static int date_field(const u8 *field, char *date)
{
    size_t length = strnlen((const char *)field, OPLJOB_DATE_BYTES);
    for (size_t i = length; i < OPLJOB_DATE_BYTES; i++)
    {
        if (field[i] != 0)
        {
            return -EINVAL;
        }
    }

    if (length >= OPLREC_DATE_BYTES)
    {
        return -EINVAL;
    }

    memcpy(date, field, length + 1);
    return 0;
}

// An id's 16 bytes into id (OPLREC_ID_BYTES), as they are.
static void id_field(const u8 *field, char *id)
{
    memcpy(id, field, OPLREC_ID_BYTES - 1);
    id[OPLREC_ID_BYTES - 1] = '\0';
}

// The new record's names, date and id from the fields that both requests end in.
static int take_fields(const u8 *fields, struct oplrec *record)
{
    const char *to = parts_name_field(fields);
    const char *from = parts_name_field(fields + PARTS_NAME_FIELD);
    if (to == NULL || from == NULL || !oplrec_name_ok(to) || !oplrec_name_ok(from))
    {
        return -EINVAL;
    }

    strcpy(record->to, to);
    strcpy(record->from, from);
    id_field(fields + 2 * PARTS_NAME_FIELD + OPLJOB_DATE_BYTES, record->id);
    return date_field(fields + 2 * PARTS_NAME_FIELD, record->date);
}

static int refuse(int status, const char *why, char *reason)
{
    snprintf(reason, GUARD_REASON_MAX, "%s", why);
    return status;
}

// Whether the hard disk is free for a job, and the setup as it is now. 0 or a negative errno.
static int look(void)
{
    if (!disk_ready())
    {
        return -ENODEV;
    }

    if (running || install_busy())
    {
        return -EBUSY;
    }

    paths_setup_forget();
    return paths_errno(paths_disk_setup());
}

// What both jobs refuse before anything changes.
static int may_begin(const struct oplrec *record, u32 flags, const char *asks, char *reason)
{
    int status = look();
    if (status < 0)
    {
        return status;
    }

    const struct guard_setup *setup = paths_setup();
    if (setup->apa_jail)
    {
        return refuse(-EACCES, GUARD_JAIL_PARTITIONS_REASON, reason);
    }

    if (setup->opl_unknown || setup->opl_partition[0] == '\0')
    {
        return refuse(-EACCES, UNKNOWN_REASON, reason);
    }

    if (setup->opl_partition[0] != '+')
    {
        return refuse(-EACCES, FOLDER_REASON, reason);
    }

    // Loadout Bay may run from the partition OPL leaves, or from the one that would be removed again.
    if (setup->bay_unknown)
    {
        return refuse(-EACCES, START_REASON, reason);
    }

    if (strcmp(setup->opl_partition, record->from) != 0)
    {
        return -ESTALE;
    }

    return (flags & OPLJOB_FLAG_CONFIRMED) == 0 ? refuse(-ECANCELED, asks, reason) : 0;
}

// A __common/OPL a change can't be made in: whether deleting files there can help.
static int refuse_full(char *reason)
{
    return refuse(-EOVERFLOW, oplmove_folder_others(opljob_io()) == 0 ? STUCK_REASON : FULL_REASON, reason);
}

int opljob_restarts(const struct oplrec *record, const char *uses, const char *launch_path)
{
    char partition[40];
    char inner[UPGRADE_PATH_BYTES];
    if (!config_split_hdd_path(launch_path, partition, sizeof(partition), inner, sizeof(inner)) || strcmp(partition, uses) == 0)
    {
        return 0;
    }

    for (int i = 0; i < record->left_count; i++)
    {
        if (strcmp(record->left[i].name, partition) == 0)
        {
            return 1;
        }
    }

    return 0;
}

// The end of a job that is done, whose restart may be to come. The switch to where OPL is already has written no record of its
// own: the partitions OPL left are the disk's record's then.
static void ended(void)
{
    struct oplrec read;
    char uses[OPLREC_NAME_BYTES];
    const struct oplrec *record = &job.record;
    int stays = strcmp(record->from, record->to) == 0;
    // A refused write that only this copy knows of, as the record on the disk may not say it, would be lost with a restart.
    if (record->state != OPLREC_DONE || (!stays && record->why == OPLMOVE_WHY_REFUSED))
    {
        return;
    }

    if (stays)
    {
        if (oplmove_look(opljob_io(), &read, uses) <= 0)
        {
            return;
        }

        record = &read;
    }

    restarts = opljob_restarts(record, job.record.to, upgrade_launch_path());
    running = restarts;
}

// Begins a job by oplmove_start or oplmove_switch; never is the reason of an -EACCES. A refused one leaves what is known of the
// last: OPL_STATUS tells of it, and its settle goes by it.
static int begin(int (*start)(struct oplmove *, const struct oplmove_io *, const struct oplrec *), const struct oplrec *record,
                 const char *never, char *reason)
{
    static struct oplmove last;
    last = job;
    int status = start(&job, opljob_io(), record);
    if (status < 0)
    {
        job = last;
        return status == -EACCES      ? refuse(status, never, reason)
               : status == -EOVERFLOW ? refuse_full(reason)
                                      : paths_errno(status);
    }

    known = 1;
    // The PC that asked for it watches.
    asked_at = bench_now_microseconds();
    told = 0;
    shown_end = 0;
    memset(&shown, 0, sizeof(shown));
    running = job.running;
    if (!running)
    {
        ended();
    }

    return 0;
}

// Whether the last job of this run has this id and met a refused write.
static int was_refused(const char *id)
{
    return known && job.record.why == OPLMOVE_WHY_REFUSED && strcmp(id, job.record.id) == 0;
}

// Before a look at __common, which mounts it itself: a command's partition may still be mounted.
static void let_go(void)
{
    paths_tree_stop();
    files_close();
}

int opljob_move(const u8 *request, u32 length, char *reason)
{
    reason[0] = '\0';
    struct oplrec record;
    memset(&record, 0, sizeof(record));
    if (length != OPLJOB_MOVE_BYTES || take_fields(request + 8, &record) < 0)
    {
        return -EINVAL;
    }

    u32 flags = wire_read_u32(request);
    u32 mib = wire_read_u32(request + 4);
    if ((flags & ~OPLJOB_FLAG_CONFIRMED) != 0 || mib < 512 || mib > 8192 || (mib & (mib - 1)) != 0
        || !guard_partition_name(record.to))
    {
        return -EINVAL;
    }

    record.mib = mib;
    int status = may_begin(&record, flags | OPLJOB_FLAG_CONFIRMED, MOVE_REASON, reason);
    status = status < 0 ? status : paths_errno(opljob_prepare());
    if (status < 0)
    {
        return status;
    }

    // Before the question, as no answer to it helps. First a job that was cut: its unfinished partition may have the only place,
    // or the name.
    let_go();
    if (oplmove_unsettled(opljob_io()))
    {
        return -EBUSY;
    }

    status = opljob_fits(record.to, mib, reason);
    if (status == -EINVAL || status == -ENOSPC || status == -EFBIG)
    {
        return reason[0] != '\0' ? -EFBIG : refuse(-EFBIG, status == -EINVAL ? TOO_BIG_REASON : NO_PLACE_REASON, reason);
    }

    if (status < 0)
    {
        return paths_errno(status);
    }

    if ((flags & OPLJOB_FLAG_CONFIRMED) == 0)
    {
        return refuse(-ECANCELED, MOVE_REASON, reason);
    }

    // The commands' files are closed and their partition unmounted: what is mounted from here on is the job's.
    paths_close();
    return begin(oplmove_start, &record, UNKNOWN_REASON, reason);
}

// The screen's figures of the disk's free room and of OPL's partition, which a job or a settle changes.
static void show_room(void)
{
    disk_show_free();
    files_show_space();
}

// OPL_SWITCH with OPLJOB_FLAG_CHOSEN: no job, all of it is done with the answer.
static int choose(const struct oplrec *record, u32 flags, char *reason)
{
    int status = strcmp(record->from, record->to) == 0 ? look() : -EINVAL;
    if (status < 0)
    {
        return status;
    }

    if (paths_setup()->apa_jail)
    {
        return refuse(-EACCES, GUARD_JAIL_PARTITIONS_REASON, reason);
    }

    paths_close();
    if (oplmove_lost(opljob_io()) < 0)
    {
        return refuse(-EACCES, UNKNOWN_REASON, reason);
    }

    status = oplmove_choose(opljob_io(), record->to, (flags & OPLJOB_FLAG_CONFIRMED) != 0);
    if (status == -EOVERFLOW)
    {
        return refuse_full(reason);
    }

    if (status == -EACCES || status == -ECANCELED)
    {
        return refuse(status, status == -EACCES ? HALF_REASON : CHOICE_REASON, reason);
    }

    if (status == 0)
    {
        // The record tells how the last job stands from here on.
        known = 0;
        show_room();
    }

    return paths_errno(status);
}

int opljob_switch(const u8 *request, u32 length, char *reason)
{
    reason[0] = '\0';
    struct oplrec record;
    memset(&record, 0, sizeof(record));
    if (length != OPLJOB_SWITCH_BYTES || take_fields(request + 4, &record) < 0
        || (wire_read_u32(request) & ~(OPLJOB_FLAG_CONFIRMED | OPLJOB_FLAG_CHOSEN)) != 0)
    {
        return -EINVAL;
    }

    if ((wire_read_u32(request) & OPLJOB_FLAG_CHOSEN) != 0)
    {
        return choose(&record, wire_read_u32(request), reason);
    }

    int status = may_begin(&record, wire_read_u32(request), SWITCH_REASON, reason);
    if (status < 0)
    {
        return status;
    }

    paths_close();
    // To where OPL is: what a job of this run knows of a refused write goes into the settle, which that switch is.
    if (strcmp(record.from, record.to) == 0 && was_refused(job.record.id))
    {
        struct oplrec settled;
        status = oplmove_settle_refused(opljob_io(), job.record.id, 1, &settled);
        if (status < 0 && status != -ENOENT && status != -ESTALE)
        {
            return paths_errno(status);
        }

        // As after OPL_CANCEL: the record tells it all now, also where the switch is refused.
        known = known && status < 0;
    }

    return begin(oplmove_switch, &record, TARGET_REASON, reason);
}

int opljob_status(u32 length, u8 *out, u32 *out_length)
{
    if (length != 0)
    {
        return -EINVAL;
    }

    struct oplrec read;
    const struct oplrec *record = &job.record;
    if (!known)
    {
        // Nothing has run since Loadout Bay started: how the last job stands, by its record.
        if (!disk_ready() || install_busy())
        {
            return disk_ready() ? -EBUSY : -ENODEV;
        }

        char uses[OPLREC_NAME_BYTES];
        let_go();
        int status = oplmove_look(opljob_io(), &read, uses);
        if (status < 0)
        {
            return status;
        }

        record = &read;
    }

    asked_at = bench_now_microseconds();
    told = restarts;
    memset(out, 0, OPLJOB_STATUS_BYTES);
    wire_write_u32(out, (u32)running);
    wire_write_u32(out + 4, (u32)record->job);
    if (known)
    {
        wire_write_u32(out + 8, restarts ? OPLJOB_RESTART_STEP : (u32)job.at);
        wire_write_u32(out + 12, (u32)oplmove_may_cancel(&job));
        wire_write_u32(out + 16, job.files_done);
        wire_write_u32(out + 20, job.files);
        wire_write_u64(out + 24, job.bytes_done);
        wire_write_u64(out + 32, job.bytes);
        // One that doesn't fit whole is left out, never cut in an escape.
        if (paths_escape(job.path, (char *)out + 72, OPLJOB_PATH_BYTES) != 0)
        {
            memset(out + 72, 0, OPLJOB_PATH_BYTES);
        }
    }

    wire_write_u32(out + 40, (u32)record->state);
    wire_write_u32(out + 44, (u32)record->why);
    wire_write_u32(out + 48, (u32)record->status);
    wire_write_u32(out + 52, (u32)record->removed);
    memcpy(out + 56, record->id, OPLREC_ID_BYTES - 1);
    *out_length = OPLJOB_STATUS_BYTES;
    return 0;
}

int opljob_cancel(const u8 *request, u32 length)
{
    char id[OPLREC_ID_BYTES];
    if (length != OPLJOB_CANCEL_BYTES || wire_read_u32(request) > OPLJOB_SETTLE)
    {
        return -EINVAL;
    }

    id_field(request + 4, id);
    if (wire_read_u32(request) == OPLJOB_STOP)
    {
        static const char any[OPLREC_ID_BYTES];
        return restarts ? -EBUSY
               : !running                                                                 ? -ENOENT
               : memcmp(id, any, sizeof(any)) != 0 && strcmp(id, job.record.id) != 0 ? -ESTALE
                                                                                          : oplmove_cancel(&job);
    }

    // The settle's removal asks the setup what the launchers need, as it is now.
    int status = look();
    if (status < 0)
    {
        return status;
    }

    struct oplrec record;
    paths_close();
    status = paths_errno(oplmove_settle_refused(opljob_io(), id, was_refused(id), &record));
    if (status == 0)
    {
        // The record tells the end from here on, also of a job of this run that left it to the settle.
        known = 0;
        show_room();
    }

    return status;
}

// --- The job's steps ---

int opljob_running(void)
{
    return running;
}

int opljob_wait_ms(int otherwise)
{
    static u64 rested;
    u64 now = bench_now_microseconds();
    if (running && !restarts && now - rested < OPLJOB_REST_MICROSECONDS)
    {
        return 0;
    }

    rested = now;
    return running && !restarts ? 2 : otherwise;
}

// One step, timed for the watchdog. The end's look at the free room is timed with it.
static void step(void)
{
    upgrade_request_begin();
    running = oplmove_step(&job);
    if (!running)
    {
        shown_end = 1;
        show_room();
        ended();
    }

    upgrade_request_end();
}

void opljob_tick(status_report report)
{
    if (!running || restarts)
    {
        return;
    }

    step();
    if (restarts)
    {
        report(STATUS_OPL_RESTART, NULL, STATUS_NO_PROGRESS);
    }
    else if (running)
    {
        show_job(report, 0);
    }
    else
    {
        show_end(report);
    }
}

void opljob_leave(status_report report)
{
    oplmove_cancel(&job);
    while (running && !restarts)
    {
        opljob_tick(report);
    }

    // The PS2 goes to its menu, as its screen says, not to Loadout Bay again.
    running = 0;
    restarts = 0;
}

// Whether a PC has asked lately how the job goes.
static int watched(void)
{
    return bench_now_microseconds() - asked_at < OPLJOB_WATCH_SECONDS * 1000000ull;
}

int opljob_restart_due(void)
{
    return restarts && (told || !watched());
}

void opljob_restart(status_report report)
{
    if (!opljob_restart_due())
    {
        return;
    }

    const char *tag = told ? job.record.id : NULL;
    report(STATUS_OPL_RESTART, NULL, STATUS_NO_PROGRESS);
    // Gives lwIP time to deliver the last reply before the IOP reset ends the network.
    sleep(1);
    if (!work_leaving())
    {
        if (upgrade_restart_from(job.record.to, tag) > 0)
        {
            // No driver works any more: all that is left is to start Loadout Bay by hand, or to leave.
            report(STATUS_FAILED_DRIVERS, NULL, STATUS_NO_PROGRESS);
            work_end();
            SleepThread();
        }

        // Still here: Loadout Bay stays where it is, and the job is done all the same.
        shown_end = 1;
        show_end(report);
    }

    running = 0;
    restarts = 0;
}

int opljob_show_last(status_report report)
{
    char uses[OPLREC_NAME_BYTES];
    struct oplrec read;
    if (!disk_ready() || oplmove_look(opljob_io(), &read, uses) <= 0)
    {
        return 0;
    }

    enum oplrec_now now = oplrec_judge(&read, uses, NULL);
    if (now != OPLREC_NOW_SWITCHED && !(now == OPLREC_NOW_ENDED && read.state == OPLREC_DONE))
    {
        return 0;
    }

    job.record = read;
    job.record.state = OPLREC_DONE;
    shown_end = 1;
    show_end(report);
    return 1;
}
