/*
# _____     ___ ____     ___ ____
#  ____|   |    ____|   |        | |____|
# |     ___|   |____ ___|    ____| |    \    PS2DEV Open Source Project.
#-----------------------------------------------------------------------
# Copyright 2001-2004, ps2dev - http://www.ps2dev.org
# Licenced under Academic Free License version 2.0
# Review ps2sdk README & LICENSE files for further details.
#
# APA journal related routines
*/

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
#include "hdd_blkio.h"

extern const char apaMBRMagic[];

//  Globals
static apa_journal_t journalBuf;
// Loadout: the journal is held for a header the disk didn't take in its own place.
static int journalHeld;
// Loadout: a header read by the ways below, never two of them at a time.
static apa_header_t scratch;
// Loadout: the place of a change's first header as the disk had it before (apaJournalNote).
static apa_header_t noted;
static int notedWhole;
// Loadout: the headers a journal has room for.
#define JOURNAL_MAX ((int)(sizeof(journalBuf.sectors)/sizeof(journalBuf.sectors[0])))

// Loadout: in a change of several headers, the index's second half says what lay in the place of each one made from nothing:
// headers of a removed partition stay on the disk, and one can fit the new list's links as well as the new header does. For
// the journal's header i, UNDER_AT+i has apaHeaderPrint of that one, 0 for none, and UNDER_MARK says that they are there. Other
// drivers don't look past num.
#define UNDER_AT (JOURNAL_MAX/2)
#define UNDER_MARK (JOURNAL_MAX-1)
#define UNDER_MAGIC 0x4C4F4C44

static int apaJournalEmpty(s32 device);

int apaJournalFlush(s32 device)
{// this write any thing that in are journal buffer :)
	if(blkIoFlushCache(device))
		return -EIO;
	if(blkIoDmaTransfer(device, &journalBuf, APA_SECTOR_APAL, 1, BLKIO_DIR_WRITE))
		return -EIO;
	if(blkIoFlushCache(device))
		return -EIO;
	return 0;
}

int apaJournalReset(s32 device)
{
	journalHeld=0; // Loadout
	memset(&journalBuf, 0, sizeof(apa_journal_t));
	journalBuf.magic=APAL_MAGIC;
	return apaJournalFlush(device);
}

void apaJournalInit(void)
{	// Loadout: the journal's magic in memory only, for a disk that is not formatted.
	memset(&journalBuf, 0, sizeof(apa_journal_t));
	journalBuf.magic=APAL_MAGIC;
}

// Loadout: a read or write of the journal or its replay, tried once more when it fails.
static int apaJournalTransfer(s32 device, void *buffer, u32 sector, u32 nsectors, int dir)
{
	if(blkIoDmaTransfer(device, buffer, sector, nsectors, dir) == 0)
		return 0;
	return (blkIoDmaTransfer(device, buffer, sector, nsectors, dir) == 0) ? 0 : -EIO;
}

// Loadout: a header's checksum without its links: what tells it from another one in the same place.
u32 apaHeaderPrint(const apa_header_t *header)
{
	return header->checksum - header->next - header->prev;
}

// Loadout: notes what lies in the place of the journal's header i, which is made from nothing. What doesn't read isn't noted.
static void apaJournalNoteUnder(s32 device, int i, const apa_header_t *header)
{
	if(apaJournalTransfer(device, &scratch, header->start, 2, BLKIO_DIR_READ) == 0 && scratch.magic == APA_MAGIC
		&& scratch.start == header->start && (u32)apaCheckSum(&scratch, 1) == scratch.checksum
		&& apaHeaderPrint(&scratch) != apaHeaderPrint(header))
		journalBuf.sectors[UNDER_AT+i]=apaHeaderPrint(&scratch);
}

// Loadout: the mark of the index in memory, for its places alone.
static u32 apaJournalUnderMark(void)
{
	u32 mark=UNDER_MAGIC+journalBuf.num;
	int i;

	for(i=0;i<journalBuf.num;i++)
		mark=mark*31+journalBuf.sectors[i];
	return mark;
}

// Loadout: what the journal notes under its headers, NULL where it notes nothing. A change of one header is made or not, and it
// may be made in place of one in the list.
static const u32 *apaJournalUnder(void)
{
	if(journalBuf.num < 2 || journalBuf.num > UNDER_MARK-UNDER_AT || journalBuf.sectors[UNDER_MARK] != apaJournalUnderMark())
		return NULL;
	return &journalBuf.sectors[UNDER_AT];
}

// Loadout: when it fails twice, the change can't be made. The index on the disk is still empty then, so what the journal held
// of the change is forgotten: only a part of its headers, which must never be replayed.
int apaJournalWrite(apa_cache_t *clink)
{
	clink->header->checksum=journalCheckSum(clink->header);
	if(apaJournalTransfer(clink->device, clink->header,
		(journalBuf.num << 1)+APA_SECTOR_APAL_HEADERS, 2, BLKIO_DIR_WRITE))
	{
		apaJournalInit();
		return -EIO;
	}
	journalBuf.sectors[journalBuf.num]=clink->sector;
	if(journalBuf.num < UNDER_MARK-UNDER_AT)
	{
		journalBuf.sectors[UNDER_AT+journalBuf.num]=0;
		if(clink->flags & APA_CACHE_FLAG_NEW)
			apaJournalNoteUnder(clink->device, journalBuf.num, clink->header);
	}
	journalBuf.num++;
	return 0;
}

// Loadout: writes the index once each header of a change is in the journal. -EIO when the disk takes no write of it, tried
// twice: the change can't be made. ps2sdk's driver made it all the same, and a power cut in it could then break the list.
// A flush the disk answers with an error doesn't stop a change, as some disks may answer every one so: the index is only
// written after a flush that worked, as it could otherwise be on the disk before the headers it names, and without it the
// change goes on unprotected, as in ps2sdk's driver.
int apaJournalCommit(s32 device)
{
	if(blkIoFlushCache(device) != 0)
		return 0;
	if(journalBuf.num <= UNDER_MARK-UNDER_AT)
		journalBuf.sectors[UNDER_MARK]=apaJournalUnderMark();
	if(apaJournalTransfer(device, &journalBuf, APA_SECTOR_APAL, 1, BLKIO_DIR_WRITE) != 0)
	{
		// It may have landed all the same. The journal is whole, so where it can't be cleared it can be replayed.
		apaJournalEmpty(device);
		return -EIO;
	}
	blkIoFlushCache(device);
	return 0;
}

// Loadout: keeps the journal, whose change the disk didn't take whole, for apaJournalSettle or the next start.
void apaJournalHold(void)
{
	journalHeld=1;
}

int apaJournalHeld(void)
{
	return journalHeld;
}

// Loadout: reads the journal's header number i into scratch. -EINVAL for one that isn't a header of the place the index names
// for it: another program's driver wrote its own there, or something else did.
static int apaJournalHeader(s32 device, int i)
{
	if(apaJournalTransfer(device, &scratch, APA_SECTOR_APAL_HEADERS+((u32)i << 1), 2, BLKIO_DIR_READ) != 0)
		return -EIO;
	return (scratch.magic == APA_MAGIC && scratch.start == journalBuf.sectors[i]
		&& (u32)apaCheckSum(&scratch, 1) == scratch.checksum) ? 0 : -EINVAL;
}

// Loadout: whether every header the journal holds is right. 0, or the first one's error; nothing is written.
static int apaJournalRight(s32 device)
{
	int i, rv;

	if(journalBuf.num < 1 || journalBuf.num > JOURNAL_MAX)
		return -EINVAL;
	for(i=0;i<journalBuf.num;i++)
	{
		if((rv=apaJournalHeader(device, i)) != 0)
			return rv;
	}
	return 0;
}

// Loadout: writes each header the journal holds to its own place, once all of them are right. 0, or the first error; where a
// place refused it the journal is held.
static int apaJournalReplay(s32 device)
{
	int i, rv;

	if((rv=apaJournalRight(device)) != 0)
		return rv;
	for(i=0;i<journalBuf.num;i++)
	{
		if((rv=apaJournalHeader(device, i)) != 0)
			return rv;
		if(apaJournalTransfer(device, &scratch, journalBuf.sectors[i], 2, BLKIO_DIR_WRITE) != 0)
		{
			apaJournalHold();
			return -EIO;
		}
	}
	return 0;
}

// Loadout: whether the headers written to their places are on the disk, before the journal that has them is cleared. A drive
// with a write cache may take a write and tell only at the flush after it that the sector didn't: they are then written once
// more, and where the flush fails again, but not the one after it, the journal is held. A disk whose every flush fails isn't
// kept from any change by it. 0, or the error with the journal held.
static int apaJournalLanded(s32 device)
{
	int rv;

	if(journalBuf.num == 0 || blkIoFlushCache(device) == 0)
		return 0;
	if((rv=apaJournalReplay(device)) != 0)
	{
		apaJournalHold();
		return rv;
	}
	if(blkIoFlushCache(device) == 0 || blkIoFlushCache(device) != 0)
		return 0;
	apaJournalHold();
	return -EIO;
}

// Loadout: clears the journal once a change is on the disk, twice where that fails. ps2sdk's driver forgot the journal
// whether the disk took that write or not, and the next change then wrote its headers over the ones the index on the disk
// still named: a power cut before the new index was written copied them over other partitions' headers at the next start.
// When it can't be cleared (and isn't empty all the same, as where the change's own index never landed), it stays in memory
// as the disk may have it, for apaJournalSettle. A flush that fails doesn't decide that, only the index read back: a disk that
// answers each with an error never got the change's index (apaJournalCommit), and every later change would be refused.
static int apaJournalEmpty(s32 device)
{
	// Kept in scratch, as no header there is needed any more: the index is half as long.
	memcpy(&scratch, &journalBuf, sizeof(journalBuf));
	if(apaJournalReset(device) == 0 || apaJournalReset(device) == 0)
		return 0;
	blkIoFlushCache(device);
	if(blkIoDmaTransfer(device, &journalBuf, APA_SECTOR_APAL, 1, BLKIO_DIR_READ) == 0
		&& journalBuf.magic == APAL_MAGIC && journalBuf.num == 0)
		return 0;
	memcpy(&journalBuf, &scratch, sizeof(journalBuf));
	return -EIO;
}

// Loadout: ends a change whose headers were all written. 0, or an error with the journal in memory.
int apaJournalEnd(s32 device)
{
	return apaJournalLanded(device) != 0 ? -EIO : apaJournalEmpty(device);
}

// Loadout: reads the place a change's first header goes to, before it is written.
void apaJournalNote(s32 device, u32 sector)
{
	notedWhole=blkIoDmaTransfer(device, &noted, sector, 2, BLKIO_DIR_READ) == 0;
}

// Loadout: whether no header of the list on the disk leads to a sector: each one's links, and the pieces a partition names. 0
// also where the list can't be read to its end, as nothing is known then.
static int apaJournalApart(s32 device, u32 sector)
{
	u32 at=APA_SECTOR_MBR;
	u32 i;

	do
	{
		if(at == sector || apaReadHeader(device, &scratch, at) != 0 || scratch.start != at
			|| (scratch.next != 0 && scratch.next <= at) || scratch.prev == sector || scratch.nsub > APA_MAXSUB)
			return 0;
		for(i=0;i<scratch.nsub;i++)
		{
			if(scratch.subs[i].start == sector)
				return 0;
		}
		at=scratch.next;
	} while(at != 0);
	return 1;
}

// Loadout: ends a change whose first header, for this sector, the disk refused, as one that isn't made: clears its journal. Only
// where the disk surely has nothing of it, as a refused write can leave half a header: the place reads as it did before, or
// the header is a new one (made) and nothing leads to it. 1, or 0 where that isn't so or the journal can't be cleared: it
// stays then.
int apaJournalDrop(s32 device, u32 sector, int made)
{
	int nothing;

	blkIoFlushCache(device);
	nothing=notedWhole && blkIoDmaTransfer(device, &scratch, sector, 2, BLKIO_DIR_READ) == 0
		&& memcmp(&scratch, &noted, sizeof(noted)) == 0;
	return (nothing || (made && apaJournalApart(device, sector))) && apaJournalEmpty(device) == 0;
}

// Loadout: whether the change a held journal waits with takes this partition, whose header the disk has, away: out of the list,
// under another name, or without a piece of it. Nothing may be written in it then, as it would go too. 1 also where the list
// can't be read with the journal's headers in it.
int apaJournalTakes(s32 device, const apa_header_t *header)
{
	u32 at=APA_SECTOR_MBR;

	if(!apaJournalPending())
		return 0;
	for(;;)
	{
		u32 from=at;
		int i;

		for(i=0;i<journalBuf.num;i++)
		{
			if(journalBuf.sectors[i] == at)
				from=APA_SECTOR_APAL_HEADERS+((u32)i << 1);
		}
		if(blkIoDmaTransfer(device, &scratch, from, 2, BLKIO_DIR_READ) != 0 || scratch.magic != APA_MAGIC
			|| (u32)apaCheckSum(&scratch, 1) != scratch.checksum || scratch.start != at)
			return 1;
		if(at == header->start)
			return scratch.type != header->type || scratch.nsub < header->nsub
				|| memcmp(scratch.id, header->id, APA_IDMAX) != 0;
		if(scratch.next <= at || scratch.next > header->start)
			return 1;
		at=scratch.next;
	}
}

// Loadout: whether a journal that couldn't be cleared is still held.
int apaJournalPending(void)
{
	return journalBuf.num != 0;
}

// Loadout: before a change, ends the one whose journal is still held, as the next start would, and clears it. 0 when the
// journal is free for the change; otherwise none may be made.
int apaJournalSettle(s32 device)
{
	if(!apaJournalPending())
		return 0;
	return apaJournalReplay(device) != 0 ? -EIO : apaJournalEnd(device);
}

// Loadout: whether the disk still answers a flush without an error, asked twice.
static int apaJournalFlushes(s32 device)
{
	return blkIoFlushCache(device) == 0 || blkIoFlushCache(device) == 0;
}

// Loadout: clears the journal at the start. A write that fails twice is an error: the index may still name a change, and the
// next one would write over its headers. A flush that fails isn't, for a disk that answers each with an error would be gone at
// every start. The index may then reach the disk before the replayed headers, or after a later change's.
static int apaJournalClear(s32 device)
{
	if(apaJournalReset(device) == 0)
		return 0;
	blkIoFlushCache(device);
	if(apaJournalTransfer(device, &journalBuf, APA_SECTOR_APAL, 1, BLKIO_DIR_WRITE) != 0)
		return -EIO;
	blkIoFlushCache(device);
	return 0;
}

// Loadout: whether the header in scratch is right by its first sector alone: ps2sdk's driver takes such an __mbr where it is
// built for GPT, whose table's header is in the second one.
static int apaJournalFirstSector(void)
{
	const u32 *word=(const u32 *)&scratch;
	u32 sum=0;
	int i;

	for(i=1;i<128;i++)
		sum+=word[i];
	return sum == scratch.checksum;
}

// Loadout: writes __mbr's header from the journal where the disk's own can't be read, as a write it refused can leave it: no
// start would find the partition list then, though the journal has the cure. Only where the sector gives an error three times,
// or a header of APA that isn't right for any driver, so never on a disk with anything else there; and only from a journal that
// is right in all of its headers. 1 where the start should look at __mbr again: it is written, or reads now and is right.
int apaJournalGiveMbr(s32 device)
{
	int i, unread=1;

	for(i=0;unread && i<3;i++)
		unread=blkIoDmaTransfer(device, &scratch, APA_SECTOR_MBR, 2, BLKIO_DIR_READ) != 0;
	if(!unread && scratch.magic != APA_MAGIC)
		return 0;
	if(!unread && ((u32)apaCheckSum(&scratch, 1) == scratch.checksum || apaJournalFirstSector()))
		return 1;
	if(apaJournalTransfer(device, &journalBuf, APA_SECTOR_APAL, sizeof(apa_journal_t)/512, BLKIO_DIR_READ) != 0
		|| journalBuf.magic != APAL_MAGIC || apaJournalRight(device) != 0)
		return 0;
	for(i=0;i<journalBuf.num;i++)
	{
		if(journalBuf.sectors[i] == APA_SECTOR_MBR)
			return apaJournalHeader(device, i) == 0
				&& strncmp(scratch.mbr.magic, apaMBRMagic, sizeof(scratch.mbr.magic)) == 0
				&& apaJournalTransfer(device, &scratch, APA_SECTOR_MBR, 2, BLKIO_DIR_WRITE) == 0;
	}
	return 0;
}

int apaJournalRestore(s32 device)
{	// copies the journal from the HDD and erases the original.
	int ret;

	APA_PRINTF(APA_DRV_NAME": checking log...\n");
	// Loadout: on an error the journal stays as it is and the driver doesn't start, so the next start replays it from its
	// beginning. ps2sdk's driver erased it then too, and a list a power cut had left half changed stayed so.
	ret = apaJournalTransfer(device, &journalBuf, APA_SECTOR_APAL, sizeof(apa_journal_t)/512, BLKIO_DIR_READ);
	if(ret != 0)
	{
		// Loadout: nothing says whether a change was cut short, but a list that is whole can be used without the replay (an
		// entry removed earlier may be in it again, where the change was about to write over its old header). So it only
		// gets its journal cleared, which also gives the drive a write to mend the sector with. Any other list needs the
		// journal, which stays for a start that can read it; and when the clearing fails, no change would be safe, so the
		// driver doesn't start then either.
		if(!loadoutListWhole(device))
			return ret;
		return apaJournalClear(device);
	}
	if(journalBuf.magic == APAL_MAGIC)
	{
		if(journalBuf.num == 0)
			return 0;

		// Loadout: a list that is whole isn't changed: the change wasn't begun, and is then not made, or was made, and only the
		// journal wasn't cleared. Another program may have changed the list since, as hdl_dump does on a PC, which neither
		// reads the journal nor clears it: the headers here would take what it added out of the list again.
		if(loadoutListClean(device, journalBuf.sectors, apaJournalUnder(), journalBuf.num < 0 || journalBuf.num > JOURNAL_MAX ? 0 : journalBuf.num))
			return apaJournalClear(device);
		// Loadout: on a disk whose flushes fail, a power cut soon after can keep the empty index and lose some of the replayed
		// headers, and the list could then lead nowhere. So there one whose links are right is left as it is, though a part of
		// the change may be in it, as a new name on a partition and not yet on its pieces: its journal is only cleared.
		if(!apaJournalFlushes(device) && loadoutListWhole(device))
			return apaJournalClear(device);
		journalHeld = 0;
		ret = apaJournalReplay(device);
		if(ret == 0)
			ret = apaJournalLanded(device);
		// Loadout: a header's place that takes no write would hide the disk at every start. It is read as it is, and the
		// journal stays, on the disk and in memory: no change is made until one of them, or a next start, could end it. One
		// that isn't a journal of this list can't end anything: it is only cleared.
		if(ret != 0 && ret != -EINVAL)
			return journalHeld ? 0 : ret;
	}

	return apaJournalClear(device);
}
