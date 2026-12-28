// ps2sdk's WaitSemaEx, a wait on a semaphore with a limit, in our own words: the linker takes this one, for lwIP too, whose
// waits are the only ones with a limit here. The Makefile checks that ps2sdk's isn't in the ELF.
//
// The limit is an alarm of ps2sdk's timer, which the thread gives back by its ID when its wait is over. In ps2sdk the alarm
// ends when it comes, and its place is free for the next one, before its thread has given it back. An ID is that place and
// the last 7 bits of a running count: after 128 more alarms, and an install can set that many during one wait of lwIP's,
// it can be the ID of another thread's sleep. That one's alarm was given back in its stead then, and the thread never
// woke: the install stood still, or the TV's picture froze.
//
// Here the alarm doesn't end when it comes, it comes again each millisecond until its thread gives it back: its ID stays its
// own till then. And a limit that is over before the thread has begun to wait isn't lost either.

#include <kernel.h>
#include <kernel_util.h>
#include <timer.h>
#include <timer_alarm.h>

#define AGAIN_US 1000

static u64 waitsema_limit_reached(s32 alarm, u64 scheduled, u64 now, void *thread, void *pc)
{
    (void)alarm;
    (void)scheduled;
    (void)now;
    (void)pc;
    // Nothing for a thread that doesn't wait: one that hasn't begun, or is awake already.
    iReleaseWaitThread((s32)(long)thread);
    // Never 0, which would end the alarm.
    return USec2TimerBusClock(AGAIN_US);
}

s32 WaitSemaEx(s32 semaphore, int signal, u64 *timeout)
{
    // As ps2sdk's: only a wait for one signal.
    if (signal != 1)
    {
        return -100;
    }

    if (timeout != NULL && *timeout == 0)
    {
        s32 taken = PollSema(semaphore);
        return taken < 0 ? taken : semaphore;
    }

    s32 alarm = -1;
    if (timeout != NULL)
    {
        alarm = SetTimerAlarm(USec2TimerBusClock(*timeout), waitsema_limit_reached, (void *)(long)GetThreadId());
    }

    // volatile is needed: the kernel writes the -1 of a wait it ended as 32 bits into a register of 64, where it isn't below
    // 0. Written to memory and read back it is. Without that, lwIP takes a limit for a message that isn't there, and works
    // on the last one a second time.
    volatile s32 result = WaitSema(semaphore);
    if (alarm >= 0)
    {
        ReleaseTimerAlarm(alarm);
    }

    return result;
}
