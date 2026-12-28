// Tests of opljob.c built for the PC, over the disk in memory of fake_opl_disk.h: `make -C ps2 test`. What Loadout Bay itself does
// around the job (the setup, the commands' files, the watchdog's time) is played here.

#include "opljob.h"

#include "fake_opl_disk.h"
#include "guard.h"
#include "paths_internal.h"
#include "wire.h"

#include <dirent.h>
#include <sys/wait.h>
#include <unistd.h>

#define PC_ID "tag0123456789abc"

static struct disk disk, before;
static struct guard_setup setup;
static char reason[GUARD_REASON_MAX];

// --- What Loadout Bay's other files do ---

static struct
{
    int no_disk, installing;
    int look_fails, prepare_fails, fits;
    const char *fits_reason;
    u32 asked_mib;
    int looks, closes, rooms, prepares;
    int unmounted_first; // the commands' partition was unmounted before the job's first call on the disk
    int closed_at;       // the disk's calls as the connection's files were closed
    int open_requests; // begun and not ended, for the watchdog
    int timed;         // the ones that were
    int apa_jail, bay_unknown;
    const char *launch; // where this Loadout Bay was started from
    u64 now;            // microseconds
    int slept, leaving, leave_in_sleep;
    int restarts, restart_fails, mounted_then;
    char restarted[80];
} bay;

const char *upgrade_launch_path(void)
{
    return bay.launch != NULL ? bay.launch : "mass:/loadout-bay.elf";
}

int upgrade_restart_from(const char *partition, const char *tag)
{
    bay.restarts++;
    bay.mounted_then = disk.mounted[0] + disk.mounted[1];
    snprintf(bay.restarted, sizeof(bay.restarted), "%s %s", partition, tag != NULL ? tag : "(none)");
    return bay.restart_fails != 0 ? bay.restart_fails : -ENOENT;
}

u64 bench_now_microseconds(void)
{
    return bay.now;
}

// In place of the C library's.
unsigned sleep(unsigned seconds)
{
    bay.slept += (int)seconds;
    bay.leaving |= bay.leave_in_sleep;
    return 0;
}

int work_leaving(void)
{
    return bay.leaving;
}

void work_end(void)
{
}

int SleepThread(void)
{
    _exit(77);
}

int disk_ready(void)
{
    return !bay.no_disk;
}

int install_busy(void)
{
    return bay.installing;
}

void paths_setup_forget(void)
{
    bay.looks = 0;
}

int paths_disk_setup(void)
{
    if (bay.look_fails != 0)
    {
        return bay.look_fails;
    }

    bay.looks++;
    memset(&setup, 0, sizeof(setup));
    const char *uses = opl_uses(&disk);
    setup.opl_unknown = strcmp(uses, "?") == 0;
    snprintf(setup.opl_partition, sizeof(setup.opl_partition), "%s", setup.opl_unknown ? "+OPL" : uses);
    setup.apa_jail = bay.apa_jail;
    setup.bay_unknown = bay.bay_unknown;
    return 0;
}

const struct guard_setup *paths_setup(void)
{
    return &setup;
}

int paths_errno(int status)
{
    return status == -EACCES || status == -ECANCELED ? -EIO : status;
}

void paths_tree_stop(void)
{
}

void files_close(void)
{
    bay.unmounted_first |= disk.calls == 0;
}

void paths_close(void)
{
    bay.closes++;
    bay.closed_at = disk.calls;
    files_close();
}

void disk_show_free(void)
{
    bay.rooms++;
}

void files_show_space(void)
{
    bay.rooms++;
}

int opljob_prepare(void)
{
    bay.prepares += bay.looks;
    return bay.prepare_fails;
}

// As parts_make: the disk's list first, then the size.
int opljob_fits(const char *name, u32 mib, char *why)
{
    bay.asked_mib = name[0] == '+' ? mib : 0;
    for (int i = 0; i < PARTS && bay.fits != -EIO; i++)
    {
        if (disk.parts[i].there && strcasecmp(disk.parts[i].name, name) == 0)
        {
            return -EEXIST;
        }
    }

    snprintf(why, GUARD_REASON_MAX, "%s", bay.fits_reason != NULL ? bay.fits_reason : "");
    return bay.fits;
}

void upgrade_request_begin(void)
{
    bay.open_requests++;
    bay.timed++;
}

void upgrade_request_end(void)
{
    bay.open_requests--;
}

void upgrade_progress(void)
{
}

int files_partition_space(const char *partition, u64 *free_bytes)
{
    (void)partition;
    *free_bytes = 0;
    return 0;
}

const struct oplmove_io *opljob_io(void)
{
    static struct oplmove_io io;
    io = io_of(&disk);
    return &io;
}

u32 wire_read_u32(const u8 *bytes)
{
    return (u32)bytes[0] | (u32)bytes[1] << 8 | (u32)bytes[2] << 16 | (u32)bytes[3] << 24;
}

static u64 read_u64(const u8 *bytes)
{
    return (u64)wire_read_u32(bytes) | (u64)wire_read_u32(bytes + 4) << 32;
}

void wire_write_u32(u8 *bytes, u32 value)
{
    for (int i = 0; i < 4; i++)
    {
        bytes[i] = (u8)(value >> (8 * i));
    }
}

void wire_write_u64(u8 *bytes, u64 value)
{
    wire_write_u32(bytes, (u32)value);
    wire_write_u32(bytes + 4, (u32)(value >> 32));
}

// --- The screen ---

static struct
{
    enum status status;
    char detail[80];
    int permille;
    int told;
} tv;

static void report(enum status status, const char *detail, int permille)
{
    tv.status = status;
    snprintf(tv.detail, sizeof(tv.detail), "%s", detail != NULL ? detail : "");
    if (status >= STATUS_OPL_SWITCHED && status <= STATUS_OPL_REFUSED)
    {
        // A detail would stand in the place of the line that says what to do (ui.c).
        expect_text("this end's own line", tv.detail, "");
    }

    tv.permille = permille;
    tv.told++;
}

// --- The PC ---

static u8 payload[OPLJOB_MOVE_BYTES];
static u8 answer[OPLJOB_STATUS_BYTES];

static int ask_move(u32 flags, u32 mib, const char *to, const char *from, const char *id)
{
    memset(payload, 0, sizeof(payload));
    wire_write_u32(payload, flags);
    wire_write_u32(payload + 4, mib);
    memcpy(payload + 8, to, strlen(to));
    memcpy(payload + 44, from, strlen(from));
    memcpy(payload + 80, "2027-01-04", 10);
    memcpy(payload + 92, id, strlen(id));
    strcpy(reason, "left over");
    return opljob_move(payload, OPLJOB_MOVE_BYTES, reason);
}

static int ask_switch(u32 flags, const char *to, const char *from, const char *id)
{
    memset(payload, 0, sizeof(payload));
    wire_write_u32(payload, flags);
    memcpy(payload + 4, to, strlen(to));
    memcpy(payload + 40, from, strlen(from));
    memcpy(payload + 88, id, strlen(id));
    strcpy(reason, "left over");
    return opljob_switch(payload, OPLJOB_SWITCH_BYTES, reason);
}

static int ask_cancel(u32 what, const char *id)
{
    u8 request[OPLJOB_CANCEL_BYTES] = {0};
    wire_write_u32(request, what);
    memcpy(request + 4, id, strlen(id));
    return opljob_cancel(request, sizeof(request));
}

static u32 field(int at)
{
    return wire_read_u32(answer + at);
}

static int ask_status(void)
{
    u32 length = 0;
    memset(answer, 0xEE, sizeof(answer));
    int status = opljob_status(0, answer, &length);
    expect("the answer's length", length, status == 0 ? OPLJOB_STATUS_BYTES : 0);
    return status;
}

// The last job's state, by its status.
static int job_state(void)
{
    ask_status();
    return (int)field(40);
}

static void fresh(void)
{
    opljob_leave(report); // a job of the case before
    begin_disk(&disk);
    copy_disk(&before, &disk);
    memset(&bay, 0, sizeof(bay));
    memset(&tv, 0, sizeof(tv));
}

static void run_out(void)
{
    for (int i = 0; opljob_running() && i < 100000; i++)
    {
        opljob_tick(report);
        expect("each step's time ends", bay.open_requests, 0);
    }

    expect("it ends", opljob_running(), 0);
    expect("nothing mounted", disk.mounted[0] + disk.mounted[1], 0);
}

// --- The cases ---

static void test_move(void)
{
    fresh();
    expect("not running", opljob_running(), 0);
    expect("begins", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), 0);
    expect_text("no reason", reason, "");
    expect("runs", opljob_running(), 1);
    expect("the commands' files closed first", bay.closes == 1 && bay.unmounted_first, 1);
    expect("the place found with the setup", bay.prepares, 1);
    expect("for the size asked for", bay.asked_mib, 1024);
    int step = 1;
    int bar = 0;
    u64 done = 0;
    int polls = 0;
    int seen = 0;
    while (opljob_running() && polls < 10000)
    {
        expect("status", ask_status(), 0);
        expect("runs", field(0), 1);
        expect("a move", field(4), OPLREC_MOVE);
        expect("steps go on", field(8) >= (u32)step && field(8) <= 5, 1);
        done = field(8) == (u32)step ? done : 0;
        step = (int)field(8);
        seen |= 1 << step;
        expect("a cancel until the switch", field(12), step < 5);
        expect("files", field(20) == 0 || field(20) == 5 || step == 1, 1);
        expect("bytes go on", read_u64(answer + 24) >= done, 1);
        done = read_u64(answer + 24);
        expect("moving", field(40), OPLREC_MOVING);
        expect("the id", memcmp(answer + 56, PC_ID, 16), 0);
        if (tv.permille >= 0)
        {
            expect("the bar goes on", tv.permille >= bar && tv.permille <= 1000, 1);
            bar = tv.permille;
        }

        polls++;
        opljob_tick(report);
    }

    expect("each step was seen", seen, 0x3E);
    expect("the bar came far", bar > 900, 1);
    expect("every step timed", bay.timed, polls);
    expect("done on the screen", tv.status, STATUS_OPL_DONE);
    expect_text("its size", tv.detail, "1 GB");
    expect("the free room shown anew", bay.rooms, 2);
    expect("status", ask_status(), 0);
    expect("over", field(0), 0);
    expect("done", field(40), OPLREC_DONE);
    expect("no cancel", field(12), 0);
    expect_text("OPL uses it", opl_uses(&disk), "+OPL2");
    expect("the old one whole", same(find_part(&disk, "+OPL"), find_part(&before, "+OPL")), 1);

    // How it ended stays on the screen, also once the program that began it has left, until the next one greets.
    tv.told = 0;
    expect("still told", opljob_show(report), 1);
    expect("told", tv.told, 1);
    opljob_end_seen();
    expect("until a PC greets", opljob_show(report), 0);
    expect("told no more", tv.told, 1);
    expect("nothing to tick", (opljob_tick(report), tv.told), 1);
}

static void test_screen(void)
{
    static const struct
    {
        u32 mib;
        const char *size;
    } sizes[] = {{512, "512 MB"}, {1024, "1 GB"}, {2048, "2 GB"}, {4096, "4 GB"}, {8192, "8 GB"}};
    for (int i = 0; i < 5; i++)
    {
        fresh();
        disk.any_size = 1;
        expect("begins", ask_move(1, sizes[i].mib, "+OPL2", "+OPL", PC_ID), 0);
        run_out();
        expect_text("the size", tv.detail, sizes[i].size);
    }

    fresh();
    struct part *old = find_part(&disk, "+OPL");
    put_file(old, "big", 3 * 1048576);
    expect("begins", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), 0);
    int told = 0, most_copied = 0, least_checked = 1000;
    enum status last = STATUS_READY;
    for (int i = 0; opljob_running() && i < 10000; i++)
    {
        tv.told = 0;
        char detail[80];
        strcpy(detail, tv.detail);
        int bar = tv.permille;
        opljob_tick(report);
        told += tv.told;
        expect("told only what changed", i > 0 && tv.told && tv.status == last && tv.permille == bar && strcmp(tv.detail, detail) == 0,
               0);
        // One bar over the copy and its check, with no MB beside it, as those of the copy alone would stand beside another share.
        if (tv.status == STATUS_OPL_COPY || tv.status == STATUS_OPL_CHECK)
        {
            expect_text("the status's own line", tv.detail, "");
            most_copied = tv.status == STATUS_OPL_COPY && tv.permille > most_copied ? tv.permille : most_copied;
            least_checked = tv.status == STATUS_OPL_CHECK && tv.permille < least_checked ? tv.permille : least_checked;
        }

        expect("in this order", tv.status >= last || last == STATUS_READY, 1);
        last = tv.status;
    }

    expect("the copy is half of the bar", most_copied > 400 && most_copied <= 500 && least_checked >= 500 && least_checked < 600, 1);
    expect("told often", told > 10, 1);

    // Files of no bytes at all: no share of nothing.
    fresh();
    empty_part(find_part(&disk, "+OPL"));
    put_file(add_part(&disk, "+OPL"), "empty", 0);
    expect("begins", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), 0);
    run_out();
    expect("done", tv.status, STATUS_OPL_DONE);

    // While it runs, a session's end shows the job, not that Loadout Bay is ready.
    fresh();
    expect("begins", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), 0);
    opljob_end_seen();
    expect("shown", opljob_show(report), 1);
    expect("the first step", tv.status, STATUS_OPL_MAKE);
    expect("stop", ask_cancel(OPLJOB_STOP, ""), 0);
    run_out();
    expect("stopped", tv.status, STATUS_OPL_STOPPED);
    tv.status = STATUS_READY;
    expect("still, once the program that stopped it has left", opljob_show(report) && tv.status == STATUS_OPL_STOPPED, 1);
    expect("and once the network cable was out", opljob_show(report), 1);
    opljob_end_seen();
    expect("until the next one", opljob_show(report), 0);

    fresh();
    disk.fail_call = "write";
    disk.fail_path = OPLMOVE_MARK;
    disk.fail_nth = 1;
    expect("begins", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), 0);
    run_out();
    expect("failed by itself", job_state(), OPLREC_FAILED);
    expect("unchanged", tv.status, STATUS_OPL_UNCHANGED);
    expect("still, once the PC has left", opljob_show(report), 1);

    fresh();
    disk.fail_call = "read";
    disk.fail_path = OPLMOVE_SETTING;
    disk.fail_nth = 4; // the look for a job that was cut, the start's, the stage's, then the read back
    expect("begins", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), 0);
    run_out();
    expect("not known", job_state(), OPLREC_MOVING);
    expect("on the screen", tv.status, STATUS_OPL_UNKNOWN);
}

// A write the disk refused beside OPL's setting: the screen never says that all is well, however the job ended.
static void test_refused_screen(void)
{
    static const int nths[] = {1, 3}; // the setting's text, and the record's after the switch
    for (int i = 0; i < 2; i++)
    {
        snprintf(about, sizeof(about), "a refused write, %d", i);
        fresh();
        disk.fail_call = "write";
        disk.fail_path = i == 0 ? OPLMOVE_SETTING ".part" : OPLMOVE_RECORD ".part";
        disk.fail_nth = nths[i];
        expect("begins", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), 0);
        run_out();
        expect("the state", job_state(), i == 0 ? OPLREC_FAILED : OPLREC_DONE);
        expect("why", field(44), OPLMOVE_WHY_REFUSED);
        expect("on the screen", tv.status, STATUS_OPL_REFUSED);
    }
}

static void refused(const char *what, int got, int expected, const char *words)
{
    snprintf(about, sizeof(about), "%s", what);
    expect("refused", got, expected);
    expect_text("why", reason, words);
    expect("not running", opljob_running(), 0);
    expect("nothing changed", disk.changes, 0);
}

static void test_payloads(void)
{
    fresh();
    u8 good[OPLJOB_MOVE_BYTES];
    ask_move(0, 1024, "+OPL2", "+OPL", PC_ID);
    memcpy(good, payload, sizeof(good));
    for (u32 length = 0; length < OPLJOB_MOVE_BYTES; length++)
    {
        refused("a move cut short", opljob_move(good, length, reason), -EINVAL, "");
    }

    static const struct
    {
        int at;
        u8 byte;
        const char *what;
    } bad[] = {
        {0, 2, "a flag it doesn't know"}, {3, 1, "another"},       {4, 1, "a size between"}, {5, 0, "no size"},
        {5, 1, "256 MB"},                 {5, 0x40, "16 GB"},      {8, 0, "no name"},        {10, ',', "a comma"},
        {14, 'x', "bytes after the name"}, {43, 'x', "no NUL"},    {44, 0, "no old name"},   {80, 'x', "no date"},
        {90, '1', "a date too long"},     {91, 1, "bytes after the date"}, {92, 0, "no id"}, {95, '-', "a dash in the id"},
    };
    for (size_t i = 0; i < sizeof(bad) / sizeof(bad[0]); i++)
    {
        u8 request[OPLJOB_MOVE_BYTES];
        memcpy(request, good, sizeof(request));
        request[0] = 1;
        request[bad[i].at] = bad[i].byte;
        refused(bad[i].what, opljob_move(request, sizeof(request), reason), -EINVAL, "");
    }

    refused("one the guard refuses", ask_move(1, 1024, "PP.X", "+OPL", PC_ID), -EINVAL, "");
    refused("one ending in a dot", ask_move(1, 1024, "+OPL.", "+OPL", PC_ID), -EINVAL, "");
    refused("a switch cut short", opljob_switch(good, OPLJOB_SWITCH_BYTES - 1, reason), -EINVAL, "");
    refused("a switch's flag", ask_switch(2, "+OPL2", "+OPL", PC_ID), -EINVAL, "");
    strcpy(reason, "");
    refused("a cancel cut short", opljob_cancel(good, 19), -EINVAL, "");
    refused("something else to do", ask_cancel(2, PC_ID), -EINVAL, "");
    u32 length = 0;
    refused("a status with a payload", opljob_status(4, answer, &length), -EINVAL, "");
    u8 dateless[OPLJOB_MOVE_BYTES];
    memcpy(dateless, good, sizeof(dateless));
    dateless[0] = 1;
    memset(dateless + 80, 0, 12);
    strcpy(about, "a PC without a date");
    expect("begins", opljob_move(dateless, sizeof(dateless), reason), 0);
    opljob_leave(report);
}

static void test_refusals(void)
{
    static const char unknown[] = "Loadout couldn't read which partition OPL uses, so it leaves OPL's partitions as they are.";
    fresh();
    bay.no_disk = 1;
    refused("no hard disk", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), -ENODEV, "");
    refused("nor for a switch", ask_switch(1, "+OPL2", "+OPL", PC_ID), -ENODEV, "");
    refused("nor a settle", ask_cancel(OPLJOB_SETTLE, PC_ID), -ENODEV, "");
    strcpy(reason, "");
    refused("nor a status", ask_status(), -ENODEV, "");
    fresh();
    bay.installing = 1;
    refused("an install", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), -EBUSY, "");
    refused("nor for a switch", ask_switch(1, "+OPL2", "+OPL", PC_ID), -EBUSY, "");
    refused("nor a settle", ask_cancel(OPLJOB_SETTLE, PC_ID), -EBUSY, "");
    refused("nor a status", ask_status(), -EBUSY, "");
    expect("an install's files are left alone", bay.closes, 0);
    fresh();
    bay.look_fails = -EACCES; // a driver's, which isn't the guard's
    refused("a setup that can't be read", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), -EIO, "");
    fresh();
    bay.prepare_fails = -EIO;
    refused("a disk that can't be measured", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), -EIO, "");
    fresh();
    bay.apa_jail = 1;
    refused("a disk shared with a PC", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), -EACCES, GUARD_JAIL_PARTITIONS_REASON);
    refused("for a switch", ask_switch(1, "+OPL2", "+OPL", PC_ID), -EACCES, GUARD_JAIL_PARTITIONS_REASON);
    fresh();
    put_text(&disk, "__common", OPLMOVE_SETTING, "a=1\n");
    refused("OPL's partition not known", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), -EACCES, unknown);
    refused("for a switch", ask_switch(1, "+OPL2", "+OPL", PC_ID), -EACCES, unknown);
    refused("for a settle", ask_cancel(OPLJOB_SETTLE, PC_ID), -EIO, unknown);
    fresh();
    put_text(&disk, "__common", OPLMOVE_SETTING, "hdd_partition=__common\n");
    refused("OPL in a folder", ask_move(1, 1024, "+OPL2", "__common", PC_ID), -EACCES,
            "OPL keeps its files in a folder of a partition that other programs may share, so Loadout doesn't move them.");
    fresh();
    bay.bay_unknown = 1;
    refused("Loadout Bay's start not known", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), -EACCES,
            "Loadout Bay can't tell which partition it was started from, so Loadout leaves OPL's partitions as they are.");
    fresh();
    refused("another partition than asked about", ask_move(1, 1024, "+OPL2", "+MEDIA", PC_ID), -ESTALE, "");
    refused("without a yes too", ask_move(0, 1024, "+OPL2", "+MEDIA", PC_ID), -ESTALE, "");
    refused("no yes", ask_move(0, 1024, "+OPL2", "+OPL", PC_ID), -ECANCELED,
            "This copies everything OPL has into a new partition, then switches OPL to it.");
    refused("no yes to a switch", ask_switch(0, "+MEDIA", "+OPL", PC_ID), -ECANCELED,
            "This switches OPL to another partition, with the apps, artwork, settings and memory cards that are there.");
    refused("a name that is taken", ask_move(1, 1024, "+MEDIA", "+OPL", PC_ID), -EEXIST, "");
    refused("one OPL never used", ask_switch(1, "+MEDIA", "+OPL", PC_ID), -EACCES,
            "OPL goes back only to a partition it used before, or to one that Loadout finished copying.");
    fresh();
    disk.folder_bytes = 1536;
    put_text(&disk, "__common", "OPL/other.cfg", "x");
    static const char helps[] = "OPL's settings folder, __common/OPL, has no safe room for this change. Deleting files there can help, "
                                "the newest first.";
    static const char stuck[] = "OPL's settings folder, __common/OPL, grew too big to change OPL's partition safely. Deleting files "
                                "there no longer helps.";
    refused("a folder of OPL's settings with too many files", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), -EOVERFLOW, helps);
    struct part *common = find_part(&disk, "__common");
    take_node(common, find_node(common, "OPL/other.cfg"));
    refused("one that stays big without them", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), -EOVERFLOW, stuck);
    put_text(&disk, "__common", OPLMOVE_LOST "2", "x"); // the guard lets nobody delete Loadout's own
    put_text(&disk, "__common", OPLMOVE_RECORD ".bak", "x");
    refused("with files nobody can delete", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), -EOVERFLOW, stuck);
    put(common, "OPL/more", OPLMOVE_FOLDER, NULL, 0);
    refused("with a folder", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), -EOVERFLOW, helps);
    fresh();
    bay.fits = -EINVAL;
    refused("a size the disk can't have", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), -EFBIG,
            "This hard disk can't have a partition of that size.");
    refused("before the question too", ask_move(0, 1024, "+OPL2", "+OPL", PC_ID), -EFBIG,
            "This hard disk can't have a partition of that size.");
    static const int no_place[] = {-ENOSPC, -EFBIG};
    for (int i = 0; i < 2; i++)
    {
        bay.fits = no_place[i];
        refused("no place for it", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), -EFBIG,
                "The hard disk has no free place in one piece for a partition of that size.");
    }

    static const char no_limit[] = "Loadout couldn't read where new partitions are safe on this hard disk, so it makes none.";
    bay.fits_reason = no_limit;
    refused("no place known to be safe", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), -EFBIG, no_limit);
    refused("before the question", ask_move(0, 1024, "+OPL2", "+OPL", PC_ID), -EFBIG, no_limit);
    bay.fits_reason = NULL;
    bay.fits = -EIO;
    refused("a list that can't be read", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), -EIO, "");
    bay.fits = 0;
    refused("a name that is taken in another case", ask_move(1, 1024, "+media", "+OPL", PC_ID), -EEXIST, "");
    refused("before the question too", ask_move(0, 1024, "+media", "+OPL", PC_ID), -EEXIST, "");
    refused("as in the same", ask_move(0, 1024, "+MEDIA", "+OPL", PC_ID), -EEXIST, "");
    fresh();
    disk.fail_call = "listed";
    disk.fail_path = "+OPL2";
    disk.fail_nth = 1;
    disk.fail_status = -EACCES; // the disk's own, never read as the guard's
    refused("an error of the disk's", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), -EACCES, unknown);
}

// The power goes while a move runs, so its half partition is there.
static void cut_a_move(void)
{
    static struct disk half;
    fresh();
    expect("a move", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), 0);
    for (int step = 0; step < 100000 && job_state() == OPLREC_MOVING && field(8) != OPLMOVE_AT_COMPARE; step++)
    {
        opljob_tick(report);
    }

    copy_disk(&half, &disk);
    opljob_leave(report);
    copy_disk(&disk, &half);
    memset(disk.mounted, 0, sizeof(disk.mounted));
    memset(disk.handles, 0, sizeof(disk.handles));
    disk.listing = 0;
    disk.changes = 0;
    expect("half made", find_part(&disk, "+OPL2") != NULL, 1);
}

// Its unfinished partition may hold the only place, or the very name: the settle comes first, not another size or name.
static void test_cut_first(void)
{
    cut_a_move();
    static const int fits[] = {0, -ENOSPC, -EFBIG, -EINVAL};
    for (int i = 0; i < 2 * (int)(sizeof(fits) / sizeof(fits[0])); i++)
    {
        bay.fits = fits[i / 2];
        refused(i % 2 ? "a cut move, asked without the yes" : "a cut move", ask_move((u32)(i % 2 == 0), 1024, "+OPL3", "+OPL", "another"),
                -EBUSY, "");
        refused("for its own name", ask_move((u32)(i % 2 == 0), 1024, "+OPL2", "+OPL", "another"), -EBUSY, "");
    }

    bay.fits = 0;
    expect("the settle", ask_cancel(OPLJOB_SETTLE, PC_ID), 0);
    expect("begins then", ask_move(1, 1024, "+OPL2", "+OPL", "another"), 0);
    run_out();
}

// A move that is done, whose last writes the disk refused where well is 0: only this run knows that for sure.
static void done_job(int well)
{
    fresh();
    expect("begins", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), 0);
    for (int step = 0; step < 100000 && find_node(find_part(&disk, "__common"), OPLMOVE_SETTING ".part") < 0; step++)
    {
        opljob_tick(report);
    }

    disk.fail_call = well ? NULL : "settle_disk";
    disk.fail_nth = 1;
    disk.fail_on = 1;
    run_out();
    disk.fail_call = NULL;
    disk.fail_on = 0;
    disk.moved = 0;
    expect("done", job_state(), OPLREC_DONE);
    expect("its reason", field(44), well ? OPLMOVE_WHY_NONE : OPLMOVE_WHY_REFUSED);
}

// A request that is refused leaves what is known of the last job, for OPL_STATUS and for the settle.
static void test_refused_request(void)
{
    static u8 told[OPLJOB_STATUS_BYTES];
    static const char *const between[] = {"a move from elsewhere", "a move without room", "a move the disk refuses", "a switch"};
    for (int kind = 0; kind < 8; kind++)
    {
        int i = kind % 4;
        int well = kind / 4;
        snprintf(about, sizeof(about), "%s, then %s", well ? "a good move" : "a refused write", between[i]);
        done_job(well);
        memcpy(told, answer, sizeof(told));
        if (i == 1)
        {
            put_text(&disk, "__common", "OPL/other.cfg", "x");
            disk.folder_bytes = 1536;
        }
        else if (i == 2)
        {
            fault_on(&disk, "listed", "+OPL3", 1, FAULT_NOTHING_DONE);
        }

        // The record of the one with a refused write says yet that the job runs: a new move waits for its settle.
        static const int statuses[] = {-ESTALE, -EBUSY, -EBUSY, -EACCES, -ESTALE, -EOVERFLOW, -EIO, -EACCES};
        expect("refused", i == 3 ? ask_switch(1, "+MEDIA", "+OPL2", "another") : ask_move(1, 1024, "+OPL3", i == 0 ? "+OPL" : "+OPL2", "another"),
               statuses[kind]);
        disk.fail_call = NULL;
        disk.folder_bytes = 0;
        ask_status();
        expect("OPL_STATUS as before", memcmp(told, answer, sizeof(told)), 0);
        if (well)
        {
            continue;
        }

        expect("the settle", ask_cancel(OPLJOB_SETTLE, PC_ID), 0);
        expect("done", job_state(), OPLREC_DONE);
        expect("and refused still", field(44), OPLMOVE_WHY_REFUSED);
        expect("with its error", (int)field(48), -EIO);
    }

    // The switch to where OPL is settles first, by what is known: an error at any place loses none of it.
    int refusals = 0;
    int by_record = 0;
    for (int at = 1; at < 1000; at++)
    {
        snprintf(about, sizeof(about), "a refused write, then a switch to where OPL is, whose call %d fails", at);
        done_job(0);
        disk.fail_at = disk.calls + at;
        int status = ask_switch(1, "+OPL2", "+OPL2", "another");
        int hit = disk.calls >= disk.fail_at;
        disk.fail_at = 0;
        disk.moved = 0;
        if (!hit)
        {
            break;
        }

        refusals += status < 0;
        ask_status();
        expect("done", (int)field(40), OPLREC_DONE);
        expect("and refused still", field(44), OPLMOVE_WHY_REFUSED);
        u32 step = field(8);
        status = status == 0 ? 0 : ask_cancel(OPLJOB_SETTLE, PC_ID);
        expect("a settle, unless it was made", status == 0 || status == -ENOENT, 1);
        by_record += status == -ENOENT && step == 0;
        expect("done", job_state(), OPLREC_DONE);
        expect("and in the record", field(44), OPLMOVE_WHY_REFUSED);
    }

    expect("some were refused", refusals > 5, 1);
    expect("some once the settle was made, whose record tells it then", by_record > 0, 1);
}

// Two PCs: what one asks is never done to the other's job.
static void test_cancel(void)
{
    fresh();
    expect("no job to stop", ask_cancel(OPLJOB_STOP, PC_ID), -ENOENT);
    expect("nor any", ask_cancel(OPLJOB_STOP, ""), -ENOENT);
    expect("nothing to settle", ask_cancel(OPLJOB_SETTLE, PC_ID), -ENOENT);

    // A move cut by a power cut: PC A reads "stopped", PC B settles it and begins its own.
    disk.cut = 110;
    expect("A's move", ask_move(1, 1024, "+OPL2", "+OPL", "aaaa"), 0);
    while (opljob_running())
    {
        opljob_tick(report);
    }

    memset(disk.mounted, 0, sizeof(disk.mounted));
    memset(disk.handles, 0, sizeof(disk.handles));
    disk.listing = 0;
    disk.cut = -1;
    expect("half made", find_part(&disk, "+OPL2") != NULL, 1);
    expect("a stop doesn't settle", ask_cancel(OPLJOB_STOP, "aaaa"), -ENOENT);
    expect("still there", find_part(&disk, "+OPL2") != NULL, 1);
    expect("B's id isn't the record's", ask_cancel(OPLJOB_SETTLE, "bbbb"), -ESTALE);
    expect("still there", find_part(&disk, "+OPL2") != NULL, 1);
    bay.rooms = 0;
    expect("the settle", ask_cancel(OPLJOB_SETTLE, "aaaa"), 0);
    expect("gone", find_part(&disk, "+OPL2") == NULL, 1);
    expect("the free room shown anew", bay.rooms, 2);
    expect("told", ask_status(), 0);
    expect("by the record", field(40), OPLREC_CANCELLED);
    expect("removed", field(52), 1);
    expect("its id", memcmp(answer + 56, "aaaa\0\0\0\0\0\0\0\0\0\0\0", 16), 0);
    expect("settled once", ask_cancel(OPLJOB_SETTLE, "aaaa"), -ENOENT);

    expect("B's move", ask_move(1, 1024, "+OPL2", "+OPL", "bbbb"), 0);
    expect("another move meanwhile", ask_move(1, 1024, "+OPL3", "+OPL", "cccc"), -EBUSY);
    expect("a switch meanwhile", ask_switch(1, "+OPL", "+OPL", "cccc"), -EBUSY);
    for (int i = 0; i < 9; i++)
    {
        opljob_tick(report);
    }

    expect("A's settle in it", ask_cancel(OPLJOB_SETTLE, "aaaa"), -EBUSY);
    expect("B's own too", ask_cancel(OPLJOB_SETTLE, "bbbb"), -EBUSY);
    expect("A's stop", ask_cancel(OPLJOB_STOP, "aaaa"), -ESTALE);
    expect("a longer id", ask_cancel(OPLJOB_STOP, "bbbbb"), -ESTALE);
    expect("goes on", opljob_running(), 1);
    run_out();
    expect("done", job_state(), OPLREC_DONE);
    expect("A's settle after it", ask_cancel(OPLJOB_SETTLE, "aaaa"), -ESTALE);
    expect("a late stop", ask_cancel(OPLJOB_STOP, "bbbb"), -ENOENT);
    expect_text("B's end stays", opl_uses(&disk), "+OPL2");

    expect("back", ask_switch(1, "+OPL", "+OPL2", "dddd"), 0);
    expect("no stop of a switch", ask_cancel(OPLJOB_STOP, "dddd"), -EBUSY);
    run_out();
    expect("switched on the screen", tv.status, STATUS_OPL_SWITCHED);
    expect_text("OPL is back", opl_uses(&disk), "+OPL");

    expect("a stop with its id", (ask_move(1, 1024, "+OPL4", "+OPL", "eeee"), ask_cancel(OPLJOB_STOP, "eeee")), 0);
    run_out();
    expect("cancelled", job_state(), OPLREC_CANCELLED);
}

static void test_status(void)
{
    fresh();
    expect("no job, no record", ask_status(), 0);
    expect("nothing", field(0) + field(4) + field(8) + field(40) + field(56), 0);
    put_text(&disk, "__common", OPLMOVE_RECORD, "broken");
    expect("a record that isn't one", ask_status(), -EIO);

    // A failure tells the file, its name escaped as every path is.
    fresh();
    put(find_part(&disk, "+OPL"), "ART/\xE9#", OPLMOVE_OTHER, NULL, 0);
    expect("begins", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), 0);
    run_out();
    expect("told", ask_status(), 0);
    expect("failed", field(40), OPLREC_FAILED);
    expect("why", field(44), OPLMOVE_WHY_CANT_COPY);
    expect("the status", (int)field(48), -EINVAL);
    expect_text("the path", (const char *)answer + 72, "ART/%E9%23");

    // One that is too long escaped is left out.
    fresh();
    char path[120] = "ART/";
    memset(path + 4, 0xE9, 100);
    put(find_part(&disk, "+OPL"), path, OPLMOVE_OTHER, NULL, 0);
    expect("begins", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), 0);
    run_out();
    expect("told", ask_status(), 0);
    expect_text("no half a name", (const char *)answer + 72, "");
}

// Leave, chosen at any step: the job is ended, and the disk is as after a cancel or a move that is done.
static void test_leave(void)
{
    int switched = 0;
    int stopped = 0;
    for (int steps = 0; steps < 60; steps++)
    {
        snprintf(about, sizeof(about), "left after %d steps", steps);
        fresh();
        expect("begins", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), 0);
        for (int i = 0; i < steps && opljob_running(); i++)
        {
            opljob_tick(report);
        }

        int over = !opljob_running();
        opljob_leave(report);
        expect("over", opljob_running(), 0);
        expect("nothing mounted", disk.mounted[0] + disk.mounted[1], 0);
        expect("its time ended", bay.open_requests, 0);
        expect("the old one whole", same(find_part(&disk, "+OPL"), find_part(&before, "+OPL")), 1);
        int uses = strcmp(opl_uses(&disk), "+OPL2") == 0;
        expect("the new one only where OPL uses it", find_part(&disk, "+OPL2") != NULL, uses);
        switched += uses && !over;
        stopped += !uses;
        if (over)
        {
            break;
        }
    }

    expect("both ways", switched >= 2 && stopped > 10, 1);
    int calls = disk.calls;
    opljob_leave(report);
    expect("without a job nothing", disk.calls, calls);
}

#define IN_OLD "hdd0:+OPL:pfs0:APPS/Loadout-Bay/loadout-bay.elf"

// A move by a Loadout Bay started from the old partition, to its last step. watched: a PC asks for the status until then.
static void move_to_restart(const char *launch)
{
    fresh();
    bay.launch = launch;
    expect("begins", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), 0);
    for (int i = 0; i < 100000 && strcmp(opl_uses(&disk), "+OPL2") != 0; i++)
    {
        opljob_tick(report);
    }

    opljob_tick(report);
}

// The job's steps, but not its restart.
static void run_steps(void)
{
    for (int i = 0; i < 100000 && opljob_running() && tv.status != STATUS_OPL_RESTART; i++)
    {
        opljob_tick(report);
    }
}

static void test_restart(void)
{
    // With a PC that watches: not before it was told, then with its tag.
    move_to_restart(IN_OLD);
    expect("still a job", opljob_running(), 1);
    expect("on the screen", tv.status, STATUS_OPL_RESTART);
    expect("not before the PC knows", opljob_restart_due(), 0);
    int calls = disk.calls;
    opljob_tick(report);
    expect("nothing more to do", disk.calls, calls);
    expect("nor to show", bay.rooms, 2);
    opljob_restart(report);
    expect("not yet", bay.restarts, 0);
    expect("the status", ask_status(), 0);
    expect("runs", field(0), 1);
    expect("step 6", field(8), 6);
    expect("no cancel", field(12), 0);
    expect("done", field(40), OPLREC_DONE);
    expect("too late to stop", ask_cancel(OPLJOB_STOP, PC_ID), -EBUSY);
    expect("nor to settle", ask_cancel(OPLJOB_SETTLE, PC_ID), -EBUSY);
    expect("nor for another", ask_move(1, 1024, "+OPL3", "+OPL2", "x"), -EBUSY);
    expect("shown when a session ends", opljob_show(report) && tv.status == STATUS_OPL_RESTART, 1);
    expect("due now", opljob_restart_due(), 1);
    opljob_restart(report);
    expect_text("from the new one, with the tag", bay.restarted, "+OPL2 " PC_ID);
    expect("nothing mounted", bay.mounted_then, 0);
    expect("a second for the last answer", bay.slept, 1);
    // It came back: the file can't be started. The job is done all the same.
    expect("over", opljob_running(), 0);
    expect("done on the screen", tv.status, STATUS_OPL_DONE);
    expect("once", (opljob_restart(report), bay.restarts), 1);
    expect("told", ask_status(), 0);
    expect("not running", field(0), 0);
    expect("done", field(40), OPLREC_DONE);

    // One that asked before the end hasn't been told yet, however long the job took, and whenever it began.
    move_to_restart(NULL);
    bay.launch = IN_OLD;
    bay.now = 50000000;
    expect("back", ask_switch(1, "+OPL", "+OPL2", "back"), 0);
    bay.launch = "hdd0:+OPL2:pfs:/APPS/Loadout-Bay/loadout-bay.elf";
    run_steps();
    expect("the one that began it watches", opljob_restart_due(), 0);
    move_to_restart(NULL);
    expect("on", ask_move(1, 1024, "+OPL3", "+OPL2", "on"), 0);
    bay.launch = IN_OLD;
    bay.now = 30000000;
    ask_status();
    bay.now = 35000000;
    run_steps();
    expect("in step 6", opljob_running(), 1);
    expect("not told", opljob_restart_due(), 0);

    // A PC that asks no more: 10 seconds after its last word, without a tag.
    move_to_restart(IN_OLD);
    bay.now = 9999999;
    expect("it may still ask", opljob_restart_due(), 0);
    bay.now = 10000000;
    expect("no more", opljob_restart_due(), 1);
    opljob_restart(report);
    expect_text("nobody waits for a tag", bay.restarted, "+OPL2 (none)");

    // Leave in that second goes to the menu, as the screen said.
    move_to_restart(IN_OLD);
    ask_status();
    bay.leave_in_sleep = 1;
    opljob_restart(report);
    expect("not started", bay.restarts, 0);
    expect("over", opljob_running(), 0);
    move_to_restart(IN_OLD);
    opljob_leave(report);
    expect("left before it", bay.restarts + opljob_running() + opljob_restart_due(), 0);

    // Started from anywhere else it stays.
    static const char *const elsewhere[] = {"mass:/loadout-bay.elf", "mc0:/APPS/loadout-bay.elf", "hdd0:__common:pfs:/loadout-bay.elf",
                                            "hdd0:+opl:pfs0:APPS/Loadout-Bay/loadout-bay.elf", "hdd0:+opl:pfs:/APPS/x.elf",
                                            "hdd0:+OPL2:pfs:/APPS/Loadout-Bay/loadout-bay.elf", "", "host:x.elf"};
    for (size_t i = 0; i < sizeof(elsewhere) / sizeof(elsewhere[0]); i++)
    {
        move_to_restart(elsewhere[i]);
        snprintf(about, sizeof(about), "started from %s", elsewhere[i]);
        expect("over", opljob_running() + opljob_restart_due(), 0);
        expect("done on the screen", tv.status, STATUS_OPL_DONE);
    }

    // The older of two that OPL left, by a switch to where OPL is: the restart alone.
    strcpy(about, "two moves behind");
    move_to_restart(NULL);
    expect("on to +OPL3", ask_move(1, 1024, "+OPL3", "+OPL2", "second"), 0);
    run_out();
    bay.launch = "hdd0:+OPL:pfs:/APPS/Loadout-Bay/loadout-bay.elf";
    int changes = disk.changes;
    expect("finish", ask_switch(1, "+OPL3", "+OPL3", "third"), 0);
    expect("a job to its end", opljob_running(), 1);
    expect("nothing changed", disk.changes, changes);
    expect("no restart under its answer", opljob_restart_due(), 0);
    ask_status();
    expect("step 6", field(8), 6);
    opljob_restart(report);
    expect_text("from where OPL is", bay.restarted, "+OPL3 third");
    // From where OPL is, there is nothing to do.
    bay.launch = "hdd0:+OPL3:pfs:/APPS/Loadout-Bay/loadout-bay.elf";
    expect("finish again", ask_switch(1, "+OPL3", "+OPL3", "fourth"), 0);
    expect("over with its answer", opljob_running(), 0);

    // Nor does a move that is stopped, though Loadout Bay runs from a partition that OPL left before.
    strcpy(about, "stopped, two moves behind");
    move_to_restart(NULL);
    bay.launch = IN_OLD;
    expect("on to +OPL3", ask_move(1, 1024, "+OPL3", "+OPL2", "second"), 0);
    opljob_tick(report);
    expect("stop", ask_cancel(OPLJOB_STOP, ""), 0);
    run_out();
    expect("stays", opljob_restart_due() + bay.restarts, 0);

    // A move that is stopped, or fails, restarts nothing.
    strcpy(about, "a move that is stopped");
    fresh();
    bay.launch = IN_OLD;
    expect("begins", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), 0);
    opljob_tick(report);
    expect("stop", ask_cancel(OPLJOB_STOP, ""), 0);
    run_out();
    expect("stays", opljob_restart_due() + bay.restarts, 0);
}

// The start after the reset fails too: no driver is left, and the screen says to start Loadout Bay again.
static void test_restart_lost(void)
{
    move_to_restart(IN_OLD);
    ask_status();
    bay.restart_fails = 1;
    fflush(stdout);
    pid_t child = fork();
    if (child == 0)
    {
        opljob_restart(report);
        _exit(1);
    }

    int status = 0;
    waitpid(child, &status, 0);
    expect("it stops there", WIFEXITED(status) ? WEXITSTATUS(status) : -1, 77);
}

// A refused write in the switch itself, made all the same: only this copy knows of it, so it stays, and every way to end the job
// on the disk keeps the warning.
static void test_refused_kept(void)
{
    for (int i = 0; i < 2; i++)
    {
        snprintf(about, sizeof(about), "a refused flush, then %s", i ? "the switch to where OPL is" : "the settle");
        fresh();
        bay.launch = IN_OLD;
        expect("begins", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), 0);
        for (int step = 0; step < 100000 && find_node(find_part(&disk, "__common"), OPLMOVE_SETTING ".part") < 0; step++)
        {
            opljob_tick(report);
        }

        disk.fail_call = "settle_disk";
        disk.fail_nth = 1;
        disk.fail_on = 1;
        run_out();
        expect("done", job_state(), OPLREC_DONE);
        expect("refused", field(44), OPLMOVE_WHY_REFUSED);
        expect("no restart", bay.restarts + opljob_restart_due(), 0);
        expect("on the screen", tv.status, STATUS_OPL_REFUSED);
        disk.fail_call = NULL;
        disk.fail_on = 0;
        disk.moved = 0;
        bay.launch = NULL;
        expect("settled", i ? ask_switch(1, "+OPL2", "+OPL2", "finish") : ask_cancel(OPLJOB_SETTLE, PC_ID), 0);
        expect("done", job_state(), OPLREC_DONE);
        expect("still refused", field(44), OPLMOVE_WHY_REFUSED);
        expect("with its error", (int)field(48), -EIO);
        struct oplrec record;
        char uses[OPLREC_NAME_BYTES];
        struct oplmove_io io = io_of(&disk);
        expect("and in the record", oplmove_look(&io, &record, uses) == 1 && record.why == OPLMOVE_WHY_REFUSED
                                        && record.state == OPLREC_DONE, 1);
    }

    // Another job's id knows nothing of it.
    strcpy(about, "a job that went well");
    fresh();
    expect("begins", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), 0);
    run_out();
    expect("finish", ask_switch(1, "+OPL2", "+OPL2", "finish"), 0);
    expect("no reason", (job_state(), field(44)), OPLMOVE_WHY_NONE);
}

// What the loops may wait for the network: nothing while a step is to be made, but for a rest now and then.
static void test_waits(void)
{
    fresh();
    bay.now = 1000000;
    expect("no job", opljob_wait_ms(250), 250);
    expect("begins", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), 0);
    expect("a step to make", opljob_wait_ms(250), 0);
    bay.now += OPLJOB_REST_MICROSECONDS - 1;
    expect("and another", opljob_wait_ms(250), 0);
    bay.now += 1;
    expect("a rest, which lwIP takes as one only from 2 ms on", opljob_wait_ms(250), 2);
    expect("then on", opljob_wait_ms(100), 0);
    int rests = 0;
    for (int i = 0; i < 1000; i++)
    {
        bay.now += 10000; // steps of 10 ms, none of which sleeps
        rests += opljob_wait_ms(250);
    }

    expect("20 a second", rests, 2 * 200);
    move_to_restart(IN_OLD);
    expect("the restart to come", opljob_running(), 1);
    expect("has no step: the network's threads must run", opljob_wait_ms(250), 250);
    expect("in either loop", opljob_wait_ms(100), 100);
}

// main.c's own loop isn't built here, so its text is looked at: it waits once, and as long as opljob_wait_ms says.
static void test_main_waits(void)
{
    static char text[200000];
    FILE *source = fopen("src/main.c", "rb");
    expect("main.c", source != NULL, 1);
    if (source == NULL)
    {
        return;
    }

    text[fread(text, 1, sizeof(text) - 1, source)] = '\0';
    fclose(source);
    const char *wait = strstr(text, "struct timeval wait = {0, opljob_wait_ms(100) * 1000};");
    const char *select = strstr(text, "lwip_select(");
    expect("one wait", select != NULL && strstr(select + 1, "lwip_select(") == NULL, 1);
    expect("by the job's rule", wait != NULL && select != NULL && wait < select && select - wait < 120, 1);
    expect("and no other", select != NULL && strncmp(select, "lwip_select(highest + 1, &readable, NULL, NULL, &wait);", 55) == 0, 1);
}

// The copy started from the new partition: how it ended is on the screen until a PC greets.
static void test_last(void)
{
    fresh();
    expect("no record", opljob_show_last(report), 0);
    move_to_restart(NULL);
    tv.told = 0;
    memset(tv.detail, 0, sizeof(tv.detail));
    opljob_end_seen();
    expect("as at a start", opljob_show(report), 0);
    expect("shown", opljob_show_last(report), 1);
    expect("done", tv.status, STATUS_OPL_DONE);
    expect_text("its size", tv.detail, "1 GB");
    expect("still, after somebody who doesn't greet", opljob_show(report), 1);
    opljob_end_seen();
    expect("until a PC greets", opljob_show(report), 0);
    bay.no_disk = 1;
    expect("no disk", opljob_show_last(report), 0);
    bay.no_disk = 0;
    expect("no job", opljob_running(), 0);
    expect("a move that is stopped", ask_move(1, 1024, "+OPL3", "+OPL2", "x"), 0);
    for (int i = 0; i < 6; i++)
    {
        opljob_tick(report);
    }

    ask_cancel(OPLJOB_STOP, "");
    run_out();
    expect("says nothing", opljob_show_last(report), 0);
}

static void test_info(void)
{
    struct oplrec record;
    memset(&record, 0, sizeof(record));
    strcpy(record.id, "0123456789abcdef");
    record.job = OPLREC_MOVE;
    strcpy(record.from, "+OPL");
    strcpy(record.to, "+OPL2");
    record.mib = 1024;
    strcpy(record.date, "2027-01-04");
    record.state = OPLREC_DONE;
    oplrec_add_left(&record, "+OPL0", "");
    oplrec_add_left(&record, "+OPL", "2027-01-04");
    static const struct oplrec_at at[] = {{"+OPL", 0x40000, 0x80000}, {"+OPL2", 0x80000, 4000000000u}};
    char text[OPLREC_INFO_BYTES];
    int bytes = oplrec_info(&record, "+OPL2", at, 2, text, sizeof(text));
    expect("the bytes", bytes, (int)strlen(text));
    expect_text("after a move", text,
                "opl_move=ended|move|+OPL|+OPL2|1024|2027-01-04|done|0|0|0|0123456789abcdef\nopl_left=+OPL|2027-01-04\n"
                "opl_left=+OPL0|\nopl_at=+OPL|262144|524288\nopl_at=+OPL2|524288|4000000000\n");
    oplrec_info(&record, "+OPL", at, 0, text, sizeof(text));
    expect_text("elsewhere", text,
                "opl_move=elsewhere|move|+OPL|+OPL2|1024|2027-01-04|done|0|0|0|0123456789abcdef\nopl_whole=+OPL2\n"
                "opl_left=+OPL|2027-01-04\nopl_left=+OPL0|\n");
    oplrec_info(&record, NULL, at, 2, text, sizeof(text));
    expect_text("not known", text, "opl_move=unread\n");
    oplrec_info(NULL, NULL, at, 2, text, sizeof(text));
    expect_text("nor a record", text, "opl_move=unread\n");
    oplrec_info(NULL, "+OPL", at, 1, text, sizeof(text));
    expect_text("no record", text, "opl_move=none\nopl_at=+OPL|262144|524288\n");
    record.state = OPLREC_FAILED;
    record.why = OPLMOVE_WHY_ROOM;
    record.status = -ENOSPC;
    record.removed = 1;
    record.job = OPLREC_SWITCH;
    record.left_count = 0;
    record.date[0] = '\0';
    oplrec_info(&record, "+OPL", at, 0, text, sizeof(text));
    char expected[200];
    snprintf(expected, sizeof(expected), "opl_move=ended|switch|+OPL|+OPL2|1024||failed|6|%d|1|0123456789abcdef\n", -ENOSPC);
    expect_text("a failure", text, expected);

    // The longest fits.
    struct oplrec_at far[9];
    record.status = -2147483647 - 1;
    record.why = 99;
    strcpy(record.date, "2027-01-04");
    memset(record.from, 'a', 32);
    memset(record.to, 'b', 32);
    for (int i = 0; i < 9; i++)
    {
        memset(far[i].name, 'c' + i, 32);
        far[i].name[32] = '\0';
        far[i].first = far[i].end = 0xFFFFFFFFu;
        oplrec_add_left(&record, far[i].name, "2027-01-04");
    }

    int longest = oplrec_info(&record, "+X", far, 9, text, sizeof(text));
    expect("the longest", longest > 900, 1);
    for (int size = 0; size <= longest; size++)
    {
        expect("no room", oplrec_info(&record, "+X", far, 9, text, (size_t)size), -ENOSPC);
    }
}

static void test_forget(void)
{
    fresh();
    struct oplmove_io io = io_of(&disk);
    expect("no record", oplmove_forget(&io, "+OPL"), 0);
    expect("no change", disk.changes, 0);
    expect("a move", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), 0);
    run_out();
    disk.changes = 0;
    expect("one that isn't there", oplmove_forget(&io, "+opl"), 0);
    expect("no change", disk.changes, 0);
    disk.fail_call = "write";
    disk.fail_path = OPLMOVE_RECORD ".part";
    disk.fail_nth = 1;
    expect("a record that can't be written", oplmove_forget(&io, "+OPL"), -EIO);
    disk.fail_call = NULL;
    struct oplrec record;
    char uses[OPLREC_NAME_BYTES];
    expect("is as it was", oplmove_look(&io, &record, uses) == 1 && record.left_count == 1, 1);
    expect("taken out", oplmove_forget(&io, "+OPL"), 1);
    expect("written", oplmove_look(&io, &record, uses) == 1 && record.left_count == 0, 1);
    expect("the rest stays", record.state == OPLREC_DONE && strcmp(record.from, "+OPL") == 0, 1);
    expect("nothing mounted", disk.mounted[0], 0);
}

// OPL_SWITCH with the choice's flag: only while the setting is lost, never as a job, with its own reasons.
static void test_choice(void)
{
    fresh();
    expect("a move", ask_move(1, 1024, "+OPL2", "+OPL", PC_ID), 0);
    run_out();
    expect("not lost", ask_switch(3, "+OPL", "+OPL", "x"), -ESTALE);
    expect_text("no reason", reason, "");
    put_text(&disk, "__common", OPLMOVE_SETTING, "id=x");
    disk.changes = 0;
    expect("two names", ask_switch(3, "+OPL2", "+OPL", "x"), -EINVAL);
    expect("another flag", ask_switch(7, "+OPL2", "+OPL2", "x"), -EINVAL);
    expect("a move with it", ask_move(3, 1024, "+OPL3", "+OPL2", "x"), -EINVAL);
    expect("as before without it", ask_switch(1, "+OPL2", "+OPL2", "x"), -EACCES);
    expect("no yes", ask_switch(2, "+OPL2", "+OPL2", "x"), -ECANCELED);
    expect_text("asks", reason, "OPL's setting is lost, so OPL can't find its files. Loadout writes it anew, and OPL then uses this partition.");
    expect("no files of OPL's", ask_switch(3, "+MEDIA", "+MEDIA", "x"), -ENOENT);
    bay.apa_jail = 1;
    expect("an APA-Jail disk", ask_switch(3, "+OPL2", "+OPL2", "x"), -EACCES);
    bay.apa_jail = 0;
    bay.installing = 1;
    expect("an install", ask_switch(3, "+OPL2", "+OPL2", "x"), -EBUSY);
    bay.installing = 0;
    disk.fail_call = "read";
    disk.fail_path = OPLMOVE_SETTING;
    disk.fail_nth = 1;
    disk.fail_on = 1;
    expect("one that can't be read", ask_switch(3, "+OPL2", "+OPL2", "x"), -EACCES);
    expect_text("says so", reason, "Loadout couldn't read which partition OPL uses, so it leaves OPL's partitions as they are.");
    disk.fail_call = NULL;
    disk.fail_on = 0;
    expect("nothing changed", disk.changes, 0);
    int rooms = bay.rooms;
    expect("chosen", ask_switch(3, "+OPL2", "+OPL2", "x"), 0);
    expect_text("OPL uses it", opl_uses(&disk), "+OPL2");
    expect("the screen's room", bay.rooms > rooms, 1);
    expect("no job", opljob_running() + bay.restarts, 0);
    expect("the last job's end", job_state(), OPLREC_DONE);

    strcpy(about, "the half partition of a move");
    expect("a move", ask_move(1, 1024, "+OPL3", "+OPL2", "y"), 0);
    for (int step = 0; step < 100000 && job_state() == OPLREC_MOVING && field(8) != OPLMOVE_AT_COMPARE; step++)
    {
        opljob_tick(report);
    }

    static struct disk half;
    copy_disk(&half, &disk);
    opljob_leave(report);
    copy_disk(&disk, &half);
    memset(disk.mounted, 0, sizeof(disk.mounted));
    memset(disk.handles, 0, sizeof(disk.handles));
    disk.listing = 0;
    put_text(&disk, "__common", OPLMOVE_SETTING, "id=x");
    expect("not that one", ask_switch(3, "+OPL3", "+OPL3", "x"), -EACCES);
    expect_text("why", reason, "Loadout didn't finish copying OPL's files to this partition, so choose the one OPL used before.");
    expect("the old one", ask_switch(3, "+OPL2", "+OPL2", "x"), 0);
    expect("its end is the record's", job_state() == OPLREC_CANCELLED && field(44) == OPLMOVE_WHY_UNSURE, 1);
}

static int calls_before;

static void before_a_request(void)
{
    bay.closes = 0;
    calls_before = disk.calls;
}

static void expect_closed(const char *what, int status)
{
    expect(what, status, 0);
    expect("the connection's files closed once", bay.closes, 1);
    expect("before anything is read or changed", bay.closed_at, calls_before);
}

// What files.c keeps for a connection, the partition that takes no file, must be asked anew after a settle, a switch and a choice
// as after a move (test_move).
static void test_closed_first(void)
{
    cut_a_move();
    before_a_request();
    expect_closed("the settle", ask_cancel(OPLJOB_SETTLE, PC_ID));
    expect("a move", ask_move(1, 1024, "+OPL2", "+OPL", "x"), 0);
    run_out();
    before_a_request();
    expect_closed("a switch", ask_switch(1, "+OPL", "+OPL2", "y"));
    run_out();
    put_text(&disk, "__common", OPLMOVE_SETTING, "id=x");
    before_a_request();
    expect_closed("a choice", ask_switch(3, "+OPL2", "+OPL2", "z"));
}

// A partition of OPL's is made in one piece and never given another: only an install adds pieces, to a game it makes.
static void test_no_pieces(void)
{
    DIR *folder = opendir("src");
    struct dirent *file;
    int looked = 0;
    while (folder != NULL && (file = readdir(folder)) != NULL)
    {
        char path[300];
        static char text[400000];
        snprintf(path, sizeof(path), "src/%s", file->d_name);
        FILE *source = strstr(file->d_name, ".c") != NULL && strcmp(file->d_name, "font_data.c") != 0 ? fopen(path, "rb") : NULL;
        if (source == NULL)
        {
            continue;
        }

        text[fread(text, 1, sizeof(text) - 1, source)] = '\0';
        fclose(source);
        looked++;
        snprintf(about, sizeof(about), "%s", path);
        expect("adds a piece", strstr(text, "HIOCADDSUB") != NULL, strcmp(file->d_name, "install.c") == 0);
    }

    closedir(folder);
    expect("all files looked at", looked > 25, 1);
}

// Each test in a process of its own, as the job is one for the whole program.
static void test(const char *name, void (*run_test)(void))
{
    fflush(stdout);
    pid_t child = fork();
    if (child == 0)
    {
        failures = 0;
        snprintf(about, sizeof(about), "%s", name);
        run_test();
        fflush(stdout);
        _exit(failures != 0 || disk.violations != 0);
    }

    int status = -1;
    if (child < 0 || waitpid(child, &status, 0) != child || status != 0)
    {
        printf("FAIL %s%s\n", name, WIFSIGNALED(status) ? ": it crashed" : "");
        failures++;
    }
}

int main(void)
{
    test("a move", test_move);
    test("the screen", test_screen);
    test("a refused write", test_refused_screen);
    test("payloads", test_payloads);
    test("refusals", test_refusals);
    test("a cut move first", test_cut_first);
    test("a refused request", test_refused_request);
    test("a cancel", test_cancel);
    test("the status", test_status);
    test("leaving", test_leave);
    test("a restart", test_restart);
    test("a restart that is lost", test_restart_lost);
    test("a refused write kept", test_refused_kept);
    test("the waits", test_waits);
    test("main.c's waits", test_main_waits);
    test("the last job", test_last);
    test("CONSOLE_INFO", test_info);
    test("one forgotten", test_forget);
    test("a choice", test_choice);
    test("the connection's files first", test_closed_first);
    test("no pieces", test_no_pieces);
    printf("opljob: %d failure(s)\n", failures);
    return failures != 0;
}
