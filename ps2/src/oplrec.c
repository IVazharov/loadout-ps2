#include "oplrec.h"

#include "config.h"

#include <errno.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#define KEY "hdd_partition"
// OPL's own size for a key and a prefix (config.c).
#define OPL_KEY_BYTES 32

int oplrec_name_ok(const char *name)
{
    char line[80];
    char read[OPLREC_NAME_BYTES];
    if (name == NULL)
    {
        return 0;
    }

    int length = snprintf(line, sizeof(line), KEY "=%s", name);
    return length > 0 && (size_t)length < sizeof(line) && config_opl_partition(line, (size_t)length, read, sizeof(read)) == 0
           && strcmp(read, name) == 0;
}

// Whether OPL reads the line (n bytes, without its line end) as hdd_partition, by config_opl_partition's rules; prefix is
// the one its lines before left, and gets the one this line leaves. oplrec_setting asks config_opl_partition itself about
// the text it made, so a line the two read differently is never a wrong partition.
static int names_partition(const char *line, size_t n, char *prefix)
{
    if (n > 0 && line[0] == '#')
    {
        return 0;
    }

    const char *equals = memchr(line, '=', n);
    if (equals == NULL)
    {
        const char *colon = memchr(line, ':', n);
        if (colon != NULL && colon != line)
        {
            snprintf(prefix, OPL_KEY_BYTES, "%.*s", (int)(colon - line), line);
        }

        return 0;
    }

    if (line[0] != ' ' && line[0] != '\t')
    {
        prefix[0] = '\0';
    }

    const char *key = line;
    while (*key == ' ' || *key == '\t')
    {
        key++;
    }

    char composed[OPL_KEY_BYTES * 2];
    if (equals - key >= OPL_KEY_BYTES)
    {
        return 0;
    }

    snprintf(composed, sizeof(composed), "%s%s%.*s", prefix, prefix[0] != '\0' ? "_" : "", (int)(equals - key), key);
    return strcmp(composed, KEY) == 0;
}

int oplrec_setting(const char *text, size_t length, const char *name, char *out, size_t size, size_t *out_length)
{
    *out_length = 0;
    if (!oplrec_name_ok(name))
    {
        return -EINVAL;
    }

    const char *first = length > 0 ? memchr(text, '\n', length) : NULL;
    const char *line_end = first != NULL && (first == text || first[-1] != '\r') ? "\n" : "\r\n";
    int used = snprintf(out, size, KEY "=%s%s", name, line_end);
    if (used < 0 || (size_t)used >= size)
    {
        return -ENOSPC;
    }

    size_t at = (size_t)used;
    char prefix[OPL_KEY_BYTES] = "";
    size_t i = length >= 3 && memcmp(text, "\xEF\xBB\xBF", 3) == 0 ? 3 : 0;
    while (i < length)
    {
        const char *line = text + i;
        const char *end = memchr(line, '\n', length - i);
        size_t whole = end != NULL ? (size_t)(end - line) + 1 : length - i;
        i += whole;
        if (names_partition(line, end != NULL ? whole - 1 : whole, prefix))
        {
            continue;
        }

        if (whole >= size - at)
        {
            return -ENOSPC;
        }

        memcpy(out + at, line, whole);
        at += whole;
    }

    out[at] = '\0';
    char read[OPLREC_NAME_BYTES];
    if (config_opl_partition(out, at, read, sizeof(read)) != 0 || strcmp(read, name) != 0)
    {
        return -EIO;
    }

    *out_length = at;
    return 0;
}

// --- The record ---

u32 oplrec_sum(const char *text, size_t length)
{
    u32 crc = 0xFFFFFFFFu;
    for (size_t i = 0; i < length; i++)
    {
        crc ^= (u8)text[i];
        for (int bit = 0; bit < 8; bit++)
        {
            crc = crc >> 1 ^ ((crc & 1) != 0 ? 0xEDB88320u : 0);
        }
    }

    return length > 0 ? ~crc : 0;
}

int oplrec_knows(const struct oplrec *record, const char *uses, const char *text, size_t length)
{
    int at_from = strcmp(uses, record->from) == 0;
    if (record->state != OPLREC_MOVING || (!at_from && strcmp(uses, record->to) != 0)
        || oplrec_sum(text, length) == (at_from ? record->before : record->after))
    {
        return 1;
    }

    char line[OPLREC_NAME_BYTES + sizeof(KEY) + 4];
    int written = snprintf(line, sizeof(line), KEY "=%s\r\n", uses);
    return (size_t)written == length && memcmp(line, text, length) == 0;
}

static const char *const jobs[] = {NULL, "move", "switch"};
static const char *const states[] = {NULL, "moving", "done", "cancelled", "failed"};

static int id_ok(const char *id)
{
    size_t length = strspn(id, "0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ");
    return length > 0 && length < OPLREC_ID_BYTES && id[length] == '\0';
}

// Empty, or in the form of 2027-01-04.
static int date_ok(const char *date)
{
    if (date[0] == '\0')
    {
        return 1;
    }

    for (int i = 0; i < OPLREC_DATE_BYTES - 1; i++)
    {
        if (i == 4 || i == 7 ? date[i] != '-' : date[i] < '0' || date[i] > '9')
        {
            return 0;
        }
    }

    return date[OPLREC_DATE_BYTES - 1] == '\0';
}

static int record_ok(const struct oplrec *record)
{
    if (!id_ok(record->id) || record->job < OPLREC_MOVE || record->job > OPLREC_SWITCH || !oplrec_name_ok(record->from)
        || !oplrec_name_ok(record->to) || strcmp(record->from, record->to) == 0 || !date_ok(record->date)
        || record->state < OPLREC_MOVING || record->state > OPLREC_FAILED || record->why < 0 || record->why > 99
        || record->status > 0 || record->removed < OPLREC_THERE || record->removed > OPLREC_KEPT || record->ready < 0
        || record->ready > (record->job == OPLREC_MOVE) || record->left_count < 0
        || record->left_count > OPLREC_LEFT_MAX)
    {
        return 0;
    }

    for (int i = 0; i < record->left_count; i++)
    {
        if (!oplrec_name_ok(record->left[i].name) || !date_ok(record->left[i].date))
        {
            return 0;
        }

        for (int j = 0; j < i; j++)
        {
            if (strcmp(record->left[i].name, record->left[j].name) == 0)
            {
                return 0;
            }
        }
    }

    return 1;
}

static void append(char *out, size_t size, size_t *used, const char *format, ...)
{
    if (*used >= size)
    {
        return;
    }

    va_list values;
    va_start(values, format);
    int written = vsnprintf(out + *used, size - *used, format, values);
    va_end(values);
    *used += written < 0 ? size : (size_t)written;
}

int oplrec_format(const struct oplrec *record, char *out, size_t size)
{
    if (!record_ok(record))
    {
        return -EINVAL;
    }

    size_t used = 0;
    append(out, size, &used, "id=%s\njob=%s\nfrom=%s\nto=%s\nsize_mb=%u\ndate=%s\nbefore=%08x\nafter=%08x\n",
           record->id, jobs[record->job], record->from, record->to, (unsigned)record->mib, record->date, (unsigned)record->before,
           (unsigned)record->after);
    append(out, size, &used, "state=%s\nwhy=%d\nstatus=%d\nremoved=%d\n", states[record->state], record->why,
           record->status, record->removed);
    if (record->ready)
    {
        append(out, size, &used, "ready=1\n");
    }

    for (int i = 0; i < record->left_count; i++)
    {
        append(out, size, &used, "left=%s|%s\n", record->left[i].name, record->left[i].date);
    }

    append(out, size, &used, "end=1\n");
    return used < size ? (int)used : -ENOSPC;
}

// The value of the line that *at begins, when its key is this one, into value (a longer one cut), and *at past the line.
static int take(const char **at, const char *key, char *value, size_t size)
{
    size_t length = strlen(key);
    const char *end = strchr(*at, '\n');
    if (end == NULL || strncmp(*at, key, length) != 0 || (*at)[length] != '=')
    {
        return 0;
    }

    const char *from = *at + length + 1;
    snprintf(value, size, "%.*s", (int)(end - from), from);
    *at = end + 1;
    return 1;
}

static int index_of(const char *const *names, int count, const char *name)
{
    for (int i = 1; i < count; i++)
    {
        if (strcmp(names[i], name) == 0)
        {
            return i;
        }
    }

    return 0;
}

int oplrec_parse(const char *text, size_t length, struct oplrec *out)
{
    char copy[OPLREC_BYTES];
    char again[OPLREC_BYTES];
    char value[64];
    struct oplrec record;
    memset(out, 0, sizeof(*out));
    memset(&record, 0, sizeof(record));
    if (length == 0 || length >= sizeof(copy))
    {
        return -EINVAL;
    }

    memcpy(copy, text, length);
    copy[length] = '\0';
    // Whatever is read loosely here (a value cut, a number with a sign) isn't what the record's own text says below.
    const char *at = copy;
    int whole = take(&at, "id", record.id, sizeof(record.id));
    whole = whole && take(&at, "job", value, sizeof(value));
    record.job = whole ? index_of(jobs, 3, value) : 0;
    whole = whole && take(&at, "from", record.from, sizeof(record.from)) && take(&at, "to", record.to, sizeof(record.to))
            && take(&at, "size_mb", value, sizeof(value));
    record.mib = whole ? (u32)strtoul(value, NULL, 10) : 0;
    whole = whole && take(&at, "date", record.date, sizeof(record.date)) && take(&at, "before", value, sizeof(value));
    record.before = whole ? (u32)strtoul(value, NULL, 16) : 0;
    whole = whole && take(&at, "after", value, sizeof(value));
    record.after = whole ? (u32)strtoul(value, NULL, 16) : 0;
    whole = whole && take(&at, "state", value, sizeof(value));
    record.state = whole ? index_of(states, 5, value) : 0;
    whole = whole && take(&at, "why", value, sizeof(value));
    record.why = whole ? atoi(value) : 0;
    whole = whole && take(&at, "status", value, sizeof(value));
    record.status = whole ? atoi(value) : 0;
    whole = whole && take(&at, "removed", value, sizeof(value));
    record.removed = whole ? atoi(value) : 0;
    record.ready = whole && take(&at, "ready", value, sizeof(value));
    while (whole && record.left_count < OPLREC_LEFT_MAX && take(&at, "left", value, sizeof(value)))
    {
        struct oplrec_left *left = &record.left[record.left_count++];
        char *bar = strchr(value, '|');
        if (bar == NULL)
        {
            return -EINVAL;
        }

        *bar = '\0';
        snprintf(left->name, sizeof(left->name), "%.*s", (int)sizeof(left->name) - 1, value);
        snprintf(left->date, sizeof(left->date), "%.*s", (int)sizeof(left->date) - 1, bar + 1);
    }

    int written = whole ? oplrec_format(&record, again, sizeof(again)) : -EINVAL;
    if (written < 0 || (size_t)written != length || memcmp(again, text, length) != 0)
    {
        return -EINVAL;
    }

    *out = record;
    return 0;
}

int oplrec_forget(struct oplrec *record, const char *name)
{
    for (int i = 0; i < record->left_count; i++)
    {
        if (strcmp(record->left[i].name, name) == 0)
        {
            record->left_count--;
            memmove(&record->left[i], &record->left[i + 1], (size_t)(record->left_count - i) * sizeof(record->left[0]));
            memset(&record->left[record->left_count], 0, sizeof(record->left[0]));
            return 1;
        }
    }

    return 0;
}

void oplrec_add_left(struct oplrec *record, const char *name, const char *date)
{
    struct oplrec_left left;
    memset(&left, 0, sizeof(left));
    snprintf(left.name, sizeof(left.name), "%s", name);
    snprintf(left.date, sizeof(left.date), "%s", date);
    oplrec_forget(record, left.name);
    if (record->left_count == OPLREC_LEFT_MAX)
    {
        record->left_count--;
    }

    memmove(&record->left[1], &record->left[0], (size_t)record->left_count * sizeof(record->left[0]));
    record->left[0] = left;
    record->left_count++;
}

// --- What the record and OPL's setting say together ---

enum oplrec_now oplrec_judge(const struct oplrec *record, const char *uses, const char **whole)
{
    const char *none = NULL;
    whole = whole != NULL ? whole : &none;
    *whole = NULL;
    if (uses == NULL)
    {
        return OPLREC_NOW_UNREAD;
    }

    if (record == NULL)
    {
        return OPLREC_NOW_NONE;
    }

    int at_from = strcmp(uses, record->from) == 0;
    int at_to = strcmp(uses, record->to) == 0;
    if (record->state == OPLREC_MOVING && (at_from || at_to))
    {
        return at_from ? OPLREC_NOW_STOPPED : OPLREC_NOW_SWITCHED;
    }

    if (record->state != OPLREC_MOVING && (record->state == OPLREC_DONE ? at_to : at_from))
    {
        return OPLREC_NOW_ENDED;
    }

    // A copy that was whole may be the one OPL used last, before its setting was lost.
    *whole = record->state == OPLREC_DONE || (record->state == OPLREC_MOVING && record->ready) ? record->to : record->from;
    return OPLREC_NOW_ELSEWHERE;
}

int oplrec_info(const struct oplrec *record, const char *uses, const struct oplrec_at *at, int count, char *out, size_t size)
{
    static const char *const nows[] = {"none", "stopped", "switched", "ended", "elsewhere", "unread"};
    const char *whole;
    enum oplrec_now now = oplrec_judge(record, uses, &whole);
    size_t used = 0;
    append(out, size, &used, "opl_move=%s", nows[now]);
    if (record != NULL && now != OPLREC_NOW_UNREAD)
    {
        append(out, size, &used, "|%s|%s|%s|%u|%s|%s|%d|%d|%d|%s", jobs[record->job], record->from, record->to,
               (unsigned)record->mib, record->date, states[record->state], record->why, record->status, record->removed,
               record->id);
    }

    append(out, size, &used, "\n");
    if (whole != NULL)
    {
        append(out, size, &used, "opl_whole=%s\n", whole);
    }

    for (int i = 0; record != NULL && now != OPLREC_NOW_UNREAD && i < record->left_count; i++)
    {
        append(out, size, &used, "opl_left=%s|%s\n", record->left[i].name, record->left[i].date);
    }

    for (int i = 0; now != OPLREC_NOW_UNREAD && i < count; i++)
    {
        append(out, size, &used, "opl_at=%s|%u|%u\n", at[i].name, (unsigned)at[i].first, (unsigned)at[i].end);
    }

    return used < size ? (int)used : -ENOSPC;
}

int oplrec_may_switch(const struct oplrec *record, const char *uses, const char *name)
{
    if (uses == NULL || name == NULL || name[0] == '\0')
    {
        return 0;
    }

    if (strcmp(name, uses) == 0)
    {
        return 1;
    }

    if (record == NULL)
    {
        return 0;
    }

    // Asked before the ones OPL left: a move may make a partition anew under the name of one that is gone since. One that
    // is MOVING with uses its to was switched, and is allowed above.
    if (strcmp(name, record->to) == 0)
    {
        return record->job == OPLREC_SWITCH || record->state == OPLREC_DONE || record->ready;
    }

    for (int i = 0; i < record->left_count; i++)
    {
        if (strcmp(name, record->left[i].name) == 0)
        {
            return 1;
        }
    }

    return strcmp(name, record->from) == 0;
}

int oplrec_is_ours(const struct oplrec *record, const char *uses, int opens, const char *mark, int empty)
{
    return record != NULL && record->job == OPLREC_MOVE && !record->ready && oplrec_judge(record, uses, NULL) == OPLREC_NOW_STOPPED
           && (!opens || empty || (mark != NULL && strcmp(mark, record->id) == 0));
}

void oplrec_take_over(struct oplrec *record, const struct oplrec *old, const char *uses)
{
    memset(record->left, 0, sizeof(record->left));
    record->left_count = 0;
    if (old == NULL)
    {
        return;
    }

    memcpy(record->left, old->left, sizeof(record->left));
    record->left_count = old->left_count;
    const char *whole;
    enum oplrec_now now = oplrec_judge(old, uses, &whole);
    if (now == OPLREC_NOW_SWITCHED)
    {
        oplrec_add_left(record, old->from, old->date);
    }
    else if (whole == old->to && old->state == OPLREC_MOVING)
    {
        oplrec_add_left(record, old->from, "");
        oplrec_add_left(record, old->to, old->date);
    }
    else if (whole != NULL)
    {
        oplrec_add_left(record, whole, "");
    }

    if (uses != NULL)
    {
        oplrec_forget(record, uses);
    }
}
