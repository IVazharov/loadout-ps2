// Tests of a PC's whole connection built for the PC: `make -C ps2 test`. control.c, install.c, bench.c and wire.c as Loadout
// Bay runs them, over a PC played by fake_lwip.h and a hard disk played here: a PC that vanishes at every byte of a request, of
// a game and of a speed test, one that only pauses, and the PS2 being left meanwhile. What the cases don't reach of the other
// commands isn't linked (the Makefile's --unresolved-symbols).

#include "bench.h"
#include "control.h"
#include "disk.h"
#include "games.h"
#include "install.h"
#include "jail.h"
#include "opljob.h"
#include "paths.h"
#include "setup.h"
#include "ui.h"
#include "upgrade.h"
#include "wire.h"
#include "work.h"

#include "fake_lwip.h"

#include <errno.h>
#include <hdd-ioctl.h>
#include <io_common.h>
#include <stdio.h>
#include <stdlib.h>
#include <sys/wait.h>
#include <timer.h>
#include <unistd.h>

#include <fileXio_rpc.h>

#define PC 6
#define DATA 7
#define CHECK_REPLY_BYTES 40

static int failures;

#define EXPECT(condition, ...)               \
    do                                       \
    {                                        \
        if (!(condition))                    \
        {                                    \
            printf("FAIL " __VA_ARGS__);     \
            printf(" (at %d ms)\n", net_ms); \
            failures++;                      \
        }                                    \
    } while (0)

// ---- The hard disk, and what else a session calls ----

static struct
{
    char steps[400]; // what was done, in order
    int parts;       // the partition's pieces, their sectors
    unsigned part_sectors[DISK_MAX_PARTS];
    int removed, header_written, placed_status, add_status;
    int taken, given; // the writer's buffers
    u32 written;
    int same;
    int closes, shows, elf_chunks, ends;
    int leave_in_elf; // the PS2 is left while an ELF_DATA runs
    enum work_exit exit_in_elf;
    int clear_fails;
    int run_pending, runs, leave_in_run;
    int leave_in_count, counted_gone;
    int count_fails;        // the count answers -EIO, as after a sector the hard disk can't read
    int leave_in_unmount;   // the PS2 is left while the partition is unmounted after it
    int unmounts, answered_before; // how often it was, and whether the answer had gone before
    enum work_exit exit_in_unmount;
    int leave_at_report; // the PS2 is left at so many reports of a speed test
    u32 read_back;
    int leave_in_sleep;     // the PS2 is left in the second before an update's restart
    int header_byte;        // the byte of a game's entry that isn't zero, 0 for none
    int header_status;      // what the read of a game's header answers
    int job_waits; // the job has no step to make: its restart waits for the PC
    int job_status; // what a move of 1 byte is refused with
    int job_steps, job_ticks, job_restart_at, job_restarted, end_shown;
    int connected_told;
    int count_takes; // milliseconds
    int files_begun, files_ended, files_open; // the work on files the TV was told of
    int removed_untold;                       // removals while it wasn't
    int select_fails_in;    // the request, HELLO being 1, in which a select fails once
} fake;

static int answered(int number);

static u8 ring[DISK_CHUNK_BYTES];
static enum status last_status;
static char last_detail[128];

static void step(const char *what)
{
    strncat(fake.steps, what, sizeof(fake.steps) - strlen(fake.steps) - 1);
    strncat(fake.steps, " ", sizeof(fake.steps) - strlen(fake.steps) - 1);
}

static unsigned size_sectors(const char *name)
{
    unsigned number = (unsigned)atoi(name);
    return strchr(name, 'G') != NULL ? number * 2097152u : number * 2048u;
}

int fileXioOpen(const char *path, int flags, ...)
{
    (void)flags;
    step("make");
    fake.parts = 1;
    fake.part_sectors[0] = size_sectors(strstr(path, ",,,") + 3);
    return 9;
}

int fileXioClose(int fd)
{
    (void)fd;
    return 0;
}

int fileXioLseek(int fd, long offset, int from)
{
    (void)fd, (void)from;
    return (int)offset;
}

int fileXioWrite(int fd, const void *data, int length)
{
    (void)fd;
    int zeros = ((const u8 *)data)[0] == 0;
    step(zeros ? "clear" : "header");
    if (zeros && fake.clear_fails)
    {
        return -EIO;
    }

    fake.header_written |= !zeros;
    return length;
}

int fileXioRemove(const char *path)
{
    (void)path;
    fake.removed++;
    fake.removed_untold += !fake.files_open;
    return 0;
}

int fileXioDevctl(const char *name, int command, void *in, unsigned int in_length, void *out, unsigned int out_length)
{
    (void)name, (void)in, (void)in_length, (void)out, (void)out_length;
    return command == HDIOC_MAXSECTOR ? 4194304 : -EINVAL;
}

int fileXioIoctl2(int fd, int command, void *in, unsigned int in_length, void *out, unsigned int out_length)
{
    (void)fd, (void)in_length, (void)out, (void)out_length;
    switch (command)
    {
    case HIOCADDSUB:
        step("add");
        if (fake.add_status < 0)
        {
            return fake.add_status;
        }

        fake.part_sectors[fake.parts++] = size_sectors(in);
        return 0;
    case HIOCNSUB:
        return fake.parts - 1;
    case HIOCGETSIZE:
        return (int)fake.part_sectors[*(u32 *)in];
    case HIOCGETPARTSTART:
        return 0x40000;
    default:
        return 0;
    }
}

int jail_check_partition(int fd, unsigned long long limit)
{
    (void)fd, (void)limit;
    step("placed");
    return fake.placed_status;
}

int setup_apa_limit(unsigned long long *limit, int *jail)
{
    (void)jail;
    *limit = 0;
    return 0;
}

int games_find(const char *disc_id, char names[][PARTS_NAME_BYTES], int max)
{
    (void)disc_id, (void)names, (void)max;
    return 0;
}

int games_check_new(const char *name, const char *disc_id)
{
    (void)name, (void)disc_id;
    return 0;
}

int games_read(const char *name, u8 *out)
{
    memset(out, 0, GAMES_ENTRY_BYTES);
    strcpy((char *)out, name);
    out[fake.header_byte] |= fake.header_byte != 0;
    return fake.header_status;
}

int disk_ready(void)
{
    return 1;
}

int disk_start(int fd, const struct disk_part *parts, int count)
{
    (void)fd, (void)parts, (void)count;
    return 0;
}

int disk_begin(u64 bytes, u32 unit)
{
    (void)bytes, (void)unit;
    return 0;
}

int disk_end(int keep)
{
    (void)keep;
    fake.ends++;
    return 0;
}

u8 *disk_next_buffer(void)
{
    fake.taken++;
    if (!net[DATA].zeros)
    {
        memset(ring, 0xEE, sizeof(ring));
    }

    return ring;
}

int disk_submit(u8 *buffer, u32 bytes)
{
    fake.given++;
    for (u32 i = 0; i < bytes && !net[DATA].zeros; i++)
    {
        fake.same &= buffer[i] == net_byte(&net[DATA], (int)(fake.written + i));
    }

    fake.written += bytes;
    return 0;
}

// Waits for every buffer: one never given back is waited for without end.
int disk_drain(void)
{
    if (fake.taken != fake.given)
    {
        longjmp(net_hang, 1);
    }

    return 0;
}

// A game of zeros, as it came, at 25 MB a second.
int disk_read(int fd, u32 sub, u32 sector, u32 sectors, u8 *dest)
{
    (void)fd, (void)sub, (void)sector;
    memset(dest, 0, sectors * 512);
    fake.read_back += sectors * 512;
    net_ms += 10;
    return 0;
}

int disk_stop(void)
{
    return disk_drain();
}

u64 disk_written(void)
{
    return fake.written;
}

int disk_error(void)
{
    return 0;
}

void disk_show_free(void)
{
}

void files_show_space(void)
{
    fake.shows++;
}

void paths_close(void)
{
    fake.closes++;
}

void paths_delete_stop(void)
{
}

void paths_tree_stop(void)
{
}

void paths_end_transfer(void)
{
}

// The partition is unmounted after an error of the disk's (files.h), as a part of the request.
void paths_after_error(int status)
{
    if (status != -EIO)
    {
        return;
    }

    fake.unmounts++;
    fake.answered_before = answered(1);
    if (fake.leave_in_unmount)
    {
        work_leave();
        net_ms += 5000;
        fake.exit_in_unmount = work_exit(5000);
    }
}

int upgrade_way_back_greet(void)
{
    return 0;
}

void upgrade_request_begin(void)
{
    if (fake.select_fails_in > 0 && --fake.select_fails_in == 0)
    {
        net_select_fails = 1;
    }
}

// In place of the C library's.
unsigned sleep(unsigned seconds)
{
    net_ms += (int)seconds * 1000;
    if (fake.leave_in_sleep)
    {
        work_leave();
    }

    return 0;
}

void upgrade_request_end(void)
{
}

int upgrade_run_pending(void)
{
    return fake.run_pending;
}

int upgrade_prepare_run(const u8 *tag)
{
    (void)tag;
    fake.run_pending = 1;
    if (fake.leave_in_run)
    {
        work_leave();
    }

    return 0;
}

// The new Loadout Bay couldn't be started: this one goes on.
void upgrade_run(void)
{
    fake.runs++;
}

int browse_place_space(const u8 *payload, u32 length, u8 *out, u32 *out_length, paths_gone_call gone, void *context)
{
    (void)payload, (void)length, (void)out;
    *out_length = 0;
    if (fake.leave_in_count)
    {
        work_leave();
    }

    fake.counted_gone = gone(context);
    net_ms += fake.count_takes;
    return fake.count_fails ? -EIO : 0;
}

// The change of OPL's partition: so many steps of 10 ms each.
int opljob_running(void)
{
    return fake.job_steps > 0;
}

int opljob_wait_ms(int otherwise)
{
    return fake.job_steps > 0 && fake.job_waits == 0 ? 0 : otherwise;
}

int opljob_restart_due(void)
{
    return fake.job_steps > 0 && fake.job_restart_at > 0 && net_ms >= fake.job_restart_at;
}

void opljob_restart(status_report told)
{
    if (opljob_restart_due())
    {
        // The PC's connection has ended by then, or the reset would cut its last answer.
        fake.job_restarted += !net[PC].open;
        told(STATUS_OPL_RESTART, NULL, 0);
        fake.job_steps = 0;
    }
}

void opljob_tick(status_report told)
{
    if (fake.job_steps > 0)
    {
        fake.job_steps--;
        fake.job_ticks++;
        fake.end_shown = fake.job_steps == 0;
        net_ms += 10;
        told(STATUS_OPL_COPY, NULL, 0);
    }
}

// The change of OPL's partition that a connection began, or stopped, ends while that one is open: its last step.
int opljob_show(status_report told)
{
    if (fake.job_steps > 0 || fake.end_shown)
    {
        told(fake.job_steps > 0 ? STATUS_OPL_COPY : STATUS_OPL_STOPPED, NULL, 0);
    }

    return fake.job_steps > 0 || fake.end_shown;
}

void opljob_end_seen(void)
{
    fake.end_shown = 0;
}

int opljob_status(u32 length, u8 *out, u32 *out_length)
{
    (void)length;
    memset(out, 0, OPLJOB_STATUS_BYTES);
    *out_length = OPLJOB_STATUS_BYTES;
    return 0;
}

int opljob_cancel(const u8 *payload, u32 length)
{
    (void)payload, (void)length;
    return -ESTALE;
}

int opljob_move(const u8 *payload, u32 length, char *reason)
{
    (void)payload;
    strcpy(reason, "Asks first.");
    if (length <= 1)
    {
        return length == 0 ? -ECANCELED : fake.job_status;
    }

    fake.job_steps = 100000;
    return 0;
}

const char *upgrade_tag(void)
{
    static const char tag[UPGRADE_TAG_BYTES];
    return tag;
}

int upgrade_data(u32 offset, const u8 *data, u32 length)
{
    (void)offset, (void)data, (void)length;
    fake.elf_chunks++;
    if (fake.leave_in_elf)
    {
        work_leave();
        net_ms += 5000;
        fake.exit_in_elf = work_exit(5000);
    }

    return 0;
}

u64 GetTimerSystemTime(void)
{
    return (u64)net_ms * (kBUSCLK / 1000u);
}

int SleepThread(void)
{
    longjmp(net_hang, 1);
}

void ui_files_begin(enum look_work work)
{
    fake.files_begun += work != LOOK_LISTS && !fake.files_open;
    fake.files_open = 1;
}

void ui_files_end(void)
{
    fake.files_ended += fake.files_open;
    fake.files_open = 0;
}

static void report(enum status status, const char *detail, int permille)
{
    (void)permille;
    fake.connected_told += status == STATUS_CONNECTED;
    last_status = status;
    snprintf(last_detail, sizeof(last_detail), "%s", detail != NULL ? detail : "");
}

static u64 bench_bytes;

static void bench_reported(enum status status, const char *detail, const struct bench_result *result)
{
    (void)detail;
    last_status = status;
    bench_bytes = result->bytes;
    if (fake.leave_at_report > 0 && --fake.leave_at_report == 0)
    {
        work_leave();
    }
}

// ---- The PC ----

static u8 script[16384];
static u8 answers[4096]; // what the PC got
static int script_length;
static int control_fd, data_fd, bench_fd, udp_fd;

static u8 *add_request(u32 command, int length)
{
    u8 *at = script + script_length;
    wire_write_u32(at, 0x3143424Cu);
    wire_write_u32(at + 4, command);
    wire_write_u32(at + 8, (u32)length);
    memset(at + 12, 0, (size_t)length);
    script_length += 12 + length;
    return at + 12;
}

static void start(void)
{
    net_reset();
    memset(&fake, 0, sizeof(fake));
    fake.same = 1;
    script_length = 0;
    wire_write_u32(add_request(1, 4), CONTROL_PROTOCOL_VERSION);
    // The sockets Loadout Bay opened at its start.
    net_open(control_fd, 0);
    net_open(data_fd, 0);
    net_open(bench_fd, 0);
    net_open(udp_fd, 0);
}

static void add_begin(u32 cd_sectors, u32 flags)
{
    u8 *game = add_request(5, 252);
    memcpy(game, "SLUS-12345", 10);
    memcpy(game + 16, "SLUS_123.45", 11);
    memcpy(game + 76, "Loadout test", 12);
    wire_write_u32(game + 236, cd_sectors);
    game[244] = 0x14;
    wire_write_u32(game + 248, flags);
}

// The PC connects and sends its script. Returns 0, or -1 when Loadout Bay never came back from it.
static struct net_socket *connect_pc(void)
{
    struct net_socket *pc = net_open(PC, script_length);
    pc->content = script;
    memset(answers, 0xEE, sizeof(answers));
    pc->kept = answers;
    pc->kept_size = sizeof(answers);
    net[control_fd].waiting = PC;
    return pc;
}

static int serve(void)
{
    fd_set readable;
    FD_ZERO(&readable);
    FD_SET(control_fd, &readable);
    if (setjmp(net_hang) != 0)
    {
        return -1;
    }

    control_serve_ready(&readable, report);
    return 0;
}

// The status of the PC's answer number so many, HELLO's being 0, or 1 when it got none.
static int answer(int number)
{
    int at = 0;
    for (int i = 0; at + 12 <= (int)sizeof(answers); i++)
    {
        if (wire_read_u32(answers + at) != 0x3143424Cu)
        {
            return 1;
        }

        if (i == number)
        {
            return (int)wire_read_u32(answers + at + 4);
        }

        at += 12 + (int)wire_read_u32(answers + at + 8);
    }

    return 1;
}

static int answered(int number)
{
    return answer(number) != 1;
}

// ---- The cases ----

// A sector the hard disk can't read: the partition is unmounted once, before the answer, so that the next request finds it mounted
// afresh; a PC that vanishes just then is given up as ever, and what it left is closed after that. An install that is open has the disk.
static void disk_errors(void)
{
    start();
    fake.count_fails = 1;
    add_request(42, 260);
    int once = script_length;
    add_request(19, 104);
    connect_pc();
    int served = serve();
    EXPECT(served == 0 && answer(1) == -EIO && answer(2) == 0, "after a disk error: %d, %d", answer(1), answer(2));
    EXPECT(fake.unmounts == 1 && !fake.answered_before && fake.elf_chunks == 1 && fake.closes == 1,
           "after a disk error: %d unmounted, answered before %d", fake.unmounts, fake.answered_before);

    for (int more = 0; more <= 12 + 4; more += 4)
    {
        start();
        fake.count_fails = 1;
        add_request(42, 260);
        add_request(19, 104);
        connect_pc()->stall_at = once + more;
        served = serve();
        EXPECT(served == 0 && net_ms >= 30000 && net_ms <= 45000 && fake.unmounts == 1 && fake.closes == 1 && fake.elf_chunks == 0,
               "a PC gone after a disk error: %d, %d unmounted, %d closed", served, fake.unmounts, fake.closes);
        EXPECT(!net[PC].open && last_status == STATUS_READY, "not ready after a disk error");
    }

    start();
    fake.count_fails = 1;
    add_begin(300, 0);
    add_request(42, 260);
    connect_pc();
    served = serve();
    EXPECT(served == 0 && answer(2) == -EIO && fake.unmounts == 0, "an open install: %d, %d unmounted", answer(2), fake.unmounts);
}

// REMOVE_INCOMPLETE takes a game only while its header, read again then, is all zeros: the PC's list may be older.
static void removes_only_the_unfinished(void)
{
    static const char name[] = "PP.SLUS-12345..LOADOUT_TEST";
    static const int set[] = {0, GAMES_NAME_BYTES, GAMES_NAME_BYTES + 100, GAMES_ENTRY_BYTES - 1};
    for (int i = 0; i < 5; i++)
    {
        start();
        fake.header_byte = i < 4 ? set[i] : 0;
        fake.header_status = i < 4 ? 0 : -EIO;
        memcpy(add_request(8, sizeof(name) - 1), name, sizeof(name) - 1);
        connect_pc();
        int served = serve();
        EXPECT(served == 0 && answer(1) == (i == 0 ? 0 : i < 4 ? -EPERM : -EIO) && fake.removed == (i == 0),
               "an unfinished game (%d): %d, %d removed", i, answer(1), fake.removed);
    }
}

// Before a HELLO of this protocol version every command gets -EPROTO and does nothing, but those of an update after any HELLO.
static void commands_before_a_greeting(void)
{
    for (int greeted = 0; greeted < 2; greeted++)
    {
        for (int command = 2; command <= 60; command++)
        {
            int update = greeted && command >= 18 && command <= 20;
            if (update && command != 19)
            {
                continue;
            }

            start();
            script_length = 0;
            if (greeted)
            {
                wire_write_u32(add_request(1, 4), CONTROL_PROTOCOL_VERSION + 1);
            }

            add_request((u32)command, command == 19 ? 104 : 0);
            connect_pc();
            int served = serve();
            EXPECT(served == 0 && (!greeted || answer(0) == -EPROTONOSUPPORT) && answer(greeted) == (update ? 0 : -EPROTO)
                       && fake.elf_chunks == update,
                   "command %d %s: %d", command, greeted ? "after a refused HELLO" : "before a HELLO", answer(greeted));
        }
    }
}

// An update's chunk, cut at every byte: the connection is given up, what it left open is closed, and the next one is served.
static void requests(void)
{
    for (int at = 0; at <= 16 + 12 + 4 + 100; at++)
    {
        start();
        add_request(19, 104);
        connect_pc()->stall_at = at;
        int served = serve();
        EXPECT(served == 0 && net_ms >= 30000 && net_ms <= 45000, "a PC gone after %d bytes: %d", at, served);
        EXPECT(fake.closes == (at >= 16) && fake.elf_chunks == (at == 132), "after %d bytes: %d closed, %d chunks", at,
               fake.closes, fake.elf_chunks);
        EXPECT(!net[PC].open && last_status == STATUS_READY, "after %d bytes: not ready for the next PC", at);
    }

    // A PC that says HELLO every 25 seconds stays connected as long as it does.
    start();
    for (int i = 0; i < 20; i++)
    {
        wire_write_u32(add_request(1, 4), CONTROL_PROTOCOL_VERSION);
    }

    struct net_socket *pc = connect_pc();
    pc->stall_at = 16;
    pc->drip_every = 25000;
    pc->drip_bytes = 16;
    EXPECT(serve() == 0 && pc->at == script_length && net_ms >= 500000 + 30000, "HELLOs didn't keep the connection: %d bytes",
           pc->at);
}

// A game of so many bytes, with a request for its progress every second, as Loadout sends, or a PC that is gone altogether.
static struct net_socket *install(u32 cd_sectors, int polls)
{
    start();
    add_begin(cd_sectors, 0);
    int begun = script_length;
    for (int i = 0; i < polls; i++)
    {
        add_request(6, 0);
    }

    if (polls > 0)
    {
        add_request(7, 0);
    }

    struct net_socket *pc = connect_pc();
    pc->stall_at = begun;
    pc->drip_every = 1000;
    pc->drip_bytes = 12;
    net[data_fd].waiting = DATA;
    net[data_fd].waiting_ms = 100;
    return net_open(DATA, (int)cd_sectors * 2048);
}

// A PC that greets, asks for what the script holds, and leaves.
static const char *left_after(struct net_socket *pc)
{
    pc->closes = 1;
    return serve() == 0 && last_status == STATUS_READY ? last_detail : "(not ready)";
}

// After a game that got onto the disk whole, the TV says how to play it, once Loadout has left and after its next connections, until an
// install that doesn't end well.
static void tells_how_to_play(void)
{
    static const char left[] = "Loadout left; Connect from the PC again.";
    start();
    const char *said = left_after(connect_pc());
    EXPECT(strcmp(said, left) == 0, "before any game: %s", said);

    install(1, 1)->closes = 1;
    said = left_after(&net[PC]);
    EXPECT(fake.header_written && strcmp(said, STATUS_PLAY_LINE) == 0, "after a game: %s", said);
    start();
    said = left_after(connect_pc());
    EXPECT(strcmp(said, STATUS_PLAY_LINE) == 0, "after the next connection: %s", said);

    // While OPL's partition is changed, the screen is the change's; the line comes back with the next connection after it.
    start();
    fake.job_steps = 100000;
    connect_pc()->closes = 1;
    EXPECT(serve() == 0 && last_status == STATUS_OPL_COPY && strcmp(last_detail, STATUS_PLAY_LINE) != 0, "while OPL's partition is changed: %s", last_detail);
    fake.job_steps = 0;
    said = left_after(connect_pc());
    EXPECT(strcmp(said, STATUS_PLAY_LINE) == 0, "after OPL's partition was changed: %s", said);

    // One left idle says so.
    start();
    connect_pc();
    EXPECT(serve() == 0 && strstr(last_detail, "idle") != NULL, "after an idle connection: %s", last_detail);

    // A game whose bytes stop: the news is that Loadout is gone.
    install(1, 1)->stall_at = 100;
    said = left_after(&net[PC]);
    EXPECT(!fake.header_written && strcmp(said, left) == 0, "after a game cut short: %s", said);
    start();
    said = left_after(connect_pc());
    EXPECT(strcmp(said, left) == 0, "after the next connection to that: %s", said);
}

static void gone_in_a_game(u32 cd_sectors, int at)
{
    install(cd_sectors, 0)->stall_at = at;
    int served = serve();
    EXPECT(served == 0 && net_ms <= 45000, "a PC gone after %d bytes of a game: %d", at, served);
    EXPECT(fake.removed == 1 && !fake.header_written && !install_busy() && fake.taken == fake.given,
           "after %d bytes of a game: %d removed, %d of %d buffers back", at, fake.removed, fake.given, fake.taken);
}

static void games(void)
{
    for (int at = 0; at < 2048; at++)
    {
        gone_in_a_game(1, at);
    }

    static const int around[] = {262143, 262144, 262145, 524287, 524288, 524289, 614399};
    for (unsigned i = 0; i < sizeof(around) / sizeof(around[0]); i++)
    {
        gone_in_a_game(300, around[i]);

        // A file that comes from the cloud: nothing for 2 minutes, then the rest.
        struct net_socket *data = install(300, 200);
        data->stall_at = around[i];
        data->resume_ms = 120000;
        data->closes = 1;
        int served = serve();
        EXPECT(served == 0 && fake.header_written && fake.removed == 0 && fake.written == 614400 && fake.same,
               "a pause after %d bytes of a game: %d, %u written", around[i], served, (unsigned)fake.written);
        // Each of the 200 requests, one a second, was answered in time all the while.
        EXPECT(net[PC].sent >= 200 * (12 + 24) && net[PC].late <= 2500, "requests in the pause after %d bytes: %d bytes answered, %d ms late",
               around[i], net[PC].sent, net[PC].late);
    }

    // A few bytes at a time, each within the wait for the next: the requests still get their turn.
    struct net_socket *trickle = install(1, 1100);
    trickle->stall_at = 0;
    trickle->drip_every = 500;
    trickle->drip_bytes = 1;
    trickle->closes = 1;
    EXPECT(serve() == 0 && fake.header_written && net[PC].late <= 2500, "a trickle: requests %d ms late", net[PC].late);

    // The end asked for while bytes are missing that never come: answered, the game removed, and the PC not waited for again.
    install(1, 1)->stall_at = 100;
    int ended = serve();
    EXPECT(ended == 0 && !fake.header_written && fake.removed == 1 && net_ms <= 2000 + 31000
               && answer(3) == -EPIPE,
           "an end without its bytes: %d, answered %d", ended, answer(3));

    // The same, and the PC doesn't take the answer either: that install is over, and says nothing of the next PC's.
    install(1, 1)->stall_at = 100;
    net[PC].room = 12 + 40 + 12 + 44 + 12 + 24;
    ended = serve();
    EXPECT(ended == 0 && fake.removed == 1 && answer(2) == 0 && answer(3) == 1, "an answer nobody takes: %d", ended);
    start();
    add_request(7, 0);
    connect_pc();
    EXPECT(serve() == 0 && answer(1) == -ENOENT && net_ms >= 30000, "an earlier PC's silence closed the connection");

    // The wait for the last bytes fails, which isn't silence: answered, and the connection stays until it is idle.
    install(1, 1)->stall_at = 100;
    fake.select_fails_in = 4;
    ended = serve();
    EXPECT(ended == 0 && fake.removed == 1 && answer(3) == -EPIPE && net_ms >= 2000 + 30000, "a wait that failed: %d, answered %d",
           ended, answer(3));

    // The next PC's end without an install is only answered: its connection stays until it is idle.
    start();
    add_request(7, 0);
    connect_pc();
    EXPECT(serve() == 0 && answer(1) == -ENOENT && net_ms >= 30000, "an end without an install closed the connection");

    // A disc in a slow drive: 0.33 MB/s, in small pieces.
    struct net_socket *data = install(3000, 60);
    data->stall_at = 0;
    data->drip_every = 10;
    data->drip_bytes = 3460;
    data->closes = 1;
    int served = serve();
    EXPECT(served == 0 && fake.header_written && fake.written == 6144000 && fake.same, "a slow disc: %d, %u written", served,
           (unsigned)fake.written);
}

static void partitions(void)
{
    // 6 GB in pieces of 2 GB: the old header goes before a power cut can come between the pieces.
    start();
    add_begin(3145728, 0);
    connect_pc();
    EXPECT(serve() == 0 && strncmp(fake.steps, "make placed clear add ", 22) == 0, "the order of a new game's partitions: %s",
           fake.steps);

    // One whose old header can't be cleared goes, as it would show the game that was there.
    start();
    fake.clear_fails = 1;
    add_begin(3145728, 0);
    connect_pc();
    EXPECT(serve() == 0 && strcmp(fake.steps, "make placed clear ") == 0 && fake.removed == 1 && answer(1) == -EIO,
           "an old header that stays: %s, answered %d", fake.steps, answer(1));

    // Nothing is written in one that lies past the limit, and it goes. It isn't told as a disk without room.
    start();
    fake.placed_status = -EFBIG;
    add_begin(3145728, 0);
    connect_pc();
    EXPECT(serve() == 0 && strcmp(fake.steps, "make placed ") == 0 && fake.removed == 1 && answer(1) == -EFBIG,
           "one past the limit: %s, answered %d", fake.steps, answer(1));

    // More pieces than a partition may have is no room.
    start();
    fake.add_status = -EFBIG;
    add_begin(3145728, 0);
    connect_pc();
    EXPECT(serve() == 0 && fake.removed == 1 && answer(1) == -ENOSPC, "too many pieces: answered %d", answer(1));
}

static u32 crc_of_zeros(void)
{
    u32 crc = 0xFFFFFFFFu;
    for (u32 i = 0; i < INSTALL_CHECK_BLOCK_BYTES * 8; i++)
    {
        crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0x82F63B78u : 0);
    }

    return ~crc;
}

// A game of so many MB of zeros with its checksums, then INSTALL_FINISH and so many CHECK_STATUS, one a second. After the
// first byte of the checksums the PC pauses until 6 seconds, and select is wrong once meanwhile.
static int checked(int mb, int polls, int spoiled)
{
    static u8 *game;
    static u32 crc;
    crc = crc != 0 ? crc : crc_of_zeros();
    int bytes = mb * 1048576;
    game = realloc(game, (size_t)bytes + (size_t)mb * 4);
    for (int i = 0; i < mb; i++)
    {
        wire_write_u32(game + bytes + i * 4, i == spoiled ? ~crc : crc);
    }

    start();
    add_begin((u32)mb * 512, INSTALL_FLAG_CHECK);
    int begun = script_length;
    add_request(6, 0);
    add_request(24, 0);
    for (int i = 0; i < polls; i++)
    {
        add_request(25, 0);
    }

    struct net_socket *pc = connect_pc();
    pc->stall_at = begun;
    pc->drip_every = 1000;
    pc->drip_bytes = 12;
    net[data_fd].waiting = DATA;
    net[data_fd].waiting_ms = 100;
    struct net_socket *data = net_open(DATA, bytes + mb * 4);
    data->content = game;
    data->zeros = 1;
    data->tail_at = bytes;
    data->stall_at = bytes + 1;
    data->resume_ms = 6000;
    data->spurious = 1;
    return serve();
}

static void checks(void)
{
    // 700 MB: 175 turns of the check, with a PC that only waits. The connection stays until 30 seconds after the check's end.
    int served = checked(700, 0, -1);
    EXPECT(served == 0 && fake.header_written && fake.removed == 0 && fake.read_back == 700u * 1048576u,
           "a checked install: %d, %u read back", served, (unsigned)fake.read_back);
    EXPECT(net_ms >= 6000 + 700 * 40 + 30000, "the connection was closed during the check");

    // With a PC that asks how far it is: the last answer says that it ended, and well.
    served = checked(100, 20, -1);
    const u8 *last = answers + net[PC].sent - CHECK_REPLY_BYTES;
    EXPECT(served == 0 && fake.header_written && answer(3) == 0 && answer(23) == 0 && wire_read_u32(last + 16) == 1
               && wire_read_u32(last + 20) == 0,
           "a checked install followed: %d, answered %d", served, answer(23));

    // A MB that differs: no header, and the game goes.
    served = checked(20, 0, 13);
    EXPECT(served == 0 && !fake.header_written && fake.removed == 1, "a copy that differs: %d", served);
}

static int serve_bench(void)
{
    net[bench_fd].waiting = PC;
    fd_set readable;
    FD_ZERO(&readable);
    FD_SET(bench_fd, &readable);
    if (setjmp(net_hang) != 0)
    {
        return -1;
    }

    bench_serve_ready(&readable, bench_reported);
    return 0;
}

// A speed test of so many bytes, cut after so many.
static int bench(int length, int at)
{
    net_open(PC, 16 + length)->content = script;
    net[PC].stall_at = at;
    return serve_bench();
}

static void benches(void)
{
    // In memory, 100 bytes at a time: the test goes on to its end.
    start();
    memset(script, 0, sizeof(script));
    wire_write_u32(script, 0x3154424Cu);
    wire_write_u64(script + 8, 8000);
    struct net_socket *pc = net_open(PC, 16 + 8000);
    pc->content = script;
    pc->stall_at = 16;
    pc->drip_every = 10;
    pc->drip_bytes = 100;
    int whole = serve_bench();
    EXPECT(whole == 0 && bench_bytes == 8000 && last_status == STATUS_BENCH_DONE, "a speed test in small pieces: %u bytes",
           (unsigned)bench_bytes);

    for (int disk = 0; disk <= 1; disk++)
    {
        for (int at = 0; at < 16 + 1024; at++)
        {
            start();
            memset(script, 0, sizeof(script));
            wire_write_u32(script, 0x3154424Cu);
            wire_write_u32(script + 4, disk ? BENCH_FLAG_DISK : 0);
            wire_write_u64(script + 8, 1024);
            int served = bench(1024, at);
            EXPECT(served == 0 && net_ms <= 45000 && !net[PC].open, "a speed test cut after %d bytes: %d", at, served);
            EXPECT(fake.taken == fake.given && fake.ends == (disk && at >= 16), "a test to the disk cut after %d bytes", at);
        }
    }
}

// Leave pressed while a request runs: the request ends, nothing after it begins, and the session is closed as when Loadout
// goes.
static void leaves(void)
{
    start();
    add_request(19, 104);
    add_request(19, 104);
    fake.leave_in_elf = 1;
    connect_pc();
    EXPECT(work_begin() == 0, "work didn't begin");
    int served = serve();
    EXPECT(served == 0 && fake.exit_in_elf == WORK_EXIT_WAIT, "Exit didn't wait for the request: %d", fake.exit_in_elf);
    EXPECT(fake.elf_chunks == 1 && fake.closes == 1 && fake.shows == 0 && net_ms < 6000,
           "leaving: %d requests, %d closed, %d shown", fake.elf_chunks, fake.closes, fake.shows);
    work_end();
    EXPECT(work_exit(5000) == WORK_EXIT_NOW, "the work ended, and Exit still waits");
}

// Leave during an ELF_RUN: the PS2's menu comes, as the TV said, not the new Loadout Bay.
static void leaves_an_update(void)
{
    start();
    add_request(20, 16);
    fake.leave_in_run = 1;
    connect_pc();
    work_begin();
    EXPECT(serve() == 0 && fake.runs == 0 && fake.closes == 1, "leaving during an update: %d started", fake.runs);
}

// Leave in the second between the answer and the restart.
static void leaves_before_the_restart(void)
{
    start();
    add_request(20, 16);
    fake.leave_in_sleep = 1;
    connect_pc();
    work_begin();
    EXPECT(serve() == 0 && fake.runs == 0 && last_status == STATUS_READY, "leaving just before the restart: %d started", fake.runs);
}

// An update that couldn't be started leaves no work marked: Leave goes at once.
static void an_update_fails(void)
{
    start();
    add_request(20, 16);
    connect_pc();
    work_begin();
    EXPECT(serve() == -1 && fake.runs == 1 && last_status == STATUS_UPDATE_FAILED && work_exit(5000) == WORK_EXIT_NOW,
           "a failed update: %d started, Exit %d", fake.runs, work_exit(5000));
}

// Leave during the count of the stick's free room, which can take minutes: the count is told that nobody waits.
static void leaves_a_count(void)
{
    start();
    add_request(42, 260);
    fake.leave_in_count = 1;
    connect_pc();
    EXPECT(serve() == 0 && fake.counted_gone, "the stick's count goes on when the PS2 is left");
}

// Leave while the partition is unmounted after an error: Exit waits for it and its answer, and no other request is taken.
static void leaves_an_unmount(void)
{
    start();
    fake.count_fails = 1;
    fake.leave_in_unmount = 1;
    add_request(42, 260);
    add_request(19, 104);
    connect_pc();
    work_begin();
    EXPECT(serve() == 0 && fake.exit_in_unmount == WORK_EXIT_WAIT && answer(1) == -EIO, "Exit didn't wait for the unmount: %d", fake.exit_in_unmount);
    EXPECT(fake.elf_chunks == 0 && fake.closes == 1, "leaving in an unmount: %d requests more, %d closed", fake.elf_chunks, fake.closes);
}

// Leave during a speed test, in memory and to the disk: it ends there.
static void leaves_a_bench(int disk)
{
    start();
    memset(script, 0, sizeof(script));
    wire_write_u32(script, 0x3154424Cu);
    wire_write_u32(script + 4, disk ? BENCH_FLAG_DISK : 0);
    wire_write_u64(script + 8, 1024);
    fake.leave_at_report = 1 + disk;
    int served = bench(1024, 1040);
    EXPECT(served == 0 && bench_bytes == 0 && fake.ends == disk, "a speed test (%d) goes on when the PS2 is left: %u bytes", disk,
           (unsigned)bench_bytes);
}

// A speed test of 10 UDP packets of 1,000 bytes, with no last packet: the bytes taken.
static int udp_bench(u32 id)
{
    memset(script, 0, sizeof(script));
    for (u32 i = 0; i < 10; i++)
    {
        wire_write_u32(script + i * 1000, 0x3155424Cu);
        wire_write_u32(script + i * 1000 + 4, id);
        wire_write_u32(script + i * 1000 + 8, i);
    }

    struct net_socket *socket = net_open(udp_fd, 10000);
    socket->content = script;
    socket->datagram = 1000;
    fd_set readable;
    FD_ZERO(&readable);
    FD_SET(udp_fd, &readable);
    if (setjmp(net_hang) != 0)
    {
        return -1;
    }

    bench_serve_ready(&readable, bench_reported);
    return net[udp_fd].at;
}

static void leaves_a_udp_bench(void)
{
    start();
    int taken = udp_bench(1);
    EXPECT(taken == 10000 && bench_bytes == 10000 && last_status == STATUS_BENCH_DONE, "a UDP test: %d bytes", taken);
    start();
    fake.leave_at_report = 1;
    taken = udp_bench(2);
    EXPECT(taken == 1000, "a UDP test goes on when the PS2 is left: %d bytes", taken);
}

static void leaves_a_bench_in_memory(void)
{
    leaves_a_bench(0);
}

static void leaves_a_bench_to_the_disk(void)
{
    leaves_a_bench(1);
}

// What the TV says while Loadout works on files: which commands count, and that they are told as they begin and end.
static void works_on_files(void)
{
    // FILE_READ and PATH_READ; the games, files, folders, cards and partitions that are written, renamed or removed. Not what
    // greets, lists, counts or asks, nor what has a status of its own: a game's install, an update and a job of OPL's partition.
    static const u8 reads[] = {14, 30}, changes[] = {8, 11, 12, 15, 16, 17, 21, 31, 32, 33, 34, 35, 38, 39, 44, 45};
    for (u32 command = 0; command <= 60; command++)
    {
        for (u32 first = 0; first < 4; first++)
        {
            // By the request's first field: PART_REPAIR with a yes from the user, without which it only looks at the list; OPL_SWITCH
            // with that and "chosen", which writes OPL's setting with no job; OPL_CANCEL as a settle.
            u8 payload[4];
            wire_write_u32(payload, first);
            int by_field = (command == 46 && (first & 1) != 0) || (command == 48 && first == 3) || (command == 50 && first == 1);
            enum look_work expected = memchr(reads, (int)command, sizeof(reads)) != NULL ? LOOK_READS
                                      : by_field || memchr(changes, (int)command, sizeof(changes)) != NULL
                                          ? LOOK_CHANGES
                                          : LOOK_LISTS;
            enum look_work work = control_work(command, payload, sizeof(payload));
            EXPECT(work == expected, "command %u with %u works on files: %d", (unsigned)command, (unsigned)first, work);
            EXPECT(!by_field || control_work(command, payload, 0) == LOOK_LISTS, "command %u without a field", (unsigned)command);
        }
    }

    static const char name[] = "PP.SLUS-12345..LOADOUT_TEST";
    start();
    wire_write_u32(add_request(1, 4), CONTROL_PROTOCOL_VERSION);
    add_request(42, 260);
    memcpy(add_request(8, sizeof(name) - 1), name, sizeof(name) - 1);
    add_request(8, 0);
    connect_pc();
    int served = serve();
    EXPECT(served == 0 && answer(3) == 0 && fake.files_begun == 2 && fake.files_ended == 2 && !fake.files_open,
           "a removal between a HELLO and a count: told %d times", fake.files_begun);
    // One may take minutes, so the TV says it while it runs.
    EXPECT(fake.removed == 1 && fake.removed_untold == 0, "told only after the removal");

    // Refused, as nobody greeted, or as OPL's partition changes: nothing is done.
    for (int job = 0; job < 2; job++)
    {
        start();
        fake.job_steps = job ? 100000 : 0;
        script_length = job ? script_length : 0;
        add_request(8, 0);
        connect_pc();
        served = serve();
        EXPECT(served == 0 && answer(job) == (job ? -EBUSY : -EPROTO) && fake.files_begun == 0, "refused (%d): told %d times", job,
               fake.files_begun);
    }
}

// The change of OPL's partition runs: it goes on whatever the PC does, and the PC is answered what it may ask.
static void jobs(void)
{
    for (u32 command = 0; command <= 60; command++)
    {
        EXPECT(control_allowed(command, 0) && control_allowed(command, 1) == (command == 1 || command == 49 || command == 50),
               "command %u during a job", (unsigned)command);
    }

    EXPECT(!control_idle(30999999, 1000000) && control_idle(31000000, 1000000) && !control_idle(5, 5), "the idle rule");

    // A PC that only listens: closed after 30 seconds, and nothing of the commands' is closed or shown, as the job has the disk.
    start();
    fake.job_steps = 100000;
    connect_pc();
    int served = serve();
    EXPECT(served == 0 && !net[PC].open && net_ms >= 30000 && net_ms <= 31000, "a silent PC during a job: %d", served);
    EXPECT(fake.job_ticks >= 2900 && fake.closes == 0 && fake.shows == 0, "a silent PC: %d steps, %d closed, %d shown",
           fake.job_ticks, fake.closes, fake.shows);
    EXPECT(last_status == STATUS_OPL_COPY && fake.connected_told == 0, "the screen doesn't say that OPL's partition changes");
    EXPECT(wire_read_u32(answers + 16) == 3, "HELLO's flags: %u", (unsigned)wire_read_u32(answers + 16));

    // One that asks twice a second stays, and the job goes on between the answers.
    start();
    fake.job_steps = 100000;
    int begun = script_length;
    for (int i = 0; i < 200; i++)
    {
        add_request(49, 0);
    }

    struct net_socket *pc = connect_pc();
    pc->stall_at = begun;
    pc->drip_every = 500;
    pc->drip_bytes = 12;
    served = serve();
    EXPECT(served == 0 && answer(1) == 0 && pc->at == script_length && pc->late <= 50 && fake.job_ticks > 9000,
           "a PC that watches: %d, %d bytes taken, %d ms late, %d steps", served, pc->at, pc->late, fake.job_ticks);

    // A request that takes longer than the silence allowed isn't silence: the 30 seconds begin with its answer.
    start();
    fake.count_takes = 40000;
    add_request(42, 260);
    connect_pc();
    served = serve();
    EXPECT(served == 0 && net_ms >= 70000 && net_ms <= 71000, "silent after a long request: %d", served);

    // Everything else waits, whatever it is, and its payload is taken all the same.
    start();
    fake.job_steps = 100000;
    static const int others[] = {2, 5, 7, 15, 18, 19, 20, 21, 27, 31, 38, 43, 45, 47, 48, 99};
    for (unsigned i = 0; i < sizeof(others) / sizeof(others[0]); i++)
    {
        add_request((u32)others[i], 252);
    }

    add_request(50, 20);
    connect_pc();
    served = serve();
    for (unsigned i = 0; i < sizeof(others) / sizeof(others[0]); i++)
    {
        EXPECT(served == 0 && answer((int)i + 1) == -EBUSY, "command %d during a job: %d", others[i], answer((int)i + 1));
    }

    EXPECT(answer(sizeof(others) / sizeof(others[0]) + 1) == -ESTALE && fake.elf_chunks == 0 && !fake.run_pending,
           "a cancel after them: %d", answer(sizeof(others) / sizeof(others[0]) + 1));

    // A PC that stops in the middle of a request, at every byte: let go within 10 seconds, or 30 between two.
    for (int at = 16; at <= 16 + 32; at++)
    {
        start();
        fake.job_steps = 100000;
        add_request(50, 20);
        connect_pc()->stall_at = at;
        served = serve();
        int between = at == 16 || at == 48;
        EXPECT(served == 0 && net_ms >= (between ? 30000 : 10000) && net_ms <= (between ? 31000 : 10600) && fake.closes == 0,
               "a PC gone after %d bytes during a job: %d", at, served);
    }

    // The restart from the new partition: the connection ends, and only then.
    start();
    fake.job_steps = 100000;
    fake.job_restart_at = 5000;
    connect_pc();
    served = serve();
    EXPECT(served == 0 && fake.job_restarted == 1 && net_ms >= 5000 && net_ms < 5100 && fake.closes == 0, "a restart: %d", served);

    // While that restart waits for the PC, the loop sleeps between two looks, or the network's threads would never run.
    start();
    fake.job_steps = 100000;
    fake.job_waits = 1;
    fake.job_restart_at = 9000;
    connect_pc();
    served = serve();
    EXPECT(served == 0 && fake.job_restarted == 1 && fake.job_ticks <= 9000 / 250 + 2, "a restart that waits: %d looks", fake.job_ticks);

    // The request that begins it: a refusal has its reason; once it runs, the session's end leaves the disk alone.
    start();
    add_request(47, 0);
    add_request(47, 108);
    connect_pc();
    served = serve();
    EXPECT(served == 0 && answer(1) == -ECANCELED && strcmp((const char *)answers + 12 + 40 + 12, "Asks first.") == 0 && answer(2) == 0
               && fake.closes == 0 && fake.job_ticks > 0,
           "a job begun: %d, %d", answer(1), answer(2));

    // The folder with too many files, and a size the disk hasn't room for, have their reasons too, beside statuses of their own.
    static const int refusals[] = {-EOVERFLOW, -EFBIG};
    for (int i = 0; i < 2; i++)
    {
        start();
        fake.job_status = refusals[i];
        add_request(47, 1);
        connect_pc();
        served = serve();
        EXPECT(served == 0 && answer(1) == refusals[i] && strcmp((const char *)answers + 12 + 40 + 12, "Asks first.") == 0,
               "a refusal with its reason: %d", answer(1));
    }

    // One that ends while the PC is there: the commands work again, and the session closes as ever.
    start();
    fake.job_steps = 50;
    begun = script_length;
    add_request(19, 104);
    pc = connect_pc();
    pc->stall_at = begun;
    pc->resume_ms = 2000;
    served = serve();
    EXPECT(served == 0 && answer(1) == 0 && fake.elf_chunks == 1 && fake.closes == 1 && last_status == STATUS_OPL_STOPPED,
           "after a job: %d", answer(1));

    // How it ended stays on the TV once that PC has left, also where it greeted again to stay connected, until the next one greets.
    start();
    fake.job_steps = 50;
    begun = script_length;
    wire_write_u32(add_request(1, 4), CONTROL_PROTOCOL_VERSION);
    pc = connect_pc();
    pc->stall_at = begun;
    pc->resume_ms = 2000;
    EXPECT(serve() == 0 && last_status == STATUS_OPL_STOPPED, "a HELLO after the job: %d on the TV", last_status);
    start();
    fake.end_shown = 1;
    script_length = 0;
    connect_pc();
    EXPECT(serve() == 0 && last_status == STATUS_OPL_STOPPED, "a connection without a HELLO: %d on the TV", last_status);
    start();
    fake.end_shown = 1;
    connect_pc();
    EXPECT(serve() == 0 && last_status == STATUS_READY, "the next PC: %d on the TV", last_status);

    // A speed test: refused with an answer, in memory and to the disk, and a UDP packet is dropped.
    for (int disk = 0; disk <= 1; disk++)
    {
        start();
        fake.job_steps = 100000;
        memset(script, 0, sizeof(script));
        wire_write_u32(script, 0x3154424Cu);
        wire_write_u32(script + 4, disk ? BENCH_FLAG_DISK : 0);
        wire_write_u64(script + 8, 1024);
        last_status = STATUS_OPL_COPY;
        net_open(PC, 16 + 1024)->content = script;
        net[PC].kept = answers;
        net[PC].kept_size = sizeof(answers);
        served = serve_bench();
        EXPECT(served == 0 && !net[PC].open && net[PC].sent == BENCH_TCP_REPLY_BYTES && (int)wire_read_u32(answers + 16) == -EBUSY
                   && fake.ends == 0 && last_status == STATUS_OPL_COPY && net_ms == 0,
               "a speed test (%d) during a job: %d", disk, served);
        start();
        fake.job_steps = 100000;
        net_open(PC, 16)->stall_at = 5;
        served = serve_bench();
        EXPECT(served == 0 && !net[PC].open && net_ms <= 10600 && last_status == STATUS_OPL_COPY, "one that stops: %d", served);
    }

    start();
    fake.job_steps = 100000;
    int taken = udp_bench(9);
    EXPECT(taken == 1000 && net_ms == 0, "a UDP packet during a job: %d bytes", taken);
}

// Leave while a job runs: the session ends between two steps, with the job for main.c to end.
static void leaves_a_job(void)
{
    start();
    fake.job_steps = 100000;
    connect_pc();
    work_begin();
    work_leave();
    EXPECT(serve() == 0 && fake.closes == 0 && fake.job_steps > 0 && net_ms < 1000 && work_exit(5000) == WORK_EXIT_WAIT,
           "leaving a job: %d closed", fake.closes);
}

// There is no way back from Leave, so each case that presses it runs in a process of its own.
static void apart(void (*cases)(void))
{
    fflush(stdout);
    pid_t child = fork();
    if (child == 0)
    {
        failures = 0;
        cases();
        fflush(stdout);
        _exit(failures > 100 ? 100 : failures);
    }

    int status = 0;
    waitpid(child, &status, 0);
    failures += WIFEXITED(status) ? WEXITSTATUS(status) : 1;
}

int main(void)
{
    net_reset();
    control_open();
    control_fd = 1;
    install_open();
    data_fd = 2;
    bench_open();
    bench_fd = 3;
    udp_fd = 4;
    requests();
    commands_before_a_greeting();
    removes_only_the_unfinished();
    works_on_files();
    disk_errors();
    tells_how_to_play();
    games();
    partitions();
    checks();
    benches();
    jobs();
    apart(leaves);
    apart(leaves_a_job);
    apart(leaves_an_update);
    apart(leaves_before_the_restart);
    apart(an_update_fails);
    apart(leaves_a_count);
    apart(leaves_an_unmount);
    apart(leaves_a_bench_in_memory);
    apart(leaves_a_bench_to_the_disk);
    apart(leaves_a_udp_bench);
    printf("session: %d failure(s)\n", failures);
    return failures != 0;
}
