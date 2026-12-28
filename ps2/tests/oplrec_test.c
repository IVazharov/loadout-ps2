// Tests of oplrec.c built for the PC: `make -C ps2 test`.

#include "oplrec.h"

#include "config.h"

#include <errno.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static int failures;

static void expect(const char *name, int got, int expected)
{
    if (got != expected)
    {
        printf("FAIL %s: %d, expected %d\n", name, got, expected);
        failures++;
    }
}

static void expect_text(const char *name, const char *got, const char *expected)
{
    if (strcmp(got, expected) != 0)
    {
        printf("FAIL %s: [%s], expected [%s]\n", name, got, expected);
        failures++;
    }
}

// --- conf_hdd.cfg ---

static void setting_of(const char *what, const char *text, size_t length, const char *name, const char *rest)
{
    char out[OPLREC_SETTING_BYTES];
    char expected[OPLREC_SETTING_BYTES];
    char read[OPLREC_NAME_BYTES] = "";
    size_t bytes = 0;
    memset(out, 'x', sizeof(out));
    expect(what, oplrec_setting(text, length, name, out, sizeof(out), &bytes), 0);
    out[sizeof(out) - 1] = '\0';
    snprintf(expected, sizeof(expected), "hdd_partition=%s%s", name, rest);
    expect_text(what, out, expected);
    expect(what, (int)bytes, (int)strlen(expected));
    expect(what, config_opl_partition(out, bytes, read, sizeof(read)), 0);
    expect_text(what, read, name);
}

static void setting(const char *what, const char *text, const char *rest)
{
    static const char *const names[] = {"+OPL2", "+OPL10", "+OPL", "+ABCDEFGHIJKLMNOPQRSTUVWXYZ01234"};
    for (size_t i = 0; i < sizeof(names) / sizeof(names[0]); i++)
    {
        setting_of(what, text, strlen(text), names[i], rest);
    }
}

static void test_setting_missing(void)
{
    setting_of("a file that is missing", NULL, 0, "+OPL2", "\r\n");
    setting("an empty file", "", "\r\n");
}

static void test_setting_line_ends(void)
{
    setting("LF", "hdd_partition=+OPL\na=1\n", "\na=1\n");
    setting("CRLF", "hdd_partition=+OPL\r\na=1\r\n", "\r\na=1\r\n");
    setting("no end at the end", "a=1\nb=2", "\na=1\nb=2");
    setting("only the key, no end", "hdd_partition=+OPL", "\r\n");
    setting("one other line, no end", "a=1", "\r\na=1");
    setting("the ends of the file's own first line", "a=1\nb=2\r\n\r\n", "\na=1\nb=2\r\n\r\n");
    setting("an empty first line", "\n\na=1\n", "\n\n\na=1\n");
}

static void test_setting_places(void)
{
    setting("the key third", "a=1\r\nb=2\r\nhdd_partition=+OPL\r\nc=3\r\n", "\r\na=1\r\nb=2\r\nc=3\r\n");
    setting("the key twice", "hdd_partition=+OPL\na=1\nhdd_partition=+OPL3\n", "\na=1\n");
    setting("the key last, no end", "a=1\nhdd_partition=+OPL", "\na=1\n");
    setting("a comment first, and the key in one", "# mine\n#hdd_partition=+X\nhdd_partition=+OPL\n",
            "\n# mine\n#hdd_partition=+X\n");
    setting("spaces before it", "a=1\n \thdd_partition=+OPL\n", "\na=1\n");
    setting("a mark first", "\xEF\xBB\xBFhdd_partition=+OPL\r\na=1\r\n", "\r\na=1\r\n");
    setting("a mark before another key", "\xEF\xBB\xBF" "a=1\n", "\na=1\n");
    setting("only a mark", "\xEF\xBB\xBF", "\r\n");
    setting("no value", "hdd_partition=\na=1\n", "\na=1\n");
    setting("a value OPL can't use", "hdd_partition=__common\nhdd_partition=a,b\n", "\n");
}

static void test_setting_prefix(void)
{
    // "hdd:" then " partition=" is hdd_partition as OPL puts the two together.
    setting("in a prefix block", "hdd:\n partition=+OPL\n size=3\n", "\nhdd:\n size=3\n");
    setting("a comment in the block", "hdd:\n#a=1\n partition=+OPL\n", "\nhdd:\n#a=1\n");
    setting("a prefix that ends", "hdd:\npartition=+OPL\n partition=+OPL\n", "\nhdd:\npartition=+OPL\n partition=+OPL\n");
    setting("another prefix", "eth:\n hdd_partition=+X\n", "\neth:\n hdd_partition=+X\n");
    setting("other keys near it", "hdd_partition2=1\nHDD_PARTITION=2\nxhdd_partition=3\nhdd_partition =4\n",
            "\nhdd_partition2=1\nHDD_PARTITION=2\nxhdd_partition=3\nhdd_partition =4\n");
    setting("a key longer than OPL takes",
            "hdd_partition_that_is_far_too_long_for_opl=+X\n", "\nhdd_partition_that_is_far_too_long_for_opl=+X\n");
    char out[OPLREC_SETTING_BYTES];
    size_t bytes = 0;
    // Once the line that ended the prefix goes, the one after it would name the partition.
    static const char joined[] = "hdd:\nhdd_partition=+OPL\n partition=+X\n";
    expect("lines that would join", oplrec_setting(joined, strlen(joined), "+OPL2", out, sizeof(out), &bytes), -EIO);
    static const char nul[] = "a=1\0b=2\n";
    expect("a NUL in it", oplrec_setting(nul, sizeof(nul) - 1, "+OPL2", out, sizeof(out), &bytes), -EIO);
    static const char prefix[] = "0123456789012345678901234567890123:\n";
    expect("a prefix too long for OPL", oplrec_setting(prefix, strlen(prefix), "+OPL2", out, sizeof(out), &bytes), -EIO);
}

static void test_setting_size(void)
{
    // "hdd_partition=+OPL2" and its LF are 20 bytes.
    char text[600];
    char out[OPLREC_SETTING_BYTES + 1];
    size_t bytes = 0;
    memset(text, 'a', sizeof(text));
    memcpy(text, "#", 1);
    text[490] = '\n';
    memset(out, 'x', sizeof(out));
    expect("511 bytes", oplrec_setting(text, 491, "+OPL2", out, OPLREC_SETTING_BYTES, &bytes), 0);
    expect("511 bytes long", (int)bytes, 511);
    expect("its NUL", out[511], 0);
    expect("nothing past it", out[512], 'x');
    text[490] = 'a';
    text[491] = '\n';
    expect("512 bytes", oplrec_setting(text, 492, "+OPL2", out, OPLREC_SETTING_BYTES, &bytes), -ENOSPC);
    expect("no room for the first line", oplrec_setting("", 0, "+OPL2", out, 20, &bytes), -ENOSPC);
    expect("nor for its NUL", oplrec_setting("", 0, "+OPL2", out, 21, &bytes), -ENOSPC);
    expect("just room", oplrec_setting("", 0, "+OPL2", out, 22, &bytes), 0);
}

static void test_names(void)
{
    static const char *const bad[] = {"", "+A,B", " +OPL", "+OPL ", "+OPL\n", "+OPL\nx", "+O=L\r", "+A/B", "+OPL#",
                                      "+ABCDEFGHIJKLMNOPQRSTUVWXYZ012345"};
    char out[OPLREC_SETTING_BYTES];
    size_t bytes = 0;
    for (size_t i = 0; i < sizeof(bad) / sizeof(bad[0]); i++)
    {
        expect(bad[i], oplrec_setting("a=1\n", 4, bad[i], out, sizeof(out), &bytes), -EINVAL);
        expect(bad[i], oplrec_name_ok(bad[i]), 0);
    }

    expect("no name", oplrec_setting("", 0, NULL, out, sizeof(out), &bytes), -EINVAL);
    expect("no name", oplrec_name_ok(NULL), 0);
    expect("a name", oplrec_name_ok("+OPL2"), 1);
}

// --- The record ---

static struct oplrec sample(int job, int state)
{
    struct oplrec record;
    memset(&record, 0, sizeof(record));
    strcpy(record.id, "5c1e9a025c1e9a02");
    record.job = job;
    strcpy(record.from, "+OPL");
    strcpy(record.to, "+OPL2");
    record.mib = job == OPLREC_MOVE ? 1024 : 0;
    strcpy(record.date, "2027-01-04");
    record.before = 0x2A;
    record.after = 0xFEDCBA98u;
    record.state = state;
    return record;
}

static void round_trip(const char *what, const struct oplrec *record)
{
    char text[OPLREC_BYTES];
    struct oplrec back;
    int length = oplrec_format(record, text, sizeof(text));
    if (length <= 0)
    {
        expect(what, length, 1);
        return;
    }

    expect(what, (int)strlen(text), length);
    expect(what, strcmp(text + length - 7, "\nend=1\n"), 0);
    memset(&back, 'x', sizeof(back));
    expect(what, oplrec_parse(text, (size_t)length, &back), 0);
    expect(what, memcmp(&back, record, sizeof(back)), 0);
}

static void test_record_states(void)
{
    for (int job = OPLREC_MOVE; job <= OPLREC_SWITCH; job++)
    {
        for (int state = OPLREC_MOVING; state <= OPLREC_FAILED; state++)
        {
            struct oplrec record = sample(job, state);
            round_trip("a record", &record);
            record.removed = 1;
            record.why = 7;
            record.status = -28;
            round_trip("a record with its end", &record);
            record.removed = OPLREC_KEPT;
            record.ready = job == OPLREC_MOVE;
            round_trip("a record of a copy that was whole", &record);
            memset(record.date, 0, sizeof(record.date));
            round_trip("a record without a date", &record);
            oplrec_add_left(&record, "+OPL", "2027-01-04");
            oplrec_add_left(&record, "+OPL9", "");
            expect("two left", record.left_count, 2);
            round_trip("a record with those left", &record);
        }
    }
}

static void test_record_text(void)
{
    struct oplrec record = sample(OPLREC_MOVE, OPLREC_DONE);
    oplrec_add_left(&record, "+OPL", "2027-01-04");
    char text[OPLREC_BYTES] = "";
    oplrec_format(&record, text, sizeof(text));
    expect_text("the text", text,
                "id=5c1e9a025c1e9a02\njob=move\nfrom=+OPL\nto=+OPL2\nsize_mb=1024\ndate=2027-01-04\nbefore=0000002a\nafter=fedcba98\n"
                "state=done\nwhy=0\n"
                "status=0\nremoved=0\nleft=+OPL|2027-01-04\nend=1\n");
}

static void test_record_ready(void)
{
    struct oplrec record = sample(OPLREC_MOVE, OPLREC_MOVING);
    record.ready = 1;
    char text[OPLREC_BYTES] = "";
    int length = oplrec_format(&record, text, sizeof(text));
    expect("its line", strstr(text, "\nremoved=0\nready=1\nend=1\n") != NULL, 1);
    struct oplrec out;
    text[length - 8] = '0'; // ready=0 is never written
    expect("no other value", oplrec_parse(text, (size_t)length, &out), -EINVAL);
    text[length - 8] = '2';
    expect("nor this", oplrec_parse(text, (size_t)length, &out), -EINVAL);
    record.job = OPLREC_SWITCH;
    expect("a switch copies nothing", oplrec_format(&record, text, sizeof(text)), -EINVAL);
}

static void test_record_cut(void)
{
    struct oplrec record = sample(OPLREC_MOVE, OPLREC_DONE);
    record.ready = 1;
    oplrec_add_left(&record, "+OPL", "2027-01-04");
    char text[OPLREC_BYTES] = "";
    int length = oplrec_format(&record, text, sizeof(text));
    expect("a length", length > 100, 1);
    if (length <= 100)
    {
        return;
    }

    struct oplrec out;
    struct oplrec zero;
    memset(&zero, 0, sizeof(zero));
    for (int i = 0; i < length; i++)
    {
        memset(&out, 'x', sizeof(out));
        expect("cut short", oplrec_parse(text, (size_t)i, &out), -EINVAL);
        expect("and nothing given", memcmp(&out, &zero, sizeof(out)), 0);
        char kept = text[i];
        text[i] = '\0';
        expect("a NUL in it", oplrec_parse(text, (size_t)length, &out), -EINVAL);
        text[i] = kept;
    }

    for (size_t size = 0; size <= (size_t)length; size++)
    {
        char small[OPLREC_BYTES];
        expect("no room", oplrec_format(&record, small, size), -ENOSPC);
    }
}

static void refused(const char *what, const char *from, const char *to)
{
    struct oplrec record = sample(OPLREC_MOVE, OPLREC_DONE);
    oplrec_add_left(&record, "+OPL", "2027-01-04");
    char text[OPLREC_BYTES * 2] = "";
    oplrec_format(&record, text, OPLREC_BYTES);
    char *at = strstr(text, from);
    if (at == NULL)
    {
        printf("FAIL %s: no [%s] in the record\n", what, from);
        failures++;
        return;
    }

    char changed[OPLREC_BYTES * 2];
    snprintf(changed, sizeof(changed), "%.*s%s%s", (int)(at - text), text, to, at + strlen(from));
    struct oplrec out;
    expect(what, oplrec_parse(changed, strlen(changed), &out), -EINVAL);
}

static void test_record_refused(void)
{
    refused("a key it doesn't know", "why=0\n", "why=0\nmenu=1\n");
    refused("a key twice", "why=0\n", "why=0\nwhy=0\n");
    refused("a key missing", "why=0\n", "");
    refused("keys in another order", "why=0\nstatus=0\n", "status=0\nwhy=0\n");
    refused("no end=1", "end=1\n", "");
    refused("another end", "end=1", "end=2");
    refused("more after it", "end=1\n", "end=1\n\n");
    refused("CRLF", "job=move\n", "job=move\r\n");
    refused("a job it doesn't know", "job=move", "job=copy");
    refused("a state it doesn't know", "state=done", "state=menus");
    refused("a number with a zero first", "size_mb=1024", "size_mb=01024");
    refused("a number too big", "size_mb=1024", "size_mb=99999999999");
    refused("not a number", "size_mb=1024", "size_mb=1k");
    refused("removed is 0 to 2", "removed=0", "removed=3");
    refused("a status above 0", "status=0", "status=5");
    refused("a name OPL can't use", "to=+OPL2", "to=+O,L");
    refused("no name", "to=+OPL2", "to=");
    refused("to where it was", "to=+OPL2", "to=+OPL");
    refused("no id", "id=5c1e9a025c1e9a02", "id=");
    refused("an id too long", "id=5c", "id=55c");
    refused("an id with a line in it", "id=5c", "id=5|");
    refused("a date that isn't one", "date=2027-01-04", "date=04.01.2027");
    refused("a date too long", "date=2027-01-04", "date=2027-01-041");
    refused("a sum in capitals", "after=fedcba98", "after=FEDCBA98");
    refused("a sum cut short", "before=0000002a", "before=2a");
    refused("left without a bar", "left=+OPL|", "left=+OPL");
    refused("left without a name", "left=+OPL|", "left=|");
    refused("left twice", "end=1", "left=+OPL|\nend=1");
    struct oplrec out;
    expect("no text", oplrec_parse("", 0, &out), -EINVAL);
    char big[OPLREC_BYTES + 100];
    memset(big, 'a', sizeof(big));
    expect("far too long", oplrec_parse(big, sizeof(big), &out), -EINVAL);

    // What it wouldn't read back it doesn't write.
    char text[OPLREC_BYTES];
    struct oplrec record = sample(OPLREC_MOVE, OPLREC_DONE);
    record.state = 0;
    expect("no state", oplrec_format(&record, text, sizeof(text)), -EINVAL);
    record = sample(3, OPLREC_DONE);
    expect("no job", oplrec_format(&record, text, sizeof(text)), -EINVAL);
    record = sample(OPLREC_MOVE, OPLREC_DONE);
    strcpy(record.id, "a\nb");
    expect("a line in the id", oplrec_format(&record, text, sizeof(text)), -EINVAL);
}

static void test_left(void)
{
    struct oplrec record = sample(OPLREC_MOVE, OPLREC_DONE);
    for (int i = 0; i < 9; i++)
    {
        char name[OPLREC_NAME_BYTES];
        snprintf(name, sizeof(name), "+OPL_ABCDEFGHIJKLMNOPQRSTUVWXY_%d", i);
        oplrec_add_left(&record, name, "2027-01-04");
    }

    expect("the ninth drops one", record.left_count, OPLREC_LEFT_MAX);
    expect_text("the newest first", record.left[0].name, "+OPL_ABCDEFGHIJKLMNOPQRSTUVWXY_8");
    expect_text("the oldest gone", record.left[7].name, "+OPL_ABCDEFGHIJKLMNOPQRSTUVWXY_1");
    strcpy(record.from, "+ABCDEFGHIJKLMNOPQRSTUVWXYZ01234");
    strcpy(record.to, "+BBCDEFGHIJKLMNOPQRSTUVWXYZ01234");
    record.mib = 32768;
    record.status = -2147483647 - 1;
    record.why = 99;
    record.removed = OPLREC_KEPT;
    record.ready = 1;
    round_trip("the longest record", &record);

    oplrec_add_left(&record, "+OPL_ABCDEFGHIJKLMNOPQRSTUVWXY_4", "2028-02-02");
    expect("each once", record.left_count, OPLREC_LEFT_MAX);
    expect_text("again the newest", record.left[0].name, "+OPL_ABCDEFGHIJKLMNOPQRSTUVWXY_4");
    expect_text("with its new date", record.left[0].date, "2028-02-02");
    expect_text("the oldest stays then", record.left[7].name, "+OPL_ABCDEFGHIJKLMNOPQRSTUVWXY_1");

    expect("one that isn't there", oplrec_forget(&record, "+OPL"), 0);
    expect("in another case", oplrec_forget(&record, "+opl_ABCDEFGHIJKLMNOPQRSTUVWXY_4"), 0);
    expect("one forgotten", oplrec_forget(&record, "+OPL_ABCDEFGHIJKLMNOPQRSTUVWXY_7"), 1);
    expect("one less", record.left_count, 7);
    expect_text("the next in its place", record.left[2].name, "+OPL_ABCDEFGHIJKLMNOPQRSTUVWXY_6");
    round_trip("after it", &record);
}

// --- What the record and OPL's setting say together ---

#define PLACES 7
static const char *const places[] = {"+OPL", "+OPL2", "+OPL3", "+opl2", "+opl", "", NULL};

// Whose text conf_hdd.cfg holds after a job that was cut.
static void test_knows(void)
{
    static const char before[] = "a=1\nhdd_partition=+OPL\n";
    static const char after[] = "hdd_partition=+OPL2\na=1\n";
    expect("the CRC-32", (int)oplrec_sum("123456789", 9), (int)0xCBF43926u);
    expect("no text", (int)oplrec_sum(NULL, 0), 0);
    struct oplrec record = sample(OPLREC_MOVE, OPLREC_MOVING);
    record.before = oplrec_sum(before, strlen(before));
    record.after = oplrec_sum(after, strlen(after));
    expect("before", oplrec_knows(&record, "+OPL", before, strlen(before)), 1);
    expect("after", oplrec_knows(&record, "+OPL2", after, strlen(after)), 1);
    expect("another text", oplrec_knows(&record, "+OPL", before + 1, strlen(before) - 1), 0);
    expect("another after", oplrec_knows(&record, "+OPL2", before, strlen(before)), 0);
    expect("OPL's own line", oplrec_knows(&record, "+OPL", "hdd_partition=+OPL\r\n", 20), 1);
    expect("with another end", oplrec_knows(&record, "+OPL", "hdd_partition=+OPL\n", 19), 0);
    expect("for another name", oplrec_knows(&record, "+OPL2", "hdd_partition=+OPL\r\n", 20), 0);
    expect("no file", oplrec_knows(&record, "+OPL", NULL, 0), 0);
    expect("elsewhere", oplrec_knows(&record, "+OPL3", "x", 1), 1);
    record.before = 0;
    expect("no file then", oplrec_knows(&record, "+OPL", NULL, 0), 1);
    record.state = OPLREC_DONE;
    expect("over", oplrec_knows(&record, "+OPL2", "x", 1), 1);
}

static void test_judge(void)
{
    const char *whole = "x";
    expect("no record", oplrec_judge(NULL, "+OPL", &whole), OPLREC_NOW_NONE);
    expect("offers nothing", whole == NULL, 1);
    expect("no record, OPL's partition not known", oplrec_judge(NULL, NULL, &whole), OPLREC_NOW_UNREAD);
    static const enum oplrec_now moving[PLACES] = {
        OPLREC_NOW_STOPPED, OPLREC_NOW_SWITCHED, OPLREC_NOW_ELSEWHERE, OPLREC_NOW_ELSEWHERE, OPLREC_NOW_ELSEWHERE,
        OPLREC_NOW_ELSEWHERE, OPLREC_NOW_UNREAD};
    static const enum oplrec_now done[PLACES] = {
        OPLREC_NOW_ELSEWHERE, OPLREC_NOW_ENDED, OPLREC_NOW_ELSEWHERE, OPLREC_NOW_ELSEWHERE, OPLREC_NOW_ELSEWHERE,
        OPLREC_NOW_ELSEWHERE, OPLREC_NOW_UNREAD};
    static const enum oplrec_now undone[PLACES] = {
        OPLREC_NOW_ENDED, OPLREC_NOW_ELSEWHERE, OPLREC_NOW_ELSEWHERE, OPLREC_NOW_ELSEWHERE, OPLREC_NOW_ELSEWHERE,
        OPLREC_NOW_ELSEWHERE, OPLREC_NOW_UNREAD};
    for (int job = OPLREC_MOVE; job <= OPLREC_SWITCH; job++)
    {
        for (int state = OPLREC_MOVING; state <= OPLREC_FAILED; state++)
        {
            struct oplrec record = sample(job, state);
            const enum oplrec_now *expected = state == OPLREC_MOVING ? moving : state == OPLREC_DONE ? done : undone;
            for (int i = 0; i < PLACES; i++)
            {
                whole = "x";
                expect("the judge", oplrec_judge(&record, places[i], &whole), expected[i]);
                expect("the judge alone", oplrec_judge(&record, places[i], NULL), expected[i]);
                if (expected[i] != OPLREC_NOW_ELSEWHERE)
                {
                    expect("nothing offered", whole == NULL, 1);
                    continue;
                }

                expect_text("what was whole", whole != NULL ? whole : "", state == OPLREC_DONE ? "+OPL2" : "+OPL");
                expect("never a move's that isn't done",
                       job == OPLREC_MOVE && state != OPLREC_DONE && whole != NULL && strcmp(whole, "+OPL2") == 0, 0);
                // One cut after its copy was whole: OPL may have used that one last. Once settled it is among those OPL left.
                record.ready = job == OPLREC_MOVE;
                oplrec_judge(&record, places[i], &whole);
                expect_text("a whole copy", whole != NULL ? whole : "", state == OPLREC_DONE || (record.ready && state == OPLREC_MOVING) ? "+OPL2" : "+OPL");
                record.ready = 0;
            }
        }
    }
}

static void test_may_switch(void)
{
    static const char *const names[] = {"+OPL", "+OPL2", "+OPL7", "+OPL9", "+opl7", "+opl2", ""};
    for (int job = OPLREC_MOVE; job <= OPLREC_SWITCH; job++)
    {
        for (int state = OPLREC_MOVING; state <= OPLREC_FAILED; state++)
        {
            struct oplrec record = sample(job, state);
            oplrec_add_left(&record, "+OPL7", "");
            for (int uses = 0; uses < PLACES; uses++)
            {
                for (int name = 0; name < 7; name++)
                {
                    int expected = 0;
                    if (places[uses] != NULL && names[name][0] != '\0')
                    {
                        expected = strcmp(places[uses], names[name]) == 0 || name == 0 || name == 2
                                   || (name == 1 && (job == OPLREC_SWITCH || state == OPLREC_DONE));
                    }

                    if (oplrec_may_switch(&record, places[uses], names[name]) != expected)
                    {
                        printf("FAIL may switch: job %d state %d uses %s name %s, expected %d\n", job, state,
                               places[uses] != NULL ? places[uses] : "(null)", names[name], expected);
                        failures++;
                    }
                }
            }
        }
    }

    // A name OPL left once, taken again by a move that didn't finish.
    struct oplrec record = sample(OPLREC_MOVE, OPLREC_CANCELLED);
    oplrec_add_left(&record, "+OPL2", "");
    expect("a new partition with an old name", oplrec_may_switch(&record, "+OPL", "+OPL2"), 0);
    record.ready = 1;
    expect("one whose copy was whole", oplrec_may_switch(&record, "+OPL", "+OPL2"), 1);
    expect("no record: where OPL is", oplrec_may_switch(NULL, "+OPL", "+OPL"), 1);
    expect("no record: elsewhere", oplrec_may_switch(NULL, "+OPL", "+OPL2"), 0);
    expect("no record, not known", oplrec_may_switch(NULL, NULL, "+OPL"), 0);
}

static void test_is_ours(void)
{
    static const char *const marks[] = {NULL, "5c1e9a025c1e9a02", "5c1e9a025c1e9a03", ""};
    for (int job = OPLREC_MOVE; job <= OPLREC_SWITCH; job++)
    {
        for (int state = OPLREC_MOVING; state <= OPLREC_FAILED; state++)
        {
            struct oplrec record = sample(job, state);
            for (int i = 0; i < PLACES * 2 * 2 * 4; i++)
            {
                const char *uses = places[i % PLACES];
                int opens = i / PLACES % 2;
                int empty = i / (PLACES * 2) % 2;
                int mark = i / (PLACES * 4);
                int expected = job == OPLREC_MOVE && state == OPLREC_MOVING && uses != NULL && strcmp(uses, "+OPL") == 0
                               && (!opens || empty || mark == 1);
                expect("is ours", oplrec_is_ours(&record, uses, opens, marks[mark], empty), expected);
                record.ready = 1;
                expect("OPL may have used it", oplrec_is_ours(&record, uses, opens, marks[mark], empty), 0);
                record.ready = 0;
            }
        }
    }

    expect("no record", oplrec_is_ours(NULL, "+OPL", 0, NULL, 1), 0);
}

static void take(const char *what, const struct oplrec *old, const char *uses, const char *expected)
{
    struct oplrec record = sample(OPLREC_MOVE, OPLREC_MOVING);
    oplrec_add_left(&record, "+GONE", "");
    oplrec_take_over(&record, old, uses);
    char text[OPLREC_BYTES] = "";
    for (int i = 0; i < record.left_count; i++)
    {
        size_t used = strlen(text);
        snprintf(text + used, sizeof(text) - used, "%s|%s ", record.left[i].name, record.left[i].date);
    }

    expect_text(what, text, expected);
}

static void test_take_over(void)
{
    take("no old record", NULL, "+OPL", "");
    struct oplrec old = sample(OPLREC_MOVE, OPLREC_DONE);
    oplrec_add_left(&old, "+OPL0", "2026-12-01");
    oplrec_add_left(&old, "+OPL", "2027-01-04");
    take("after a move that is done", &old, "+OPL2", "+OPL|2027-01-04 +OPL0|2026-12-01 ");
    take("OPL is back where it was", &old, "+OPL", "+OPL2| +OPL0|2026-12-01 ");
    old = sample(OPLREC_MOVE, OPLREC_FAILED);
    oplrec_add_left(&old, "+OPL0", "2026-12-01");
    take("after one that failed", &old, "+OPL", "+OPL0|2026-12-01 ");
    take("failed, and OPL elsewhere", &old, "+OPL0", "+OPL| ");
    old.state = OPLREC_MOVING;
    take("cut after its switch, not settled", &old, "+OPL2", "+OPL|2027-01-04 +OPL0|2026-12-01 ");
    take("cut before it", &old, "+OPL", "+OPL0|2026-12-01 ");
    old.ready = 1;
    take("its copy whole, and OPL elsewhere", &old, "+OPL3", "+OPL2|2027-01-04 +OPL| +OPL0|2026-12-01 ");
    take("OPL gone back to the first of them", &old, "+OPL0", "+OPL2|2027-01-04 +OPL| ");
}

int main(void)
{
    test_setting_missing();
    test_setting_line_ends();
    test_setting_places();
    test_setting_prefix();
    test_setting_size();
    test_names();
    test_record_states();
    test_record_text();
    test_record_cut();
    test_record_refused();
    test_left();
    test_knows();
    test_judge();
    test_record_ready();
    test_may_switch();
    test_is_ours();
    test_take_over();
    printf("oplrec: %d failure(s)\n", failures);
    return failures != 0;
}
