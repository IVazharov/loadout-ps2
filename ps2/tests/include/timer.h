// Stands in for ps2sdk's timer.h when the tests build bench.c on a PC: the EE's timer, 147,456 counts a millisecond.

#ifndef LOADOUT_TEST_TIMER_H
#define LOADOUT_TEST_TIMER_H

#include <tamtypes.h>

#define kBUSCLK 147456000u

u64 GetTimerSystemTime(void);

#endif
