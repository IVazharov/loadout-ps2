// Loadout: LOADOUT_HDD_LIST_CHECK and LOADOUT_HDD_LIST_REPAIR (include/loadout-hdd.h), the look at a partition list and the
// repair of one that lost its end or an entry; and the same look for a start that can't read its journal. Not ps2sdk's: MIT,
// as Loadout's own code.
//
// ps2sdk's driver could leave the list's last entry with a link past the list's end (apaDeleteFixPrev in apa.c, and a power
// cut with no replay of the journal at the next start). __mbr's prev still names that entry, as the driver writes it with
// every change of the list's end. So only a list that is right in every link up to the entry __mbr names is ended there,
// and only when no partition lies where the wrong link leads, or says that it follows the place it leads to: __mbr's prev can
// be older than the list, after a cut before its write. Everything else is refused: a wrong guess loses games.
//
// The same cut could leave a link to an entry whose header was never written. X is the last entry that is right then, and N
// the place its link names, with no header:
// - N is the one __mbr names as the last, and nothing says that it follows N: the list is ended at X (LOADOUT_LIST_NO_LAST).
// - The list is right again after N: read back from the one __mbr names, every link right, to Q, whose prev is X or N. X and
//   Q are linked, and what lies between them stays a hole, which no list names (LOADOUT_LIST_GAP).

#include <errno.h>
#include <iomanX.h>
#ifdef _IOP
#include <sysclib.h>
#else
#include <string.h>
#endif
#include <stdio.h>
#include <hdd-ioctl.h>

#include "libapa.h"
#include "hdd.h"
#include "hdd_blkio.h"
#include "loadout-hdd.h"

extern const char apaMBRMagic[];
extern apa_device_t hddDevices[];

// The most entries past X that are looked through. A partition has at most 64 pieces; more than this isn't what a cut leaves.
#define PAST_MAX 128

// The most sectors between X and Q: one entry lay there, and the driver makes none larger (32 GB).
#define GAP_MAX 0x4000000

// Where a game's own header and a PFS file system's start in a partition: signs that it was used.
#define GAME_SIGN_AT 2048
#define GAME_SIGN 0xDEADFEED
#define PFS_SIGN_AT 8192 // and its copy in the sector after it
#define PFS_SIGN 0x50465300

// look's answer where the map of the list's entries has no memory.
#define NO_MEMORY LOADOUT_LIST_STATES

enum header_state
{
    HEADER_RIGHT,
    HEADER_NONE,   // no header there, or past the disk's end
    HEADER_BAD,    // a header, but not a right one
    HEADER_UNREAD  // the disk's error
};

// A sub-partition past X, and whether its partition is known to be gone.
struct piece
{
    u32 start;
    u32 main;
    int gone;
};

static struct piece pieces[PAST_MAX];
static int piece_count;

// The entries of the list up to X, a bit for each place one can be at: tools make none smaller than 8 MB, and each starts on
// a multiple of that. NULL without memory for it, which only a list that may be repairable needs.
#define PLACE 0x4000
static u8 *listed;

static void mark_listed(u32 at)
{
    if (listed != NULL && at % PLACE == 0)
        listed[at / PLACE / 8] |= 1 << (at / PLACE % 8);
}

static int is_listed(u32 at)
{
    return at % PLACE == 0 && (listed[at / PLACE / 8] & 1 << (at / PLACE % 8)) != 0;
}

// Reads the header at sector as the disk has it: apaReadHeader tells no header, a bad one and a read error alike, and
// apaCacheGetHeader answers from memory and writes to the disk when a read fails.
static enum header_state read_header(s32 device, apa_header_t *header, u32 sector)
{
    u32 total = hddDevices[device].totalLBA;
    if (sector >= total || total - sector < 2)
        return HEADER_NONE;
    if (blkIoDmaTransfer(device, header, sector, 2, BLKIO_DIR_READ) != 0)
        return HEADER_UNREAD;
    if (header->magic != APA_MAGIC)
        return HEADER_NONE;
    if ((u32)apaCheckSum(header, 1) != header->checksum || header->start != sector || header->length == 0 ||
        header->length > 0xFFFFFFFF - sector)
        return HEADER_BAD;
    if (sector == APA_SECTOR_MBR && (strncmp(header->mbr.magic, apaMBRMagic, sizeof(header->mbr.magic)) != 0 ||
                                     header->type == APA_TYPE_FREE || header->flags & APA_FLAG_SUB))
        return HEADER_BAD;
    return HEADER_RIGHT;
}

static int is_partition(const apa_header_t *header)
{
    return header->type != APA_TYPE_FREE && !(header->flags & APA_FLAG_SUB);
}

// What a list is that needs the header read_header answered with state, which isn't HEADER_RIGHT.
static unsigned without(enum header_state state, unsigned none)
{
    return state == HEADER_UNREAD ? LOADOUT_LIST_UNREADABLE : state == HEADER_NONE ? none : LOADOUT_LIST_DAMAGED;
}

static void count(const apa_header_t *header, unsigned *games, unsigned *partitions)
{
    if (header->start == APA_SECTOR_MBR || !is_partition(header))
        return;
    if (header->type != APA_TYPE_HDL)
        (*partitions)++;
    else
        *games += header->id[0] != '\0';
}

// Whether the entry at at says that it follows the one at before, and is in use, or is free and one right after it says so in
// turn: LOADOUT_LIST_MORE then, LOADOUT_LIST_WHOLE when not. It would be given away with the list's end. More free ones than
// are looked through are LOADOUT_LIST_DAMAGED, as in look_past.
static unsigned look_at_next(s32 device, apa_header_t *header, u32 before, u32 at)
{
    int entries;

    for (entries = 0; entries < PAST_MAX; entries++) {
        enum header_state state = read_header(device, header, at);

        if (state == HEADER_UNREAD)
            return LOADOUT_LIST_UNREADABLE;
        if (state == HEADER_NONE || header->prev != before)
            return LOADOUT_LIST_WHOLE;
        if (state == HEADER_BAD)
            return LOADOUT_LIST_DAMAGED;
        if (header->type != APA_TYPE_FREE)
            return LOADOUT_LIST_MORE;
        before = at;
        at += header->length;
    }
    return LOADOUT_LIST_DAMAGED;
}

// The same for none, where the list stops as there is no header: one that says it follows it tells that none was in the list
// and not its end. Looked for where the next one can start, by each length the driver makes: 13 places at most.
static unsigned look_beyond(s32 device, apa_header_t *header, u32 none)
{
    u32 total = hddDevices[device].totalLBA;
    unsigned result = LOADOUT_LIST_WHOLE;
    u32 length;

    if (none >= total)
        return result;
    for (length = PLACE; result == LOADOUT_LIST_WHOLE && length <= GAP_MAX && length < total - none; length <<= 1)
        result = look_at_next(device, header, none, none + length);
    return result;
}

// Follows X's link: LOADOUT_LIST_REPAIRABLE when nothing but free entries and sub-partitions (into pieces) come before a
// place with no header that none is known to follow, or the end.
static unsigned look_past(s32 device, apa_header_t *header, u32 at)
{
    int entries;
    unsigned result;
    u32 next, end;

    piece_count = 0;
    for (entries = 0; entries < PAST_MAX; entries++) {
        enum header_state state = read_header(device, header, at);

        if (state == HEADER_NONE) {
            unsigned beyond = look_beyond(device, header, at);

            return beyond == LOADOUT_LIST_WHOLE ? LOADOUT_LIST_REPAIRABLE : beyond;
        }
        if (state != HEADER_RIGHT)
            return without(state, 0);
        if (is_partition(header))
            return LOADOUT_LIST_MORE;
        if (header->type != APA_TYPE_FREE) {
            pieces[piece_count].start = at;
            pieces[piece_count].main = header->main;
            pieces[piece_count++].gone = 0;
        }
        next = header->next;
        end = at + header->length;
        if (next != end && (result = look_at_next(device, header, at, end)) != LOADOUT_LIST_WHOLE)
            return result;
        if (next == 0)
            return LOADOUT_LIST_REPAIRABLE;
        if (next <= at)
            return LOADOUT_LIST_ROUND;
        if (next < end)
            return LOADOUT_LIST_DAMAGED;
        at = next;
    }
    return LOADOUT_LIST_DAMAGED;
}

// Marks the pieces whose partition the entry of the list in header shows to be gone: another entry lies over its place, or
// a partition is there that names other pieces. Whether one belongs to that partition, or may: a remove cut short leaves a
// partition that names none, whose pieces its game may still be played from.
static int judge_pieces(const apa_header_t *header)
{
    int i;
    u32 j;

    for (i = 0; i < piece_count; i++) {
        if (pieces[i].main < header->start || pieces[i].main >= header->start + header->length)
            continue;
        if (pieces[i].main == header->start && is_partition(header)) {
            if (header->nsub == 0 || header->nsub > APA_MAXSUB)
                return 1;
            for (j = 0; j < header->nsub; j++) {
                if (header->subs[j].start == pieces[i].start)
                    return 1;
            }
        }
        pieces[i].gone = 1;
    }
    return 0;
}

// Whether each sub-partition the table of the partition in header names is in the list, used and its own; piece is for their
// headers. The place of one that isn't would be free once the list ends at X, and the next install would lie over it.
static unsigned look_at_table(s32 device, const apa_header_t *header, apa_header_t *piece)
{
    u32 i;

    if (!is_partition(header))
        return LOADOUT_LIST_REPAIRABLE;
    if (header->nsub > APA_MAXSUB)
        return LOADOUT_LIST_DAMAGED;
    for (i = 0; i < header->nsub; i++) {
        enum header_state state = read_header(device, piece, header->subs[i].start);

        if (state == HEADER_UNREAD)
            return LOADOUT_LIST_UNREADABLE;
        if (state != HEADER_RIGHT || piece->type == APA_TYPE_FREE || !(piece->flags & APA_FLAG_SUB) ||
            piece->main != header->start || !is_listed(piece->start))
            return LOADOUT_LIST_PIECE_LOST;
    }
    return LOADOUT_LIST_REPAIRABLE;
}

// Reads the list up to X once more, and from Q on where there is one (else 0): whether every partition in it has its pieces
// there, and every piece past X has lost its partition, for a partition's place no entry covers by what is there. A piece
// whose partition would lie from lost up to lost_end, where the list lost an entry, tells that a partition was there.
static unsigned look_for_owners(s32 device, apa_header_t *header, apa_header_t *piece, u32 last, u32 after, u32 lost,
                                u32 lost_end)
{
    unsigned result;
    enum header_state state;
    u32 at = APA_SECTOR_MBR;
    int i;

    for (;;) {
        state = read_header(device, header, at);
        if (state != HEADER_RIGHT)
            return without(state, LOADOUT_LIST_DAMAGED);
        if (judge_pieces(header))
            return LOADOUT_LIST_MORE;
        if ((result = look_at_table(device, header, piece)) != LOADOUT_LIST_REPAIRABLE)
            return result;
        if ((header->flags & APA_FLAG_SUB) && header->main >= lost && header->main < lost_end)
            return LOADOUT_LIST_SHORT;
        if (at == last) {
            if (after == 0)
                break;
            at = after;
            continue;
        }
        if (after != 0 && at >= after && header->next == 0)
            break;
        if (header->next <= at)
            return LOADOUT_LIST_DAMAGED; // it was right a moment ago
        at = header->next;
    }
    for (i = 0; i < piece_count; i++) {
        if (pieces[i].gone)
            continue;
        state = read_header(device, header, pieces[i].main);
        if (state == HEADER_UNREAD || state == HEADER_BAD)
            return without(state, 0);
        if (state == HEADER_RIGHT && is_partition(header))
            return LOADOUT_LIST_MORE;
    }
    return LOADOUT_LIST_REPAIRABLE;
}

// Whether the listing (hddDread) can tell an entry's name: a sub-partition's is read from its partition's header, so one left
// over from a partition that is gone and written over ends every listing, wherever it is. LOADOUT_LIST_WHOLE when it can.
// owner holds the last partition read for this, 0 before the first, so pieces that follow one another read it once.
static unsigned look_at_owner(s32 device, const apa_header_t *header, apa_header_t *owner)
{
    enum header_state state;

    if (!(header->flags & APA_FLAG_SUB) || (owner->magic == APA_MAGIC && owner->start == header->main))
        return LOADOUT_LIST_WHOLE;
    state = read_header(device, owner, header->main);
    return state == HEADER_RIGHT ? LOADOUT_LIST_WHOLE : without(state, LOADOUT_LIST_DAMAGED);
}

// Whether the first sector of a pair holds the mark, or the second one does where both may.
static int has_mark(const void *sectors, u32 mark, int both)
{
    const u32 *words = sectors;

    return words[0] == mark || (both && words[128] == mark);
}

enum use_state
{
    USE_NONE,
    USE_SIGNS,
    USE_UNREAD // the disk's error
};

// Whether the place from none up to end, whose header is lost, shows the start of a game or of a PFS file system.
static enum use_state look_for_use(s32 device, apa_header_t *header, u32 none, u32 end)
{
    if (end - none < PFS_SIGN_AT + 2)
        return USE_NONE; // no room for one
    if (blkIoDmaTransfer(device, header, none + GAME_SIGN_AT, 2, BLKIO_DIR_READ) != 0)
        return USE_UNREAD;
    if (has_mark(header, GAME_SIGN, 0))
        return USE_SIGNS;
    if (blkIoDmaTransfer(device, header, none + PFS_SIGN_AT, 2, BLKIO_DIR_READ) != 0)
        return USE_UNREAD;
    return has_mark(header, PFS_SIGN, 1) ? USE_SIGNS : USE_NONE;
}

// The list goes on from last (X), which ends at end, to none, which __mbr names as the last entry and which has no header:
// LOADOUT_LIST_NO_LAST where nothing tells that a partition was there, or is after it. One that was never prepared for files,
// or of a kind not known here, gives no sign.
static unsigned look_at_lost_last(s32 device, apa_header_t *header, u32 last, u32 end, u32 none)
{
    enum use_state use;
    unsigned beyond;

    if (none >= hddDevices[device].totalLBA)
        return LOADOUT_LIST_SHORT;
    use = look_for_use(device, header, none, hddDevices[device].totalLBA);
    if (use != USE_NONE)
        return use == USE_UNREAD ? LOADOUT_LIST_UNREADABLE : LOADOUT_LIST_SHORT;
    // __mbr was behind where an entry follows none, which wasn't the last then; or one follows X, whose own link is wrong.
    beyond = none != end ? look_at_next(device, header, last, end) : LOADOUT_LIST_WHOLE;
    if (beyond == LOADOUT_LIST_WHOLE)
        beyond = look_beyond(device, header, none);
    return beyond == LOADOUT_LIST_WHOLE ? LOADOUT_LIST_NO_LAST : beyond == LOADOUT_LIST_MORE ? LOADOUT_LIST_SHORT : beyond;
}

// The list goes on to none, which has no header, and __mbr names a later entry as the last. Reads back from that one, each
// header right and both links agreeing, to the one that names none or last (X) as the one before it. LOADOUT_LIST_GAP with
// found->after and what comes back, where no other header between X and it would fit there.
static unsigned look_back(s32 device, apa_header_t *header, apa_header_t *owner, u32 last, u32 end, u32 none, u32 named,
                          struct loadout_hdd_list *found)
{
    enum header_state state;
    unsigned result;
    u32 at = named;
    u32 next = 0;

    for (;;) {
        state = read_header(device, header, at);
        if (state != HEADER_RIGHT)
            return without(state, LOADOUT_LIST_SHORT);
        if (header->next != next || at + header->length > (next != 0 ? next : hddDevices[device].totalLBA))
            return LOADOUT_LIST_DAMAGED;
        if ((result = look_at_owner(device, header, owner)) != LOADOUT_LIST_WHOLE)
            return result;
        count(header, &found->games_back, &found->partitions_back);
        mark_listed(at);
        if (header->prev == last || header->prev == none)
            break;
        if (header->prev >= at)
            return LOADOUT_LIST_ROUND;
        if (header->prev < none)
            return LOADOUT_LIST_DAMAGED;
        next = at;
        at = header->prev;
    }
    found->after = at;
    if (at - end > GAP_MAX)
        return LOADOUT_LIST_SHORT;
    // A partition there that either side's link would fit may be the lost one: no guess between two. Nor where a damaged
    // header's links fit, whatever its type says.
    for (next = end + (PLACE - end % PLACE) % PLACE; next < at; next += PLACE) {
        state = read_header(device, header, next);
        if (state == HEADER_UNREAD)
            return LOADOUT_LIST_UNREADABLE;
        if (state == HEADER_NONE || (header->prev != last && header->prev != none && header->next != at))
            continue;
        if (state == HEADER_BAD)
            return LOADOUT_LIST_DAMAGED;
        if (header->type != APA_TYPE_FREE)
            return LOADOUT_LIST_SHORT;
    }
    // Only for the question to the user: what was at none isn't in reach of any repair, and one that doesn't read tells nothing.
    found->signs = look_for_use(device, header, none, at) == USE_SIGNS;
    return LOADOUT_LIST_GAP;
}

static unsigned look(s32 device, apa_header_t *header, apa_header_t *owner, struct loadout_hdd_list *found)
{
    enum header_state state = read_header(device, header, APA_SECTOR_MBR);
    u32 total = hddDevices[device].totalLBA;
    u32 at = APA_SECTOR_MBR;
    u32 named, next, end;
    unsigned result, owners;
    int outside = 0;

    if (state != HEADER_RIGHT)
        return without(state, LOADOUT_LIST_DAMAGED);
    named = header->prev;
    owner->magic = 0;
    for (;;) {
        count(header, &found->games, &found->partitions);
        mark_listed(at);
        found->last = at;
        next = header->next;
        end = at + header->length;
        outside |= end > total;
        if ((result = look_at_owner(device, header, owner)) != LOADOUT_LIST_WHOLE)
            return result;
        if (at == named)
            break;
        if (next == 0)
            return LOADOUT_LIST_SHORT;
        if (next <= at)
            return LOADOUT_LIST_ROUND;
        if (next < end)
            return LOADOUT_LIST_DAMAGED;
        state = read_header(device, header, next);
        if (state == HEADER_NONE && next <= named)
            break;
        if (state != HEADER_RIGHT)
            return without(state, LOADOUT_LIST_SHORT);
        if (header->prev != at)
            return LOADOUT_LIST_DAMAGED;
        at = next;
    }
    if (at != named) { // the list goes on to next, where nothing is
        // A disk whose __mbr names its only entry, and that one is lost, isn't taken for one without partitions.
        if (next == named && at == APA_SECTOR_MBR)
            return LOADOUT_LIST_SHORT;
        if (listed == NULL)
            return NO_MEMORY;
        piece_count = 0;
        result = next == named ? look_at_lost_last(device, header, at, end, next)
                               : look_back(device, header, owner, at, end, next, named, found);
        if (result != LOADOUT_LIST_NO_LAST && result != LOADOUT_LIST_GAP)
            return result;
        owners = look_for_owners(device, header, owner, at, found->after, end, found->after != 0 ? found->after : 0xFFFFFFFF);
        return owners == LOADOUT_LIST_REPAIRABLE ? result : owners;
    }
    if (next == 0)
        return LOADOUT_LIST_WHOLE;
    if (next <= at)
        return LOADOUT_LIST_ROUND;
    // __mbr that names itself is a disk without partitions, or one whose __mbr lost the name: never ended there.
    if (at == APA_SECTOR_MBR || next < end || outside)
        return LOADOUT_LIST_DAMAGED;
    if (listed == NULL)
        return NO_MEMORY;
    if ((result = look_past(device, header, next)) != LOADOUT_LIST_REPAIRABLE ||
        (result = look_for_owners(device, header, owner, at, 0, 0, 0)) != LOADOUT_LIST_REPAIRABLE)
        return result;
    // X's own link may be the wrong one, and the next entry right after X.
    result = next != end ? look_at_next(device, header, at, end) : LOADOUT_LIST_WHOLE;
    return result == LOADOUT_LIST_WHOLE ? LOADOUT_LIST_REPAIRABLE : result;
}

int loadoutListCheck(s32 device, struct loadout_hdd_list *found)
{
    apa_cache_t *clink, *owner;
    u32 size;

    memset(found, 0, sizeof(*found));
    if ((clink = apaCacheAlloc()) == NULL)
        return -ENOMEM;
    if ((owner = apaCacheAlloc()) == NULL) {
        apaCacheFree(clink);
        return -ENOMEM;
    }
    size = hddDevices[device].totalLBA / PLACE / 8 + 1;
    if ((listed = apaAllocMem(size)) != NULL)
        memset(listed, 0, size);
    found->state = look(device, clink->header, owner->header, found);
    if (listed != NULL)
        apaFreeMem(listed);
    apaCacheFree(owner);
    apaCacheFree(clink);
    if (found->state != LOADOUT_LIST_GAP)
        found->after = found->games_back = found->partitions_back = found->signs = 0;
    return found->state == NO_MEMORY ? -ENOMEM : 0;
}

// Whether the list is LOADOUT_LIST_WHOLE, for a start that can't read its journal (apaJournalRestore): looked at once more
// where a sector didn't read. Writes nothing.
int loadoutListWhole(s32 device)
{
    struct loadout_hdd_list found;
    int rv = loadoutListCheck(device, &found);

    if (rv == 0 && found.state == LOADOUT_LIST_UNREADABLE)
        rv = loadoutListCheck(device, &found);
    return rv == 0 && found.state == LOADOUT_LIST_WHOLE;
}

// Whether the pieces the partition in header names are as long as it says and, where they have a name, have the partition's.
// That each is in the list, and this partition's alone, is walk_clean's count.
static int table_right(s32 device, const apa_header_t *header, apa_header_t *piece)
{
    u32 i;

    if (header->nsub > APA_MAXSUB)
        return 0;
    for (i = 0; i < header->nsub; i++) {
        if (read_header(device, piece, header->subs[i].start) != HEADER_RIGHT || piece->length != header->subs[i].length ||
            (piece->id[0] != '\0' && memcmp(piece->id, header->id, APA_IDMAX) != 0))
            return 0;
    }
    return 1;
}

// Whether the partition in header names the piece at sector.
static int names_piece(const apa_header_t *header, u32 sector)
{
    u32 i;

    for (i = 0; is_partition(header) && i < header->nsub && i < APA_MAXSUB; i++) {
        if (header->subs[i].start == sector)
            return 1;
    }
    return 0;
}

// Walks the list, which is whole, for loadoutListClean. name is a partition's, changed at sector at, that no other may have;
// NULL to look at the pieces instead.
static int walk_clean(s32 device, apa_header_t *header, apa_header_t *other, const char *name, u32 at)
{
    u32 total = hddDevices[device].totalLBA;
    u32 sector = APA_SECTOR_MBR;
    u32 named = 0, listed_pieces = 0;

    do {
        if (read_header(device, header, sector) != HEADER_RIGHT || header->length > total - sector)
            return 0;
        if (name != NULL) {
            if (is_partition(header) && sector != at && memcmp(header->id, name, APA_IDMAX) == 0)
                return 0;
        } else if (is_partition(header)) {
            named += header->nsub;
            if (!table_right(device, header, other))
                return 0;
        } else if (header->type != APA_TYPE_FREE) {
            listed_pieces++;
            if (read_header(device, other, header->main) != HEADER_RIGHT || !names_piece(other, sector))
                return 0;
        }
        sector = header->next;
    } while (sector != 0);
    // Each piece in the list is one its own partition names. So where the tables name no more than those, each one named is in
    // the list, named once and by its own partition.
    return named == listed_pieces;
}

// Whether the list, which is whole, has at one of the places in changed what under says lay there before the change made a new
// header in it (count of them, 0 for nothing).
static int leads_under(s32 device, apa_header_t *header, const u32 *changed, const u32 *under, int count)
{
    u32 sector = APA_SECTOR_MBR;
    int i;

    do {
        if (read_header(device, header, sector) != HEADER_RIGHT)
            return 1;
        for (i = 0; i < count; i++) {
            if (changed[i] == sector && under[i] != 0 && apaHeaderPrint(header) == under[i])
                return 1;
        }
        sector = header->next;
    } while (sector != 0);
    return 0;
}

// Whether the list is as a change leaves it that was made whole, or not at all, for a start that finds a journal: whole as
// above and within the disk, every piece a partition's table names in the list and naming that partition, every piece in the
// list named by its partition, and no partition whose header the change was to write (changed, count of them) with a name
// another one has, as half a swap of two names leaves them; nor one that leads to a removed partition's header, which lay where
// the change's own didn't land (under, NULL where the journal doesn't say). No cut between two headers of a change passes for
// either. Writes nothing.
int loadoutListClean(s32 device, const u32 *changed, const u32 *under, int count)
{
    char name[APA_IDMAX];
    apa_cache_t *header, *other;
    int clean = loadoutListWhole(device);
    int i;

    if (!clean || (header = apaCacheAlloc()) == NULL)
        return 0;
    if ((other = apaCacheAlloc()) == NULL) {
        apaCacheFree(header);
        return 0;
    }
    clean = walk_clean(device, header->header, other->header, NULL, 0) &&
            (under == NULL || !leads_under(device, header->header, changed, under, count));
    for (i = 0; clean && i < count; i++) {
        if (read_header(device, header->header, changed[i]) != HEADER_RIGHT || !is_partition(header->header))
            continue;
        memcpy(name, header->header->id, APA_IDMAX);
        clean = walk_clean(device, header->header, other->header, name, changed[i]);
    }
    apaCacheFree(other);
    apaCacheFree(header);
    return clean;
}

// A header a repair changes, and the links it gets.
struct change
{
    apa_cache_t *clink;
    u32 next;
    u32 prev;
};

// Puts the links of a change into its header, and the header's into the change: a second time it is as it was.
static void swap_links(struct change *change)
{
    apa_header_t *header = change->clink->header;
    u32 next = header->next;
    u32 prev = header->prev;

    header->next = change->next;
    header->prev = change->prev;
    header->checksum = (u32)apaCheckSum(header, 1);
    change->next = next;
    change->prev = prev;
}

// Writes the headers of one repair as one change, through the journal, as apaCacheFlushAllDirty, but no step goes on after one
// that failed. Before the journal is whole on the disk the list is as it was; from then on the next start ends the repair, or
// the next command here that may change the list (apaCacheSettle).
static int write_changes(s32 device, struct change *changes, int count)
{
    int failed = 0;
    int i;

    for (i = 0; i < count; i++)
        swap_links(&changes[i]);
    for (i = 0; i < count && !failed; i++)
        failed = apaJournalWrite(changes[i].clink) != 0;
    if (failed || apaJournalCommit(device) != 0) {
        for (i = 0; i < count; i++)
            swap_links(&changes[i]);
        return !failed && apaJournalPending() ? LOADOUT_HDD_CHANGE_HELD : -EIO;
    }
    // Each is tried once more, then left to the journal, which stays for the next start or change; but the repair isn't made
    // where that was the first one and nothing of it is on the disk.
    apaJournalNote(device, changes[0].clink->sector);
    for (i = 0; i < count; i++) {
        apa_cache_t *clink = changes[i].clink;

        if (apaWriteHeader(device, clink->header, clink->sector) == 0 || apaWriteHeader(device, clink->header, clink->sector) == 0)
            continue;
        if (i == 0 && apaJournalDrop(device, clink->sector, 0)) {
            for (i = 0; i < count; i++)
                swap_links(&changes[i]);
            return -EIO;
        }
        apaJournalHold();
        return LOADOUT_HDD_CHANGE_HELD;
    }
    return apaJournalEnd(device) == 0 ? 0 : LOADOUT_HDD_CHANGE_HELD;
}

// The header at sector for a change: the driver's own copy takes what is on the disk now, whatever it held. Not read by
// apaCacheGetHeader, which writes to the disk when a read fails. NULL with *err, or with *err 0 and the list's state then.
static apa_cache_t *take_header(s32 device, u32 sector, int *err, unsigned *list)
{
    apa_cache_t *seen, *clink = NULL;
    enum header_state state;

    *err = 0;
    if ((seen = apaCacheAlloc()) == NULL) {
        *err = -ENOMEM;
        return NULL;
    }
    state = read_header(device, seen->header, sector);
    if (state != HEADER_RIGHT)
        *list = without(state, LOADOUT_LIST_DAMAGED);
    else if ((clink = apaCacheGetHeader(device, sector, APA_IO_MODE_WRITE, err)) != NULL) {
        memcpy(clink->header, seen->header, sizeof(apa_header_t));
        clink->flags &= ~APA_CACHE_FLAG_NEW; // it is one of the disk's
    }
    apaCacheFree(seen);
    return clink;
}

// The sectors of the headers that mend the list found tells of, X's last: with only the other one written it is still a list
// to be repaired. Their count.
static int plan_changes(const struct loadout_hdd_list *found, u32 sectors[2])
{
    int count = 0;

    if (found->state == LOADOUT_LIST_NO_LAST)
        sectors[count++] = APA_SECTOR_MBR;
    if (found->state == LOADOUT_LIST_GAP)
        sectors[count++] = found->after;
    sectors[count++] = found->last;
    return count;
}

int loadoutListRepair(s32 device, struct loadout_hdd_list *found)
{
    struct change changes[2];
    struct loadout_hdd_list was;
    u32 sectors[2];
    int count, taken;
    int rv = apaCacheSettle(device, 1);

    if (rv != 0 && apaJournalPending())
        rv = LOADOUT_HDD_CHANGE_HELD; // the earlier change
    if (rv != 0 || (rv = loadoutListCheck(device, found)) != 0 || !loadout_list_repairable(found->state))
        return rv;
    was = *found;
    count = plan_changes(&was, sectors);
    for (taken = 0; taken < count; taken++) {
        struct change *change = &changes[taken];

        if ((change->clink = take_header(device, sectors[taken], &rv, &found->state)) == NULL)
            break;
        // X goes on to Q, or ends the list; Q and __mbr get X as the one before.
        change->next = sectors[taken] == was.last ? was.after : change->clink->header->next;
        change->prev = sectors[taken] == was.last ? change->clink->header->prev : was.last;
    }
    if (taken == count)
        rv = write_changes(device, changes, count);
    else
        count = 0;
    while (taken > 0)
        apaCacheFree(changes[--taken].clink);
    if (rv != 0)
        apaCacheForget(); // they may say what the disk doesn't
    if (rv != 0 || count == 0 || (rv = loadoutListCheck(device, found)) != 0)
        return rv;
    found->repaired = was.state;
    found->games_back = was.games_back;
    found->partitions_back = was.partitions_back;
    found->signs = was.signs;
    return found->state == LOADOUT_LIST_WHOLE ? 0 : -EIO;
}
