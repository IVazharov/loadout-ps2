// Tests of oplmove.c built for the PC, over a disk in memory that counts every call: `make -C ps2 test`.

#include "fake_opl_disk.h"

#include <sys/wait.h>
#include <unistd.h>

static void expect_let_go(const struct disk *disk)
{
    int open = disk->listing;
    for (int i = 0; i < HANDLES; i++)
    {
        open += disk->handles[i].open;
    }

    if (disk->cut < 0)
    {
        expect("nothing left mounted", disk->mounted[0] + disk->mounted[1], 0);
        expect("nothing left open", open, 0);
        expect("the commands' setup forgotten", disk->stale, 0);
    }
}

static struct oplmove job; // as Loadout Bay has it: too big for its stack

#define STEP_WHILE(waiting)                                  \
    for (int left = 100000; (waiting); left--)               \
    {                                                        \
        if (left == 0 || (!oplmove_step(&job) && (waiting))) \
        {                                                    \
            fail("the job never came there");                \
            break;                                           \
        }                                                    \
    }

// Runs the job that was begun to its end; the steps it took.
static int run(struct disk *disk)
{
    int steps = 0;
    int more;
    do
    {
        disk->bytes_read[0] = disk->bytes_read[1] = disk->bytes_written = 0;
        disk->nexts = 0;
        more = oplmove_step(&job);
        steps++;
        // An error ends the job in the same step, with the small files of __common.
        if (disk->bytes_read[0] > OPLMOVE_CHUNK + 4096 || disk->bytes_read[1] > OPLMOVE_CHUNK
            || disk->bytes_written > OPLMOVE_CHUNK + 4096 || disk->nexts > OPLMOVE_LIST_STEP)
        {
            violation(disk, "a step too long");
        }

        if (job.files_done > job.files || job.bytes_done > job.bytes || job.at < OPLMOVE_AT_LIST || job.at > OPLMOVE_AT_SWITCH)
        {
            violation(disk, "a progress that can't be");
        }
    } while (more && steps < 200000);
    expect("the job ends", more, 0);
    expect("and says so", job.running, 0);
    expect("and stays over", oplmove_step(&job), 0);
    expect_let_go(disk);
    return steps;
}

static int begin_move(struct disk *disk, const char *id, const char *from, const char *to)
{
    struct oplmove_io io = io_of(disk);
    struct oplrec record = job_of(id, from, to);
    return oplmove_start(&job, &io, &record);
}

static int begin_switch(struct disk *disk, const char *id, const char *from, const char *to)
{
    struct oplmove_io io = io_of(disk);
    struct oplrec record = job_of(id, from, to);
    return oplmove_switch(&job, &io, &record);
}

static void move_all(struct disk *disk, const char *id, const char *from, const char *to)
{
    int status = begin_move(disk, id, from, to);
    expect("the move begins", status, 0);
    if (status == 0)
    {
        run(disk);
        expect("the move is done", job.record.state, OPLREC_DONE);
        expect("with no reason", job.record.why, OPLMOVE_WHY_NONE);
    }

    expect_text("OPL uses it", opl_uses(disk), to);
}

// The disk's record, and the judge of it.
static enum oplrec_now now_of(struct disk *disk, struct oplrec *record, const char **whole)
{
    static char uses[OPLREC_NAME_BYTES];
    struct oplmove_io io = io_of(disk);
    int look = oplmove_look(&io, record, uses);
    expect_let_go(disk);
    return oplrec_judge(look == 1 ? record : NULL, look < 0 ? NULL : uses, whole);
}

static void power_on(struct disk *disk, int lost)
{
    for (int i = 0; i < PARTS; i++)
    {
        for (int j = 0; j < disk->parts[i].count; j++)
        {
            struct node *node = &disk->parts[i].nodes[j];
            if (node->dirty && lost)
            {
                memset(node->data, 0, node->size);
            }

            node->dirty = 0; // what is on the disk now is all there is
        }
    }

    memset(disk->mounted, 0, sizeof(disk->mounted));
    memset(disk->handles, 0, sizeof(disk->handles));
    disk->listing = 0;
    disk->moved = 0;
    disk->cut = -1;
    disk->fail_at = 0;
    disk->fail_call = NULL;
    disk->fault = FAULT_NOTHING_DONE;
    disk->make_leaves = 0;
    disk->make_fails = 0;
}

// The one rule: OPL finds a whole partition, and the old one is as it was.
static void expect_whole(struct disk *disk, const struct disk *before, const char *from)
{
    const char *uses = opl_uses(disk);
    struct part *old = find_part(disk, from);
    const struct part *was = find_part((struct disk *)before, from);
    if (old == NULL || !same(old, was))
    {
        fail("the old partition isn't as it was");
    }

    struct part *used = find_part(disk, uses);
    if (used == NULL || !same(used, was))
    {
        fail("OPL has no whole partition");
    }
}

static int has(struct disk *disk, const char *part, const char *path)
{
    struct part *found = find_part(disk, part);
    return found != NULL && find_node(found, path) >= 0;
}

static struct disk disk, before;

// --- The whole move ---

static void test_whole_move(void)
{
    strcpy(about, "a whole move");
    begin_disk(&disk);
    struct part *old = find_part(&disk, "+OPL");
    static const u32 sizes[] = {0, 1, OPLMOVE_CHUNK, OPLMOVE_CHUNK + 1, 8 * 1024 * 1024, 5000};
    char path[OPLMOVE_PATH_BYTES] = "deep";
    for (int i = 0; i < 6; i++)
    {
        put(old, path, OPLMOVE_FOLDER, NULL, 0);
        char file[OPLMOVE_PATH_BYTES + 10];
        snprintf(file, sizeof(file), "%s/f%d", path, i);
        put_file(old, file, sizes[i]);
        strcat(path, "/in");
    }

    put(old, "nothing in it", OPLMOVE_FOLDER, NULL, 0);
    put_file(old, "ART/odd \xE9\x01#,;:*?.png", 33);
    put_file(old, "VMC/card.bin.part", 44);
    put_file(old, "VMC/card.bin.bak", 45);
    put_file(old, "ART/" OPLMOVE_MARK, 5); // only the one at the root is a mark
    char longest[OPLMOVE_PATH_BYTES] = "ART/";
    memset(longest + 4, 'n', 251);
    put_file(old, longest, 9);
    for (int i = 0; i < 44; i++)
    {
        char file[40];
        snprintf(file, sizeof(file), "%s/game%02d.x", i % 2 ? "ART" : "VMC", i);
        put_file(old, file, (u32)i * 777);
    }

    put_text(&disk, "+OPL", OPLMOVE_MARK, ID2); // of an earlier move
    copy_disk(&before, &disk);
    move_all(&disk, ID, "+OPL", "+OPL2");
    expect_whole(&disk, &before, "+OPL");
    const struct part *made = find_part(&disk, "+OPL2");
    int mark = find_node(made, OPLMOVE_MARK);
    expect("its mark", mark >= 0 && made->nodes[mark].size == 16 && memcmp(made->nodes[mark].data, ID, 16) == 0, 1);
    expect("the cards first", disk.cards_written > 20 && disk.written_before_cards == 0, 1);
    for (int i = 0; i < made->count; i++)
    {
        if (made->nodes[i].kind == OPLMOVE_FILE && i != mark)
        {
            int was = find_node(find_part(&before, "+OPL"), made->nodes[i].path);
            expect("dates kept", memcmp(made->nodes[i].time, find_part(&before, "+OPL")->nodes[was].time, 8), 0);
        }
    }

    expect("all files done", job.files_done, job.files);
    expect("all bytes done", job.bytes_done, job.bytes);
    expect("as many as there are", job.files, 60);
    struct part *common = find_part(&disk, "__common");
    int setting = find_node(common, OPLMOVE_SETTING);
    char text[200];
    snprintf(text, sizeof(text), "%.*s", (int)common->nodes[setting].size, (char *)common->nodes[setting].data);
    expect_text("OPL's setting", text, "hdd_partition=+OPL2\r\n# Loadout's test\r\nother=1\r\n");
    expect("no part left", has(&disk, "__common", OPLMOVE_SETTING ".part"), 0);
    expect("nor the record's", has(&disk, "__common", OPLMOVE_RECORD ".part"), 0);
    struct oplrec record;
    expect("the judge", now_of(&disk, &record, NULL), OPLREC_NOW_ENDED);
    expect_text("the record's id", record.id, ID);
    expect("done", record.state, OPLREC_DONE);
    expect("one left", record.left_count, 1);
    expect_text("the old one", record.left[0].name, "+OPL");
    expect_text("since", record.left[0].date, "2027-01-04");
    expect("other partitions stay", same(find_part(&disk, "+MEDIA"), find_part(&before, "+MEDIA")), 1);
}

static void test_no_setting(void)
{
    strcpy(about, "no conf_hdd.cfg, nor its folder");
    begin_disk(&disk);
    struct part *common = find_part(&disk, "__common");
    empty_part(common);
    add_part(&disk, "__common");
    copy_disk(&before, &disk);
    move_all(&disk, ID, "+OPL", "+OPL2");
    expect_whole(&disk, &before, "+OPL");
}

// --- A call that fails ---

// Whether the job says why its end isn't known.
static int not_known(void)
{
    return job.record.why == OPLMOVE_WHY_SETTING || job.record.why == OPLMOVE_WHY_REFUSED;
}

// A move, or a switch back where old is a partition OPL left, of which this call fails.
static void failing(int at, enum fault fault, int switching)
{
    static struct disk start;
    if (at == 0)
    {
        begin_disk(&start);
        if (switching)
        {
            move_all(&start, ID, "+OPL", "+OPL2");
        }

        start.calls = 0;
        copy_disk(&before, &start);
        return;
    }

    const char *from = switching ? "+OPL2" : "+OPL";
    const char *to = switching ? "+OPL" : "+OPL2";
    copy_disk(&disk, &start);
    disk.fail_at = at;
    disk.fault = fault;
    int status = switching ? begin_switch(&disk, ID2, from, to) : begin_move(&disk, ID2, from, to);
    if (status == 0)
    {
        run(&disk);
    }

    snprintf(about, sizeof(about), "%s, call %d (%s) fails, fault %d", switching ? "a switch" : "a move", at,
             disk.failed_call, fault);
    expect_let_go(&disk);
    const char *uses = opl_uses(&disk);
    if (!switching)
    {
        expect_whole(&disk, &before, "+OPL");
    }

    expect("the old one or the new", strcmp(uses, from) == 0 || strcmp(uses, to) == 0, 1);
    if (status < 0)
    {
        expect_text("nothing begun", uses, from);
        expect("nothing made", !switching && find_part(&disk, to) != NULL, 0);
        return;
    }

    int state = job.record.state;
    if (strcmp(uses, to) == 0)
    {
        expect("done, or not known", state == OPLREC_DONE || (state == OPLREC_MOVING && not_known()), 1);
        expect("the new one stays", find_part(&disk, to) != NULL, 1);
    }
    else
    {
        expect("failed, or not known",
               state == OPLREC_FAILED || (state == OPLREC_MOVING && not_known()), 1);
        expect("with a reason", job.record.why != OPLMOVE_WHY_NONE, 1);
        if (!switching && state == OPLREC_FAILED && job.record.removed != (find_part(&disk, to) == NULL))
        {
            // The one error that hides it: the list's own, asked whether it is gone.
            expect("whether the new one is gone", strcmp(disk.failed_call, "listed"), 0);
            expect("is never said wrongly", job.record.removed, 0);
        }
    }

    expect("no part of the setting left", has(&disk, "__common", OPLMOVE_SETTING ".part"),
           strcmp(uses, from) == 0 && state == OPLREC_MOVING && job.record.why == OPLMOVE_WHY_REFUSED);
    expect("nor of the record", has(&disk, "__common", OPLMOVE_RECORD ".part"), 0);

    // What the record says then, and the next job.
    power_on(&disk, 0);
    struct oplrec record;
    enum oplrec_now now = now_of(&disk, &record, NULL);
    expect("the record is read", now != OPLREC_NOW_UNREAD && now != OPLREC_NOW_ELSEWHERE, 1);
    if (now == OPLREC_NOW_STOPPED || now == OPLREC_NOW_SWITCHED)
    {
        struct oplmove_io io = io_of(&disk);
        expect("it can be settled", oplmove_settle(&io, record.id, &record), 0);
        expect("and is then", now_of(&disk, &record, NULL), OPLREC_NOW_ENDED);
    }

    expect_text("OPL stays where it was", opl_uses(&disk), strcmp(uses, to) == 0 ? to : from);
    char again[OPLREC_NAME_BYTES];
    strcpy(again, opl_uses(&disk));
    move_all(&disk, "again", again, "+OPL3");
}

static void test_failing(void)
{
    int calls = 0;
    for (int switching = 0; switching <= 1; switching++)
    {
        failing(0, FAULT_NOTHING_DONE, switching);
        copy_disk(&disk, &before);
        int status = switching ? begin_switch(&disk, ID2, "+OPL2", "+OPL") : begin_move(&disk, ID2, "+OPL", "+OPL2");
        expect("the job begins", status, 0);
        run(&disk);
        calls = disk.calls;
        expect("many calls", calls > 40, 1);
        for (int at = 1; at <= calls; at++)
        {
            failing(at, FAULT_NOTHING_DONE, switching);
            failing(at, FAULT_DONE, switching);
            failing(at, FAULT_LIES, switching);
            failing(at, FAULT_HALF, switching);
        }
    }

    // The second error of a disk whose first one is met as it cleans up.
    for (int at = 1; at <= calls; at++)
    {
        failing(0, FAULT_NOTHING_DONE, 0);
        copy_disk(&disk, &before);
        snprintf(about, sizeof(about), "a copy that can't be written, then call %d fails", at);
        disk.fail_call = "write";
        disk.fail_path = "OPNPS2LD.ELF";
        disk.fail_nth = 1;
        if (begin_move(&disk, ID, "+OPL", "+OPL2") != 0)
        {
            continue;
        }

        while (disk.hits == 0 && oplmove_step(&job) == 1)
        {
        }

        disk.fail_at = disk.calls + at;
        disk.fail_call = NULL;
        run(&disk);
        expect_whole(&disk, &before, "+OPL");
        expect_text("OPL stays", opl_uses(&disk), "+OPL");
    }
}

// --- The power goes off ---

static void save_card(struct disk *where, const char *part, struct disk *also)
{
    struct part *used = find_part(where, part);
    int node = find_node(used, "VMC/SLUS_200.01_0.bin");
    used->nodes[node].data[1000] ^= 0xFF;
    struct part *expected = find_part(also, part);
    if (expected == NULL)
    {
        expected = add_part(also, part);
    }

    copy_part(expected, used);
}

static int kept_cuts; // that left a whole copy OPL may have used, as far as the record can tell

// One move that is cut after this call: 0 when it was over before. leaves is what a cut in the make leaves.
static int cut_move(const struct disk *start, const char *from, const char *to, int cut, int lost, int leaves)
{
    static struct disk expected;
    copy_disk(&disk, start);
    copy_disk(&before, start);
    disk.calls = 0;
    disk.cut = cut;
    disk.make_leaves = leaves;
    if (begin_move(&disk, ID, from, to) == 0)
    {
        run(&disk);
    }

    if (disk.calls <= cut)
    {
        return 0;
    }

    snprintf(about, sizeof(about), "a move from %s cut after call %d, writes %s, make leaves %d", from, cut,
             lost ? "lost" : "kept", leaves);
    power_on(&disk, lost);
    expect_whole(&disk, &before, from);
    char uses[OPLREC_NAME_BYTES];
    strcpy(uses, opl_uses(&disk));
    int switched = strcmp(uses, to) == 0;
    expect("the old one or the new", switched || strcmp(uses, from) == 0, 1);

    // What the next Connect is told.
    struct oplrec record;
    const char *whole;
    enum oplrec_now now = now_of(&disk, &record, &whole);
    int ours = strcmp(record.id, ID) == 0;
    int stays = !switched && ours && now == OPLREC_NOW_STOPPED && record.ready;
    kept_cuts += stays;
    enum oplrec_now old = record.id[0] == '\0' ? OPLREC_NOW_NONE : OPLREC_NOW_ENDED;
    int broken = has(&disk, "__common", OPLMOVE_RECORD)
                 && find_part(&disk, "__common")->nodes[find_node(find_part(&disk, "__common"), OPLMOVE_RECORD)].data[0] == '!';
    if (switched)
    {
        expect("switched", now == OPLREC_NOW_SWITCHED || (now == OPLREC_NOW_ENDED && ours), 1);
    }
    else if (broken)
    {
        expect("a broken record", now, OPLREC_NOW_UNREAD);
        expect("before anything was made", find_part(&disk, to) == NULL, 1);
    }
    else
    {
        expect("stopped", now, ours ? OPLREC_NOW_STOPPED : old);
        expect("nothing made without the record", !ours && find_part(&disk, to) != NULL, 0);
    }

    // The half-made partition is never gone to, before the settle nor after it.
    if (!switched && strcmp(from, "+OPL") == 0)
    {
        static struct disk copy;
        copy_disk(&copy, &disk);
        expect("no switch to the copy", begin_switch(&disk, "other", from, to), stays ? -EBUSY : -EACCES);
        expect_let_go(&disk);
        copy_disk(&disk, &copy);
    }

    // OPL was started on the new one, and a game saved there; then its setting was lost, and OPL wrote its own, which names the
    // old one. The settle can't know that, so the new one stays, whatever the record tells of the switch.
    if (switched && strcmp(from, "+OPL") == 0)
    {
        static struct disk copy;
        copy_disk(&copy, &disk);
        copy_disk(&expected, &before);
        save_card(&disk, to, &expected);
        put_text(&disk, "__common", OPLMOVE_SETTING, "hdd_partition=+OPL\r\n");
        struct oplmove_io lost_io = io_of(&disk);
        struct oplrec told;
        int stopped = now_of(&disk, &told, NULL) == OPLREC_NOW_STOPPED;
        expect("the settle after OPL's own setting", oplmove_settle(&lost_io, ID, &told), stopped ? 0 : -ENOENT);
        expect("says that it stays", told.removed, stopped ? OPLREC_KEPT : OPLREC_THERE);
        struct part *used = find_part(&disk, to);
        expect("the save is there", used != NULL && same(used, find_part(&expected, to)), 1);
        if (stopped)
        {
            expect("OPL may go back there", begin_switch(&disk, "fourth", "+OPL", to), 0);
            run(&disk);
            expect_text("and does", opl_uses(&disk), to);
        }

        copy_disk(&disk, &copy);
    }

    // OPL is started meanwhile, and a game saves on its card there.
    copy_disk(&expected, &before);
    save_card(&disk, uses, &expected);
    struct oplmove_io io = io_of(&disk);
    struct oplrec settled;
    expect("another's settle", oplmove_settle(&io, "somebody", &settled),
           broken ? -EIO : record.id[0] == '\0' ? -ENOENT : -ESTALE);
    int status = oplmove_settle(&io, ID, &settled);
    expect_let_go(&disk);
    int expect_status = broken ? -EIO : record.id[0] == '\0' ? -ENOENT : !ours ? -ESTALE : now == OPLREC_NOW_ENDED ? -ENOENT : 0;
    expect("the settle", status, expect_status);
    if (!same(find_part(&disk, uses), find_part(&expected, uses)))
    {
        fail("the save is lost");
    }

    expect_text("OPL stays", opl_uses(&disk), uses);
    if (status == 0)
    {
        expect("settled", now_of(&disk, &record, &whole), OPLREC_NOW_ENDED);
        expect("as it says", record.state, switched ? OPLREC_DONE : OPLREC_CANCELLED);
        int there = find_part(&disk, to) != NULL;
        expect("the new one", there, switched || stays || (leaves == 3 && find_part(&disk, to) != NULL));
        expect("said so", record.removed, switched ? OPLREC_THERE : stays ? OPLREC_KEPT : !there);
        expect("and is among those left", !stays || strcmp(record.left[0].name, to) == 0, 1);
        if (switched)
        {
            expect_text("the old one is left", record.left[0].name, from);
        }

        expect("settled once", oplmove_settle(&io, ID, &settled), -ENOENT);
    }

    expect("no part left", !broken && has(&disk, "__common", OPLMOVE_SETTING ".part"), 0);

    // And the move again from there, under a free name.
    const char *next = find_part(&disk, to) == NULL ? to : "+OPL9";
    move_all(&disk, ID2, uses, next);
    if (!same(find_part(&disk, next), find_part(&expected, uses)))
    {
        fail("the move after it isn't whole");
    }

    return 1;
}

static void test_cuts(void)
{
    static struct disk start;
    int cut = 0;
    begin_disk(&start);
    while (cut_move(&start, "+OPL", "+OPL2", cut, 0, 0))
    {
        cut_move(&start, "+OPL", "+OPL2", cut, 1, 0);
        cut++;
    }

    expect("many cuts", cut > 60, 1);
    expect("some with a whole copy", kept_cuts > 4, 1);
    // In the make itself.
    copy_disk(&disk, &start);
    disk.calls = 0;
    expect("the move begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    STEP_WHILE(find_part(&disk, "+OPL2") == NULL)

    int make = disk.calls - 1; // the forget comes after it
    oplmove_free(&job);
    for (int leaves = 1; leaves <= 3; leaves++)
    {
        expect("cut in the make", cut_move(&start, "+OPL", "+OPL2", make, 0, leaves), 1);
        expect("what it left", leaves == 3, find_part(&disk, "+OPL9") != NULL);
    }

    // With a record that isn't one: it is kept, whatever cuts the move.
    put_text(&start, "__common", OPLMOVE_RECORD, "!not a record");
    for (cut = 0; cut_move(&start, "+OPL", "+OPL2", cut, cut & 1, 0); cut++)
    {
        expect("the old record is kept", has(&disk, "__common", OPLMOVE_RECORD ".bak"), 1);
    }

    // The second move, from +OPL2 to +OPL3.
    begin_disk(&start);
    move_all(&start, ID2, "+OPL", "+OPL2");
    for (cut = 0; cut_move(&start, "+OPL2", "+OPL3", cut, cut & 1, 0); cut++)
    {
        expect("+OPL is still there", find_part(&disk, "+OPL") != NULL, 1);
    }
}

// A switch back that is cut after every call.
static void test_switch_cuts(void)
{
    static struct disk start;
    begin_disk(&start);
    move_all(&start, ID2, "+OPL", "+OPL2");
    int cut = 0;
    for (;; cut++)
    {
        copy_disk(&disk, &start);
        copy_disk(&before, &start);
        disk.calls = 0;
        disk.cut = cut;
        if (begin_switch(&disk, ID, "+OPL2", "+OPL") == 0)
        {
            run(&disk);
        }

        if (disk.calls <= cut)
        {
            break;
        }

        snprintf(about, sizeof(about), "a switch back cut after call %d", cut);
        power_on(&disk, cut & 1);
        int switched = strcmp(opl_uses(&disk), "+OPL") == 0;
        expect("the old one or the new", switched || strcmp(opl_uses(&disk), "+OPL2") == 0, 1);
        struct oplrec record;
        enum oplrec_now now = now_of(&disk, &record, NULL);
        int ours = strcmp(record.id, ID) == 0;
        expect("the judge", now == OPLREC_NOW_ENDED || (ours && now == (switched ? OPLREC_NOW_SWITCHED : OPLREC_NOW_STOPPED)),
               1);
        struct oplmove_io io = io_of(&disk);
        int status = oplmove_settle(&io, ID, &record);
        expect("the settle", status, !ours ? -ESTALE : now == OPLREC_NOW_ENDED ? -ENOENT : 0);
        expect("settled", now_of(&disk, &record, NULL), OPLREC_NOW_ENDED);
        expect("a switch removes nothing", record.removed, 0);
        for (int i = 0; i < 2; i++)
        {
            const char *name = i ? "+OPL" : "+OPL2";
            expect("both stay whole", find_part(&disk, name) != NULL && same(find_part(&disk, name), find_part(&before, name)), 1);
        }

        // Either way is open from there.
        if (switched)
        {
            expect("on again", begin_switch(&disk, "third", "+OPL", "+OPL2"), 0);
        }
        else
        {
            expect("back again", begin_switch(&disk, "third", "+OPL2", "+OPL"), 0);
        }

        run(&disk);
        expect_text("and it goes there", opl_uses(&disk), switched ? "+OPL2" : "+OPL");
    }

    expect("many cuts", cut > 25, 1);
}

// A settle that is cut, or that a call of fails: the next one ends it.
static void test_settle_cuts(void)
{
    static struct disk start;
    begin_disk(&start);
    expect("the move begins", begin_move(&start, ID, "+OPL", "+OPL2"), 0);
    STEP_WHILE(job.at != OPLMOVE_AT_COMPARE)

    oplmove_free(&job);
    copy_disk(&before, &start);
    for (int kind = 0; kind < 4; kind++)
    {
        for (int at = 1; at < 200; at++)
        {
            copy_disk(&disk, &start);
            disk.calls = 0;
            disk.cut = kind == 0 ? at : -1;
            disk.fail_at = kind == 0 ? 0 : at;
            disk.fault = (enum fault)(kind - 1);
            struct oplmove_io io = io_of(&disk);
            struct oplrec record;
            int status = oplmove_settle(&io, ID, &record);
            int calls = disk.calls;
            snprintf(about, sizeof(about), "a settle, call %d, kind %d (%s)", at, kind, disk.failed_call);
            expect_let_go(&disk);
            expect_whole(&disk, &before, "+OPL");
            if (status == 0 && disk.cut < 0)
            {
                expect("what it says", record.removed, find_part(&disk, "+OPL2") == NULL);
            }

            power_on(&disk, 0);
            enum oplrec_now now = now_of(&disk, &record, NULL);
            expect("the judge", now == OPLREC_NOW_STOPPED || now == OPLREC_NOW_ENDED, 1);
            if (now == OPLREC_NOW_STOPPED)
            {
                expect("again", oplmove_settle(&io, ID, &record), 0);
                expect("gone", find_part(&disk, "+OPL2") == NULL, 1);
                expect("said so", record.removed, 1);
            }

            if (calls < at)
            {
                break;
            }
        }
    }
}

// --- Cancel ---

static void test_cancel(void)
{
    static struct disk start;
    begin_disk(&start);
    copy_disk(&before, &start);
    int late = 0;
    for (int steps = 0; steps < 500; steps++)
    {
        copy_disk(&disk, &start);
        snprintf(about, sizeof(about), "a cancel after %d steps", steps);
        expect("the move begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
        int more = 1;
        for (int i = 0; i < steps && more; i++)
        {
            more = oplmove_step(&job);
        }

        if (!more)
        {
            expect("a cancel of nothing", oplmove_cancel(&job), -ENOENT);
            break;
        }

        int at = job.at;
        int status = oplmove_cancel(&job);
        expect("in time, or not", status, at == OPLMOVE_AT_SWITCH ? -EBUSY : 0);
        late += status == -EBUSY;
        int changed = has(&disk, "__common", OPLMOVE_RECORD);
        run(&disk);
        expect("how it ended", job.record.state, status == 0 ? OPLREC_CANCELLED : OPLREC_DONE);
        expect_whole(&disk, &before, "+OPL");
        expect("the new one", find_part(&disk, "+OPL2") != NULL, status != 0);
        expect("no reason", job.record.why, OPLMOVE_WHY_NONE);
        expect("removed", job.record.removed, status == 0);
        struct oplrec record;
        expect("the record", now_of(&disk, &record, NULL), changed || status != 0 ? OPLREC_NOW_ENDED : OPLREC_NOW_NONE);
        expect("says the same", record.state, changed || status != 0 ? job.record.state : 0);
    }

    expect("some come too late", late >= 3, 1);
    strcpy(about, "a cancel of a switch");
    begin_disk(&disk);
    move_all(&disk, ID, "+OPL", "+OPL2");
    expect("begins", begin_switch(&disk, ID2, "+OPL2", "+OPL"), 0);
    expect("too late", oplmove_cancel(&job), -EBUSY);
    run(&disk);
    expect("done", job.record.state, OPLREC_DONE);
}

// --- OPL's setting ---

static void test_the_rename(void)
{
    strcpy(about, "a rename that fails, but was made");
    begin_disk(&disk);
    copy_disk(&before, &disk);
    fault_on(&disk, "rename", OPLMOVE_SETTING, 1, FAULT_DONE);
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    run(&disk);
    expect("done", job.record.state, OPLREC_DONE);
    expect("its second try finds it made", job.record.why, OPLMOVE_WHY_NONE);
    expect_text("OPL uses the new one", opl_uses(&disk), "+OPL2");
    expect_whole(&disk, &before, "+OPL");
    struct oplrec told;
    expect("and the record says so", now_of(&disk, &told, NULL), OPLREC_NOW_ENDED);

    strcpy(about, "a rename that says it was made");
    copy_disk(&disk, &before);
    fault_on(&disk, "rename", OPLMOVE_SETTING, 1, FAULT_LIES);
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    run(&disk);
    expect("failed", job.record.state, OPLREC_FAILED);
    expect("the setting", job.record.why, OPLMOVE_WHY_SETTING);
    expect("the status", job.record.status, -EIO);
    expect("removed", job.record.removed, 1);
    expect("gone", find_part(&disk, "+OPL2") == NULL, 1);
    expect("no part left", has(&disk, "__common", OPLMOVE_SETTING ".part"), 0);
    expect_whole(&disk, &before, "+OPL");

    strcpy(about, "a rename that fails");
    copy_disk(&disk, &before);
    fault_on(&disk, "rename", OPLMOVE_SETTING, 1, FAULT_NOTHING_DONE);
    disk.fail_status = -ENOSPC;
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    run(&disk);
    expect("its own error", job.record.status, -ENOSPC);
    expect("nothing removed", find_part(&disk, "+OPL2") != NULL, 1);
}

static void one_block(struct disk *on)
{
    on->folder_bytes = 512;
}

static void test_refused_write(void)
{
    for (int settled = 0; settled <= 1; settled++)
    {
        snprintf(about, sizeof(about), "a write refused in the switch, by its %s", settled ? "flush" : "rename");
        begin_disk(&disk);
        copy_disk(&before, &disk);
        expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
        STEP_WHILE(!has(&disk, "__common", OPLMOVE_SETTING ".part"))
        fault_on(&disk, settled ? "settle_disk" : "rename", settled ? "" : OPLMOVE_SETTING, 1,
                 settled ? FAULT_NOTHING_DONE : FAULT_HALF);
        disk.fail_on = 1; // the sector stays bad
        disk.changes = 0;
        run(&disk);
        expect("only the rename, tried twice as it left room free", disk.changes, 2);
        expect("why", job.record.why, OPLMOVE_WHY_REFUSED);
        expect("the disk's error", job.record.status, -EIO);
        expect("the state", job.record.state, settled ? OPLREC_DONE : OPLREC_MOVING);
        disk.fail_on = 0;
        expect("both are there", find_part(&disk, "+OPL") != NULL && find_part(&disk, "+OPL2") != NULL, 1);
        expect_whole(&disk, &before, "+OPL");
        if (settled)
        {
            continue;
        }

        // The next Connect finds the setting as it was, and settles: the record it writes goes over the setting, which is
        // written again.
        static struct disk left;
        copy_disk(&left, &disk);
        power_on(&disk, 0);
        struct oplrec record;
        expect("stopped", now_of(&disk, &record, NULL), OPLREC_NOW_STOPPED);
        struct oplmove_io io = io_of(&disk);
        expect("settled", oplmove_settle(&io, ID, &record), 0);
        expect_let_go(&disk);
        expect_text("OPL's setting is there", opl_uses(&disk), "+OPL");
        struct part *common = find_part(&disk, "__common");
        const struct node *now = &common->nodes[find_node(common, OPLMOVE_SETTING)];
        expect("as it was", now->size == strlen(CONF) && memcmp(now->data, CONF, now->size) == 0, 1);
        expect("and the record", now_of(&disk, &record, NULL), OPLREC_NOW_ENDED);
        expect("never that all is well", record.why, OPLMOVE_WHY_UNSURE);
        expect("but no error it can't know of", record.status, 0);

        // The Loadout Bay that met it knows.
        copy_disk(&disk, &left);
        power_on(&disk, 0);
        expect("settled", oplmove_settle_refused(&io, ID, 1, &record), 0);
        expect("refused", record.why, OPLMOVE_WHY_REFUSED);
        expect("with an error", record.status, -EIO);
        expect("and so says the record", now_of(&disk, &record, NULL) == OPLREC_NOW_ENDED && record.why == OPLMOVE_WHY_REFUSED, 1);

        // Where it can't be written again, the settle says so.
        copy_disk(&disk, &left);
        power_on(&disk, 0);
        fault_on(&disk, "write", OPLMOVE_SETTING ".part", 1, FAULT_NOTHING_DONE);
        expect("not kept", oplmove_settle(&io, ID, &record), -EIO);
        expect_let_go(&disk);

        // Something else wrote there first: what the setting says now is nothing to go by.
        copy_disk(&disk, &left);
        power_on(&disk, 0);
        write_over_loose(find_part(&disk, "__common"), 0, (const u8 *)"abc", 3);
        expect("not known", now_of(&disk, &record, NULL), OPLREC_NOW_UNREAD);
        expect("no settle", oplmove_settle(&io, ID, &record), -EIO);
        expect("nothing removed", find_part(&disk, "+OPL2") != NULL, 1);
        put_text(&disk, "__common", OPLMOVE_SETTING, "hdd_partition=+OPL\nother=2\n");
        expect("nor another text of that name", now_of(&disk, &record, NULL), OPLREC_NOW_UNREAD);
        expect("no settle", oplmove_settle(&io, ID, &record), -EIO);
        expect("no job", begin_move(&disk, ID2, "+OPL", "+OPL3"), -EACCES);
        // OPL itself writes this line where the file is missing.
        put_text(&disk, "__common", OPLMOVE_SETTING, "hdd_partition=+OPL\r\n");
        expect("OPL's own", now_of(&disk, &record, NULL), OPLREC_NOW_STOPPED);
        expect("settled", oplmove_settle(&io, ID, &record), 0);
    }
}

// A refusal that passes: the same rename once more ends it, and nothing is left on room that counts as free.
static void test_flush_once(void)
{
    begin_disk(&disk);
    copy_disk(&before, &disk);
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    STEP_WHILE(!has(&disk, "__common", OPLMOVE_SETTING ".part"))
    fault_on(&disk, "settle_disk", "", 1, FAULT_NOTHING_DONE);
    run(&disk);
    expect("done", job.record.state, OPLREC_DONE);
    expect("and well", job.record.why, OPLMOVE_WHY_NONE);
    expect_whole(&disk, &before, "+OPL");
}

static void test_refused_once(void)
{
    static const char *const paths[] = {OPLMOVE_SETTING, OPLMOVE_RECORD};
    for (int i = 0; i < 4; i++)
    {
        snprintf(about, sizeof(about), "a write refused once in a rename of %s, %d", paths[i % 2], i);
        begin_disk(&disk);
        if (i >= 2)
        {
            move_all(&disk, ID2, "+OPL", "+OPL2");
        }

        const char *from = i >= 2 ? "+OPL2" : "+OPL";
        const char *to = i >= 2 ? "+OPL3" : "+OPL2";
        copy_disk(&before, &disk);
        fault_on(&disk, "rename", paths[i % 2], 1 + i % 2, FAULT_HALF); // of the record's two, the one that goes over a record
        move_all(&disk, ID, from, to);
        expect("it was refused", disk.hits >= 2, 1);
        expect_whole(&disk, &before, from);
        const struct part *common = find_part(&disk, "__common");
        for (int node = 0; node < common->count; node++)
        {
            expect("on room of its own", common->nodes[node].loose, 0);
        }
    }
}

// Cut between the setting's new text and the rename, which looks as a refused write does: the settle says that it may be one.
static void test_cannot_tell(void)
{
    begin_disk(&disk);
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    STEP_WHILE(!has(&disk, "__common", OPLMOVE_SETTING ".part"))
    static struct disk left;
    copy_disk(&left, &disk);
    oplmove_free(&job);
    for (int half = 0; half <= 1; half++)
    {
        snprintf(about, sizeof(about), "the setting's text beside it, %s", half ? "half written" : "whole");
        copy_disk(&disk, &left);
        power_on(&disk, 0);
        if (half)
        {
            put_text(&disk, "__common", OPLMOVE_SETTING ".part", "hdd_part");
        }

        struct oplmove_io io = io_of(&disk);
        struct oplrec record;
        expect("settled", oplmove_settle(&io, ID, &record), 0);
        expect("cancelled", record.state, OPLREC_CANCELLED);
        expect("may be a refused write", record.why, half ? OPLMOVE_WHY_NONE : OPLMOVE_WHY_UNSURE);
        struct oplrec told;
        expect("so says the record", now_of(&disk, &told, NULL) == OPLREC_NOW_ENDED && told.why == record.why, 1);
    }

    strcpy(about, "the record's text beside it");
    begin_disk(&disk);
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    STEP_WHILE(find_part(&disk, "+OPL2") == NULL)
    oplmove_free(&job);
    struct part *common = find_part(&disk, "__common");
    const struct node *placed = &common->nodes[find_node(common, OPLMOVE_RECORD)];
    char text[OPLREC_BYTES] = "";
    memcpy(text, placed->data, placed->size);
    put_text(&disk, "__common", OPLMOVE_RECORD ".part", text);
    struct oplmove_io io = io_of(&disk);
    struct oplrec record;
    static struct disk both;
    copy_disk(&both, &disk);
    expect("settled", oplmove_settle(&io, ID, &record), 0);
    expect("may be one too", record.why, OPLMOVE_WHY_UNSURE);

    // PART_REMOVE's change of the record would write over that text, and over a setting that lies loose: none before the settle.
    strcpy(about, "a partition forgotten before the settle");
    copy_disk(&disk, &both);
    expect("the record", now_of(&disk, &record, NULL), OPLREC_NOW_STOPPED);
    oplrec_add_left(&record, "+OPL0", "");
    oplrec_format(&record, text, sizeof(text));
    put_text(&disk, "__common", OPLMOVE_RECORD, text);
    disk.changes = 0;
    expect("refused", oplmove_forget(&io, "+OPL0"), -EBUSY);
    expect("nothing changed", disk.changes, 0);
    expect("settled", oplmove_settle(&io, ID, &record), 0);
    expect("and told", record.why, OPLMOVE_WHY_UNSURE);
    expect("then forgotten", oplmove_forget(&io, "+OPL0"), 1);
    // After a job that is over, such a text says nothing.
    copy_disk(&disk, &both);
    record.state = OPLREC_CANCELLED;
    record.why = OPLMOVE_WHY_NONE;
    oplrec_add_left(&record, "+OPL0", "");
    char over[OPLREC_BYTES];
    oplrec_format(&record, over, sizeof(over));
    put_text(&disk, "__common", OPLMOVE_RECORD, over);
    expect("forgotten too", oplmove_forget(&io, "+OPL0"), 1);
    expect("nothing to tell", now_of(&disk, &record, NULL) == OPLREC_NOW_ENDED && record.why == OPLMOVE_WHY_NONE, 1);
    copy_disk(&disk, &both);
    put_text(&disk, "__common", OPLMOVE_RECORD, over);
    fault_on(&disk, "rename", OPLMOVE_RECORD, 1, FAULT_HALF);
    disk.fail_on = 1;
    expect("one that is refused", oplmove_forget(&io, "+OPL0"), -EIO);
    expect_let_go(&disk);
}

// A text whose write was lost without a word, found as it is read back, is a refused write too.
static void test_lost_text(void)
{
    begin_disk(&disk);
    copy_disk(&before, &disk);
    fault_on(&disk, "write", OPLMOVE_SETTING ".part", 1, FAULT_LIES);
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    run(&disk);
    expect("failed", job.record.state, OPLREC_FAILED);
    expect("refused", job.record.why, OPLMOVE_WHY_REFUSED);
    expect("gone", find_part(&disk, "+OPL2") == NULL && job.record.removed == 1, 1);
    expect_whole(&disk, &before, "+OPL");
    struct oplrec told;
    expect("so says the record", now_of(&disk, &told, NULL) == OPLREC_NOW_ENDED && told.why == OPLMOVE_WHY_REFUSED, 1);
}

// Every other write there that is refused is told too: by the job, in its record, by the settle and in its answer.
static void test_other_refusals(void)
{
    struct oplrec told;
    begin_disk(&disk);
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    STEP_WHILE(!job.record.ready)
    disk.folder_bytes = 1536; // the job ends for that, and then the setting's text can't be taken away
    fault_on(&disk, "remove_file", OPLMOVE_SETTING ".part", 1, FAULT_NOTHING_DONE);
    disk.after_removal = one_block;
    run(&disk);
    expect("failed", job.record.state, OPLREC_FAILED);
    expect("refused", job.record.why, OPLMOVE_WHY_REFUSED);
    expect("in the record", now_of(&disk, &told, NULL) == OPLREC_NOW_ENDED && told.why == OPLMOVE_WHY_REFUSED, 1);

    strcpy(about, "the record's text refused as the job fails");
    begin_disk(&disk);
    fault_on(&disk, "write", OPLMOVE_RECORD ".part", 2, FAULT_NOTHING_DONE);
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    STEP_WHILE(job.at != OPLMOVE_AT_COMPARE)
    expect("cancel", oplmove_cancel(&job), 0);
    run(&disk);
    expect("cancelled", job.record.state, OPLREC_CANCELLED);
    expect("and refused", job.record.why, OPLMOVE_WHY_REFUSED);

    strcpy(about, "the settle's own");
    power_on(&disk, 0);
    static struct disk left;
    copy_disk(&left, &disk);
    struct oplmove_io io = io_of(&disk);
    struct oplrec record;
    fault_on(&disk, "remove_file", OPLMOVE_SETTING ".part", 1, FAULT_NOTHING_DONE);
    expect("settled", oplmove_settle(&io, ID, &record), 0);
    expect("refused", record.why, OPLMOVE_WHY_REFUSED);
    copy_disk(&disk, &left);
    fault_on(&disk, "write", OPLMOVE_RECORD ".part", 1, FAULT_NOTHING_DONE);
    expect("not settled", oplmove_settle(&io, ID, &record), -EIO);
    expect("refused", record.why, OPLMOVE_WHY_REFUSED);
}

static struct node *spoil(struct disk *on, const char *part, const char *path, u32 bad_at)
{
    struct node *node = &find_part(on, part)->nodes[find_node(find_part(on, part), path)];
    node->bad = 1;
    node->bad_at = bad_at;
    return node;
}

// A sector that can't be read. fileXio gives the bytes before it and no error; asked again, PFS gives a file's last bytes from
// a buffer that it never filled, as if they had been read: in the copy and in the compare alike.
static void test_bad_sector(void)
{
    static const struct
    {
        u32 size, bad_at;
    } files[] = {
        {300, 0},
        {512, 0},
        {PIECE + 1, PIECE},
        {PIECE + 300, PIECE},
        {PIECE + 300, 1024},
        {PIECE + 512, PIECE},
        {2 * PIECE + 511, 2 * PIECE},
        {OPLMOVE_CHUNK, OPLMOVE_CHUNK - 512},
        {OPLMOVE_CHUNK + 300, OPLMOVE_CHUNK},
        {OPLMOVE_CHUNK + PIECE + 64, OPLMOVE_CHUNK + PIECE},
    };
    for (int i = 0; i < 2 * (int)(sizeof(files) / sizeof(files[0])); i++)
    {
        int copy = i % 2;
        u32 size = files[i / 2].size;
        u32 bad_at = files[i / 2].bad_at;
        snprintf(about, sizeof(about), "the sector at %u of %u bytes in the %s partition", bad_at, size, copy ? "new" : "old");
        begin_disk(&disk);
        put_file(find_part(&disk, "+OPL"), "ART/tail.png", size);
        copy_disk(&before, &disk);
        if (!copy)
        {
            spoil(&disk, "+OPL", "ART/tail.png", bad_at);
        }

        expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
        if (copy)
        {
            STEP_WHILE(job.at != OPLMOVE_AT_COMPARE)
            spoil(&disk, "+OPL2", "ART/tail.png", bad_at);
        }

        run(&disk);
        expect("failed", job.record.state, OPLREC_FAILED);
        expect("as it can't be read", job.record.why, OPLMOVE_WHY_READ);
        expect("the error", job.record.status, -EIO);
        expect_text("the file", job.path, "ART/tail.png");
        expect("the new partition removed", find_part(&disk, "+OPL2") == NULL, 1);
        expect_whole(&disk, &before, "+OPL");
    }
}

// OPL's setting and the record on a sector that can't be read: an error, not a file that is empty.
static void test_bad_texts(void)
{
    struct oplmove_io io = io_of(&disk);
    struct oplrec record;
    char uses[OPLREC_NAME_BYTES];
    strcpy(about, "OPL's setting can't be read");
    begin_disk(&disk);
    struct node *setting = spoil(&disk, "__common", OPLMOVE_SETTING, 0);
    expect("whether it is lost", oplmove_lost(&io), -EIO);
    expect("a look", oplmove_look(&io, &record, uses), -EIO);
    expect("a move", begin_move(&disk, ID, "+OPL", "+OPL2"), -EACCES);
    setting->bad = 0;
    expect("read again", oplmove_lost(&io), 0);
    strcpy(about, "where a read ended isn't known");
    fault_on(&disk, "place", OPLMOVE_SETTING, 1, FAULT_NOTHING_DONE);
    expect("whether it is lost", oplmove_lost(&io), -EIO);
    put_text(&disk, "__common", OPLMOVE_SETTING, "");
    fault_on(&disk, "place", OPLMOVE_SETTING, 1, FAULT_NOTHING_DONE);
    expect("nor of an empty file", oplmove_lost(&io), -EIO);
    strcpy(about, "a text that is too long, whose next byte can't be read");
    char big[600];
    memset(big, '#', sizeof(big));
    memcpy(big, "hdd_partition=+OPL\n", 19);
    put(find_part(&disk, "__common"), OPLMOVE_SETTING, OPLMOVE_FILE, big, sizeof(big));
    fault_on(&disk, "read", OPLMOVE_SETTING, 2, FAULT_NOTHING_DONE);
    disk.no_poison = 1; // an error of the file's own bytes
    expect("whether it is lost", oplmove_lost(&io), -EIO);
    disk.no_poison = 0;
    put_text(&disk, "__common", OPLMOVE_SETTING, CONF);
    strcpy(about, "all of it came, but with an error");
    fault_on(&disk, "read", OPLMOVE_SETTING, 1, FAULT_DONE);
    disk.no_poison = 1;
    expect("whether it is lost", oplmove_lost(&io), -EIO);
    fault_on(&disk, NULL, NULL, 0, FAULT_NOTHING_DONE);

    strcpy(about, "the record of a cut move can't be read");
    begin_disk(&disk);
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    STEP_WHILE(job.at != OPLMOVE_AT_COMPARE)
    oplmove_free(&job);
    power_on(&disk, 0);
    spoil(&disk, "__common", OPLMOVE_RECORD, 0);
    expect("no new move over it", begin_move(&disk, ID2, "+OPL", "+OPL3"), -EIO);
    expect("nothing made", find_part(&disk, "+OPL3") == NULL, 1);
    expect("a look", oplmove_look(&io, &record, uses), -EIO);
    expect("no settle", oplmove_settle(&io, ID, &record), -EIO);
    expect("nothing removed", find_part(&disk, "+OPL2") != NULL, 1);
    find_part(&disk, "__common")->nodes[find_node(find_part(&disk, "__common"), OPLMOVE_RECORD)].bad = 0;
    expect("settled once it can be", oplmove_settle(&io, ID, &record), 0);
    expect("removed", find_part(&disk, "+OPL2") == NULL, 1);
}

// Fewer bytes written than given: the partition is full only where it says so.
static void test_short_writes(void)
{
    static const char *const paths[] = {OPLMOVE_MARK, "VMC/SLUS_200.01_0.bin", "OPNPS2LD.ELF", OPLMOVE_WHOLE};
    for (int i = 0; i < 2 * (int)(sizeof(paths) / sizeof(paths[0])); i++)
    {
        snprintf(about, sizeof(about), "a refused write of %s%s", paths[i / 2], i % 2 ? ", all of it there" : "");
        begin_disk(&disk);
        fault_on(&disk, "write", paths[i / 2], 1, i % 2 ? FAULT_DONE : FAULT_NOTHING_DONE);
        expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
        run(&disk);
        expect("the write", job.record.why, OPLMOVE_WHY_WRITE);
        expect("not the room", job.record.status, -EIO);
        expect_text("the file", job.path, paths[i / 2]);
    }

    strcpy(about, "the room can't be asked");
    begin_disk(&disk);
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    STEP_WHILE(job.at != OPLMOVE_AT_COPY)
    disk.short_write = 500;
    fault_on(&disk, "room", "", 1, FAULT_NOTHING_DONE);
    run(&disk);
    expect("the write", job.record.why, OPLMOVE_WHY_WRITE);
    expect("not the room", job.record.status, -EIO);

    strcpy(about, "no room in __common");
    begin_disk(&disk);
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    STEP_WHILE(job.at != OPLMOVE_AT_SWITCH || find_node(find_part(&disk, "+OPL2"), OPLMOVE_WHOLE) < 0)
    disk.short_write = 5;
    run(&disk);
    expect("failed", job.record.state, OPLREC_FAILED);
    expect("the record", job.record.why, OPLMOVE_WHY_RECORD);
    expect("no room", job.record.status, -ENOSPC);
    expect_text("OPL's partition", opl_uses(&disk), "+OPL");
}

static void names_media(struct disk *on)
{
    put_text(on, "__common", OPLMOVE_SETTING, "hdd_partition=+MEDIA\n");
}

static void hide_common(struct disk *on)
{
    on->hidden = 1;
}

// Right after the rename something names a third partition, or __common, which was there a moment ago, neither mounts nor is
// listed: nothing then says that OPL is where it was.
static void test_not_the_old_name(void)
{
    static void (*const after[])(struct disk *on) = {names_media, hide_common};
    for (int i = 0; i < 2; i++)
    {
        snprintf(about, sizeof(about), "after the rename, %d", i);
        begin_disk(&disk);
        disk.after_switch = after[i];
        expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
        run(&disk);
        expect("not known", job.record.state, OPLREC_MOVING);
        expect("the setting", job.record.why, OPLMOVE_WHY_SETTING);
        expect("nothing removed", find_part(&disk, "+OPL2") != NULL, 1);
    }
}

// The folder whose names must lie in one block.
static void test_big_folder(void)
{
    static const struct
    {
        int bytes;
        int names;
        int status[2]; // of a move, and of a switch back, which finds the record there
    } cases[] = {{512, 15, {0, 0}}, {1024, 20, {0, 0}}, {1024, 28, {0, 0}}, {1024, 29, {-EOVERFLOW, 0}}, {1024, 35, {-EOVERFLOW, 0}},
                 {1536, 1, {-EOVERFLOW, -EOVERFLOW}}, {2048, 60, {-EOVERFLOW, -EOVERFLOW}}};
    for (size_t i = 0; i < sizeof(cases) / sizeof(cases[0]); i++)
    {
        for (int switching = 0; switching <= 1; switching++)
        {
            snprintf(about, sizeof(about), "a folder of %d bytes and %d names, %d", cases[i].bytes, cases[i].names, switching);
            begin_disk(&disk);
            if (switching)
            {
                move_all(&disk, ID, "+OPL", "+OPL2");
            }

            for (int name = 0; name < cases[i].names; name++)
            {
                char path[40];
                snprintf(path, sizeof(path), "OPL/conf_oth%02d.cfg", name); // 24 bytes each
                put_text(&disk, "__common", path, "x");
            }

            disk.folder_bytes = (u64)cases[i].bytes;
            disk.changes = 0;
            int status = switching ? begin_switch(&disk, ID2, "+OPL2", "+OPL") : begin_move(&disk, ID2, "+OPL", "+OPL2");
            expect("the start", status, cases[i].status[switching]);
            expect("nothing changed", disk.changes, 0);
            expect_let_go(&disk);
            oplmove_free(&job);
        }
    }

    // At the border: the last count that can move can also be switched back, though other programs' files came meanwhile. One
    // more, and nothing is written at all.
    int last = -1;
    for (int names = 0; names < 60; names++)
    {
        snprintf(about, sizeof(about), "%d names", names);
        begin_disk(&disk);
        for (int name = 0; name < names; name++)
        {
            char path[40];
            snprintf(path, sizeof(path), "OPL/n%011d", name); // of 12 letters
            put_text(&disk, "__common", path, "x");
        }

        disk.changes = 0;
        int status = begin_move(&disk, ID, "+OPL", "+OPL2");
        if (status != 0)
        {
            expect("too many", status, -EOVERFLOW);
            expect("nothing written", disk.changes, 0);
            last = names - 1;
            break;
        }

        run(&disk);
        expect("moved", job.record.state, OPLREC_DONE);
        for (int name = 0; name < 3; name++)
        {
            char path[40];
            snprintf(path, sizeof(path), "OPL/more%08d", name);
            put_text(&disk, "__common", path, "x");
        }

        expect("switched back", begin_switch(&disk, ID2, "+OPL2", "+OPL"), 0);
        run(&disk);
        expect("done", job.record.state, OPLREC_DONE);
        expect("with no reason", job.record.why, OPLMOVE_WHY_NONE);
        expect_text("OPL uses the old one", opl_uses(&disk), "+OPL");
    }

    expect("a good many fit", last >= 30, 1);

    // One that grows meanwhile: nothing is renamed there.
    for (int late = -1; late <= 2; late++)
    {
        snprintf(about, sizeof(about), "a folder that grows, %d", late);
        begin_disk(&disk);
        if (late < 0)
        {
            put_text(&disk, "__common", OPLMOVE_RECORD, "broken"); // to be kept as .bak, by a rename of its own
        }

        copy_disk(&before, &disk);
        expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
        STEP_WHILE(late > 0 && (late > 1 ? !job.record.ready : job.at != OPLMOVE_AT_SWITCH))
        disk.folder_bytes = 1536;
        run(&disk);
        expect("failed", job.record.state, OPLREC_FAILED);
        expect("why", job.record.why, late > 1 ? OPLMOVE_WHY_SETTING : OPLMOVE_WHY_RECORD);
        expect("the status", job.record.status, -EOVERFLOW);
        expect("gone", find_part(&disk, "+OPL2") == NULL, 1);
        expect_whole(&disk, &before, "+OPL");
    }

    // A job that was cut, and a folder that grew since: the settle ends without a rename, wherever it is cut.
    for (int switched_first = 0; switched_first <= 1; switched_first++)
    {
        static struct disk grown;
        begin_disk(&grown);
        copy_disk(&before, &grown);
        expect("begins", begin_move(&grown, ID, "+OPL", "+OPL2"), 0);
        STEP_WHILE(switched_first ? strcmp(opl_uses(&grown), "+OPL2") != 0 : job.at != OPLMOVE_AT_COMPARE)
        oplmove_free(&job);
        grown.folder_bytes = 1536;
        for (int kind = 0; kind < 6; kind++)
        {
            static const enum fault faults[] = {FAULT_NOTHING_DONE, FAULT_DONE, FAULT_LIES, FAULT_HALF};
            for (int at = 1;; at++)
            {
                snprintf(about, sizeof(about), "a settle in a folder that grew, %d, kind %d, call %d", switched_first, kind, at);
                copy_disk(&disk, &grown);
                struct oplmove_io io = io_of(&disk);
                struct oplrec record;
                disk.calls = 0;
                disk.cut = kind < 2 ? at : -1;
                disk.fail_at = kind < 2 ? 0 : at;
                disk.fault = kind < 2 ? FAULT_NOTHING_DONE : faults[kind - 2];
                int status = oplmove_settle(&io, ID, &record);
                int calls = disk.calls;
                expect_let_go(&disk);
                power_on(&disk, kind & 1);
                expect("settled, or once more", status == 0 || kind < 2 || oplmove_unsettled(&io) || calls >= at, 1);
                if (oplmove_unsettled(&io))
                {
                    expect("settled", oplmove_settle(&io, ID, &record), 0);
                }

                expect("nothing held", oplmove_unsettled(&io) || oplmove_holds(&io, "+OPL2"), 0);
                expect("and is over", oplmove_settle(&io, ID, &record), -ENOENT);
                expect("the judge", now_of(&disk, &record, NULL), OPLREC_NOW_ENDED);
                expect("as it says", record.state, switched_first ? OPLREC_DONE : OPLREC_CANCELLED);
                // It may have stayed, by a removal that failed, and is said to be there then.
                int there = find_part(&disk, "+OPL2") != NULL;
                expect("the new one", there, switched_first || (kind >= 2 && there));
                expect("said so", record.removed, there ? OPLREC_THERE : OPLREC_GONE);
                expect_text("OPL's own", opl_uses(&disk), switched_first ? "+OPL2" : "+OPL");
                expect_whole(&disk, &before, "+OPL");
                expect("no rename", has(&disk, "__common", OPLMOVE_RECORD ".part"), 0);
                // Once the folder is small again a job goes on from there, whatever the text beside the record says.
                disk.folder_bytes = 0;
                move_all(&disk, ID2, switched_first ? "+OPL2" : "+OPL", "+OPL3");
                now_of(&disk, &record, NULL);
                expect_text("the next record", record.id, ID2);
                expect("knows the one left", record.left_count, 1 + switched_first);
                if (calls < at)
                {
                    break;
                }
            }
        }
    }

    // Any size it may have: also one that the record's own text makes too big.
    int beside = 0;
    for (int names = 0; names < 60; names++)
    {
        snprintf(about, sizeof(about), "a settle beside %d names", names);
        begin_disk(&disk);
        expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
        STEP_WHILE(job.at != OPLMOVE_AT_COMPARE)
        oplmove_free(&job);
        for (int name = 0; name < names; name++)
        {
            char path[40];
            snprintf(path, sizeof(path), "OPL/n%011d", name);
            put_text(&disk, "__common", path, "x");
        }

        struct oplmove_io io = io_of(&disk);
        struct oplrec record;
        int small = folder_size(&disk, find_part(&disk, "__common"), "OPL") <= OPLMOVE_FOLDER_MAX;
        expect("settled", oplmove_settle(&io, ID, &record), 0);
        expect("nothing held", oplmove_unsettled(&io), 0);
        expect("no part left", has(&disk, "__common", OPLMOVE_RECORD ".part"), 0);
        beside += small && has(&disk, "__common", OPLMOVE_ENDED);
    }

    expect("some that it made too big", beside > 0, 1);

    // The end of an earlier job says nothing of the next one.
    strcpy(about, "another job's end beside the record");
    begin_disk(&disk);
    disk.folder_bytes = 0;
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    STEP_WHILE(job.at != OPLMOVE_AT_COMPARE)
    oplmove_free(&job);
    {
        struct oplmove_io io = io_of(&disk);
        struct oplrec record;
        now_of(&disk, &record, NULL);
        strcpy(record.id, ID2);
        record.state = OPLREC_CANCELLED;
        char text[OPLREC_BYTES];
        oplrec_format(&record, text, sizeof(text));
        put_text(&disk, "__common", OPLMOVE_ENDED, text);
        expect("not settled", oplmove_unsettled(&io), 1);
    }

    // Where a write may have been refused beside the setting, no new file goes there: one could take the setting's room.
    strcpy(about, "a refused switch, and a folder that grew");
    begin_disk(&disk);
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    STEP_WHILE(!has(&disk, "__common", OPLMOVE_SETTING ".part"))
    fault_on(&disk, "rename", OPLMOVE_SETTING, 1, FAULT_HALF);
    disk.fail_on = 1;
    run(&disk);
    disk.fail_on = 0;
    power_on(&disk, 0);
    disk.folder_bytes = 1536;
    disk.changes = 0;
    {
        struct oplmove_io io = io_of(&disk);
        struct oplrec record;
        expect("not yet", oplmove_settle(&io, ID, &record), -EOVERFLOW);
        expect("no new file", has(&disk, "__common", OPLMOVE_ENDED), 0);
        expect("held still", oplmove_unsettled(&io), 1);
        disk.folder_bytes = 0;
        expect("with fewer files", oplmove_settle(&io, ID, &record), 0);
    }

    strcpy(about, "a folder that can't be listed whole");
    begin_disk(&disk);
    disk.no_poison = 1;
    fault_on(&disk, "next", "OPL", 3, FAULT_NOTHING_DONE);
    expect("its names aren't known", begin_move(&disk, ID, "+OPL", "+OPL2"), -EIO);
    strcpy(about, "a folder without its own entry");
    begin_disk(&disk);
    disk.no_dots = 1;
    expect("its size isn't known", begin_move(&disk, ID, "+OPL", "+OPL2"), -EIO);
}

static void test_setting_reads(void)
{
    static const char *const calls[] = {"open", "read"};
    for (int call = 0; call < 2; call++)
    {
        for (int nth = 1; nth < 12; nth++)
        {
            begin_disk(&disk);
            copy_disk(&before, &disk);
            fault_on(&disk, calls[call], OPLMOVE_SETTING, nth, FAULT_NOTHING_DONE);
            int status = begin_move(&disk, ID, "+OPL", "+OPL2");
            snprintf(about, sizeof(about), "%s %d of conf_hdd.cfg fails", calls[call], nth);
            if (status != 0)
            {
                expect("the first is the start's", status, -EACCES);
                expect_let_go(&disk);
                expect("nothing changed", has(&disk, "__common", OPLMOVE_RECORD), 0);
                continue;
            }

            run(&disk);
            if (disk.hits < nth)
            {
                expect("all were tried", nth > 2, 1);
                break;
            }

            expect_whole(&disk, &before, "+OPL");
            if (strcmp(opl_uses(&disk), "+OPL") == 0)
            {
                expect("before the rename", job.record.state, OPLREC_FAILED);
                expect("the setting", job.record.why, OPLMOVE_WHY_SETTING);
                expect("gone", find_part(&disk, "+OPL2") == NULL && job.record.removed == 1, 1);
                continue;
            }

            expect("after it", job.record.state, OPLREC_MOVING);
            expect("the setting", job.record.why, OPLMOVE_WHY_SETTING);
            expect("nothing removed", find_part(&disk, "+OPL2") != NULL, 1);
            struct oplrec record;
            expect("the judge", now_of(&disk, &record, NULL), OPLREC_NOW_SWITCHED);
        }
    }

    // It can't be read any more at all: nothing is removed, settled or switched.
    strcpy(about, "conf_hdd.cfg can't be read any more");
    begin_disk(&disk);
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    STEP_WHILE(job.at != OPLMOVE_AT_SWITCH)

    put(find_part(&disk, "__common"), OPLMOVE_SETTING, OPLMOVE_FILE, "a=1\0", 4);
    run(&disk);
    expect("failed", job.record.state, OPLREC_FAILED);
    expect("not removed", job.record.removed, 0);
    expect("it stays", find_part(&disk, "+OPL2") != NULL, 1);
    struct oplmove_io io = io_of(&disk);
    struct oplrec record;
    expect("not settled", oplmove_settle(&io, ID, &record), -EIO);
    expect("the judge", now_of(&disk, &record, NULL), OPLREC_NOW_UNREAD);
    static struct disk left;
    copy_disk(&left, &disk);
    put_text(&disk, "__common", OPLMOVE_SETTING, CONF);
    expect("once it reads again", now_of(&disk, &record, NULL), OPLREC_NOW_STOPPED);
    expect("settled", oplmove_settle(&io, ID, &record), 0);
    expect("and kept, as OPL may have used it", find_part(&disk, "+OPL2") != NULL && record.removed == OPLREC_KEPT, 1);
    copy_disk(&disk, &left);
    expect("no switch", begin_switch(&disk, ID2, "+OPL", "+OPL"), -EACCES);
    expect("no move", begin_move(&disk, ID2, "+OPL", "+OPL3"), -EACCES);
}

static void test_setting_changed(void)
{
    static const char *const texts[] = {"hdd_partition=+MEDIA\n", "hdd_partition=+OPL2\n", "", "hdd_partition=__system\n",
                                        "hdd_partition=+OPL\nother=2\n"};
    for (int i = 0; i < 5; i++)
    {
        begin_disk(&disk);
        snprintf(about, sizeof(about), "conf_hdd.cfg changed meanwhile, %d", i);
        copy_disk(&before, &disk);
        expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
        STEP_WHILE(job.at != OPLMOVE_AT_SWITCH)

        put_text(&disk, "__common", OPLMOVE_SETTING, texts[i]);
        run(&disk);
        expect("failed", job.record.state, OPLREC_FAILED);
        expect("the setting", job.record.why, OPLMOVE_WHY_SETTING);
        expect("why", job.record.status, i < 2 || i == 4 ? -ESTALE : -EIO);
        // Never the partition conf_hdd.cfg names now, nor any while it isn't sure.
        expect("the new one", find_part(&disk, "+OPL2") != NULL, i != 0 && i != 4);
        expect("said so", job.record.removed, i == 0 || i == 4);
        expect("OPL's old one", same(find_part(&disk, "+OPL"), find_part(&before, "+OPL")), 1);
    }
}

// --- The make ---

static void test_make(void)
{
    for (int leaves = 0; leaves <= 3; leaves++)
    {
        snprintf(about, sizeof(about), "a make that fails and leaves %d", leaves);
        begin_disk(&disk);
        copy_disk(&before, &disk);
        disk.make_fails = 1;
        disk.make_leaves = leaves;
        disk.fail_status = -EFBIG;
        expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
        run(&disk);
        expect("failed", job.record.state, OPLREC_FAILED);
        expect("the make", job.record.why, OPLMOVE_WHY_MAKE);
        expect("its error", job.record.status, -EFBIG);
        expect("the list tells", job.record.removed, leaves == 0);
        expect("nothing removed by the job", find_part(&disk, "+OPL2") != NULL, leaves != 0);
        struct oplrec record;
        expect("the record", now_of(&disk, &record, NULL), OPLREC_NOW_ENDED);
        expect("says the same", memcmp(&record, &job.record, sizeof(record)), 0);
        expect_whole(&disk, &before, "+OPL");
    }

    strcpy(about, "a make the disk took only a part of");
    begin_disk(&disk);
    disk.make_fails = 1;
    disk.fail_status = LOADOUT_HDD_CHANGE_HELD;
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    run(&disk);
    expect("failed", job.record.state, OPLREC_FAILED);
    expect("its error", job.record.status, LOADOUT_HDD_CHANGE_HELD);
    expect("not said to be gone, as it may still come", job.record.removed, 0);
}

static void test_room(void)
{
    // The small partition: 700, 3000, 262145, 900 and 0 bytes in 1, 1, 33, 1 and 0 zones, five more, four folders in 8,
    // and two for the mark of a whole copy.
    for (int more = -1; more <= 0; more++)
    {
        snprintf(about, sizeof(about), "room for %d zones", 51 + more);
        begin_disk(&disk);
        copy_disk(&before, &disk);
        disk.free_zones = (u32)(51 + more);
        expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
        run(&disk);
        expect("the state", job.record.state, more < 0 ? OPLREC_FAILED : OPLREC_DONE);
        expect("the reason", job.record.why, more < 0 ? OPLMOVE_WHY_ROOM : OPLMOVE_WHY_NONE);
        expect("no byte copied without it", disk.files_opened_to_write, more < 0 ? 0 : 5);
        expect("gone", find_part(&disk, "+OPL2") == NULL, more < 0);
        expect_whole(&disk, &before, "+OPL");
    }

    strcpy(about, "zones of no size");
    begin_disk(&disk);
    disk.no_zone = 1;
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    run(&disk);
    expect("failed", job.record.state, OPLREC_FAILED);
    expect("an error", job.record.status, -EIO);

    // 2,000 names of 40 letters take 48 bytes each, twice that at worst: 23 zones more.
    for (int more = -1; more <= 0; more++)
    {
        snprintf(about, sizeof(about), "a folder of many names, %d", more);
        begin_disk(&disk);
        for (int i = 0; i < 2000; i++)
        {
            char path[60];
            snprintf(path, sizeof(path), "ART/%036d.png", i);
            put_file(find_part(&disk, "+OPL"), path, 0);
        }

        disk.free_zones = (u32)(51 + 2000 + 23 + more);
        expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
        run(&disk);
        expect("the state", job.record.state, more < 0 ? OPLREC_FAILED : OPLREC_DONE);
        expect("before a byte", disk.files_opened_to_write, more < 0 ? 0 : 2005);
    }

    strcpy(about, "a partition that fills up all the same");
    begin_disk(&disk);
    disk.short_write = 500;
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    run(&disk);
    expect("failed", job.record.state, OPLREC_FAILED);
    expect("the write", job.record.why, OPLMOVE_WHY_WRITE);
    expect("no room", job.record.status, -ENOSPC);
    expect_text("the file", job.path, "VMC/SLUS_200.01_0.bin");
    strcpy(about, "no room for the mark");
    begin_disk(&disk);
    disk.free_zones = 0;
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    STEP_WHILE(find_part(&disk, "+OPL2") == NULL)
    disk.short_write = 5;
    oplmove_step(&job);
    expect("the write", job.record.why, OPLMOVE_WHY_WRITE);
    expect("no room", job.record.status, -ENOSPC);
    expect_text("the file", job.path, OPLMOVE_MARK);
}

// PFS can lose a small file's bytes without a word: the mark is read back, or a cut later would leave the partition for good.
static void test_mark_lost(void)
{
    begin_disk(&disk);
    fault_on(&disk, "write", OPLMOVE_MARK, 1, FAULT_LIES);
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    run(&disk);
    expect("failed", job.record.state, OPLREC_FAILED);
    expect("the write", job.record.why, OPLMOVE_WHY_WRITE);
    expect_text("the file", job.path, OPLMOVE_MARK);
    expect("gone", find_part(&disk, "+OPL2") == NULL, 1);
}

// The switch was made, and the record can't be written: said so, and the settle ends it.
static void test_record_after_switch(void)
{
    begin_disk(&disk);
    fault_on(&disk, "write", OPLMOVE_RECORD ".part", 3, FAULT_NOTHING_DONE);
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    run(&disk);
    expect("done", job.record.state, OPLREC_DONE);
    expect("refused", job.record.why, OPLMOVE_WHY_REFUSED);
    expect("its error", job.record.status, -EIO);
    struct oplrec record;
    expect("switched", now_of(&disk, &record, NULL), OPLREC_NOW_SWITCHED);

    // No room for it is no refusal, and OPL's setting is well.
    begin_disk(&disk);
    fault_on(&disk, "write", OPLMOVE_RECORD ".part", 3, FAULT_NOTHING_DONE);
    disk.fail_status = -ENOSPC;
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    run(&disk);
    expect("done", job.record.state, OPLREC_DONE);
    expect("the record", job.record.why, OPLMOVE_WHY_RECORD);
    expect("its error", job.record.status, -ENOSPC);

    // The record before the switch: without it nothing is switched, as a settle would take the new partition for unfinished.
    strcpy(about, "the record that says that the switch comes next");
    begin_disk(&disk);
    copy_disk(&before, &disk);
    fault_on(&disk, "write", OPLMOVE_RECORD ".part", 2, FAULT_LIES);
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    run(&disk);
    expect("failed", job.record.state, OPLREC_FAILED);
    expect("gone", find_part(&disk, "+OPL2") == NULL && job.record.removed == OPLREC_GONE, 1);
    expect("the setting untouched", has(&disk, "__common", OPLMOVE_SETTING ".part"), 0);
    expect_whole(&disk, &before, "+OPL");
    expect("ended", now_of(&disk, &record, NULL), OPLREC_NOW_ENDED);
    expect("and no copy", record.ready, 0);

    strcpy(about, "the mark of a whole copy");
    copy_disk(&disk, &before);
    fault_on(&disk, "write", OPLMOVE_WHOLE, 1, FAULT_LIES);
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    run(&disk);
    expect("failed", job.record.state, OPLREC_FAILED);
    expect("why", job.record.why, OPLMOVE_WHY_WRITE);
    expect_text("the file", job.path, OPLMOVE_WHOLE);
    expect("gone", find_part(&disk, "+OPL2") == NULL, 1);

    // What that write does to the partition is seen before anything goes by it.
    for (int kind = 0; kind < 3; kind++)
    {
        snprintf(about, sizeof(about), "the new partition changed by that mark, %d", kind);
        copy_disk(&disk, &before);
        expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
        STEP_WHILE(!job.whole)
        expect("no cancel any more", oplmove_cancel(&job), -EBUSY);
        struct part *made = find_part(&disk, "+OPL2");
        int file = find_node(made, "OPNPS2LD.ELF");
        if (kind == 0)
        {
            made->nodes[file].size--;
        }
        else if (kind == 1)
        {
            free_node(made, file);
        }
        else
        {
            put_text(&disk, "+OPL2", "ART/another.png", "x");
        }

        run(&disk);
        expect("failed", job.record.state, OPLREC_FAILED);
        expect("it isn't the copy", job.record.why, OPLMOVE_WHY_DIFFERS);
        expect("gone", find_part(&disk, "+OPL2") == NULL && job.record.removed == OPLREC_GONE, 1);
        expect_whole(&disk, &before, "+OPL");
    }

    // The new partition is made anew under its name once another program took it away: only its own record speaks for it.
    strcpy(about, "a copy that was kept, and removed");
    copy_disk(&disk, &before);
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    STEP_WHILE(!job.record.ready)
    oplmove_free(&job);
    struct oplmove_io io = io_of(&disk);
    expect("settled", oplmove_settle(&io, ID, &record), 0);
    expect("kept", record.removed, OPLREC_KEPT);
    empty_part(find_part(&disk, "+OPL2"));
    expect("forgotten", oplmove_forget(&io, "+OPL2"), 1);
    expect("its record", now_of(&disk, &record, NULL) == OPLREC_NOW_ENDED && record.left_count == 0 && !record.ready, 1);
    expect("once", oplmove_forget(&io, "+OPL2"), 0);
}

// PFS may find out only as it closes a file that it can't be written.
static void test_close_fails(void)
{
    begin_disk(&disk);
    fault_on(&disk, "close", "OPNPS2LD.ELF", 1, FAULT_DONE);
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    run(&disk);
    expect("failed", job.record.state, OPLREC_FAILED);
    expect("the write", job.record.why, OPLMOVE_WHY_WRITE);
    expect_text("the file", job.path, "OPNPS2LD.ELF");
}

// The record's own rename: nothing is made before the record is on the disk for sure.
static void test_record_rename(void)
{
    for (int fault = FAULT_NOTHING_DONE; fault <= FAULT_LIES; fault++)
    {
        snprintf(about, sizeof(about), "the record's rename goes wrong, %d", fault);
        begin_disk(&disk);
        fault_on(&disk, "rename", OPLMOVE_RECORD, 1, (enum fault)fault);
        expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
        STEP_WHILE(disk.hits == 0)
        int made = fault == FAULT_DONE;
        expect("goes on", job.running, made);
        expect("the reason", job.record.why, made              ? OPLMOVE_WHY_NONE
                                                  : fault == FAULT_LIES ? OPLMOVE_WHY_RECORD
                                                                        : OPLMOVE_WHY_REFUSED);
        run(&disk);
        expect("the new one", find_part(&disk, "+OPL2") != NULL, made);
    }
}

// The name of one OPL left that is gone since, taken again by a move that is stopped: no way back to it.
static void test_name_again(void)
{
    begin_disk(&disk);
    struct oplrec record = job_of(ID2, "+OPL2", "+OPL");
    record.job = OPLREC_MOVE;
    record.state = OPLREC_DONE;
    oplrec_add_left(&record, "+OPL2", "");
    char text[OPLREC_BYTES];
    oplrec_format(&record, text, sizeof(text));
    put_text(&disk, "__common", OPLMOVE_RECORD, text);
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    STEP_WHILE(job.at != OPLMOVE_AT_COPY)
    expect("cancel", oplmove_cancel(&job), 0);
    run(&disk);
    expect("a record", now_of(&disk, &record, NULL), OPLREC_NOW_ENDED);
    expect("none left", record.left_count, 0);
}

// --- What can't be copied ---

static void cant_copy(const char *what, const char *path, int status)
{
    snprintf(about, sizeof(about), "%s", what);
    copy_disk(&before, &disk);
    int begun = begin_move(&disk, ID, "+OPL", "+OPL2");
    expect("begins", begun, 0);
    if (begun != 0)
    {
        return;
    }

    run(&disk);
    expect("failed", job.record.state, OPLREC_FAILED);
    expect("can't copy", job.record.why, OPLMOVE_WHY_CANT_COPY);
    expect("why", job.record.status, status);
    expect_text("which", job.path, path);
    expect("nothing changed", disk.changes, 0);
    expect("no record", has(&disk, "__common", OPLMOVE_RECORD), 0);
    expect("nothing to remove", job.record.removed, 1);
}

static void test_cant_copy(void)
{
    begin_disk(&disk);
    put(find_part(&disk, "+OPL"), "ART/link", OPLMOVE_OTHER, NULL, 0);
    cant_copy("a link", "ART/link", -EINVAL);
    begin_disk(&disk);
    put_file(find_part(&disk, "+OPL"), "APPS/big", 10)->claims = 0x100000000ull;
    cant_copy("a file of 4 GiB", "APPS/big", -EFBIG);
    begin_disk(&disk);
    put_file(find_part(&disk, "+OPL"), "ART/a\\b", 10);
    cant_copy("a name with a slash", "ART/a/b", -EINVAL);
    begin_disk(&disk);
    put(find_part(&disk, "+OPL"), OPLMOVE_MARK, OPLMOVE_FOLDER, NULL, 0);
    cant_copy("a folder in the mark's place", OPLMOVE_MARK, -EINVAL);
    begin_disk(&disk);
    char path[OPLMOVE_PATH_BYTES + 10] = "ART/";
    memset(path + 4, 'n', 252);
    put_file(find_part(&disk, "+OPL"), path, 10);
    path[OPLMOVE_PATH_MAX] = '\0';
    cant_copy("a path of 256 bytes", path, -ENAMETOOLONG);
    begin_disk(&disk);
    char name[OPLMOVE_PATH_BYTES + 40];
    memset(name, 'n', 270);
    name[270] = '\0';
    put_file(find_part(&disk, "+OPL"), name, 10);
    cant_copy("a name too long to be read", "", -ENAMETOOLONG);

    strcpy(about, "just under 4 GiB, which ends early");
    begin_disk(&disk);
    put_file(find_part(&disk, "+OPL"), "APPS/big", 10)->claims = 0xFFFFFFFFull;
    disk.free_zones = 0xFFFFFFFFu;
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    run(&disk);
    expect("failed", job.record.state, OPLREC_FAILED);
    expect("a read that ends early is an error", job.record.why, OPLMOVE_WHY_READ);
    expect_text("which", job.path, "APPS/big");
}

static void test_many_files(void)
{
    strcpy(about, "20,000 files");
    begin_disk(&disk);
    struct part *old = find_part(&disk, "+OPL");
    for (int i = 0; i < 20000; i++)
    {
        char path[60];
        snprintf(path, sizeof(path), "ART/SLUS_%05d_%c.png", i, 'A' + i % 5);
        put_file(old, path, (u32)i % 50);
    }

    copy_disk(&before, &disk);
    move_all(&disk, ID, "+OPL", "+OPL2");
    expect_whole(&disk, &before, "+OPL");
    expect("all of them", job.files, 20005);

    strcpy(about, "more files than the list holds");
    begin_disk(&disk);
    old = find_part(&disk, "+OPL");
    char path[OPLMOVE_PATH_BYTES] = "ART/";
    memset(path + 4, 'n', 240);
    // 24 bytes an entry and 252 a path: 30,394 fill 8 MB.
    for (int i = 0; i < 30500; i++)
    {
        snprintf(path + 244, 12, "%07d", i);
        put(old, path, OPLMOVE_FILE, NULL, 0);
    }

    copy_disk(&before, &disk);
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    run(&disk);
    expect("can't copy", job.record.why, OPLMOVE_WHY_CANT_COPY);
    expect("why", job.record.status, -ENOMEM);
    expect("nothing changed", disk.changes, 0);
}

static void test_listings(void)
{
    static const char *const folders[] = {"", "ART", "APPS/Loadout-Bay"};
    for (int folder = 0; folder < 3; folder++)
    {
        for (int nth = 1; nth < 30; nth++)
        {
            begin_disk(&disk);
            copy_disk(&before, &disk);
            fault_on(&disk, "next", folders[folder], nth, FAULT_NOTHING_DONE);
            snprintf(about, sizeof(about), "entry %d of %s can't be read", nth, folders[folder]);
            expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
            run(&disk);
            if (disk.hits < nth)
            {
                expect("both were tried", nth > 6, 1);
                break;
            }

            expect("failed", job.record.state, OPLREC_FAILED);
            expect("a listing", job.record.why, OPLMOVE_WHY_READ);
            expect("its error", job.record.status, -EIO);
            expect_text("which", job.path, folders[folder]);
            expect("gone", find_part(&disk, "+OPL2") == NULL, 1);
            expect_whole(&disk, &before, "+OPL");
        }
    }
}

// --- The compare ---

static void one_byte(struct disk *on, struct part *made)
{
    (void)on;
    made->nodes[find_node(made, "VMC/SLUS_200.01_0.bin")].data[OPLMOVE_CHUNK] ^= 1; // its last byte
}

static void first_byte(struct disk *on, struct part *made)
{
    (void)on;
    made->nodes[find_node(made, "OPNPS2LD.ELF")].data[0] ^= 1;
}

static void shorter(struct disk *on, struct part *made)
{
    (void)on;
    made->nodes[find_node(made, "ART/SLUS_200.01_COV.png")].size--;
}

static void longer(struct disk *on, struct part *made)
{
    (void)on;
    put(made, "empty", OPLMOVE_FILE, "x", 1);
}

static void missing(struct disk *on, struct part *made)
{
    (void)on;
    take_node(made, find_node(made, "APPS/Loadout-Bay/loadout-bay.elf"));
}

static void one_more(struct disk *on, struct part *made)
{
    (void)on;
    put_file(made, "APPS/more", 5);
}

static void a_folder(struct disk *on, struct part *made)
{
    (void)on;
    put(made, "empty", OPLMOVE_FOLDER, NULL, 0);
}

static void other_name(struct disk *on, struct part *made)
{
    (void)on;
    take_node(made, find_node(made, "empty"));
    put_file(made, "Empty", 0);
}

static void no_mark(struct disk *on, struct part *made)
{
    (void)on;
    take_node(made, find_node(made, OPLMOVE_MARK));
}

static void short_file(struct disk *on, struct part *made)
{
    (void)on;
    struct node *node = &made->nodes[find_node(made, "OPNPS2LD.ELF")];
    node->claims = node->size; // its folder says it is whole
    node->size -= 10;
}

static void in_pieces(struct disk *on, struct part *made)
{
    (void)on;
    made->nodes[find_node(made, "VMC/SLUS_200.01_0.bin")].pieces = 11;
}

static void in_ten_pieces(struct disk *on, struct part *made)
{
    (void)on;
    made->nodes[find_node(made, "VMC/SLUS_200.01_0.bin")].pieces = 10;
}

static void test_compare(void)
{
    static const struct
    {
        const char *what;
        void (*change)(struct disk *on, struct part *made);
        int why;
        const char *path;
    } cases[] = {
        {"the last byte changed", one_byte, OPLMOVE_WHY_DIFFERS, "VMC/SLUS_200.01_0.bin"},
        {"the first byte changed", first_byte, OPLMOVE_WHY_DIFFERS, "OPNPS2LD.ELF"},
        {"a file shorter", shorter, OPLMOVE_WHY_DIFFERS, "ART/SLUS_200.01_COV.png"},
        {"a file longer", longer, OPLMOVE_WHY_DIFFERS, "empty"},
        {"a file missing", missing, OPLMOVE_WHY_DIFFERS, "APPS/Loadout-Bay/loadout-bay.elf"},
        {"a file too many", one_more, OPLMOVE_WHY_DIFFERS, "APPS/more"},
        {"a folder for a file", a_folder, OPLMOVE_WHY_DIFFERS, "empty"},
        {"a name in another case", other_name, OPLMOVE_WHY_DIFFERS, "Empty"},
        {"no mark", no_mark, OPLMOVE_WHY_DIFFERS, OPLMOVE_MARK},
        {"a file that ends early", short_file, OPLMOVE_WHY_DIFFERS, "OPNPS2LD.ELF"},
        {"a card in 11 pieces", in_pieces, OPLMOVE_WHY_PIECES, "VMC/SLUS_200.01_0.bin"},
        {"a card in 10 pieces", in_ten_pieces, OPLMOVE_WHY_NONE, ""},
    };
    for (size_t i = 0; i < sizeof(cases) / sizeof(cases[0]); i++)
    {
        snprintf(about, sizeof(about), "%s", cases[i].what);
        begin_disk(&disk);
        copy_disk(&before, &disk);
        disk.at_compare = cases[i].change;
        expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
        run(&disk);
        int good = cases[i].why == OPLMOVE_WHY_NONE;
        expect("the state", job.record.state, good ? OPLREC_DONE : OPLREC_FAILED);
        expect("the reason", job.record.why, cases[i].why);
        expect_text("which", job.path, cases[i].path);
        expect("gone", find_part(&disk, "+OPL2") == NULL, !good);
        expect_text("OPL", opl_uses(&disk), good ? "+OPL2" : "+OPL");
        expect_whole(&disk, &before, "+OPL");
    }
}

// --- What is refused as a job begins ---

static void refused(const char *what, int status, int expected)
{
    snprintf(about, sizeof(about), "%s", what);
    expect("refused", status, expected);
    expect("not running", job.running, 0);
    expect("nothing changed", disk.changes, 0);
    expect("no memory kept", job.memory == NULL, 1);
    expect_let_go(&disk);
}

static void test_start_refused(void)
{
    begin_disk(&disk);
    refused("a comma in the name", begin_move(&disk, ID, "+OPL", "+O,L"), -EINVAL);
    refused("the same name", begin_move(&disk, ID, "+OPL", "+OPL"), -EINVAL);
    refused("no id", begin_move(&disk, "", "+OPL", "+OPL2"), -EINVAL);
    refused("OPL's own fallback", begin_move(&disk, ID, "+OPL2", "+OPL"), -EINVAL);
    refused("a new one without a +", begin_move(&disk, ID, "+OPL", "OPL2"), -EINVAL);
    refused("an old one without a +", begin_move(&disk, ID, "OPL", "+OPL2"), -EINVAL);
    refused("a name that is taken", begin_move(&disk, ID, "+OPL", "+MEDIA"), -EEXIST);
    refused("another than OPL uses", begin_move(&disk, ID, "+MEDIA", "+OPL2"), -ESTALE);
    refused("in another case", begin_move(&disk, ID, "+opl", "+OPL2"), -ESTALE);
    struct oplmove_io io = io_of(&disk);
    struct oplrec record = job_of(ID, "+OPL", "+OPL2");
    record.mib = 0;
    refused("no size", oplmove_start(&job, &io, &record), -EINVAL);

    static const char *const unsure[] = {"a=1\n", "", "hdd_partition=\n", "hdd_partition=__system\n", "hdd_partition=PP.X\n"};
    for (int i = 0; i < 5; i++)
    {
        put_text(&disk, "__common", OPLMOVE_SETTING, unsure[i]);
        refused("a setting that isn't sure", begin_move(&disk, ID, "+OPL", "+OPL2"), -EACCES);
        refused("nor for a switch", begin_switch(&disk, ID, "+OPL", "+OPL"), -EACCES);
    }

    char big[600];
    memset(big, '#', sizeof(big));
    memcpy(big, "hdd_partition=+OPL\n", 19);
    put(find_part(&disk, "__common"), OPLMOVE_SETTING, OPLMOVE_FILE, big, 512);
    refused("a setting of 512 bytes", begin_move(&disk, ID, "+OPL", "+OPL2"), -EACCES);
    put(find_part(&disk, "__common"), OPLMOVE_SETTING, OPLMOVE_FILE, big, 511);
    refused("one with no room for a longer name", begin_move(&disk, ID, "+OPL", "+OPL2"), -ENOSPC);

    begin_disk(&disk);
    fault_on(&disk, "mount", "__common", 1, FAULT_NOTHING_DONE);
    refused("__common doesn't open", begin_move(&disk, ID, "+OPL", "+OPL2"), -EACCES);
    begin_disk(&disk);
    fault_on(&disk, "read", OPLMOVE_RECORD, 1, FAULT_NOTHING_DONE);
    put_text(&disk, "__common", OPLMOVE_RECORD, "x");
    refused("the record can't be read", begin_move(&disk, ID, "+OPL", "+OPL2"), -EIO);
    fault_on(&disk, "read", OPLMOVE_RECORD, 1, FAULT_NOTHING_DONE);
    disk.no_poison = 1;
    refused("once", begin_move(&disk, ID, "+OPL", "+OPL2"), -EIO);
    fault_on(&disk, "read", OPLMOVE_RECORD, 1, FAULT_NOTHING_DONE);
    expect("nor settled", oplmove_settle(&io, ID, &record), -EIO);
    begin_disk(&disk);
    fault_on(&disk, "listed", "+OPL2", 1, FAULT_NOTHING_DONE);
    refused("the disk's list can't be read", begin_move(&disk, ID, "+OPL", "+OPL2"), -EIO);

    strcpy(about, "no __common at all");
    begin_disk(&disk);
    empty_part(find_part(&disk, "__common"));
    copy_disk(&before, &disk);
    expect("begins, as OPL uses +OPL", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    run(&disk);
    expect("no place for the record", job.record.why, OPLMOVE_WHY_RECORD);
    expect("nothing made", find_part(&disk, "+OPL2") == NULL, 1);
    expect_whole(&disk, &before, "+OPL");
}

// A switch back that the disk refused leaves OPL's setting on room that counts as free. No other job may write there before a
// settle, whatever the first one was, and each cut of that settle, or the switch to where OPL is, keeps the warning.
static void test_after_refused_switch(void)
{
    static struct disk left;
    static struct disk settled;
    begin_disk(&disk);
    move_all(&disk, ID2, "+OPL", "+OPL2");
    copy_disk(&before, &disk);
    expect("begins", begin_switch(&disk, ID, "+OPL2", "+OPL"), 0);
    fault_on(&disk, "rename", OPLMOVE_SETTING, 1, FAULT_HALF);
    disk.fail_on = 1;
    run(&disk);
    expect("not known", job.record.state, OPLREC_MOVING);
    expect("refused", job.record.why, OPLMOVE_WHY_REFUSED);
    power_on(&disk, 0);
    disk.fail_on = 0;
    disk.changes = 0;
    copy_disk(&left, &disk);
    refused("the same switch again", begin_switch(&disk, "third", "+OPL2", "+OPL"), -EBUSY);
    refused("a move", begin_move(&disk, "third", "+OPL2", "+OPL3"), -EBUSY);
    expect_text("OPL's setting stands", opl_uses(&disk), "+OPL2");

    // Nor the record, by a removal of the partition OPL would have gone back to: that would leave OPL no setting.
    struct oplmove_io left_io = io_of(&disk);
    expect("a removal", oplmove_forget(&left_io, "+OPL"), -EBUSY);
    expect_text("OPL's setting stands", opl_uses(&disk), "+OPL2");
    expect("nothing changed", disk.changes, 0);

    strcpy(about, "the switch to where OPL is");
    expect("settles it", begin_switch(&disk, "third", "+OPL2", "+OPL2"), 0);
    expect("done", job.record.state, OPLREC_DONE);
    expect("and says what the settle found", job.record.why, OPLMOVE_WHY_UNSURE);
    expect_text("OPL's setting stands", opl_uses(&disk), "+OPL2");
    expect("then the switch begins", begin_switch(&disk, "third", "+OPL2", "+OPL"), 0);
    run(&disk);
    expect("and is done, and well", job.record.state == OPLREC_DONE && job.record.why == OPLMOVE_WHY_NONE, 1);

    for (int cut = 1; cut < 200; cut++)
    {
        snprintf(about, sizeof(about), "the settle of a refused switch, cut after call %d", cut);
        copy_disk(&disk, &left);
        // The setting's room is not given away here: that is a loss of its own (docs/bay-protocol.md).
        struct part *common = find_part(&disk, "__common");
        common->nodes[find_node(common, OPLMOVE_SETTING)].loose = 0;
        disk.calls = 0;
        disk.cut = cut;
        struct oplmove_io io = io_of(&disk);
        struct oplrec record;
        oplmove_settle(&io, ID, &record);
        int whole = disk.calls <= cut;
        power_on(&disk, cut & 1);
        copy_disk(&settled, &disk);
        if (now_of(&disk, &record, NULL) == OPLREC_NOW_STOPPED)
        {
            expect("again", oplmove_settle(&io, ID, &record), 0);
        }

        expect("ended", now_of(&disk, &record, NULL), OPLREC_NOW_ENDED);
        expect("with the warning", record.why, OPLMOVE_WHY_UNSURE);
        if (whole)
        {
            expect("many cuts", cut > 30, 1);
            break;
        }
    }
}

// A settle that knows of a refused write, cut anywhere: the next one knows it too, by the record's text beside the old one.
static void test_known_stays_known(void)
{
    static struct disk left;
    begin_disk(&disk);
    move_all(&disk, ID2, "+OPL", "+OPL2");
    expect("begins", begin_switch(&disk, ID, "+OPL2", "+OPL"), 0);
    fault_on(&disk, "rename", OPLMOVE_SETTING, 1, FAULT_HALF);
    disk.fail_on = 1;
    run(&disk);
    power_on(&disk, 0);
    disk.fail_on = 0;
    struct part *common = find_part(&disk, "__common");
    common->nodes[find_node(common, OPLMOVE_SETTING)].loose = 0;
    copy_disk(&left, &disk);
    int by_text = 0;
    for (int cut = 1; cut < 200; cut++)
    {
        snprintf(about, sizeof(about), "a settle that knows of the refused write, cut after call %d", cut);
        copy_disk(&disk, &left);
        disk.calls = 0;
        disk.cut = cut;
        struct oplmove_io io = io_of(&disk);
        struct oplrec record;
        oplmove_settle_refused(&io, ID, 1, &record);
        int whole = disk.calls <= cut;
        power_on(&disk, 0);
        struct part *there = find_part(&disk, "__common");
        int beside = find_node(there, OPLMOVE_RECORD ".part");
        int written = beside >= 0 && there->nodes[beside].size > 0;
        int stopped = now_of(&disk, &record, NULL) == OPLREC_NOW_STOPPED;
        if (stopped)
        {
            expect("again", oplmove_settle(&io, ID, &record), 0);
        }

        expect("ended", now_of(&disk, &record, NULL), OPLREC_NOW_ENDED);
        expect("with a warning", record.why == OPLMOVE_WHY_REFUSED || record.why == OPLMOVE_WHY_UNSURE, 1);
        expect("known once it was written", !stopped || written ? record.why : OPLMOVE_WHY_REFUSED, OPLMOVE_WHY_REFUSED);
        by_text += stopped && written;
        if (whole)
        {
            break;
        }
    }

    expect("cuts with the text beside", by_text > 5, 1);
}

// Another program's file, written in __common.
static void write_other(struct disk *disk, const char *path)
{
    struct part *common = find_part(disk, "__common");
    put_text(disk, "__common", path, "\x7f" "ELF, another program's file of some length, longer than OPL's setting is");
    struct node *node = &common->nodes[find_node(common, path)];
    write_over_loose(common, node->id, node->data, node->size);
}

// OPL's setting gone over by another file, after a switch back from +OPL2 that the disk refused.
static void lose_setting(struct disk *disk)
{
    begin_disk(disk);
    move_all(disk, ID2, "+OPL", "+OPL2");
    expect("begins", begin_switch(disk, ID, "+OPL2", "+OPL"), 0);
    fault_on(disk, "rename", OPLMOVE_SETTING, 1, FAULT_HALF);
    disk->fail_on = 1;
    run(disk);
    power_on(disk, 0);
    disk->fail_on = 0;
    write_other(disk, "other.elf");
    disk->changes = 0;
}

// What OPL uses is the partition chosen, on room of its own, whatever is written or removed in __common next.
static void expect_chosen(struct disk *disk, const char *name)
{
    struct oplmove_io io = io_of(disk);
    struct oplrec record;
    expect("not lost", oplmove_lost(&io), 0);
    expect_text("OPL uses it", opl_uses(disk), name);
    enum oplrec_now now = now_of(disk, &record, NULL);
    expect("nothing to settle", now == OPLREC_NOW_ENDED || now == OPLREC_NOW_ELSEWHERE, 1);
    expect("a warning", record.why, OPLMOVE_WHY_UNSURE);
    write_other(disk, "OPL/a");
    struct part *common = find_part(disk, "__common");
    int other = find_node(common, "other.elf");
    if (other >= 0)
    {
        free_node(common, other);
    }

    write_other(disk, "OPL/b");
    write_other(disk, "OPL/c");
    expect_text("it lasts", opl_uses(disk), name);
}

static void test_lost_chosen(void)
{
    static struct disk left;
    static const char *const names[] = {"+OPL2", "+OPL"};
    lose_setting(&disk);
    copy_disk(&left, &disk);
    struct oplmove_io io = io_of(&disk);
    struct oplrec record;
    strcpy(about, "a lost setting");
    expect("lost", oplmove_lost(&io), 1);
    expect("not read", now_of(&disk, &record, NULL), OPLREC_NOW_UNREAD);
    expect("its partitions stay", oplmove_holds(&io, "+OPL") && oplmove_holds(&io, "+OPL2"), 1);
    expect("another may go", oplmove_holds(&io, "+MEDIA"), 0);
    expect("no yes", oplmove_choose(&io, "+OPL2", 0), -ECANCELED);
    expect_let_go(&disk);
    expect("not there", oplmove_choose(&io, "+OPL3", 1), -ENOENT);
    expect_let_go(&disk);
    expect("none of OPL's files", oplmove_choose(&io, "+MEDIA", 1), -ENOENT);
    expect_let_go(&disk);
    expect("not OPL's name", oplmove_choose(&io, "__common", 1), -EINVAL);
    expect("nor this", oplmove_choose(&io, "+O,2", 1), -EINVAL);
    find_part(&disk, "+OPL")->opens = 0;
    expect("one that doesn't open", oplmove_choose(&io, "+OPL", 1), -EINVAL);
    find_part(&disk, "+OPL")->opens = 1;
    expect("nothing changed", disk.changes, 0);
    for (int i = 0; i < 2; i++)
    {
        snprintf(about, sizeof(about), "a lost setting, %s chosen", names[i]);
        copy_disk(&disk, &left);
        expect("chosen", oplmove_choose(&io, names[i], 1), 0);
        expect_let_go(&disk);
        expect("the record", now_of(&disk, &record, NULL) == OPLREC_NOW_ENDED && record.state == (i ? OPLREC_DONE : OPLREC_CANCELLED), 1);
        expect("both there", find_part(&disk, "+OPL") != NULL && find_part(&disk, "+OPL2") != NULL, 1);
        expect("once", oplmove_choose(&io, names[1 - i], 1), -ESTALE);
        expect_chosen(&disk, names[i]);
        expect("a switch works again", begin_switch(&disk, "third", names[i], names[1 - i]), 0);
        run(&disk);
        expect_text("to the other", opl_uses(&disk), names[1 - i]);
    }

    // The blocks count as free again, as the file that took them is gone: the new text lies there, and nothing may free them.
    strcpy(about, "a lost setting on free room");
    begin_disk(&disk);
    move_all(&disk, ID, "+OPL", "+OPL2");
    put_text(&disk, "__common", OPLMOVE_SETTING, "id=x");
    struct part *common = find_part(&disk, "__common");
    common->nodes[find_node(common, OPLMOVE_SETTING)].loose = 1;
    expect("chosen", oplmove_choose(&io, "+OPL2", 1), 0);
    write_other(&disk, "OPL/a");
    write_other(&disk, "OPL/b");
    expect_text("it lasts", opl_uses(&disk), "+OPL2");
    copy_disk(&disk, &left);
    expect("chosen", oplmove_choose(&io, "+OPL2", 1), 0);

    // Lost once more: the file kept before goes, and the new one lasts too.
    strcpy(about, "lost twice");
    common = find_part(&disk, "__common");
    common->nodes[find_node(common, OPLMOVE_SETTING)].loose = 1;
    write_other(&disk, "other2.elf");
    expect("lost", oplmove_lost(&io), 1);
    expect("chosen", oplmove_choose(&io, "+OPL2", 1), 0);
    write_other(&disk, "OPL/d");
    expect_text("it lasts", opl_uses(&disk), "+OPL2");
}

// Each lost file stays: what replaces one frees its blocks, which may be another file's.
static void test_lost_each(void)
{
    begin_disk(&disk);
    move_all(&disk, ID, "+OPL", "+OPL2");
    struct oplmove_io io = io_of(&disk);
    char path[40];
    char text[8];
    for (int i = 1; i <= OPLMOVE_LOST_MAX; i++)
    {
        snprintf(about, sizeof(about), "lost for the %d. time", i);
        snprintf(text, sizeof(text), "id=%d", i);
        put_text(&disk, "__common", OPLMOVE_SETTING, text);
        expect("chosen", oplmove_choose(&io, "+OPL2", 1), 0);
        for (int kept = 1; kept <= i; kept++)
        {
            snprintf(path, sizeof(path), kept == 1 ? OPLMOVE_LOST : OPLMOVE_LOST "%d", kept);
            const struct part *common = find_part(&disk, "__common");
            int at = find_node(common, path);
            snprintf(text, sizeof(text), "id=%d", kept);
            expect("every one is there", at >= 0 && memcmp(common->nodes[at].data, text, 4) == 0, 1);
        }
    }

    strcpy(about, "no name left");
    put_text(&disk, "__common", OPLMOVE_SETTING, "id=x");
    disk.changes = 0;
    expect("no choice", oplmove_choose(&io, "+OPL2", 1), -EEXIST);
    expect("nothing changed", disk.changes, 0);
    expect("lost still", oplmove_lost(&io), 1);
    // One that is gone needs no name.
    struct part *common = find_part(&disk, "__common");
    free_node(common, find_node(common, OPLMOVE_SETTING));
    expect("chosen", oplmove_choose(&io, "+OPL2", 1), 0);
}

// One that is there and can't be read is taken: its room may be another file's.
static void test_lost_unread(void)
{
    static struct disk left;
    static const char *const calls[] = {"open", "read"};
    begin_disk(&left);
    move_all(&left, ID, "+OPL", "+OPL2");
    put_text(&left, "__common", OPLMOVE_LOST, "id=1");
    put_text(&left, "__common", OPLMOVE_SETTING, "id=2");
    struct oplmove_io io = io_of(&disk);
    for (int i = 0; i < 2; i++)
    {
        snprintf(about, sizeof(about), "a kept lost file, its %s fails", calls[i]);
        copy_disk(&disk, &left);
        fault_on(&disk, calls[i], OPLMOVE_LOST, 1, FAULT_NOTHING_DONE);
        disk.fail_on = 1; // for good
        expect("chosen", oplmove_choose(&io, "+OPL2", 1), 0);
        expect_let_go(&disk);
        expect("the next name", has(&disk, "__common", OPLMOVE_LOST) && has(&disk, "__common", OPLMOVE_LOST "2"), 1);
        expect_text("OPL uses it", opl_uses(&disk), "+OPL2");
    }
}

// Two moves, the second one cut after its switch, used by OPL, then its setting lost and OPL's own written: +OPL3 is told, and
// stays among those OPL can go to.
static void test_whole_copy_told(void)
{
    strcpy(about, "a second move's whole copy");
    begin_disk(&disk);
    move_all(&disk, ID, "+OPL", "+OPL2");
    expect("begins", begin_move(&disk, ID2, "+OPL2", "+OPL3"), 0);
    STEP_WHILE(strcmp(opl_uses(&disk), "+OPL3") != 0)
    oplmove_free(&job);
    put_text(&disk, "__common", OPLMOVE_SETTING, "hdd_partition=+OPL\r\n");
    struct oplrec record;
    const char *whole = NULL;
    expect("elsewhere", now_of(&disk, &record, &whole), OPLREC_NOW_ELSEWHERE);
    expect_text("offered", whole != NULL ? whole : "", "+OPL3");
    static const char *const next[] = {"+OPL2", "+OPL3"};
    static struct disk left;
    copy_disk(&left, &disk);
    for (int i = 0; i < 2; i++)
    {
        copy_disk(&disk, &left);
        expect("switch", begin_switch(&disk, "third", "+OPL", next[i]), 0);
        run(&disk);
        expect_text("there", opl_uses(&disk), next[i]);
        expect("and on", begin_switch(&disk, "fourth", next[i], next[1 - i]), 0);
        run(&disk);
        expect_text("to the other", opl_uses(&disk), next[1 - i]);
    }
}

// Without the record only the partition itself can say that it is whole.
static void test_choice_without_record(void)
{
    static struct disk start;
    begin_disk(&start);
    int refusals = 0;
    int whole = 0;
    for (int cut = 0;; cut++)
    {
        copy_disk(&disk, &start);
        disk.calls = 0;
        disk.cut = cut;
        if (begin_move(&disk, ID, "+OPL", "+OPL2") == 0)
        {
            run(&disk);
        }

        int over = disk.calls <= cut;
        snprintf(about, sizeof(about), "a choice without the record, a move cut after call %d", cut);
        power_on(&disk, cut & 1);
        put_text(&disk, "__common", OPLMOVE_SETTING, "id=x");
        put_text(&disk, "__common", OPLMOVE_RECORD, "abc");
        struct oplmove_io io = io_of(&disk);
        int made = find_part(&disk, "+OPL2") != NULL;
        int status = oplmove_choose(&io, "+OPL2", 0);
        if (status == -ECANCELED)
        {
            expect("only a whole one", same(find_part(&disk, "+OPL2"), find_part(&disk, "+OPL")), 1);
            whole++;
        }
        else
        {
            expect("refused, or not there", status == -ENOENT || (made && status == -EACCES), 1);
            refusals += status == -EACCES;
        }

        expect("the old one", oplmove_choose(&io, "+OPL", 0), -ECANCELED);
        if (over)
        {
            expect("the whole one", status, -ECANCELED);
            expect("chosen", oplmove_choose(&io, "+OPL2", 1), 0);
            break;
        }
    }

    expect("many refused", refusals > 20, 1);
    expect("some whole", whole > 5, 1);

    strcpy(about, "a mark that says the copy is whole, of another job");
    put_text(&disk, "__common", OPLMOVE_SETTING, "id=x");
    put_text(&disk, "__common", OPLMOVE_RECORD, "abc");
    struct oplmove_io io = io_of(&disk);
    put_text(&disk, "+OPL2", OPLMOVE_WHOLE, ID2);
    expect("tells nothing", oplmove_choose(&io, "+OPL2", 1), -EACCES);
    put_text(&disk, "+OPL2", OPLMOVE_WHOLE, ID);
    fault_on(&disk, "read", OPLMOVE_WHOLE, 1, FAULT_NOTHING_DONE);
    expect("one that can't be read", oplmove_choose(&io, "+OPL2", 1), -EIO);
    disk.fail_call = NULL;

    // A record that can be read speaks for a partition OPL used, whatever its marks say.
    strcpy(about, "one that OPL left, without the mark of a whole copy");
    copy_disk(&disk, &start);
    move_all(&disk, ID, "+OPL", "+OPL2");
    move_all(&disk, ID2, "+OPL2", "+OPL3");
    struct part *left_one = find_part(&disk, "+OPL2");
    free_node(left_one, find_node(left_one, OPLMOVE_WHOLE));
    put_text(&disk, "__common", OPLMOVE_SETTING, "id=x");
    expect("may be chosen", oplmove_choose(&io, "+OPL2", 0), -ECANCELED);

    // The record speaks for one whose marks it knows, however the switch ended.
    strcpy(about, "a switch made, its record not, and the setting lost");
    copy_disk(&disk, &start);
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    STEP_WHILE(strcmp(opl_uses(&disk), "+OPL2") != 0)
    oplmove_free(&job);
    put_text(&disk, "__common", OPLMOVE_SETTING, "id=x");
    static struct disk left;
    copy_disk(&left, &disk);
    expect("may be chosen", oplmove_choose(&io, "+OPL2", 1), 0);
    struct oplrec record;
    expect("done then", now_of(&disk, &record, NULL) == OPLREC_NOW_ENDED && record.state == OPLREC_DONE, 1);
    expect_text("the way back", record.left[0].name, "+OPL");
    copy_disk(&disk, &left);
    expect("the old one too", oplmove_choose(&io, "+OPL", 1), 0);
    expect("ended", now_of(&disk, &record, NULL) == OPLREC_NOW_ENDED && record.state == OPLREC_CANCELLED, 1);
    expect("the new one kept", record.removed, OPLREC_KEPT);
    expect("OPL may still go there", begin_switch(&disk, ID2, "+OPL", "+OPL2"), 0);
    run(&disk);
    expect_text("and does", opl_uses(&disk), "+OPL2");
}

// A read that fails once must not end the hold of a job that isn't settled.
static void test_hold_reads(void)
{
    static struct disk start;
    begin_disk(&start);
    expect("begins", begin_move(&start, ID, "+OPL", "+OPL2"), 0);
    STEP_WHILE(job.at != OPLMOVE_AT_COMPARE)
    oplmove_free(&job);
    struct oplmove_io io = io_of(&disk);
    for (int at = 1;; at++)
    {
        snprintf(about, sizeof(about), "the hold, call %d fails once", at);
        copy_disk(&disk, &start);
        disk.calls = 0;
        disk.fail_at = at;
        expect("held", oplmove_unsettled(&io), 1);
        int calls = disk.calls;
        expect_let_go(&disk);
        copy_disk(&disk, &start);
        disk.calls = 0;
        disk.fail_at = at;
        expect("its partition too", oplmove_holds(&io, "+OPL2"), 1);
        expect_let_go(&disk);
        if (calls < at && disk.calls < at)
        {
            break;
        }
    }
}

// The choice, cut or refused anywhere: the setting is lost still, or as chosen, and the same choice ends it.
static void test_lost_cuts(void)
{
    static struct disk left;
    static const enum fault faults[] = {FAULT_NOTHING_DONE, FAULT_DONE, FAULT_LIES, FAULT_HALF};
    lose_setting(&disk);
    copy_disk(&left, &disk);
    int ends = 0;
    int cuts = 0;
    for (int kind = 0; kind < 6; kind++)
    {
        for (int at = 1; at < 300; at++)
        {
            snprintf(about, sizeof(about), "a choice, %s %d at call %d", kind < 2 ? "cut" : "fault", kind, at);
            copy_disk(&disk, &left);
            struct oplmove_io io = io_of(&disk);
            disk.calls = 0;
            disk.cut = kind < 2 ? at : -1;
            disk.fail_at = kind < 2 ? 0 : at;
            disk.fault = kind < 2 ? FAULT_NOTHING_DONE : faults[kind - 2];
            int status = oplmove_choose(&io, "+OPL2", 1);
            int whole = disk.calls <= at;
            cuts += !whole;
            power_on(&disk, kind & 1);
            int lost = oplmove_lost(&io);
            expect("lost still, or chosen", lost == 1 || (lost == 0 && strcmp(opl_uses(&disk), "+OPL2") == 0), 1);
            expect("0 only once it stands", status != 0 || lost == 0 || kind < 2, 1);
            expect("again", oplmove_choose(&io, "+OPL2", 1), lost ? 0 : -ESTALE);
            expect("both there", find_part(&disk, "+OPL") != NULL && find_part(&disk, "+OPL2") != NULL, 1);
            expect_chosen(&disk, "+OPL2");
            if (whole)
            {
                ends++;
                break;
            }
        }
    }

    expect("each to its end", ends, 6);
    expect("many", cuts > 300, 1);
}

// What isn't lost, and what is, by the file, the record and the lost one kept.
static void test_what_is_lost(void)
{
    static const struct
    {
        const char *text;
        u32 length;
        int lost;
    } texts[] = {{"hdd_partition=+OPL\r\n", 20, 0}, {"hdd_partition=+Other\n", 21, 0}, {"hdd_partition=a b", 17, 0},
                 {"hdd_partition=", 14, 0}, {"other=1\n", 8, 1}, {"", 0, 1}, {"hdd_partition=+OPL\0", 19, 0},
                 {"\0\0hdd_partition", 15, 0}, {"hdd:\n partition=a b", 19, 0}, {"hdd:\n partition=+OPL2", 21, 0}, {"id=0123456789abcdef\n", 20, 1}, {"\x7f" "ELF\0\0\0", 7, 1}};
    begin_disk(&disk);
    struct oplmove_io io = io_of(&disk);
    struct part *common = find_part(&disk, "__common");
    for (size_t i = 0; i < sizeof(texts) / sizeof(texts[0]); i++)
    {
        snprintf(about, sizeof(about), "OPL's setting, text %d", (int)i);
        put(common, OPLMOVE_SETTING, OPLMOVE_FILE, texts[i].text, texts[i].length);
        expect("lost", oplmove_lost(&io), texts[i].lost);
        expect("may be chosen", oplmove_choose(&io, "+OPL", 0), texts[i].lost ? -ECANCELED : -ESTALE);
    }

    strcpy(about, "OPL's setting, unreadable");
    fault_on(&disk, "read", OPLMOVE_SETTING, 1, FAULT_NOTHING_DONE);
    disk.fail_on = 1;
    expect("not known", oplmove_lost(&io), -EIO);
    expect("no choice", oplmove_choose(&io, "+OPL", 1), -EIO);
    disk.fail_on = 0;
    disk.fail_call = NULL;
    static char longer[600];
    memset(longer, 'x', sizeof(longer));
    put(common, OPLMOVE_SETTING, OPLMOVE_FILE, longer, sizeof(longer));
    expect("too long to know", oplmove_lost(&io), -EIO);

    strcpy(about, "no file, and no record");
    free_node(common, find_node(common, OPLMOVE_SETTING));
    expect("never had one", oplmove_lost(&io), 0);
    expect("no choice", oplmove_choose(&io, "+OPL", 1), -ESTALE);
    put_text(&disk, "__common", OPLMOVE_LOST, "id=x");
    expect("but the lost one, kept by a choice that was cut", oplmove_lost(&io), 1);
    free_node(common, find_node(common, OPLMOVE_LOST));
    strcpy(about, "no file, and a move cut in its copy");
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    STEP_WHILE(job.at != OPLMOVE_AT_COMPARE)
    oplmove_free(&job);
    expect("has none to lose", oplmove_lost(&io), 0);
    expect("but its partitions stay", oplmove_holds(&io, "+OPL2") && oplmove_unsettled(&io), 1);

    strcpy(about, "the unfinished partition");
    put_text(&disk, "__common", OPLMOVE_SETTING, "x");
    expect("lost", oplmove_lost(&io), 1);
    expect("not that one", oplmove_choose(&io, "+OPL2", 1), -EACCES);
    expect("the old one", oplmove_choose(&io, "+OPL", 1), 0);
    struct oplrec record;
    expect("ended", now_of(&disk, &record, NULL) == OPLREC_NOW_ENDED && record.state == OPLREC_CANCELLED && !record.removed, 1);
    expect("nothing removed", find_part(&disk, "+OPL2") != NULL, 1);
    expect("nothing held", oplmove_holds(&io, "+OPL2") || oplmove_unsettled(&io), 0);

    put_text(&disk, "__common", OPLMOVE_SETTING, "x");
    expect("held while it isn't known", oplmove_holds(&io, "+OPL2"), 1);

    strcpy(about, "one left before the last job");
    begin_disk(&disk);
    move_all(&disk, ID, "+OPL", "+OPL2");
    move_all(&disk, ID2, "+OPL2", "+OPL3");
    expect("not held", oplmove_holds(&io, "+OPL"), 0);
    expect("begins", begin_move(&disk, "third", "+OPL3", "+OPL4"), 0);
    STEP_WHILE(job.at != OPLMOVE_AT_COPY)
    oplmove_free(&job);
    expect("held", oplmove_holds(&io, "+OPL"), 1);

    strcpy(about, "no file, and a record of another partition");
    begin_disk(&disk);
    move_all(&disk, ID, "+OPL", "+OPL2");
    common = find_part(&disk, "__common");
    expect("may go", oplmove_holds(&io, "+OPL"), 0);
    static struct disk moved;
    copy_disk(&moved, &disk);
    free_node(common, find_node(common, OPLMOVE_SETTING));
    expect("lost", oplmove_lost(&io), 1);
    expect("the one OPL used stays", oplmove_holds(&io, "+OPL2"), 1);
    expect("chosen", oplmove_choose(&io, "+OPL2", 1), 0);
    expect("ended", now_of(&disk, &record, NULL), OPLREC_NOW_ENDED);
    expect("the record as it was", record.why == OPLMOVE_WHY_NONE && record.state == OPLREC_DONE, 1);

    strcpy(about, "no file, and a record that can't be read");
    copy_disk(&disk, &moved);
    common = find_part(&disk, "__common");
    free_node(common, find_node(common, OPLMOVE_SETTING));
    put_text(&disk, "__common", OPLMOVE_RECORD, "abc");
    expect("lost", oplmove_lost(&io), 1);
    expect("chosen", oplmove_choose(&io, "+OPL2", 1), 0);
    expect_text("OPL uses it", opl_uses(&disk), "+OPL2");
}

// A partition half-made, and no settle yet: a new job would forget it.
static void test_not_settled(void)
{
    begin_disk(&disk);
    strcpy(about, "a move cut");
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    STEP_WHILE(job.at != OPLMOVE_AT_COMPARE)

    oplmove_free(&job);
    expect_let_go(&disk);
    disk.changes = 0;
    refused("a move over one not settled", begin_move(&disk, ID2, "+OPL", "+OPL3"), -EBUSY);
    refused("to the same name", begin_move(&disk, ID2, "+OPL", "+OPL2"), -EBUSY);
    refused("a switch to it", begin_switch(&disk, ID2, "+OPL", "+OPL2"), -EACCES);
    struct oplrec record;
    now_of(&disk, &record, NULL);
    oplrec_add_left(&record, "+OPL5", "");
    char text[OPLREC_BYTES];
    oplrec_format(&record, text, sizeof(text));
    put_text(&disk, "__common", OPLMOVE_RECORD, text);
    fill_small(add_part(&disk, "+OPL5"));
    refused("a switch to another", begin_switch(&disk, ID2, "+OPL", "+OPL5"), -EBUSY);
    empty_part(find_part(&disk, "+OPL2"));
    copy_disk(&before, &disk);
    refused("it was removed by hand", begin_move(&disk, ID2, "+OPL", "+OPL2"), -EBUSY);
    struct oplmove_io io = io_of(&disk);
    expect("settled", oplmove_settle(&io, ID, &record), 0);
    expect("gone", record.removed, 1);
    move_all(&disk, ID2, "+OPL", "+OPL2");
    expect("begins", begin_switch(&disk, ID, "+OPL2", "+OPL"), 0);
    STEP_WHILE(strcmp(opl_uses(&disk), "+OPL") != 0)
    oplmove_free(&job);
    disk.changes = 0;
    refused("one cut after its rename", begin_switch(&disk, "third", "+OPL", "+OPL2"), -EBUSY);
    expect("settled", oplmove_settle(&io, ID, &record), 0);
    expect("done", record.state, OPLREC_DONE);
    expect("then on", begin_switch(&disk, "third", "+OPL", "+OPL2"), 0);
    run(&disk);
    strcpy(about, "both are whole");
    expect_whole(&disk, &before, "+OPL");
}

// --- A switch ---

static void test_switch(void)
{
    strcpy(about, "a switch back, and on again");
    begin_disk(&disk);
    move_all(&disk, ID, "+OPL", "+OPL2");
    save_card(&disk, "+OPL2", &before);
    copy_disk(&before, &disk);
    disk.files_opened_to_write = 0;
    expect("back", begin_switch(&disk, ID2, "+OPL2", "+OPL"), 0);
    run(&disk);
    expect("done", job.record.state, OPLREC_DONE);
    expect("no size", job.record.mib, 0);
    expect_text("OPL uses the old one", opl_uses(&disk), "+OPL");
    struct oplrec record;
    expect("the judge", now_of(&disk, &record, NULL), OPLREC_NOW_ENDED);
    expect("one left", record.left_count, 1);
    expect_text("the bigger one", record.left[0].name, "+OPL2");
    expect("on again", begin_switch(&disk, "third", "+OPL", "+OPL2"), 0);
    run(&disk);
    expect_text("OPL uses the new one", opl_uses(&disk), "+OPL2");
    expect("the judge", now_of(&disk, &record, NULL), OPLREC_NOW_ENDED);
    expect("one left again", record.left_count, 1);
    expect_text("the old one", record.left[0].name, "+OPL");
    expect("nothing copied", disk.files_opened_to_write, 0);
    for (int i = 0; i < 2; i++)
    {
        const char *name = i ? "+OPL" : "+OPL2";
        expect("both as they were", same(find_part(&disk, name), find_part(&before, name)), 1);
    }

    disk.changes = 0;
    refused("another than OPL uses", begin_switch(&disk, ID2, "+OPL", "+OPL2"), -ESTALE);
    refused("one OPL never used", begin_switch(&disk, ID2, "+OPL2", "+MEDIA"), -EACCES);
    find_part(&disk, "+OPL")->opens = 0;
    refused("one that doesn't open", begin_switch(&disk, ID2, "+OPL2", "+OPL"), -EINVAL);
    empty_part(find_part(&disk, "+OPL"));
    refused("one that is gone", begin_switch(&disk, ID2, "+OPL2", "+OPL"), -ENOENT);
    add_part(&disk, "+OPL");
    refused("an empty one", begin_switch(&disk, ID2, "+OPL2", "+OPL"), -ENOENT);
    put_text(&disk, "+OPL", OPLMOVE_MARK, ID2);
    refused("one with only a mark", begin_switch(&disk, ID2, "+OPL2", "+OPL"), -ENOENT);
    put_text(&disk, "__common", OPLMOVE_RECORD, "broken");
    refused("without a record that can be read", begin_switch(&disk, ID2, "+OPL2", "+OPL"), -EACCES);
}

static int waits_after_removal;

static void now_waits(struct disk *disk)
{
    disk->waits = waits_after_removal;
}

// The disk took only a part of the removal, or of an earlier change: the new partition may still go or come, whether its list
// has it or not, and neither the job, the settle nor a choice says that it is gone.
static void test_removal_that_waits(void)
{
    struct oplmove_io io = io_of(&disk);
    struct oplrec record;
    for (int i = 0; i < 6; i++)
    {
        int listed = i % 2;
        snprintf(about, sizeof(about), "%s that waits, the partition %s", i < 2 ? "a cancel's removal" : i < 4 ? "a settle's removal" : "an earlier change", listed ? "listed" : "not listed");
        begin_disk(&disk);
        expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
        STEP_WHILE(job.at != OPLMOVE_AT_COMPARE)
        waits_after_removal = 1;
        disk.after_removal = now_waits;
        if (listed && i < 4)
        {
            fault_on(&disk, "remove_partition", "+OPL2", 1, FAULT_NOTHING_DONE);
            disk.fail_status = LOADOUT_HDD_CHANGE_HELD;
            disk.waits = 1;
        }

        if (i < 2)
        {
            expect("cancel", oplmove_cancel(&job), 0);
            run(&disk);
            record = job.record;
        }
        else
        {
            oplmove_free(&job);
            if (i >= 4)
            {
                disk.waits = 1;
                disk.after_removal = NULL;
                if (!listed)
                {
                    empty_part(find_part(&disk, "+OPL2"));
                }
                else
                {
                    put_text(&disk, "+OPL2", OPLMOVE_MARK, "another");
                }
            }

            expect("settled", oplmove_settle(&io, ID, &record), 0);
        }

        disk.after_removal = NULL;
        expect("cancelled", record.state, OPLREC_CANCELLED);
        expect("not said to be gone", record.removed, 0);
        expect("but that it may still go or come", record.status, LOADOUT_HDD_CHANGE_HELD);
        struct oplrec told;
        disk.fail_call = NULL;
        expect("so says the record", now_of(&disk, &told, NULL) == OPLREC_NOW_ENDED && told.removed == 0
                                         && told.status == LOADOUT_HDD_CHANGE_HELD, 1);
        expect_text("OPL's", opl_uses(&disk), "+OPL");
    }

    strcpy(about, "a removal that fails, and nothing waits");
    begin_disk(&disk);
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    STEP_WHILE(job.at != OPLMOVE_AT_COMPARE)
    fault_on(&disk, "remove_partition", "+OPL2", 1, FAULT_NOTHING_DONE);
    expect("cancel", oplmove_cancel(&job), 0);
    run(&disk);
    expect("left, and it stays", job.record.removed == 0 && job.record.status == 0, 1);
    strcpy(about, "a make that fails while an earlier change waits");
    begin_disk(&disk);
    disk.make_fails = 1;
    disk.fail_status = -EIO;
    disk.waits = 1;
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    run(&disk);
    expect("not said to be gone", job.record.removed, 0);
    expect("its own error", job.record.status, -EIO);
    strcpy(about, "a move that ends before it makes anything");
    begin_disk(&disk);
    disk.waits = 1;
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    expect("cancel", oplmove_cancel(&job), 0);
    run(&disk);
    expect("left nothing", job.record.removed == 1 && job.record.status == 0, 1);

    for (int listed = 0; listed < 2; listed++)
    {
        snprintf(about, sizeof(about), "a lost setting while a change waits, %d", listed);
        begin_disk(&disk);
        expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
        STEP_WHILE(job.at != OPLMOVE_AT_COMPARE)
        oplmove_free(&job);
        put_text(&disk, "__common", OPLMOVE_SETTING, "x");
        if (!listed)
        {
            empty_part(find_part(&disk, "+OPL2"));
        }

        disk.goes = "+OPL";
        expect("not one that goes", oplmove_choose(&io, "+OPL", 1), LOADOUT_HDD_CHANGE_HELD);
        expect("nothing chosen", oplmove_lost(&io), 1);
        disk.goes = NULL;
        disk.waits = 1;
        expect("another", oplmove_choose(&io, "+OPL", 1), 0);
        expect("the record", now_of(&disk, &record, NULL) == OPLREC_NOW_ENDED && record.removed == 0
                                 && record.status == LOADOUT_HDD_CHANGE_HELD && record.why == OPLMOVE_WHY_UNSURE, 1);
    }
}

// A partition that a change the disk still waits with takes away: OPL's setting must never name it.
static void test_switch_to_one_that_goes(void)
{
    strcpy(about, "a switch to a partition that is about to go");
    begin_disk(&disk);
    move_all(&disk, ID, "+OPL", "+OPL2");
    copy_disk(&before, &disk);
    disk.goes = "+OPL";
    expect("refused", begin_switch(&disk, ID2, "+OPL2", "+OPL"), LOADOUT_HDD_CHANGE_HELD);
    expect_let_go(&disk);
    expect_text("OPL stays", opl_uses(&disk), "+OPL2");
    expect("no record of it", same(find_part(&disk, "__common"), find_part(&before, "__common")), 1);
    disk.goes = NULL;
    expect("allowed once it stays", begin_switch(&disk, ID2, "+OPL2", "+OPL"), 0);
    run(&disk);
    expect_text("and made", opl_uses(&disk), "+OPL");
}

// The copy that a cut move left, under the name of one OPL once left: the mark tells.
static void test_switch_mark(void)
{
    strcpy(about, "the mark of a move that didn't finish");
    begin_disk(&disk);
    struct oplrec record = job_of(ID, "+OPL", "+OPL7");
    record.job = OPLREC_MOVE;
    record.state = OPLREC_CANCELLED;
    oplrec_add_left(&record, "+OPL5", "");
    char text[OPLREC_BYTES];
    oplrec_format(&record, text, sizeof(text));
    put_text(&disk, "__common", OPLMOVE_RECORD, text);
    struct part *left = add_part(&disk, "+OPL5");
    fill_small(left);
    put_text(&disk, "+OPL5", OPLMOVE_MARK, ID);
    refused("its mark", begin_switch(&disk, ID2, "+OPL", "+OPL5"), -EACCES);
    put_text(&disk, "+OPL5", OPLMOVE_MARK, ID2);
    expect("another's mark", begin_switch(&disk, ID2, "+OPL", "+OPL5"), 0);
    oplmove_free(&job);
    fault_on(&disk, "read", OPLMOVE_MARK, 1, FAULT_NOTHING_DONE);
    refused("a mark that can't be read", begin_switch(&disk, ID2, "+OPL", "+OPL5"), -EIO);
    // Errors that don't stay in the mount are errors all the same.
    disk.no_poison = 1;
    fault_on(&disk, "read", OPLMOVE_MARK, 1, FAULT_NOTHING_DONE);
    refused("the same, once", begin_switch(&disk, ID2, "+OPL", "+OPL5"), -EIO);
    fault_on(&disk, "next", "", 1, FAULT_NOTHING_DONE);
    refused("a listing that fails", begin_switch(&disk, ID2, "+OPL", "+OPL5"), -EIO);
}

// The switch to where OPL is: only what a cut job left is settled.
static void test_switch_stays(void)
{
    strcpy(about, "a switch to where OPL is");
    begin_disk(&disk);
    disk.changes = 0;
    expect("no record", begin_switch(&disk, ID2, "+OPL", "+OPL"), 0);
    expect("over at once", job.running, 0);
    expect("done", job.record.state, OPLREC_DONE);
    expect("nothing changed", disk.changes, 0);
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    STEP_WHILE(strcmp(opl_uses(&disk), "+OPL2") != 0)

    oplmove_free(&job);
    struct oplrec record;
    expect("cut after the rename", now_of(&disk, &record, NULL), OPLREC_NOW_SWITCHED);
    expect("finish", begin_switch(&disk, ID2, "+OPL2", "+OPL2"), 0);
    expect_let_go(&disk);
    expect("over at once", job.running, 0);
    expect("settled", now_of(&disk, &record, NULL), OPLREC_NOW_ENDED);
    expect_text("the move's own record", record.id, ID);
    disk.changes = 0;
    expect("once more", begin_switch(&disk, ID2, "+OPL2", "+OPL2"), 0);
    expect("nothing to write", disk.changes, 0);
    // The end of the job before is no matter of this one, but for a warning of the disk.
    record.state = OPLREC_FAILED;
    strcpy(record.from, "+OPL2");
    strcpy(record.to, "+OPL3");
    record.left_count = 0;
    record.why = OPLMOVE_WHY_ROOM;
    record.status = -ENOSPC;
    char text[OPLREC_BYTES];
    oplrec_format(&record, text, sizeof(text));
    put_text(&disk, "__common", OPLMOVE_RECORD, text);
    expect("after one that failed", begin_switch(&disk, ID2, "+OPL2", "+OPL2"), 0);
    expect("no reason of its own", job.record.why == OPLMOVE_WHY_NONE && job.record.status == 0, 1);
    record.why = OPLMOVE_WHY_REFUSED;
    record.status = -EIO;
    oplrec_format(&record, text, sizeof(text));
    put_text(&disk, "__common", OPLMOVE_RECORD, text);
    expect("after a refused write", begin_switch(&disk, ID2, "+OPL2", "+OPL2"), 0);
    expect("which is told", job.record.why == OPLMOVE_WHY_REFUSED && job.record.status == -EIO, 1);
}

// OPL on +OPL2, a move to +OPL3 cut in its copy, then conf_hdd.cfg gone: OPL falls back to +OPL.
static void test_fallback(void)
{
    strcpy(about, "the fallback after a cut move");
    begin_disk(&disk);
    move_all(&disk, ID, "+OPL", "+OPL2");
    copy_disk(&before, &disk);
    expect("begins", begin_move(&disk, ID2, "+OPL2", "+OPL3"), 0);
    STEP_WHILE(disk.files_opened_to_write < 8)

    oplmove_free(&job);
    struct part *common = find_part(&disk, "__common");
    take_node(common, find_node(common, OPLMOVE_SETTING));
    struct oplrec record;
    const char *whole = NULL;
    expect("elsewhere", now_of(&disk, &record, &whole), OPLREC_NOW_ELSEWHERE);
    expect_text("the whole one", whole != NULL ? whole : "", "+OPL2");
    struct oplmove_io io = io_of(&disk);
    expect("nothing to settle", oplmove_settle(&io, ID2, &record), -ENOENT);
    disk.changes = 0;
    refused("a switch to the half-made one", begin_switch(&disk, "third", "+OPL", "+OPL3"), -EACCES);
    strcpy(about, "to the whole one");
    expect("a switch", begin_switch(&disk, "third", "+OPL", "+OPL2"), 0);
    run(&disk);
    expect("done", job.record.state, OPLREC_DONE);
    expect_text("OPL uses it", opl_uses(&disk), "+OPL2");
    expect("as it was", same(find_part(&disk, "+OPL2"), find_part(&before, "+OPL2")), 1);
}

static void test_broken_record(void)
{
    strcpy(about, "a record that isn't one");
    begin_disk(&disk);
    put_text(&disk, "__common", OPLMOVE_RECORD, "broken");
    put_text(&disk, "__common", OPLMOVE_RECORD ".bak", "older");
    copy_disk(&before, &disk);
    move_all(&disk, ID, "+OPL", "+OPL2");
    struct part *common = find_part(&disk, "__common");
    int kept = find_node(common, OPLMOVE_RECORD ".bak");
    expect("it is kept", kept >= 0 && common->nodes[kept].size == 6 && memcmp(common->nodes[kept].data, "broken", 6) == 0, 1);

    // Each way its own rename can go wrong: it is there still, or kept.
    for (int fault = FAULT_NOTHING_DONE; fault <= FAULT_LIES; fault++)
    {
        snprintf(about, sizeof(about), "its rename goes wrong, %d", fault);
        copy_disk(&disk, &before);
        fault_on(&disk, "rename", OPLMOVE_RECORD ".bak", 1, (enum fault)fault);
        expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
        run(&disk);
        expect("the state", job.record.state, fault == FAULT_DONE ? OPLREC_DONE : OPLREC_FAILED);
        expect("the reason", job.record.why, fault == FAULT_LIES   ? OPLMOVE_WHY_RECORD
                                                  : fault == FAULT_DONE ? OPLMOVE_WHY_NONE
                                                                        : OPLMOVE_WHY_REFUSED);
        common = find_part(&disk, "__common");
        kept = find_node(common, fault == FAULT_DONE ? OPLMOVE_RECORD ".bak" : OPLMOVE_RECORD);
        expect("it is kept", kept >= 0 && common->nodes[kept].size == 6 && memcmp(common->nodes[kept].data, "broken", 6) == 0,
               1);
    }
}

// Nothing is left behind by a job that is let go of at any step.
static void test_let_go(void)
{
    for (int steps = 0; steps < 60; steps++)
    {
        snprintf(about, sizeof(about), "let go of after %d steps", steps);
        begin_disk(&disk);
        copy_disk(&before, &disk);
        expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
        for (int i = 0; i < steps; i++)
        {
            oplmove_step(&job);
        }

        oplmove_free(&job);
        expect_let_go(&disk);
        expect("no memory kept", job.memory == NULL, 1);
        expect_whole(&disk, &before, "+OPL");
        oplmove_free(&job); // once more does nothing
    }
}

// Whose partition a settle removes, by what is in it.
static void test_settle_whose(void)
{
    for (int i = 0; i < 14; i++)
    {
        snprintf(about, sizeof(about), "a settle, what the partition holds: %d", i);
        begin_disk(&disk);
        struct oplrec record = job_of(ID, "+OPL", "+OPL2");
        record.job = OPLREC_MOVE;
        record.state = OPLREC_MOVING;
        record.before = oplrec_sum(CONF, strlen(CONF));
        char text[OPLREC_BYTES];
        oplrec_format(&record, text, sizeof(text));
        put_text(&disk, "__common", OPLMOVE_RECORD, text);
        struct part *part = add_part(&disk, "+OPL2");
        int removed = 1;
        int status = 0;
        switch (i)
        {
        case 0: // not formatted
            part->opens = 0;
            break;
        case 1: // empty
            break;
        case 2: // the mark cut as it was written
            put_text(&disk, "+OPL2", OPLMOVE_MARK, "");
            break;
        case 3: // its mark, and files
            put_text(&disk, "+OPL2", OPLMOVE_MARK, ID);
            put_file(part, "a", 5);
            break;
        case 4: // another's mark, and files
            put_text(&disk, "+OPL2", OPLMOVE_MARK, ID2);
            put_file(part, "a", 5);
            removed = 0;
            break;
        case 5: // files
            put_file(part, "a", 5);
            removed = 0;
            break;
        case 6: // a longer mark that begins as its own does
            put_text(&disk, "+OPL2", OPLMOVE_MARK, ID "0");
            put_file(part, "a", 5);
            removed = 0;
            break;
        case 7: // it can't be read: no proof
            put_file(part, "a", 5);
            fault_on(&disk, "first", "", 1, FAULT_NOTHING_DONE);
            removed = 0;
            break;
        case 8: // it is in use: that says nothing of it
            fault_on(&disk, "mount", "+OPL2", 1, FAULT_NOTHING_DONE);
            disk.fail_status = -EBUSY;
            status = -EBUSY;
            removed = 0;
            break;
        case 10: // nor its mark
            put_text(&disk, "+OPL2", OPLMOVE_MARK, ID);
            put_file(part, "a", 5);
            fault_on(&disk, "read", OPLMOVE_MARK, 1, FAULT_NOTHING_DONE);
            disk.no_poison = 1;
            removed = 0;
            break;
        case 11:
        case 12:
        case 13: // the mount's own limits say nothing of the partition either
            fault_on(&disk, "mount", "+OPL2", 1, FAULT_NOTHING_DONE);
            disk.fail_status = status = i == 11 ? -ENODEV : i == 12 ? -ENOMEM : -EMFILE;
            removed = 0;
            break;
        case 9: // nor what is in it
            put_file(part, "a", 5);
            fault_on(&disk, "next", "", 1, FAULT_NOTHING_DONE);
            removed = 0;
            break;
        }

        struct oplmove_io io = io_of(&disk);
        expect("the settle", oplmove_settle(&io, ID, &record), status);
        expect_let_go(&disk);
        expect("gone", find_part(&disk, "+OPL2") == NULL, removed);
        expect("said so", record.removed, removed);
        expect("the judge", now_of(&disk, &record, NULL), status == 0 ? OPLREC_NOW_ENDED : OPLREC_NOW_STOPPED);
    }

    // The record's own id may be the one asked with.
    strcpy(about, "a settle with the record's own id");
    begin_disk(&disk);
    expect("begins", begin_move(&disk, ID, "+OPL", "+OPL2"), 0);
    STEP_WHILE(find_part(&disk, "+OPL2") == NULL)

    oplmove_free(&job);
    struct oplrec record;
    expect("stopped", now_of(&disk, &record, NULL), OPLREC_NOW_STOPPED);
    struct oplmove_io io = io_of(&disk);
    expect("another id that is longer", oplmove_settle(&io, ID "0", &record), -ESTALE);
    expect("settled", oplmove_settle(&io, record.id, &record), 0);
}

// Each test in a process of its own, so one that crashes fails alone.
static void test(const char *name, void (*run_test)(void))
{
    fflush(stdout);
    pid_t child = fork();
    if (child == 0)
    {
        failures = 0;
        snprintf(about, sizeof(about), "%s", name);
        run_test();
        free_disk(&disk);
        free_disk(&before);
        fflush(stdout);
        _exit(failures != 0);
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
    test("test_whole_move", test_whole_move);
    test("test_no_setting", test_no_setting);
    test("test_bad_sector", test_bad_sector);
    test("test_bad_texts", test_bad_texts);
    test("test_short_writes", test_short_writes);
    test("test_failing", test_failing);
    test("test_cuts", test_cuts);
    test("test_switch_cuts", test_switch_cuts);
    test("test_settle_cuts", test_settle_cuts);
    test("test_cancel", test_cancel);
    test("test_the_rename", test_the_rename);
    test("test_setting_reads", test_setting_reads);
    test("test_setting_changed", test_setting_changed);
    test("test_make", test_make);
    test("test_room", test_room);
    test("test_close_fails", test_close_fails);
    test("test_mark_lost", test_mark_lost);
    test("test_record_after_switch", test_record_after_switch);
    test("test_refused_write", test_refused_write);
    test("test_flush_once", test_flush_once);
    test("test_after_refused_switch", test_after_refused_switch);
    test("test_known_stays_known", test_known_stays_known);
    test("test_lost_chosen", test_lost_chosen);
    test("test_lost_each", test_lost_each);
    test("test_lost_unread", test_lost_unread);
    test("test_whole_copy_told", test_whole_copy_told);
    test("test_choice_without_record", test_choice_without_record);
    test("test_hold_reads", test_hold_reads);
    test("test_lost_cuts", test_lost_cuts);
    test("test_what_is_lost", test_what_is_lost);
    test("test_refused_once", test_refused_once);
    test("test_cannot_tell", test_cannot_tell);
    test("test_lost_text", test_lost_text);
    test("test_other_refusals", test_other_refusals);
    test("test_not_the_old_name", test_not_the_old_name);
    test("test_big_folder", test_big_folder);
    test("test_record_rename", test_record_rename);
    test("test_name_again", test_name_again);
    test("test_cant_copy", test_cant_copy);
    test("test_many_files", test_many_files);
    test("test_listings", test_listings);
    test("test_compare", test_compare);
    test("test_start_refused", test_start_refused);
    test("test_not_settled", test_not_settled);
    test("test_switch", test_switch);
    test("test_switch_mark", test_switch_mark);
    test("test_switch_to_one_that_goes", test_switch_to_one_that_goes);
    test("test_removal_that_waits", test_removal_that_waits);
    test("test_switch_stays", test_switch_stays);
    test("test_fallback", test_fallback);
    test("test_broken_record", test_broken_record);
    test("test_let_go", test_let_go);
    test("test_settle_whose", test_settle_whose);
    printf("oplmove: %d failure(s)\n", failures);
    return failures != 0;
}
