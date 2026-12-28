#include "work.h"

// Each is written by one thread and read by the other. The EE has one processor, and each side writes its own flag before
// it reads the other's, so work never begins unseen beside a reset.
static volatile int running;
static volatile int leaving;

int work_begin(void)
{
    running = 1;
    if (leaving)
    {
        running = 0;
        return -1;
    }

    return 0;
}

void work_end(void)
{
    running = 0;
}

int work_leaving(void)
{
    return leaving;
}

void work_leave(void)
{
    leaving = 1;
}

enum work_exit work_exit(unsigned waited_ms)
{
    return !running ? WORK_EXIT_NOW
           : waited_ms < WORK_QUIET_MS ? WORK_EXIT_SOON
           : waited_ms < WORK_ASK_MS   ? WORK_EXIT_WAIT
                                       : WORK_EXIT_ASK;
}
