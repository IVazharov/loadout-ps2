// OPL's setting rewritten for another partition, and Loadout's record of the move that did it: pure C, tested on the PC
// (`make -C ps2 test`). Nothing here reads or writes a disk; oplmove.c does.
//
// The record is hdd0:__common/OPL/loadout-opl.cfg, beside the setting it tells of (conf_hdd.cfg), whichever partition OPL
// uses: which partition OPL left, for which, when, how far that came, and the partitions OPL has left so far. It says what
// was begun; conf_hdd.cfg alone says which partition OPL uses. oplrec_judge puts the two together.

#ifndef LOADOUT_OPLREC_H
#define LOADOUT_OPLREC_H

#include <stddef.h>
#include <tamtypes.h>

// The job's id, the longest partition name and a date such as 2027-01-04, each with its NUL.
#define OPLREC_ID_BYTES 17
#define OPLREC_NAME_BYTES 33
#define OPLREC_DATE_BYTES 11
// The partitions OPL left that a record keeps.
#define OPLREC_LEFT_MAX 8
// Room for the longest record and its NUL.
#define OPLREC_BYTES 1024
// Room for conf_hdd.cfg and its NUL: files.c reads no more of it, and takes a longer one as not known for sure.
#define OPLREC_SETTING_BYTES 512

enum oplrec_job
{
    OPLREC_MOVE = 1, // OPL's files copied into a new partition, then OPL switched to it
    OPLREC_SWITCH,   // OPL switched to a partition that is there
};

enum oplrec_state
{
    OPLREC_MOVING = 1,
    OPLREC_DONE,
    OPLREC_CANCELLED,
    OPLREC_FAILED,
};

enum oplrec_removed
{
    OPLREC_THERE,
    OPLREC_GONE, // the move left no partition behind
    OPLREC_KEPT, // it stays, whole as it was copied, as OPL may have used it since
};

struct oplrec_left
{
    char name[OPLREC_NAME_BYTES];
    char date[OPLREC_DATE_BYTES]; // empty where it isn't known
};

struct oplrec
{
    char id[OPLREC_ID_BYTES]; // 1 to 16 letters and digits
    int job;
    char from[OPLREC_NAME_BYTES]; // the partition OPL used
    char to[OPLREC_NAME_BYTES];   // the one it goes to; never from
    u32 mib;                      // to's size as asked; 0 for a switch
    char date[OPLREC_DATE_BYTES]; // the PC's, or empty
    u32 before; // oplrec_sum of conf_hdd.cfg's text as the job began, and of the one that switches OPL
    u32 after;
    int state;
    int why;     // enum oplmove_why, 0 for none
    int status;  // a negative errno, or 0
    int removed; // enum oplrec_removed, of a move that didn't end in its switch
    int ready;   // 1: a move whose copy was whole, and whose switch came next: OPL may have used its to since
    int left_count;
    struct oplrec_left left[OPLREC_LEFT_MAX]; // the partitions OPL left, newest first, each once
};

// Whether name is one conf_hdd.cfg can give OPL and config_opl_partition gives back.
int oplrec_name_ok(const char *name);

// conf_hdd.cfg's text (length bytes; 0 for a file that is missing or empty) with OPL's partition changed to name:
// hdd_partition=<name> is its first line, every line that OPL reads as hdd_partition and a byte order mark are left out,
// and all others stay byte for byte. The new line ends as the text's first line does, with CRLF where it has none. out gets
// a NUL behind the *out_length bytes. 0; -EINVAL for a name oplrec_name_ok refuses; -ENOSPC when out (size bytes) has no
// room; -EIO when OPL wouldn't read name from the result for sure.
int oplrec_setting(const char *text, size_t length, const char *name, char *out, size_t size, size_t *out_length);

// The CRC-32 of conf_hdd.cfg's text, 0 for a file that is missing or empty.
u32 oplrec_sum(const char *text, size_t length);

// Whether conf_hdd.cfg's text, which names uses, is one the record of a job that was cut knows: the text from before the job
// or the job's own, as uses says, or the one line OPL writes where the file is missing. 1 for a record of a job that is over,
// or where OPL uses another partition. A write the disk refused in the middle of the switch can leave the file on blocks that
// another file is written to later: what it says then is nothing to go by.
int oplrec_knows(const struct oplrec *record, const char *uses, const char *text, size_t length);

// The record's text into out, with a NUL: key=value lines, the last end=1. The bytes without the NUL, -EINVAL for a record
// that oplrec_parse wouldn't give back, or -ENOSPC.
int oplrec_format(const struct oplrec *record, char *out, size_t size);

// Reads a record's text. 0, or -EINVAL for any text that isn't, byte for byte, what oplrec_format writes: one cut short, or
// one with a key it doesn't know. *out is then all zeros.
int oplrec_parse(const char *text, size_t length, struct oplrec *out);

// Takes a partition out of those OPL left: 1 when it was there.
int oplrec_forget(struct oplrec *record, const char *name);

// Puts a partition OPL left first; the ninth drops the oldest.
void oplrec_add_left(struct oplrec *record, const char *name, const char *date);

enum oplrec_now
{
    OPLREC_NOW_NONE,      // no record
    OPLREC_NOW_STOPPED,   // a job was cut before its switch
    OPLREC_NOW_SWITCHED,  // a job was cut after its switch
    OPLREC_NOW_ENDED,     // the job ended, and OPL uses what it says
    OPLREC_NOW_ELSEWHERE, // OPL uses another partition than the record says
    OPLREC_NOW_UNREAD,    // which partition OPL uses isn't known: nothing may be settled, removed or offered
};

// What the record (NULL for none) and uses, the partition conf_hdd.cfg names, say together. uses is NULL where that isn't
// known for sure (setup_opl_unknown); a missing conf_hdd.cfg is "+OPL", as for OPL. Names are compared byte for byte, as the
// disk's driver does. *whole (when whole isn't NULL) is the partition an ELSEWHERE may offer to go to, one that was whole:
// to of a job that is done, or that was cut after its copy was whole (ready), else from; NULL in every other state.
enum oplrec_now oplrec_judge(const struct oplrec *record, const char *uses, const char **whole);

// Whether OPL may be switched to name: the partition it uses; one that it left; the one the record's job left; or the one
// that job went to, when a finished move filled it, its copy was whole (ready) or it was a switch. Never one that a move
// didn't fill, whatever else the record says, and none while uses is NULL.
int oplrec_may_switch(const struct oplrec *record, const char *uses, const char *name);

// Whether a settle may remove the record's to: the new partition of a move cut before its copy was whole (ready), so that OPL's
// setting never named it, which doesn't open (opens 0), or holds the record's mark (mark, its loadout-move.cfg's id; NULL for
// none), or is empty.
int oplrec_is_ours(const struct oplrec *record, const char *uses, int opens, const char *mark, int empty);

// A partition's place on the disk, for oplrec_info.
struct oplrec_at
{
    char name[OPLREC_NAME_BYTES];
    u32 first; // its first 512-byte sector
    u32 end;   // the one after its last
};

// Room for the longest text of oplrec_info, and its NUL.
#define OPLREC_INFO_BYTES 2048

// CONSOLE_INFO's lines of OPL's move (docs/bay-protocol.md): opl_move= with what oplrec_judge says and the record; opl_whole=
// with the partition an ELSEWHERE may offer; opl_left= for each partition OPL left, newest first; and opl_at= for each of the
// count in at, those of them and OPL's own that the disk has. With uses NULL opl_move=unread stands alone. The bytes
// without the NUL, or -ENOSPC.
int oplrec_info(const struct oplrec *record, const char *uses, const struct oplrec_at *at, int count, char *out, size_t size);

// The partitions OPL left as a new job's record begins with them: the old record's (NULL for none), with the partition the
// old record's job left or filled where OPL has gone from it since, and without uses, the one OPL uses now.
void oplrec_take_over(struct oplrec *record, const struct oplrec *old, const char *uses);

#endif
