// Leaving Loadout Bay without cutting what it writes. Leaving resets the PS2's I/O processor, whose drivers may be in the
// middle of a write to a memory card, the USB stick or the hard disk. So the main thread marks its work (a PC's whole
// connection, a speed test, settings being saved, the hard disk's start), and Exit, on the screen's thread, says that the
// PS2 is being left and waits: the request that runs ends, the connection is closed as when Loadout goes, its unfinished
// files deleted and its partitions unmounted, and no new work begins.

#ifndef LOADOUT_WORK_H
#define LOADOUT_WORK_H

// How long Exit waits before it asks whether to leave all the same. A long write (a card's format, a big save's copy) can
// take minutes, so the reset never comes by itself: only somebody who read what it can do says so.
#define WORK_ASK_MS 60000u
// Most work ends sooner than this, and the screen then says nothing of it.
#define WORK_QUIET_MS 700u

// On the main thread: marks the start of work. Returns 0, or -1 when the PS2 is being left: then nothing more may be
// touched, and the thread stops for good.
int work_begin(void);

// On the main thread: the work marked ended.
void work_end(void);

// Whether the PS2 is being left: what waits (for the PC, or between two steps) ends then.
int work_leaving(void);

// On the screen's thread: the PS2 is being left. There is no way back from it.
void work_leave(void);

enum work_exit
{
    WORK_EXIT_NOW,   // nothing runs: leave
    WORK_EXIT_SOON,  // wait, with nothing to say yet
    WORK_EXIT_WAIT,  // wait, and say so
    WORK_EXIT_ASK,   // still not done: ask whether to leave all the same
};

// What Exit does after waiting so many milliseconds since work_leave, or since the last "Keep waiting".
enum work_exit work_exit(unsigned waited_ms);

#endif
