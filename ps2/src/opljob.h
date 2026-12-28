// OPL's partition made bigger inside Loadout Bay: the commands OPL_MOVE (47), OPL_SWITCH (48), OPL_STATUS (49) and OPL_CANCEL
// (50), new in 0.12.0-dev.339 (docs/bay-protocol.md), and the one job they begin (oplmove.h).
//
// The job belongs to no connection. control.c, between two requests, and main.c, between two connections, give it a step at a
// time (opljob_tick), so a PC that watches is answered meanwhile, and one that goes away changes nothing. While it runs,
// Loadout Bay does nothing else: control_allowed lets three commands through, the speed test is refused, the screen's Exit and
// Network are off, and what is mounted is the job's alone. Leaving the PS2, should it have been chosen just before, ends the
// job first (opljob_leave), so the I/O processor is never reset under it.
//
// This file calls the disk only through struct oplmove_io (opljob_io, oplio.c on the PS2), so it is tested on the PC.

#ifndef LOADOUT_OPLJOB_H
#define LOADOUT_OPLJOB_H

#include "oplmove.h"
#include "status.h"

#include <tamtypes.h>

// The user said yes.
#define OPLJOB_FLAG_CONFIRMED 0x1u
// OPL_SWITCH only: OPL's setting is lost, and the user chose the partition (oplmove_choose). Both names are that one.
#define OPLJOB_FLAG_CHOSEN 0x2u
// A date such as 2027-01-04 in a request, NUL-padded.
#define OPLJOB_DATE_BYTES 12
// The flags, the new partition's MiB, its name, OPL's as the question said it, the date, the run tag, which is the job's id.
#define OPLJOB_MOVE_BYTES (8 + 36 + 36 + OPLJOB_DATE_BYTES + 16)
// The same without the MiB, the first name the partition to go to.
#define OPLJOB_SWITCH_BYTES (4 + 36 + 36 + OPLJOB_DATE_BYTES + 16)
// How long a request, or a speed test's header, may take to arrive whole while a job runs: a PC that stops in the middle of
// one holds the job up no longer.
#define OPLJOB_REQUEST_SECONDS 10
#define OPLJOB_PATH_BYTES 256
#define OPLJOB_STATUS_BYTES (72 + OPLJOB_PATH_BYTES)
#define OPLJOB_CANCEL_BYTES 20
#define OPLJOB_STOP 0u
#define OPLJOB_SETTLE 1u

// OPL_MOVE and OPL_SWITCH by a request's payload, in this order: -EINVAL for one that isn't right; -ENODEV without a usable
// hard disk; -EBUSY while an install is open or a job runs; the error of the look at the console's setup, which is made anew;
// -EACCES with a reason where OPL's partition isn't Loadout's to change; -ESTALE when OPL uses another partition than the
// question said; for a move, what no yes would help: -EBUSY while a job that was cut isn't settled, -EEXIST for a name that is
// taken, -EFBIG with a reason for a size without a place; -ECANCELED with a reason without a yes from the user; then oplmove_start's
// and oplmove_switch's. Up to there nothing is changed, nor what OPL_STATUS tells of the last job. -EOVERFLOW has a reason too.
// 0: the job runs. A switch to the partition OPL uses already is over at once: it settles what a cut job left. reason has room
// for GUARD_REASON_MAX bytes, empty but for these four refusals.
int opljob_move(const u8 *request, u32 length, char *reason);
int opljob_switch(const u8 *request, u32 length, char *reason);

// OPL_STATUS: how the job stands, or how the last one since Loadout Bay's start ended, else what the record says. 0, -EINVAL
// for a payload, or the error of the record's read.
int opljob_status(u32 length, u8 *out, u32 *out_length);

// OPL_CANCEL: stops the job, or settles one that was cut, never the one for the other.
int opljob_cancel(const u8 *request, u32 length);

// How long the two loops that give the job its steps may wait for the network, in milliseconds: otherwise, when no step is to
// be made, also while Loadout Bay's restart waits for the PC. With a step to make 0, but 2 once each 50 ms, as lwIP looks once and doesn't sleep for 1: the network's
// threads run only while the main thread sleeps, which has the higher priority. Every call on the disk sleeps, but a run of
// steps in memory doesn't. Call it once for each wait.
#define OPLJOB_REST_MICROSECONDS 50000u
int opljob_wait_ms(int otherwise);

// Whether a job runs: from its begin until all it does is done.
int opljob_running(void);

// One step of the job, timed as a request is for the watchdog (upgrade.h), and what the screen says of it. Nothing without
// one. At its end the screen's free room is read again.
void opljob_tick(status_report report);

// How long ago a PC may have asked OPL_STATUS and still count as one that watches: Loadout asks twice a second.
#define OPLJOB_WATCH_SECONDS 10

// Once a job is done, Loadout Bay starts again from OPL's new partition when it was started from one OPL left: its settings and
// its updates are read and saved beside the file it was started from. So a job that ends so goes on running, as step 6 of
// OPL_STATUS. opljob_restart_due says when: at once without a PC that watches (one that began the job or asked how it goes in
// the last 10 seconds); with one, once that PC was told step 6, whose connection then ends, or once it asked no more. The commands stay off until then.
int opljob_restart_due(void);

// Starts Loadout Bay again when it is due, with no connection open: with the job's run tag for a PC that watched, else without,
// as nobody would greet it and the way back would start it once more. Returns with nothing done when it isn't due, or, the job
// over all the same, when the PS2 is being left or the file in the new partition can't be started.
void opljob_restart(status_report report);

// Whether Loadout Bay, started with this argv[0], is to start again, and from which partition: the one OPL uses now, when that
// argv[0] is in one that record says OPL left, by its very name. 1 or 0.
int opljob_restarts(const struct oplrec *record, const char *uses, const char *launch_path);

// At the start of a copy that such a restart started: shows how the job ended, by the record, until a PC greets. 1, or 0 when
// the record says of no job that is done.
int opljob_show_last(status_report report);

// The PS2 is being left (work.h): ends the job as Cancel does, or, from the switch on, by its last steps. All of it is done
// when this returns.
void opljob_leave(status_report report);

// What the screen shows while no PC is connected: the job's state while one runs, and how the last one ended until
// opljob_end_seen. 1 when it did, 0 when it has nothing to say.
int opljob_show(status_report report);

// How the last job ended is old news: the next PC has greeted, or a button led away from the first screen. The PC that began or
// stopped the job greets before its end, so somebody at the TV still learns of it once that one has left.
void opljob_end_seen(void);

// The calls the job makes on the disk: oplio.c's on the PS2, a disk in memory in the tests.
const struct oplmove_io *opljob_io(void);

// Before a job begins, with the setup found: what a new partition's place goes by, which the make itself must not look for
// (oplio.c). 0 or a negative errno.
int opljob_prepare(void);

// Whether a new partition of this name and size could be made now, by parts_make's own rules, after opljob_prepare: 0, or what
// it would answer, with its reason (GUARD_REASON_MAX) where it has one. Nothing is changed.
int opljob_fits(const char *name, u32 mib, char *reason);

#endif
