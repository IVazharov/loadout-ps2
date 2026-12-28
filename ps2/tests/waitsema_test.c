// Tests of waitsema.c built for the PC: `make -C ps2 test`. The kernel and ps2sdk's alarms are made up here, the alarms' IDs
// as ps2sdk makes them (timer_alarm.c): a place in a table, the last one freed given first, and 7 bits of a running count.

#include <kernel.h>
#include <kernel_util.h>
#include <timer.h>
#include <timer_alarm.h>

#include <stdio.h>
#include <string.h>

#define THREAD 12
#define SEMAPHORE 26
#define PLACES 64
#define TAG(id) ((id) & 0xFF)

static int failures;

struct alarm
{
    int tag; // 0 for a free place, as no alarm's is
    u64 clocks;
    timer_alarm_handler_t come;
    void *argument;
    int next_free;
};

static struct alarm alarms[PLACES];
static int first_free;
static unsigned given_out;
static int set, given_back, last_given_back;
static int waits, polls;
static int waiting;  // the thread is in WaitSema, so a release ends its wait
static int released;
static int signalled; // the semaphore's count
static void (*meanwhile)(void); // while the thread is ready again and hasn't run yet
static int early;     // the alarm comes before the thread waits

static void expect(const char *name, long long got, long long expected)
{
    if (got != expected)
    {
        printf("FAIL %s: %lld, expected %lld\n", name, got, expected);
        failures++;
    }
}

static void start(void)
{
    memset(alarms, 0, sizeof(alarms));
    for (int i = 0; i < PLACES; i++)
    {
        alarms[i].next_free = i + 1 < PLACES ? i + 1 : -1;
    }

    first_free = 0;
    given_out = 0;
    set = given_back = last_given_back = waits = polls = waiting = released = signalled = early = 0;
    meanwhile = NULL;
}

static int in_use(void)
{
    int count = 0;
    for (int i = 0; i < PLACES; i++)
    {
        count += alarms[i].tag != 0;
    }

    return count;
}

static void free_place(int place)
{
    alarms[place].tag = 0;
    alarms[place].next_free = first_free;
    first_free = place;
}

// The alarm comes: over with an answer of 0, as in ps2sdk, else it comes again so many clocks later.
static void comes(int place)
{
    u64 again = alarms[place].come(place << 8 | alarms[place].tag, 0, 0, alarms[place].argument, NULL);
    if (again == 0 || again == (u64)-1)
    {
        free_place(place);
        return;
    }

    alarms[place].clocks = again;
}

s32 SetTimerAlarm(u64 clocks, timer_alarm_handler_t come, void *argument)
{
    set++;
    int place = first_free;
    if (place < 0)
    {
        return -1;
    }

    first_free = alarms[place].next_free;
    given_out++;
    alarms[place] = (struct alarm){(int)(given_out << 1 & 0xFE) | 1, clocks, come, argument, -1};
    int id = place << 8 | alarms[place].tag;
    if (early)
    {
        comes(place);
    }

    return id;
}

s32 ReleaseTimerAlarm(s32 id)
{
    given_back++;
    last_given_back = id;
    int place = id >> 8;
    if (alarms[place].tag != TAG(id))
    {
        return -1;
    }

    free_place(place);
    return 0;
}

s32 GetThreadId(void)
{
    return THREAD;
}

s32 iReleaseWaitThread(s32 thread)
{
    if (thread == THREAD && waiting)
    {
        waiting = 0;
        released = 1;
    }

    return thread;
}

s32 PollSema(s32 semaphore)
{
    polls++;
    return semaphore == SEMAPHORE && signalled > 0 ? signalled--, semaphore : -1;
}

s32 WaitSema(s32 semaphore)
{
    waits++;
    expect("the semaphore waited on", semaphore, SEMAPHORE);
    if (signalled > 0)
    {
        signalled--;
        return semaphore;
    }

    waiting = 1;
    released = 0;
    for (int i = 0; i < PLACES && waiting; i++)
    {
        if (alarms[i].tag != 0)
        {
            comes(i);
        }
    }

    if (meanwhile != NULL)
    {
        meanwhile();
    }

    // Still waiting here, with nothing left to end it: on the PS2 it would wait for good.
    waiting = 0;
    return released ? -1 : -1000;
}

// Another thread's sleep, as DelayThread's: its alarm ends when it comes, and is never given back.
static int sleeper;

static u64 wakes(s32 id, u64 scheduled, u64 now, void *argument, void *pc)
{
    (void)id;
    (void)scheduled;
    (void)now;
    (void)argument;
    (void)pc;
    return 0;
}

static void others_sleep(void)
{
    // The writer's short sleeps, 127 of them over and done, and one more that goes on.
    for (int i = 0; i < 127; i++)
    {
        comes(SetTimerAlarm(1, wakes, NULL) >> 8);
    }

    sleeper = SetTimerAlarm(1, wakes, NULL);
}

static s32 wait_ms(unsigned milliseconds)
{
    u64 limit = milliseconds * 1000ull;
    return WaitSemaEx(SEMAPHORE, 1, &limit);
}

int main(void)
{
    start();
    signalled = 1;
    expect("a signal ends the wait", wait_ms(250), SEMAPHORE);
    expect("its alarm was set", set, 1);
    expect("for the limit, in the bus's clocks", alarms[0].clocks > 36800000 && alarms[0].clocks <= 36864000, 1);
    expect("and given back once", given_back, 1);
    expect("none is left", in_use(), 0);

    start();
    expect("the limit ends the wait, with an answer below 0", wait_ms(250), -1);
    expect("its alarm is given back once", given_back, 1);
    expect("none is left then", in_use(), 0);

    // What the alarm says when it comes is what the rest hangs on: 0 would end it, and so would -1.
    start();
    signalled = 1;
    wait_ms(250);
    u64 again = alarms[0].come(0, 0, 0, alarms[0].argument, NULL);
    expect("the alarm comes again after a millisecond", again > 140000 && again < 150000, 1);

    start();
    meanwhile = others_sleep;
    expect("the limit, and others sleep before the thread runs again", wait_ms(250), -1);
    expect("the last of them still has its alarm", alarms[sleeper >> 8].tag, TAG(sleeper));
    expect("and it is the only one left", in_use(), 1);

    start();
    early = 1;
    expect("a limit over before the thread waits ends the wait", wait_ms(1), -1);
    expect("with nothing left", in_use(), 0);

    start();
    signalled = 1;
    expect("no limit", WaitSemaEx(SEMAPHORE, 1, NULL), SEMAPHORE);
    expect("no alarm", set + given_back, 0);

    start();
    signalled = 1;
    expect("a limit of 0 takes what is there", wait_ms(0), SEMAPHORE);
    expect("or says that nothing is", wait_ms(0) < 0, 1);
    expect("and only looks", polls, 2);
    expect("without a wait or an alarm", waits + set + given_back, 0);

    start();
    first_free = -1;
    signalled = 1;
    expect("without a free alarm it waits all the same", wait_ms(250), SEMAPHORE);
    expect("and gives none back", given_back, 0);

    start();
    expect("a wait for more than one signal isn't there, as in ps2sdk", WaitSemaEx(SEMAPHORE, 2, NULL), -100);
    expect("and does nothing", waits + polls + set, 0);

    printf("waitsema: %d failure(s)\n", failures);
    return failures != 0;
}
