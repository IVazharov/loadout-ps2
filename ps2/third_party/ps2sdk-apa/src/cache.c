/*
# _____     ___ ____     ___ ____
#  ____|   |    ____|   |        | |____|
# |     ___|   |____ ___|    ____| |    \    PS2DEV Open Source Project.
#-----------------------------------------------------------------------
# Copyright 2001-2004, ps2dev - http://www.ps2dev.org
# Licenced under Academic Free License version 2.0
# Review ps2sdk README & LICENSE files for further details.
#
# APA cache manipulation routines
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
#include "loadout-hdd.h"

//  Globals
static apa_cache_t *cacheBuf;
static int cacheSize;
// Loadout: whether the command under way may change the partition list. Closed: no longer, and a change it asks for is
// refused. Refused: one was, so the command failed (apaCacheRefused), and nothing of that one is made later. Held: the same,
// but its journal stays, so it may still be made (LOADOUT_HDD_CHANGE_HELD). apaCacheEnd opens it again.
enum { CHANGES_OPEN, CHANGES_CLOSED, CHANGES_REFUSED, CHANGES_HELD };
static int changes;
// Loadout: the disk refused a header's own place in the last change. And it did so for a wrong link that was to be mended: a
// command that only reads doesn't try that again, as such a write can take a disk seconds.
static int placeRefused, mendRefused;

int apaCacheInit(u32 size)
{
	apa_header_t *header;
	unsigned int i;

	cacheSize=size;	// save size ;)
	if((header=(apa_header_t *)apaAllocMem(size*sizeof(apa_header_t)))){
		cacheBuf=apaAllocMem((size+1)*sizeof(apa_cache_t));
		if(cacheBuf==NULL)
			return -ENOMEM;
	}
	else
		return -ENOMEM;
	// setup cache header...
	memset(cacheBuf, 0, (size+1)*sizeof(apa_cache_t));
	cacheBuf->next=cacheBuf;
	cacheBuf->tail=cacheBuf;
	for(i=1; i<size+1;i++, header++){
		cacheBuf[i].header=header;
		cacheBuf[i].device=-1;
		apaCacheLink(cacheBuf->tail, &cacheBuf[i]);
	}
	return 0;
}

int apaCacheDeinit(void)
{
#if 0
	unsigned int i;

	for(i=1; i<cacheSize+1;i++){
		// !!! This code performs multiple frees
		apaFreeMem(cacheBuf[i].header);
	}
#else
	// Unofficial: Free once at the head of the list
	if (cacheSize > 1)
	{
		apaFreeMem(cacheBuf[1].header);
	}
#endif
	apaFreeMem(cacheBuf);
	return 0;
}

void apaCacheLink(apa_cache_t *clink, apa_cache_t *cnew)
{
	cnew->tail=clink;
	cnew->next=clink->next;
	clink->next->tail=cnew;
	clink->next=cnew;
}

apa_cache_t *apaCacheUnLink(apa_cache_t *clink)
{
	clink->tail->next=clink->next;
	clink->next->tail=clink->tail;
	return clink;
}

int apaCacheTransfer(apa_cache_t *clink, int type)
{
	int err;
	if(type)
		err=apaWriteHeader(clink->device, clink->header, clink->sector);
	else// 0
		err=apaReadHeader(clink->device, clink->header, clink->sector);

	if(err)
	{
		APA_PRINTF(APA_DRV_NAME": error: disk err %d on device %ld, sector %ld, type %d\n",
			err, clink->device, clink->sector, type);
		if(type==0)// save any read error's..
			apaSaveError(clink->device, clink->header, APA_SECTOR_SECTOR_ERROR, clink->sector);
	}
	// Loadout: a header the disk didn't take isn't on it.
	if(type==0 || err==0)
		clink->flags&=~(APA_CACHE_FLAG_DIRTY|APA_CACHE_FLAG_NEW);
	return err;
}

// Loadout: writes a header to its own place, once more where the disk refuses it. 0, or the error.
static int apaCachePut(apa_cache_t *clink)
{
	if(apaCacheTransfer(clink, APA_IO_MODE_WRITE)==0)
		return 0;
	return apaCacheTransfer(clink, APA_IO_MODE_WRITE);
}

int apaCacheFlushDirty(apa_cache_t *clink)
{
	return (clink->flags&APA_CACHE_FLAG_DIRTY) ? apaCachePut(clink) : 0;
}

// Loadout: the headers of a change in the order they are written, in the journal, from it and to their places: the new ones
// first, those made from nothing. A list never leads to a header the disk didn't take then, which would hide what follows it.
// at is where the search goes on, 0 for the first. NULL after the last.
static apa_cache_t *apaCacheNextDirty(s32 device, int *at)
{
	while(*at<2*cacheSize){
		apa_cache_t *clink=&cacheBuf[*at%cacheSize+1];
		int made=(clink->flags & APA_CACHE_FLAG_NEW)!=0;

		if((clink->flags & APA_CACHE_FLAG_DIRTY) && clink->device==device && made==(*at<cacheSize)){
			(*at)++;
			return clink;
		}
		(*at)++;
	}
	return NULL;
}

// Loadout: ends a change as one that isn't made whole: what its command answers.
static int apaCacheStop(int held)
{
	if(changes!=CHANGES_HELD)
		changes=held ? CHANGES_HELD : CHANGES_REFUSED;
	return apaCacheError();
}

int apaCacheFlushAllDirty(s32 device)
{
	apa_cache_t *clink;
	int at, failed, first;

	// Loadout: a journal still held comes first. While that one can't be cleared nothing is written, as a header
	// written now would get its old copy back at the next start; nor where the change's own journal can't be written, as a
	// power cut in it could then break the list; nor is anything after it in the same command, which goes by headers the disk
	// doesn't have.
	failed=changes!=CHANGES_OPEN || apaJournalSettle(device)!=0;
	// flush apal
	for(at=0;!failed && (clink=apaCacheNextDirty(device, &at))!=NULL;)
		failed=apaJournalWrite(clink)!=0;
	// An earlier change that is still held refuses this one, and may still be made itself: the answer doesn't promise that
	// nothing more comes.
	if(failed)
		return apaCacheStop(apaJournalPending());
	// A journal that landed though the disk said it didn't, and can't be cleared, is still held.
	if(apaJournalCommit(device)!=0)
		return apaCacheStop(apaJournalPending());
	// flush apa
	placeRefused=0;
	for(at=0, first=1;(clink=apaCacheNextDirty(device, &at))!=NULL;first=0){
		if(first)
			apaJournalNote(device, clink->sector);
		// Loadout: one the disk refuses twice stops the change there. Where nothing of the change is on the disk then, it
		// isn't made; else the journal, which has all of it, stays for the next change or start to end it. ps2sdk's driver
		// went on, and cleared the journal, which left a list half changed.
		if(apaCachePut(clink)!=0){
			placeRefused=1;
			if(first && apaJournalDrop(device, clink->sector, (clink->flags & APA_CACHE_FLAG_NEW)!=0))
				return apaCacheStop(0);
			apaJournalHold();
			return apaCacheStop(1);
		}
	}
	if(apaJournalEnd(device)==0)
		return 0;
	// One whose headers are all on the disk is made, though its journal couldn't be cleared.
	return apaJournalHeld() ? apaCacheStop(1) : -EIO;
}

// Loadout: writes a wrong link a command mends on its way through the list. One that is refused isn't the command's failure,
// so a list or a game can be read as before; only a change it goes on to is refused.
void apaCacheMendDirty(s32 device)
{
	int before=changes;

	placeRefused=0;
	apaCacheFlushAllDirty(device);
	if(before<CHANGES_REFUSED && changes>=CHANGES_REFUSED)
		changes=CHANGES_CLOSED;
	mendRefused|=placeRefused;
}

// Loadout: whether the command under way changes nothing.
int apaCacheClosed(void)
{
	return changes==CHANGES_CLOSED;
}

// Loadout: whether a change of the command under way was refused (apaCacheFlushAllDirty): the command failed.
int apaCacheRefused(void)
{
	return changes>=CHANGES_REFUSED;
}

// Loadout: what a command answers where a change of it was refused, 0 where none was.
int apaCacheError(void)
{
	return changes==CHANGES_HELD ? LOADOUT_HDD_CHANGE_HELD : changes==CHANGES_REFUSED ? -EIO : 0;
}

// Loadout: the headers in memory are read from the disk again when they are needed. None may be in use.
void apaCacheForget(void)
{
	int i;

	for(i=1;i<cacheSize+1;i++){
		cacheBuf[i].flags=0;
		cacheBuf[i].device=-1;
		cacheBuf[i].sector=-1;
	}
}

// Loadout: at a command's end, once it has given every header back: apaCacheError. The headers in memory
// may then say what the disk doesn't, so they are forgotten.
int apaCacheEnd(void)
{
	int refused=apaCacheError();
	int i, differs=refused;

	// A command that only read while no change could be made has left them as the disk's: reading the whole list again for
	// each would take a disk with many games long.
	for(i=1;i<cacheSize+1;i++)
		differs|=cacheBuf[i].flags & APA_CACHE_FLAG_DIRTY;
	if(changes!=CHANGES_OPEN && differs)
		apaCacheForget();
	changes=CHANGES_OPEN;
	return refused;
}

// Loadout: at a command's start, with no header in use: ends an earlier change whose journal is still held, before the list
// is read, as a header it still has to write may be read from the disk again as it was. 0, or -EIO: the command can change
// nothing, not even where the journal could be cleared later in it, as it would write the header it read over the newer one.
// Either way it goes by the disk's headers: those in memory may be of the change that isn't on it, and a list read from both
// needn't have an end. A journal held as the disk refused a header's place isn't tried for a command that only reads
// (changing 0): such a write can take a disk seconds, and Loadout Bay opens every game.
int apaCacheSettle(s32 device, int changing)
{
	int failed;

	if(changing)
		mendRefused=0;
	else if(mendRefused)
		changes=CHANGES_CLOSED;
	if(!apaJournalPending())
		return 0;
	// Those in memory are the disk's then: the command that left the journal forgot its own (apaCacheEnd).
	if(!changing && apaJournalHeld())
	{
		changes=CHANGES_CLOSED;
		return -EIO;
	}
	failed=apaJournalSettle(device)!=0;
	apaCacheForget();
	if(failed)
		changes=CHANGES_CLOSED;
	return failed ? -EIO : 0;
}

apa_cache_t *apaCacheGetHeader(s32 device, u32 sector, u32 mode, int *result)
{
	apa_cache_t *clink=NULL;
	int i;

	*result=0;
	for(i=1;i<cacheSize+1;i++){
		if(cacheBuf[i].sector==sector &&
			cacheBuf[i].device==device){
				clink=&cacheBuf[i];
				break;
			}
	}
	if(clink!=NULL) {
		// cached ver was found :)
		if(clink->nused==0)
			clink=apaCacheUnLink(clink);
		clink->nused++;
		if(mode)
			clink->flags|=APA_CACHE_FLAG_NEW; // Loadout
		return clink;
	}
	if((cacheBuf->tail==cacheBuf) &&
		(cacheBuf->tail==cacheBuf->tail->next)){
			APA_PRINTF(APA_DRV_NAME": error: free buffer empty\n");
		}
	else
	{
		clink=cacheBuf->next;
		if(clink->flags & APA_CACHE_FLAG_DIRTY)
			APA_PRINTF(APA_DRV_NAME": error: dirty buffer allocated\n");
		clink->flags=mode ? APA_CACHE_FLAG_NEW : 0; // Loadout
		clink->nused=1;
		clink->device=device;
		clink->sector=sector;
		clink=apaCacheUnLink(clink);
	}
	if(clink==NULL)
	{
		*result=-ENOMEM;
		return NULL;
	}
	if(!mode)
	{
		if((*result=apaCacheTransfer(clink, APA_IO_MODE_READ))<0){
			clink->nused=0;
			clink->device=-1;
			apaCacheLink(cacheBuf, clink);
			clink=NULL;
		}
	}
	return clink;
}

void apaCacheFree(apa_cache_t *clink)
{
	if(clink==NULL){
		APA_PRINTF(APA_DRV_NAME": error: null buffer returned\n");
		return;
	}
	if(clink->nused==0){
		APA_PRINTF(APA_DRV_NAME": error: unused cache returned\n");
		return;
	}
	if(clink->flags & APA_CACHE_FLAG_DIRTY)
		APA_PRINTF(APA_DRV_NAME": error: dirty buffer returned\n");
	clink->nused--;
	if((clink->flags & APA_CACHE_FLAG_DIRTY)==0)
		clink->flags&=~APA_CACHE_FLAG_NEW; // Loadout
	if(clink->nused==0)
		apaCacheLink(cacheBuf->tail, clink);
	return;
}

apa_cache_t *apaCacheAlloc(void)
{
	apa_cache_t *cnext;

	if((cacheBuf->tail==cacheBuf) &&
		(cacheBuf->tail==cacheBuf->tail->next)){
			APA_PRINTF(APA_DRV_NAME": error: free buffer empty\n");
			return NULL;
		}
	cnext=cacheBuf->next;
	if(cnext->flags & APA_CACHE_FLAG_DIRTY)
		APA_PRINTF(APA_DRV_NAME": error: dirty buffer allocated\n");
	cnext->nused=1;
	cnext->flags=0;
	cnext->device=-1;
	cnext->sector=-1;
	return apaCacheUnLink(cnext);
}
