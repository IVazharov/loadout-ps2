// Loadout: the calls Loadout's build of the hard disk driver (loadout-hdd.irx) adds to ps2sdk's ps2hdd, made with
// fileXioDevctl on "hdd0:"; README.md says why. Shared by the driver and Loadout Bay, and tested on the PC
// (`make -C ps2 test`, tests/apa_test.c). Every field is a little-endian u32. Not ps2sdk's: MIT, as Loadout's own code.

#ifndef LOADOUT_HDD_H
#define LOADOUT_HDD_H

// Looks at the disk's partition list and says what is wrong with it (struct loadout_hdd_list), from the disk's own sectors
// and not the driver's cache. It writes nothing at all, not even the sector where the driver notes a read that failed. No
// argument. 0 with the reply, whatever is wrong with the list; -ENOMEM without a free header in the driver's cache, or
// without memory for a map of the disk (32 KB at most) where the list may be repairable.
#define LOADOUT_HDD_LIST_CHECK 0x4C11
// Looks in the same way, and where the list is one loadout_list_repairable tells, mends it as that state says, in one change
// through the driver's journal, so a power cut leaves the list as it was or repaired; then it looks again, and that is the
// reply, with repaired the state it was. Any other list is left as it is, and the reply says what it is. -EIO when a write
// failed, or the list isn't whole after it, or an earlier change's journal can't be cleared (apaCacheSettle in src/cache.c);
// that is done first. LOADOUT_HDD_CHANGE_HELD where the repair may still be made.
#define LOADOUT_HDD_LIST_REPAIR 0x4C12

// Whether a change is held, as LOADOUT_HDD_CHANGE_HELD tells it: 1 or 0. No argument, no reply; the disk isn't asked.
#define LOADOUT_HDD_WAITS 0x4C13

// The answer of a command that changes the partition list while a change is held: its own, where the disk took only a part of
// it, or may have, or an earlier one, which refuses every other change. The driver makes the rest of the held one before the
// next change, or when it starts where the list isn't whole, so what a command failed to do may still be done later. -EIO means
// that no change is held and nothing more comes of this one. Also the answer of an open for writing, a mount for
// writing too, of a partition that such a change takes away. The number is the PS2 newlib's EINPROGRESS, which nothing else
// here answers; the PC's own differs, so the tests go by this name.
#define LOADOUT_HDD_CHANGE_HELD (-119)

// What to answer for a change that failed with status, once what it had made was removed again with the answer removed (0: it
// is gone): only what may still come is held.
static inline int loadout_hdd_undone(int status, int removed)
{
    if (removed == LOADOUT_HDD_CHANGE_HELD)
        return removed;
    // -ENOENT: it was never there, and nothing is held any more, or the answer would say so.
    return status == LOADOUT_HDD_CHANGE_HELD && (removed == 0 || removed == -2) ? -5 /* EIO */ : status;
}

// What a list is. X is the entry __mbr names as the last one, a partition, a sub-partition or a free one.
enum loadout_hdd_list_state
{
    // Every header from __mbr to X is right, each link agrees both ways, nothing overlaps, the listing can tell each
    // sub-partition's name, and X ends the list.
    LOADOUT_LIST_WHOLE,
    // The same, but X's link goes on, past X's own end, to no header at all, or through nothing but free entries and
    // sub-partitions whose partition is gone; no entry in use says that it follows the place without a header, right after it
    // or behind free ones, fewer than 128 (looked for at each length an entry can have); and each sub-partition a partition's
    // table names is in the list, its own.
    LOADOUT_LIST_REPAIRABLE,
    // A sector the list needs can't be read.
    LOADOUT_LIST_UNREADABLE,
    // The list ends, or goes on to no header, before X.
    LOADOUT_LIST_SHORT,
    // A link leads back.
    LOADOUT_LIST_ROUND,
    // Past X there is a partition, a sub-partition of one that is there, or an entry in use that follows a lost one.
    LOADOUT_LIST_MORE,
    // Anything else: a damaged header, links that don't agree, an overlap, an entry past the disk's end, no X, a
    // sub-partition whose partition is gone and written over.
    LOADOUT_LIST_DAMAGED,
    // Repairable but for this: a partition in the list names a sub-partition that isn't in it up to X, or isn't that
    // partition's there. OPL may still start such a game, and a repair would call the missing one's place free.
    LOADOUT_LIST_PIECE_LOST,
    // Right up to X, here the last entry that is, whose link leads to a place N within the disk with no header, and __mbr
    // names N as the last one: a repair ends the list at X. X isn't __mbr, no partition or sub-partition of the list names a
    // place past X, N shows no game's header and no PFS file system, and no entry in use says that it follows N, as above:
    // __mbr was behind the list then. A partition never prepared for files shows no sign either, so one that was there can't
    // be told.
    LOADOUT_LIST_NO_LAST,
    // The same X and N, but __mbr names a later entry, and read back from that one, the end of the list, each header is right,
    // both links agree and nothing overlaps, up to Q, past N, whose prev is X or N: a repair links X and Q, and the place
    // between them stays a hole. What a partition's table names is in the list on either side, no sub-partition's partition
    // lies in the hole, and there is no other partition's header there, nor a damaged one (looked for at each 8 MB), whose
    // links lead to X, N or Q. A partition whose header was lost at N stays lost: no program comes to it before the repair
    // either.
    LOADOUT_LIST_GAP,
    LOADOUT_LIST_STATES
};

struct loadout_hdd_list
{
    unsigned state;
    unsigned repaired;   // the state this call mended, one of loadout_list_repairable's, else 0
    unsigned games;      // the games up to X, or up to where the list stops, without those that have no name (as LIST_GAMES)
    unsigned partitions; // the other partitions there, without sub-partitions, free entries and __mbr (as PART_LIST)
    unsigned last;       // the sector of X, or of the last entry that was right
    // For LOADOUT_LIST_GAP, else 0: the sector of Q, and the games and other partitions from there on, which games and
    // partitions leave out before the repair. The repair's own reply has these two, and signs, as they were before it.
    unsigned after;
    unsigned games_back;
    unsigned partitions_back;
    unsigned signs;      // 1 where N shows a game's header or a PFS file system, of what was lost there or of an older one
};

// Whether LOADOUT_HDD_LIST_REPAIR mends a list in this state.
static inline int loadout_list_repairable(unsigned state)
{
    return state == LOADOUT_LIST_REPAIRABLE || state == LOADOUT_LIST_NO_LAST || state == LOADOUT_LIST_GAP;
}

#endif
