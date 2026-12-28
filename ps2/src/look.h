// What the screen goes by, apart from the drawing: its clock, and what it says of the network while no PC is connected.

#ifndef LOADOUT_LOOK_H
#define LOADOUT_LOOK_H

#include <tamtypes.h>

#include "status.h"

// The screen's time in milliseconds, from the 64-bit timer (bench_now_microseconds): it starts over after 49.7 days, at 2^32,
// which the two below survive. The C library's clock() doesn't do: its 32 bits of microseconds start over every 71.6
// minutes, and the milliseconds made of them then jump back from 4,294,967 to 0.
unsigned look_ms(u64 microseconds);

// Whether at least so many milliseconds have passed since then, however long ago that was: up to 49 days, and right again
// after them.
int look_since(unsigned now, unsigned then, unsigned milliseconds);

// Whether a moment set at most 24 days ahead has come.
int look_reached(unsigned now, unsigned until);

// What the status panel says when the cable or the address has changed: no cable, no address yet, or ready.
enum status look_network(int link_up, int has_address);

// How long the first screen still says that Loadout works on files once the last command that did has ended: the PC takes a
// moment between two files, and the line must not come and go.
#define LOOK_FILES_MS 15000
// How long how a change of OPL's partition ended can be read at least: Loadout connects again within a second.
#define LOOK_END_MS 20000
// Reads count once they have gone on for LOOK_READS_MS, with less than LOOK_READS_GAP_MS between two: Loadout reads small files
// at every Connect too, and a look every few seconds is no copy.
#define LOOK_READS_MS 10000
#define LOOK_READS_GAP_MS 3000

// What a command of Loadout's does to the PS2's files, folders and partitions.
enum look_work
{
    LOOK_LISTS, // nothing the screen tells of: it greets, lists, counts or asks
    LOOK_READS,
    LOOK_CHANGES,
};

// Loadout's work on files over one connection, or since a game was installed over it; all zeros at its start.
struct look_files
{
    int worked; // a command that reads or changes came: since when, with no gap, and when the last one ended
    unsigned since, last;
    int changed; // one that changes came
    int running; // one the screen tells of runs
    int told;    // one of those ended, and when
    unsigned told_at;
};

// A command that reads or changes files begins, and ends.
void look_files_begin(struct look_files *files, enum look_work work, unsigned now);
void look_files_end(struct look_files *files, unsigned now);

// Whether the first screen says that Loadout works on files.
int look_files_shown(const struct look_files *files, unsigned now);

#endif
