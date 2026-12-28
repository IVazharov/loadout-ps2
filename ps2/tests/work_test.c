// Tests of work.c built for the PC: `make -C ps2 test`.

#include "work.h"

#include <stdio.h>

static int failures;

static void expect(const char *name, int got, int expected)
{
    if (got != expected)
    {
        printf("FAIL %s: %d, expected %d\n", name, got, expected);
        failures++;
    }
}

int main(void)
{
    expect("nothing runs: Exit leaves at once", work_exit(0), WORK_EXIT_NOW);
    expect("work begins", work_begin(), 0);
    expect("not leaving", work_leaving(), 0);
    work_leave();
    expect("leaving", work_leaving(), 1);
    expect("a short wait says nothing", work_exit(0), WORK_EXIT_SOON);
    expect("up to its limit", work_exit(WORK_QUIET_MS - 1), WORK_EXIT_SOON);
    expect("then it says so", work_exit(WORK_QUIET_MS), WORK_EXIT_WAIT);
    expect("for a minute", work_exit(WORK_ASK_MS - 1), WORK_EXIT_WAIT);
    // Never a reset by itself while the work runs, however long.
    expect("then it asks", work_exit(WORK_ASK_MS), WORK_EXIT_ASK);
    expect("and goes on asking", work_exit(0xFFFFFFFFu), WORK_EXIT_ASK);
    work_end();
    expect("the work ended: Exit leaves", work_exit(0xFFFFFFFFu), WORK_EXIT_NOW);
    expect("no new work while leaving", work_begin(), -1);
    expect("and Exit doesn't wait for it", work_exit(0), WORK_EXIT_NOW);
    printf("work: %d failure(s)\n", failures);
    return failures != 0;
}
