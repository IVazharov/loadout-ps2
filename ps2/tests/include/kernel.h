// Stands in for ps2sdk's kernel.h when the tests build control.c, bench.c and upgrade.c on a PC.

#ifndef LOADOUT_TEST_KERNEL_H
#define LOADOUT_TEST_KERNEL_H

typedef struct
{
    int current_priority;
} ee_thread_status_t;

typedef struct
{
    void *func;
    void *stack;
    int stack_size;
    void *gp_reg;
    int initial_priority;
} ee_thread_t;

typedef struct
{
    int max_count;
    int init_count;
} ee_sema_t;

int SleepThread(void);
int GetThreadId(void);
int ReferThreadStatus(int thread, ee_thread_status_t *status);
int ChangeThreadPriority(int thread, int priority);
int CreateThread(ee_thread_t *thread);
int StartThread(int thread, void *argument);
void ExitDeleteThread(void);
int CreateSema(ee_sema_t *semaphore);
int WaitSema(int semaphore);
int SignalSema(int semaphore);

#endif
